#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 环境天气类型。晴天没有降水；雨与雪是两种降水；
/// 暴风雨在降雨之外再加闪电与整体压暗，但不造成伤害（伤害型落雷仍是天气控制机的超级武器）。
/// </summary>
public enum WeatherType
{
    /// <summary>晴天：无降水。</summary>
    Clear,

    /// <summary>刮风：扬起尘土的水平风，画面略微发黄。</summary>
    Wind,

    /// <summary>小雨：稀疏细雨，画面只是略微发灰。</summary>
    LightRain,

    /// <summary>中雨：常见雨势，斜向雨丝与偏冷压暗。</summary>
    Rain,

    /// <summary>大雨：更密更快的雨丝，画面明显压暗。</summary>
    HeavyRain,

    /// <summary>暴雨：近乎倾盆的密集雨幕，画面最暗最灰。</summary>
    Rainstorm,

    /// <summary>小雪：稀疏缓慢的雪花，画面只是略微发白。</summary>
    LightSnow,

    /// <summary>下雪：常见雪势，缓慢飘落的雪花，画面偏亮偏白。</summary>
    Snow,

    /// <summary>大雪：更密更大的雪片，飘落更快。</summary>
    HeavySnow,

    /// <summary>暴风雪：被风卷着横飞的密集雪幕，画面最白最糊。</summary>
    Blizzard,

    /// <summary>暴风雨：狂风暴雨 + 更斜的雨丝 + 密集闪电，画面最阴沉。</summary>
    Storm,

    /// <summary>沙尘暴：漫天土黄风沙，只在沙漠剧场出现。</summary>
    Sandstorm,

    /// <summary>雾霾：灰黄的悬浮尘雾，没有降水也没有风，厚度随地形高度变化。</summary>
    Smog,

    /// <summary>极热：烈日炙烤，整屏热浪折射、画面发白偏橙，只在沙漠剧场出现。</summary>
    Heat,

    /// <summary>极光：沿天际起伏的极光帘，随日照减弱，默认只在雪地自动出现。</summary>
    Aurora,

    /// <summary>冰雹：密集的白色冰粒斜砸下来，落地溅起碎冰，画面灰白压暗，温带与雪地都会出现。</summary>
    Hail,

    /// <summary>酸雨：黄绿色的雨丝与地面腐蚀气泡，空气泛绿，只在温带与城市出现。</summary>
    AcidRain,

    // 已发布的天气编号保持不变。新增项与 WeatherEvents.Defaults 同序。
    Tornado, DustDevil, FireWhirl, Waterspout, ElectromagneticStorm,
}

/// <summary>
/// 自动天气的剧场限定：每种地图只允许出现合适自己的天气。
/// 保留剧场原有天气池，叠加配置允许的风柱和电磁风暴。月面不安排自动天气。
/// 参数传剧场扩展名（.tem / .urb / .sno / .des / .lun），规则集中在这里，测试与运行共用同一份。
/// </summary>
public static class WeatherRules
{
    public static bool IsExtreme(WeatherType type) =>
        type is WeatherType.Storm or WeatherType.Blizzard or WeatherType.Sandstorm
            or WeatherType.AcidRain or WeatherType.Hail || WeatherEvents.Find(type)?.Warn == true;

    public static int SightPenalty(WeatherType type) =>
        type is WeatherType.Storm or WeatherType.Blizzard or WeatherType.Sandstorm or WeatherType.Smog ? 2 : 0;

    // 温带 / 城市按雨势加权：小雨最常见，暴雨最少，刮风作为另一种天气混在其中，
    // 雾霾偶尔来一场，冰雹与酸雨是少见的极端天
    private static readonly WeatherType[] Temperate =
    {
        WeatherType.LightRain, WeatherType.LightRain, WeatherType.LightRain, WeatherType.LightRain,
        WeatherType.Rain, WeatherType.Rain, WeatherType.Rain,
        WeatherType.HeavyRain, WeatherType.HeavyRain,
        WeatherType.Rainstorm, WeatherType.Storm,
        WeatherType.Wind, WeatherType.Wind,
        WeatherType.Smog,
        WeatherType.Hail,
        WeatherType.AcidRain,
    };

    // 雪地按雪势加权：小雪最常见、暴雪最少，刮风混在其中，
    // 偶尔来一场极夜的极光——南北极最典型的天象，寒带也会落冰雹
    private static readonly WeatherType[] Snow =
    {
        WeatherType.LightSnow, WeatherType.LightSnow, WeatherType.LightSnow, WeatherType.LightSnow,
        WeatherType.Snow, WeatherType.Snow, WeatherType.Snow,
        WeatherType.HeavySnow, WeatherType.HeavySnow,
        WeatherType.Blizzard,
        WeatherType.Wind, WeatherType.Wind,
        WeatherType.Aurora,
        WeatherType.Hail,
    };
    // 沙漠以沙尘暴为主，偶尔来一场烈日炙烤的极热天
    private static readonly WeatherType[] Desert =
    {
        WeatherType.Sandstorm, WeatherType.Sandstorm, WeatherType.Sandstorm,
        WeatherType.Heat,
    };
    private static readonly WeatherType[] None = Array.Empty<WeatherType>();

    /// <summary>该剧场可以随机出现的天气列表；没有可出现的天气时返回空表。</summary>
    public static IReadOnlyList<WeatherType> ForTheater(string? theaterExtension, bool land = true, bool water = true)
    {
        var key = (theaterExtension ?? string.Empty).Trim().ToUpperInvariant();
        if (key.Contains("LUN", StringComparison.Ordinal)) return None;
        if (key.Contains("SNO", StringComparison.Ordinal)) return WeatherEvents.Pool("SNO", Snow, land, water);
        if (key.Contains("DES", StringComparison.Ordinal)) return WeatherEvents.Pool("DES", Desert, land, water);
        return WeatherEvents.Pool(key.Contains("URB", StringComparison.Ordinal) ? "URB" : "TEM",
            Temperate, land, water);
    }

    /// <summary>
    /// 降雨强度分级：0 小雨、1 中雨、2 大雨、3 暴雨；不是降雨天气时返回 -1。
    /// 暴风雨按暴雨渲染，可视表现与音效都按这个级别取值。
    /// </summary>
    public static int RainLevel(WeatherType type) => type switch
    {
        WeatherType.LightRain => 0,
        WeatherType.Rain => 1,
        WeatherType.HeavyRain => 2,
        WeatherType.Rainstorm => 3,
        WeatherType.Storm => 3,
        // 酸雨借用中雨的粒子与水花，颜色另染成黄绿
        WeatherType.AcidRain => 1,
        _ => -1,
    };

    /// <summary>
    /// 降雪强度分级：0 小雪、1 中雪、2 大雪、3 暴雪；不是降雪天气时返回 -1。
    /// 雪花数量、大小、下落速度与环境提亮都按这个级别取值。
    /// </summary>
    public static int SnowLevel(WeatherType type) => type switch
    {
        WeatherType.LightSnow => 0,
        WeatherType.Snow => 1,
        WeatherType.HeavySnow => 2,
        WeatherType.Blizzard => 3,
        _ => -1,
    };
}

/// <summary>
/// 环境天气状态：当前类型、强度与目标强度。
/// 切换天气时强度从零重新爬升，降水粒子数量随强度平滑增减，
/// 直接切到晴天则先淡出再回到 <see cref="WeatherType.Clear"/>。
/// 风力与飞行、海面及风声同步。
/// </summary>
public sealed class WeatherState
{
    /// <summary>强度变化速率：每秒推进的比例，满强度约两秒爬到顶。</summary>
    private const float IntensityRate = 0.55f;

    /// <summary>低于这个强度视为没有降水，用来在淡出结束时收回 Clear。</summary>
    private const float IdleThreshold = 0.001f;

    /// <summary>当前天气类型；淡出途中仍保持原类型，强度归零后才变成晴天。</summary>
    public WeatherType Type { get; private set; } = WeatherType.Clear;

    /// <summary>当前降水强度（0~1）。渲染层按它决定粒子数量与画面压暗程度。</summary>
    public float Intensity { get; private set; }

    /// <summary>目标强度。切换天气后强度朝这个值靠拢。</summary>
    public float TargetIntensity { get; private set; }

    /// <summary>是否正在下东西：晴天或强度已归零时为 false。</summary>
    public bool IsActive => Type != WeatherType.Clear && Intensity > IdleThreshold;

    /// <summary>按基础视野实时计算，连续切换恶劣天气不会重复扣减。</summary>
    public float UnitSight(float radius) =>
        IsActive || TargetIntensity > IdleThreshold ? MathF.Max(0f, radius - WeatherRules.SightPenalty(Type)) : radius;

    /// <summary>
    /// 风向：0=上，1=右上，2=右，3=右下，4=下，5=左下，6=左，7=左上（顺时针一圈）。
    /// 表现层的风纹、落叶、飞沙与飞行单位受力都读这一个值，
    /// 保证眼睛看到的风向就是飞机吃到的风向。
    /// </summary>
    public int WindDirection
    {
        get => _windDirection;
        set => _windDirection = WindForces.Normalize(value);
    }

    private int _windDirection = 6;

    /// <summary>
    /// 切换天气。类型变化时强度清零再爬升，避免雨丝突然变成雪花；
    /// 类型不变时只改目标强度，用于渐变加强或减弱。
    /// </summary>
    public void Set(WeatherType type, float intensity = 1f)
    {
        TargetIntensity = type == WeatherType.Clear ? 0f : Math.Clamp(intensity, 0f, 1f);

        // 切到晴天不立即改类型：让 Update 把强度淡到零，再把状态收回 Clear，
        // 否则雨丝会在同一帧里凭空消失
        if (type == WeatherType.Clear)
            return;

        if (type == Type)
            return;

        Type = type;
        Intensity = 0f;
    }

    /// <summary>把过渡直接走完：命令行抓帧或用脚本摆天气时不必等淡入。</summary>
    public void SnapToTarget()
    {
        Intensity = TargetIntensity;

        if (Intensity <= IdleThreshold && TargetIntensity <= IdleThreshold)
        {
            Type = WeatherType.Clear;
            Intensity = 0f;
        }
    }

    /// <summary>每帧推进强度过渡；淡出到零且目标是晴天时收回 Clear。</summary>
    public void Update(float dt)
    {
        var step = IntensityRate * MathF.Max(0f, dt);
        if (Intensity < TargetIntensity)
            Intensity = MathF.Min(TargetIntensity, Intensity + step);
        else if (Intensity > TargetIntensity)
            Intensity = MathF.Max(TargetIntensity, Intensity - step);

        if (Intensity <= IdleThreshold && TargetIntensity <= IdleThreshold && Type != WeatherType.Clear)
        {
            Type = WeatherType.Clear;
            Intensity = 0f;
        }
    }
}

/// <summary>排程给出的一次天气变化：开始某种天气，或 Type=Clear 表示到时收晴。</summary>
public readonly record struct WeatherRequest(WeatherType Type, float Intensity);

public readonly record struct WeatherWarning(WeatherType Type, int SecondsRemaining);

/// <summary>
/// 自动天气排程：随机时刻开始、随机类型、随机强度、随机时长，到时发一次收晴请求，
/// 再隔一段随机晴天。类型池由 <see cref="WeatherRules"/> 按剧场限定。
/// 不直接改动世界，只把「该换天气了」交给调用方，因此可以脱离渲染单独测试。
/// </summary>
public sealed class WeatherScheduler
{
    /// <summary>开局第一场天气的等待区间（秒）。</summary>
    private const float FirstGapMin = 12f;
    private const float FirstGapMax = 40f;

    /// <summary>上一场天气结束到下一场开始的间隔（秒）。</summary>
    private const float GapMin = 25f;
    private const float GapMax = 75f;

    /// <summary>降水类天气的持续时间区间（秒）。</summary>
    private const float DurationMin = 35f;
    private const float DurationMax = 100f;

    /// <summary>沙尘暴持续时间区间（秒），比降水天气略短。</summary>
    private const float SandstormDurationMin = 30f;
    private const float SandstormDurationMax = 70f;

    private readonly Random _random;
    public const int WarningSeconds = 15;
    public WeatherWarning? Warning { get; private set; }
#if NEX_BETA
    // A read-only view. Looking at the forecast must never advance the scheduler.
    public WeatherWarning? Forecast => _theater == null ? null :
        _running ? new(WeatherType.Clear,(int)Math.Ceiling(_eventLeft)) :
        _next == WeatherType.Clear ? null : new(_next,(int)Math.Ceiling(_gapLeft));
#endif

    private string? _theater;
    private bool _hasWater = true, _hasLand = true;
    private WeatherType _next;
    private double _gapLeft;
    private float _eventLeft;
    private bool _running;

    /// <summary>seed 传 null 时每次开局都不同；测试传固定种子以复现随时刻。</summary>
    public WeatherScheduler(int? seed = null) => _random = seed is { } value ? new Random(value) : new Random();

    /// <summary>换局时重置：下一次第一条请求必定重新按剧场排程。</summary>
    public void Reset()
    {
        _theater = null;
        Warning = null;
        _next = WeatherType.Clear;
        _gapLeft = 0f;
        _eventLeft = 0f;
        _running = false;
    }

    // 在晴天间隔开始时锁定下一场天气，预警和实际到来的天气始终一致。
    private void PlanNext(float gap)
    {
        var pool = WeatherRules.ForTheater(_theater, _hasLand, _hasWater);
        _next = pool.Count == 0 ? WeatherType.Clear : pool[_random.Next(pool.Count)];
        _gapLeft = gap;
        Warning = null;
    }

    /// <summary>
    /// 推进一个时间步。返回非空表示这一帧要换天气：开始一场新天气，
    /// 或 Type=Clear 表示时间到、该收晴了。
    /// </summary>
    public WeatherRequest? Update(float dt, string? theaterExtension, bool land = true, bool water = true)
    {
        var key = (theaterExtension ?? string.Empty).Trim();
        if (land != _hasLand || water != _hasWater || !string.Equals(key, _theater, StringComparison.OrdinalIgnoreCase))
        {
            // 换地图（剧场变化）后重新排程；开局第一场来得比后续间隔快
            _hasLand = land;
            _hasWater = water;
            _theater = key;
            _running = false;
            _eventLeft = 0f;
            PlanNext(RandomRange(FirstGapMin, FirstGapMax));
        }

        if (_running)
        {
            _eventLeft -= dt;
            if (_eventLeft > 0f)
                return null;

            _running = false;
            PlanNext(RandomRange(GapMin, GapMax));
            return new WeatherRequest(WeatherType.Clear, 0f);
        }

        if (_next == WeatherType.Clear)
            return null;

        _gapLeft -= dt;
        if (_gapLeft <= WarningSeconds && WeatherRules.IsExtreme(_next))
        {
            // 从第一次显示预警起留足 15 秒，包括开局原本不足 15 秒的首场天气。
            if (Warning is null)
                _gapLeft = WarningSeconds;
            Warning = new WeatherWarning(_next, (int)Math.Ceiling(_gapLeft));
        }
        if (_gapLeft > 0)
            return null;

        Warning = null;
        var type = _next;
        _running = true;
        if (WeatherEvents.Find(type) is { } profile)
        {
            _eventLeft = RandomRange(profile.MinSeconds, profile.MaxSeconds);
            return new WeatherRequest(type, RandomRange(profile.MinIntensity, profile.MaxIntensity));
        }
        _eventLeft = type switch
        {
            WeatherType.Sandstorm => RandomRange(SandstormDurationMin, SandstormDurationMax),
            WeatherType.Heat => RandomRange(25f, 55f),
            // 极光是一场慢天象：来得久一点，光幕才有时间慢慢舞动
            WeatherType.Aurora => RandomRange(60f, 120f),
            _ => RandomRange(DurationMin, DurationMax),
        };

        // 雨雪越大的天气，自动出现时强度也更足，各档观感进一步拉开
        var intensity = type switch
        {
            WeatherType.Sandstorm => RandomRange(0.8f, 1f),
            WeatherType.LightRain => RandomRange(0.45f, 0.7f),
            WeatherType.Rain => RandomRange(0.6f, 0.85f),
            WeatherType.HeavyRain => RandomRange(0.75f, 0.95f),
            WeatherType.Rainstorm or WeatherType.Storm => RandomRange(0.85f, 1f),
            WeatherType.LightSnow => RandomRange(0.45f, 0.7f),
            WeatherType.HeavySnow => RandomRange(0.75f, 0.95f),
            WeatherType.Blizzard => RandomRange(0.85f, 1f),
            WeatherType.Smog => RandomRange(0.55f, 0.9f),
            WeatherType.Heat => RandomRange(0.7f, 1f),
            WeatherType.Aurora => RandomRange(0.7f, 1f),
            _ => RandomRange(0.55f, 1f),
        };

        return new WeatherRequest(type, intensity);
    }

    private float RandomRange(float min, float max) => min + (float)_random.NextDouble() * (max - min);
}
#endif
