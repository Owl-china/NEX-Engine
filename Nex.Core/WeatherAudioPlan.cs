#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 一层天气持续声：<see cref="Key"/> 相同的两帧视为同一段声音，只调音量；
/// Key 一换就交叉淡化过去（小雨 → 大雨、雨 → 雪、常规风 → 暴风雨的风）。
/// </summary>
public readonly record struct WeatherBed(string Key, float Volume);

/// <summary>
/// 天气底层声的输入：天气本身，加上两路由表现层缓慢起伏的 0~1 脉冲
/// （虫鸣、干风）以及日照强度。
/// </summary>
public readonly record struct WeatherAudioInput(
    WeatherType Type,
    float Intensity,
    float CricketPulse = 1f,
    float DryPulse = 1f,
    float Daylight = 1f);

/// <summary>
/// 这一帧的天气该垫哪几层持续声、各多大声。
///
/// 雨幕、雪幕、风声、虫鸣、极光和电磁风暴都有持续的环境声，所以这里只算「该有哪几层、音量多少」，
/// 起播、调音量与交叉淡化交给渲染层。纯计算、不碰音频设备，可以脱离运行环境单独测试。
/// </summary>
public static class WeatherAudioPlan
{
    /// <summary>雨幕的 Key 前缀，后面接降水等级（rain0 ~ rain3）。</summary>
    public const string RainKeyPrefix = "rain";

    /// <summary>雪幕：四档雪势共用一个 Key，从小雪转到大雪只调音量，不重起一段。</summary>
    public const string SnowKey = "snow";

    /// <summary>常规刮风的风声。</summary>
    public const string WindBreezeKey = "wind-breeze";

    /// <summary>暴风雨的风声：低沉厚实、呼啸偏低，叠在雨幕之上。</summary>
    public const string WindStormKey = "wind-storm";

    /// <summary>暴风雪的风声：又冷又尖，细密冰粒气声加高而窄的尖啸。</summary>
    public const string WindBlizzardKey = "wind-blizzard";

    /// <summary>沙尘暴的风声：干燥厚中频，风里夹着沙粒。</summary>
    public const string WindSandKey = "wind-sand";

    /// <summary>冰雹：密集冰粒砸在屋顶与地面上的噼啪声。</summary>
    public const string HailKey = "hail";

    /// <summary>沙漠虫鸣。</summary>
    public const string CricketsKey = "crickets";

    public const string ClearKey = "meadow", SmogKey = "mist", AuroraKey = "magnetic";
    public const string DryKey = "dry-air", AcidKey = "sizzle", SandKey = "grit";
    private static readonly string[] RainKeys = { "rain0", "rain1", "rain2", "rain3" };

    public static void AddCompanion(in WeatherAudioInput input,List<WeatherBed> beds)
    {
        if(input.Type==WeatherType.Clear || input.Intensity<=0)return;
        int start=beds.Count;
        Collect(input,beds);
        // Wind, grit and snow can already be present. One loop per key, no second gain pass.
        for(int i=beds.Count-1;i>=start;--i)
        for(int j=0;j<start;j++)
            if(beds[i].Key==beds[j].Key)
            {
                if(beds[i].Volume>beds[j].Volume)beds[j]=beds[i];
                beds.RemoveAt(i);
                break;
            }
    }

    public static void Collect(in WeatherAudioInput input, List<WeatherBed> beds)
    {
        var type = input.Type;
        var intensity = Math.Clamp(input.Intensity, 0f, 1f);

        float sun = Math.Clamp(input.Daylight, 0, 1);
        // 晴天的天气强度按约定为零，环境底声独立于降水强度。
        if (type == WeatherType.Clear)
        {
            beds.Add(new WeatherBed(ClearKey, .14f + .085f * sun));
            if (sun < .45f) beds.Add(new WeatherBed(CricketsKey, (.45f - sun) * .48f));
        }
        if (type == WeatherType.Smog)
            beds.Add(new WeatherBed(SmogKey, .23f * intensity));
        if (type == WeatherType.Aurora)
        {
            beds.Add(new WeatherBed(AuroraKey, .082f * intensity));
            beds.Add(new WeatherBed(SnowKey, .15f * intensity));
        }
        if (WeatherEvents.Find(type) is { } p)
        {
            var (baseKey, texture, gain) = type switch
            {
                WeatherType.Tornado => (WindStormKey, WindBreezeKey, .65f),
                WeatherType.DustDevil => (WindSandKey, SandKey, .36f),
                WeatherType.FireWhirl => (WindStormKey, AcidKey, .46f),
                WeatherType.Waterspout => (WindStormKey, RainKeys[1], .52f),
                _ => (AuroraKey, WindBlizzardKey, .51f)
            };
            beds.Add(new WeatherBed(baseKey, gain * intensity * p.Sound));
            beds.Add(new WeatherBed(texture, .24f * intensity * p.Sound));
        }
        if (type == WeatherType.AcidRain)
            beds.Add(new WeatherBed(AcidKey, .19f * intensity));
        if (type == WeatherType.Sandstorm)
            beds.Add(new WeatherBed(SandKey, .26f * intensity));

        // 雨：小雨轻而薄，越往大雨 / 暴雨越响；暴风雨按暴雨取档，再压上整体风势
        var rainLevel = WeatherRules.RainLevel(type);
        if (rainLevel >= 0)
        {
            var volume = (.29f + rainLevel * .136f) * MathF.Sqrt(intensity);
            if (type == WeatherType.Storm)
                volume += .032f * intensity;

            beds.Add(new WeatherBed(RainKeys[rainLevel], Math.Clamp(volume, 0f, 1f)));
        }

        // 雪：雪落安静，整体比雨低一档；雪越大越厚
        var snowLevel = WeatherRules.SnowLevel(type);
        if (snowLevel >= 0)
        {
            var volume = (.135f + snowLevel * .080f) * MathF.Sqrt(intensity);
            beds.Add(new WeatherBed(SnowKey, Math.Clamp(volume, 0f, 1f)));
        }

        // 风：四种天气各有自己的风声——常规风松、暴风雨沉、暴风雪尖、沙尘暴干，
        // 不再是四种天气共用同一段通用风声
        var windKey = type switch
        {
            WeatherType.Wind => WindBreezeKey,
            WeatherType.Storm => WindStormKey,
            WeatherType.Blizzard => WindBlizzardKey,
            WeatherType.Sandstorm => WindSandKey,
            _ => null,
        };

        if (windKey is not null)
            beds.Add(new WeatherBed(windKey, intensity * (type switch { WeatherType.Wind => .48f, WeatherType.Storm => .32f, WeatherType.Blizzard => .61f, _ => .46f })));

        // 冰雹：密集冰粒砸下来的噼啪声，再垫一层偏冷的暴风雪风
        if (type == WeatherType.Hail)
        {
            beds.Add(new WeatherBed(HailKey, .52f * MathF.Sqrt(intensity)));
            beds.Add(new WeatherBed(WindBlizzardKey, .26f * intensity));
        }

        if (type == WeatherType.Heat)
        {
            float dry = Math.Clamp(input.DryPulse, 0, 1);
            float cricket = Math.Clamp(input.CricketPulse, 0, 1);
            beds.Add(new WeatherBed(DryKey, (.17f + .12f * dry) * intensity));
            beds.Add(new WeatherBed(CricketsKey, (.15f + .26f * cricket) * (1 - .22f*sun) * intensity));
        }
    }
}
#endif
