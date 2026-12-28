#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed partial class TemperateView
{
    private VirtualSurface? _virtual;
    internal void ResetGroundPrediction()
    {
        if(_virtual!=null)_virtual.Previous=0;
    }
    private bool CanUseVirtualGround => _atlas!=null && _city==null &&
        LabSurface?.IsEarth!=true && _tiles.Count!=0 && SpriteRenderer.SupportsVirtualGround;

    private sealed class VirtualSurface(GroundPageTable table,int side,int capacity) : IDisposable
    {
        internal readonly GroundPageTable Table=table;
        internal readonly int Side=side, Capacity=capacity;
        internal readonly List<Texture> Pinned=new();
        internal readonly Dictionary<(int X,int Y),long> Fades=new();
        internal readonly Dictionary<(int X,int Y),long> Started=new();
        internal readonly Dictionary<(int X,int Y),Texture.GroundUpload> Uploads=new();
        internal readonly Queue<float> Durations=new();
        internal readonly bool Prefetch=Environment.GetEnvironmentVariable("NEX_VT_PREFETCH")!="0";
        internal readonly bool Details=Environment.GetEnvironmentVariable("NEX_VT_DETAIL")!="0";
        internal readonly bool Trace=Environment.GetEnvironmentVariable("NEX_VT_TRACE")=="1";
        internal float Latency=.10f;
        internal Vector4 Materials;
        internal Texture Directory=null!;
        internal long Previous;
        internal bool Dirty;
        internal bool DisableJobs;
        internal int Keep(Texture texture)
        {
            Pinned.Add(texture);
            return SpriteRenderer.GroundSlot(texture);
        }
        public void Dispose()
        {
            foreach(var pending in Uploads.Values)pending.Dispose();
            Uploads.Clear();
            foreach(var t in Pinned)t.Dispose();
            Pinned.Clear();
        }
    }

    internal static void PreloadVirtualGround(TemperateView?[] all,Action<int,int>? progress=null)
    {
        var views=all.OfType<TemperateView>().Where(v=>v.CanUseVirtualGround).Distinct().ToArray();
        if(views.Length==0)return;
        var timer=Stopwatch.StartNew();
        int count=views.Sum(v=>v._tiles.Count);
        var quality=views[0]._quality;
        int side=GroundPageTable.RootSide(quality,count);
        int factor=quality.TerrainFactor;
        int capacity=quality.CacheMiB*MiB/(W*H*4*factor*factor*views.Length);
        try
        {
            int completed=0;
            progress?.Invoke(0,count);
            foreach(var view in views)
                view.PinGround(side,capacity,ref completed,count,progress);
            Console.WriteLine($"VT pinned {count} pages, side {side}, root {count*4L*side*side/MiB} MiB, "+
                $"leaf {factor}x/{capacity} per climate, {timer.ElapsedMilliseconds} ms");
        }
        catch
        {
            foreach(var view in views){ view._virtual?.Dispose(); view._virtual=null; }
            throw;
        }
    }

    private void PinGround(int side,int capacity,ref int completed,int total,Action<int,int>? progress)
    {
        var table=new GroundPageTable(_tiles.Keys);
        var vt=_virtual=new VirtualSurface(table,side,capacity);
        bool soil=false;
        if(_quality.Allows(QualityLevel.Medium) && TemperatePack.Third)
        {
            string path=Path.Combine(AppContext.BaseDirectory,"Assets",TemperatePack.Folder,_atlas!.Climate);
            var sources=new[]{"meadow","lush","earth","sand"}
                .Select(n=>Bc7Dds.ForPng(Path.Combine(path,n+".png"),2048,1024,3)).ToArray();
            if(sources.All(s=>s!=null))
            {
                var slots=Array.ConvertAll(sources,s=>vt.Keep(Texture.FromBc7(s!)));
                vt.Materials=new(slots[0],slots[1],slots[2],slots[3]);
                soil=true;
            }
        }
        // Only the loading thread owns D3D12. Bound staging memory independently
        // of map size. Reuse the original static projection, including depth and trees.
        var options=new ParallelOptions { MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,10) };
        foreach(var batch in _tiles.Keys.Chunk(64))
        {
            var roots=new byte[batch.Length][];
            var masks=new byte[batch.Length][];
            Parallel.For(0,batch.Length,options,i=>{
                var key=batch[i];
                var scratch=Small.Rent(W*H*4);
                try
                {
                    var control=soil ? masks[i]=new byte[64*64*4] : null;
                    var rgba=Bake(key.Item1*W,key.Item2*H,1,scratch,control);
                    roots[i]=GroundPageTable.Reduce(rgba,side);
                    if(ReferenceEquals(roots[i],scratch))scratch=null;
                }
                finally { if(scratch!=null)Small.Return(scratch); }
            });
            for(int i=0;i<batch.Length;i++)
            {
                int root=vt.Keep(Texture.FromGround(side,side,roots[i]));
                int mask=soil ? vt.Keep(Texture.FromGround(64,64,masks[i])) : -1;
                table.Pin(batch[i],root,mask);
                if(side==W)Small.Return(roots[i]);
            }
            // D3D and the window belong to the caller, never to a Parallel.For worker.
            completed+=batch.Length;
            progress?.Invoke(completed,total);
        }
        vt.Directory=Texture.FromGround(table.Width,table.Height,table.Entries);
        vt.Keep(vt.Directory);
        Console.WriteLine($"VT {_atlas!.Climate}: {_tiles.Count} roots, BC7={soil}, prefetch={vt.Prefetch}, detail={vt.Details}");
    }

    private void DrawVirtual(SpriteRenderer renderer,float x,float y,float zoom,int width,int height)
    {
        var vt=_virtual!;
        var table=vt.Table;
        var (x0,y0,x1,y1,_)=Bounds(x,y,zoom,width,height);
        int a=Math.Max(x0,table.Left),b=Math.Max(y0,table.Top);
        int c=Math.Min(x1+1,table.Right),d=Math.Min(y1+1,table.Bottom);
        long now=Stopwatch.GetTimestamp();
        float size=W*zoom;
        int factor=_quality.TerrainFactor;
        var lead=vt.Previous!=0 && _lastZoom==zoom && vt.Prefetch
            ? GroundPageTable.Predict(_lastX-x,_lastY-y,width,height,
                (float)Stopwatch.GetElapsedTime(vt.Previous,now).TotalSeconds,size,_quality.PrefetchRings,vt.Latency)
            : default;
        if(vt.Trace && (frame==1 || Math.Abs(x-_lastX)>width*.25f || Math.Abs(y-_lastY)>height*.25f))
            Console.WriteLine($"VT view {frame} {_atlas!.Climate} ({x},{y}) z={zoom} lead={lead} resident={cache.Count} jobs={jobs.Count}");
        vt.Previous=now;
        _lastX=x; _lastY=y; _lastZoom=zoom;
        bool visible=a<c && b<d;
        if(vt.Details && factor>1)
            StreamVirtualDetails(vt,now,lead,a,b,c,d,visible && zoom>1, factor);
        if(!visible)return;
        if(vt.Dirty)
        {
            // Each VirtualGround draw flushes before returning. The table has
            // no outstanding CPU batch, and updates are ordered on the same queue.
            vt.Directory.RefreshSurface(table.Entries);
            vt.Dirty=false;
        }
        renderer.DrawVirtualGround(vt.Directory,new(x+a*size,y+b*size,(c-a)*size,(d-b)*size),
            new(a,b,c,d),new(table.Left,table.Top,vt.Side,factor),vt.Materials,zoom);
    }

    private void StreamVirtualDetails(VirtualSurface vt,long now,(int X,int Y) lead,
        int a,int b,int c,int d,bool visible,int factor)
    {
        // A miss never issues a synchronous Bake. Reserve the closest visible pages first,
        // then use spare capacity for dragging. LRU retains previously visited locations.
        _requests.Clear();
        if(visible)
        {
            for(int j=b+Math.Min(0,lead.Y);j<d+Math.Max(0,lead.Y);j++)
            for(int i=a+Math.Min(0,lead.X);i<c+Math.Max(0,lead.X);i++)
            {
                if(!_tiles.ContainsKey((i,j)))continue;
                bool inside=i>=a && i<c && j>=b && j<d;
                int rank=(inside ? 0 : 100000)+Math.Abs(2*i+1-a-c)+Math.Abs(2*j+1-b-d);
                _requests.Add((rank,i,j,factor));
            }
            _requests.Sort();
            if(_requests.Count>vt.Capacity)_requests.RemoveRange(vt.Capacity,_requests.Count-vt.Capacity);
        }
        foreach(var r in _requests)
            if(cache.TryGetValue((r.X,r.Y),out var tile))tile.Frame=frame;

        _finished.Clear();
        // Reclaim stale completions on the first frame after a jump. Do not
        // submit even one more row for a page left behind by the camera.
        foreach(var (key,job) in jobs)
        {
            if(!job.Job.IsCompleted)continue;
            if(!job.Job.IsCompletedSuccessfully)
            {
                Console.Error.WriteLine(job.Job.Exception);
                vt.DisableJobs=true;
                _finished.Add(key);
                continue;
            }
            if(_requests.Exists(r=>r.X==key.X && r.Y==key.Y))continue;
            if(vt.Uploads.Remove(key,out var abandoned))abandoned.Dispose();
            PixelPool(factor).Return(job.Job.Result);
            _finished.Add(key);
        }
        foreach(var k in _finished){ jobs.Remove(k); vt.Started.Remove(k); }
        // One bounded upload per climate. Keep the physical slot private until
        // the last row has been recorded, then update the GPU page table.
        foreach(var r in _requests)
        {
            var key=(r.X,r.Y);
            if(!jobs.TryGetValue(key,out var job) || !job.Job.IsCompletedSuccessfully)continue;
            int side=W*factor;
            if(!vt.Uploads.TryGetValue(key,out var upload))
                vt.Uploads.Add(key,upload=new Texture.GroundUpload(side,side));
            var image=upload.Advance(job.Job.Result,MiB/2);
            if(image==null)break;
            upload.Dispose();
            vt.Uploads.Remove(key);
            if(cache.Count>=vt.Capacity)
            {
                var victim=cache.MinBy(p=>p.Value.Frame).Key;
                vt.Table.MapDetail(victim,-1,0);
                vt.Fades.Remove(victim);
                Drop(victim);
            }
            cache.Add(key,new Cached(image,factor,frame));
            bytes+=side*side*4;
            vt.Fades[key]=now;
            vt.Durations.Enqueue((float)Stopwatch.GetElapsedTime(vt.Started[key],now).TotalSeconds);
            if(vt.Durations.Count>32)vt.Durations.Dequeue();
            vt.Latency=vt.Durations.Order().ElementAt((vt.Durations.Count-1)*95/100);
            PixelPool(factor).Return(job.Job.Result);
            jobs.Remove(key);
            vt.Started.Remove(key);
            break;
        }
        _finished.Clear();
        foreach(var (key,start) in vt.Fades)
        {
            byte alpha=(byte)Math.Min(255,Stopwatch.GetElapsedTime(start,now).TotalMilliseconds*255/180);
            vt.Table.MapDetail(key,SpriteRenderer.GroundSlot(cache[key].Image),alpha);
            vt.Dirty=true;
            if(alpha==255)_finished.Add(key);
        }
        foreach(var k in _finished)vt.Fades.Remove(k);
        int limit=Math.Clamp(Environment.ProcessorCount/4,1,4);
        foreach(var r in _requests)
        {
            if(vt.DisableJobs || jobs.Count>=limit)break;
            var key=(r.X,r.Y);
            if(cache.ContainsKey(key) || jobs.ContainsKey(key))continue;
            vt.Started[key]=now;
            StartTile(r.X,r.Y,factor);
        }
    }
}
#endif
