#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>把 Blender 海面的动画顶点投影到水格，陆地边界回到静水位。颜色来自当前帧的法线。</summary>
internal sealed partial class OceanMesh
{
    private const int BatchSize = WaterGrid.BatchSize;
    private static readonly System.Threading.Tasks.ParallelOptions Workers = new()
        { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 8) };
    public float SunStrength;
    public WeatherOverlay? Clouds;
    private const int Steps = SeaWaves.Steps;
    private readonly record struct Sample(float Specular, uint Deep, float R, float G, float B, float Sand, float Surf, float Cap, float Lip);
    private readonly Sample[] _light = new Sample[SeaWaves.Grid * SeaWaves.Grid];
    private readonly float[] _bed = BuildBed();
    private readonly WaterVertex[] _vertices = new WaterVertex[BatchSize * (Steps + 1) * (Steps + 1)];
    private WaterGrid _grid = null!;
    private float _center;
    private Texture? _shortWaves;
    private float _drift;
    private int _resolution;
    private int _count;
    private bool _gpuCaps;
    private float _edgeOpacity;
    private float[] _froth = new float[SeaWaves.Grid * SeaWaves.Grid];
    private float[] _nextFroth = new float[SeaWaves.Grid * SeaWaves.Grid];
    private float _previousTime;
    private float _shoreFoam;
    public float ShoreSnow, ShoreRain;
    public bool DetailedBanks;

    private static float Saturate(float v) => Math.Clamp(v, 0f, 1f);
    private static uint Channel(float c) => (uint)Math.Clamp(c, 0f, 255f);
    private static uint Pack(float r, float g, float b) =>
        Channel(r) | Channel(g) << 8 | Channel(b) << 16;

    // 比网格间距更小的短波。沿两种方向平滑随机波高，再取横跨波脊的斜率。
    // 每个窗口生成一次；纹理随浪面移动，在同一次三角网格提交中调制颜色。
    private const int DetailSize = 256;
    private const float DetailMean = 218f;
    private byte[] BuildShortWaves()
    {
        var random = new Random(1889);
        var field = new float[DetailSize * DetailSize];
        for (var i = 0; i < field.Length; i++) field[i] = random.NextSingle() - 0.5f;
        float H(int x, int y) => field[(x & (DetailSize - 1)) + (y & (DetailSize - 1)) * DetailSize];
        float Ridge(int x, int y) => H(x, y) + 0.85f * (H(x - 1, y) + H(x + 1, y))
            + 0.48f * (H(x - 2, y) + H(x + 2, y)) + 0.2f * (H(x - 3, y) + H(x + 3, y));
        var pixels = new byte[field.Length * 4];
        for (var y = 0; y < DetailSize; y++)
            for (var x = 0; x < DetailSize; x++)
            {
                var slope = Ridge(x, y) - Ridge(x, y + 1);
                var chop = H(x + 1, y + 31) + H(x, y + 31) - H(x - 1, y + 32) - H(x, y + 32);
                // 碎浪成片出现，背风处的细纹更弱，避免整片海面覆盖同样密度的颗粒。
                var gust = Math.Clamp(0.88f + 0.62f * _bed[y * DetailSize + x], 0.38f, 1.36f);
                var value = (byte)Channel(DetailMean + gust * (27f * slope + 13f * chop));
                var p = (y * DetailSize + x) * 4;
                pixels[p] = pixels[p + 1] = pixels[p + 2] = value;
                pixels[p + 3] = 255;
            }
        return pixels;
    }

    // 固定在世界坐标的沙脊与暗礁斑块，周期和浪场一致。只在建网格时生成。
    private static float[] BuildBed()
    {
        var bed = new float[SeaWaves.Grid * SeaWaves.Grid];
        var random = new Random(9237);
        var noise = new float[bed.Length];
        for (var i = 0; i < noise.Length; i++) noise[i] = 2f * random.NextSingle() - 1f;
        float At(int x, int y, int s)
        {
            var a = x / s * s;
            var b = y / s * s;
            var u = (x - a) / (float)s;
            var v = (y - b) / (float)s;
            u *= u * (3f - 2f * u);
            v *= v * (3f - 2f * v);
            return float.Lerp(
                float.Lerp(noise[SeaWaves.Index(a, b)], noise[SeaWaves.Index(a + s, b)], u),
                float.Lerp(noise[SeaWaves.Index(a, b + s)], noise[SeaWaves.Index(a + s, b + s)], u), v);
        }
        for (var y = 0; y < SeaWaves.Grid; y++)
            for (var x = 0; x < SeaWaves.Grid; x++)
            {
                var p = SeaWaves.Index(x, y);
                var shoal = At(x, y, 16) + 0.54f * At(x, y, 8) + 0.33f * At(x, y, 4);
                var ripples = MathF.Sin((x * 37 + y * 19) * MathF.Tau / SeaWaves.Grid + 4f * shoal);
                bed[p] = 0.68f * shoal + 0.18f * ripples + 0.14f * noise[p];
            }
        return bed;
    }

    // 只在有水的地图上提前生成噪声。工作线程只读静态海床，纹理仍在窗口线程创建。
    private System.Threading.Tasks.Task<(byte[] Detail, byte[] Foam)>? _patterns;

    public void PreparePatterns()
    {
        PrepareSeabed();
        if (_shortWaves == null && _patterns == null)
            _patterns = System.Threading.Tasks.Task.Run(() => (BuildShortWaves(), BuildFoam()));
    }

    private void UploadPatterns()
    {
        UploadSeabed();
        if (_shortWaves != null && _spindrift != null) return;
        var (detail, foam) = _patterns != null
            ? _patterns.GetAwaiter().GetResult()
            : (BuildShortWaves(), BuildFoam());
        _shortWaves ??= Texture.FromTiledPixels(DetailSize, DetailSize, detail);
        _spindrift ??= Texture.FromTiledPixels(FoamSize, FoamSize, foam);
        _patterns = null;
    }

    internal void PrepareLabWater(SeaWaves sea, Shoreline? coast, (int X,int Y,int Zone)[] cells, int height)
    {
        // 在地图加载期预热实际岸线、水深与海床分支，只写临时顶点，不绘制、不推进模拟。
        var lab = Laboratory!;
        Clouds = null;
        lab.Optics = true;
        Begin(sea, 2f, true, height, BatchSize);
        int used = 0;
        foreach (var (x,y,_) in cells)
        {
            if (Math.Abs(x-WeatherLabMap.Center) > 40 || Math.Abs(y-WeatherLabMap.Center) > 40) continue;
            _patches[used++] = new PatchInput(sea,x,y,0,0,60,Floor![x,y],coast?.Patch(x,y));
            if (used == BatchSize) break;
        }
        System.Threading.Tasks.Parallel.For(0, used, Workers, Project);
        Array.Clear(_patches, 0, used);
        // 首次实际绘制重新初始化泡沫和网格精度。
        _resolution = 0;
    }

    // 采用整屏同一档位，避免相邻水格产生裂缝。升级留出约 12% 余量，避免轻微平移反复切档。
    internal static int LabSteps(float zoom, int visible, int previous, bool moving)
    {
        int nearLimit = moving ? 180_000 : previous == Steps ? 600_000 : 530_000;
        int midLimit = moving ? 330_000 : previous == Steps / 4 ? 640_000 : 720_000;
        if (zoom >= (previous == Steps ? 1.12f : 1.15f) && visible <= nearLimit / 289) return Steps;
        if (zoom >= (previous >= Steps / 2 ? .68f : .70f) && visible <= midLimit / 81) return Steps / 2;
        return Steps / 4;
    }

    // 整个周期只计算一次，多个水格公用相同顶点。
    public void Begin(SeaWaves sea, float zoom, bool originalMap, int height, int visible = 0)
    {
        _center = height * .5f;
        UploadPatterns();
        _drift = sea.Time * 2.4f % DetailSize;
        _foamDrift = sea.Time * 2.1f % FoamSize;
        _edgeOpacity = originalMap ? 24f : 174f;
        var n = Laboratory != null ? LabSteps(zoom, visible, _resolution, Laboratory.Moving)
            : zoom >= 1.15f ? Steps : zoom >= 0.7f ? Steps / 2 : Steps / 4;
        // 浪尖破碎后在水面短暂留沫。视距切换时网格间距改变，避免沿用未采样的旧顶点。
        var dt = sea.Time - _previousTime;
        var decay = _resolution == n && dt >= 0 ? MathF.Exp(-dt * 1.6f) : 0f;
        var drift = Math.Clamp(dt * 3.4f / (Steps / n), 0f, 1f);
        _previousTime = sea.Time;
        // 静浪只留原有浅水色，随浪势平滑引入破碎泡边，避免晴天叠加两层高光。
        _shoreFoam = Smooth((sea.Strength - SeaWaves.TargetStrength(WeatherType.Clear, 0f)) / .32f);
        if (_resolution != n)
        {
            _grid = WaterGrid.Get(n);
            _resolution = n;
        }
        var step = Steps / n;
        _gpuFrame = Laboratory is { Gpu: true, Optics: true, Atlas: false } && visible >= 1600;
        if (Laboratory != null) _bedCache ??= new BedCache();
        _waveSent = false;
        if (_gpuFrame) PrepareSpecialWater();
        var slopeScale = 0.5f * SeaWaves.HeightScale * n;
        var fine = MathF.Sqrt(n / (float)Steps) / sea.Amplitude;
        var clarity = 1f - 0.72f * sea.Strength;
        const float exposure = 255f / DetailMean;
        // 每行只读上一帧泡沫，写入独立区间。所有分区完成后再交换双缓冲。
        _ = sea.MovingSurface; // 在窗口线程完成惰性更新，工作线程只读。
        var wind = sea.WindActivity;
        var crestStart = float.Lerp(.185f, MathF.Min(.22f, sea.Amplitude * .43f), wind);
        var crestGain = float.Lerp(4.6f, 3.4f / sea.Amplitude, wind);
        var rows = SeaWaves.Grid / step;
        var stripes = Math.Min(Workers.MaxDegreeOfParallelism * 4, rows / 8);
        System.Threading.Tasks.Parallel.For(0, stripes, Workers, part =>
        {
            var h = sea.MovingSurface;
            for (var row = rows * part / stripes; row < rows * (part + 1) / stripes; row++)
                for (var x = 0; x < SeaWaves.Grid; x += step)
                {
                    int y = row * step;
                    var p = SeaWaves.Index(x, y);
                    var z = h[p];
                    var l = h[SeaWaves.Index(x - step, y)];
                    var r = h[SeaWaves.Index(x + step, y)];
                    var u = h[SeaWaves.Index(x, y - step)];
                    var d = h[SeaWaves.Index(x, y + step)];
                    var dx = (r - l) * slopeScale;
                    var dy = (d - u) * slopeScale;
                    // 同一海面以较小尺度旋转采样，细纹只扰动法线，不改变船底的支撑高度。
                    var detail = h[SeaWaves.Index(4 * y + x, y - 4 * x)];
                    var cross = h[SeaWaves.Index(3 * x - 2 * y, 2 * x + 3 * y)];
                    // 细碎的毛细波负责反天光。远景降低振幅，避免欠采样时出现闪点。
                    var ax = 14 * x + 9 * y;
                    var ay = 7 * y + x;
                    var capillary = h[SeaWaves.Index(ax + 5, ay + 3)] - h[SeaWaves.Index(ax - 5, ay - 3)];
                    var secondary = h[SeaWaves.Index(5 * x + 9 * y, 12 * y - 6 * x)];
                    var wavelet = (0.22f * detail - 0.38f * cross + 1.62f * capillary + 0.46f * secondary) * fine;
                    var ripple = wavelet * 0.084f;
                    var nz = 1f / MathF.Sqrt(1f + dx * dx + dy * dy);
                    var sun = Saturate((0.37f + dx * 0.24f + dy * 0.89f + ripple) * nz);
                    var sky = Saturate(0.39f + (dx + dy + ripple) * nz * 0.82f);
                    var light = (sun - 0.37f) + (sky * sky - 0.1521f) * 0.72f;
                    // 高光只落在局部朝光的陡坡，背光面保留深色。
                    var sx = dx + 0.09f * wavelet - 0.11f;
                    var sy = dy + 0.20f * wavelet - 0.275f;
                    var spec = Saturate(1f - 4.2f * (sx * sx + sy * sy));
                    spec *= spec;
                    spec *= spec;
                    spec *= spec;
                    spec *= spec;
                    spec *= spec;
                    spec *= spec;
                    var glint = spec * spec * (46f + 16f * detail) * clarity;
                    if (SunStrength>0) {
                        float nx=dx+.10f*wavelet-.042f, ny=dy+.19f*wavelet-.148f;
                        float g=Saturate(1-18*(nx*nx+ny*ny));
                        g*=g;g*=g;g*=g;g*=g;
                        glint+=SunStrength*clarity*g*g*(48+25*detail);
                        light*=1+.64f*SunStrength;
                    }
                    light += 0.32f * (z - h[SeaWaves.Index(x + 5, y + 5)]);
                    light /= 1f + 1.5f * MathF.Abs(light);

                    // 取两条对角线上的局部峰值。斜坡只透光，尖锐凸起的浪脊才生成泡沫。
                    // Below the smoothstep threshold the ridge contribution is exactly zero.
                    float breaking = 0f;
                    if (z > crestStart)
                    {
                        var back = h[SeaWaves.Index(x - 4, y - 4)];
                        var front = h[SeaWaves.Index(x + 4, y + 4)];
                        var port = h[SeaWaves.Index(x - 3, y + 3)];
                        var starboard = h[SeaWaves.Index(x + 3, y - 3)];
                        var across = 2f * z - port - starboard;
                        var along = 2f * z - back - front;
                        var crest = MathF.Max(across - 1.28f * MathF.Abs(port - starboard),
                            along - 1.28f * MathF.Abs(back - front));
                        var curvature = (4f * z - l - r - u - d) * n;
                        var ridge = Smooth(crest * 6.1f + .21f * curvature + .06f * wavelet - .04f);
                        breaking = ridge * Smooth((z - crestStart) * crestGain);
                    }
                    // 沿主涌浪的传播方向搬运气泡。双缓冲保证本帧不会读到刚写入的新泡沫。
                    var trail = float.Lerp(_froth[p], _froth[SeaWaves.Index(x + step, y - step)], drift) * decay;
                    _nextFroth[p] = MathF.Max(.68f * breaking, trail);
                    var cap = MathF.Max(breaking, trail * Saturate(.69f + detail * .53f + .22f * wavelet));
                    var lip = z <= .21f ? 0f : Smooth((z - .21f) * 3.3f) * Smooth((dy - dx + .11f) * 1.85f);
                    if (cap < .005f) cap = 0;
                    var red = 36f + 14f * z + 60f * light + glint;
                    var green = 65f + 25f * z + 73f * light + glint;
                    var blue = 82f + 21f * z + 79f * light + glint;
                    // 浪尖下方呈现含气海水的淡青色，最亮的白色留给细碎泡边。
                    red = float.Lerp(red, 93f, cap * .52f);
                    green = float.Lerp(green, 161f, cap * .52f);
                    blue = float.Lerp(blue, 174f, cap * .52f);
                    // 交叉波面在浅水沙底聚光，风浪越大越难看清海床。
                    var caustic = Saturate(1f - 14f * MathF.Abs((detail + cross) * fine + _bed[p] * 0.23f));
                    var bed = clarity * (19f * _bed[p] + 8f * caustic * caustic);
                    var through = (1f - cap) * (1f - 0.32f * sea.Strength);
                    var shelfR = (38f + bed) * through;
                    var shelfG = (48f + 0.83f * bed - 12f * light) * through;
                    var shelfB = (28f + 0.58f * bed - 18f * light) * through;
                    _light[p] = new Sample(glint*exposure, Pack(red * exposure, green * exposure, blue * exposure),
                        (red + shelfR) * exposure, (green + shelfG) * exposure, (blue + shelfB) * exposure,
                        through * (1f + _bed[p] * 0.25f) * exposure, 0.17f + 0.62f * wavelet + 1.65f * z, cap, lip);
                    if (_gpuFrame)
                    {
                        ref readonly var c = ref _light[p];
                        _carrier[p] = new(z, h[SeaWaves.Index(x + 9,y)], c.Specular, c.Deep, c.Surf, cap, lip, _bed[p]);
                    }
                }
        });
        (_froth, _nextFroth) = (_nextFroth, _froth);
    }

    private readonly record struct PatchInput(SeaWaves Sea, int X, int Y, float Left, float Top, float Size,
        WaterTile Tile, Shoreline.Point[]? Shore);
    // 远景每格只需 25 个顶点。复用近景顶点区，一次并行投影至多八批，仍按原批次绘制。
    private const int MaxProjectionTiles = 8 * BatchSize;
    private readonly PatchInput[] _patches = new PatchInput[MaxProjectionTiles];

    public void Cell(SpriteRenderer renderer, SeaWaves sea, int tx, int ty,
        float topX, float topY, float size, WaterTile tile, Shoreline.Point[]? shore)
    {
        // 中档 3 批共 62,208 个顶点，可放入近景的 73,984 个顶点槽。
        int capacity = _resolution == Steps / 4 ? MaxProjectionTiles :
            Laboratory != null && _resolution == Steps / 2 ? 3 * BatchSize : BatchSize;
        if (_count == capacity)
            Flush(renderer);
        _patches[_count++] = new PatchInput(sea, tx, ty, topX, topY, size, tile, shore);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void Project(int slot)
    {
        var (sea, tx, ty, topX, topY, size, tile, shore) = _patches[slot];
        var h = sea.MovingSurface;
        var n = _resolution;
        var step = Steps / n;
        var px = size / n;
        var vertex = slot * (n + 1) * (n + 1);
        var warp = 6f / sea.Amplitude;
        var foamWarp = 3.2f / sea.Amplitude;
        var wind = sea.WindActivity;
        bool hasCaps = false;
        var patch = sea.Wakes.Tile(tx, ty);
        int cell = ty * WeatherLabMap.WorldSize + tx;
        Bottom floor;
        Habitat habitat;
        if (Laboratory != null && _bedCache != null)
            _bedCache.Terrain(this,Laboratory,cell,tx,ty,tile,out floor,out habitat);
        else
        {
            floor = FloorPatch(tx,ty,tile);
            habitat = HabitatAt(tx,ty);
        }
        Span<int> nearby = stackalloc int[Math.Min(64, _submarines.Count)];
        int count = NearbySubmarines(tx, ty, nearby);
        var ice=ShelfIce==null?null:Floor?.Ice;
        float ia=ice?.Cover(tx,ty)??0,ib=ice?.Cover(tx+1,ty)??0,
            ic=ice?.Cover(tx,ty+1)??0,id=ice?.Cover(tx+1,ty+1)??0;
        bool cold=ice?.Cold(tx,ty)==true;
        bool frozen=ia+ib+ic+id>0 && (shore!=null || tile.Kind!=WaterKind.None);
        _habitats[slot]=habitat.Flags|(frozen?16:0);
        var lab=Laboratory;
        bool storm = sea.DepthSwellActive;
        bool stormSea = storm && lab != null && !lab.Inland(tx,ty);
        int basin=0;
        if(lab!=null)basin=lab.Id[slot]=lab.Tile(ty*WeatherLabMap.WorldSize+tx);
        _offshore[slot] = false;
        if (_gpuFrame && shore == null && patch == null && count == 0 && !frozen &&
            !floor.Active && habitat.Flags == 0 && basin < LabFloor.Plain && tile.ChannelEdges == 0 &&
            !lab!.Inland(tx,ty))
        {
            float minDepth = basin == 0 ? 13.1f : 5f;
            if (tile.Top >= minDepth && tile.Right >= minDepth && tile.Left >= minDepth && tile.Bottom >= minDepth)
            {
                _offshore[slot] = true;
                return;
            }
        }
        // 原始水深决定风暴增幅。陆架及岸墙修正后的水深用于着色，二者不能混用。
        using var lease = lab is { Optics:true, Atlas:false } && _bedCache != null
            ? _bedCache.Acquire(tx,ty,n) : default;
        var cache = lease.Entry;
        bool reuse = cache?.Cell == cell;
        if (!reuse && cache != null) cache.Cell = -1;
        bool inland = lab != null && lab.Inland(tx,ty);
        int cacheIndex = 0;
        var offshore = MathF.Min(MathF.Min(tile.Top, tile.Bottom), MathF.Min(tile.Right, tile.Left)) >= 4f;
        for (var j = 0; j <= n; j++)
            for (var i = 0; i <= n; i++)
            {
                var p = SeaWaves.Index(tx * Steps + i * step, ty * Steps + j * step);
                float fracX = i/(float)n, fracY = j/(float)n;
                var stored = reuse ? cache!.Points[cacheIndex] : default;
                var depth = reuse ? stored.Depth : tile.Depth(fracX,fracY);
                float rawDepth = depth;
                float baseLevel = reuse ? stored.Sounding : stormSea || cache != null ? lab!.Sounding(tx,ty,fracX,fracY,depth) : 0;
                float sounding = stormSea ? baseLevel : 0;
                float gain = !storm ? 1f : lab != null ? sea.GainAtSounding(sounding)
                    : sea.StormGain(Floor, tx, ty, i/(float)n, j/(float)n, depth);
                // 只放缓宽滩浅水的色阶与浪高。格子共角权重保持陆海交界连续。
                float shelf = reuse ? stored.Shelf : floor.Active ? floor.Shelf(fracX,fracY) : 0;
                var damp = (offshore ? 1f : Saturate(depth * 1.65f))*(1-.54f*shelf);
                if(frozen)
                {
                    float cover=float.Lerp(float.Lerp(ia,ib,i/(float)n),float.Lerp(ic,id,i/(float)n),j/(float)n);
                    float wet=Smooth((depth+.14f)*2.4f);
                    if(shore!=null)
                    {
                        var coast=shore[j*step*(Steps+1)+i*step];
                        wet=float.Lerp(wet,Smooth((coast.Distance+.125f)*3.4f),coast.Weight);
                    }
                    float amount=Smooth((cover+.24f*_bed[p]-.37f)*8f)*wet;
                    damp*=1-.97f*amount;
                    float sx=tx+i/(float)n,sy=ty+j/(float)n;
                    _iceLayer[vertex]=new((sx-sy)/12,(sx+sy)/12,amount,143+110*Smooth((cover-.38f)*2.1f));
                }
                depth=float.Lerp(depth,MathF.Min(depth,.49f+depth*.29f),shelf);
                // 用世界坐标锁住纹理，跨格、跨缩放等级时保持同一采样位置。
                var x = tx * Steps + i * step;
                var y = ty * Steps + j * step;
                ref readonly var sample = ref _light[p];
                var layer = sea.LayerAt(x, y, h[p]);
                var wake = patch?.Sample(i / (float)n, j / (float)n) ?? default;
                var height = SeaWaves.CombineHeight(layer.Height, wake.Height, gain);
                var edge = shore == null ? default : shore[(j * step) * (Steps + 1) + i * step];
                var swash = shore == null ? default : sea.ShoreAt(x / (float)Steps, y / (float)Steps,
                    edge.Distance, edge.Weight, edge.Exposure, height);
                float exposed = 0;
                if (shore != null)
                {
                    exposed = swash.Coverage * Smooth((.14f - swash.Reach) * 5f);
                    exposed *= 1f-edge.Wall;
                    damp *= 1f - exposed;
                    depth=MathF.Max(depth,.45f*edge.Wall*edge.Water);
                }
                Vector2 point = new(x / (float)Steps, y / (float)Steps);
                var disturbance = count > 0 ? Disturbance(point, nearby[..count], _bed[p]) : default;
                float shortWave = Math.Clamp(wake.Ripple, -.95f, .95f);
                height += disturbance.Lift + .050f * shortWave;
                var lift = height * SeaWaves.HeightScale * size * damp;
                var offset = h[SeaWaves.Index(x + 9, y)];
                var u = ((x - y) * 2.5f + offset * warp) / DetailSize;
                var v = ((x + y) * 1.25f + height * warp - _drift) / DetailSize;
                // 漂沫独立采样，保留浪尖破碎后的尺寸、流速和消散时间。
                var foamU = ((x - y) * 4f + offset * foamWarp) / FoamSize;
                var foamV = ((x + y) * 2f + height * foamWarp - _foamDrift) / FoamSize;
                // 陡浪顶向前探出，波谷保持原位；沿水深衰减，避免浪舌越过岸边。
                if (lab is { Optics:true })
                {
                    sounding = reuse ? stored.FinalSounding :
                        cache != null && rawDepth == depth ? baseLevel : lab.Sounding(tx,ty,fracX,fracY,depth);
                    float cover = reuse ? stored.Cover : lab.GroundCoverage(tx,ty,fracX,fracY,depth,sounding);
                    lab.Ground[vertex] = new(tx-ty+fracX-fracY, tx+ty+fracX+fracY-2*WeatherLabMap.Center,
                        cover*(1-Saturate(sample.Cap*1.4f)),inland ? -1 : Saturate(sounding*4.1f));
                    if (!reuse && cache != null)
                    {
                        // 沿岸、深海边缘和观测点互斥，同一字段保存各自的固定权重。
                        float local = basin == 0 && depth<13.1f && depth>.24f
                            ? lab.CoastVisibility(tx,ty,fracX,fracY,depth) :
                            basin == LabFloor.Lip ? lab.RimDistance(tx,ty,fracX,fracY) :
                            basin > 0 && basin < LabFloor.Plain ? lab.LocalOpacity(tx,ty,fracX,fracY) : 0;
                        stored = new StaticPoint { Depth=rawDepth,Shelf=shelf,Sounding=baseLevel,
                            FinalSounding=sounding,Cover=cover,Local=local };
                        cache.Points[cacheIndex] = stored;
                    }
                }
                else sounding = 0;
                cacheIndex++;
                if(basin==LabFloor.Gyre){
                    var site=WeatherOceanSite.Sites[29-8];
                    var flow=CurrentField.Sample(point.X-point.Y-site.U+4,point.X+point.Y-2*WeatherLabMap.Center-site.V+2,
                        sea.Time,CurrentField.BlackEye,_bed[p],height);
                    lift-=size*flow.Drop;u+=flow.Shear.X;v+=flow.Shear.Y;
                    lab!.Layer[vertex]=new(flow.Local,(1-Saturate(sample.Cap))*Smooth((depth-1)*.56f),0);
                }
                else if(basin==LabFloor.Lip)
                    lab!.EdgeSample(vertex,point.X,point.Y,i/(float)n,j/(float)n,tx,ty,depth,sample.Cap,
                        cache != null ? stored.Local : lab.RimDistance(tx,ty,fracX,fracY));
                else if(basin!=0)lab!.Sample(basin,vertex,point.X,point.Y,depth,_bed[p],offset,height,sample.Cap,sea.Time,sounding,
                    cache != null ? stored.Local : lab.LocalOpacity(tx,ty,fracX,fracY));
                var curl = sample.Lip * layer.Group * damp * size * .083f;
                var levelY = topY + (i + j) * px * .5f + curl * .32f;
                var screenX = topX + (i - j) * px - curl;
                var screenY = levelY - lift;
                var screenZ = (levelY + lift / 3f - _center) / (_center + 2048f);
                var color = sample.Deep;
                // 让浪群里的局部高点先破碎，降低相邻周期在同一时刻泛白的概率。
                var cap = sample.Cap == 0f ? 0f : sample.Cap * Saturate((layer.Group - .52f) * 1.92f
                    + wind * (3.6f * (layer.Height - h[p]) + 1.9f * layer.Ripple));
                var opacity = offshore ? 255f : float.Lerp(_edgeOpacity, 255f, Saturate(depth * 3f));
                if (depth < 4f)
                {
                    cap *= Saturate(depth * 1.6f);
                    var t = Saturate(1f - depth * 0.25f);
                    var visibility = t * t * (2.5f - 1.5f * t);
                    var sand = Saturate(1f - depth * 0.61f);
                    sand *= sand * sample.Sand;
                    var r = float.Lerp(color & 255, sample.R, visibility) + 52f * sand;
                    var g = float.Lerp((color >> 8) & 255, sample.G, visibility) + 32f * sand;
                    var b = float.Lerp(color >> 16, sample.B, visibility) + 19f * sand;
                    var line = 0.18f + 0.07f * sea.Tide + 0.65f * height;
                    var wash = Saturate(sample.Surf) * Saturate(1f - MathF.Abs(depth - line) * 8f);
                    if (shore != null)
                    {
                        var weight = swash.Coverage;
                        var dist = edge.Distance;
                        var pulse = swash.Pulse;
                        var reach = swash.Reach;
                        // 最浅处透出砂砾。退潮时只留一层水膜，向海逐渐遮住海床。
                        var film = Saturate((reach + 0.10f) * 5.3f) * (0.49f + 0.51f * Saturate(reach * 1.6f));
                        if(DetailedBanks)
                        {
                            // 暴雨扩大冲刷带，积雪压低碎浪。浅处透出与岸边连续的砂砾。
                            film*=1-.30f*Saturate(1-reach*1.44f);
                            film+=Saturate((reach+.17f)*4f)*Saturate(.37f-reach)*ShoreRain*.34f;
                        }
                        opacity = float.Lerp(tile.OnBank || tile.Kind == WaterKind.None ? 0 : opacity, film * 255f, weight);
                        var lace = Saturate(0.39f + 0.64f * sample.Surf + 0.29f * pulse
                            + 0.7f * _bed[p] + 0.19f * sea.Strength);
                        var lip = Saturate(1.16f - MathF.Abs(reach - 0.085f) * 9f);
                        var backwash = Saturate(1f - MathF.Abs(reach - 0.24f - height * 0.44f) * 9f);
                        if(DetailedBanks)
                        {
                            var foamBreak=Saturate(.56f+1.1f*_bed[p]+.35f*sample.Surf+.21f*pulse);
                            lace=Saturate(lace*(.62f+.52f*foamBreak)+.22f*foamBreak+.12f*ShoreRain);
                            var crust=weight*ShoreSnow*Saturate(.83f-3.3f*MathF.Abs(dist+.04f)+.68f*_bed[p]);
                            r=float.Lerp(r,154,crust); g=float.Lerp(g,174,crust); b=float.Lerp(b,193,crust);
                            opacity=MathF.Max(opacity,crust*231f);
                            lace*=1-.72f*crust;
                            backwash*=.75f+.55f*foamBreak;
                        }
                        float ebb = Saturate(-sea.TideRate * 21f);
                        wash = float.Lerp(wash, lace * (lip + (0.32f + .24f * ebb) * backwash), weight);
                        opacity = MathF.Max(opacity, 235f * weight * lip * lace);
                        var shallows = weight * Saturate(1 - depth * 1.4f) * Saturate(reach * 1.9f);
                        r -= 39 * shallows;
                        g -= 21 * shallows;
                        b -= 13 * shallows;
                        if(edge.Wall>0)
                        {
                            // 陡壁下的水色来自同一张水面。在共用边界两侧使用相同的遮罩，
                            // 防止露出底图或将可退潮的沙滩画上桥面。
                            float open=Smooth((edge.Water-.24f)*2.35f);
                            opacity=float.Lerp(opacity,255f*open,edge.Wall);
                            wash=float.Lerp(wash,.24f*lace*Smooth(1f-MathF.Abs(edge.Water-.54f)*4),edge.Wall);
                        }
                    }
                    var foam = shore == null ? _shoreFoam : 1f;
                    cap = MathF.Max(cap, wash * .73f * foam);
                    color = Pack(float.Lerp(r, 211f - 34f * foam, wash),
                        float.Lerp(g, 223f - 11f * foam, wash), float.Lerp(b, 216f - foam, wash));
                }
                // 同一航迹同时影响水位、明暗和碎沫；没有航迹的水格不做尾流着色。
                var churn = patch is null ? 0f : Saturate(wake.Foam * damp);
                if (churn > .001f)
                {
                    churn *= Saturate(.82f + sample.Surf * .16f + .18f * _bed[p]);
                    cap = MathF.Max(cap, churn);
                }
                var shine = .5f + damp * (19f * (height - h[p]) + 22f * layer.Ripple + 56f * wake.Height);
                color = Pack((color & 255) + shine + 47f * churn,
                    ((color >> 8) & 255) + shine + 76f * churn, (color >> 16) + shine + 78f * churn);
                if(floor.Active || depth>4f)
                    color = BedColor(floor, i/(float)n, j/(float)n, color, depth, _bed[p], offset, ref cap);
                if (count > 0)
                {
                    cap = MathF.Max(cap, disturbance.Foam * damp);
                    color = Refract(color, point, depth, sea.Time, disturbance.Light, disturbance.Halo);
                }
                if(lab is {Optics:true} && depth>3.6f)
                    color=LabFloor.Surface(color,sounding,depth,cap);
                if(lab is {Optics:true} && basin==0 && depth<13.1f && depth>.24f)
                    color=lab.CoastColor(tx,ty,fracX,fracY,depth,_bed[p],offset,cap,color,
                        cache != null ? stored.Local : lab.CoastVisibility(tx,ty,fracX,fracY,depth));
                if(cold && depth<5f)
                {
                    float chill=Smooth((5f-depth)*.36f);
                    color=Pack((color&255)*(1-.28f*chill),((color>>8)&255)*(1-.15f*chill),(color>>16)+6*chill);
                }
                // 碎光取自水面本身，只有受压较强的局部波峰带少量碎沫。
                if (shortWave != 0)
                {
                    float glint = Saturate(.66f + .38f * _bed[p] + .25f * sample.Surf + 3f * layer.Ripple);
                    float light = shortWave * damp;
                    float crest = MathF.Max(0, light) * glint;
                    float shade = MathF.Min(0, light);
                    color = Pack((color & 255) + 67*crest + 29*shade,
                        ((color >> 8) & 255) + 84*crest + 42*shade, (color >> 16) + 87*crest + 48*shade);
                    cap = MathF.Max(cap,.32f * MathF.Max(0,crest-.10f));
                }
                var alpha = Channel(cap * opacity);
                if(habitat.Flags!=0)
                    ApplyHabitat(habitat,vertex,x,y,i/(float)n,j/(float)n,depth,_bed[p],height,offset,
                        sea.Time,cap,sea.Strength,ref color);
                if (exposed > 0)
                {
                    // 原版水格下方仍有蓝色底图。露出的浅滩用固定的砂砾纹理覆盖，
                    // 陆侧保留原地貌，只叠一层会慢慢干掉的湿痕。
                    float bed = Smooth((edge.Distance + .52f + .13f * _bed[p]) * 1.9f);
                    float wet = Saturate(swash.Wetness + .32f * _bed[p]);
                    float beach = exposed * float.Lerp(.36f * wet, 1f, bed);
                    float grain = 18f * _bed[p] + 22f * _bed[SeaWaves.Index(7*x, 7*y)];
                    float r = 147f - 37f * wet + grain;
                    float g = 133f - 22f * wet + grain;
                    float b = 111f - 11f * wet + grain;
                    float water = opacity * (1f - exposed);
                    float sand = 255f * beach;
                    opacity = Math.Min(255f, water + sand);
                    float mix = sand / MathF.Max(1f, opacity);
                    color = Pack(float.Lerp(color & 255, r, mix), float.Lerp((color >> 8) & 255, g, mix),
                        float.Lerp(color >> 16, b, mix));
                    u = float.Lerp(u, (x-y)*2.5f / DetailSize, mix);
                    v = float.Lerp(v, ((x+y)*1.25f - _drift) / DetailSize, mix);
                    alpha = Channel(alpha * (1f - exposed));
                }
                if (Clouds != null && exposed < .99f)
                {
                    float solar = Clouds.WaterResponse(screenX, screenY);
                    float delta = solar*(sample.Specular+MathF.Max(0,sample.Surf-.24f)*28f)*(1-exposed);
                    if (MathF.Abs(delta) >= .5f)
                        color = Pack((color&255)+delta, ((color>>8)&255)+delta*.94f, (color>>16)+delta*.74f);
                }
                if (!_gpuCaps) hasCaps |= alpha > 0;
                _vertices[vertex++] = new WaterVertex(screenX, screenY, screenZ, u, v,
                    color | (uint)opacity << 24, foamU, foamV, 0x00fff8e4u | (alpha << 24));
            }
        if (!reuse && cache != null) cache.Cell = cell;
        if (_gpuFrame) PackSpecial(slot);
        if (!_gpuCaps) _capLengths[slot] = hasCaps ? CollectCaps(slot, n) : 0;
    }

    public void Flush(SpriteRenderer renderer)
    {
        if (_count == 0) return;
        _gpuCaps = _resolution >= 8 && renderer.PrepareGpuFoam();
        if (_gpuFrame)
        {
            _gpuCaps = true;
            Array.Clear(_specialCount);
        }
        // 每块水格独占一个顶点区间，泡沫索引按原先的水格顺序合并，避免透明层顺序变化。
        // 浅滩和航迹的计算比深海更多。分成较小的块，让空闲线程继续领取后面的水格。
        int parts = Math.Clamp(_count * _grid.VerticesPerTile / 1024, 1, Workers.MaxDegreeOfParallelism * 4);
        if (parts == 1)
        {
            for (int i = 0; i < _count; i++) Project(i);
        }
        else System.Threading.Tasks.Parallel.For(0, parts, Workers, k =>
        {
            for (int i = _count * k / parts; i < _count * (k + 1) / parts; i++) Project(i);
        });
        // 仍以 256 格为一组依次提交水面、白沫和海床，保留透明混合顺序。
        int perTile = _grid.IndicesPerTile;
        for (int first = 0; first < _count; first += BatchSize)
        {
            int count = Math.Min(BatchSize, _count - first);
            int capCount = 0;
            for (int i = first; !_gpuCaps && i < first + count; i++)
            {
                int length = _capLengths[i], source = i * perTile;
                if (length != 0 && source != capCount)
                    Array.Copy(_capFaces, source, _capFaces, capCount, length);
                capCount += length;
            }
            _computed = _gpuFrame && _specialCount[first / BatchSize] < count;
            if (!_computed && first != 0)
                Array.Copy(_vertices, first * _grid.VerticesPerTile, _vertices, 0, count * _grid.VerticesPerTile);
            if (_computed) DrawOffshore(renderer, first, count);
            else if (_gpuCaps) renderer.DrawGpuWater(_grid, count, _vertices, _shortWaves!, _spindrift!);
            else renderer.DrawWaterGrid(_grid, count, _vertices, _shortWaves!, _spindrift!, _capFaces, capCount);
            DrawSeabed(renderer, first, count);
            if(Laboratory!=null)DrawLabFloor(renderer,first,count,_patches[first].Sea.Time);
        }
        Array.Clear(_patches, 0, _count);
        _count = 0;
    }
}
#endif







