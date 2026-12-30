#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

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
    private WeatherMembers members;
    private Vector3 powers,targets;
    public WeatherMembers Members=>members;
    public WeatherType Companion=>members.First;
    public float CompanionIntensity=>PowerOf(Companion);
    public float CompanionTarget=>Companion==WeatherType.Clear ? 0 : targets[Slot(Companion)];
    private int Slot(WeatherType t)=>members.A==t?0:members.B==t?1:2;
    public float PowerOf(WeatherType type)=>type==WeatherType.Clear?0:
        Type==type?Intensity:members.Contains(type)?powers[Slot(type)]:0;
    public float AuroraIntensity=>PowerOf(WeatherType.Aurora);
    public float HeatIntensity=>PowerOf(WeatherType.Heat);
    public float ElectricIntensity=>PowerOf(WeatherType.ElectromagneticStorm);

    public WeatherType ColumnType=>Column(0);
    public WeatherType SecondColumnType=>Column(1);
    public float ColumnIntensity=>PowerOf(ColumnType);
    WeatherType Column(int n)
    {
        if(WeatherEvents.Find(Type)?.Vortex==true && n--==0)return Type;
        for(int i=0;i<WeatherMembers.Capacity;i++)
        {
            var kind=members[i];
            if(kind!=WeatherType.Clear && WeatherEvents.Find(kind)?.Vortex==true && n--==0)return kind;
        }
        return WeatherType.Clear;
    }
    public void Set(WeatherRequest request)
    {
        Set(request.Type,request.Intensity);
        if(request.Type==WeatherType.Clear)return;
        for(int i=0;i<WeatherMembers.Capacity;i++)
        {
            var t=request.Members[i];
            if(t==WeatherType.Clear || t==request.Type)continue;
            // A repeated request (e.g. a companion expired) must not restart its siblings.
            if(members[i]!=t)powers[i]=0;
            members=members.With(i,t);
            targets[i]=Math.Clamp(request.Powers[i],0,1);
        }
    }
    private void AdvanceMembers(float step)
    {
        if(members==default)return;
        // A stronger member must not survive the parent's last frame. A member
        // that was already fading faster is still allowed to finish early.
        bool ending=TargetIntensity<=IdleThreshold;
        if(ending && Intensity<=step+IdleThreshold)
        {
            members=default;
            powers=targets=default;
            return;
        }
        float fraction=ending ? 1-step/Intensity : 1;
        for(int i=0;i<WeatherMembers.Capacity;i++)
        {
            if(members[i]==WeatherType.Clear)continue;
            float old=powers[i];
            powers[i]=ending ? MathF.Min(old*fraction,MathF.Max(0,old-step)) :
                old+Math.Clamp(targets[i]-old,-step,step);
            if(powers[i]<=IdleThreshold && targets[i]<=IdleThreshold)
            {
                members=members.With(i,WeatherType.Clear);
                powers[i]=targets[i]=0;
            }
        }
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
        targets=default;
        if(type!=Type && type!=WeatherType.Clear){members=default;powers=default;}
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
        AdvanceMembers(1);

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
        AdvanceMembers(step);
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
public readonly record struct WeatherRequest(WeatherType Type,float Intensity,WeatherMembers Members=default,Vector3 Powers=default)
{
    public WeatherRequest(WeatherType type,float intensity,WeatherType child,float strength)
        : this(type,intensity,new WeatherMembers(child),new Vector3(strength,0,0)) { }
    public WeatherType Companion=>Members.First;
    public float CompanionIntensity=>Companion==WeatherType.Clear?0:
        Companion==Members.A?Powers.X:Companion==Members.B?Powers.Y:Powers.Z;
}

public readonly record struct WeatherWarning(WeatherType Type,int SecondsRemaining,WeatherMembers Members=default)
{
    public WeatherType Companion=>Members.First;
}
#endif
