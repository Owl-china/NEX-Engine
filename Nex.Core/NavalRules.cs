#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

public enum ShipClass : byte { None, Small, Medium, Large }
public readonly record struct Displacement(ShipClass Class, float Weight);
public readonly record struct GyreResponse(float Thrust, float SinkAfter, float TurnRate, int Variant);

/// <summary>Independent from blast weight, path clearance, cargo size and the art's bounding box.</summary>
public sealed class NavalRules
{
    public GyreSpawnRules Spawn { get; } = new();
    public GyreDriftRules Drift { get; } = new();
    public GyreAudioRules Audio { get; } = new();
    public static NavalRules Active { get; private set; } = new();
    public static void Reset() => Active = new();
    private readonly Dictionary<string,float> _weights = new(StringComparer.OrdinalIgnoreCase);
    private readonly GyreResponse[] _profiles =
    [
        default,
        new(0, 1.35f, 3.8f, 0),
        new(.82f, 6f, 1.65f, 0),
        new(0, 0, .58f, 0)
    ];
    public GyreResponse this[ShipClass tier] => _profiles[(int)tier];
    public float MediumAt { get; private set; } = 2.5f;
    public float LargeAt { get; private set; } = 5f;
    public bool Enabled { get; private set; } = true;
    public bool AffectHover { get; private set; } = true;
    public bool AffectSubmerged { get; private set; } = true;
    public bool AffectDisabled { get; private set; } = true;
    public float Radius { get; private set; } = 10f;
    public float Core { get; private set; } = 1.55f;
    public float Capture { get; private set; } = 4.2f;
    public float Pull { get; private set; } = 2.35f;
    public float Swirl { get; private set; } = 4.6f;
    public float Inertia { get; private set; } = .48f;
    public float Response { get; private set; } = 4f;
    public float Orbit { get; private set; } = .46f;
    public float Release { get; private set; } = 2f;
    public float Helm { get; private set; } = .9f;

    public Displacement Classify(string type, float stockWeight)
    {
        float weight = _weights.GetValueOrDefault(type, stockWeight);
        if (!float.IsFinite(weight) || weight <= 0) return default;
        return new(weight >= LargeAt ? ShipClass.Large : weight >= MediumAt ? ShipClass.Medium : ShipClass.Small, weight);
    }

    // One-based INI override. Resolve once, with no dependency on the combat or particle RNG.
    public int Variant(ShipClass tier, int id)
    {
        int pick = this[tier].Variant;
        return pick == 0 ? 1 + (int)((uint)id % 3) : pick;
    }

    public void Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        Spawn.Apply(sections);
        Drift.Apply(sections);
        Audio.Apply(sections);
        static bool Number(string? raw, out float n) =>
            float.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out n) && float.IsFinite(n);
        if (sections.TryGetValue("ShipWeights",out var ships))
            foreach (var (type,raw) in ships)
                if (Number(raw,out float mass) && mass >= 0) _weights[type] = Math.Min(mass,100);
        if (!sections.TryGetValue("SeaGyre",out var row)) return;
        bool Flag(string key,bool old) => row.GetValueOrDefault(key)?.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true, "no" or "false" or "0" => false, _ => old
        };
        float Read(string key,float old,float min,float max) =>
            Math.Clamp(Number(row.GetValueOrDefault(key),out float n) ? n : old,min,max);
        MediumAt=Read(nameof(MediumAt),MediumAt,.1f,99);
        LargeAt=Read(nameof(LargeAt),LargeAt,MediumAt+.1f,100);
        Enabled=Flag(nameof(Enabled),Enabled);
        AffectHover=Flag(nameof(AffectHover),AffectHover);
        AffectSubmerged=Flag(nameof(AffectSubmerged),AffectSubmerged);
        AffectDisabled=Flag(nameof(AffectDisabled),AffectDisabled);
        Radius=Read(nameof(Radius),Radius,3,14);
        Core=Read(nameof(Core),Core,.5f,Radius-.5f);
        Capture=Read(nameof(Capture),Capture,Core,Radius);
        Orbit=Read(nameof(Orbit),Orbit,0,Core*.8f);
        Pull=Read(nameof(Pull),Pull,0,12);
        Swirl=Read(nameof(Swirl),Swirl,0,16);
        Inertia=Read(nameof(Inertia),Inertia,0,1);
        Response=Read(nameof(Response),Response,.1f,30);
        Release=Read(nameof(Release),Release,0,20);
        Helm=Read(nameof(Helm),Helm,0,1);
        foreach (var tier in new[]{ShipClass.Small,ShipClass.Medium,ShipClass.Large})
        {
            var p=this[tier];
            _profiles[(int)tier]=new(
                Read(tier+".Thrust",p.Thrust,0,1),
                Read(tier+".SinkAfter",p.SinkAfter,0,120),
                Read(tier+".TurnRate",p.TurnRate,0,12),
                (int)Read(tier+".Variant",p.Variant,0,3));
        }
    }
}
#endif
