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
    private float _windActivity;
    private bool _onlyInland;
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
    private Texture? _surfaceMap;
    private float _patternLace=-1;
    private void SelectFoamPattern(float lace)
    {
        if(lace==_patternLace)return;
        _patternLace=lace;
        _patterns=null;
        _spindrift?.Dispose();
        _spindrift=null;
        _surfaceMap?.Dispose();
        _surfaceMap=null;
    }
    private System.Threading.Tasks.Task<(byte[] Detail, byte[] Foam, byte[]? Combined)>? _patterns;

    private (byte[],byte[],byte[]?) BuildPatterns(bool lab,float lace)
    {
        var detail = BuildShortWaves();
        var combined = lab ? new byte[FoamSize*FoamSize*4] : null;
        return (detail,BuildFoam(lace,combined,detail),combined);
    }

    public void PreparePatterns(bool lab = false,bool ocean = false)
    {
        _marine=ocean;
        PrepareSeabed();
        var material=SurfMaterial.Select(OceanOptics.Config,GraphicsQuality.Active);
        SelectFoamPattern(material.Lace);
        if (_spindrift == null && _patterns == null)
        {
            _patterns = System.Threading.Tasks.Task.Run(() =>
            {
                if(material.Light>0)_=WaterLens.FilmPattern;
                if(ocean)
                {
                    _=OceanPrint.Relief;
                    if(OceanOptics.Config.EbbDetail>0)_=OceanPrint.Ebb;
                    if(material.Light>0)_=StrandMaterial.Ridges;
                }
                return BuildPatterns(lab || ocean,material.Lace);
            });
        }
    }

    private float _lagoon;
    private bool _marine, _painted, _printedSand;
    internal bool UsesSurface => Fresh!=null || _painted;
    private void UploadPatterns()
    {
        UploadSeabed();
        SelectFoamPattern(_surf.Lace);
        float lagoon=_marine ? OceanOptics.Config.LagoonLight : 0;
        bool relief=lagoon>0 && OceanOptics.Config is {Stage:2,SandTransmission:>0} &&
            GraphicsQuality.Active.Allows(QualityLevel.Medium);
        if(_printedSand!=relief)
        {
            _printedSand=relief;
            _surfaceMap?.Dispose(); _surfaceMap=null;
        }
        if(lagoon!=_lagoon)
        {
            _lagoon=lagoon;
            _painted=false;
            _shortWaves?.Dispose(); _shortWaves=null;
            _surfaceMap?.Dispose(); _surfaceMap=null;
        }
        bool combined = Laboratory is {Style.Stage: > 0} || Laboratory==null && (Fresh!=null || lagoon>0);
        if (_shortWaves != null && _spindrift != null && (!combined || _surfaceMap != null)) return;
        var (detail, foam, optics) = _patterns != null
            ? _patterns.GetAwaiter().GetResult() : BuildPatterns(combined,_surf.Lace);
        if(combined && optics==null) (_,_,optics)=BuildPatterns(true,_surf.Lace);
        if(_lagoon>0) ShapeWavelets(detail,null,_lagoon);
        if (combined && _surfaceMap==null)
        {
            var brush=lagoon>0 ? OceanPrint.Relief : null;
            _painted=brush!=null;
            var sand=brush!=null && relief ? StrandMaterial.Ridges : null;
            _surfaceMap=brush==null ? Texture.FromTiledPixels(FoamSize,FoamSize,optics!) :
                Texture.FromTiledPixels(OceanPrint.Width,OceanPrint.Height,OceanPrint.Compose(optics!,brush,sand,OceanPrint.Ebb));
        }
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
        Begin(sea, 2f, true, height, BatchSize,ActiveFresh);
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
    public void Begin(SeaWaves sea, float zoom, bool originalMap, int height, int visible = 0,
        InlandField? inland=null, bool onlyInland = false)
    {
        _visibleFresh=inland;
        _shoreSpray.Clear();
        if (Laboratory != null || Floor != null) _bedCache ??= new BedCache();
        _onlyInland=onlyInland;
        _center = height * .5f;
        _drift = sea.Time * 2.4f % DetailSize;
        var style = OceanOptics.Config;
        sea.Surf=style.Surf;
        _surf=SurfMaterial.Select(style,GraphicsQuality.Active);
        UploadPatterns();
        _filmPattern=_surf.Light>0 && SunStrength>0 ? WaterLens.FilmPattern : null;
        _foamDrift = sea.Time * (2.1f * style.FoamDrift) % FoamSize;
        _edgeOpacity = originalMap ? 24f : 174f;
        var n = Laboratory != null ? LabSteps(zoom, visible, _resolution, Laboratory.Moving)
            : zoom >= 1.15f ? Steps : zoom >= 0.7f ? Steps / 2 : Steps / 4;
        sandDetail=GraphicsQuality.Active.Allows(QualityLevel.Medium) ? Smooth((zoom-.7f)*2.1f) : 0;
        strandStrength=basinMap!=null && Laboratory==null && !onlyInland && optics.Cold==0
            ? StrandMaterial.Strength : 0;
        strandRidges=strandStrength>0 && sandDetail>0 ? StrandMaterial.Ridges : null;
        // 只在能看到海面时更新余沫。平移和缩放保持同一片水面的状态。
        // Preserve the last real sea timestamp. On return the froth decays by
        // all elapsed simulation time, not just the last freshwater frame.
        if (_onlyInland)
        {
            _gpuFrame=false;
            _waveSent=false;
            if (_resolution!=n)
            {
                _grid=WaterGrid.Get(n);
                _resolution=n;
                _previousTime=float.PositiveInfinity;
            }
            return;
        }
        var dt = sea.Time - _previousTime;
        var wind = _windActivity = sea.WindActivity;
        var direction = sea.SurfaceWind;
        float rough = wind * Smooth((sea.Strength - SeaWaves.TargetStrength(WeatherType.Clear, 0f)) / .78f);
        // 速度使用每秒移动的原始网格采样数，与屏幕缩放无关。
        var velocity = new Vector2(-3.4f, 3.4f) * (1 - wind) + direction * (6f + 6f * rough);
        var transport = new FoamTransport(_resolution, dt, velocity * style.FoamDrift, rough);
        _previousTime = sea.Time;
        // 静浪只留原有浅水色，随浪势平滑引入破碎泡边，避免晴天叠加两层高光。
        _shoreFoam = Smooth((sea.Strength - SeaWaves.TargetStrength(WeatherType.Clear, 0f)) / .32f);
        if (_resolution != n)
        {
            _grid = WaterGrid.Get(n);
            _resolution = n;
        }
        var step = Steps / n;
        _finish=SeaFinish.Capture(sea,style,GraphicsQuality.Active,SunStrength,zoom,n/(float)Steps);
        _gpuFrame = Laboratory is { Gpu: true, Optics: true } active && visible >= 1600 &&
            (!active.Atlas || active.Exhibit.V >= -288);
        _waveSent = false;
        if (_gpuFrame) PrepareSpecialWater();
        var slopeScale = 0.5f * SeaWaves.HeightScale * n;
        var fine = MathF.Sqrt(n / (float)Steps) / sea.Amplitude;
        var clarity = 1f - 0.72f * sea.Strength;
        const float exposure = 255f / DetailMean;
        // 每行只读上一帧泡沫，写入独立区间。所有分区完成后再交换双缓冲。
        _ = sea.MovingSurface; // 在窗口线程完成惰性更新，工作线程只读。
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
                    if (style.Whitecaps > 0 && z > crestStart)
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
                        // 尖峰先碎，较宽的陡浪沿前缘翻卷。短波改变断口，平坡和背风面少泛白。
                        float face = -dx * direction.X - dy * direction.Y;
                        float spill = Smooth(.34f * curvature + 1.8f * crest + .65f * face - .15f);
                        float crestHeight = Smooth((z - crestStart) * crestGain);
                        float lace = Saturate(.79f + .31f * wavelet + .28f * detail + .20f * face);
                        float crown = MathF.Max(ridge * lace, spill * (.48f + .30f * lace));
                        breaking = float.Lerp(ridge, crown, rough) * crestHeight;
                    }
                    // 余沫随风漂散，进入波谷后降低可见度。强度只在输出时乘一次。
                    float trail = style.Whitecaps > 0 ? transport.Sample(_froth, x, y) : 0;
                    _nextFroth[p] = MathF.Max((.68f + .10f * rough) * breaking, trail);
                    float veil = Saturate(.69f + .53f * detail + .22f * wavelet
                        + rough * (.34f * cross + .26f * z));
                    var cap = Saturate(style.Whitecaps * MathF.Max(breaking, trail * veil));
                    var lip = z <= .21f ? 0f : Smooth((z - .21f) * 3.3f) * Smooth((dy - dx + .11f) * 1.85f);
                    if (cap < .005f) cap = 0;
                    var red = 36f + optics.Deep.X + 14f * z + 60f * light + glint;
                    var green = 65f + optics.Deep.Y + 25f * z + 73f * light + glint;
                    var blue = 82f + optics.Deep.Z + 21f * z + 79f * light + glint;
                    // 浪尖下方呈现含气海水的淡青色，最亮的白色留给细碎泡边。
                    red = float.Lerp(red, 93f, cap * .52f);
                    green = float.Lerp(green, 161f, cap * .52f);
                    blue = float.Lerp(blue, 174f, cap * .52f);
                    // 交叉波面在浅水沙底聚光，风浪越大越难看清海床。
                    var caustic = Saturate(1f - 14f * MathF.Abs((detail + cross) * fine + _bed[p] * 0.23f));
                    var bed = clarity * optics.BedContrast * (19f * _bed[p] + 8f * caustic * caustic);
                    var through = (1f - cap) * (1f - 0.32f * sea.Strength);
                    var shelfR = (optics.Shelf.X + bed) * through;
                    var shelfG = (optics.Shelf.Y + 0.83f * bed - 12f * light) * through;
                    var shelfB = (optics.Shelf.Z + 0.58f * bed - 18f * light) * through;
                    _light[p] = new Sample(glint*exposure, Pack(red * exposure, green * exposure, blue * exposure),
                        (red + shelfR) * exposure, (green + shelfG) * exposure, (blue + shelfB) * exposure,
                        through * (1f + _bed[p] * 0.25f) * exposure, 0.17f + 0.62f * wavelet + 1.65f * z, cap, lip);
                    if (_gpuFrame)
                    {
                        ref readonly var c = ref _light[p];
                        _carrier[row*rows+x/step] = new(z, h[SeaWaves.Index(x + 9,y)], c.Specular, c.Deep, c.Surf, cap, lip, _bed[p]);
                    }
                }
        });
        (_froth, _nextFroth) = (_nextFroth, _froth);
    }

    private readonly record struct PatchInput(SeaWaves Sea, int X, int Y, float Left, float Top, float Size,
        WaterTile Tile, Shoreline.Point[]? Shore)
    {
        internal int QuaySlant { get; init; }
    }
    // 远景每格只需 25 个顶点。复用近景顶点区，一次并行投影至多八批，仍按原批次绘制。
    private const int MaxProjectionTiles = 8 * BatchSize;
    private readonly PatchInput[] _patches = new PatchInput[MaxProjectionTiles];

    // 遭遇战与其他海面共用顶点区。8 级每次投影 3 批共 62,208 个顶点，仍按 256 格提交。
    internal static int ProjectionCapacity(int steps) =>
        steps == Steps / 4 ? MaxProjectionTiles : steps == Steps / 2 ? 3 * BatchSize : BatchSize;

    public void Cell(SpriteRenderer renderer, SeaWaves sea, int tx, int ty,
        float topX, float topY, float size, WaterTile tile, Shoreline.Point[]? shore, int quaySlant=0)
    {
        if (_count == ProjectionCapacity(_resolution))
            Flush(renderer);
        _patches[_count++] = new PatchInput(sea, tx, ty, topX, topY, size, tile, shore) { QuaySlant=quaySlant };
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void Project(int slot)
    {
        var (sea, tx, ty, _, _, _, tile, shore) = _patches[slot];
        _impactSites[slot]?.Clear();
        if (_gyre is {} overlay) overlay.Visible[slot]=false;
        var patch = sea.Wakes.Tile(tx, ty);
        Span<int> nearby = stackalloc int[Math.Min(64, _submarines.Count)];
        int count = NearbySubmarines(tx, ty, nearby);
        var fresh = _visibleFresh?.SurfaceReach(tx,ty,_patches[slot].QuaySlant) ?? default;
        if(fresh.Full && (Laboratory!=null || basinMap==null))
        {
            ProjectFresh(slot,_patches[slot],fresh,nearby[..count],patch,default);
            return;
        }
        int cell = ty * WeatherLabMap.WorldSize + tx;
        Bottom floor;
        Habitat habitat;
        if (_bedCache != null)
            _bedCache.Terrain(this,Laboratory,cell,tx,ty,tile,out floor,out habitat);
        else
        {
            floor = FloorPatch(tx,ty,tile);
            habitat = HabitatAt(tx,ty);
        }
        if(fresh.Full)
        {
            ProjectFresh(slot,_patches[slot],fresh,nearby[..count],patch,
                floor.Sand*OceanOptics.Config.SandTransmission);
            return;
        }
        var polar=Floor?.Ice;
        var ice=ShelfIce==null?null:polar;
        float ia=ice?.Cover(tx,ty)??0,ib=ice?.Cover(tx+1,ty)??0,
            ic=ice?.Cover(tx,ty+1)??0,id=ice?.Cover(tx+1,ty+1)??0;
        bool snow=polar?.Cold(tx,ty)==true;
        bool frozen=ia+ib+ic+id>0 && (shore!=null || tile.Kind!=WaterKind.None);
        var cover = new IcePatch(new(ia,ib,ic,id), ice!=null && snow, snow && shore!=null && !fresh.Active, frozen);
        _habitats[slot]=habitat.Flags|(frozen?16:0);
        bool deep = MathF.Min(MathF.Min(tile.Top, tile.Bottom), MathF.Min(tile.Right, tile.Left)) >= 4f;
        if (deep && Laboratory == null && shore == null && !fresh.Active && patch == null &&
            count == 0 && !floor.Active && _habitats[slot] == 0)
            ProjectGrid<OpenWater>(slot, default, null, fresh, floor, habitat, cover, deep);
        else
            ProjectGrid<MixedWater>(slot, nearby[..count], patch, fresh, floor, habitat, cover, deep);
    }

    // Only natural theatres supply the soil/basin field. On mixed maps leave
    // the city and the entire volcanic material footprint in their own palette.
    private Vector4 MarineSky(int x,int y)
    {
        if (basinMap == null || Laboratory != null) return Vector4.Zero;
        if (basinMap.VolcanicSoil == null) return Vector4.One;
        static float Corner(int i,int j) => TemperateHd.Chunk.MeadowExtent((i-j)*30,(i+j)*30);
        return new(Corner(x,y),Corner(x+1,y),Corner(x,y+1),Corner(x+1,y+1));
    }

    // Integrate the change of wavelength towards the polar edge. Both
    // phase and slope meet the original ice water there. Using the world
    // diagonal keeps adjacent tiles and different mesh resolutions aligned.
    private static float ShortWavePhase(float across,float stretch,float? polarLimit)
    {
        float phase=across*2.5f;
        if(stretch<=0)return phase;
        if(polarLimit is not float east)return across*(2.5f-stretch);
        const float width=4*Steps;
        float d=east-across;
        if(d<=0)return phase;
        return phase+stretch*(d>=width ? d-width*.5f : d*d*(.5f/width));
    }

    internal static float SurfWeight(Vector4 coast,float u,float v) =>
        float.Lerp(float.Lerp(coast.X,coast.Y,u),float.Lerp(coast.Z,coast.W,u),v);

    private readonly record struct IcePatch(Vector4 Corners, bool Cold, bool Bank, bool Frozen);
    private readonly struct OpenWater { }
    private readonly struct MixedWater { }

    // 两种值类型让 JIT 在同一套顶点公式中移除空水格不需要的岸滩和航迹分支。
    // 每帧按本格实际输入判断。相邻格只要有冰、尾流或地貌影响，仍走完整计算。
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void ProjectGrid<T>(int slot, ReadOnlySpan<int> nearby, WakeField.Patch? patch,
        in InlandField.Reach fresh, in Bottom floor, in Habitat habitat, in IcePatch ice, bool deep) where T : struct
    {
        bool plain = typeof(T) == typeof(OpenWater);
        var (sea, tx, ty, topX, topY, size, tile, bank) = _patches[slot];
        var shore = plain ? null : bank;
        var lab = plain ? null : Laboratory;
        int count = plain ? 0 : nearby.Length;
        bool frozen = !plain && ice.Frozen;
        bool cold = ice.Cold, iceBank = ice.Bank;
        float ia=ice.Corners.X,ib=ice.Corners.Y,ic=ice.Corners.Z,id=ice.Corners.W;
        var dryShore=iceBank?SnowBank.DryShore:optics.DryShore;
        var dampShore=iceBank?SnowBank.Damp:optics.Damp;
        var n = _resolution;
        var step = Steps / n;
        var px = size / n;
        var vertex = slot * (n + 1) * (n + 1);
        var warp = 6f / sea.Amplitude;
        var foamWarp = 3.2f / sea.Amplitude;
        var wind = _windActivity;
        float shoreBreak=shore==null ? 0 : OceanOptics.Config.ShoreBreak;
        bool hasCaps = false;
        var h = sea.MovingSurface;
        int cell = ty * WeatherLabMap.WorldSize + tx;
        bool storm = sea.DepthSwellActive;
        bool stormSea = storm && lab != null && !lab.Inland(tx,ty);
        // The moving eye is an overlay. Never stamp a permanent ID into the seabed or its cache.
        var gyre=_gyre;
        var eye=gyre!=null ? Floor?.Gyre : null;
        bool inGyre=eye is {Strength:>0} && eye.TouchesCell(tx,ty) && shore==null && !fresh.Active;
        if(inGyre)gyre!.Visible[slot]=true;
        int basin=0;
        if(lab!=null)basin=lab.Id[slot]=lab.Tile(ty*WeatherLabMap.WorldSize+tx);
        _offshore[slot] = false;
        if (!plain && _gpuFrame && !inGyre && !fresh.Active && shore == null && patch == null && count == 0 && !frozen &&
            !floor.Active && habitat.Flags == 0 && (basin < LabFloor.Plain || basin == LabFloor.Lip) && tile.ChannelEdges == 0 &&
            !lab!.Inland(tx,ty) && (!lab.Atlas || lab.FullExhibit(tx,ty)))
        {
            float minDepth = lab.Atlas ? 15f : basin == 0 ? 13.1f : 5f;
            if (tile.Top >= minDepth && tile.Right >= minDepth && tile.Left >= minDepth && tile.Bottom >= minDepth)
            {
                _offshore[slot] = true;
                return;
            }
        }
        // 原始水深决定风暴增幅。陆架及岸墙修正后的水深用于着色，二者不能混用。
        // Atlas changes the local shelf fade. Cache each site's static corner weights
        // with a separate key, never its wind, wake, brightness or foam.
        int bedKey = lab is { Atlas:true } ? cell + lab.Exhibit.Stage * WeatherLabMap.WorldSize * WeatherLabMap.WorldSize : cell;
        using var lease = lab is { Optics:true } && _bedCache != null
            ? _bedCache.Acquire(tx,ty,n) : default;
        var cache = lease.Entry;
        bool reuse = cache?.Cell == bedKey;
        if (!reuse && cache != null) cache.Cell = -1;
        bool inland = lab != null && lab.Inland(tx,ty);
        // Classify the wave at its world vertex, not by the owner of the diamond.
        // Mixed cells retain the marine endpoint; MixEstuary blends the other end.
        var coast=shore!=null && inland ? lab!.SurfCorners(tx,ty) : Vector4.One;
        bool marineMap=HasMarineLight;
        var skyCorners=marineMap ? MarineSky(tx,ty) : Vector4.Zero;
        var sandCorners=floor.Sand*OceanOptics.Config.SandTransmission;
        float reliefGain=ShelfBars==null ? 0 : OceanOptics.Config.ShelfRelief;
        float coastClarity=skyCorners!=Vector4.Zero && !iceBank && !cold && !frozen ? strandStrength : 0;
        float strand=shore!=null || sandCorners!=Vector4.Zero ? coastClarity : 0;
        int? snowEdge=strandStrength>0 ? _matchSea?.SnowEdge : null;
        // Stretch the short wind streaks horizontally on natural water.
        // Anchor the phase at the existing ice boundary. A river mouth
        // keeps its marine endpoint until MixEstuary takes over.
        float stretch=Fresh?.Urban==true ? 0 : 1.36f*strandStrength;
        float? polarLimit=snowEdge*(Steps/30f);
        float clarity=1f-.72f*sea.Strength;
        // A single phase basis for the whole map. Never multiply an absolute
        // world coordinate by a local depth, tide or camera-dependent weight.
        bool painted=MappedSurface && _painted;
        float lagoon=_lagoon;
        float transmitted=lagoon*clarity*OceanOptics.Config.MarineTint;
        float ebbDetail=painted && !tile.Pond ? lagoon*OceanOptics.Config.EbbDetail*(1-ShoreSnow) : 0;
        // A single curvature lookup supplies both the legacy bed and the
        // clear coastal shelf. Keep sky, foam and the hull wash independent.
        float causticGain=SunStrength*_surf.Light*clarity*sandDetail;
        ref readonly var finish=ref _finish;
        var pools=plain ? default : basinMap?.BasinCorners(tx,ty) ?? default;
        int cacheIndex = 0;
        bool bedActive = !plain && floor.Active;
        float? tileGain = !storm ? 1f : lab == null ? sea.UniformStormGain(Floor, tx, ty, tile) : null;
        bool offshore = plain || deep;
        for (var j = 0; j <= n; j++)
        {
            int y = ty * Steps + j * step;
            float fracY = j / (float)n;
            for (var i = 0; i <= n; i++)
            {
                int x = tx * Steps + i * step;
                var p = SeaWaves.Index(x, y);
                float fracX = i / (float)n;
                var stored = reuse ? cache!.Points[cacheIndex] : default;
                var depth = reuse ? stored.Depth : tile.Depth(fracX,fracY);
                float rawDepth = depth;
                float baseLevel = reuse ? stored.Sounding : stormSea || cache != null ? lab!.Sounding(tx,ty,fracX,fracY,depth) : 0;
                float sounding = stormSea ? baseLevel : 0;
                float gain = tileGain ?? (lab != null ? sea.GainAtSounding(sounding)
                    : sea.StormGain(Floor, tx, ty, fracX, fracY, depth));
                // 只放缓宽滩浅水的色阶与浪高。格子共角权重保持陆海交界连续。
                float shelf = reuse ? stored.Shelf : bedActive ? floor.Shelf(fracX,fracY) : 0;
                var damp = (offshore ? 1f : Saturate(depth * 1.65f))*(1-.54f*shelf);
                var edge = shore == null ? default : shore[(j * step) * (Steps + 1) + i * step];
                float skyWeight=LakeWeight(skyCorners,fracX,fracY);
                float pool=LakeWeight(pools,fracX,fracY);
                float oceanShare=skyWeight*(1-pool);
                float marineArea=(shore!=null || sandCorners!=Vector4.Zero) ? oceanShare : 0;
                float marineWeight=marineArea*reliefGain;
                float strandMix=edge.Wall==0 ? strand*marineArea : 0;
                float snowMix=strandMix>0 && snowEdge is int east
                    ? Smooth(.5f+((x-y)*(30f/Steps)-east)/145f) : 0;
                float barHeight=marineWeight>0 ? SampleShelf(ShelfBars,x,y) : 0;
                if(shore!=null && marineWeight>0 && edge.Weight>0 && edge.Wall==0 && !iceBank)
                {
                    // Offset the visible tide only. Never mutate Shoreline patches used by the world.
                    float bend=marineWeight*edge.Weight*(1-Smooth(MathF.Abs(edge.Distance)*.83f));
                    edge=edge with { Distance=edge.Distance-bend*(.34f*barHeight+.10f*SampleShelf(ShelfRipples,x,y)) };
                }
                float surfOpen=1;
                if(frozen)
                {
                    float cover=float.Lerp(float.Lerp(ia,ib,fracX),float.Lerp(ic,id,fracX),fracY);
                    float wet=Smooth((depth+.14f)*2.4f);
                    if(shore!=null)
                    {
                        wet=float.Lerp(wet,Smooth((edge.Distance+.125f+.44f*_shoreIce)*3.4f),edge.Weight);
                        if(iceBank)cover=MathF.Max(cover,edge.Weight*Saturate(.96f-edge.Distance*1.8f)*_shoreIce);
                    }
                    // 同一个结冰场在涨落潮交界处向岸搭接，外缘渐碎，水路和碰撞仍由 PolarSea 管理。
                    float amount=Smooth((cover+.24f*_bed[p]-.37f+.17f*_shoreIce)*(8f-3.3f*_shoreIce))*wet;
                    damp*=1-.97f*amount;
                    surfOpen=1-amount;
                    float sx=tx+fracX,sy=ty+fracY;
                    _iceLayer[vertex]=new((sx-sy)/12,(sx+sy)/12,amount,143+110*Smooth((cover-.38f+.21f*_shoreIce)*2.1f));
                }
                if (shelf != 0) depth=float.Lerp(depth,MathF.Min(depth,.49f+depth*.29f),shelf);
                // 用世界坐标锁住纹理，跨格、跨缩放等级时保持同一采样位置。
                ref readonly var sample = ref _light[p];
                var layer = sea.LayerAt(x, y, h[p]);
                var wake = plain ? default : patch?.SampleGrid(i, j, n) ?? default;
                var height = SeaWaves.CombineHeight(layer.Height, wake.Height, gain);
                var swash = shore == null ? default : sea.ShoreAt(x / (float)Steps, y / (float)Steps,
                    edge.Distance, edge.Weight, edge.Exposure, height);
                float exposed = 0;
                SeaWaves.Breaker breaker=default;
                if (shore != null)
                {
                    if(shoreBreak>0)
                    {
                        float marine=inland ? SurfWeight(coast,fracX,fracY) : 1f;
                        if(fresh.Active)marine*=1-fresh.Sample(fracX,fracY).W;
                        breaker=sea.BreakAt(x/(float)Steps,y/(float)Steps,swash,edge.Exposure,
                            edge.Wall,edge.Water,shoreBreak*surfOpen*marine);
                        swash=swash with {Reach=swash.Reach+breaker.Runup};
                    }
                    exposed = swash.Coverage * Smooth((.14f - swash.Reach) * 5f);
                    exposed *= 1f-edge.Wall;
                    damp *= 1f - exposed;
                    depth=MathF.Max(depth,.45f*edge.Wall*edge.Water);
                }
                Vector2 point = new(x / (float)Steps, y / (float)Steps);
                var disturbance = count > 0 ? Disturbance(point, nearby, _bed[p]) : default;
                float shortWave = Math.Clamp(wake.Ripple, -.95f, .95f);
                height += disturbance.Lift + .050f * shortWave;
                var bow = wake.Bow * damp;
                var lift = (height * SeaWaves.HeightScale * damp + bow.Z +
                    breaker.Lift*(1-exposed)*Saturate(.89f+.27f*sample.Surf+.38f*_bed[p])) * size;
                var offset = h[SeaWaves.Index(x + 9, y)];
                float phase=ShortWavePhase(x-y,stretch*oceanShare,polarLimit);
                float along=(x+y)*1.25f;
                float driftWarp=warp;
                if(lagoon>0 && !painted && lab==null)
                {
                    // Oblique packets follow the low-frequency wave. Their speed
                    // is shared with the existing wrapped drift and foam clock.
                    along+=lagoon*(-.29f*(x+y)+.128f*(x-y));
                    phase-=.12f*lagoon*(x-y);
                    driftWarp*=1-.40f*lagoon;
                }
                var u = (phase + offset * driftWarp) / DetailSize;
                var v = (along + height * driftWarp - _drift) / DetailSize;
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
                Vector4 whirl=default;
                if(inGyre){
                    var local=eye!.Local(point);
                    float power=eye.Strength;
                    var flow=CurrentField.Sample(local.X,local.Y,sea.Time,CurrentField.BlackEye,_bed[p],height);
                    lift-=size*flow.Drop*power;u+=flow.Shear.X*power;v+=flow.Shear.Y*power;
                    whirl=new(flow.Local,power*(1-Saturate(sample.Cap))*Smooth((depth-1)*.56f),0);
                }
                if(basin==LabFloor.Lip)
                    lab!.EdgeSample(vertex,point.X,point.Y,fracX, fracY,tx,ty,depth,sample.Cap,
                        cache != null ? stored.Local : lab.RimDistance(tx,ty,fracX,fracY));
                else if(basin!=0)lab!.Sample(basin,vertex,point.X,point.Y,depth,_bed[p],offset,height,sample.Cap,sea.Time,sounding,
                    cache != null ? stored.Local : lab.LocalOpacity(tx,ty,fracX,fracY));
                var curl = sample.Lip * layer.Group * damp * size * .083f;
                var levelY = topY + (i + j) * px * .5f + curl * .32f + (bow.X + bow.Y) * (.5f * size);
                var screenX = topX + (i - j) * px - curl + (bow.X - bow.Y) * size;
                var screenY = levelY - lift;
                if(breaker.Spray>.035f && i<n && j<n && (x&3)==0 && (y&3)==0)
                    (_impactSites[slot]??=new(8)).Add(new(screenX,screenY,size,breaker.Spray,x,y));
                var screenZ = (levelY + lift / 3f - _center) / (_center + 2048f);
                var color = sample.Deep;
                // 让浪群里的局部高点先破碎，降低相邻周期在同一时刻泛白的概率。
                var cap = sample.Cap == 0f ? 0f : sample.Cap * Saturate((layer.Group - .52f) * 1.92f
                    + wind * (3.6f * (layer.Height - h[p]) + 1.9f * layer.Ripple));
                var opacity = offshore ? 255f : float.Lerp(_edgeOpacity, 255f, Saturate(depth * 3f));
                float lipWeight=0, lipAxis=0;
                if (!plain && depth < 4f)
                {
                    cap *= Saturate(depth * 1.6f);
                    var t = Saturate(1f - depth * 0.25f);
                    var visibility = t * t * (2.5f - 1.5f * t);
                    var sand = Saturate(1f - depth * 0.61f);
                    sand *= sand * sample.Sand;
                    sand*=1-.52f*pool;
                    var r = float.Lerp(color & 255, sample.R, visibility) + optics.Sand.X*sand;
                    var g = float.Lerp((color >> 8) & 255, sample.G, visibility) + optics.Sand.Y*sand;
                    var b = float.Lerp(color >> 16, sample.B, visibility) + optics.Sand.Z*sand;
                    if(pool>0)
                    {
                        float pigment=pool*visibility*(1-cap);
                        r+=optics.Delta.X*pigment;
                        g+=optics.Delta.Y*pigment;
                        b+=optics.Delta.Z*pigment;
                    }
                    var line = 0.18f + 0.07f * sea.Tide + 0.65f * height;
                    var wash = Saturate(sample.Surf) * Saturate(1f - MathF.Abs(depth - line) * 8f);
                    if (shore != null)
                    {
                        var weight = swash.Coverage;
                        var dist = edge.Distance;
                        var pulse = swash.Pulse;
                        var reach = swash.Reach;
                        float surf=breaker.Influence*(1-edge.Wall);
                        float filmLight=surf>0 ? FilmLight(breaker,edge,reach,x,y,sea.Time,sea.Strength,
                            _bed[p],ref u,ref v,ref foamU,ref foamV) : 0;
                        // 最浅处透出砂砾。退潮时只留一层水膜，向海逐渐遮住海床。
                        var film = Saturate((reach + 0.10f) * 5.3f) * (0.49f + 0.51f * Saturate(reach * 1.6f));
                        if(DetailedBanks)
                        {
                            // 暴雨扩大冲刷带，积雪压低碎浪。浅处透出与岸边连续的砂砾。
                            film*=1-.30f*Saturate(1-reach*1.44f);
                            film+=Saturate((reach+.17f)*4f)*Saturate(.37f-reach)*ShoreRain*.34f;
                        }
                        if(surf>0)
                        {
                            film=ThinFilm(film,reach,breaker,_surf.Film*(1-edge.Wall));
                            float returnFlow=breaker.Drain*Smooth((reach+.05f)*5)*(1-Smooth(reach*2.45f));
                            r+=filmLight*17+returnFlow*4;
                            g+=filmLight*23+returnFlow*5;
                            b+=filmLight*19+returnFlow*5;
                        }
                        if(tile.OnBank || tile.Kind==WaterKind.None) opacity*=edge.WetBase;
                        opacity = float.Lerp(opacity, film * 255f, weight);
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
                        float single=strandMix>0 && shoreBreak>0 ? strandMix*_surf.Lace*(1-.85f*_shoreFoam) : 0;
                        float ebb = Saturate(-sea.TideRate * 21f);
                        // A lip belongs to the approaching front. A thin receding
                        // sheet cannot start a new continuous line of white foam.
                        lip*=float.Lerp(1,.21f+.79f*breaker.WhiteLip,surf);
                        backwash*=1-.63f*breaker.Drain;
                        wash = float.Lerp(wash, lace * (lip + (0.32f + .24f * ebb) * backwash), weight);
                        opacity = MathF.Max(opacity, 235f * weight * lip * lace*(1-single));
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
                        if(edge.Wall==0 && shoreBreak>0 && basinMap!=null && pool<1 && single<1)
                            BeachLace(ref wash,ref opacity,reach,weight*(1-pool)*(1-single),edge,_bed[p],sample.Surf,pulse,breaker,tx,ty);
                        if(single>0)
                        {
                            float rim=Smooth(weight*1.65f)*SwashLip(reach,pulse,StrandGrain(x,y),sample.Surf,
                                breaker.WhiteLip,breaker.Drain)*(1-ShoreSnow)*Saturate(shoreBreak);
                            if(painted && MathF.Abs(reach-.152f)<.49f)
                            {
                                lipAxis=reach-.152f+.033f*StrandGrain(x,y)+.018f*pulse;
                                lipWeight=single*Smooth(weight*1.65f)*(1-ShoreSnow)*Saturate(shoreBreak);
                                rim*=1-.50f*lagoon;
                            }
                            cap=MathF.Max(cap,rim*single);
                            wash=float.Lerp(wash,rim,single);
                            opacity=MathF.Max(opacity,250*single*rim);
                        }
                        if(breaker.Foam>0)
                        {
                            float fragments=Saturate(.72f+.28f*sample.Surf+.68f*_bed[p]+.15f*pulse);
                            float foamFront=Fragment(breaker.Foam,breaker.WhiteLip,
                                _bed[p]+.20f*sample.Surf,_surf.Lace)*(.36f+.64f*fragments);
                            foamFront=MathF.Max(foamFront,.94f*breaker.WhiteLip*(.61f+.39f*fragments));
                            // The travelling outer swell keeps its lift. Restrict
                            // the white core to the lip before setting cap/opacity.
                            float core=Smooth(1-MathF.Abs(reach-.105f)*6.5f);
                            foamFront=Saturate(foamFront)*(1-single*(.93f-.67f*core));
                            wash=Saturate(wash+(1-wash)*foamFront);
                            opacity=MathF.Max(opacity,238*foamFront);
                            r-=24*breaker.Return;g-=12*breaker.Return;
                            cap=MathF.Max(cap,foamFront);
                        }
                    }
                    if (basinMap!=null)
                    {
                        float calm=shore==null ? 0 : (1-edge.Exposure)*edge.Weight;
                        wash*=optics.Foam*(1-.76f*pool)*(1-.56f*calm);
                        // Snow adhered to the bank is fixed to the bed, never to moving
                        // wave crests. No new ice surface or change in navigability.
                        if(optics.Cold>0 && shore!=null && edge.Wall==0)
                        {
                            float rind=Smooth(1-MathF.Abs(edge.Distance+.025f+.17f*_bed[p])*5.7f)*
                                Smooth(.44f+2.3f*_bed[p]+.24f*pool)*edge.Weight;
                            r=float.Lerp(r,158,rind*.82f);
                            g=float.Lerp(g,178,rind*.82f);
                            b=float.Lerp(b,193,rind*.82f);
                            opacity=MathF.Max(opacity,rind*231f);
                        }
                    }
                    var foam = shore == null ? _shoreFoam : 1f;
                    cap = MathF.Max(cap, wash * .73f * foam);
                    float laceLight=shore!=null && shoreBreak>0 ? strandMix*_surf.Lace : 0;
                    color = Pack(float.Lerp(r,211f-34f*foam+50f*laceLight,wash),
                        float.Lerp(g,223f-11f*foam+18f*laceLight,wash),float.Lerp(b,216f-foam+9f*laceLight,wash));
                }
                // 白色破浪与水下气泡的寿命不同。海床透光沿实际航迹改变，不重算船向。
                var churn = plain || patch is null ? 0f : Saturate(wake.Foam * damp);
                float air = Saturate(wake.Bubbles * damp);
                if (air > .001f || churn > .001f)
                {
                    float lace = Saturate(.74f + .48f * _bed[p] + .24f * sample.Surf + 2.5f * layer.Ripple);
                    air *= .55f + .45f * lace;
                    if (lab is { Optics:true })
                    {
                        float transmission = 1 - Saturate(.86f * churn + .43f * air);
                        lab.Ground[vertex].Z *= transmission;
                        if (basin != 0) lab.Layer[vertex].Z *= transmission;
                    }
                }
                if (churn > .001f)
                {
                    // Shared by the hull, hover skirt and the last arcs of a wreck.
                    // Dissolve only the visible froth, never the displacement field.
                    float pressure=churn+.65f*air+MathF.Abs(wake.Bow.Z)*2;
                    churn=Fragment(churn,pressure,_bed[p]+.24f*sample.Surf,_surf.Lace);
                    churn *= Saturate(.82f + sample.Surf * .16f + .18f * _bed[p]);
                    cap = MathF.Max(cap, churn);
                }
                var shine = .5f + damp * (19f * (height - h[p]) + 22f * layer.Ripple + 56f * wake.Height);
                // The carrier already contains the mirror lobe. Remove it before
                // seabed attenuation and restore only the lit facets at the surface.
                float surfaceWeight=oceanShare*surfOpen*(1-exposed)*Smooth(depth*1.52f);
                shine-=surfaceWeight*sample.Specular*(1-.52f*sample.Cap);
                color = Pack((color & 255) + shine + 47f * churn,
                    ((color >> 8) & 255) + shine + 76f * churn, (color >> 16) + shine + 78f * churn);
                // 风浪、涉水、白沫和船只已按真实水深取样。只对海面颜色应用分区排数。
                float column=rawDepth;
                if(floor.Column!=Vector4.Zero && oceanShare>0 && rawDepth>1)
                {
                    float shift=LakeWeight(floor.Column,fracX,fracY)*oceanShare*Smooth((rawDepth-1)*.38f);
                    column+=shift;
                    depth+=shift;
                }
                if(bedActive || depth>4f)
                    color = BedColor(floor, bedActive, fracX, fracY, color, depth, _bed[p], offset, ref cap);
                if (_matchSea != null) color=_matchSea.Surface(color,depth,cap,sea.Strength);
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
                if (air > .001f)
                {
                    float density = .75f * air * (1 - .64f * churn);
                    color = Pack(float.Lerp(color & 255, 101, density),
                        float.Lerp((color >> 8) & 255, 171, density), float.Lerp(color >> 16, 179, density));
                }
                if (bow.Z != 0)
                {
                    // 压出的浪面在卷白前先透青，回落一侧变暗。
                    float rise = Saturate(5.4f * bow.Z), shade = 1 - .34f * Saturate(-18 * bow.Z);
                    color = Pack(float.Lerp((color&255)*shade,89,.46f*rise),
                        float.Lerp(((color>>8)&255)*shade,168,.58f*rise),
                        float.Lerp((color>>16)*shade,181,.59f*rise));
                }
                if (churn > .001f)
                {
                    // 细小卷白最后揉入原有水色，浅滩与深色海床上都能辨认分流。
                    float aerated = churn * Saturate(.59f + .56f * _bed[p] + .25f * sample.Surf);
                    color = Pack(float.Lerp(color & 255, 191, aerated),
                        float.Lerp((color >> 8) & 255, 222, aerated), float.Lerp(color >> 16, 226, aerated));
                }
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
                if (exposed>0) alpha=Channel(alpha*(1-exposed));
                if(!plain && habitat.Flags!=0)
                    ApplyHabitat(habitat,tile.Kind,vertex,x,y,fracX,fracY,depth,_bed[p],height,offset,
                        sea.Time,cap,sea.Strength,ref color);
                float sandCover=sandCorners==Vector4.Zero ? 0 : LakeWeight(sandCorners,fracX,fracY);
                float uncovered=1-Saturate(cap+churn+air);
                float specular=sample.Specular;
                Facet facet=default;
                uint foamColor=0x00fff8e4u | (alpha<<24);
                if (surfaceWeight>0)
                {
                    facet=finish.At(x,y,layer,offset);
                    float flash=finish.Highlight(facet,layer,sample.Specular);
                    specular=float.Lerp(specular,flash,surfaceWeight);
                    color=MarineReflection(color,depth,surfaceWeight*uncovered,sandCover,finish,facet,layer,flash,coastClarity);
                    if(MappedSurface && !painted && finish.Detail>0)
                    {
                        float shelfLight=Smooth((8.2f-depth)*.17f);
                        float film=surfaceWeight*uncovered*(1-edge.Wall);
                        float beam=finish.Focus*(.94f+.17f*facet.Cross+.21f*facet.Face+.72f*shortWave);
                        foamColor=PackFilm(film*finish.Detail*(.15f+.85f*shelfLight),
                            film*beam*shelfLight,alpha);
                    }
                }
                if(painted)
                {
                    float seaMask=tile.Pond ? 0 : (marineMap ? oceanShare : 1-pool)*surfOpen*(1-exposed)*(1-edge.Wall);
                    foamColor=lipWeight>0 && !tile.Pond ? PackLip(lipAxis,lipWeight,alpha) :
                        PackColumn(column,seaMask*uncovered,alpha);
                    if(shortWave!=0 && rawDepth<5 && finish.Focus>0 && seaMask>0)
                        foamColor=PackPressure(foamColor,shortWave*seaMask);
                }
                if(sandCover>0 && surfOpen>0)
                {
                    float cover=sandCover*surfOpen*(1-edge.Wall)*uncovered;
                    float light=specular*.78f+11*sample.Surf+layer.Ripple*21;
                    if(!painted && cover>0 && _filmPattern!=null && sandDetail>0)
                    {
                        // One continuous lens lookup even at a mixed shoreline.
                        float beam=WaterLens.Trace(_filmPattern,x*.52f+.91f*sea.Time+1.6f*offset,
                            y*.52f-.53f*sea.Time+1.6f*height);
                        light+=(beam-.10f)*(41+13*strandMix+52*lagoon*strandMix)*causticGain;
                    }
                    float clear=strandMix*(1-Saturate(cap+churn+air+MathF.Abs(bow.Z)*4));
                    uint water=color;
                    if(clear<1)
                    {
                        float relief=marineWeight;
                        float reliefSample=SampleShelf(ShelfRipples,x,y);
                        float grain=BedRelief(p)+relief*(.38f*barHeight+.41f*sandDetail*reliefSample);
                        float shoalRidge=Smooth(.53f+.62f*grain);
                        // Let the blue-green water column show through the troughs.
                        // Sand remains legible beneath specular highlights and wakes.
                        float path=relief*Smooth(depth*.86f);
                        float transmission=cover*(1-.36f*sea.Strength);
                        transmission=Saturate(transmission*(1+path*(.23f*shoalRidge-.135f+.08f*barHeight)));
                        uint bed=SandLight(color,transmission,grain,light,optics.Cold);
                        float tint=path*transmission*(1.1f-.54f*shoalRidge);
                        color=Pack((bed&255)-tint*28,((bed>>8)&255)+tint*9,(bed>>16)+tint*25);
                    }
                    if(clear>0 && cover>0)
                    {
                        float film=surfaceWeight*uncovered*(1-edge.Wall);
                        float ridge=painted && _printedSand && strandRidges!=null ? 0 :
                            sandDetail*SandRay(strandRidges,x,y,facet,film*finish.Bend)*(1-.25f*film*finish.Bend);
                        float window=transmitted*film*(1-snowMix);
                        ridge*=painted ? .61f : 1+window*(.26f+1.04f*barHeight);
                        // Keep the pressure trough visible under a translucent
                        // shelf even when a cloud covers the refracted sunlight.
                        light+=film*(finish.Focus*(28*(facet.Light-.19f)+6*facet.Face)
                            +145*shortWave*finish.Detail);
                        uint clean=SandColumn(water,column,cover*(1-.36f*sea.Strength),
                            ridge,StrandGrain(x,y),light,barHeight*reliefGain,snowMix,window);
                        if(shortWave!=0)
                            clean=RefractWash(clean,shortWave,cover*film*finish.Detail*(painted ? 1-.37f*lagoon : 1));
                        color=clear>=1 ? clean : Pack(float.Lerp(color&255,clean&255,clear),
                            float.Lerp((color>>8)&255,(clean>>8)&255,clear),float.Lerp(color>>16,clean>>16,clear));
                    }
                }
                if (exposed > 0)
                {
                    // 原版水格下方仍有蓝色底图。露出的浅滩用固定的砂砾纹理覆盖，
                    // 陆侧保留原地貌，只叠一层会慢慢干掉的湿痕。
                    float bed = Smooth((edge.Distance + .52f + .13f * _bed[p]) * 1.9f);
                    float wet = Saturate(MathF.Max(swash.Wetness,breaker.WetMark) + .32f * _bed[p]);
                    float beach = exposed * float.Lerp(.36f * wet, 1f, bed);
                    float grain = 18f * _bed[p] + 22f * _bed[SeaWaves.Index(7*x, 7*y)];
                    float r = dryShore.X - dampShore.X * wet + grain;
                    float g = dryShore.Y - dampShore.Y * wet + grain;
                    float b = dryShore.Z - dampShore.Z * wet + grain;
                    if(breaker.WetMark>0)
                    {
                        // The shared floor tint already describes coarse rock, fine
                        // sand and silt. Keep the mark continuous across material IDs.
                        var tint=floor.At(fracX,fracY);
                        float porous=Saturate(-tint.W);
                        float dark=breaker.WetMark*(.43f+.57f*porous);
                        float frost=MathF.Max(optics.Cold,ShoreSnow);
                        r-=dark*(12+.09f*tint.X);
                        g-=dark*(10+.08f*tint.Y);
                        b-=dark*(7-4*frost);
                        beach=float.Lerp(beach,exposed,.31f*dark);
                    }
                    if(strandMix>0)
                    {
                        float pore=StrandGrain(x,y);
                        float stain=Smooth((swash.Reach+.46f-.048f*pore)*2.7f);
                        float tone=6*pore+2*_bed[p];
                        float dampEdge=stain*strandMix;
                        beach=float.Lerp(beach,exposed,dampEdge*.72f);
                        float glaze=painted ? lagoon*(1-snowMix) : 0;
                        r=float.Lerp(r,224-(52-19*glaze)*stain+tone-53*snowMix,strandMix);
                        g=float.Lerp(g,193-(52-17*glaze)*stain+tone-18*snowMix,strandMix);
                        b=float.Lerp(b,142-(34-9*glaze)*stain+tone+20*snowMix,strandMix);
                    }
                    float water = opacity * (1f - exposed);
                    float sand = 255f * beach;
                    opacity = Math.Min(255f, water + sand);
                    float mix = sand / MathF.Max(1f, opacity);
                    if(ebbDetail>0 && strandMix>0 && snowMix<1 && mix>0)
                    {
                        float amount=mix*ebbDetail*strandMix*(1-snowMix);
                        float dampness=Saturate(.71f*Smooth((swash.Reach+.98f)*1.08f)+.29f*wet);
                        foamColor=PackEbb(amount,dampness,lipAxis,lipWeight,alpha);
                    }
                    color = Pack(float.Lerp(color & 255, r, mix), float.Lerp((color >> 8) & 255, g, mix),
                        float.Lerp(color >> 16, b, mix));
                    u = float.Lerp(u, phase / DetailSize, mix);
                    v = float.Lerp(v, (along - _drift) / DetailSize, mix);
                }
                if (Clouds != null && exposed < .99f)
                {
                    float solar = Clouds.WaterResponse(screenX, screenY);
                    float delta = solar*(specular+MathF.Max(0,sample.Surf-.24f)*28f)*(1-exposed);
                    if (MathF.Abs(delta) >= .5f)
                        color = Pack((color&255)+delta, ((color>>8)&255)+delta*.94f, (color>>16)+delta*.74f);
                }
                if (inGyre)
                    gyre!.Vertices[vertex]=new(screenX,screenY,screenZ,whirl.X,whirl.Y,Channel(whirl.Z*opacity)<<24);
                if (!_gpuCaps) hasCaps |= alpha > 0;
                _vertices[vertex++] = new WaterVertex(screenX, screenY, screenZ, u, v,
                    color | (uint)opacity << 24, foamU, foamV, foamColor);
            }
        }
        if (!reuse && cache != null) cache.Cell = bedKey;
        if (!plain && fresh.Active) MixEstuary(slot,_patches[slot],fresh,patch,nearby,sandCorners);
        if (!plain && _gpuFrame) PackSpecial(slot);
        if (!_gpuCaps) _capLengths[slot] = hasCaps ? CollectCaps(slot, n) : 0;
    }

    private Action<int>? _projectRange;
    private int _projectParts;
    private void ProjectRange(int k)
    {
        int end = _count * (k + 1) / _projectParts;
        for (int i = _count * k / _projectParts; i < end; i++) Project(i);
    }

    public void Flush(SpriteRenderer renderer)
    {
        if (_count == 0) return;
        // 远景强风浪的大批次也交给已有计算着色器。平静海面只需上传少量白沫三角形。
        bool denseFoam = _resolution >= 8 || _count >= BatchSize && _patches[0].Sea.DepthSwellActive;
        _gpuCaps = CombinedWater || denseFoam && renderer.PrepareGpuFoam();
        if (_gpuFrame)
        {
            _gpuCaps = true;
            Array.Clear(_specialCount);
            Array.Clear(_specialBytes);
        }
        // 每块水格独占一个顶点区间，泡沫索引按原先的水格顺序合并，避免透明层顺序变化。
        // 浅滩和航迹的计算比深海更多。分成较小的块，让空闲线程继续领取后面的水格。
        _projectParts = Math.Clamp(_count * _grid.VerticesPerTile / 1024, 1, Workers.MaxDegreeOfParallelism * 4);
        if (_projectParts == 1) ProjectRange(0);
        else System.Threading.Tasks.Parallel.For(0, _projectParts, Workers, _projectRange ??= ProjectRange);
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
            int vertexBase = first * _grid.VerticesPerTile;
            if (_computed) DrawOffshore(renderer, first, count);
            else if (_gpuCaps) renderer.DrawGpuWater(_grid, count, _vertices, _shortWaves!, _spindrift!, vertexBase);
            else renderer.DrawWaterGrid(_grid, count, _vertices, _shortWaves!, _spindrift!, _capFaces, capCount, vertexBase);
            if (_onlyInland) continue;
            DrawSeabed(renderer, first, count);
            if(Laboratory!=null)DrawLabFloor(renderer,first,count,_patches[first].Sea.Time);
            else if (_matchSea is { Sites.Count: >0 } sea) DrawSkirmishFloor(renderer,sea,first,count);
            if (Floor?.Gyre!=null && _gyre!=null && _gyre.Draw(renderer,_grid,first,count,_patches[first].Sea.Time)
                && Laboratory!=null) Laboratory.GyreVisible=true;
        }
        for(int i=0;i<_count;i++)
            if(_impactSites[i] is { Count:>0 } sites) _shoreSpray.AddRange(sites);
        Array.Clear(_patches, 0, _count);
        _count = 0;
    }
}
#endif







