#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Audio;
using Nex.Engine.Formats;
using Nex.App;

namespace Nex.Tests;

/// <summary>
/// 天气持续声的编排与循环接缝：
/// 哪种天气该垫哪几层声底、音量关系对不对、换层时 Key 是否稳定（同一个 Key 才不会重起一段），
/// 以及循环采样接缝处不会掉音量、不会「嗒」一下。
/// </summary>
internal static class WeatherAudioTests
{
    public static void Run(TestRunner t)
    {
        AllWeatherHasSound(t);
        WeatherClipsHaveHeadroom(t);
        ThunderMixKeepsTheRoll(t);
        EveryWeatherBedSetMatches(t);
        RainGetsLouderWithLevel(t);
        SnowGetsLouderWithLevel(t);
        IntensityRaisesPrecipitation(t);
        EachWindWeatherHasItsOwnWind(t);
        HeatHasDryAndCrickets(t);
        HeatPulsesShapeVolumes(t);
        BedKeysAreUnique(t);
        BedVolumesAreInRange(t);
        SeamKeepsConstantSignal(t);
        SeamContinuesSlowRamp(t);
        SeamPreservesPower(t);
        SeamLeavesShortClipsAlone(t);
        SoftClipKeepsHeadroom(t);
    }

    private static List<WeatherBed> Collect(WeatherType type, float intensity = 1f,
        float cricketPulse = 1f, float dryPulse = 1f)
    {
        var beds = new List<WeatherBed>();
        WeatherAudioPlan.Collect(new WeatherAudioInput(type, intensity, cricketPulse, dryPulse), beds);
        return beds;
    }

    private static bool Has(List<WeatherBed> beds, string key)
    {
        foreach (var bed in beds)
        {
            if (bed.Key == key)
                return true;
        }

        return false;
    }

    private static float VolumeOf(List<WeatherBed> beds, string key)
    {
        foreach (var bed in beds)
        {
            if (bed.Key == key)
                return bed.Volume;
        }

        return -1f;
    }

    private static void AllWeatherHasSound(TestRunner t)
    {
        foreach (var type in Enum.GetValues<WeatherType>())
        {
            var layers = Collect(type, type == WeatherType.Clear ? 0 : 1);
            t.Check(layers.Count > 0 && layers.Exists(b => b.Volume > 0), $"天气 {type} 有环境声");
            if (type != WeatherType.Clear)
                t.Check(Collect(type, 0).TrueForAll(b => b.Volume == 0), $"{type} 淡出时所有声层归零");
        }
        t.Check(Has(Collect(WeatherType.AcidRain), WeatherAudioPlan.AcidKey), "酸雨有独立腐蚀声");
        var sky = Collect(WeatherType.Aurora);
        var storm = Collect(WeatherType.ElectromagneticStorm);
        t.Check(Has(sky, WeatherAudioPlan.AuroraKey) && Has(sky, WeatherAudioPlan.SnowKey)
            && !Has(sky, WeatherAudioPlan.WindBlizzardKey), "极光保留轻柔的环境声和雪声");
        t.Check(Has(storm, WeatherAudioPlan.WindBlizzardKey) && !Has(storm, WeatherAudioPlan.SnowKey)
            && VolumeOf(storm, WeatherAudioPlan.AuroraKey) > VolumeOf(sky, WeatherAudioPlan.AuroraKey),
            "电磁风暴采用独立的风声组合和更强的电流声");
    }

    private static void WeatherClipsHaveHeadroom(TestRunner t)
    {
        var keys = new HashSet<string>();
        foreach (var type in Enum.GetValues<WeatherType>())
            foreach (var bed in Collect(type))
                keys.Add(bed.Key);
        foreach (string key in keys)
        {
            var clip = Nex.App.WeatherSoundscape.Prepare(key).GetAwaiter().GetResult();
            var data = SoundLoop.MakeSeamless(clip.Samples, clip.SampleRate, .25f);
            double power = 0;
            foreach (short x in data) power += (double)x * x;
            double rms = Math.Sqrt(power / data.Length);
            t.Check(clip.SampleRate == SoundOutput.SampleRate && rms > 60 && rms < 8000,
                $"环境声 {key} 非静音且保留混音余量");
            t.Check(Math.Abs(data[0] - data[^1]) < 8 * rms, $"环境声 {key} 接缝无尖峰");
        }
        foreach (string cue in new[] { "thunder", "pulse" })
        for (int i = 0; i < (cue == "thunder" ? 8 : 4); ++i)
        {
            var data = Nex.App.WeatherSoundscape.Create(cue+i).Samples;
            t.Check(data[0] == 0 && data[^1] == 0 && Array.Exists(data, x => x > 1000),
                $"{cue} 变体 {i} 非静音，首尾归零");
            if (cue != "thunder") continue;

            // 防止起音变回短促的重击，也要让雨幕下的滚雷有持续的尾音。
            double energy = 0, onset = 0, roll = 0;
            for (int j = 0; j < data.Length; ++j)
            {
                double power = (double)data[j] * data[j];
                energy += power;
                if (j < SoundOutput.SampleRate / 10) onset += power;
                if (j >= SoundOutput.SampleRate * 2) roll += power;
            }
            t.Check(onset < energy * (i >= 4 ? .01 : .12), $"雷声 {i} 前 100 毫秒无过重鼓点");
            t.Check(data.Length >= 5 * SoundOutput.SampleRate && roll > energy * .06,
                $"雷声 {i} 两秒后仍有滚动余音");
        }
    }

    private static void ThunderMixKeepsTheRoll(TestRunner t)
    {
        var roll = WeatherSoundscape.Prepare("thunder0").GetAwaiter().GetResult();
        t.Check(ReferenceEquals(roll, WeatherSoundscape.BlendThunder(roll, null, false, false)),
            "缺少原版音效时保留合成滚雷");
        var before = (short[])roll.Samples.Clone();
        int rate = SoundOutput.SampleRate;
        var raw = new short[rate/2];
        for (int i = 0; i < raw.Length; i++) raw[i] = (short)(i % 2 == 0 ? 30000 : -30000);
        var strike = new SoundClip(raw, rate / 2);
        var near = WeatherSoundscape.BlendThunder(roll, strike, false, false);
        var far = WeatherSoundscape.BlendThunder(roll, strike, true, false);
        t.Check(near.SampleRate == rate && near.Samples.Length == before.Length
            && near.Samples.AsSpan(rate).SequenceEqual(before.AsSpan(rate)),
            "不同采样率的落雷混入后保留原滚雷时长与尾音");
        t.Check(!near.Samples.AsSpan().SequenceEqual(before)
            && !near.Samples.AsSpan().SequenceEqual(far.Samples), "落雷参与混音，远近处理不同");
        t.Check(near.Samples[0] == 0 && far.Samples[0] == 0
            && Array.TrueForAll(near.Samples, x => Math.Abs((int)x) < 32767), "混音无首帧跳变或削波");
        var lead = new short[rate * 6];
        lead[(int)(rate * .68)] = 30000;
        var opening = WeatherSoundscape.BlendThunder(roll, new SoundClip(lead, rate), false, true);
        var quiet = WeatherSoundscape.BlendThunder(roll, new SoundClip(new short[lead.Length], rate), false, true);
        t.Check(!opening.Samples.AsSpan(0, rate / 10).SequenceEqual(quiet.Samples.AsSpan(0, rate / 10)),
            "原版开场主响与滚雷前沿对齐");
        t.Check(roll.Samples.AsSpan().SequenceEqual(before), "混音不改写缓存中的滚雷");
    }

    private static void EveryWeatherBedSetMatches(TestRunner t)
    {
        t.Check(Has(Collect(WeatherType.LightRain), "rain0"), "小雨垫雨幕 0 档");
        t.Check(Has(Collect(WeatherType.Rain), "rain1"), "中雨垫雨幕 1 档");
        t.Check(Has(Collect(WeatherType.HeavyRain), "rain2"), "大雨垫雨幕 2 档");
        t.Check(Has(Collect(WeatherType.Rainstorm), "rain3"), "暴雨垫雨幕 3 档");

        var storm = Collect(WeatherType.Storm);
        t.Check(Has(storm, "rain3"), "暴风雨按暴雨取雨幕档");
        t.Check(Has(storm, WeatherAudioPlan.WindStormKey), "暴风雨再叠一层暴风雨的风");
        t.Equal(2, storm.Count, "暴风雨正好两层");

        var blizzard = Collect(WeatherType.Blizzard);
        t.Check(Has(blizzard, WeatherAudioPlan.SnowKey), "暴风雪垫雪幕");
        t.Check(Has(blizzard, WeatherAudioPlan.WindBlizzardKey), "暴风雪再叠一层暴风雪的风");
        t.Equal(2, blizzard.Count, "暴风雪正好两层");

        t.Check(Has(Collect(WeatherType.LightSnow), WeatherAudioPlan.SnowKey), "小雪垫雪幕");
        t.Check(Has(Collect(WeatherType.Wind), WeatherAudioPlan.WindBreezeKey), "刮风垫常规风");
        t.Check(Has(Collect(WeatherType.Sandstorm), WeatherAudioPlan.WindSandKey), "沙尘暴垫沙尘暴的风");

        var hail = Collect(WeatherType.Hail);
        t.Check(Has(hail, WeatherAudioPlan.HailKey), "冰雹垫冰雹声");
        t.Check(Has(hail, WeatherAudioPlan.WindBlizzardKey), "冰雹再垫一层冷风");
        t.Equal(2, hail.Count, "冰雹正好两层");

        var heat = Collect(WeatherType.Heat);
        t.Check(Has(heat, WeatherAudioPlan.DryKey), "极热垫干风");
        t.Check(Has(heat, WeatherAudioPlan.CricketsKey), "极热垫虫鸣");
        t.Equal(2, heat.Count, "极热正好两层");
    }

    /// <summary>雨越大越响：同一强度下小雨 &lt; 中雨 &lt; 大雨 &lt; 暴雨。</summary>
    private static void RainGetsLouderWithLevel(TestRunner t)
    {
        var light = VolumeOf(Collect(WeatherType.LightRain, 0.8f), "rain0");
        var medium = VolumeOf(Collect(WeatherType.Rain, 0.8f), "rain1");
        var heavy = VolumeOf(Collect(WeatherType.HeavyRain, 0.8f), "rain2");
        var storm = VolumeOf(Collect(WeatherType.Rainstorm, 0.8f), "rain3");

        t.Check(light < medium, "中雨比小雨响");
        t.Check(medium < heavy, "大雨比中雨响");
        t.Check(heavy < storm, "暴雨比大雨响");
    }

    /// <summary>四档雪势共用一个 Key（换档不重起一段），音量随雪势递增。</summary>
    private static void SnowGetsLouderWithLevel(TestRunner t)
    {
        var light = VolumeOf(Collect(WeatherType.LightSnow, 0.8f), WeatherAudioPlan.SnowKey);
        var medium = VolumeOf(Collect(WeatherType.Snow, 0.8f), WeatherAudioPlan.SnowKey);
        var heavy = VolumeOf(Collect(WeatherType.HeavySnow, 0.8f), WeatherAudioPlan.SnowKey);
        var blizzard = VolumeOf(Collect(WeatherType.Blizzard, 0.8f), WeatherAudioPlan.SnowKey);

        t.Check(light < medium, "中雪比小雪响");
        t.Check(medium < heavy, "大雪比中雪响");
        t.Check(heavy < blizzard, "暴风雪比大雪响");
    }

    /// <summary>强度爬升时雨声 / 雪声跟着变响，音量也是渐变的，不会一步跳到底。</summary>
    private static void IntensityRaisesPrecipitation(TestRunner t)
    {
        var weak = VolumeOf(Collect(WeatherType.Rain, 0.2f), "rain1");
        var strong = VolumeOf(Collect(WeatherType.Rain, 1f), "rain1");
        t.Check(strong > weak, "强度越高雨声越响");

        var weakSnow = VolumeOf(Collect(WeatherType.Snow, 0.2f), WeatherAudioPlan.SnowKey);
        var strongSnow = VolumeOf(Collect(WeatherType.Snow, 1f), WeatherAudioPlan.SnowKey);
        t.Check(strongSnow > weakSnow, "强度越高雪声越响");
    }

    /// <summary>
    /// 四种风各用各的 Key 与采样：常规刮风、暴风雨、暴风雪、沙尘暴不再是同一段通用风声，
    /// 互相切换时才会交叉淡化换一段，同一种天气里则一直循环同一段。
    /// </summary>
    private static void EachWindWeatherHasItsOwnWind(TestRunner t)
    {
        var breeze = Collect(WeatherType.Wind);
        var storm = Collect(WeatherType.Storm);
        var blizzard = Collect(WeatherType.Blizzard);
        var sand = Collect(WeatherType.Sandstorm);

        var keys = new[]
        {
            WeatherAudioPlan.WindBreezeKey,
            WeatherAudioPlan.WindStormKey,
            WeatherAudioPlan.WindBlizzardKey,
            WeatherAudioPlan.WindSandKey,
        };

        t.Check(Has(breeze, keys[0]), "刮风用常规风");
        t.Check(Has(storm, keys[1]), "暴风雨用暴风雨的风");
        t.Check(Has(blizzard, keys[2]), "暴风雪用暴风雪的风");
        t.Check(Has(sand, keys[3]), "沙尘暴用沙尘暴的风");

        // 四者互不相同，否则又会退回「四种天气一段风」
        for (var i = 0; i < keys.Length; i++)
        {
            for (var j = i + 1; j < keys.Length; j++)
                t.Check(keys[i] != keys[j], $"风的 Key 互不相同：{keys[i]} / {keys[j]}");
        }
    }

    /// <summary>极热的两层声底：干风与虫鸣都在，且虫鸣比干风响（干风只是垫底）。</summary>
    private static void HeatHasDryAndCrickets(TestRunner t)
    {
        var heat = Collect(WeatherType.Heat);
        var dry = VolumeOf(heat, WeatherAudioPlan.DryKey);
        var cricket = VolumeOf(heat, WeatherAudioPlan.CricketsKey);

        t.Check(dry > 0f && cricket > 0f, "极热两层声底都有音量");
        t.Check(cricket < .45f && dry < .35f, "虫鸣与干风给战斗声留出空间");
    }

    /// <summary>虫鸣 / 风势的脉冲直接把音量推上去：起伏靠音量，不靠中途把声音掐掉。</summary>
    private static void HeatPulsesShapeVolumes(TestRunner t)
    {
        var quiet = Collect(WeatherType.Heat, cricketPulse: 0.1f, dryPulse: 0.1f);
        var loud = Collect(WeatherType.Heat, cricketPulse: 1f, dryPulse: 1f);

        t.Check(VolumeOf(loud, WeatherAudioPlan.CricketsKey) > VolumeOf(quiet, WeatherAudioPlan.CricketsKey),
            "虫鸣脉冲越高越响");
        t.Check(VolumeOf(loud, WeatherAudioPlan.DryKey) > VolumeOf(quiet, WeatherAudioPlan.DryKey),
            "风势脉冲越高越响");
    }

    /// <summary>同一天气不会给出重复的 Key：重复会让渲染层把同一层声底起两遍。</summary>
    private static void BedKeysAreUnique(TestRunner t)
    {
        var types = (WeatherType[])Enum.GetValues(typeof(WeatherType));
        var duplicate = string.Empty;

        foreach (var type in types)
        {
            var beds = Collect(type, 0.7f, 0.5f, 0.5f);
            for (var i = 0; i < beds.Count && duplicate.Length == 0; i++)
            {
                for (var j = i + 1; j < beds.Count; j++)
                {
                    if (beds[i].Key != beds[j].Key)
                        continue;

                    duplicate = $"{type}/{beds[i].Key}";
                    break;
                }
            }
        }

        t.Check(duplicate.Length == 0, $"同一天气的持续声 Key 不重复（重复：{duplicate}）");
    }

    /// <summary>音量必须落在 0~1，否则混音层会削掉或直接丢弃这一层。</summary>
    private static void BedVolumesAreInRange(TestRunner t)
    {
        var bad = string.Empty;
        var types = (WeatherType[])Enum.GetValues(typeof(WeatherType));

        foreach (var type in types)
        {
            foreach (var intensity in new[] { 0f, 0.5f, 1f })
            {
                foreach (var bed in Collect(type, intensity, 1f, 1f))
                {
                    if (bed.Volume >= 0f && bed.Volume <= 1f)
                        continue;

                    bad = $"{type}/{bed.Key}={bed.Volume}";
                }
            }
        }

        t.Check(bad.Length == 0, $"持续声音量都在 0~1（越界：{bad}）");
    }

    /// <summary>
    /// 把一段恒定电平接成循环后必须还是恒定电平：
    /// 旧实现给循环采样首尾各加淡入淡出，每循环一次就掉一次音量，听感就是「呼吸」。
    /// </summary>
    private static void SeamKeepsConstantSignal(TestRunner t)
    {
        const int rate = 22050;
        var source = new short[rate * 2];
        Array.Fill(source, (short)8000);

        var looped = SoundLoop.MakeSeamless(source, rate, 0.25f);

        t.Equal(source.Length - rate / 4, looped.Length, "循环采样长度扣掉交叉淡化长度");

        var minimum = short.MaxValue;
        var maximum = short.MinValue;
        foreach (var sample in looped)
        {
            minimum = Math.Min(minimum, sample);
            maximum = Math.Max(maximum, sample);
        }

        t.Check(minimum >= 7900, "恒定电平接成循环后不掉音量");
        t.Check(maximum <= 11400, "接缝的等功率叠加不超过 +3dB");
    }

    /// <summary>
    /// 缓慢爬升的一段信号接成循环后，开头应该接得住末尾（而不是回到零）：
    /// 这就是循环点听不到「咔」的原因。
    /// </summary>
    private static void SeamContinuesSlowRamp(TestRunner t)
    {
        const int rate = 22050;
        var source = new short[rate * 2];
        for (var i = 0; i < source.Length; i++)
            source[i] = (short)(i * 20000 / source.Length);

        var fade = rate / 4;
        var looped = SoundLoop.MakeSeamless(source, rate, 0.25f);

        var expected = source[source.Length - fade];
        var actual = looped[0];
        t.Check(Math.Abs(actual - expected) <= 2, $"循环开头接住末尾电平（末尾 {expected}，开头 {actual}）");
        t.Check(looped[looped.Length - 1] == source[looped.Length - 1], "循环末尾与原始采样一致");
    }

    /// <summary>
    /// 等功率交叉淡化：两段互不相关的噪声叠在接缝处，整体响度不应该掉下去（掉 -3dB 就是听得出来的凹陷）。
    /// </summary>
    private static void SeamPreservesPower(TestRunner t)
    {
        const int rate = 22050;
        var source = new short[rate * 2];
        var random = new Random(20261217);
        for (var i = 0; i < source.Length; i++)
            source[i] = (short)(random.Next(-9000, 9000));

        var looped = SoundLoop.MakeSeamless(source, rate, 0.25f);

        var fade = rate / 4;
        var seam = Rms(looped, 0, fade);
        var body = Rms(looped, fade, looped.Length - fade);

        t.Check(body > 0f && seam > body * 0.85f && seam < body * 1.15f,
            $"接缝处响度不塌陷（整段 {body:F0}，接缝 {seam:F0}）");
    }

    private static float Rms(short[] samples, int start, int count)
    {
        if (count <= 0)
            return 0f;

        var sum = 0.0;
        for (var i = start; i < start + count && i < samples.Length; i++)
            sum += (double)samples[i] * samples[i];

        return (float)Math.Sqrt(sum / count);
    }

    /// <summary>过短的采样不动它：交叉淡化会把整段吃掉，不如原样循环。</summary>
    private static void SeamLeavesShortClipsAlone(TestRunner t)
    {
        var source = new short[] { 100, -100, 200, -200 };
        var looped = SoundLoop.MakeSeamless(source, 22050, 0.25f);

        t.Equal(4, looped.Length, "过短采样保持原长");
        t.Equal((short)100, looped[0], "过短采样内容不变");
    }

    /// <summary>软限幅：小幅原样通过，大信号压进满刻度以内，且不会反相。</summary>
    private static void SoftClipKeepsHeadroom(TestRunner t)
    {
        t.Equal(0, SoundOutput.SoftClip(0), "软限幅不过零");
        t.Equal(12000, SoundOutput.SoftClip(12000), "软限幅小幅原样通过");
        t.Equal(-12000, SoundOutput.SoftClip(-12000), "软限幅小幅原样通过（负）");
        t.Check(SoundOutput.SoftClip(200000) <= short.MaxValue, "软限幅不越上界");
        t.Check(SoundOutput.SoftClip(-200000) >= short.MinValue, "软限幅不越下界");
        t.Check(SoundOutput.SoftClip(200000) > SoundOutput.SoftClip(30000), "软限幅保持单调");
    }
}
#endif
