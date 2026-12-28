using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

/// <summary>受损提示只读规则。生命值、维修、射击和坠机逻辑不依赖烟雾。</summary>
public sealed record DamageSmokeRules
{
    public bool Enabled { get; init; } = true;
    public bool GroundVehicles { get; init; } = true;
    public bool Aircraft { get; init; } = true;
    public bool SurfaceShips { get; init; } = true;
    public float Threshold { get; init; } = .5f;
    public float DurationSeconds { get; init; } = Unit.DefaultDamageSmokeDuration;
    public const float MaxSeconds = 120f;

    // 原版受损小灰烟的发射间隔和单团动画。整轮时长只取 DurationSeconds 或单位覆盖。
    public string Image { get; init; } = "SGRYSMK1";
    public int SpawnFrames { get; init; } = 10;
    public int ParticleCap { get; init; } = 7;
    public int MaxEC { get; init; } = 80;
    public int StateAIAdvance { get; init; } = 4;
    public float Translucency { get; init; } = 50;
    public float Velocity { get; init; } = 9;
    public float Deacc { get; init; } = .05f;
    public float FadeSeconds { get; init; } = 1;
    public float OriginFromTop { get; init; } = .38f;

    internal DamageSmokeRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        var settings=sections.GetValueOrDefault("NexDamageSmoke");
        var system=sections.GetValueOrDefault("SmallGreySSys");
        var puff=sections.GetValueOrDefault("SmallGreySmoke");
        var visual=sections.GetValueOrDefault("AudioVisual");
        if (settings==null && system==null && puff==null && visual==null) return this;

        bool Switch(string key,bool previous) => settings?.GetValueOrDefault(key)?.ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => previous
        };
        static float Ratio(string? text,float fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            bool percent=text.EndsWith('%');
            if (!float.TryParse(percent ? text.AsSpan(0,text.Length-1) : text.AsSpan(),
                    NumberStyles.Float,CultureInfo.InvariantCulture,out var value) || !float.IsFinite(value))
                return fallback;
            return Math.Clamp(percent ? value/100f : value,0,1);
        }
        static float Value(Dictionary<string,string>? row,string key,float previous,float maximum) =>
            row!=null && UnitRules.TryParseFloat(row,key,out var n) && float.IsFinite(n)
                ? Math.Clamp(n,0,maximum) : previous;
        static int Count(Dictionary<string,string>? row,string key,int previous,int maximum) =>
            int.TryParse(row?.GetValueOrDefault(key),NumberStyles.Integer,CultureInfo.InvariantCulture,out var n)
                ? Math.Clamp(n,1,maximum) : previous;

        var image=puff?.GetValueOrDefault("Image");
        var yellow=Ratio(visual?.GetValueOrDefault("ConditionYellow"),Threshold);
        return this with
        {
            Enabled=Switch("Enabled",Enabled),
            GroundVehicles=Switch("GroundVehicles",GroundVehicles),
            Aircraft=Switch("Aircraft",Aircraft),
            SurfaceShips=Switch("SurfaceShips",SurfaceShips),
            Threshold=Ratio(settings?.GetValueOrDefault("Threshold"),yellow),
            DurationSeconds=Value(settings,"DurationSeconds",DurationSeconds,MaxSeconds),
            FadeSeconds=Value(settings,"FadeSeconds",FadeSeconds,MaxSeconds),
            OriginFromTop=Ratio(settings?.GetValueOrDefault("OriginFromTop"),OriginFromTop),
            Image=string.IsNullOrWhiteSpace(image) ? Image : image,
            SpawnFrames=Count(system,"SpawnFrames",SpawnFrames,600),
            ParticleCap=Count(system,"ParticleCap",ParticleCap,32),
            MaxEC=Count(puff,"MaxEC",MaxEC,1800),
            StateAIAdvance=Count(puff,"StateAIAdvance",StateAIAdvance,120),
            Translucency=Value(puff,"Translucency",Translucency,100),
            Velocity=Value(puff,"Velocity",Velocity,64),
            Deacc=Value(puff,"Deacc",Deacc,10)
        };
    }

    internal bool Allows(Unit unit)
    {
        if (!Enabled || !unit.IsVehicle || unit.IsLoaded || unit.IsSubmerged) return false;
#if NEX_BETA
        if (unit.IsMissileBody) return false;
        // 分类取单位本身，独立模拟或关闭特殊能力时也能排除导弹和生物。
        if (OriginalUnits.Active?.FindType(unit.ProfileType)?.Effective is {} fields &&
            (BattleRules.Flag(fields,"MissileSpawn") || BattleRules.Flag(fields,"Organic")))
            return false;
#endif
        return unit.IsAircraft ? Aircraft : unit.IsNaval ? SurfaceShips : GroundVehicles;
    }
}

public sealed partial class Unit
{
    public const float DefaultDamageSmokeDuration = 8f;
    private readonly DamageSmokeRules _smokeRules = UnitRules.DamageSmoke;
    private float _damageSmokeDuration;
    private double _damageSmokeLeft;

    public float DamageSmokeLeft => (float)_damageSmokeLeft;
    public float DamageSmokeAge => _damageSmokeDuration - DamageSmokeLeft;
    public float DamageSmokeRatio => _damageSmokeDuration > 0 ? DamageSmokeLeft / _damageSmokeDuration : 0;

    /// <summary>限时受损烟。坠机拖烟由独立的坠机表现处理。</summary>
    public bool IsSmoking => _damageSmokeLeft > 0 && !IsDead && !IsLoaded && !IsSubmerged;

    public void ConfigureDamageSmoke(float duration)
    {
        _damageSmokeDuration = float.IsFinite(duration) ? Math.Clamp(duration,0,DamageSmokeRules.MaxSeconds) : 0;
        _damageSmokeLeft = Math.Min(_damageSmokeLeft,_damageSmokeDuration);
    }

    private void UpdateDamageSmoke(float before)
    {
        float line = MaxHp * _smokeRules.Threshold;
        if (Hp <= 0 || Hp > line)
            _damageSmokeLeft = 0;
        else if (before > line && _damageSmokeDuration > 0 && _smokeRules.Allows(this))
            _damageSmokeLeft = _damageSmokeDuration;
    }

    internal void AdvanceDamageSmoke(float dt)
    {
        if (_damageSmokeLeft <= 0 || !(dt > 0)) return;
        // dt 为单精度。整轮结束时，消掉不超过总时长一个单精度间距的累计尾差。
        double left = _damageSmokeLeft - dt;
        _damageSmokeLeft = left <= MathF.BitIncrement(_damageSmokeDuration) - _damageSmokeDuration ? 0 : left;
    }
}
