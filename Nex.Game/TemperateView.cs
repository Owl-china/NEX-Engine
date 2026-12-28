#if NEX_BETA
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>高清地表按视野分块生成，保留原版地形绘制顺序和静态景物。</summary>
internal sealed partial class TemperateView : IDisposable
{
    private const int W = 256, H = 256;
    // The virtual base is fixed for the match. Only supplemental pages may stream.
    private readonly GraphicsQuality _quality = GraphicsQuality.Active;
    private sealed class Cached(Texture image,int factor,long frame)
    {
        public readonly Texture Image=image;
        public readonly int Factor=factor;
        public long Frame=frame;
    }
    private readonly Dictionary<(int X,int Y),Cached> cache = new();
    private readonly Dictionary<(int X,int Y),(int Factor,Task<byte[]> Job)> jobs = new();
    private long bytes, frame;
    private bool failed;
    // A cell overlaps multiple chunks. Store only 8 bytes per reference and share its template.
    private readonly record struct Tile(short Col,short Row,ushort Art,byte Sub,byte Level)
    {
        public int X => (Col-Row)*30-30;
        public int Y => (Col+Row)*15-15;
    }
    private readonly Dictionary<(string Family,TmpFile Tmp,ushort Route),ushort> _artKeys = new();
    private readonly List<(string Family,TmpFile Tmp)> _templates = new();
    private readonly record struct Sprite(byte[] Pixels, int W, int H, int X, int Y);
    private readonly Dictionary<(int,int),List<Tile>> _tiles = new();
    private readonly Dictionary<(int, int), List<Sprite>> _sprites = new();
    private readonly Palette _palette;
    private readonly Shoreline? _shore;
    private readonly TemperateHd? _atlas;
    private readonly UrbanSurface? _city;
    internal bool IsUrban => _city != null;
    private readonly List<Palette> _urbanMasks=new();
    private TemperateHd.Transition? transition;
    internal TemperateHd.Transition? Zones => transition;
    public WeatherLabSurface? LabSurface { get; set; }
    public static void LinkZones(TemperateView? desert, TemperateView? meadow, TemperateView? snow, int west,int east)
    {
        if(desert==null||meadow==null||snow==null)return;
        desert.transition=meadow.transition=snow.transition=new TemperateHd.Transition(
            desert._atlas!,meadow._atlas!,snow._atlas!,west,east);
    }
    private readonly ConcurrentBag<TemperateHd.Chunk> _scratch = new();
    private readonly ConcurrentBag<TemperateHd.Chunk> _cliffScratch = new();
    private readonly HashSet<(int,int)> _wideCliffs = new();
    private static readonly ConcurrentDictionary<string,Lazy<TemperateHd>> Atlases = new();

    readonly Dictionary<TmpFile,TmpFile> tracks;
    readonly Palette? trackPalette;
    public TemperateView(Palette palette, Shoreline? shore, string climate,Dictionary<TmpFile,TmpFile> tracks,Palette? trackPalette)
    {
        this.tracks=tracks;
        this.trackPalette=trackPalette;
        _palette = palette;
        _shore = shore;
        _atlas = ClimateAtlas(climate);
    }

    private static TemperateHd ClimateAtlas(string climate) =>
        Atlases.GetOrAdd(climate,key => new Lazy<TemperateHd>(() =>
            new TemperateHd(Path.Combine(AppContext.BaseDirectory,"Assets",TemperatePack.Folder),key))).Value;

    internal TemperateView(Palette palette, Shoreline shore, bool modern)
    {
        _palette=palette;
        _shore=shore;
        tracks=new();
        TemperateHd? parks=null;
        try { parks=ClimateAtlas("tem"); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or IndexOutOfRangeException or InvalidDataException)
        {
            Console.WriteLine($"City parks: procedural fallback ({e.Message})");
        }
        _city=new UrbanSurface(palette,modern,parks);
    }

    public void Register(string family, TmpFile tmp, MapTileEntry tile, int index=0)
    {
        // 世界投影坐标可为负。为过渡滤波保留 12 像素边界，并纳入崖壁和斜坡扩展。
        ushort route=_city==null?(ushort)0:UrbanSurface.RoadPhase(family,index,tile);
        if (!_artKeys.TryGetValue((family,tmp,route),out var key))
        {
            key=checked((ushort)_templates.Count);
            _templates.Add((family,tmp));
            if(_city!=null)_urbanMasks.Add(_city.Mask(family,index,route));
            _artKeys.Add((family,tmp,route),key);
        }
        var t = new Tile(tile.X,tile.Y,key,tile.SubTileIndex,tile.Level);
        var image = tmp.Images[tile.SubTileIndex];
        if(TemperatePack.Fourth && family is ("w-a-" or "w-b-" or "w-c-" or "w-d-"))
            RegisterFalls(t,image);
        int left=t.X, top=t.Y-15*tile.Level, right=left+60, bottom=top+30;
        if (LabSurface?.Corners != null && family == "slope") top -= 15;
        else if(image.HasExtraData)
        {
            var ex=left+image.ExtraX-image.X;
            var ey=top+image.ExtraY-image.Y;
            left=Math.Min(left,ex);
            top=Math.Min(top,ey);
            right=Math.Max(right,ex+Math.Abs(image.ExtraWidth));
            bottom=Math.Max(bottom,ey+Math.Abs(image.ExtraHeight));
        }
        if (LabSurface?.Corners is {} h && family=="cliff")
        {
            int baseY=t.Y-15*WeatherLabSlope.At(h,tile.X,tile.Y).Level;
            top=Math.Min(top,baseY-15);
            bottom=Math.Max(bottom,baseY+30);
        }
        int border=Ra2Game.HybridEnabled && LabSurface is { IsEarth:false } ? 56 : 12;
        for(int j=(int)Math.Floor((top-(double)border)/H);j<=(int)Math.Floor((bottom+border-1d)/H);j++)
        for(int i=(int)Math.Floor((left-(double)border)/W);i<=(int)Math.Floor((right+border-1d)/W);i++)
        {
            if(border==56 && family=="cliff") _wideCliffs.Add((i,j));
            if(!_tiles.TryGetValue((i,j),out var list)) _tiles[(i,j)]=list=new();
            list.Add(t);
        }
    }

    // 先将静态树石投影到地面，再按原顺序绘制所有景物。按图像复用投影。
    readonly Dictionary<(int, int), List<Sprite>> _shadows = new();

    private static void IndexSprite(Dictionary<(int, int), List<Sprite>> index, Sprite sprite)
    {
        for (int y = (int)Math.Floor((double)sprite.Y / H); y <= (int)Math.Floor((sprite.Y + sprite.H - 1d) / H); y++)
        for (int x = (int)Math.Floor((double)sprite.X / W); x <= (int)Math.Floor((sprite.X + sprite.W - 1d) / W); x++)
        {
            if (!index.TryGetValue((x,y), out var list)) index[(x,y)] = list = new();
            list.Add(sprite);
        }
    }
    readonly Dictionary<byte[],Sprite> _shadowCache = new();
    public void Scenery(byte[] data, int w, int h, int x, int y, bool casts)
    {
        IndexSprite(_sprites, new Sprite(data,w,h,x,y));
        if(!casts || !TemperatePack.Third || !_quality.SceneryShadows)return;
        if(!_shadowCache.TryGetValue(data,out var stamp))
            _shadowCache[data]=stamp=Project(data,w,h);
        if(stamp.W>0)IndexSprite(_shadows, stamp with { X=stamp.X+x, Y=stamp.Y+y });
    }
    private static Sprite Project(byte[] data,int width,int height)
    {
        int bottom=-1,top=height;
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
            if(data[(y*width+x)*4+3]>72){bottom=y;top=Math.Min(y,top);break;}
        if(bottom-top<4)return default;
        int h=bottom-top,sw=width+h+12,sh=h/2+13;
        var mask=new float[sw*sh];
        var rgba=new byte[4*sw*sh];
        for(int y=top;y<=bottom;y++)
        for(int x=0;x<width;x++){
            float a=data[(y*width+x)*4+3]/255f;
            if(a==0)continue;
            int z=bottom-y;
            int i=(5+(int)(z*.36f))*sw+x+5+(int)(z*.81f);
            mask[i]=MathF.Max(mask[i],a);
        }
        for(int y=2;y<sh-2;y++)
        for(int x=2;x<sw-2;x++){
            int p=y*sw+x;
            float sum=0;
            for(int v=-2;v<=2;v++)for(int u=-2;u<=2;u++)
                sum+=mask[p+v*sw+u]*(3-Math.Abs(v))*(3-Math.Abs(u));
            rgba[4*p]=18;rgba[4*p+1]=28;rgba[4*p+2]=43;
            rgba[4*p+3]=(byte)Math.Min(148,(sum/81f*109+mask[p]*17)*(1.15f-.28f*y/sh));
        }
        return new Sprite(rgba,sw,sh,-5,bottom-6);
    }

    private byte[] Bake(int left, int top,int factor,byte[]? output = null,byte[]? control=null)
    {
        byte[] pixels;
        if(_city!=null)
        {
            int pad=UrbanSurface.Pad;
            var mask=new Nex.Engine.Rendering.IsoTileSurface(W+2*pad,H+2*pad);
            foreach(var t in _tiles[(left/W,top/H)])
                mask.DrawTile(_templates[t.Art].Tmp,t.Sub,t.X-left+pad,t.Y-top+pad,
                    t.Col+t.Row,t.Level,_urbanMasks[t.Art]);
            pixels=_city.Render(mask,left,top,factor,_quality,output);
        }
        else pixels=BakeClimate(left,top,factor,output,control);
        return AddSprites(left,top,factor,pixels);
    }

    private byte[] BakeClimate(int left,int top,int factor,byte[]? output,byte[]? control=null)
    {
        bool wide=_wideCliffs.Contains((left/W,top/H));
        var pool=wide?_cliffScratch:_scratch;
        if (pool.TryTake(out var chunk)) chunk.Reset(left,top,factor);
        else chunk = new TemperateHd.Chunk(_atlas!,W,H,left,top,_palette,factor,wide?56:12);
        List<Tile>? walls=null;
        foreach (var t in _tiles[(left/W,top/H)])
        {
            var (family,tmp) = _templates[t.Art];
            if (LabSurface?.Corners is {} corners && family is "slope" or "cliff")
            {
                chunk.DrawSlope(WeatherLabSlope.At(corners,t.Col,t.Row), t.X,t.Y);
                if (family=="cliff") (walls??=new()).Add(t);
                continue;
            }
            chunk.Draw(family,tmp,t.Sub,t.X,t.Y,t.Col+t.Row-(LabSurface?.IsEarth==true ? 2*EarthMap.Center : 0),t.Level,_shore?.Patch(t.Col,t.Row),
                trackPalette!=null && tracks.TryGetValue(tmp,out var guide) ? guide.Images[t.Sub].TileData : null,trackPalette);
        }
        // 先铺满连续底面，再画真实崖体，避免后画的相邻坡面裁掉崖沿。
        if (walls!=null)
        foreach (var t in walls)
        {
            var (family,tmp) = _templates[t.Art];
            chunk.Draw(family,tmp,t.Sub,t.X,t.Y,t.Col+t.Row-(LabSurface!.IsEarth ? 2*EarthMap.Center : 0),
                t.Level,null,null,null);
        }
        var pixels = chunk.Render(out _,_shore is null,transition,LabSurface,output,control);
        pool.Add(chunk);
        return pixels;
    }

    private byte[] AddSprites(int left,int top,int factor,byte[] pixels)
    {
        // Maintain original registration order within each pass.
        for (int pass = 0; pass < 2; pass++)
        if ((pass == 0 ? _shadows : _sprites).TryGetValue((left / W, top / H), out var visible))
        foreach (var s in visible)
        {
            var x0 = Math.Max(0,s.X-left);
            var y0 = Math.Max(0,s.Y-top);
            var x1 = Math.Min(W,s.X+s.W-left);
            var y1 = Math.Min(H,s.Y+s.H-top);
            if (x0>=x1 || y0>=y1) continue;
            for (var y=y0; y<y1; y++)
            for (var x=x0; x<x1; x++)
            {
                var p = 4*((y+top-s.Y)*s.W+x+left-s.X);
                var alpha = s.Pixels[p+3];
                if(pass==0 && LabSurface!=null)alpha=(byte)MathF.Round(alpha*LabSurface.CastOpacity);
                if (alpha==0) continue;
                for (var j=0; j<factor; j++)
                for (var i=0; i<factor; i++)
                {
                    var q = 4*((y*factor+j)*W*factor+x*factor+i);
                    for (var k=0; k<3; k++)
                        pixels[q+k] = (byte)((s.Pixels[p+k]*alpha + pixels[q+k]*(255-alpha)+127)/255);
                }
            }
        }
        return pixels;
    }
    private void Upload((int X,int Y) key,int factor,byte[] pixels)
    {
        Drop(key);
        int side=W*factor;
        cache[key]=new Cached(Texture.FromGround(side,side,pixels),factor,frame);
        bytes+=side*side*4;
    }

    private Task<Dictionary<(int X,int Y),byte[]>>? _initial;

    private int _initialFactor;

    internal static int TargetFactor(float zoom, int limit) =>
        Math.Min(limit, zoom > 2.08f ? TemperateHd.Scale : zoom > 1.08f ? 2 : 1);

    private (int X0,int Y0,int X1,int Y1,int Factor) Bounds(float x,float y,float zoom,int width,int height)
    {
        float size=W*zoom;
        int factor=TargetFactor(zoom,_quality.TerrainFactor);
        return ((int)MathF.Floor(-x/size),(int)MathF.Floor(-y/size),
            (int)MathF.Floor((width-x)/size),(int)MathF.Floor((height-y)/size),factor);
    }

    // 地块与静态景物登记完毕后，趁窗口线程加载单位时准备首屏像素。后台不接触显卡资源。
    public void PrepareFirstView(float x,float y,float zoom,int width,int height)
    {
        if (CanUseVirtualGround) return;
        if(frame!=0 || _initial!=null)return;
        var (x0,y0,x1,y1,factor)=Bounds(x,y,zoom,width,height);
        if((long)(x1-x0+1)*(y1-y0+1)*W*H*factor*factor*4>Math.Min(96,_quality.CacheMiB)*MiB)return;
        var keys=new List<(int X,int Y)>();
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
            if(_tiles.ContainsKey((i,j)))keys.Add((i,j));
        if(keys.Count==0)return;
        _initialFactor=factor;
        _initial=Task.Run(() =>
        {
            var images=new byte[keys.Count][];
            Parallel.For(0,keys.Count,new ParallelOptions { MaxDegreeOfParallelism=3 },i=>{
                var key=keys[i];
                images[i]=Bake(key.X*W,key.Y*H,factor);
            });
            var ready=new Dictionary<(int,int),byte[]>(keys.Count);
            for(int i=0;i<keys.Count;i++)ready.Add(keys[i],images[i]);
            return ready;
        });
    }

    // 开局只准备首屏。后续平移和缩放异步补块，保留已加载的地面直到新层级就绪。
    private void FirstView(int x0,int y0,int x1,int y1,int factor)
    {
        var keys=new List<(int X,int Y)>();
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
            if(_tiles.ContainsKey((i,j)))keys.Add((i,j));
        // 开局镜头可能因地图单位、缩放或窗口尺寸改变。只复用相同分辨率和坐标的块。
        var pending=_initial;
        _initial=null;
        Dictionary<(int X,int Y),byte[]>? ready=null;
        if(pending!=null && factor==_initialFactor)
        {
            try { ready=pending.Result; }
            catch(AggregateException ex) { Console.WriteLine(ex); } // 原同步路径仍可重试。
        }
        var pixels=new byte[keys.Count][];
        Parallel.For(0,keys.Count,new ParallelOptions { MaxDegreeOfParallelism=6 },i=>{
            var key=keys[i];
            pixels[i]=ready!=null && ready.TryGetValue(key,out var image) ? image : Bake(key.X*W,key.Y*H,factor);
        });
        for(int i=0;i<keys.Count;i++)Upload(keys[i],factor,pixels[i]);
    }

    public void Draw(SpriteRenderer renderer,float x,float y,float zoom,int width,int height)
    {
        if (failed || _tiles.Count==0) return;
        frame++;
        var (x0,y0,x1,y1,factor)=Bounds(x,y,zoom,width,height);
        try
        {
            if (_virtual != null)
            {
                DrawVirtual(renderer,x,y,zoom,width,height);
                return;
            }
            if (frame==1) FirstView(x0,y0,x1,y1,factor);
            else if(_city!=null) CompleteUrbanView(x0,y0,x1,y1,factor);
            StreamGround(renderer,x,y,zoom,x0,y0,x1,y1,factor);
        }
        catch (AggregateException ex)
        {
            Console.Error.WriteLine(ex);
            failed=true;
            Dispose();
        }
    }

    // On a city map, never show the legacy unshaded base during a pan.
    private void CompleteUrbanView(int x0,int y0,int x1,int y1,int factor)
    {
        List<(int X,int Y)>? missing=null;
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
        {
            var key=(i,j);
            if(!_tiles.ContainsKey(key) || cache.TryGetValue(key,out var item) && item.Factor==factor)continue;
            (missing??=new()).Add(key);
        }
        if(missing==null)return;
        var ready=new byte[missing.Count][];
        var pending=new (int Factor,Task<byte[]> Job)[missing.Count];
        for(int i=0;i<missing.Count;i++)jobs.Remove(missing[i],out pending[i]);
        Parallel.For(0,missing.Count,new ParallelOptions{MaxDegreeOfParallelism=6},i=>{
            var (x,y)=missing[i];
            var (level,job)=pending[i];
            if(job!=null && level!=factor)PixelPool(level).Return(job.Result);
            ready[i]=level==factor?job!.Result:Bake(x*W,y*H,factor);
        });
        for(int i=0;i<missing.Count;i++)
        {
            Upload(missing[i],factor,ready[i]);
            if(pending[i].Factor==factor)PixelPool(factor).Return(ready[i]);
        }
    }

    private void Drop((int,int) key)
    {
        if(!cache.Remove(key,out var c))return;
        bytes-=4*c.Image.Width*c.Image.Height;
        c.Image.Dispose();
    }
    public void Dispose()
    {
        _virtual?.Dispose();
        _virtual=null;
        foreach(var c in cache.Values)c.Image.Dispose();
        cache.Clear();
        foreach (var (factor,task) in jobs.Values)
            _ = task.ContinueWith(t => {
                if (t.IsCompletedSuccessfully) PixelPool(factor).Return(t.Result);
                else _ = t.Exception;
            }, TaskScheduler.Default);
        jobs.Clear();
        _initial=null;
        bytes=0;
    }
}
#endif
