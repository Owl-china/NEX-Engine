#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class TemperateView
{
    // 普通战场与综合试验场统一调度。视口只改变需覆盖的坐标，不改变地表精度。
    private float _lastX, _lastY, _lastZoom;
    private long _lastVisible;
    private readonly List<(int Rank, int X, int Y)> _requests = new();
    private readonly List<(long Frame, int X, int Y)> _evictions = new();
    private readonly List<(int X, int Y)> _finished = new();
    private readonly List<(int X, int Y)> _missing = new();
    private const int MiB = 1024 * 1024;
    // ArrayPool 在同尺寸桶耗尽时可能返回更大的数组。合成器和上传都要求精确字节数，
    // 因此各档使用独立的池，最大桶恰好等于该档一张纹理。
    internal static System.Buffers.ArrayPool<byte> CreatePixelPool(GraphicsQuality quality) =>
        System.Buffers.ArrayPool<byte>.Create(W * H * 4 * quality.TerrainFactor * quality.TerrainFactor, 24);
    private readonly System.Buffers.ArrayPool<byte> TilePixels = CreatePixelPool(GraphicsQuality.Active);

    private byte[] RenderTile(int x, int y)
    {
        int factor = _quality.TerrainFactor;
        byte[] pixels = TilePixels.Rent(W * H * 4 * factor * factor);
        try { return Bake(x * W, y * H, factor, pixels); }
        catch { TilePixels.Return(pixels); throw; }
    }

    private void Commit((int X,int Y) key, byte[] pixels)
    {
        try { Upload(key, _quality.TerrainFactor, pixels); }
        finally { TilePixels.Return(pixels); }
    }

    // 未命中时只等待本帧确实要显示的块。分批限制临时 CPU 像素峰值，显卡操作留在窗口线程。
    private void CoverView(int x0, int y0, int x1, int y1)
    {
        var prepared = _initial;
        _initial = null;
        var ready = prepared?.Result;
        _missing.Clear();
        for (int j=y0; j<=y1; j++)
        for (int i=x0; i<=x1; i++)
        {
            var key = (i,j);
            if (!_tiles.ContainsKey(key) || cache.ContainsKey(key)) continue;
            if (ready != null && ready.TryGetValue(key,out var data))
                Upload(key, _quality.TerrainFactor, data);
            else _missing.Add(key);
        }

        if (_missing.Count == 0) return;
        // 跨区跳转时给多核留出并行空间。单批像素最多 96 MiB。
        int batch = Math.Min(_missing.Count, 24);
        var images = new byte[batch][];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount*3/4, 1, batch) };
        for (int start=0; start<_missing.Count; start+=batch)
        {
            int n = Math.Min(batch, _missing.Count-start);
            Parallel.For(0, n, options, k =>
            {
                var key = _missing[start+k];
                images[k] = jobs.TryGetValue(key, out var job)
                    ? job.GetAwaiter().GetResult() : RenderTile(key.X, key.Y);
            });
            for (int k=0; k<n; k++)
            {
                var key = _missing[start+k];
                jobs.Remove(key);
                Commit(key, images[k]);
            }
        }
    }

    private void StreamGround(SpriteRenderer renderer, float x, float y, float zoom,
        int x0, int y0, int x1, int y1, int factor)
    {
        int dx = zoom == _lastZoom ? Math.Sign(_lastX-x) : 0;
        int dy = zoom == _lastZoom ? Math.Sign(_lastY-y) : 0;
        _lastX=x; _lastY=y; _lastZoom=zoom;
        int columns=x1-x0+1, rows=y1-y0+1;
        int tileBytes=W*H*4*factor*factor;
        int budget=_quality.CacheMiB*MiB;
        int pad=_quality.PrefetchRings;
        while (pad>0 && (long)(columns+2*pad)*(rows+2*pad)*tileBytes>budget) pad--;
        int left=x0-pad, right=x1+pad, top=y0-pad, bottom=y1+pad;

        CoverView(x0,y0,x1,y1);
        // 只限流视野外上传，已失效的后台结果直接归还。
        _finished.Clear();
        int sent=0;
        foreach (var (key, job) in jobs)
        {
            if (!job.IsCompleted) continue;
            if (key.X>=left && key.X<=right && key.Y>=top && key.Y<=bottom)
            {
                if (sent>=8*MiB) continue;
                Commit(key, job.Result);
                sent+=tileBytes;
            }
            else if (job.IsCompletedSuccessfully) TilePixels.Return(job.Result);
            else Console.Error.WriteLine(job.Exception);
            _finished.Add(key);
        }
        foreach (var key in _finished) jobs.Remove(key);

        _requests.Clear();
        float size=W*zoom;
        int visible=0;
        for (int j=top; j<=bottom; j++)
        for (int i=left; i<=right; i++)
        {
            var key=(i,j);
            if (!_tiles.ContainsKey(key)) continue;
            bool inside=i>=x0 && i<=x1 && j>=y0 && j<=y1;
            if (inside) visible++;
            if (cache.TryGetValue(key,out var c))
            {
                c.Frame=frame;
                if (inside) renderer.DrawGround(c.Image,x+i*size,y+j*size,size,size);
                continue;
            }
            if (jobs.ContainsKey(key)) continue;
            int ring=Math.Max(Math.Max(x0-i,i-x1),Math.Max(y0-j,j-y1));
            bool ahead=(dx>0 && i>x1)||(dx<0 && i<x0)||(dy>0 && j>y1)||(dy<0 && j<y0);
            if ((dx!=0 || dy!=0) && !ahead) continue;
            int distance=Math.Abs(2*i-x0-x1)+Math.Abs(2*j-y0-y1);
            // 同一方向上，屏幕正前方的下一列优先于边角。
            int corner=(i<x0 || i>x1) && (j<y0 || j>y1) ? 4096 : 0;
            _requests.Add((corner+ring*1024+distance,i,j));
        }

        // 高精度平移时预取新的一列，避免视野外的背向块占满工作线程。
        int workers=factor==4 ? Math.Clamp(Environment.ProcessorCount/2,1,12)
                              : Math.Clamp(Environment.ProcessorCount/3,1,8);
        int slots=Math.Max(1,(workers*visible+columns*rows-1)/(columns*rows));
        if (_requests.Count>0 && jobs.Count<slots)
        {
            _requests.Sort();
            foreach (var (_,i,j) in _requests)
            {
                if (jobs.Count>=slots) break;
                jobs[(i,j)]=Task.Run(()=>RenderTile(i,j));
            }
        }
        long now=Stopwatch.GetTimestamp();
        if (visible>0) _lastVisible=now;
        double idle=_lastVisible==0 ? double.PositiveInfinity : Stopwatch.GetElapsedTime(_lastVisible,now).TotalSeconds;
        TrimCache(idle<3 ? budget : idle<12 ? Math.Min(96*MiB,budget) : 16*MiB);
    }

    private void TrimCache(int budget)
    {
        if (bytes <= budget) return;
        _evictions.Clear();
        foreach (var (key, entry) in cache)
            if (entry.Frame != frame) _evictions.Add((entry.Frame, key.X, key.Y));
        _evictions.Sort();
        // 成批留出少量余量。缩放或换区时分帧释放，当前视野和预取圈不参与淘汰。
        int count = 0;
        foreach (var entry in _evictions)
        {
            Drop((entry.X, entry.Y));
            if (bytes <= budget - 4 * MiB || ++count >= 32) break;
        }
    }
}
#endif

