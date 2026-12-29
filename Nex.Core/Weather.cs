#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 自动天气的剧场限定：每种地图只允许出现合适自己的天气。
/// 所有天气共用规则快照和分区票池。月面不安排自动天气。
/// 参数传剧场扩展名（.tem / .urb / .sno / .des / .vol / .lun），规则集中在这里，测试与运行共用同一份。
/// </summary>
public static partial class WeatherRules
{
    public static bool IsExtreme(WeatherType type) => WeatherEvents.Schedule[type].Warn;

    public static int SightPenalty(WeatherType type) =>
        type is WeatherType.Storm or WeatherType.Blizzard or WeatherType.Sandstorm or WeatherType.Smog ? 2 : 0;

    /// <summary>不指定小时返回按地形筛选的基础票池。实际排程还会核对当地小时和风柱占用。</summary>
    public static IReadOnlyList<WeatherType> ForTheater(string? theaterExtension, bool land=true, bool water=true, float? hour=null)
        => WeatherEvents.Schedule.Pool(WeatherClimates.From(theaterExtension),land,water,hour);

}

/// <summary>
/// 环境天气状态：当前类型、强度与目标强度。
/// 切换天气时强度从零重新爬升，降水粒子数量随强度平滑增减，
/// 直接切到晴天则先淡出再回到 <see cref="WeatherType.Clear"/>。
/// 风力与飞行、海面及风声同步。
/// </summary>
public sealed partial class WeatherState
{
    /// <summary>低于这个强度视为没有降水，用来在淡出结束时收回 Clear。</summary>
    private const float IdleThreshold = 0.001f;

    /// <summary>当前天气类型；淡出途中仍保持原类型，强度归零后才变成晴天。</summary>
    public WeatherType Type { get; private set; } = WeatherType.Clear;

    /// <summary>当前降水强度（0~1）。渲染层按它决定粒子数量与画面压暗程度。</summary>
    public float Intensity { get; private set; }

    /// <summary>目标强度。切换天气后强度朝这个值靠拢。</summary>
    public float TargetIntensity { get; private set; }
    public WeatherType Companion {get;private set;}
    public float CompanionIntensity {get;private set;}
    public float CompanionTarget {get;private set;}
    public WeatherType ColumnType=>WeatherEvents.Find(Companion)?.Vortex==true ? Companion :
        WeatherEvents.Find(Type)?.Vortex==true?Type:WeatherType.Clear;
    public float ColumnIntensity=>ColumnType==Companion?CompanionIntensity:Intensity;
    public float AuroraIntensity=>Type==WeatherType.Aurora?Intensity:Companion==WeatherType.Aurora?CompanionIntensity:0;

    public void Set(WeatherRequest request)
    {
        Set(request.Type,request.Intensity);
        if(request.Type==WeatherType.Clear || request.Companion==WeatherType.Clear)return;
        if(Companion!=request.Companion)CompanionIntensity=0;
        Companion=request.Companion;
        CompanionTarget=Math.Clamp(request.CompanionIntensity,0,1);
    }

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
        CompanionTarget=0;
        if(type!=Type && type!=WeatherType.Clear){Companion=WeatherType.Clear;CompanionIntensity=0;}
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
        CompanionIntensity=CompanionTarget;
        if(CompanionTarget<=IdleThreshold)Companion=WeatherType.Clear;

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
        if(Companion!=WeatherType.Clear)
        {
            CompanionIntensity+=Math.Clamp(CompanionTarget-CompanionIntensity,-step,step);
            if(CompanionIntensity<=IdleThreshold && CompanionTarget<=IdleThreshold)
            { Companion=WeatherType.Clear; CompanionIntensity=0; }
        }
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
public readonly record struct WeatherRequest(WeatherType Type,float Intensity,
    WeatherType Companion=WeatherType.Clear,float CompanionIntensity=0);

public readonly record struct WeatherWarning(WeatherType Type,int SecondsRemaining,WeatherType Companion=WeatherType.Clear);
#endif
