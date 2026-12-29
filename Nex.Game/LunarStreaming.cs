#if NEX_BETA
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;
using static System.MathF;

namespace Nex.App;

// 月面沿用本局地表倍率上限。流送配置只调节预算，不会因外部视角或排队次序提高精度。
internal sealed record LunarStreaming(int Workers=4,int UploadKiB=2048,int CacheMiB=0,int Rings=-1,bool WarmViews=true)
{
    internal int MaxFactor { get; private init; } = 1;
    internal int ScaleAt(float zoom) => Math.Min(MaxFactor,LunarDetail.ScaleAt(zoom));
    internal bool CanPreload(int scale) => scale is 2 or 4 && scale <= MaxFactor;

    internal LunarStreaming Apply(IniSection? s)=>s==null?this:new(
        Math.Clamp(s.ReadInt("Workers",Workers),0,8),
        Math.Clamp(s.ReadInt("UploadKiB",UploadKiB),1400,8192),
        Math.Clamp(s.ReadInt("CacheMiB",CacheMiB),0,1024),
        Math.Clamp(s.ReadInt("Rings",Rings),-1,4),
        s.ReadBool("WarmViews",WarmViews));

    internal LunarStreaming Resolve(GraphicsQuality q)=>this with {
        // 月面四倍精度在常用分辨率下单个视口已约 50 MiB，自动档不低于原月面预算。
        CacheMiB=CacheMiB==0?Math.Max(132,q.CacheMiB):Math.Max(48,CacheMiB),
        MaxFactor=q.TerrainFactor,
        Rings=Rings<0?q.PrefetchRings:Rings,
        Workers=Math.Min(Workers,Math.Max(1,Environment.ProcessorCount-2))
    };
}

internal sealed partial class LunarDetail
{
    private readonly record struct Key(int X,int Y,int Scale,int Sun);
    internal readonly record struct Box(int X0,int Y0,int X1,int Y1)
    {
        internal int Width=>X1-X0+1;
        internal int Height=>Y1-Y0+1;
        internal Box Union(Box b)=>new(Math.Min(X0,b.X0),Math.Min(Y0,b.Y0),Math.Max(X1,b.X1),Math.Max(Y1,b.Y1));
    }
    private readonly record struct View(Box Bounds,int X,int Y,int Scale,int Sun,int Width,int Height,int TankX,int TankY,int PanX,int PanY);
    private sealed class Cached(Texture texture,int stamp)
    {
        internal readonly Texture Texture=texture;
        internal int Stamp=stamp;
        internal Box? Patch;
    }
    private readonly record struct Pending(Key Key,int Revision,Task<byte[]?> Task);
    private readonly List<Pending> jobs=new();
    private readonly Dictionary<Key,Cached> cache=new();
    private readonly HashSet<(int,int)> changed=new();
    private readonly List<Key> visible=new(),missing=new(),expired=new();
    private readonly HashSet<Key> priority=new();
    private readonly Queue<Key> ahead=new();
    private readonly HashSet<Key> desired=new();
    private readonly ParallelOptions foreground=new(){MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount-1,1,8)};
    private LunarStreaming options=new LunarStreaming().Resolve(GraphicsQuality.Active);
    private (int X,int Y,int Span)[] views=Array.Empty<(int,int,int)>();
    private int tankX,tankY,frame;
    private View? planned;
    private float lastLeft,lastTop,lastZoom;
    private int panX,panY;
    private long bytes;
    private bool disposed;
    private static int Side(int scale)=>Span*scale+Border*2;
    private static int Size(int scale)=>Side(scale)*Side(scale)*4;
    private long Capacity=>(long)options.CacheMiB<<20;
    internal static int ScaleAt(float zoom)=>zoom>=1.95f?4:zoom<.91f?1:2;

    internal void Configure(LunarStreaming rules,GraphicsQuality quality,(int X,int Y,int Span)[] targets)
    {
        options=rules.Resolve(quality);
        views=targets;
        planned=null;
    }

    internal void Follow(float u,float projectedY)
    {
        tankX=(int)Floor((originX+u)/Span);
        tankY=(int)Floor((originY+projectedY)/Span);
    }

    private void Release(Key k)
    {
        if(!cache.Remove(k,out var item))return;
        bytes-=Size(k.Scale);
        item.Texture.Dispose();
    }

    internal void MarkChanged(int x,int y,int radius)
    {
        for(int j=Math.Max(0,(y-radius)/Span);j<=(y+radius)/Span;j++)
        for(int i=Math.Max(0,(x-radius)/Span);i<=(x+radius)/Span;i++)
            changed.Add((i,j));
        planned=null;
    }

    internal void Dirty(int left,int top,int right,int bottom,int sun)
    {
        for(int j=Math.Max(0,(top-Border)/Span);j<=(bottom+Border)/Span;j++)
        for(int i=Math.Max(0,(left-Border)/Span);i<=(right+Border)/Span;i++)
        for(int scale=1;scale<=4;scale*=2)
        {
            if(!cache.TryGetValue(new Key(i,j,scale,sun),out var item))continue;
            int last=Side(scale)-1;
            var rect=new Box(
                Math.Max(0,(left-i*Span)*scale+Border),Math.Max(0,(top-j*Span)*scale+Border),
                Math.Min(last,(right+1-i*Span)*scale+Border-1),Math.Min(last,(bottom+1-j*Span)*scale+Border-1));
            if(rect.Width>0&&rect.Height>0)item.Patch=item.Patch?.Union(rect)??rect;
        }
    }

    private byte[]? Generate(Key key,int revision)=>Tile(key.X*Span,key.Y*Span,key.Scale,key.Sun,revision);

    private void Upload(Key key,byte[] data,int stamp,Texture? reuse=null)
    {
        int side=Side(key.Scale);
        if(reuse!=null)reuse.RefreshGroundRegion(0,0,side,side,data);
        cache.Add(key,new Cached(reuse??Texture.FromGround(side,side,data),stamp));
        bytes+=Size(key.Scale);
    }

    // 首次直达陌生视角时仅对未预取的块执行同步生成，绝不先画模糊占位块。
    private void FillVisible()
    {
        int revision=Access.Revision;
        var pixels=new byte[]?[missing.Count];
        try
        {
            Parallel.For(0,missing.Count,foreground,i=>
            {
                var key=missing[i];
                if(cache.TryGetValue(key,out var item))
                {
                    pixels[i]=Tile(key.X*Span,key.Y*Span,key.Scale,key.Sun,revision,item.Patch);
                    return;
                }
                foreach(var job in jobs)
                    if(job.Key==key&&job.Revision==revision)return;
                pixels[i]=Generate(key,revision);
            });
            for(int i=0;i<missing.Count;i++)
            {
                var key=missing[i];
                if(pixels[i]==null)
                {
                    for(int j=0;j<jobs.Count;j++)
                    {
                        var job=jobs[j];
                        if(job.Key!=key||job.Revision!=revision)continue;
                        jobs.RemoveAt(j);
                        pixels[i]=job.Task.GetAwaiter().GetResult();
                        break;
                    }
                }
                if(cache.TryGetValue(key,out var item)&&item.Patch is {} rect)
                {
                    item.Texture.RefreshGroundRegion(rect.X0,rect.Y0,rect.Width,rect.Height,pixels[i]!);
                    item.Patch=null;
                }
                else Upload(key,pixels[i]!,frame);
            }
        }
        finally
        {
            foreach(var data in pixels)if(data!=null)ArrayPool<byte>.Shared.Return(data);
        }
    }

    // 优先淘汰未使用过的预测块、旧光位、其他倍率，再按最近显示的帧号淘汰。
    private int Rank(Key k,View view)=>cache[k].Stamp==0?0:k.Sun!=view.Sun?1:k.Scale!=view.Scale?2:3;
    private void Victims(View view,bool prefetch)
    {
        expired.Clear();
        foreach(var (k,item) in cache)
            if(item.Stamp!=frame&&(!prefetch||!priority.Contains(k)))expired.Add(k);
        expired.Sort((a,b)=>{
            int d=Rank(b,view)-Rank(a,view);
            return d!=0?d:cache[b].Stamp.CompareTo(cache[a].Stamp);
        });
    }

    private void Trim(View view)
    {
        if(bytes<=Capacity)return;
        Victims(view,false);
        for(int i=expired.Count-1;i>=0;i--)
        {
            Release(expired[i]);
            if(bytes<=Capacity)break;
        }
        planned=null;
    }

    private void Plan(View view)
    {
        var bounds=view.Bounds;
        int scale=view.Scale,sun=view.Sun;
        int columns=(width+Span-1)/Span,rows=(height+Span-1)/Span;
        int rings=options.Rings;
        long room=Capacity;
        desired.Clear();
        priority.Clear();
        ahead.Clear();
        foreach(var key in visible)
            if(desired.Add(key))room-=Size(key.Scale);
        void Add(Box rect,int factor,int margin)
        {
            if(!options.CanPreload(factor))return;
            int cost=Size(factor);
            if(room<cost)return;
            for(int j=Math.Max(0,rect.Y0-margin);j<=Math.Min(rows-1,rect.Y1+margin);j++)
            for(int i=Math.Max(0,rect.X0-margin);i<=Math.Min(columns-1,rect.X1+margin);i++)
            {
                var k=new Key(i,j,factor,sun);
                if(!desired.Add(k))continue;
                if(!cache.ContainsKey(k))ahead.Enqueue(k);
                room-=cost;
                if(room<cost)return;
            }
        }
        Box At(int x,int y,float zoom)
        {
            int dx=(int)Ceiling(.5f*view.Width/(zoom*Span)),dy=(int)Ceiling(.5f*view.Height/(zoom*Span));
            return new(x-dx,y-dy,x+dx,y+dy);
        }
        if(scale>1&&rings>0)
        {
            // 方向在跨地块和停顿时保留，折返时立即掉头。缩放后重新预取四周。
            if(view.PanX==0&&view.PanY==0)Add(bounds,scale,rings);
            else Add(new Box(bounds.X0+Math.Min(view.PanX,0)*rings,bounds.Y0+Math.Min(view.PanY,0)*rings,
                bounds.X1+Math.Max(view.PanX,0)*rings,bounds.Y1+Math.Max(view.PanY,0)*rings),scale,0);
        }
        var center=At(view.X,view.Y,1.95f);
        if(scale==1)Add(At(view.X,view.Y,1),2,0);
        if(scale==2)Add(center,4,0);
        priority.UnionWith(desired);
        // 远处取景点只用空余容量。仅当前视口边缘、临界倍率允许替换旧块。
        expired.Clear();
        long available=Capacity-bytes;
        foreach(var k in ahead)available-=Size(k.Scale);
        if(available<0)Victims(view,true);
        room=Math.Min(room,available);
        if(scale==4)Add(center,2,0);
        if(tankX!=0||tankY!=0)Add(At(tankX,tankY,2.6f),options.ScaleAt(2.6f),0);
        if(scale==2&&rings>0)Add(center,4,rings);
        if(options.WarmViews)
        {
            // Tab、数字键与跟车共用月面已有的取景点，不按脚本或特定路线预烘焙。
            foreach(var target in views)
            {
                float zoom=Min(2,Min(view.Width/(float)target.Span,view.Height/(target.Span*.54f)));
                int targetScale=options.ScaleAt(zoom);
                if(targetScale==1)continue;
                int x=(originX+target.X)/Span,y=(originY+target.Y)/Span;
                Add(At(x,y,zoom),targetScale,targetScale==2?Math.Min(1,rings):0);
            }
        }
        planned=view;
    }

    private void Preload(View view)
    {
        if(options.Workers==0 || options.MaxFactor==1)return;
        if(planned!=view)Plan(view);
        int budget=missing.Count==0?options.UploadKiB*1024:0;
        for(int j=jobs.Count-1;j>=0;j--)
        {
            var p=jobs[j];
            if(!p.Task.IsCompleted)continue;
            var k=p.Key;
            int cost=Size(k.Scale);
            bool keep=p.Revision==Access.Revision&&desired.Contains(k)&&!cache.ContainsKey(k);
            if(keep&&cost>budget)continue;
            jobs.RemoveAt(j);
            var data=p.Task.GetAwaiter().GetResult();
            if(data==null)continue;
            try
            {
                if(!keep)continue;
                // 数据真正就绪后再腾空间。尺寸相符时复用原资源，减少创建、回收和描述符抖动。
                Texture? reuse=null;
                while(bytes+cost>Capacity&&priority.Contains(k)&&expired.Count>0)
                {
                    var old=expired[^1];
                    expired.RemoveAt(expired.Count-1);
                    if(!cache.Remove(old,out var entry))continue;
                    bytes-=Size(old.Scale);
                    if(old.Scale==k.Scale)reuse=entry.Texture;
                    else entry.Texture.Dispose();
                }
                if(bytes+cost>Capacity){reuse?.Dispose();continue;}
                Upload(k,data,0,reuse);
                budget-=cost;
            }
            finally { ArrayPool<byte>.Shared.Return(data); }
        }
        long remaining=Capacity-bytes;
        foreach(var p in jobs)remaining-=Size(p.Key.Scale);
        while(jobs.Count<options.Workers&&ahead.TryPeek(out var key))
        {
            if(cache.ContainsKey(key)||PendingFor(key)){ahead.Dequeue();continue;}
            if(remaining<Size(key.Scale)&&!priority.Contains(key))break;
            ahead.Dequeue();
            remaining-=Size(key.Scale);
            Start(key,Access.Revision);
        }
    }

    private void Start(Key key,int revision)=>
        jobs.Add(new Pending(key,revision,Task.Run(()=>Generate(key,revision))));

    private bool PendingFor(Key key)
    {
        foreach(var job in jobs)
            if(job.Key==key&&job.Revision==Access.Revision)return true;
        return false;
    }

    public void Draw(SpriteRenderer renderer,float left,float top,float zoom,int vw,int vh,int sun)
    {
        frame++;
        visible.Clear();
        missing.Clear();
        int scale=options.ScaleAt(zoom);
        float step=zoom*Span;
        int x0=Math.Max(0,(int)Floor(-left/step)),y0=Math.Max(0,(int)Floor(-top/step));
        int x1=x0,y1=y0;
        if(scale>1||changed.Count>0)
        for(int j=y0;j*Span<height&&top+j*step<vh;j++)
        for(int i=x0;i*Span<width&&left+i*step<vw;i++)
        {
            x1=i;y1=j;
            if(scale==1&&!changed.Contains((i,j)))continue;
            var key=new Key(i,j,scale,sun);
            visible.Add(key);
            if(cache.TryGetValue(key,out var item))
            {
                item.Stamp=frame;
                if(item.Patch==null)continue;
            }
            missing.Add(key);
        }
        if(missing.Count>0)FillVisible();
        foreach(var k in visible)
            renderer.DrawRegion(cache[k].Texture,Border,Border,Span*scale,Span*scale,
                left+k.X*step,top+k.Y*step,step,step,changed.Contains((k.X,k.Y))?1:Sat((zoom-.91f)*6));
        if(lastZoom!=zoom)panX=panY=0;
        else if(left!=lastLeft||top!=lastTop)
        {
            panX=Math.Sign(lastLeft-left);
            panY=Math.Sign(lastTop-top);
        }
        lastLeft=left;lastTop=top;lastZoom=zoom;
        var view=new View(new(x0,y0,x1,y1),(int)Floor((vw*.5f-left)/step),
            (int)Floor((vh*.5f-top)/step),scale,sun,vw,vh,tankX,tankY,panX,panY);
        Trim(view);
        Preload(view);
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        Access.Invalidate();
        foreach(var p in jobs)
        {
            var data=p.Task.GetAwaiter().GetResult();
            if(data!=null)ArrayPool<byte>.Shared.Return(data);
        }
        jobs.Clear();
        foreach(var item in cache.Values)item.Texture.Dispose();
        cache.Clear();
        bytes=0;
        Access.Dispose();
    }
}
#endif
