#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

/// <summary>
/// 海面波浪：按世界坐标读取 Blender 的循环海洋网格，
/// 浪高由当前天气决定——晴天只有一层很轻的余涌，雨越大浪越大，暴风雨时浪最高。
///
/// 另有一条很慢的潮汐曲线（涨潮 / 退潮），既让浪整体一涨一落，
/// 也让岸边的浪花扑得更高、退得更远。这里只做纯数学，不碰渲染，
/// 表现层按 <see cref="HeightAt"/> 取浪面高度，舰船按同一个值做起伏。
/// </summary>
public sealed partial class SeaWaves
{
    /// <summary>晴天也保留的一层轻浪：海面永远不是一块死板的玻璃。</summary>
    private const float CalmStrength = 0.14f;

    /// <summary>浪势朝目标值靠拢的速度：天气一变，浪是慢慢涨起来的，不会一帧之内翻脸。</summary>
    private const float StrengthRate = 0.32f;

    // 只积累本帧推进的相位。用总时间乘当前速度会让长局中的浪头在变天时瞬移。
    private double _phase;
    private double _elapsed;

    /// <summary>已经走过的时间（秒）。浪场与潮汐都由它推进，跨帧连续。</summary>
    public float Time => (float)_elapsed;

    /// <summary>当前浪势（0~1）：0 接近镜面，1 是暴风雨的顶格大浪。</summary>
    public float Strength { get; private set; } = CalmStrength;

    private float _storm;
    public bool DepthSwellActive => _storm > 0;
    // 综合试验场与海域提示共用连续海床深度。普通地图用实际海区的共角场。
    public Func<int,int,float,float,float,float>? StormSounding { get; set; }

    private static float StormTarget(WeatherType type, float intensity) =>
        intensity > 0 && type is (WeatherType.Storm or WeatherType.Blizzard or WeatherType.Sandstorm) ? 1 : 0;

    internal static float SoundingBand(float depth)
    {
        static float Smooth(float t)
        {
            t = Math.Clamp(t, 0, 1);
            return t*t*(3 - 2*t);
        }
        // 浅海保持原样，进入中海后渐强，沿陆架陡坡继续增加至深海。
        return Smooth((depth - .104f) / .076f) + Smooth((depth - .29f) / .49f);
    }

    public float StormGain(WaterDepthMap? water, int x, int y, float u, float v, float depth)
    {
        if (_storm == 0 || water == null || depth <= 0 || water.KindAt(x,y) == WaterKind.None) return 1f;
        return StormSounding is {} sounding
            ? GainAtSounding(sounding(x,y,u,v,depth))
            : GainForBand(water.StormBand(x,y,u,v));
    }

    // 仅供整格投影。自定义测深、跨海区或有干角的非零增幅仍逐点取样。
    public float? UniformStormGain(WaterDepthMap? water, int x, int y, in WaterTile tile)
    {
        if (_storm == 0 || water == null || water.KindAt(x,y) == WaterKind.None) return 1f;
        if (StormSounding != null || water.UniformStormBand(x,y) is not byte band) return null;
        if (band != 0 && (tile.Top <= 0 || tile.Left <= 0 || tile.Right <= 0 || tile.Bottom <= 0)) return null;
        return GainForBand(band);
    }

    public float GainAtSounding(float depth) => GainForBand(SoundingBand(depth));
    private float GainForBand(float band) => 1f + .30f * band * (_storm * _storm * (3f - 2f * _storm));

    // 只增加环境浪，舰船尾流和局部冲击保持原幅度。
    public static float CombineHeight(float wave, float wake, float gain) =>
        Math.Clamp(wave + wake, -1f, 1f) + wave * (gain - 1f);

    /// <summary>
    /// 当前潮位（-1~1）：-1 是低潮、0 是平潮、1 是满潮。
    /// 两条周期不同的正弦叠成，避免出现一眼就能数出来的固定节拍。
    /// </summary>
    public float Tide { get; private set; } = TideAt(0);

    /// <summary>
    /// 推进一个时间步。浪势平滑逼近 <see cref="TargetStrength"/>，
    /// 潮汐按自身周期缓慢起落，不随天气变化。
    /// </summary>
    public void Update(float dt, WeatherType type, float intensity)
    {
        var step = MathF.Max(0f, dt);
        _elapsed += step;

        UpdateTide();

        var target = TargetStrength(type, intensity);
        float storm = StormTarget(type, intensity);
        _storm += Math.Clamp(storm - _storm, -.5f * step, .5f * step);
        var rate = StrengthRate * step;
        var previous = Strength;
        Strength = Strength < target
            ? MathF.Min(target, Strength + rate)
            : MathF.Max(target, Strength - rate);
        _phase = (_phase + step * Fps * (0.65 + 0.245 * (previous + Strength))) % Frames;
        _dirty = true;
    }

    /// <summary>顺风涌浪与浪高共用天气档位，独立于飞行单位受到的风力。</summary>
    public void Update(float dt, WeatherState weather)
    {
        Update(dt, weather.Type, weather.TargetIntensity);
        var target = TargetStrength(weather.Type, weather.TargetIntensity);
        UpdateWind(dt, weather.WindDirection, (target - CalmStrength) / (1f - CalmStrength));
    }

    /// <summary>用于指定开局天气。对局中换天气仍然逐帧过渡。</summary>
    public void SnapToTarget(WeatherType type, float intensity)
    {
        Array.Clear(_windWeights);
        Strength = TargetStrength(type, intensity);
        _storm = StormTarget(type, intensity);
        _dirty = true;
    }

    /// <summary>新增天气从各自的 WaveStrength 读取海况。粒子强度只决定有无天气，浪势按档平滑过渡。</summary>
    public static float TargetStrength(WeatherType type, float intensity)
    {
        if (intensity <= 0f)
            return CalmStrength;

        if (WeatherEvents.Find(type) is { } weather) return weather.WaveStrength;
        return type switch
        {
            WeatherType.LightRain => 0.20f,
            WeatherType.Wind or WeatherType.Rain => 0.40f,
            WeatherType.HeavyRain => 0.60f,
            WeatherType.Rainstorm => 0.80f,
            WeatherType.Storm or WeatherType.Blizzard or WeatherType.Sandstorm => 1f,
            _ => CalmStrength,
        };
    }

    // Blender Ocean 生成 16×16 格周期网格。边缘复制点在加载后用取模还原。
    public const int Grid = 256;
    public const int Steps = 16;
    public const int Frames = 144;
    public const int Fps = 12;
    public const float HeightScale = 0.49f;
    private const int Area = Grid * Grid;
    private static readonly Lazy<short[]> Model = new(LoadModel);

    private static short[] LoadModel()
    {
        using var stream = typeof(SeaWaves).Assembly.GetManifestResourceStream("Nex.Ocean.nxm")
            ?? throw new System.IO.InvalidDataException("缺少 Blender 海面网格");
        using var reader = new System.IO.BinaryReader(stream);
        if (reader.ReadUInt32() != 0x314d584e || reader.ReadInt32() != Grid
            || reader.ReadInt32() != Grid / Steps || reader.ReadInt32() != Frames || reader.ReadInt32() != Fps
            || stream.Length != 20 + Area * Frames * sizeof(short))
            throw new System.IO.InvalidDataException("海面网格尺寸或帧数不符");
        var data = new short[Frames * Area];
        stream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()));
        return data;
    }

    public float Amplitude => (0.085f + 0.915f * Strength) * (0.92f + 0.08f * Tide);

    // 把相邻关键帧插值到当前时刻，船和海面共用同一份网格。没有水域时不读取模型。
    private float[]? _surface;
    private bool _dirty = true;

    private readonly float[] _windWeights = new float[8];

    public void UpdateWind(float dt, int direction, float strength)
    {
        if (dt <= 0) return;
        var target = WindForces.Normalize(direction);
        var blend = 1f - MathF.Exp(-dt * .84f);
        for (var i = 0; i < 8; i++)
        {
            var level = i == target ? Math.Clamp(strength, 0, 1) : 0;
            var amount = float.Lerp(_windWeights[i], level, blend);
            _windWeights[i] = amount < .0001f ? 0 : amount;
        }
        _dirty = true;
    }

    public ReadOnlySpan<float> Surface
    {
        get
        {
            _surface ??= new float[Area];
            if (!_dirty)
                return _surface;
            AdvanceLayers();
            var data = Model.Value;
            var frame = (int)_phase;
            var a = frame * Area;
            var b = ((frame + 1) % Frames) * Area;
            var weight = (float)(_phase - frame);
            var scale = Amplitude / short.MaxValue;
            // 先扩到 32 位再做差，避免跨越正负峰值时发生 short 溢出。
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                var w = new Vector<float>(weight);
                var s = new Vector<float>(scale);
                for (; i <= Area - Vector<short>.Count; i += Vector<short>.Count)
                {
                    Vector.Widen(new Vector<short>(data, a + i), out var a0, out var a1);
                    Vector.Widen(new Vector<short>(data, b + i), out var b0, out var b1);
                    ((Vector.ConvertToSingle(a0) + w * Vector.ConvertToSingle(b0 - a0)) * s).CopyTo(_surface, i);
                    ((Vector.ConvertToSingle(a1) + w * Vector.ConvertToSingle(b1 - a1)) * s).CopyTo(_surface, i + Vector<float>.Count);
                }
            }
            for (; i < Area; i++)
                _surface[i] = (data[a + i] + weight * (data[b + i] - data[a + i])) * scale;

            _dirty = false;
            return _surface;
        }
    }

    public static int Index(int x, int y) => (y & (Grid - 1)) * Grid + (x & (Grid - 1));

    public float CrestAt(float x, float y) => Math.Clamp((HeightAt(x, y) - 0.24f) / 0.50f, 0f, 1f);

    public (float X, float Y) HullOffset(Unit hull) => MotionAt(hull).Offset;

    // 以舰体朝向取水线截面。较长的船跨越更多水面，短浪对它的影响较小。
    public ShipMotion MotionAt(Unit hull, WaterDepthMap? water = null)
    {
        if (!hull.IsNaval || hull.IsHovering || hull.IsDead)
            return default;

        var carrier = GameWorld.IsCarrier(hull);
        var length = carrier ? 1.38f : 0.85f;
        var beam = carrier ? 0.47f : 0.32f;
        return SampleHull(new Vector2(hull.X,hull.Y), hull.BodyAngle, new HullProfile(length,beam,1f), water);
    }

    public ShipMotion SampleHull(Vector2 position, float heading, HullProfile profile, WaterDepthMap? water = null)
    {
        var (length,beam,mass) = profile;
        var (s,c) = MathF.SinCos(heading);
        float Sample(float f, float r)
        {
            var x=position.X + c*f - s*r;
            var y=position.Y + s*f + c*r;
            return HeightScale * HeightAt(x,y,water) * (water?.WaveFactor(x,y) ?? 1f);
        }

        // 每个截面以两舷和龙骨为支承点，沿舰长再按五个截面加权。
        (float Height, float Difference) Section(float f)
        {
            var port = Sample(f, -beam);
            var starboard = Sample(f, beam);
            return ((port + 2f * Sample(f, 0f) + starboard) * 0.25f, starboard - port);
        }
        var bow = Section(length);
        var stern = Section(-length);
        var fore = Section(0.5f * length);
        var aft = Section(-0.5f * length);
        var mid = Section(0f);
        var heave = (bow.Height + stern.Height + 2f * (fore.Height + aft.Height) + 4f * mid.Height) * 0.1f;
        var along = (bow.Height - stern.Height + fore.Height - aft.Height) / (3f * length);
        var across = (fore.Difference + aft.Difference + 2f * mid.Difference) / (8f * beam);
        var pitch = 0.118f * MathF.Tanh(along / 0.13f);
        var roll = 0.17f * MathF.Tanh(across / 0.22f);
        var surge = -0.16f * MathF.Tanh(along / 0.17f);
        var sway = -0.13f * MathF.Tanh(across / 0.21f);
        var response = 1f / MathF.Sqrt(mass);
        return new ShipMotion(heave, surge*response, sway*response, pitch*response, roll*response, c, s);
    }
}

/// <summary>舰体局部坐标的升沉、纵荡、横荡（格）与俯仰、横摇（弧度）。</summary>
public readonly record struct ShipMotion(float Heave, float Surge, float Sway, float Pitch, float Roll,
    float Cos, float Sin)
{
    // 投影到 2:1 等距画面，位移以格高为单位。
    public (float X, float Y) Offset
    {
        get
        {
            var x = Cos * Surge - Sin * Sway;
            var y = Sin * Surge + Cos * Sway;
            return (x - y, (x + y) * 0.5f - Heave);
        }
    }

    // 模型局部 +X 为舰艏，+Y 为横向，+Z 为高度。姿态仅由正交旋转组成。
    public Matrix4x4 Orientation
    {
        get
        {
            var yaw = Cos == 0 && Sin == 0 ? Matrix4x4.Identity :
                new Matrix4x4(Cos, Sin, 0, 0, -Sin, Cos, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
            return Matrix4x4.CreateRotationY(-Pitch) * Matrix4x4.CreateRotationX(Roll) * yaw;
        }
    }
}
#endif

