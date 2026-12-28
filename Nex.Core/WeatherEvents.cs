#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

/// <summary>β 新增天气。权重按旧池每一票的四分之一计。时长用秒，世界速度用 1× 投影像素/秒。</summary>
public sealed record WeatherEventProfile(
    WeatherType Type, string Theaters, int Weight, bool Warn, float MinSeconds, float MaxSeconds,
    float MinIntensity, float MaxIntensity, float Travel, float Height, float Rotation,
    float WaveStrength, bool Enabled = true, float Preview = 1, float RiseSeconds = 1.8f,
    float Lifetime = 32, float DischargeSeconds = 5.5f, float Sound = 1, bool FocusInLab = true,
    float ResponseRadius = 260, float Response = 1, float GaleStrength = 1, float ArcStrength = 1)
{
    public VortexTuning Impact { get; init; } = VortexTuning.For(Type);
    // Optical multipliers only. They never enter the wind or contact solver.
    public float SkirtDensity { get; init; } = 1;
    public float FlowDetail { get; init; } = 1;
    public ThunderTuning Thunder { get; init; } = new();
    public bool Vortex => Type != WeatherType.ElectromagneticStorm;
    public bool Water => Type == WeatherType.Waterspout;
    // 机体与绘制共用实际柱高。尘卷和火卷在生长、消散时自下而上收缩。
    public float ColumnHeight(float growth) => Height *
        (Type is WeatherType.DustDevil or WeatherType.FireWhirl ? .34f+.66f*growth : 1);
}

public static partial class WeatherEvents
{
    private static readonly WeatherEventProfile[] Defaults =
    [
        new(WeatherType.Tornado, "TEM,URB", 2, true, 36, 72, .80f, 1, 32, 405, .48f, .75f),
        new(WeatherType.DustDevil, "DES", 4, false, 24, 52, .63f, .95f, 24, 265, .65f, .10f, Lifetime: 22),
        new(WeatherType.FireWhirl, "DES", 1, true, 26, 45, .80f, 1, 14, 310, .68f, .10f, Lifetime: 24),
        new(WeatherType.Waterspout, "TEM,URB,SNO", 2, true, 32, 64, .74f, 1, 28, 398, .55f, .90f),
        new(WeatherType.ElectromagneticStorm, "TEM,URB,SNO,DES", 1, true, 30, 55, .78f, 1, 0, 0, 0, .24f)
    ];

    // 共享表现参数不影响排程、判定和随机数。风向时间表示速度逼近目标 90% 所需秒数。
    public static float WindResponseSeconds { get; private set; } = .92f;
    public static float LensStrength { get; private set; } = 1;

    private static float ReadNumber(Dictionary<string, string> section, string key, float old, float min, float max) =>
        section.TryGetValue(key, out var text) &&
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f)
        ? Math.Clamp(f, min, max) : old;

    private static WeatherEventProfile[] _profiles = (WeatherEventProfile[])Defaults.Clone();
    public static WeatherEventProfile? Find(WeatherType type)
    {
        int index = (int)type - (int)WeatherType.Tornado;
        return (uint)index < _profiles.Length ? _profiles[index] : null;
    }

    public static void Reset()
    {
        ResetWind();
        WindResponseSeconds = .92f;
        LensStrength = 1;
        _profiles = (WeatherEventProfile[])Defaults.Clone();
        _pools.Clear();
    }

    // 仅覆盖当前文件实际提供的键。越界值钳位，无效或非有限数回退到上一层。
    public static void Apply(Dictionary<string, Dictionary<string, string>> sections)
    {
        ApplyWind(sections);
        if (sections.TryGetValue("Weather.View", out var view))
        {
            WindResponseSeconds = ReadNumber(view, "WindResponseSeconds", WindResponseSeconds, .25f, 5);
            LensStrength = ReadNumber(view, "LensStrength", LensStrength, 0, 1.5f);
        }
        for (int i = 0; i < _profiles.Length; ++i)
        {
            var p = _profiles[i];
            if (!sections.TryGetValue("Weather." + p.Type, out var section)) continue;
            bool Flag(string key, bool old) => section.TryGetValue(key, out var text)
                ? text.ToLowerInvariant() switch
                {
                    "yes" or "true" or "1" => true, "no" or "false" or "0" => false, _ => old
                } : old;
            float Read(string key, float old, float min, float max) => ReadNumber(section, key, old, min, max);
            float duration = Read("MinSeconds", p.MinSeconds, 1, 600);
            float strength = Read("MinIntensity", p.MinIntensity, .05f, 1);
            _profiles[i] = p with
            {
                SkirtDensity = p.Vortex ? Read("SkirtDensity", p.SkirtDensity, 0, 2) : p.SkirtDensity,
                FlowDetail = p.Vortex ? Read("FlowDetail", p.FlowDetail, 0, 1.5f) : p.FlowDetail,
                Impact = p.Vortex ? p.Impact.Apply(Flag,Read,section) : p.Impact,
                Thunder = !p.Vortex ? p.Thunder.Apply(Flag,Read) : p.Thunder,
                Enabled = Flag("Enabled", p.Enabled),
                Theaters = section.GetValueOrDefault("Theaters", p.Theaters),
                Weight = (int)Read("Weight", p.Weight, 0, 64),
                Warn = Flag("Warn", p.Warn),
                FocusInLab = Flag("FocusInLab", p.FocusInLab),
                ResponseRadius = Read("ResponseRadius", p.ResponseRadius, 0, 900),
                Response = Read("Response", p.Response, 0, 1),
                MinSeconds = duration,
                MaxSeconds = MathF.Max(duration, Read("MaxSeconds", p.MaxSeconds, 1, 600)),
                MinIntensity = strength,
                MaxIntensity = MathF.Max(strength, Read("MaxIntensity", p.MaxIntensity, .05f, 1)),
                Preview = Read("Preview", p.Preview, .05f, 1),
                Travel = Read("Travel", p.Travel, 0, 180),
                Height = p.Vortex ? Read("Height", p.Height, 80, 900) : 0,
                Rotation = Read("Rotation", p.Rotation, -2, 2),
                RiseSeconds = Read("RiseSeconds", p.RiseSeconds, .2f, 8),
                Lifetime = Read("Lifetime", p.Lifetime, 6, 180),
                GaleStrength = Read("GaleStrength", p.GaleStrength, 0, 1.5f),
                ArcStrength = Read("ArcStrength", p.ArcStrength, 0, 1.5f),
                DischargeSeconds = Read("DischargeSeconds", p.DischargeSeconds, 3, 60),
                WaveStrength = Read("WaveStrength", p.WaveStrength, 0, 1),
                Sound = Read("Sound", p.Sound, 0, 1)
            };
        }
        _pools.Clear();
    }

    private static readonly Dictionary<(string, bool, bool), IReadOnlyList<WeatherType>> _pools = new();
    internal static IReadOnlyList<WeatherType> Pool(string theater, WeatherType[] original, bool land, bool water)
    {
        var key = (theater, land, water);
        if (_pools.TryGetValue(key, out var cached)) return cached;
        var pool = new List<WeatherType>(original.Length * 4 + 12);
        foreach (var type in original)
            for (int n = 0; n < 4; ++n) pool.Add(type);
        foreach (var p in _profiles)
        {
            if (!p.Enabled || p.Weight == 0 || (p.Vortex && !(p.Water ? water : land))) continue;
            if (!Array.Exists(p.Theaters.Split(',', StringSplitOptions.TrimEntries),
                    name => name.TrimStart('.').Equals(theater, StringComparison.OrdinalIgnoreCase))) continue;
            for (int n = 0; n < p.Weight; ++n) pool.Add(p.Type);
        }
        return _pools[key] = pool.AsReadOnly();
    }
}
#endif
