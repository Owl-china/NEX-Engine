#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class TemperateView
{
    // 普通高清地图与综合试验场共用。底图由 DrawTerrain 先绘制，高清块就绪后在同一坐标覆盖。
    private float _lastX, _lastY, _lastZoom;
    private long _lastMove, _lastVisible;
    private int _directionX, _directionY;
    private readonly List<(int Rank, int X, int Y, int Factor)> _requests = new();
    private readonly List<(int Excess, long Frame, int X, int Y)> _evictions = new();
    private readonly List<(int X, int Y)> _finished = new();
    private const int MiB = 1024 * 1024;
    // ArrayPool 在同尺寸桶耗尽时可能返回更大的数组。合成器和上传都要求精确字节数，
    // 因此各档使用独立的池，最大桶恰好等于该档一张纹理。
    internal static System.Buffers.ArrayPool<byte> CreatePixelPool(int factor) =>
        System.Buffers.ArrayPool<byte>.Create(W * H * 4 * factor * factor, 24);
    private static readonly System.Buffers.ArrayPool<byte> Small = CreatePixelPool(1),
        Medium = CreatePixelPool(2), Large = CreatePixelPool(4);
    private static System.Buffers.ArrayPool<byte> PixelPool(int factor) => factor switch
    {
        1 => Small, 2 => Medium, 4 => Large,
        _ => throw new ArgumentOutOfRangeException(nameof(factor))
    };

    // One requested camera, using the normal job list, pixel pool, upload and
    // eviction limits. Retain the displayed view until all three zones are ready.
    private (int X0,int Y0,int X1,int Y1,int Factor)? _wanted;
    internal bool ViewReady => _wanted==null || failed || _prepared;
    private bool _prepared;
    internal void CancelView() => _wanted=null;

    internal void RequestView(float x,float y,float zoom,int width,int height)
    {
        _wanted=null;
        if (volcanicGround!=null || _virtual!=null || failed || _tiles.Count==0 || frame==0) return;
        var bounds=Bounds(x,y,zoom,width,height);
        var (x0,y0,x1,y1,factor)=bounds;
        int need=0;
        for(int j=y0;j<=y1;j++)
        for(int i=x0;i<=x1;i++)
            if(_tiles.ContainsKey((i,j)) &&
                (!cache.TryGetValue((i,j),out var present) || present.Factor<factor)) need++;
        if(need==0)return;
        // For unusually large windows keep the standard streaming behaviour
        // when even one requested view would exceed this quality's budget.
        if((long)need*W*H*4*factor*factor>_quality.CacheMiB*MiB)return;
        _prepared=false;
        _wanted=bounds;
    }

    private void StreamGround(SpriteRenderer renderer, float x, float y, float zoom,
        int x0, int y0, int x1, int y1, int factor)
    {
        long now = Stopwatch.GetTimestamp();
        if (frame > 1 && (x != _lastX || y != _lastY || zoom != _lastZoom))
        {
            _directionX = zoom == _lastZoom ? Math.Sign(_lastX - x) : 0;
            _directionY = zoom == _lastZoom ? Math.Sign(_lastY - y) : 0;
            _lastMove = now;
        }
        _lastX = x;
        _lastY = y;
        _lastZoom = zoom;
        bool moving = _lastMove != 0 && Stopwatch.GetElapsedTime(_lastMove, now).TotalMilliseconds < (factor == 4 && LabSurface?.IsEarth == false ? 110 : 170);
        bool preparing=_wanted.HasValue;
        float size=W*zoom;
        if(_wanted is {} target)
        {
            // The camera has not moved yet. Show exactly the current terrain,
            // without queuing its neighbours or starting duplicate work.
            for(int j=y0;j<=y1;j++)
            for(int i=x0;i<=x1;i++)
            {
                if(!cache.TryGetValue((i,j),out var tile))continue;
                tile.Frame=frame;
                PaintSurface(renderer,tile.Image,x,y,i,j,size);
            }
            (x0,y0,x1,y1,factor)=target;
            moving=false;
        }
        int dx = moving ? _directionX : 0, dy = moving ? _directionY : 0;
        int columns = x1 - x0 + 1, rows = y1 - y0 + 1;
        int tileBytes = W * H * TileBytes * factor * factor;
        int budget = _quality.CacheMiB * MiB;
        int pad = preparing ? 0 : _quality.PrefetchRings;
        while (pad > 0 && (long)(columns + 2*pad)*(rows + 2*pad)*tileBytes > budget) pad--;
        int left = x0 - pad + Math.Min(dx, 0), right = x1 + pad + Math.Max(dx, 0);
        int top = y0 - pad + Math.Min(dy, 0), bottom = y1 + pad + Math.Max(dy, 0);

        // 每帧最多提交 4 MiB。岩岸的颜色和热度纹理可以跨帧分行上传。
        if(volcanicGround!=null)RetireBankFades(now);
        _finished.Clear();
        int sent = 0;
        long firstUpload = 0;
        foreach (var (key, job) in jobs)
        {
            if (!job.Job.IsCompleted) continue;
            if (!job.Job.IsCompletedSuccessfully)
            {
                Console.Error.WriteLine(job.Job.Exception);
                if(volcanicGround!=null)
                {
                    // 可选细节失败时保留岩岸，不让底下的熔岩穿出。
                    CancelBankUpload(key);
                    _bankFailure=true;
                    _finished.Add(key);
                    continue;
                }
                failed = true;
                break;
            }
            if(volcanicGround!=null)
            {
                bool wanted=key.X>=left && key.X<=right && key.Y>=top && key.Y<=bottom && job.Factor==factor;
                if(!wanted)CancelBankUpload(key);
                else
                {
                    if(_bankUpload!=null && _uploadKey!=key)continue;
                    int chunk=Math.Min(job.Job.Result.Length,4*MiB);
                    if(sent>0 && (sent+chunk>4*MiB || Stopwatch.GetElapsedTime(firstUpload).TotalMilliseconds>=1))continue;
                    if(sent==0)firstUpload=Stopwatch.GetTimestamp();
                    sent+=chunk;
                    if(!AdvanceBank(key,factor,job.Job.Result,now,chunk))continue;
                }
            }
            else if (key.X >= left && key.X <= right && key.Y >= top && key.Y <= bottom &&
                (job.Factor == factor || (!preparing && job.Factor < factor && !cache.ContainsKey(key))))
            {
                int length = job.Job.Result.Length;
                if (sent > 0 && (sent + length > 4 * MiB ||
                    Stopwatch.GetElapsedTime(firstUpload).TotalMilliseconds >= 1)) continue;
                if (sent == 0) firstUpload = Stopwatch.GetTimestamp();
                Upload(key, job.Factor, job.Job.Result);
                sent += length;
            }
            // FromGround 已把像素复制到上传页。超预算而延迟提交的结果仍由任务持有。
            SurfacePool(job.Factor).Return(job.Job.Result);
            _finished.Add(key);
        }
        foreach (var key in _finished) jobs.Remove(key);
        if (failed) { Dispose(); return; }

        _requests.Clear();
        // 4× 块占 16 张远景块。缩远且预算紧张时，后台生成目标档，整张就绪才替换。
        bool farView = factor == 1 && LabSurface?.IsEarth == false;
        bool shrink = moving && farView && bytes > budget * 3 / 4;
        int visible = 0, ready = 0;
        int aimX = x0 + x1 + dx * (columns / 2), aimY = y0 + y1 + dy * (rows / 2);
        for (int j = top; j <= bottom; j++)
        for (int i = left; i <= right; i++)
        {
            var key = (i, j);
            if (!_tiles.ContainsKey(key)) continue;
            bool inside = i >= x0 && i <= x1 && j >= y0 && j <= y1;
            if (inside) visible++;
            cache.TryGetValue(key,out var c);
            if(volcanicGround!=null)
            {
                if(inside)PaintBank(renderer,key,c,factor,x,y,size,now);
                if(factor==1 || moving || _bankFailure)continue;
                if(c?.Factor==factor){c.Frame=frame;continue;}
            }
            else if(c!=null)
            {
                c.Frame = frame;
                if (preparing)
                {
                    if(c.Factor>=factor){ready++;continue;}
                }
                else
                {
                    if (inside) PaintSurface(renderer,c.Image,x,y,i,j,size);
                    if (c.Factor == factor || (moving && !shrink)) continue;
                }
            }
            if (jobs.ContainsKey(key)) continue;
            // 移动时先铺 1×，停稳后按原算法恢复全精度。先补空缺，再升级，最后预取。
            bool ahead = (dx > 0 && i > x1) || (dx < 0 && i < x0) ||
                         (dy > 0 && j > y1) || (dy < 0 && j < y0);
            if (!inside && moving && !ahead) continue;
            int priority = inside ? (c == null ? 0 : shrink ? -1 : 1) : 2;
            int rank = 1024 * priority + Math.Abs(2*i - aimX) + Math.Abs(2*j - aimY);
            _requests.Add((rank, i, j, moving ? 1 : factor));
        }

        if(preparing) _prepared=ready==visible;
        // 三个分区按可见面积分摊并发，给海面投影和游戏逻辑留出 CPU。
        // 停稳后加速补齐目标精度，移动时为海面和场景投影留出余量。
        int workers = !moving
            ? Math.Clamp(Environment.ProcessorCount * 2 / 5, 1, 8)
            : Math.Clamp(Environment.ProcessorCount / 3, 1, 6);
        // 4× 高清块每张需烘焙约一百万像素，仅停稳后给可见块增加并发。
        if (!moving && factor == 4 && LabSurface?.IsEarth == false)
            workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 10);
        int slots = Math.Max(1, (workers * visible + columns * rows - 1) / (columns * rows));
        if (_requests.Count != 0 && jobs.Count < slots)
        {
            _requests.Sort();
            foreach (var request in _requests)
            {
                if (jobs.Count >= slots || (request.Rank >= 2048 && jobs.Count >= 2)) break;
                StartTile(request.X, request.Y, request.Factor);
            }
        }
        // 快速折返保留原预算。长时间完全离开后只保留少量最近纹理。
        // 当帧可见和预取的块由 TrimCache 保护，释放仍受交换链围栏约束。
        if (visible > 0) _lastVisible = now;
        double idle = _lastVisible == 0 ? double.PositiveInfinity :
            Stopwatch.GetElapsedTime(_lastVisible,now).TotalSeconds;
        TrimCache(idle < 3 ? budget : idle < 12 ? Math.Min(96*MiB,budget) : 16 * MiB, farView);
    }

    private void StartTile(int i, int j, int factor, System.Threading.CancellationToken cancel=default)
    {
        jobs[(i,j)] = (factor, Task.Run(() =>
        {
            byte[] pixels = SurfacePool(factor).Rent(W * H * TileBytes * factor * factor);
            try { return Bake(i * W, j * H, factor, pixels, cancel:cancel); }
            catch
            {
                SurfacePool(factor).Return(pixels);
                throw;
            }
        },cancel));
    }

    private void TrimCache(int budget, bool farView)
    {
        if (bytes <= budget) return;
        _evictions.Clear();
        foreach (var (key, entry) in cache)
            if (entry.Frame != frame) _evictions.Add((farView ? -entry.Factor : 0, entry.Frame, key.X, key.Y));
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

