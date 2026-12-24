#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>
/// 局部天气随地图投影，镜头移动不改变已有特效的位置与寿命。数组容量按地图面积分配，
/// 绘制时只投影视野附近的粒子。下列数量以 1600 × 900 个投影单位为基准。
/// </summary>
internal sealed partial class WeatherOverlay
{
    /// <summary>满强度时的雨丝数量（暴雨）。</summary>
    private const int MaxDrops = 820;

    /// <summary>满强度时冰雹粒子的数量。</summary>
    private const int MaxHails = 260;

    /// <summary>满强度时的雪花数量（暴风雪）。</summary>
    private const int MaxFlakes = 800;

    /// <summary>满强度时的风纹条数（刮风 / 暴风雨）。</summary>
    private const int MaxGusts = 160;

    /// <summary>一道风纹采样成多少小段。</summary>
    private const int GustSegments = 4;

    /// <summary>满强度时随风翻飞的碎叶 / 沙粒数量。</summary>
    private const int MaxDebris = 50;

    /// <summary>满强度时刮风天里零星的落叶数量：要稀，多了就像下饺子。</summary>
    private const int MaxLeaves = 16;

    /// <summary>满强度时被风推着走的碎石数量：比落叶更少更沉，只是偶尔滚过几颗。</summary>
    private const int MaxStones = 20;

    /// <summary>满强度时被风卷起的浮尘团数量。</summary>
    private const int MaxPuffs = 70;

    /// <summary>满强度时沙尘暴里飞舞的沙粒数量：比雨丝更密更碎，铺满整屏。</summary>
    private const int MaxSand = 900;

    /// <summary>满强度时从镜头前掠过的近景沙团数量：一大团一大团地挡住画面。</summary>
    private const int MaxGrit = 40;

    /// <summary>满强度时近景沙粒的基准数量。</summary>
    private const int MaxScreenSand = 70;

    /// <summary>镜头水珠的最大数量（暴雨），雨势越大挂得越多。</summary>
    private const int MaxBeads = 64;

    /// <summary>雨点砸在地面上的小水花数量上限（暴雨）。</summary>
    private const int MaxSplashes = 72;

    /// <summary>雨点落进水面的涟漪数量上限（暴雨）。</summary>
    private const int MaxRipples = 184;

    /// <summary>一圈水环采样成多少小段：段数少了会看出折角，多了在压扁的椭圆上看不出来。</summary>
    private const int RingSegments = 16;
    private static readonly (float X, float Y)[] Ring = BuildRing();

    private static (float, float)[] BuildRing()
    {
        var points = new (float, float)[RingSegments + 1];
        for (int i = 0; i < RingSegments; i++)
            points[i] = (MathF.Cos(i * MathF.Tau / RingSegments), MathF.Sin(i * MathF.Tau / RingSegments));
        points[RingSegments] = points[0];
        return points;
    }

    /// <summary>等距地面上正圆在屏幕上的纵向压扁比例：格高 30 / 格宽 60。</summary>
    private const float GroundSquash = 0.5f;

    /// <summary>模糊遮罩的网格边长（像素）：网格越小渐变越细腻，四边形多一点。</summary>
    private const int BlurFieldSize = 160;

    /// <summary>
    /// 模糊采样核：单位半径内的偏移与权重（权重之和为 1）。七个点按黄金角螺旋铺在圆盘里，
    /// 权重按距中心的高斯衰减；采样是整屏平移的，不分块，所以不会在画面上切出一块块碎片。
    /// </summary>
    private static readonly (float X, float Y, float Weight)[] BlurKernel = BuildBlurKernel();

    private static (float X, float Y, float Weight)[] BuildBlurKernel()
    {
        const int tapCount = 7;
        const float goldenAngle = 2.39996323f;

        var taps = new (float X, float Y, float Weight)[tapCount];
        var sum = 0f;
        for (var i = 0; i < tapCount; i++)
        {
            var radius = MathF.Sqrt((i + 0.5f) / tapCount);
            var angle = i * goldenAngle;
            var weight = MathF.Exp(-1.6f * radius * radius);

            taps[i] = (MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, weight);
            sum += weight;
        }

        for (var i = 0; i < taps.Length; i++)
            taps[i].Weight /= sum;

        return taps;
    }

    /// <summary>闪电主干折线的顶点数。</summary>
    private const int BoltPoints = 33;

    /// <summary>闪电分叉的顶点数。</summary>
    private const int BranchPoints = 13;

    private const int MaxHeatPatches = 512;

    /// <summary>极热时在空气里慢慢上浮的细小尘埃数量上限：比沙尘暴稀疏，但铺得满屏才像空气在晒。</summary>
    private const int MaxHeatDust = 420;

    private struct HeatDust
    {
        public float X;
        public float Y;
        public float SpeedX;
        public float SpeedY;
        public float Size;
        public float Alpha;
        public float Phase;
    }

    /// <summary>满强度时在地图上空盘旋的极光丝带条数。</summary>
    private const int MaxAuroraArcs = 3;

    /// <summary>一条丝带横向采样成多少段：段越密，盘旋的曲线越顺。</summary>
    private const int ArcSegments = 520;
    private Texture? _curtain;

    /// <summary>满强度时缓缓飘动的带电粒子数量：极光天里粒子是主要细节，数量给足。</summary>
    private const int MaxSparks = 168;

    private struct HeatPatch
    {
        public float X;
        public float Y;
        public float RadiusX;
        public float RadiusY;
        public float Life;
        public float MaxLife;
        public float Phase;
    }

    /// <summary>一颗被地磁抛起的带电粒子：细小的青白光点，做布朗运动慢慢飘来飘去。</summary>
    private struct Spark
    {
        public float X;
        public float Y;
        public float VelocityX;
        public float VelocityY;
        public float Size;
        public float Phase;
        public float Alpha;
    }

    /// <summary>
    /// 一条沿视口上沿流动的极光丝带，宽度随扭转相位一收一放，
    /// 边走边卷，外层柔边、中层绿光、内芯亮丝，局部下缘泛一线紫红。
    /// </summary>
    private struct AuroraArc
    {
        public float Y;
        public float Width;
        public float Amp;
        public float Freq;
        public float Speed;
        public float Phase;
        public float Alpha;
        public float Tilt;
        public float Twist;
    }

    private struct Drop
    {
        public float X;
        public float Y;
        public float Speed;
        public float Length;
        public float Floor;
        public float Alpha;
    }

    /// <summary>一颗冰雹：斜向砸下的白色冰粒，速度比雨快得多，带一小段拖尾。</summary>
    private struct Hail
    {
        public float Floor;
        public int Bounce;
        public float Restitution, Rest;
        public float X;
        public float Y;
        public float VX;
        public float VY;
        public float Size;
        public float Alpha;
    }

    private struct Flake
    {
        public float X;
        public float Y;
        public float Speed;
        public float Size;
        public float Phase;
        public float Swirl;
        public float Alpha;
    }

    /// <summary>
    /// 一道短风纹：短短一段弯曲亮痕，两端渐隐、粗细不一。
    /// 每道都有自己的倾角、弧度与速度，不做整屏同相的飘带。
    /// </summary>
    private struct Gust
    {
        public float X;
        public float Y;
        public float Speed;
        public float Length;
        public float Alpha;
        public float Tilt;
        public float WaveSpeed;
        public float Curve;
        public float Thickness;
        public float Phase;
    }

    /// <summary>随风翻飞的碎叶 / 沙粒：一边飘一边翻转，让风看起来有实物被卷着走。</summary>
    private struct Debris
    {
        public float X;
        public float Y;
        public float Speed;
        public float Size;
        public float Spin;
        public float SpinSpeed;
        public float Phase;
        public float Alpha;
    }

    /// <summary>一团被风卷起的浮尘：横向拉长的柔边光斑，边缘天然是模糊的。</summary>
    private struct Puff
    {
        public float X;
        public float Y;
        public float Speed;
        public float RadiusX;
        public float RadiusY;
        public float Alpha;
        public float Phase;
        public float Wobble;
    }

    /// <summary>
    /// 一团掠过镜头的近景沙：比浮尘团更大更糊的一整块沙影，
    /// 被风从上游吹进画面，挡掉一片地形后再被吹出下游。
    /// </summary>
    private struct Grit
    {
        public float X;
        public float Y;
        public float Speed;
        public float RadiusX;
        public float RadiusY;
        public float Alpha;
        public float Phase;
    }

    /// <summary>
    /// 近景沙粒沿地面移动，
    /// 位置基本钉住只被风慢慢推着挪，过一阵被风吹掉、别处再吹来新的。
    /// </summary>
    private struct ScreenSand
    {
        public float X;
        public float Y;
        public float RadiusX;
        public float RadiusY;
        public float Alpha;
        public float Life;
        public float Phase;

        /// <summary>深色沙砾：混在土黄沙粒里的黑色细粒，更小更实。</summary>
        public bool Dark;
    }

    /// <summary>
    /// 一片被风卷着走的落叶：边翻转边漂，速度带一紧一松的起伏，看着是被阵风推着走。
    /// 颜色在常绿 / 枯黄 / 枯褐之间随机，个头比碎叶大得多，一眼能认出是叶片。
    /// </summary>
    private struct Leaf
    {
        public float X;
        public float Y;
        public float Speed;
        public float Size;
        public float Spin;
        public float SpinSpeed;
        public float Phase;
        public float Flutter;
        public float Alpha;
        public float Tint;
        public float Curl;
    }

    /// <summary>
    /// 一颗被风推着走的碎石：比落叶沉得多，几乎贴着地面滚，只在风头最紧时弹起一点。
    /// 一边滚一边翻，颜色在灰褐 / 土黄 / 青灰之间随机，个头比碎叶大、比落叶小。
    /// </summary>
    private struct Stone
    {
        public float X;
        public float Y;
        public float Speed;
        public float Size;
        public float Spin;
        public float SpinSpeed;
        public float Phase;
        public float Hop;
        public float Alpha;
        public float Tint;
    }

    /// <summary>近景雨珠：缓慢下滑的小水珠，带左上高光，雨越大挂得越多。</summary>
    private struct Bead
    {
        public float X;
        public float Y;
        public float Radius;
        public float Speed;
        public float Alpha;
    }

    /// <summary>雨点砸在陆地上的小水花：中心一闪的亮斑、四颗斜溅的水珠和一圈很快摊开的碎环。</summary>
    private struct Splash
    {
        public float X;
        public float Y;
        public float Age;
        public float Life;
        public float Size;
        public float Spin;
        public float Alpha;
    }

    /// <summary>雨点落进水面的涟漪：两圈扁环由内向外扩、同时淡出，内圈追着外圈荡开。</summary>
    private struct Ripple
    {
        public float X;
        public float Y;
        public float Age;
        public float Life;
        public float MaxRadius;
        public float Alpha;
    }

    /// <summary>
    /// 一颗飞沙：贴着地面被风横向卷着走的细沙粒。
    /// 近处的颗粒大、快、亮，远处的细、慢、淡，靠这一组分档叠出风沙的纵深；
    /// 每颗都带一点上下起伏，看起来是被乱流抛着走，而不是整齐平移。
    /// </summary>
    private struct Sand
    {
        public float X;
        public float Y;
        public float Speed;
        public float Length;
        public float Phase;
        public float Wobble;
        public float Size;
        public float Alpha;
    }

    private Drop[] _drops = new Drop[MaxDrops];
    private Hail[] _hails = new Hail[MaxHails];
    private int _activeHails;
    private Flake[] _flakes = new Flake[MaxFlakes];
    private Gust[] _gusts = new Gust[MaxGusts];
    private Debris[] _debris = new Debris[MaxDebris];
    private Leaf[] _leaves = new Leaf[MaxLeaves];
    private Stone[] _stones = new Stone[MaxStones];
    private Puff[] _puffs = new Puff[MaxPuffs];
    private Sand[] _sand = new Sand[MaxSand];
    private Grit[] _grit = new Grit[MaxGrit];
    private int _activeGrit;
    private ScreenSand[] _screenSand = new ScreenSand[MaxScreenSand];
    private int _activeScreenSand;
    private Bead[] _beads = new Bead[MaxBeads];
    private Splash[] _splashes = new Splash[MaxSplashes];
    private Ripple[] _ripples = new Ripple[MaxRipples];

    /// <summary>屏幕内容快照：沙尘暴的局部模糊每帧把帧缓冲拷回这张纹理再重采样。</summary>
    private Texture? _screenCopy;

    private readonly HeatPatch[] _heatPatches = new HeatPatch[MaxHeatPatches];
    private int _activeHeatPatches;

    private HeatDust[] _heatDust = new HeatDust[MaxHeatDust];
    private int _activeHeatDust;
    private readonly AuroraArc[] _auroraArcs = new AuroraArc[MaxAuroraArcs];
    private int _activeAuroraArcs;
    private Spark[] _sparks = new Spark[MaxSparks];
    private int _activeSparks;
    private sealed class Bolt
    {
        public float Age, Travel, Tail, Brightness;
        public int Root;
        public readonly float[] X = new float[BoltPoints], Y = new float[BoltPoints];
        public readonly float[] BranchX = new float[BranchPoints], BranchY = new float[BranchPoints];
    }

    private readonly Bolt[] _bolts = new Bolt[16];
    private int _boltCount;
    private readonly Random _stormRandom = new();

    /// <summary>固定种子：同一局开局天气相同，抓帧对比不会因粒子随机而抖动。</summary>
    private readonly Random _random = new(20261215);

    private int _activeDrops;
    private int _activeFlakes;
    private int _activeGusts;
    private int _activeDebris;
    private int _activeLeaves;
    private int _activeStones;
    private int _activePuffs;
    private int _activeSand;
    private int _activeBeads;
    private int _activeSplashes;
    private int _activeRipples;

    /// <summary>地面碰撞预算随雨势和地图面积增长。</summary>
    private float _impactBudget, _waterBudget;

    private float _time;

    /// <summary>最近一帧的天气强度，绘制沙尘暴的漫天土黄薄幕时要用。</summary>
    private float _intensity;

    /// <summary>距离下一次落雷的秒数。</summary>
    private float _nextStrike = 2.2f;

    public int PulseVersion { get; private set; }

    /// <summary>每组闪电开始时加一，供原版落雷声同步起播。</summary>
    public int StrikeVersion { get; private set; }

    /// <summary>
    /// 单位接触与水面反光使用的屏幕拾取探针。
    /// </summary>
    public Func<float, float, bool>? WaterProbe { get; set; }

    /// <summary>
    /// 风向：0=上，1=右上，2=右，3=右下，4=下，5=左下，6=左，7=左上，顺时针一圈。
    /// 对应原版的 8 向风：风纹、碎叶、落叶、碎石、浮尘与飞沙都沿这个方向走。
    /// </summary>
    public int WindDirection
    {
        get => _windDirection;
        set => _windDirection = (value % 8 + 8) % 8;
    }

    private int _windDirection = 6;

    /// <summary>当前风向的单位向量（屏幕坐标，Y 向下）。</summary>
    private float _dirX = -1f;
    private float _dirY;

    /// <summary>推进粒子与暴风雨计时；type 与 intensity 来自世界的天气状态。</summary>
    public void Update(float dt, WeatherType type, float intensity, int width, int height)
    {
        if (_viewWidth <= 0) _viewWidth = width;
        if (_viewHeight <= 0) _viewHeight = height;
        width = _fieldWidth;
        height = _fieldHeight;
        _time += dt;
        _intensity = Math.Clamp(intensity, 0f, 1f);

        // 8 向风：0 朝屏幕上方，顺时针每档 45 度
        var windAngle = _windDirection * MathF.PI / 4f;
        _dirX = MathF.Sin(windAngle);
        _dirY = -MathF.Cos(windAngle);

        AdvanceSurface(dt, type);
        var rainLevel = WeatherRules.RainLevel(type);
        if (rainLevel >= 0 || type == WeatherType.Hail)
            UpdateImpacts(intensity, rainLevel, dt);
        else
        {
            _activeSplashes = _activeRipples = 0;
            _impactBudget = _waterBudget = 0;
        }
        var rain = rainLevel < 0 ? 0f : MathF.Min(1f, intensity * RainDensity(rainLevel));

        var snowLevel = WeatherRules.SnowLevel(type);
        var snow = snowLevel < 0 ? 0f : MathF.Min(1f, intensity * SnowDensity(snowLevel));

        var wind = type is WeatherType.Wind or WeatherType.Storm or WeatherType.Sandstorm
                or WeatherType.Blizzard
            ? intensity
            : 0f;
        if (type == WeatherType.Storm)
            wind = MathF.Min(1f, wind * 1.2f);
        else if (type == WeatherType.Sandstorm)
            wind = MathF.Min(1f, wind * 1.35f);
        else if (type == WeatherType.Blizzard)
            wind = MathF.Min(1f, wind * 1.25f);

        UpdateDrops(Math.Clamp(rain, 0f, 1f), type, dt, width, height);
        AgeIceChips(dt, type);
        UpdateHail(_intensity, type, dt, width, height);
        UpdateFlakes(Math.Clamp(snow, 0f, 1f), snowLevel, Math.Clamp(wind, 0f, 1f), dt, width, height);
        UpdateGusts(Math.Clamp(wind, 0f, 1f), type, dt, width, height);
        UpdateDebris(Math.Clamp(wind, 0f, 1f), type, dt, width, height);
        UpdateLeaves(_intensity, type, dt, width, height);
        UpdateStones(_intensity, type, dt, width, height);
        UpdatePuffs(_intensity, type, dt, width, height);
        UpdateSand(_intensity, type, dt, width, height);
        UpdateGrit(_intensity, type, dt, width, height);
        UpdateScreenSand(_intensity, type, dt, width, height);

        // 极热的局部热浪团：随机位置出现、几秒后散掉，屏上只留两三团
        UpdateHeat(type, _intensity, dt);
        UpdateHeatDust(type, _intensity, dt, width, height);

        // 磁暴极光：维持一批高空光幕，并让带电粒子做布朗运动慢慢漂移
        UpdateAurora(type, _intensity, dt, width, height);

        // 近景雨珠随雨势分级增减；不是降雨天气时立即回收
        if (rainLevel >= 0)
            UpdateBeads(intensity, rainLevel, dt, width, height);
        else
            _activeBeads = 0;

        var lightning = type == WeatherType.Storm ? intensity : 0f;
        UpdateLightning(lightning, dt);
    }

    /// <summary>近景风沙在地图范围内随风移动，寿命结束后换位置。</summary>
    private void UpdateScreenSand(float intensity, WeatherType type, float dt, int width, int height)
    {
        if (type != WeatherType.Sandstorm)
        {
            _activeScreenSand = 0;
            return;
        }

        var target = (int)MathF.Round(Capacity(MaxScreenSand) * Math.Clamp(intensity, 0f, 1f));
        for (var i = 0; i < target; i++)
        {
            ref var grain = ref _screenSand[i];

            if (i >= _activeScreenSand)
                SpawnScreenSand(ref grain, width, height);

            grain.Life -= dt;

            // 不是钉死的：被风慢慢推着挪，速度远小于飞沙，读起来还是「糊在镜头上」
            grain.X += _dirX * 7f * dt;
            grain.Y += _dirY * 7f * dt;

            if (grain.Life <= 0f || grain.X < -40f || grain.X > width + 40f
                || grain.Y < -40f || grain.Y > height + 40f)
            {
                SpawnScreenSand(ref grain, width, height);
            }
        }

        _activeScreenSand = target;
    }

    private void SpawnScreenSand(ref ScreenSand grain, int width, int height)
    {
        grain.X = (float)_random.NextDouble() * width;

        // 偏下：风把沙吹到镜头的下半边更多
        grain.Y = height * (0.12f + 0.88f * MathF.Sqrt((float)_random.NextDouble()));

        // 六成是混在沙里的深色细砾：个头小、数量多，像砂土里掺的深褐粗砂
        grain.Dark = _random.NextDouble() < 0.60;

        if (grain.Dark)
        {
            grain.RadiusX = 3f + (float)_random.NextDouble() * 4.5f;
            grain.RadiusY = grain.RadiusX * (0.6f + (float)_random.NextDouble() * 0.6f);
            grain.Alpha = 0.50f + (float)_random.NextDouble() * 0.35f;
        }
        else
        {
            grain.RadiusX = 5f + (float)_random.NextDouble() * 22f;
            grain.RadiusY = grain.RadiusX * (0.55f + (float)_random.NextDouble() * 0.6f);
            grain.Alpha = 0.30f + (float)_random.NextDouble() * 0.45f;
        }

        grain.Life = 2.5f + (float)_random.NextDouble() * 6f;
        grain.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
    }

    /// <summary>镜头上的沙粒：最后画，像雨珠一样压在所有天气粒子之上、界面之下。</summary>
    private void DrawScreenSand(SpriteRenderer renderer, WeatherType type)
    {
        if (type != WeatherType.Sandstorm || _activeScreenSand <= 0)
            return;

        for (var i = 0; i < _activeScreenSand; i++)
        {
            var grain = _screenSand[i];
            if (!Project(ref grain.X, ref grain.Y, 35)) continue;
            grain.Alpha *= .44f * (1f - Proximity(grain.X, grain.Y));

            if (grain.Dark)
            {
                // 深色沙砾：先铺一圈稍大的灰褐暗晕把黄沙压下去，再落一颗暗褐的实心沙点；
                // 不要压成纯黑，砂砾本来就是脏兮兮的深褐，太黑会像屏幕上落了虫屎
                renderer.FillGlow(grain.X, grain.Y, grain.RadiusX * 1.25f, grain.RadiusY * 1.25f,
                    0.36f, 0.30f, 0.22f, grain.Alpha * 0.5f);
                renderer.FillGlow(grain.X, grain.Y, grain.RadiusX, grain.RadiusY,
                    0.20f, 0.16f, 0.12f, grain.Alpha);
                continue;
            }

            // 一粒沙用三块错开的柔光糊成，边缘不是规整的圆
            for (var k = 0; k < 3; k++)
            {
                var angle = grain.Phase + k * 2.1f;
                var offsetX = MathF.Cos(angle) * grain.RadiusX * 0.5f;
                var offsetY = MathF.Sin(angle) * grain.RadiusY * 0.5f;
                var scale = 0.55f + 0.12f * k;

                renderer.FillGlow(grain.X + offsetX, grain.Y + offsetY,
                    grain.RadiusX * scale, grain.RadiusY * scale,
                    0.74f, 0.60f, 0.36f, grain.Alpha * 0.6f);
            }
        }
    }

    /// <summary>绘制风沙、降水与闪电；闪电最后压在粒子之上。</summary>
    public void Draw(SpriteRenderer renderer, int width, int height, WeatherType type)
    {
        var rainLevel = WeatherRules.RainLevel(type);

        // 雾霾：把已画好的画面按远近轻度雾化，迷雾边缘与远景泛出雾蒙蒙的柔化
        if (type == WeatherType.Smog && _intensity > 0.01f)
            DrawHazeBlur(renderer, width, height, _intensity);

        // 磁暴极光：先压一层极夜底色与天顶辉光，再垂下流动的光幕，最后叠上电磁脉冲
        if (type == WeatherType.Aurora)
            DrawAurora(renderer, width, height);

        // 极热：先把干净画面整屏拷下来做热浪折射，再压暖色。
        // 必须放在最前面，拷到的才是没有天气层的场景
        if (type == WeatherType.Heat)
            DrawHeat(renderer, width, height, _intensity * (.12f + .88f * Daylight));

        // 沙尘暴：先压一层漫天土黄薄幕，再把尘带柔化、压上尘雾，最后才画风沙颗粒
        if (type == WeatherType.Sandstorm && _intensity > 0.01f)
            DrawSandAtmosphere(renderer, width, height);

        // 雨越大屏幕越雾蒙蒙：先蒙一层冷灰水汽，再画雨丝
        if (rainLevel >= 0)
            DrawRainVeil(renderer, width, height, rainLevel, _intensity);

        // 酸雨：在水汽之上再压一层病态的黄绿空气，整场雨都泛着腐蚀感
        if (type == WeatherType.AcidRain && _intensity > 0.01f)
            renderer.Fill(0f, 0f, width, height, 0.50f, 0.76f, 0.32f, 0.019f * _intensity);

        // 雪天气溶胶散射，强降雪时轻度柔化远景
        var frostLevel = WeatherRules.SnowLevel(type);
        if (frostLevel >= 0 && _intensity > 0.01f)
            DrawSnowFog(renderer, width, height, _intensity, frostLevel);

        // 落点贴着地面，压在雨丝之下
        DrawAir(renderer, width, height, type);
        _feetCount = 0;
        DrawImpacts(renderer);

        DrawDrops(renderer, type);
        DrawGusts(renderer, type);
        DrawPuffs(renderer, type);
        DrawSand(renderer, type);
        DrawGrit(renderer, type);
        DrawDebris(renderer, type);
        DrawLeaves(renderer);
        DrawStones(renderer);
        DrawFlakes(renderer);

        // 冰雹：冰粒沿风向下落，在陆地弹跳，入水激起涟漪
        if (type == WeatherType.Hail && _intensity > 0.01f)
            DrawHail(renderer, width, height, _intensity);

        // 酸雨：地面泛起缓慢浮起又破开的绿色腐蚀气泡
        if (type == WeatherType.AcidRain && _intensity > 0.01f)
            DrawAcidBubbles(renderer, width, height, _intensity);

        DrawLightning(renderer, height);

        // 近景雨珠压在最前面（界面之下）
        if (rainLevel >= 0)
            DrawBeads(renderer);

        // 沙尘暴近景沙粒最后绘制，挡在界面之下
        DrawScreenSand(renderer, type);
    }

    /// <summary>各类天气下雨丝的倾角：小雨几乎竖直，暴雨被风压得最斜。</summary>
    private float SlantFor(WeatherType type)
    {
        float slope = type switch
        {
            WeatherType.LightRain => .10f, WeatherType.HeavyRain => .34f,
            WeatherType.Rainstorm => .45f, WeatherType.Storm => .64f, _ => .21f
        };
        float gust = .94f + .12f * MathF.Sin(_time*1.27f) + .07f * MathF.Sin(_time*2.37f);
        return slope * _dirX * gust / (1f + .24f * _dirY);
    }

    /// <summary>各雨势的雨丝数量系数：小雨也有细细一层，暴雨铺满屏幕。</summary>
    private static float RainDensity(int level) => level switch
    {
        0 => 0.42f,
        1 => 0.55f,
        2 => 0.80f,
        _ => 1f,
    };

    /// <summary>各雪势的雪花数量系数：小雪也保证看得出在飘雪，暴风雪最密。</summary>
    private static float SnowDensity(int level) => level switch
    {
        0 => 0.40f,
        1 => 0.58f,
        2 => 0.78f,
        _ => 1f,
    };

    /// <summary>各雨势的下落速度系数：暴雨最快，小雨最慢。</summary>
    private static float RainSpeed(WeatherType type) => type switch
    {
        WeatherType.LightRain => 0.85f,
        WeatherType.HeavyRain => 1.18f,
        WeatherType.Rainstorm => 1.35f,
        WeatherType.Storm => 1.45f,
        _ => 1f,
    };

    /// <summary>在迎风边之外撒一颗粒子：沿垂直风向随机铺开，保证是从上游飘进来的。</summary>
    private void SpawnUpwind(out float x, out float y, int width, int height)
    {
        var reach = 0.5f * MathF.Sqrt(width * (float)width + (float)height * height) + 70f;
        var spread = (MathF.Abs(_dirY) * width + MathF.Abs(_dirX) * height) * 0.55f + 80f;
        var along = ((float)_random.NextDouble() * 2f - 1f) * spread;
        x = width * 0.5f - _dirX * reach - _dirY * along;
        y = height * 0.5f - _dirY * reach + _dirX * along;
    }

    /// <summary>粒子是否已经飘出下风侧：按沿风向的投影判断，8 个方向通用。</summary>
    private bool GoneDownwind(float x, float y, int width, int height, float pad)
    {
        var reach = 0.5f * MathF.Sqrt(width * (float)width + (float)height * height) + pad;
        return (x - width * 0.5f) * _dirX + (y - height * 0.5f) * _dirY > reach;
    }

    private void UpdateDrops(float intensity, WeatherType type, float dt, int width, int height)
    {
        var target = (int)MathF.Round(GraphicsQuality.Active.WeatherCount(Capacity(MaxDrops)) * intensity);
        var level = WeatherRules.RainLevel(type);
        var slant = SlantFor(type);
        var speedScale = RainSpeed(type);

        for (var i = 0; i < target; i++)
        {
            ref var drop = ref _drops[i];

            if (i >= _activeDrops)
                RespawnDrop(ref drop, width, height, anywhere: true, level);

            var speed = drop.Speed * speedScale * (1f + .24f * _dirY);
            drop.Y += speed * dt;
            // 横向速度按雨丝倾角与下落速度折算，雨丝看起来才是沿自己方向在落
            drop.X += speed * slant * dt;

            // Wrap the upwind edge to avoid a dry wedge on the windward side.
            if (drop.X < -40f) drop.X += width + 80f;
            if (drop.X > width + 40f) drop.X -= width + 80f;
            if (drop.Y < drop.Floor && drop.Y < height + 30f) continue;
            float hitX = drop.X - slant * (drop.Y - drop.Floor);
            if (!HitPool(hitX,drop.Floor) && (_impactBudget >= 1 || _waterBudget >= 1)
                && hitX >= 0 && hitX < width && drop.Floor < height
                && FieldTerrain(hitX, drop.Floor, out var terrain))
            {
                bool regular = _impactBudget >= 1;
                if (regular) _impactBudget -= 1;
                else _waterBudget -= 1;
                if (terrain == TerrainType.Water)
                {
                    SpawnRipple(hitX, drop.Floor, level, !regular);
                }
                else if (regular) SpawnSplash(hitX, drop.Floor, level);
            }
            RespawnDrop(ref drop, width, height, anywhere: false, level);
        }

        _activeDrops = target;
    }

    private void RespawnDrop(ref Drop drop, int width, int height, bool anywhere, int level)
    {
        level = Math.Clamp(level, 0, 3);
        var speedBase = level switch { 0 => 430f, 1 => 640f, 2 => 900f, _ => 1200f };
        var speedRange = level switch { 0 => 220f, 1 => 340f, 2 => 450f, _ => 500f };
        var lengthBase = level switch { 0 => 10f, 1 => 12f, 2 => 20f, _ => 30f };
        var lengthRange = level switch { 0 => 16f, 1 => 22f, 2 => 30f, _ => 40f };
        var alphaBase = level switch { 0 => 0.17f, 1 => 0.20f, 2 => 0.22f, _ => 0.30f };
        var alphaRange = level switch { 0 => 0.14f, 1 => 0.16f, 2 => 0.20f, _ => 0.22f };

        drop.X = (float)_random.NextDouble() * (width + 80f) - 40f;
        drop.Floor = (height + 680) * _random.NextSingle();
        drop.Y = drop.Floor - (anywhere ? _random.NextSingle() : 1) * (570 + 460*_random.NextSingle());
        drop.Speed = speedBase + (float)_random.NextDouble() * speedRange;
        drop.Length = lengthBase + (float)_random.NextDouble() * lengthRange;
        drop.Alpha = alphaBase + (float)_random.NextDouble() * alphaRange;
    }

    private void UpdateFlakes(float intensity, int level, float wind, float dt, int width, int height)
    {
        var target = (int)MathF.Round(GraphicsQuality.Active.WeatherCount(Capacity(MaxFlakes)) * intensity);
        // 越大的雪被风带得越斜：暴风雪几乎横着飞；风越紧，雪片落得越快、横漂也越远
        var drift = (level switch { 0 => 3f, 1 => 6f, 2 => 18f, _ => 70f }) * (1f + wind * 1.1f);
        var fallScale = 1f + wind * 1.1f;
        var swayScale = 0.7f + level * 0.23f;

        for (var i = 0; i < target; i++)
        {
            ref var flake = ref _flakes[i];

            if (i >= _activeFlakes)
                RespawnFlake(ref flake, width, height, anywhere: true, level);

            flake.Y += flake.Speed * fallScale * dt;
            flake.X += MathF.Sin(_time * 0.9f + flake.Phase) * flake.Swirl * swayScale * dt
                + _dirX * drift * dt;
            flake.Y += _dirY * drift * .42f * dt;
            flake.X += _flowX * dt * (.18f + .13f * MathF.Sin(flake.Phase));
            if (flake.X < -30) flake.X += width + 60;
            if (flake.X > width + 30) flake.X -= width + 60;

            if (flake.Y > height + 20f)
                RespawnFlake(ref flake, width, height, anywhere: false, level);
        }

        _activeFlakes = target;
    }

    private void RespawnFlake(ref Flake flake, int width, int height, bool anywhere, int level)
    {
        level = Math.Clamp(level, 0, 3);
        // 雪势越大落得越急：中雪约 95 像素/秒、大雪约 160、暴风雪约 265
        var speedBase = level switch { 0 => 30f, 1 => 58f, 2 => 100f, _ => 175f };
        var speedRange = level switch { 0 => 38f, 1 => 80f, 2 => 120f, _ => 180f };
        var sizeBase = level switch { 0 => 1.7f, 1 => 1.9f, 2 => 2.1f, _ => 2.6f };
        var sizeRange = level switch { 0 => 1.7f, 1 => 2.2f, 2 => 2.4f, _ => 2.4f };
        var alphaBase = level switch { 0 => 0.62f, 1 => 0.55f, 2 => 0.58f, _ => 0.65f };
        var alphaRange = level switch { 0 => 0.30f, 1 => 0.40f, 2 => 0.38f, _ => 0.32f };
        var swirlBase = level switch { 0 => 5f, 1 => 7f, 2 => 10f, _ => 14f };
        var swirlRange = level switch { 0 => 8f, 1 => 15f, 2 => 18f, _ => 24f };

        flake.X = (float)_random.NextDouble() * (width + 60f) - 30f;
        flake.Y = anywhere
            ? (float)_random.NextDouble() * height
            : -8f - (float)_random.NextDouble() * 40f;
        flake.Speed = speedBase + (float)_random.NextDouble() * speedRange;
        flake.Size = sizeBase + (float)_random.NextDouble() * sizeRange;
        flake.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        flake.Swirl = swirlBase + (float)_random.NextDouble() * swirlRange;
        flake.Alpha = alphaBase + (float)_random.NextDouble() * alphaRange;
    }

    private void UpdateGusts(float intensity, WeatherType type, float dt, int width, int height)
    {
        var target = (int)MathF.Round(GraphicsQuality.Active.WeatherCount(Capacity(MaxGusts)) * intensity);
        var speedScale = type == WeatherType.Sandstorm ? 1.7f : type == WeatherType.Storm ? 1.45f : 1f;

        for (var i = 0; i < target; i++)
        {
            ref var gust = ref _gusts[i];

            if (i >= _activeGusts)
                RespawnGust(ref gust, width, height, anywhere: true);

            // 以当前风向为基准，再叠一点每道风纹自己的偏角，避免整屏平行
            var tilt = gust.Tilt;
            var dx = _dirX * MathF.Cos(tilt) - _dirY * MathF.Sin(tilt);
            var dy = _dirX * MathF.Sin(tilt) + _dirY * MathF.Cos(tilt);
            gust.X += dx * gust.Speed * speedScale * dt;
            gust.Y += dy * gust.Speed * speedScale * dt;
            gust.Phase += dt * 3.2f;

            if (GoneDownwind(gust.X, gust.Y, width, height, gust.Length + 60f))
                RespawnGust(ref gust, width, height, anywhere: false);
        }

        _activeGusts = target;
    }

    private void RespawnGust(ref Gust gust, int width, int height, bool anywhere)
    {
        if (anywhere)
        {
            gust.X = (float)_random.NextDouble() * width;
            gust.Y = (float)_random.NextDouble() * height;
        }
        else
        {
            SpawnUpwind(out gust.X, out gust.Y, width, height);
        }
        gust.Speed = 500f + (float)_random.NextDouble() * 560f;
        gust.Length = 18f + (float)_random.NextDouble() * 40f;
        gust.Alpha = 0.25f + (float)_random.NextDouble() * 0.22f;
        // 每道风纹自己的倾角与弯曲方向，避免整屏像同一道波
        gust.Tilt = ((float)_random.NextDouble() - 0.5f) * 0.8f;
        gust.Curve = ((float)_random.NextDouble() - 0.5f) * 16f;
        gust.Thickness = 1f + (float)_random.NextDouble() * 0.9f;
        gust.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
    }

    /// <summary>碎叶 / 沙粒：随强风横向翻飞，数量按天气类型取（沙尘暴最多）。</summary>
    private void UpdateDebris(float intensity, WeatherType type, float dt, int width, int height)
    {
        var density = type switch
        {
            WeatherType.Wind => 0.55f,
            WeatherType.Storm => 0.75f,
            WeatherType.Sandstorm => 1f,
            _ => 0f,
        };

        var target = (int)MathF.Round(GraphicsQuality.Active.ParticleCount(Capacity(MaxDebris)) * Math.Clamp(intensity, 0f, 1f) * density);
        var speedScale = type == WeatherType.Sandstorm ? 1.3f : type == WeatherType.Storm ? 1.25f : 1f;

        for (var i = 0; i < target; i++)
        {
            ref var item = ref _debris[i];

            if (i >= _activeDebris)
                RespawnDebris(ref item, width, height, anywhere: true);

            // 主速度顺风，另加一股垂直于风向的抖动，看起来是被乱流抛着走
            var flutter = MathF.Sin(_time * 2.6f + item.Phase) * 42f;
            item.X += (_dirX * item.Speed * speedScale - _dirY * flutter) * dt;
            item.Y += (_dirY * item.Speed * speedScale + _dirX * flutter) * dt;
            item.Spin += item.SpinSpeed * dt;

            if (GoneDownwind(item.X, item.Y, width, height, 30f))
                RespawnDebris(ref item, width, height, anywhere: false);
        }

        _activeDebris = target;
    }

    private void RespawnDebris(ref Debris item, int width, int height, bool anywhere)
    {
        if (anywhere)
        {
            item.X = (float)_random.NextDouble() * width;
            item.Y = (float)_random.NextDouble() * height;
        }
        else
        {
            SpawnUpwind(out item.X, out item.Y, width, height);
        }
        item.Speed = 480f + (float)_random.NextDouble() * 460f;
        item.Size = 4f + (float)_random.NextDouble() * 5f;
        item.Spin = (float)_random.NextDouble() * MathF.PI * 2f;
        item.SpinSpeed = (2f + (float)_random.NextDouble() * 5f) * (_random.Next(2) == 0 ? -1f : 1f);
        item.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        item.Alpha = 0.28f + (float)_random.NextDouble() * 0.32f;
    }

    /// <summary>刮风 / 暴风雨时零星飘过的落叶：常绿、枯黄、枯褐三色，边翻转边被阵风推着走。</summary>
    private void UpdateLeaves(float intensity, WeatherType type, float dt, int width, int height)
    {
        var density = type switch
        {
            WeatherType.Wind => 1f,
            WeatherType.Storm => 0.7f,
            _ => 0f,
        };

        var target = (int)MathF.Round(GraphicsQuality.Active.ParticleCount(Capacity(MaxLeaves)) * Math.Clamp(intensity, 0f, 1f) * density);

        for (var i = 0; i < target; i++)
        {
            ref var leaf = ref _leaves[i];

            if (i >= _activeLeaves)
                RespawnLeaf(ref leaf, width, height, anywhere: true);

            // 风一紧一松：速度带低频起伏，叶子看起来是一阵一阵被推着走
            var gusty = 1f + 0.35f * MathF.Sin(_time * 1.3f + leaf.Phase);
            var flutter = MathF.Sin(_time * 2.2f + leaf.Phase) * leaf.Flutter;
            leaf.X += (_dirX * leaf.Speed * gusty - _dirY * flutter) * dt;
            leaf.Y += (_dirY * leaf.Speed * gusty + _dirX * flutter) * dt;
            // 一边翻一边慢慢往下飘
            leaf.Y += 14f * dt;
            leaf.Spin += leaf.SpinSpeed * dt;

            if (GoneDownwind(leaf.X, leaf.Y, width, height, 30f))
                RespawnLeaf(ref leaf, width, height, anywhere: false);
        }

        _activeLeaves = target;
    }

    private void RespawnLeaf(ref Leaf leaf, int width, int height, bool anywhere)
    {
        if (anywhere)
        {
            leaf.X = (float)_random.NextDouble() * width;
            leaf.Y = (float)_random.NextDouble() * height;
        }
        else
        {
            SpawnUpwind(out leaf.X, out leaf.Y, width, height);
        }
        leaf.Speed = 220f + (float)_random.NextDouble() * 260f;
        leaf.Size = 5f + (float)_random.NextDouble() * 4f;
        leaf.Spin = (float)_random.NextDouble() * MathF.PI * 2f;
        leaf.SpinSpeed = (2.4f + (float)_random.NextDouble() * 4.6f) * (_random.Next(2) == 0 ? -1f : 1f);
        leaf.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        leaf.Flutter = 26f + (float)_random.NextDouble() * 40f;
        leaf.Alpha = 0.45f + (float)_random.NextDouble() * 0.25f;
        leaf.Tint = (float)_random.NextDouble();
        // 卷曲方向与程度：不让叶子是平的一片，总带点弯
        var curlSign = _random.Next(2) == 0 ? -1f : 1f;
        leaf.Curl = curlSign * (0.45f + (float)_random.NextDouble() * 0.55f);
    }

    /// <summary>刮风与沙尘暴里被风推着滚的碎石：数量很少，贴着地面翻着走。</summary>
    private void UpdateStones(float intensity, WeatherType type, float dt, int width, int height)
    {
        var density = type switch
        {
            WeatherType.Wind => .14f,
            WeatherType.Sandstorm => .56f,
            _ => 0f,
        };

        var target = (int)MathF.Round(Capacity(MaxStones) * Math.Clamp(intensity, 0f, 1f) * density);

        for (var i = 0; i < target; i++)
        {
            ref var stone = ref _stones[i];

            if (i >= _activeStones)
                RespawnStone(ref stone, width, height, anywhere: true);

            // 石头沉，风推得慢，只在阵风最紧时弹起来一点
            var gusty = 1f + 0.25f * MathF.Sin(_time * 1.1f + stone.Phase);
            stone.X += _dirX * stone.Speed * gusty * dt;
            stone.Y += _dirY * stone.Speed * gusty * dt;
            // 石头压秤：顺风滚的同时被重力往下带，只在阵风最紧时弹起一点
            stone.Y += 26f * dt - MathF.Abs(MathF.Sin(_time * 3.4f + stone.Phase)) * stone.Hop * dt;
            stone.Spin += stone.SpinSpeed * dt;

            if (GoneDownwind(stone.X, stone.Y, width, height, 30f))
                RespawnStone(ref stone, width, height, anywhere: false);
        }

        _activeStones = target;
    }

    private void RespawnStone(ref Stone stone, int width, int height, bool anywhere)
    {
        if (anywhere)
        {
            stone.X = (float)_random.NextDouble() * width;
            // 石头贴着地面滚，只在下半屏出现
            stone.Y = height * (0.35f + 0.65f * (float)_random.NextDouble());
        }
        else
        {
            SpawnUpwind(out stone.X, out stone.Y, width, height);
            // 横向风时仍压在下半屏，免得石头从天上飘下来
            if (MathF.Abs(_dirY) < 0.3f)
                stone.Y = MathF.Max(stone.Y, height * 0.35f);
        }
        stone.Speed = 170f + (float)_random.NextDouble() * 210f;
        stone.Size = 1.6f + (float)_random.NextDouble() * 1.5f;
        stone.Spin = (float)_random.NextDouble() * MathF.PI * 2f;
        stone.SpinSpeed = (3f + (float)_random.NextDouble() * 5f) * (_random.Next(2) == 0 ? -1f : 1f);
        stone.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        stone.Hop = 30f + (float)_random.NextDouble() * 45f;
        stone.Alpha = 0.68f + (float)_random.NextDouble() * 0.27f;
        stone.Tint = (float)_random.NextDouble();
    }

    /// <summary>刮风 / 暴风雨 / 沙尘暴 / 暴风雪的浮尘团：被风推着走的横向柔光斑，做出浑浊的空气感。</summary>
    private void UpdatePuffs(float intensity, WeatherType type, float dt, int width, int height)
    {
        if (type is not (WeatherType.Wind or WeatherType.Storm or WeatherType.Sandstorm
            or WeatherType.Blizzard))
        {
            _activePuffs = 0;
            return;
        }

        var density = type switch
        {
            WeatherType.Wind => 0.7f,
            WeatherType.Storm => 0.85f,
            WeatherType.Blizzard => 0.65f,
            _ => 1f,
        };
        var target = (int)MathF.Round(Capacity(MaxPuffs) * Math.Clamp(intensity, 0f, 1f) * density);
        var speedScale = type switch
        {
            WeatherType.Storm => 1.35f,
            WeatherType.Sandstorm => 1.15f,
            WeatherType.Blizzard => 1.2f,
            _ => 1f,
        };

        for (var i = 0; i < target; i++)
        {
            ref var puff = ref _puffs[i];

            if (i >= _activePuffs)
                RespawnPuff(ref puff, width, height, anywhere: true, type);

            puff.Phase += 0.9f * dt;
            var wobble = MathF.Sin(puff.Phase + puff.X * 0.004f) * puff.Wobble;
            puff.X += (_dirX * puff.Speed * speedScale - _dirY * wobble) * dt;
            puff.Y += (_dirY * puff.Speed * speedScale + _dirX * wobble) * dt;

            if (GoneDownwind(puff.X, puff.Y, width, height, puff.RadiusX + 40f))
                RespawnPuff(ref puff, width, height, anywhere: false, type);
        }

        _activePuffs = target;
    }

    private void RespawnPuff(ref Puff puff, int width, int height, bool anywhere, WeatherType type)
    {
        var sandstorm = type == WeatherType.Sandstorm;
        if (anywhere)
        {
            puff.X = (float)_random.NextDouble() * width;
            puff.Y = (float)_random.NextDouble() * height;
        }
        else
        {
            SpawnUpwind(out puff.X, out puff.Y, width, height);
        }
        puff.Speed = 160f + (float)_random.NextDouble() * 260f;
        puff.RadiusX = (sandstorm ? 50f : 40f) + (float)_random.NextDouble() * (sandstorm ? 90f : 60f);
        puff.RadiusY = (sandstorm ? 12f : 9f) + (float)_random.NextDouble() * (sandstorm ? 22f : 12f);
        puff.Alpha = (sandstorm ? 0.05f : 0.04f) + (float)_random.NextDouble() * (sandstorm ? 0.07f : 0.05f);
        puff.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        puff.Wobble = 6f + (float)_random.NextDouble() * 18f;
    }

    /// <summary>
    /// 飞沙层：被风自右向左卷着走的细沙粒。沙尘暴最密，刮风与暴风雨只取一部分，
    /// 暴风雪里换成偏白的雪粒，横向拉出被风卷起的雪雾；真正的大颗粒与拖痕靠这层读出来。
    /// </summary>
    private void UpdateSand(float intensity, WeatherType type, float dt, int width, int height)
    {
        if (type is not (WeatherType.Wind or WeatherType.Storm or WeatherType.Sandstorm
            or WeatherType.Blizzard))
        {
            _activeSand = 0;
            return;
        }

        var density = type switch
        {
            WeatherType.Wind => 0.40f,
            WeatherType.Storm => 0.60f,
            WeatherType.Blizzard => 0.34f,
            _ => 1f,
        };
        var target = (int)MathF.Round(Capacity(MaxSand) * Math.Clamp(intensity, 0f, 1f) * density);
        var speedScale = type switch
        {
            WeatherType.Storm => 1.25f,
            WeatherType.Wind => 0.9f,
            WeatherType.Blizzard => 1.15f,
            _ => 1f,
        };

        for (var i = 0; i < target; i++)
        {
            ref var grain = ref _sand[i];

            if (i >= _activeSand)
                RespawnSand(ref grain, width, height, anywhere: true, type);

            var wobble = MathF.Sin(_time * 3.1f + grain.Phase) * grain.Wobble;
            grain.X += (_dirX * grain.Speed * speedScale - _dirY * wobble) * dt;
            grain.Y += (_dirY * grain.Speed * speedScale + _dirX * wobble) * dt;
            // 沙粒被风托着慢慢往下沉，不是原地抖动
            grain.Y += 9f * dt;

            if (GoneDownwind(grain.X, grain.Y, width, height, 30f))
                RespawnSand(ref grain, width, height, anywhere: false, type);
        }

        _activeSand = target;
    }

    private void RespawnSand(ref Sand grain, int width, int height, bool anywhere, WeatherType type)
    {
        // 0 = 远处的小沙点，1 = 近处一闪而过的大颗粒
        var depth = (float)_random.NextDouble();

        // 越靠画面下方越密：风沙是从地面被卷起来的
        var groundBias = MathF.Sqrt((float)_random.NextDouble()) * height;
        if (anywhere)
        {
            grain.X = (float)_random.NextDouble() * width;
            grain.Y = groundBias;
        }
        else
        {
            SpawnUpwind(out grain.X, out grain.Y, width, height);
            // 横向风时气流贴近地面，仍压在下半屏
            if (MathF.Abs(_dirY) < 0.3f)
                grain.Y = MathF.Max(grain.Y, groundBias);
        }
        grain.Speed = 320f + depth * 620f;
        grain.Length = 4f + depth * 12f + (float)_random.NextDouble() * 6f;
        grain.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        grain.Wobble = 12f + (float)_random.NextDouble() * 46f;
        grain.Size = 0.7f + depth * 1.3f;
        // 刮风只是零星飞尘，沙尘暴才是满天沙
        grain.Alpha = type == WeatherType.Sandstorm
            ? 0.18f + depth * 0.34f + (float)_random.NextDouble() * 0.12f
            : 0.14f + depth * 0.22f + (float)_random.NextDouble() * 0.10f;
    }

    /// <summary>近景沙团：最靠近镜头的一层，画在飞沙之后，一团团把画面挡掉一些。</summary>
    private void DrawGrit(SpriteRenderer renderer, WeatherType type)
    {
        if (type != WeatherType.Sandstorm || _activeGrit <= 0)
            return;

        for (var i = 0; i < _activeGrit; i++)
        {
            var grit = _grit[i];
            if (!Project(ref grit.X, ref grit.Y, 620)) continue;
            grit.RadiusX *= _zoom;
            grit.RadiusY *= _zoom;

            // 每团由三块错开的柔光叠成，轮廓不再是一个规整的椭圆，更像被风扯散的沙云
            for (var k = 0; k < 3; k++)
            {
                var angle = grit.Phase + k * 2.1f;
                var offsetX = MathF.Cos(angle) * grit.RadiusX * 0.45f;
                var offsetY = MathF.Sin(angle) * grit.RadiusY * 0.45f;
                var scale = 0.62f + 0.16f * k;

                renderer.FillGlow(grit.X + offsetX, grit.Y + offsetY,
                    grit.RadiusX * scale, grit.RadiusY * scale,
                    0.78f, 0.64f, 0.40f, grit.Alpha * 0.37f);
            }
        }
    }

    /// <summary>
    /// 沙尘暴的近景沙：风把一团团沙从上游吹进画面、再从下游吹走，
    /// 每团都是一大块糊开的沙影，掠过镜头时会实打实地挡住一片地形。
    /// 只有沙尘暴才起这一层，其余天气立即收干净。
    /// </summary>
    private void UpdateGrit(float intensity, WeatherType type, float dt, int width, int height)
    {
        if (type != WeatherType.Sandstorm)
        {
            _activeGrit = 0;
            return;
        }

        var target = (int)MathF.Round(GraphicsQuality.Active.ParticleCount(Capacity(MaxGrit)) * Math.Clamp(intensity, 0f, 1f));
        for (var i = 0; i < target; i++)
        {
            ref var grit = ref _grit[i];

            if (i >= _activeGrit)
                RespawnGrit(ref grit, width, height, anywhere: true);

            grit.Phase += dt * (0.7f + grit.Speed * 0.002f);

            // 横向漂移为主，再叠一点上下起伏，像被风卷着打旋
            var wobble = MathF.Sin(grit.Phase) * 24f;
            grit.X += (_dirX * grit.Speed - _dirY * wobble) * dt;
            grit.Y += (_dirY * grit.Speed + _dirX * wobble + 8f) * dt;

            if (GoneDownwind(grit.X, grit.Y, width, height,
                MathF.Max(grit.RadiusX, grit.RadiusY) + 80f))
            {
                RespawnGrit(ref grit, width, height, anywhere: false);
            }
        }

        _activeGrit = target;
    }

    private void RespawnGrit(ref Grit grit, int width, int height, bool anywhere)
    {
        if (anywhere)
        {
            grit.X = (float)_random.NextDouble() * width;
            grit.Y = (float)_random.NextDouble() * height;
        }
        else
        {
            SpawnUpwind(out grit.X, out grit.Y, width, height);
        }

        grit.Speed = 210f + (float)_random.NextDouble() * 260f;
        grit.RadiusX = 55f + (float)_random.NextDouble() * 130f;
        grit.RadiusY = grit.RadiusX * (0.42f + (float)_random.NextDouble() * 0.34f);
        // 有浓有淡：淡的只是一层沙影，浓的能挡住半屏
        grit.Alpha = 0.22f + (float)_random.NextDouble() * 0.30f;
        grit.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
    }

    /// <summary>雨势分级对应的镜头水珠数量上限：小雨几乎不挂，暴雨挂满。</summary>
    private static int BeadTarget(int level) => level switch
    {
        0 => 2,
        1 => 14,
        2 => 36,
        _ => 64,
    };

    private void UpdateBeads(float intensity, int level, float dt, int width, int height)
    {
        var target = (int)MathF.Round(Capacity(BeadTarget(level)) * Math.Clamp(intensity, 0f, 1f));

        for (var i = 0; i < target; i++)
        {
            ref var bead = ref _beads[i];

            if (i >= _activeBeads)
                SpawnBead(ref bead, width, height, anywhere: true, level);

            bead.Y += bead.Speed * dt * (.76f + .59f * MathF.Sin(_time*1.9f+bead.X*.04f));
            bead.X += MathF.Sin(_time * 0.7f + bead.Y * 0.02f) * 1.5f * dt;

            if (bead.Y > height + bead.Radius * 2f)
                SpawnBead(ref bead, width, height, anywhere: false, level);
        }

        _activeBeads = target;
    }

    private void SpawnBead(ref Bead bead, int width, int height, bool anywhere, int level)
    {
        bead.Radius = 2f + level * 0.6f + (float)_random.NextDouble() * (3f + level * 1.4f);
        bead.X = (float)_random.NextDouble() * width;
        bead.Y = anywhere ? (float)_random.NextDouble() * height : -bead.Radius * 2f;
        // 一部分几乎不动，像挂在镜头上的水珠；一部分缓慢下滑
        bead.Speed = MathF.Max(0, bead.Radius - 4f) * (2f + 3f * (float)_random.NextDouble());
        bead.Alpha = .064f + level * .012f + (float)_random.NextDouble() * .075f;
    }

    // Limit visible contacts, but take them only from actual paths.
    private void UpdateImpacts(float intensity, int level, float dt)
    {
        // 过期就回收：把末尾的搬过来再缩短计数，遍历里不留空位
        for (var i = 0; i < _activeRipples; i++)
        {
            _ripples[i].Age += dt;
            if (_ripples[i].Age < _ripples[i].Life)
                continue;

            _ripples[i] = _ripples[--_activeRipples];
            i--;
        }

        for (var i = 0; i < _activeSplashes; i++)
        {
            _splashes[i].Age += dt;
            if (_splashes[i].Age < _splashes[i].Life)
                continue;

            _splashes[i] = _splashes[--_activeSplashes];
            i--;
        }

        // 强雨额外采样真实落水点。陆地仍用原预算，避免水花同时铺满地面。
        float rate = level switch { 2 => 115, 3 => 205, _ => 0 };
        _waterBudget = rate == 0 ? 0 : MathF.Min(7*_density, _waterBudget + rate * intensity * dt * _density);
        _impactBudget = level < 0 ? 0 : MathF.Min(10*_density, _impactBudget + ImpactRate(level) * intensity * dt * _density);
    }

    /// <summary>每档雨势每秒落下的可见落点数：小雨稀稀拉拉，暴雨连成一片。</summary>
    private static float ImpactRate(int level) => level switch
    {
        0 => 9f,
        1 => 26f,
        2 => 52f,
        _ => 84f,
    };

    private void SpawnSplash(float x, float y, int level)
    {
        if (_activeSplashes >= _splashes.Length)
            return;

        ref var splash = ref _splashes[_activeSplashes++];
        splash.X = x;
        splash.Y = y;
        splash.Age = 0f;
        splash.Life = 0.18f + (float)_random.NextDouble() * 0.10f;
        splash.Size = (2.85f + level * 1.1f) * (0.8f + (float)_random.NextDouble() * 0.5f);
        splash.Spin = (float)_random.NextDouble() * MathF.PI * 2f;
        splash.Alpha = 0.42f + level * 0.07f;
    }

    private void SpawnRipple(float x, float y, int level, bool fine = false)
    {
        if (_activeRipples >= _ripples.Length)
            return;

        ref var ripple = ref _ripples[_activeRipples++];
        ripple.X = x;
        ripple.Y = y;
        ripple.Age = 0f;
        ripple.Life = 0.55f + (float)_random.NextDouble() * 0.25f;
        ripple.MaxRadius = (8f + level * 2.6f) * (0.75f + (float)_random.NextDouble() * 0.5f);
        ripple.Alpha = 0.34f + level * 0.07f;
        if (fine)
        {
            ripple.Life *= .72f;
            ripple.MaxRadius *= .67f;
            ripple.Alpha *= .77f;
        }
    }

    /// <summary>
    /// 落点表现：先画水面涟漪，再画地面水花。两者都躺在地面平面上，
    /// 纵向按等距投影压扁；中心亮斑用柔光，环与水珠合并成一次线批提交。
    /// </summary>
    private void DrawImpacts(SpriteRenderer renderer)
    {
        if (_activeRipples > 0)
        {
            renderer.BeginLineBatch();
            for (var i = 0; i < _activeRipples; i++)
            {
                var ripple = _ripples[i];
                if (!Project(ref ripple.X, ref ripple.Y, 110)) continue;
                ripple.MaxRadius *= _zoom;
                var t = Math.Clamp(ripple.Age / ripple.Life, 0f, 1f);
                AddRippleRing(renderer, ripple, t, 1f);

                // 外圈散到三成才起内圈，看起来是一圈追着一圈荡开
                if (t > 0.3f)
                    AddRippleRing(renderer, ripple, (t - 0.3f) / 0.7f, 0.6f);
            }
            renderer.EndLineBatch();
        }

        if (_activeSplashes <= 0)
            return;

        // 中心一闪：水花刚炸开那一瞬的亮斑，比水珠淡得更快
        for (var i = 0; i < _activeSplashes; i++)
        {
            var splash = _splashes[i];
            if (!Project(ref splash.X, ref splash.Y, 70)) continue;
            splash.Size *= _zoom;
            var t = Math.Clamp(splash.Age / splash.Life, 0f, 1f);
            var flash = 1f - MathF.Min(1f, t / 0.4f);
            if (flash <= 0f)
                continue;

            var radius = splash.Size * (0.45f + t * 0.9f);
            renderer.FillGlow(splash.X, splash.Y, radius, radius * GroundSquash,
                0.86f, 0.91f, 1f, splash.Alpha * flash);
        }

        renderer.BeginLineBatch();
        for (var i = 0; i < _activeSplashes; i++)
        {
            var splash = _splashes[i];
            if (!Project(ref splash.X, ref splash.Y, 70)) continue;
            splash.Size *= _zoom;
            var t = Math.Clamp(splash.Age / splash.Life, 0f, 1f);
            var fade = 1f - t;

            // 主水柱：落点上方两撇短亮线，先竖后往外撇，正是「啪嗒」溅起来的那一下
            if (t < 0.45f)
            {
                var rise = 1f - t / 0.45f;
                var lean = splash.Size * (0.22f + 1.5f * t);
                var height = splash.Size * (0.95f + 0.55f * rise);
                var crownAlpha = splash.Alpha * rise * 1.1f;

                renderer.AddLine(splash.X, splash.Y, splash.X - lean, splash.Y - height,
                    1.5f, 0.90f, 0.95f, 1f, crownAlpha);
                renderer.AddLine(splash.X, splash.Y, splash.X + lean, splash.Y - height,
                    1.5f, 0.90f, 0.95f, 1f, crownAlpha);
            }

            // 三颗水珠斜着溅起再落回地面，画成一小段运动拖影；
            // 每颗的力度都不同，不会同步动作像一朵小花
            for (var d = 0; d < 3; d++)
            {
                var angle = splash.Spin + d * (MathF.PI * 2f / 3f);
                var power = splash.Size * (0.78f + d * 0.14f);
                DropletOffset(angle, t, power, out var x0, out var y0);
                DropletOffset(angle, MathF.Min(1f, t + 0.18f), power, out var x1, out var y1);

                renderer.AddLine(splash.X + x0, splash.Y + y0, splash.X + x1, splash.Y + y1,
                    1.3f, 0.88f, 0.93f, 1f, splash.Alpha * fade * 1.1f);
            }
        }
        renderer.EndLineBatch();
    }

    /// <summary>涟漪的一圈：扩散先快后慢，亮度随半径荡开而衰减。</summary>
    private static void AddRippleRing(SpriteRenderer renderer, in Ripple ripple, float t, float strength)
    {
        var grow = 1f - (1f - t) * (1f - t);
        var fade = (1f - t) * (1f - t) * strength;
        AddGroundRing(renderer, ripple.X, ripple.Y, ripple.MaxRadius * grow,
            ripple.Alpha * fade, 1.6f - t * 0.7f);
    }

    /// <summary>在地面平面上画一圈扁环：纵向按等距投影压扁，半径以横向像素计。</summary>
    private static void AddGroundRing(SpriteRenderer renderer, float x, float y, float radius,
        float alpha, float thickness)
    {
        if (alpha <= 0.004f || radius <= 0.4f)
            return;

        var ry = radius * GroundSquash;
        for (var s = 0; s < RingSegments; s++)
        {
            renderer.AddLine(x + Ring[s].X * radius, y + Ring[s].Y * ry,
                x + Ring[s+1].X * radius, y + Ring[s+1].Y * ry,
                thickness, 0.86f, 0.92f, 1f, alpha);
        }
    }

    /// <summary>水珠在 t 时刻相对落点的偏移：横向四散（按地面压扁），纵向先抛起再落回。</summary>
    private static void DropletOffset(float angle, float t, float size, out float x, out float y)
    {
        var spread = size * (0.35f + 1.9f * t);
        var lift = size * 1.7f * MathF.Sin(MathF.PI * MathF.Min(1f, t * 1.1f));
        x = MathF.Cos(angle) * spread;
        y = MathF.Sin(angle) * spread * GroundSquash - lift;
    }

    private int PickBoltCount()
    {
        // 只统计地图内的有效地格。上限随面积的平方根增长，避免特大地图落雷过密。
        if (_sites.Count == 0) return 0;
        int limit = Math.Min(_bolts.Length, (int)MathF.Ceiling(MathF.Sqrt(_sites.Count / 2000f)));
        return _stormRandom.Next(Math.Max(1, limit / 2), limit + 1);
    }

    private void UpdateLightning(float intensity, float dt)
    {
        if (intensity <= .05f)
        {
            _boltCount = 0;
            _nextStrike = 2.2f;
            return;
        }

        _nextStrike -= dt;
        if (_nextStrike <= 0)
        {
            // 短促的放电簇之间留出长短不同的雨声空隙。
            float gap = _stormRandom.NextSingle();
            _nextStrike = 5.1f + 6.4f * gap * gap;
            int requested = PickBoltCount();
            // 仍然随机错峰，但把最后一道的起劈时间限制在 4 秒内，留足回击和淡出时间。
            float maxSpacing = MathF.Min(.665f, 4f / Math.Max(1, requested - 1));
            _boltCount = 0;
            float start = 0;
            for (int i = 0; i < requested; ++i)
            {
                if (!PickStrike(i, out float x, out float y)) break;
                var bolt = _bolts[_boltCount++] ??= new Bolt();
                BuildBolt(bolt, x, y);
                float variation = _stormRandom.NextSingle();
                bolt.Age = -start + MathF.Min(.018f, dt);
                bolt.Travel = .155f + .075f * _stormRandom.NextSingle();
                bolt.Tail = .17f + .23f * _stormRandom.NextSingle();
                bolt.Brightness = (1 - .32f * variation) * (i == 0 ? 1 : .50f + .39f * _stormRandom.NextSingle());
                float spacing = _stormRandom.NextSingle();
                start += .085f + (maxSpacing - .085f) * spacing * spacing;
            }
            if (_boltCount > 0) StrikeVersion++;
            return;
        }
        for (int i = 0; i < _boltCount; i++) _bolts[i].Age += dt;
    }

    private void BuildBolt(Bolt bolt, float endX, float endY)
    {
        var _boltX = bolt.X;
        var _boltY = bolt.Y;
        var _branchX = bolt.BranchX;
        var _branchY = bolt.BranchY;
        float length = 620 + 320 * _stormRandom.NextSingle();
        _boltX[0] = endX + (_stormRandom.NextSingle() - .5f) * 340;
        _boltY[0] = endY - length;
        _boltX[^1] = endX;
        _boltY[^1] = endY;
        // Midpoint displacement: big bends first, finer kinks on each subdivision.
        for (int step = BoltPoints-1; step >= 2; step /= 2)
        for (int i=0;i<BoltPoints-1;i+=step)
        {
            int j = i + step/2;
            float scale = step * length / (BoltPoints-1);
            _boltX[j] = (_boltX[i]+_boltX[i+step])*.5f + (_random.NextSingle()-.5f)*scale*.39f;
            _boltY[j] = (_boltY[i]+_boltY[i+step])*.5f + (_random.NextSingle()-.5f)*scale*.16f;
        }
        int root = bolt.Root = _random.Next(7,20);
        _branchX[0] = _boltX[root];
        _branchY[0] = _boltY[root];
        float sign = _random.Next(2)==0 ? -1 : 1;
        for (int i=1;i<BranchPoints;i++)
        {
            _branchX[i] = _branchX[i-1] + sign*length*(.012f+(_random.NextSingle()-.5f)*.048f);
            _branchY[i] = _branchY[i-1] + length*(.008f+_random.NextSingle()*.018f);
        }
    }

    private static float Frac(float value) => value - MathF.Floor(value);

    /// <summary>冰雹：维持一批斜向砸下的冰粒，数量随强度平滑增减。</summary>
    private void UpdateHail(float intensity, WeatherType type, float dt, int width, int height)
    {
        if (type != WeatherType.Hail || intensity <= 0.01f)
        {
            _activeHails = 0;
            return;
        }

        var target = (int)MathF.Round(Capacity(MaxHails) * Math.Clamp(intensity, 0f, 1f));
        for (var i = 0; i < target; i++)
        {
            ref var hail = ref _hails[i];
            if (i >= _activeHails)
                RespawnHail(ref hail, width, height, anywhere: true);

            AdvanceHail(ref hail, dt, width, height);
        }
        _activeHails = target;
    }

    private void RespawnHail(ref Hail ice, int width, int height, bool anywhere)
    {
        ice.Bounce = 0;
        ice.Rest = 0;
        ice.Floor = (height + 630) * _random.NextSingle();
        ice.X = _random.NextSingle() * width;
        ice.Y = ice.Floor - (anywhere ? _random.NextSingle() : 1) * (520 + 420*_random.NextSingle());
        ice.VY = (780 + _random.NextSingle()*570) * (1 + .14f*_dirY);
        ice.VX = _dirX * ice.VY * .22f + (_random.NextSingle()-.5f)*65;
        ice.Size = 1.6f + 1.85f*_random.NextSingle();
        ice.Alpha = .58f + .28f*_random.NextSingle();
    }

    private void DrawHail(SpriteRenderer r, int width, int height, float intensity)
    {
        r.Fill(0,0,width,height,.72f,.79f,.86f,.045f*intensity);
        r.BeginLineBatch();
        for (int i = 0; i < _activeHails; ++i)
        {
            var ice = _hails[i];
            if (!Project(ref ice.X, ref ice.Y, 75)) continue;
            ice.Floor = ScreenY(_fieldTop + ice.Floor*_fieldUnit);
            ice.Size *= DetailScale;
            float x = ice.X, y = ice.Y, a = ice.Alpha * intensity;
            float size = ice.Size;
            if (ice.Bounce == 0)
            {
                float exposure = .007f + .002f * ice.Size;
                r.AddLine(x-ice.VX*exposure,y-ice.VY*exposure,x,y,size*.8f,.75f,.85f,1,a*.35f);
            }
            else
            {
                if (ice.Rest > 0) a *= MathF.Min(1, ice.Rest * 5);
                float shade = MathF.Max(0, 1-(ice.Floor-y)/(13*_zoom));
                r.AddLine(x-size*.7f,ice.Floor+1,x+size*.8f,ice.Floor+1,size*.64f,.11f,.16f,.23f,a*shade*.65f);
                r.AddLine(x-size*.44f,y+.45f,x+size*.44f,y+.45f,size*.93f,.46f,.64f,.78f,a);
            }
            r.AddLine(x-size*.42f,y,x+size*.32f,y-size*.14f,size*.75f,.94f,.98f,1,a);
        }
        DrawIceChips(r, intensity);
        r.EndLineBatch();
    }

    private void DrawAcidBubbles(SpriteRenderer renderer, int width, int height, float intensity)
    {
        for (int i=0; i<_activeSplashes; ++i)
        {
            var s = _splashes[i];
            if (!Project(ref s.X, ref s.Y, 70)) continue;
            s.Size *= _zoom;
            float t = s.Age / s.Life;
            float a = MathF.Sin(MathF.PI*t)*intensity;
            float x = s.X + _dirX*t*6, y = s.Y - t*12;
            renderer.FillGlow(x,y,4+6*t,5+10*t,.79f,.9f,.57f,a*.27f,12);
            renderer.FillGlow(s.X,s.Y,6,2,.85f,1,.5f,a*.43f,10);
        }
    }

    private void DrawDrops(SpriteRenderer renderer, WeatherType type)
    {
        if (_activeDrops <= 0)
            return;

        var slant = SlantFor(type);

        // 雨越大，雨丝越亮越粗：小雨是几乎透明的细丝，暴雨是压暗背景上的粗白线
        var level = Math.Clamp(WeatherRules.RainLevel(type), 0, 3);
        var r = 0.78f - level * 0.042f;
        var g = 0.85f - level * 0.04f;
        var b = 0.97f - level * 0.03f;

        // 酸雨的雨丝不是水：换成病态的黄绿色，落下来像在腐蚀空气
        if (type == WeatherType.AcidRain)
        {
            r = .75f;
            g = .86f;
            b = .60f;
        }



        renderer.BeginLineBatch();
        for (var i = 0; i < _activeDrops; i++)
        {
            var drop = _drops[i];
            if (!Project(ref drop.X, ref drop.Y, 130)) continue;
            drop.Length *= DetailScale;
            float depth = .52f + (i % 5) * .14f;
            float thickness = MathF.Max(.72f, (.93f + level*.20f)*depth);
            float len = drop.Length * depth * .72f;
            float a = drop.Alpha * (.6f + .53f*depth) * (.7f + .3f*Daylight);
            renderer.AddLine(drop.X-len*slant,drop.Y-len,drop.X,drop.Y,thickness,r,g,b,a);
            if (i % 5 == 4)
                renderer.AddLine(drop.X-len*slant*.28f,drop.Y-len*.28f,drop.X,drop.Y,
                    thickness*.84f,.91f,1f,b,a*.76f);
        }
        renderer.EndLineBatch();
    }

    private void DrawGusts(SpriteRenderer renderer, WeatherType type)
    {
        if (_activeGusts <= 0)
            return;

        // 晴天没有沙尘；刮风偏土黄，暴风雨的雨幕里偏灰白，暴风雪是卷起的白毛雪雾，沙尘暴最深最黄
        var (r, g, b) = type switch
        {
            WeatherType.Sandstorm => (0.74f, 0.60f, 0.38f),
            WeatherType.Storm => (0.74f, 0.78f, 0.82f),
            WeatherType.Blizzard => (0.90f, 0.94f, 1f),
            _ => (0.72f, 0.66f, 0.52f),
        };

        renderer.BeginLineBatch();
        for (var i = 0; i < _activeGusts; i++)
        {
            var gust = _gusts[i];
            if (!Project(ref gust.X, ref gust.Y, 410)) continue;
            gust.Length *= _zoom;
            gust.Curve *= _zoom;
            // 风纹本身指向当前风向，再叠每道自己的小偏角
            var gustTilt = gust.Tilt;
            var dx = _dirX * MathF.Cos(gustTilt) - _dirY * MathF.Sin(gustTilt);
            var dy = _dirX * MathF.Sin(gustTilt) + _dirY * MathF.Cos(gustTilt);

            // 沿风向画一段短弧线：两端几乎透明、中间略实，像风掠过留下的痕迹
            for (var s = 0; s < GustSegments; s++)
            {
                var t0 = s / (float)GustSegments;
                var t1 = (s + 1) / (float)GustSegments;
                var bend0 = MathF.Sin(gust.Phase + t0 * 2.2f) * gust.Curve;
                var bend1 = MathF.Sin(gust.Phase + t1 * 2.2f) * gust.Curve;

                var x0 = gust.X + dx * gust.Length * t0 - dy * bend0;
                var y0 = gust.Y + dy * gust.Length * t0 + dx * bend0;
                var x1 = gust.X + dx * gust.Length * t1 - dy * bend1;
                var y1 = gust.Y + dy * gust.Length * t1 + dx * bend1;

                var strength = MathF.Sin(MathF.PI * (t0 + t1) * .5f);
                var alpha = gust.Alpha * (0.08f + 0.42f * strength);
                var thickness = gust.Thickness * (0.4f + 0.6f * strength);

                // 先压一道很淡的暗痕，亮草地和水面上也能看出风纹的走向
                renderer.AddLine(x0, y0, x1, y1, thickness + 0.9f, 0.16f, 0.14f, 0.09f, alpha * 0.45f);
                renderer.AddLine(x0, y0, x1, y1, thickness, r, g, b, alpha);
            }
        }
        renderer.EndLineBatch();
    }

    /// <summary>
    /// 落叶：沿叶轴铺一排垂直短线，长短按椭圆轮廓收放，拼出实心的叶面，
    /// 再补一道叶脉和一小截叶柄；边翻转边飘，比碎叶大得多也慢得多。
    /// 常绿 / 枯黄 / 枯褐三色随机，数量刻意很少——刮风天里零星飘过几片才有味道。
    /// </summary>
    private void DrawLeaves(SpriteRenderer renderer)
    {
        if (_activeLeaves <= 0)
            return;

        const int slices = 11;

        renderer.BeginLineBatch();
        for (var i = 0; i < _activeLeaves; i++)
        {
            var leaf = _leaves[i];
            if (!Project(ref leaf.X, ref leaf.Y, 35)) continue;

            var (r, g, b) = leaf.Tint switch
            {
                < 0.45f => (0.36f, 0.46f, 0.26f),
                < 0.75f => (0.58f, 0.55f, 0.33f),
                _ => (0.47f, 0.38f, 0.26f),
            };

            // 叶轴方向；横向压扁一点，翻转时能看出叶面在工作
            var ux = MathF.Cos(leaf.Spin);
            var uy = MathF.Sin(leaf.Spin) * 0.62f;
            var vx = -uy;
            var vy = ux;

            var len = leaf.Size;
            var halfWidth = leaf.Size * 0.62f;
            var curl = leaf.Curl;

            // 叶面沿叶轴弯成一道弧：横向偏移随 t² 增长，所以按 t 取点
            (float X, float Y) Point(float tt)
            {
                var bend = curl * leaf.Size * 0.30f * tt * tt;
                return (leaf.X + ux * len * tt + vx * bend, leaf.Y + uy * len * tt + vy * bend);
            }

            for (var s = 0; s < slices; s++)
            {
                var t = -0.92f + 1.84f * (s / (float)(slices - 1));
                // 卷边让叶面看起来更窄，越靠叶梢收得越紧
                var chord = MathF.Sqrt(MathF.Max(0.05f, 1f - t * t)) * halfWidth
                            * (1f - 0.20f * MathF.Abs(t) * MathF.Abs(curl));
                var (cx, cy) = Point(t);

                // 横截面沿叶轴扭一点，翻转时叶缘会翻出来
                var twist = curl * 0.55f * t;
                var tc = MathF.Cos(twist);
                var tz = MathF.Sin(twist);
                var chX = vx * tc - vy * tz;
                var chY = vx * tz + vy * tc;

                // 卷起来的一侧压暗、另一侧提亮，卷曲感主要靠这两笔
                var shade = 1f + 0.12f * t * MathF.Sign(curl);

                // 暗影：整片叶子往右下压一层，浅色地面上也能看出叶形
                renderer.AddLine(cx - chX * chord + 1.2f, cy - chY * chord + 1.4f,
                    cx + chX * chord + 1.2f, cy + chY * chord + 1.4f,
                    2.8f, 0.10f, 0.09f, 0.06f, leaf.Alpha * 0.30f);
                // 叶面
                renderer.AddLine(cx - chX * chord, cy - chY * chord,
                    cx + chX * chord, cy + chY * chord,
                    2.4f,
                    Math.Clamp(r * shade, 0f, 1f), Math.Clamp(g * shade, 0f, 1f), Math.Clamp(b * shade, 0f, 1f),
                    leaf.Alpha);
            }

            // 叶脉：跟着叶面一起弯，分两段画
            var (v0x, v0y) = Point(-0.72f);
            var (v1x, v1y) = Point(0f);
            var (v2x, v2y) = Point(0.72f);
            var veinR = MathF.Min(1f, r + 0.10f);
            var veinG = MathF.Min(1f, g + 0.10f);
            var veinB = MathF.Min(1f, b + 0.07f);
            renderer.AddLine(v0x, v0y, v1x, v1y, 1f, veinR, veinG, veinB, leaf.Alpha * 0.7f);
            renderer.AddLine(v1x, v1y, v2x, v2y, 1f, veinR, veinG, veinB, leaf.Alpha * 0.7f);
            // 叶柄：从叶根甩出一小截
            var (stemX, stemY) = Point(0.9f);
            renderer.AddLine(stemX, stemY, leaf.X + ux * len * 1.22f, leaf.Y + uy * len * 1.22f,
                1.1f, 0.28f, 0.30f, 0.18f, leaf.Alpha * 0.85f);
        }
        renderer.EndLineBatch();
    }

    /// <summary>
    /// 碎石：三条长短、朝向各不相同的粗线段错开叠在一起，拼出不规则的棱角，
    /// 翻滚时轮廓一直在变，不会像一根棍子；颜色在灰褐 / 土黄 / 青灰之间随机。
    /// </summary>
    private void DrawStones(SpriteRenderer renderer)
    {
        if (_activeStones <= 0)
            return;

        renderer.BeginLineBatch();
        for (var i = 0; i < _activeStones; i++)
        {
            var stone = _stones[i];
            if (!Project(ref stone.X, ref stone.Y, 35)) continue;
            if (WaterProbe?.Invoke(stone.X, stone.Y) == true) continue;

            var (r, g, b) = stone.Tint switch
            {
                < 0.4f => (0.40f, 0.34f, 0.27f),
                < 0.75f => (0.52f, 0.44f, 0.29f),
                _ => (0.38f, 0.39f, 0.38f),
            };

            // 三块粗细、朝向都不同的石棱错开叠在一起，拼出不规则的棱角
            for (var part = 0; part < 3; part++)
            {
                var angle = stone.Spin + part * 2.1f + stone.Tint * 3.4f;
                var reach = stone.Size * (part switch { 0 => 1f, 1 => 0.62f, _ => 0.44f });
                var ox = MathF.Cos(angle * 1.7f + part) * stone.Size * 0.30f;
                var oy = MathF.Sin(angle * 1.3f + part) * stone.Size * 0.26f;
                var ex = MathF.Cos(angle) * reach;
                var ey = MathF.Sin(angle) * reach * 0.8f;

                // 暗面：整块往右下压一道影，棱角才有体积
                renderer.AddLine(stone.X + ox - ex + 0.7f, stone.Y + oy - ey + 0.9f,
                    stone.X + ox + ex + 0.7f, stone.Y + oy + ey + 0.9f,
                    stone.Size * 0.95f, 0.12f, 0.10f, 0.08f, stone.Alpha * 0.5f);
                // 石身
                renderer.AddLine(stone.X + ox - ex, stone.Y + oy - ey,
                    stone.X + ox + ex, stone.Y + oy + ey,
                    stone.Size * 0.80f, r, g, b, stone.Alpha);
            }

            // 顶面亮棱：只有一小道，足够让碎石在暗背景上跳出来
            var lx = MathF.Cos(stone.Spin + 0.6f) * stone.Size * 0.5f;
            var ly = MathF.Sin(stone.Spin + 0.6f) * stone.Size * 0.35f;
            renderer.AddLine(stone.X - lx, stone.Y - ly - 0.6f, stone.X + lx, stone.Y + ly - 0.6f,
                stone.Size * 0.5f,
                MathF.Min(1f, r + 0.30f), MathF.Min(1f, g + 0.28f), MathF.Min(1f, b + 0.22f),
                stone.Alpha * 0.85f);
        }
        renderer.EndLineBatch();
    }

    /// <summary>浮尘团：横向压扁的柔光椭圆，叠在风纹与沙粒之间，做出浑浊的空气感。</summary>
    private void DrawPuffs(SpriteRenderer renderer, WeatherType type)
    {
        if (_activePuffs <= 0)
            return;

        var (r, g, b) = type switch
        {
            WeatherType.Sandstorm => (0.64f, 0.50f, 0.29f),
            WeatherType.Storm => (0.62f, 0.68f, 0.74f),
            WeatherType.Blizzard => (0.86f, 0.91f, 0.98f),
            _ => (0.58f, 0.54f, 0.42f),
        };

        for (var i = 0; i < _activePuffs; i++)
        {
            var puff = _puffs[i];
            if (!Project(ref puff.X, ref puff.Y, 580)) continue;
            puff.RadiusX *= _zoom;
            puff.RadiusY *= _zoom;
            // 浮尘团顺风向拉长：横向风压成横条，竖向风就竖着拉
            var horizontal = MathF.Abs(_dirX) >= MathF.Abs(_dirY);
            renderer.FillGlow(puff.X, puff.Y,
                horizontal ? puff.RadiusX : puff.RadiusY,
                horizontal ? puff.RadiusY : puff.RadiusX,
                r, g, b, puff.Alpha);
        }
    }

    /// <summary>陆地随机热源按寿命更替，移出视野不会刷新。</summary>
    private void UpdateHeatDust(WeatherType type, float intensity, float dt, int width, int height)
    {
        var target = type == WeatherType.Heat
            ? (int)MathF.Round(Capacity(MaxHeatDust) * Math.Clamp(intensity, 0f, 1f))
            : 0;

        for (var i = 0; i < target; i++)
        {
            ref var mote = ref _heatDust[i];

            if (i >= _activeHeatDust)
                RespawnHeatDust(ref mote, width, height, anywhere: true);

            // 上升为主，横向被乱流慢慢推着摆
            mote.X += (mote.SpeedX + MathF.Sin(_time * 1.3f + mote.Phase) * 18f) * dt;
            mote.Y -= mote.SpeedY * dt;
            mote.Phase += dt * 0.7f;

            if (mote.Y < -20f || mote.X < -30f || mote.X > width + 30f)
                RespawnHeatDust(ref mote, width, height, anywhere: false);
        }

        _activeHeatDust = target;
    }

    private void RespawnHeatDust(ref HeatDust mote, int width, int height, bool anywhere)
    {
        mote.X = (float)_random.NextDouble() * width;
        mote.Y = anywhere
            ? (float)_random.NextDouble() * height
            : height + (float)_random.NextDouble() * 40f;
        mote.SpeedX = ((float)_random.NextDouble() * 2f - 1f) * 22f;
        mote.SpeedY = 14f + (float)_random.NextDouble() * 32f;
        mote.Size = 0.2f + (float)_random.NextDouble() * 0.8f;
        mote.Alpha = 0.13f + (float)_random.NextDouble() * 0.17f;
        mote.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
    }

    /// <summary>极热尘埃：细小的暖白色微尘，带一小截拖痕，稀疏地铺在整屏。</summary>
    private void DrawHeatDust(SpriteRenderer renderer, float strength)
    {
        if (_activeHeatDust <= 0)
            return;

        renderer.BeginLineBatch();
        for (var i = 0; i < _activeHeatDust; i++)
        {
            var mote = _heatDust[i];
            if (!Project(ref mote.X, ref mote.Y, 35)) continue;
            var size = mote.Size * mote.Size;
            var alpha = mote.Alpha * strength;
            var tailX = mote.X + mote.SpeedX * 0.05f;
            var tailY = mote.Y + 2.4f + size * 5.4f;
            var width = 0.9f + size * 1.1f;

            // 先垫一道很淡的暗边：沙尘暴里的沙粒也是靠暗影在亮沙地上显形的，
            // 微尘压在亮堂堂的地面上同样需要这点对比度，否则整颗都会被晒白
            renderer.AddLine(mote.X + 1.1f, mote.Y + 0.7f, tailX + 1.1f, tailY + 0.7f,
                width, 0.32f, 0.20f, 0.09f, alpha * 0.40f);
            renderer.AddLine(mote.X, mote.Y, tailX, tailY,
                width, 1f, 0.93f, 0.76f, alpha);
        }
        renderer.EndLineBatch();
    }

    /// <summary>
    /// 极热：维持两三团随机的局部热浪。每团有自己的位置、大小与寿命，
    /// 出现与消失都靠淡入淡出，所以「扭得最厉害的地方」一直在屏幕上游走。
    /// </summary>
    private void UpdateHeat(WeatherType type, float intensity, float dt)
    {
        int desired = type == WeatherType.Heat && _land.Count > 0
            ? (int)MathF.Round(Math.Min(MaxHeatPatches, MathF.Ceiling(_land.Count / 395f)) * intensity) : 0;
        for (int i = 0; i < desired; ++i)
        {
            ref var spot = ref _heatPatches[i];
            spot.Life += dt;
            if (i < _activeHeatPatches && spot.Life < spot.MaxLife) continue;
            (spot.X,spot.Y) = Site(_land, _groundRandom);
            spot.RadiusX = 145 + 145 * _groundRandom.NextSingle();
            spot.RadiusY = 75 + 80 * _groundRandom.NextSingle();
            spot.MaxLife = 5 + 6 * _groundRandom.NextSingle();
            spot.Life = i >= _activeHeatPatches ? spot.MaxLife * _groundRandom.NextSingle() : 0;
            spot.Phase = MathF.Tau * _groundRandom.NextSingle();
        }
        _activeHeatPatches = desired;
    }

    // 在每个热源周围做局部折射。采样格和波形都随地图移动，镜头外的热源继续老化。
    private void DrawHeat(SpriteRenderer renderer, int width, int height, float strength)
    {
        if (width <= 0 || height <= 0 || strength <= .01f) return;
        float dry = (1 - _wet * .6f) * (1 - _cover * .9f);
        bool captured = false;
        for (int i = 0; i < _activeHeatPatches; i++)
        {
            var patch = _heatPatches[i];
            patch.X = ScreenX(patch.X);
            patch.Y = ScreenY(patch.Y);
            patch.RadiusX *= _zoom;
            patch.RadiusY *= _zoom;
            float rx = patch.RadiusX, ry = patch.RadiusY;
            if (patch.X < -rx || patch.X > _viewWidth+rx || patch.Y < -ry || patch.Y > height+1.5f*ry) continue;
            float fade = dry * MathF.Sin(MathF.PI * patch.Life / patch.MaxLife);
            if (fade <= .01f) continue;
            if (!captured)
            {
                if (_screenCopy is null || _screenCopy.Width != width || _screenCopy.Height != height)
                {
                    _screenCopy?.Dispose();
                    _screenCopy = Texture.CaptureScreen(width,height);
                }
                else _screenCopy.RecaptureScreen();
                captured = true;
            }

            renderer.BeginSpriteBatch();
            float phase = patch.Phase + _time * 2.4f;
            for (int row = -28; row < 28; row++)
            {
                float dy = (row+.5f)/28, y = patch.Y+ry*row/28;
                float bottom = Math.Min(height, y + ry/28);
                y = Math.Max(0,y);
                if (bottom <= y) continue;
                float drift = .1f * MathF.Sin(5*dy+phase);
                for (int col = -9; col < 9; col++)
                {
                    float dx = (col+.5f)/9 + drift;
                    float f = 1 - dx*dx - dy*dy;
                    if (f <= 0) continue;
                    float x = patch.X + col*rx/9;
                    float right = Math.Min(width, x + rx/9);
                    x = Math.Max(0,x);
                    if (right <= x) continue;
                    float power = strength * fade * f*f * DetailScale;
                    float shift = power*(4.4f*MathF.Sin(dy*10+dx*1.7f-phase*2) + 2*MathF.Sin(dx*4+phase));
                    float lift = power*(1.2f + MathF.Sin(dy*17+phase*2.3f+dx*5));
                    renderer.DrawRegionShaded(_screenCopy!, Math.Clamp(x+shift,0,width-(right-x)),
                        Math.Min(y+lift,height-(bottom-y)),right-x,bottom-y,x,y,right-x,bottom-y,
                        1,1,1,1,flipV:true);
                }
            }
            renderer.EndSpriteBatch();
            if (patch.Phase < 2.6f) DrawThermalDust(renderer, patch, fade * strength);
            renderer.FillGlow(patch.X, patch.Y, patch.RadiusX, patch.RadiusY * 0.75f,
                1f, 0.85f, 0.58f, 0.06f * fade * strength);

            for (var k = 0; k < 18; k++)
            {
                var rise = (_time * 0.34f + k * 0.055f + patch.Phase * 0.16f) % 1f;
                var wispX = patch.X
                            + MathF.Sin(_time * 1.7f + k * 2.1f + patch.Phase) * patch.RadiusX * 0.45f
                            + MathF.Sin(_time * 0.9f + k) * 12f;
                var wispY = patch.Y - rise * patch.RadiusY * 1.25f;
                wispX += _dirX * rise * patch.RadiusX * .25f;
                var wispAlpha = MathF.Sin(rise * MathF.PI) * .072f * fade * strength;
                renderer.FillGlow(wispX, wispY, 2f + rise * 8f, 10f + rise * 25f,
                    1f, 0.88f, 0.66f, wispAlpha);
            }
        }
        renderer.Fill(0,0,width,height,1,.9f,.67f,.056f*strength);
        DrawHeatDust(renderer, strength * (1 - .75f * _wet));
        DrawSunGlints(renderer,width,height,strength);
    }

    /// <summary>
    /// 光幕位于视口顶部，独立的磁暴粒子仍在地图上运动。
    /// </summary>
    private void UpdateAurora(WeatherType type, float intensity, float dt, int width, int height)
    {
        var active = type == WeatherType.Aurora && intensity > 0.01f;

        var arcTarget = active
            ? Math.Max(1, (int)MathF.Round(MaxAuroraArcs * Math.Clamp(intensity, 0f, 1f)))
            : 0;
        while (_activeAuroraArcs < arcTarget)
        {
            RespawnAuroraArc(ref _auroraArcs[_activeAuroraArcs], _activeAuroraArcs);
            _activeAuroraArcs++;
        }
        _activeAuroraArcs = arcTarget;

        var sparkTarget = active
            ? (int)MathF.Round(Capacity(MaxSparks) * Math.Clamp(intensity, 0f, 1f))
            : 0;
        for (var i = 0; i < sparkTarget; i++)
        {
            ref var spark = ref _sparks[i];
            if (i >= _activeSparks)
                RespawnSpark(ref spark, width, height);

            // 布朗运动：每帧给速度叠一点随机冲量，再用阻尼把速度拉回缓慢漂移。
            // 只保留很小的向上偏置，看起来像悬浮在极光里的带电尘埃，而不是被风吹着走。
            var kick = 55f * dt;
            spark.VelocityX += ((float)_random.NextDouble() * 2f - 1f) * kick;
            spark.VelocityY += ((float)_random.NextDouble() * 2f - 1f) * kick - 2.2f * dt;

            var damping = MathF.Max(0f, 1f - 1.1f * dt);
            spark.VelocityX *= damping;
            spark.VelocityY *= damping;

            spark.X += spark.VelocityX * dt;
            spark.Y += spark.VelocityY * dt;

            // 从粒子场的一端飘到另一端，避免粒子突兀地消失再出现
            const float margin = 14f;
            if (spark.X < -margin)
                spark.X = width + margin;
            else if (spark.X > width + margin)
                spark.X = -margin;
            if (spark.Y < -margin)
                spark.Y = height + margin;
            else if (spark.Y > height + margin)
                spark.Y = -margin;
        }
        _activeSparks = sparkTarget;
        UpdateMagneticArcs(dt);
        UpdateCurtainPulse(dt);
    }

    private void RespawnSpark(ref Spark spark, int width, int height)
    {
        spark.X = (float)_random.NextDouble() * width;
        spark.Y = (float)_random.NextDouble() * height;
        spark.VelocityX = ((float)_random.NextDouble() * 2f - 1f) * 9f;
        spark.VelocityY = ((float)_random.NextDouble() * 2f - 1f) * 9f;
        spark.Size = 0.9f + (float)_random.NextDouble() * 1.7f;
        spark.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        spark.Alpha = 0.30f + (float)_random.NextDouble() * 0.42f;
    }

    private void RespawnAuroraArc(ref AuroraArc arc, int band)
    {
        // 纵向尺寸相对于顶部光幕的高度。三层错开，亮边始终留在上沿范围内。
        arc.Y = .74f - .13f * band + .04f * _random.NextSingle();
        arc.Width = .12f + .13f * _random.NextSingle();
        arc.Amp = .08f + .055f * _random.NextSingle();
        arc.Freq = 6.6f + _random.NextSingle() * 5.0f;
        arc.Speed = 0.35f + (float)_random.NextDouble() * 0.60f;
        arc.Phase = (float)_random.NextDouble() * MathF.PI * 2f;
        arc.Alpha = 0.21f + (float)_random.NextDouble() * 0.16f;
        arc.Tilt = (_random.NextSingle() * 2 - 1) * .08f;
        arc.Twist = (float)_random.NextDouble() * MathF.PI * 2f;
    }

    /// <summary>
    /// 磁暴极光：参考真实极光——先压极夜底色与天顶辉光，
    /// 再画贴着战术视口上沿的丝带（绿色主光 + 局部紫红下缘，宽度随扭转一收一放），
    /// 大量带电粒子在光幕里慢慢做布朗运动、像呼吸灯一样微弱明灭，最后叠一层呼吸式电磁脉冲。
    /// 光幕顶边完全不透明，至视口高度的三分之一处线性淡出。
    /// </summary>
    private void DrawAurora(SpriteRenderer renderer, int width, int height)
    {
        var intensity = _intensity * (1f - .52f * Daylight);
        if (intensity <= 0.01f || width <= 0 || height <= 0)
            return;

        // 极夜底色：先把画面压暗压青，极光才亮得出来
        renderer.Fill(0f, 0f, width, height, 0.02f, 0.07f, 0.09f, 0.18f * intensity);

        // 顶部天光不随镜头平移、缩放，也不延伸到右侧操作栏。
        if (_activeAuroraArcs > 0)
        {
            float span = Math.Min(width, _viewWidth);
            DrawAuroraArcs(renderer, span, height / 3f, intensity);
        }
        DrawMagneticArcs(renderer, _intensity * (1f - .32f * Daylight));

        // 带电粒子：细小的青白光点悬浮在光幕里，缓慢明灭、慢慢漂移
        if (_activeSparks > 0)
        {
            renderer.BeginCircleBatch();
            for (var i = 0; i < _activeSparks; i++)
            {
                var spark = _sparks[i];
                if (!Project(ref spark.X, ref spark.Y, 35)) continue;
                spark.Size *= DetailScale;
                // 呼吸灯：慢速起伏决定整体明暗，再叠一层幅度很小的快速闪烁
                var sparkBreath = 0.5f + 0.5f * MathF.Sin(_time * 0.75f + spark.Phase);
                var flicker = 0.94f + 0.06f * MathF.Sin(_time * 6.7f + spark.Phase * 2.1f);
                renderer.AddCircle(spark.X, spark.Y, spark.Size, spark.Size,
                    0.62f, 1f, 0.88f, spark.Alpha * (0.55f + 0.45f * sparkBreath) * flicker * intensity);
            }
            renderer.EndCircleBatch();
        }

        // 电磁脉冲：整屏青绿微亮缓慢呼吸，像磁场一直在扰动
        var pulse = MathF.Max(0f, MathF.Sin(_time * 0.9f));
        pulse *= pulse;
        renderer.Fill(0f, 0f, width, height, 0.30f, 0.92f, 0.72f, 0.035f * pulse * intensity);
    }

    // 纹理前三列只记录各光带的颜色与亮度，最后一列是夜空底色。
    // 透明度由视口高度决定，独立于曲线的起伏和各层的叠加。
    private static Texture AuroraProfile()
    {
        const int n = 256;
        const int columns = MaxAuroraArcs + 1;
        var pixels = new byte[n * columns * 4];
        for (int i = 0; i < n; i++)
        for (int band = 0; band < columns; band++)
        {
            float t = i / (n - 1f);
            float mix = Smooth((t - .31f) / .18f);
            float light = band == MaxAuroraArcs ? 1 :
                .18f + .82f * (1 - Smooth(MathF.Abs(t - .5f) / .26f));
            var (r, g, b) = band switch
            {
                0 => (129 - 78*mix, 85 + 169*mix, 242 - 70*mix),
                1 => (240 - 151*mix, 75 + 119*mix, 174 + 80*mix),
                MaxAuroraArcs => (10f, 14 + 18*t, 37 + 6*t),
                _ => (123 + 111*mix, 105 + 7*mix, 250 - 32*mix)
            };
            int j = (i * columns + band) * 4;
            pixels[j] = (byte)(r * light);
            pixels[j+1] = (byte)(g * light);
            pixels[j+2] = (byte)(b * light);
            pixels[j+3] = 255;
        }
        return Texture.FromPixels(columns, n, pixels);
    }

    private void DrawAuroraArcs(SpriteRenderer renderer, float width, float sky, float intensity)
    {
        _curtain ??= AuroraProfile();
        // 一次普通混合决定整片光幕的遮挡，后续只叠加光色。天气切换时整体淡入淡出。
        renderer.DrawRegionShaded(_curtain, MaxAuroraArcs, 0, 1, _curtain.Height,
            0, 0, width, sky, _intensity, _intensity, 0, 0);
        renderer.BeginAdditive();
        renderer.BeginSpriteBatch();
        for (int i=0; i<_activeAuroraArcs; ++i)
        {
            var arc = _auroraArcs[i];
            float time = _time*arc.Speed;
            float head = PulseFront(i);
            for (int k=0;k<ArcSegments;k++)
            {
                float u = k/(float)ArcSegments;
                float phase = u*arc.Freq + arc.Phase;
                float fold = MathF.Sin(phase*2.8f-time+arc.Twist);
                float bend = phase+time*.58f+.68f*fold;
                float center = .78f * (arc.Y + arc.Tilt*(u-.5f) + arc.Amp*
                    (MathF.Sin(bend)+.30f*MathF.Sin(phase*3.4f-time*.7f)));
                float beam = .5f+.5f*MathF.Sin(75*u+fold*3+time);
                float profileSpan = .58f - arc.Width*(.45f+.2f*fold+.1f*beam);
                _ribbons[i, k] = sky * (center - .04f * MathF.Sin(phase * 2.1f + time));
                float fibres = .78f+.14f*MathF.Sin(375*u+time*2)+.08f*MathF.Sin(803*u-time);
                float a = intensity*arc.Alpha*1.85f*fibres*(.55f+.45f*beam)*MathF.Sin(u*MathF.PI);
                float x = MathF.Round(width*u);
                float next = MathF.Round(width*(k+1)/(float)ArcSegments);
                if (next > x)
                {
                    float weight = i == 0 ? 1.36f : i == 1 ? .93f : .77f;
                    float flare = MathF.Max(0, 1 - MathF.Abs(u - head) * 13);
                    a *= 1 + flare * .88f;
                    float sourceY = (.5f - center * profileSpan) * _curtain.Height;
                    renderer.DrawRegionShaded(_curtain, i, sourceY, 1, profileSpan * _curtain.Height,
                        x, 0, next-x, sky, a*weight, a*weight, 0, 0);
                }
            }
        }
        renderer.EndSpriteBatch();
        DrawCurtainCurrent(renderer, width, sky, intensity);
        renderer.EndAdditive();
    }

    /// <summary>
    /// 沙尘暴的空气感：整幅视野压一层土黄薄幕（雨里那层冷灰水汽的沙尘版），
    /// 再把四角抹糊并压上尘雾。越往画面正中越透亮清晰，糊与清之间是连续渐变。
    /// </summary>
    private void DrawSandAtmosphere(SpriteRenderer renderer, int width, int height)
    {
        var intensity = Math.Clamp(_intensity, 0f, 1f);

        renderer.Fill(0f, 0f, width, height, 0.50f, 0.37f, 0.19f, 0.135f * intensity);
        DrawSandBlur(renderer, width, height, intensity);
    }

    /// <summary>雾、沙、雪共用随地图移动的模糊遮罩。</summary>
    private void DrawHazeBlur(SpriteRenderer renderer,int width,int height,float intensity)
        => DrawLensBlur(renderer,width,height,2.4f,.22f*intensity);

    private void DrawSandBlur(SpriteRenderer renderer,int width,int height,float intensity)
        => DrawLensBlur(renderer,width,height,1.5f+intensity*3,.86f*intensity);

    private void DrawLensBlur(SpriteRenderer renderer, int width, int height,
        float radius, float strength)
    {
        if (width <= 0 || height <= 0 || strength <= 0.001f)
            return;

        if (_screenCopy is null || _screenCopy.Width != width || _screenCopy.Height != height)
        {
            _screenCopy?.Dispose();
            _screenCopy = Texture.CaptureScreen(width, height);
        }
        else
        {
            _screenCopy.RecaptureScreen();
        }


        renderer.BeginSpriteBatch();
        for (var tap = 0; tap < BlurKernel.Length; tap++)
        {
            var sample = BlurKernel[tap];
            var offsetX = sample.X * radius;
            var offsetY = sample.Y * radius;
            var share = sample.Weight * strength;

            for (var y = 0; y < height; y += BlurFieldSize)
            {
                var bottom = Math.Min(y + BlurFieldSize, height);
                for (var x = 0; x < width; x += BlurFieldSize)
                {
                    var right = Math.Min(x + BlurFieldSize, width);

                    // 四个顶点各算一次遮罩：相邻两块共用边上的值一致，插值出来就是连续渐变
                    var w00 = ViewBlurWeight(x, y);
                    var w10 = ViewBlurWeight(right, y);
                    var w11 = ViewBlurWeight(right, bottom);
                    var w01 = ViewBlurWeight(x, bottom);

                    if (MathF.Max(MathF.Max(w00, w10), MathF.Max(w11, w01)) <= 0.004f)
                        continue;

                    // 落点固定在网格上、只把取样窗口平移出去：相邻块既不重叠也不留缝，
                    // 平移越界的那点由纹理边缘夹取补上
                    renderer.DrawRegionShaded(_screenCopy,
                        x - offsetX, y - offsetY, right - x, bottom - y,
                        x, y, right - x, bottom - y,
                        w00 * share, w10 * share, w11 * share, w01 * share, flipV: true);
                }
            }
        }
        renderer.EndSpriteBatch();
    }

    /// <summary>根据地图位置和风的位移连续采样遮罩。</summary>
    private float ViewBlurWeight(float x,float y)
    {
        float u = (x-_originX)/_zoom - _airX;
        float v = (y-_originY)/_zoom - _airY;
        return .44f + .23f*MathF.Sin(.007f*u+.008f*v) + .21f*MathF.Cos(.004f*u-.013f*v);
    }

    private void DrawSnowFog(SpriteRenderer renderer, int width, int height, float intensity, int snowLevel)
    {
        float strength = (.03f + .033f*snowLevel) * intensity * (.38f+.62f*Daylight);
        renderer.Fill(0,0,width,height,.83f,.90f,.97f,strength);
        if (snowLevel >= 2)
            DrawLensBlur(renderer,width,height,snowLevel == 3 ? 2.3f : 1.4f,
                intensity*(snowLevel == 3 ? .54f : .23f));
    }

    private void DrawSand(SpriteRenderer renderer, WeatherType type)
    {
        if (_activeSand <= 0)
            return;

        var (baseR, baseG, baseB) = type switch
        {
            WeatherType.Wind => (0.80f, 0.74f, 0.58f),
            WeatherType.Storm => (0.78f, 0.82f, 0.86f),
            WeatherType.Blizzard => (0.88f, 0.93f, 0.99f),
            _ => (0.74f, 0.59f, 0.34f),
        };

        renderer.BeginLineBatch();
        for (var i = 0; i < _activeSand; i++)
        {
            var grain = _sand[i];
            if (!Project(ref grain.X, ref grain.Y, 35)) continue;
            grain.Length *= DetailScale;

            // 0 = 远处暗沙点，1 = 近处亮沙粒
            var near = Math.Clamp((grain.Size - 0.7f) / 1.3f, 0f, 1f);
            var r = baseR + near * 0.12f;
            var g = baseG + near * 0.10f;
            var b = baseB + near * 0.08f;

            // 拖痕在身后：顺着风向甩出去，尾端略微被气流抬高一点
            var tailX = grain.X - _dirX * grain.Length - _dirY * grain.Length * 0.12f;
            var tailY = grain.Y - _dirY * grain.Length + _dirX * grain.Length * 0.12f;

            // 先压一道暗影：亮沙地和水面上都能看清沙粒轮廓，不然浅色地面上会糊成一片
            renderer.AddLine(grain.X, grain.Y, tailX, tailY,
                grain.Size + 0.9f, 0.20f, 0.15f, 0.07f, grain.Alpha * 0.55f);
            renderer.AddLine(grain.X, grain.Y, tailX, tailY,
                grain.Size, r, g, b, grain.Alpha);
        }
        renderer.EndLineBatch();
    }

    /// <summary>碎叶 / 沙粒：用一条会翻转的细长条画出叶片，不再加十字肋，免得看着像小虫。</summary>
    private void DrawDebris(SpriteRenderer renderer, WeatherType type)
    {
        if (_activeDebris <= 0)
            return;

        var sandstorm = type == WeatherType.Sandstorm;
        var storm = type == WeatherType.Storm;
        var r = sandstorm ? 0.60f : storm ? 0.66f : 0.52f;
        var g = sandstorm ? 0.47f : storm ? 0.70f : 0.54f;
        var b = sandstorm ? 0.28f : storm ? 0.74f : 0.30f;

        renderer.BeginLineBatch();
        for (var i = 0; i < _activeDebris; i++)
        {
            var item = _debris[i];
            if (!Project(ref item.X, ref item.Y, 35)) continue;
            item.Size *= DetailScale;
            var dx = MathF.Cos(item.Spin) * item.Size;
            var dy = MathF.Sin(item.Spin) * item.Size * 0.4f;

            renderer.AddLine(item.X - dx, item.Y - dy, item.X + dx, item.Y + dy,
                2f, r, g, b, item.Alpha);
        }
        renderer.EndLineBatch();
    }

    /// <summary>雨幕的雾感：雨越大，屏幕上蒙的冷灰水汽越重。</summary>
    private void DrawRainVeil(SpriteRenderer renderer, int width, int height, int level, float intensity)
    {
        var alpha = level switch { 0 => 0.008f, 1 => 0.05f, 2 => 0.115f, _ => 0.135f };
        renderer.Fill(0f, 0f, width, height, 0.70f, 0.76f, 0.84f,
            alpha * intensity * (.42f + .58f * Daylight));
    }

    /// <summary>近景雨珠：暗边勾轮廓、软边水珠加左上高光，雨越大越密，压在整个战场与降水之上。</summary>
    private void DrawBeads(SpriteRenderer renderer)
    {
        for (var i = 0; i < _activeBeads; i++)
        {
            var bead = _beads[i];
            if (!Project(ref bead.X, ref bead.Y, 35)) continue;
            bead.Radius *= DetailScale;
            bead.Alpha *= 1f - Proximity(bead.X, bead.Y);
            // 外圈微弱暗边：亮地面上的水珠也能看清轮廓
            renderer.FillGlow(bead.X, bead.Y, bead.Radius * 1.25f, bead.Radius * 1.35f,
                0.30f, 0.35f, 0.42f, bead.Alpha * 0.55f);
            renderer.FillGlow(bead.X, bead.Y, bead.Radius, bead.Radius * 1.12f,
                0.76f, 0.84f, 0.94f, bead.Alpha * 1.15f);
            renderer.FillGlow(bead.X - bead.Radius * 0.28f, bead.Y - bead.Radius * 0.38f,
                bead.Radius * 0.4f, bead.Radius * 0.34f, 0.95f, 0.98f, 1f, bead.Alpha * 1.9f);
        }
    }

    private static Texture FlakeSprite()
    {
        const int n = 16;
        var pixels = new byte[n*n*4];
        for (int i=0; i<n*n; i++)
        {
            float x = (i%n-7.5f)/8, y = (i/n-7.5f)/8;
            float a = MathF.Max(0,1-x*x-y*y);
            pixels[4*i] = 232;
            pixels[4*i+1] = 243;
            pixels[4*i+2] = 255;
            pixels[4*i+3] = (byte)(255*a*a);
        }
        return Texture.FromPixels(n,n,pixels);
    }

    private void DrawFlakes(SpriteRenderer r)
    {
        if (_activeFlakes == 0) return;
        _softFlake ??= FlakeSprite();
        r.BeginSpriteBatch();
        for (int i=0;i<_activeFlakes;i++)
        {
            var f = _flakes[i];
            if (!Project(ref f.X, ref f.Y, 35)) continue;
            f.Size *= DetailScale;
            float p = .19f*Proximity(f.X,f.Y);
            float x = f.X + (f.X-_cursorX)*p, y = f.Y + (f.Y-_cursorY)*p;
            float spin = .83f + .17f*MathF.Sin(_time*3+f.Phase);
            float size = f.Size * (i%9 == 0 ? 2.25f : 1.34f);
            float a = f.Alpha * (i%9 == 0 ? .55f : .97f) * (.62f + .38f*Daylight);
            r.Draw(_softFlake,x-size*spin,y-size,2*size*spin,2*size,a);
        }
        r.EndSpriteBatch();
    }


}
#endif
