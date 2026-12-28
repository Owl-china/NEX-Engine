#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
namespace Nex.App;

// 按原版、共用 INI、Beta INI 逐层覆盖。进图后使用同一个不可变快照。
internal sealed record CloudSettings
{
    internal static CloudSettings Loaded { get; set; } = new();

    public int Enabled { get; init; } = 1;
    public float Coverage { get; init; } = 1f;
    public float Variation { get; init; } = 0.78f;
    public float PatchSpan { get; init; } = 1750f;
    public float ChangeSeconds { get; init; } = 68f;
    public float ClearFade { get; init; } = 4f;
    public float RestSeconds { get; init; } = 14f;
    public float WindStretch { get; init; } = 0.48f;
    public float TrailChance { get; init; } = 0.22f;
    public float ThinChance { get; init; } = 0.2f;
    public float FragmentChance { get; init; } = 0.24f;
    public float VeilDensity { get; init; } = 0.12f;
    public float VeilSpeed { get; init; } = 0.62f;
    public float VeilAlpha { get; init; } = 0.23f;
    public float ShadowStrength { get; init; } = 1f;
    public float ObjectResponse { get; init; } = 0.62f;
    public float Relief { get; init; } = 0.65f;
    public float ShaftStrength { get; init; } = 1f;
    public int SunTrack { get; init; } = 1;
    public float MaxSlope { get; init; } = 1.12f;
    public float NoonLength { get; init; } = 325f;
    public float HorizonLength { get; init; } = 510f;
    public float FanSpread { get; init; } = 0.095f;
    public int DustCount { get; init; } = 155;
    public float DustOpacity { get; init; } = 0.46f;
    public int BakeHz { get; init; } = 24;
    public int MediumHz { get; init; } = 16;
    public int Seed { get; init; } = 0;

    internal CloudSettings Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("NexClouds", out var s)) return this;
        float Number(string key, float fallback, float min, float max)
            => s.TryGetValue(key,out var text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                && float.IsFinite(n) ? Math.Clamp(n,min,max) : fallback;
        int Integer(string key, int fallback, int min, int max)
            => s.TryGetValue(key,out var text) && int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out var n)
                ? Math.Clamp(n,min,max) : fallback;
        return this with
        {
            Enabled = Integer(nameof(Enabled), Enabled, 0, 1),
            Coverage = Number(nameof(Coverage), Coverage, 0f, 1.8f),
            Variation = Number(nameof(Variation), Variation, 0f, 1f),
            PatchSpan = Number(nameof(PatchSpan), PatchSpan, 600f, 6000f),
            ChangeSeconds = Number(nameof(ChangeSeconds), ChangeSeconds, 20f, 300f),
            ClearFade = Number(nameof(ClearFade), ClearFade, 0f, 20f),
            RestSeconds = Number(nameof(RestSeconds), RestSeconds, 0f, 90f),
            WindStretch = Number(nameof(WindStretch), WindStretch, 0f, 1f),
            TrailChance = Number(nameof(TrailChance), TrailChance, 0f, 1f),
            ThinChance = Number(nameof(ThinChance), ThinChance, 0f, 1f),
            FragmentChance = Number(nameof(FragmentChance), FragmentChance, 0f, 1f),
            VeilDensity = Number(nameof(VeilDensity), VeilDensity, 0f, 0.5f),
            VeilSpeed = Number(nameof(VeilSpeed), VeilSpeed, 0.2f, 1f),
            VeilAlpha = Number(nameof(VeilAlpha), VeilAlpha, 0f, 0.6f),
            ShadowStrength = Number(nameof(ShadowStrength), ShadowStrength, 0f, 1f),
            ObjectResponse = Number(nameof(ObjectResponse), ObjectResponse, 0f, 0.75f),
            Relief = Number(nameof(Relief), Relief, 0f, 1.25f),
            ShaftStrength = Number(nameof(ShaftStrength), ShaftStrength, 0f, 1.6f),
            SunTrack = Integer(nameof(SunTrack), SunTrack, 0, 1),
            MaxSlope = Number(nameof(MaxSlope), MaxSlope, 0f, 1.6f),
            NoonLength = Number(nameof(NoonLength), NoonLength, 120f, 480f),
            HorizonLength = Number(nameof(HorizonLength), HorizonLength, 200f, 670f),
            FanSpread = Number(nameof(FanSpread), FanSpread, 0f, 0.24f),
            DustCount = Integer(nameof(DustCount), DustCount, 0, 500),
            DustOpacity = Number(nameof(DustOpacity), DustOpacity, 0f, 1f),
            BakeHz = Integer(nameof(BakeHz), BakeHz, 10, 30),
            MediumHz = Integer(nameof(MediumHz), MediumHz, 8, 30),
            Seed = Integer(nameof(Seed), Seed, 0, 2147483647),
        };
    }
}

internal readonly record struct CloudSun(float Slope, float Length, float Warmth, float Evening)
{
    internal static CloudSun At(float phase, CloudSettings config)
    {
        if (config.SunTrack == 0) return new(.58f,415,.48f,.5f);
        float azimuth = -MathF.Sin(phase*MathF.Tau);
        float low = 1-Math.Clamp(MathF.Cos(phase*MathF.Tau),0,1);
        return new(azimuth*config.MaxSlope, float.Lerp(config.NoonLength,config.HorizonLength,low),
            low*(2-low), .5f-.5f*azimuth);
    }
}
#endif
