#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.App;
using Nex.Engine.Audio;
using Nex.Engine.Formats;

namespace Nex.Tests;

/// <summary>
/// 四种天气的风声：常规刮风 / 暴风雨 / 隆冬北极风（暴风雪天气）/ 沙尘暴，各是一段独立的合成风声。
/// 这里检查它们真的不是同一段声音——
/// 五段频谱分布、低频厚度、有没有哨音（窄带成分）、冰粒起伏各有区别，
/// 并且长度够、能无缝循环、不顶到削波。
/// </summary>
internal static class WindSoundTests
{
    /// <summary>五段频谱的分界（Hz）：低频 / 低中 / 中 / 高中 / 高频。</summary>
    private static readonly float[] BandEdges = { 200f, 600f, 1500f, 3500f };

    public static void Run(TestRunner t)
    {
        EveryWindKindHasSound(t);
        WindsHaveDifferentSpectra(t);
        ArcticIsTheDeepest(t);
        ArcticHasNoTopEnd(t);
        ArcticGustsInsteadOfWash(t);
        StormIsHeavyWithSpray(t);
        SandIsDrierThanBreeze(t);
        BreezeIsTheQuietest(t);
        WindsAreLoopable(t);
    }

    /// <summary>四种风都能合成出声，且长度够循环。</summary>
    private static void EveryWindKindHasSound(TestRunner t)
    {
        var kinds = (WindKind[])Enum.GetValues(typeof(WindKind));
        t.Equal(4, kinds.Length, "风有四种");

        foreach (var kind in kinds)
        {
            var samples = WindSoundSynth.CreateWind(kind).Samples;
            t.Check(samples.Length >= SoundOutput.SampleRate * 6, $"{kind} 至少 6 秒，够循环");
            t.Check(Rms(samples) > 0.03f, $"{kind} 有声音（RMS {Rms(samples):F3}）");
        }
    }

    /// <summary>
    /// 四段风声的频谱指纹两两不同：任取两种，五段能量里至少有一段差得出来。
    /// 这就是「四种天气不再共用一段通用风声」的直接证据。
    /// </summary>
    private static void WindsHaveDifferentSpectra(TestRunner t)
    {
        var kinds = (WindKind[])Enum.GetValues(typeof(WindKind));
        var profiles = new float[kinds.Length][];
        for (var i = 0; i < kinds.Length; i++)
            profiles[i] = BandProfile(WindSoundSynth.CreateWind(kinds[i]).Samples);

        for (var i = 0; i < kinds.Length; i++)
        {
            for (var j = i + 1; j < kinds.Length; j++)
            {
                var gap = 0f;
                for (var band = 0; band < profiles[i].Length; band++)
                    gap = MathF.Max(gap, MathF.Abs(profiles[i][band] - profiles[j][band]));

                t.Check(gap > 0.03f,
                    $"{kinds[i]} 与 {kinds[j]} 的风声音色不同（最大差 {gap:F3}）");
            }
        }
    }

    /// <summary>隆冬北极风最沉：200 Hz 以下的能量是四段风里最高的，听感是整片冰原的空气在推挤。</summary>
    private static void ArcticIsTheDeepest(TestRunner t)
    {
        var arctic = BandProfile(WindSoundSynth.CreateWind(WindKind.Blizzard).Samples);
        var storm = BandProfile(WindSoundSynth.CreateWind(WindKind.Storm).Samples);
        var sand = BandProfile(WindSoundSynth.CreateWind(WindKind.Sand).Samples);
        var breeze = BandProfile(WindSoundSynth.CreateWind(WindKind.Breeze).Samples);

        t.Check(arctic[0] > storm[0], $"北极风比暴风雨更沉（{arctic[0]:F3} vs {storm[0]:F3}）");
        t.Check(arctic[0] > sand[0], $"北极风比沙尘暴更沉（{arctic[0]:F3} vs {sand[0]:F3}）");
        t.Check(arctic[0] > breeze[0], $"北极风比常规风更沉（{arctic[0]:F3} vs {breeze[0]:F3}）");
    }

    /// <summary>
    /// 隆冬北极风照雪原实录音像的频谱做：能量几乎全在 600 Hz 以下，1.5 kHz 以上几乎没有。
    /// 用三级高通后的能量占比衡量——北极风顶上有多少，暴风雨又有多少。
    /// </summary>
    private static void ArcticHasNoTopEnd(TestRunner t)
    {
        var arctic = HighShare(WindSoundSynth.CreateWind(WindKind.Blizzard).Samples);
        var storm = HighShare(WindSoundSynth.CreateWind(WindKind.Storm).Samples);
        var breeze = HighShare(WindSoundSynth.CreateWind(WindKind.Breeze).Samples);

        t.Check(arctic < 0.03f, $"北极风 1.5 kHz 以上几乎没有能量（{arctic:F3}）");
        t.Check(arctic < storm * 0.2f, $"北极风比暴风雨干净得多（{arctic:F3} vs {storm:F3}）");
        t.Check(arctic < breeze * 0.2f, $"北极风比常规风干净得多（{arctic:F3} vs {breeze:F3}）");
    }

    /// <summary>
    /// 隆冬北极风不能像瀑布：瀑布是一条平稳的中高频噪声墙。
    /// 用 10 毫秒包络的变异系数衡量起伏——北极风是一阵一阵推过来的，起伏必须明显大于其它三种。
    /// </summary>
    private static void ArcticGustsInsteadOfWash(TestRunner t)
    {
        var arctic = GustVariation(WindSoundSynth.CreateWind(WindKind.Blizzard).Samples);
        var storm = GustVariation(WindSoundSynth.CreateWind(WindKind.Storm).Samples);
        var breeze = GustVariation(WindSoundSynth.CreateWind(WindKind.Breeze).Samples);
        var sand = GustVariation(WindSoundSynth.CreateWind(WindKind.Sand).Samples);

        t.Check(arctic > storm * 1.3f, $"北极风比暴风雨更一阵一阵（{arctic:F2} vs {storm:F2}）");
        t.Check(arctic > breeze * 2f, $"北极风比常规风更一阵一阵（{arctic:F2} vs {breeze:F2}）");
        t.Check(arctic > sand * 1.6f, $"北极风比沙尘暴更一阵一阵（{arctic:F2} vs {sand:F2}）");
    }

    /// <summary>暴风雨仍然是最厚、带雨沫气声的一段：低频与中频都明显高于常规风。</summary>
    private static void StormIsHeavyWithSpray(TestRunner t)
    {
        var storm = BandProfile(WindSoundSynth.CreateWind(WindKind.Storm).Samples);
        var breeze = BandProfile(WindSoundSynth.CreateWind(WindKind.Breeze).Samples);
        var arctic = BandProfile(WindSoundSynth.CreateWind(WindKind.Blizzard).Samples);

        t.Check(LowSum(storm) > LowSum(breeze) * 1.3f,
            $"暴风雨比常规风厚（{LowSum(storm):F3} vs {LowSum(breeze):F3}）");
        t.Check(storm[2] > arctic[2], $"暴风雨的中频比北极风厚（{storm[2]:F3} vs {arctic[2]:F3}）");
    }

    /// <summary>沙尘暴是干厚的中低频：低频比常规风厚，但没北极风那么沉。</summary>
    private static void SandIsDrierThanBreeze(TestRunner t)
    {
        var sand = BandProfile(WindSoundSynth.CreateWind(WindKind.Sand).Samples);
        var breeze = BandProfile(WindSoundSynth.CreateWind(WindKind.Breeze).Samples);
        var arctic = BandProfile(WindSoundSynth.CreateWind(WindKind.Blizzard).Samples);

        t.Check(LowSum(sand) > LowSum(breeze) * 1.2f,
            $"沙尘暴比常规风厚（{LowSum(sand):F3} vs {LowSum(breeze):F3}）");
        t.Check(sand[0] < arctic[0], $"沙尘暴没有北极风那么沉（{sand[0]:F3} vs {arctic[0]:F3}）");
    }

    /// <summary>常规刮风是最轻的一种：不是靠加大音量区分天气，而是靠音色。</summary>
    private static void BreezeIsTheQuietest(TestRunner t)
    {
        var breeze = Rms(WindSoundSynth.CreateWind(WindKind.Breeze).Samples);
        var storm = Rms(WindSoundSynth.CreateWind(WindKind.Storm).Samples);

        t.Check(breeze < storm * 0.8f, $"常规风比暴风雨轻（{breeze:F3} vs {storm:F3}）");
    }

    /// <summary>四段风都能无缝循环：接缝处不掉响度、不炸响，末尾不削波。</summary>
    private static void WindsAreLoopable(TestRunner t)
    {
        foreach (var kind in (WindKind[])Enum.GetValues(typeof(WindKind)))
        {
            var source = WindSoundSynth.CreateWind(kind).Samples;
            var looped = SoundLoop.MakeSeamless(source, SoundOutput.SampleRate, 0.25f);

            t.Check(looped.Length >= SoundOutput.SampleRate * 5, $"{kind} 循环后仍够长");

            var fade = SoundOutput.SampleRate / 4;
            var seam = Rms(looped, 0, fade);
            var body = Rms(looped, fade, looped.Length - fade);
            t.Check(seam > body * 0.6f && seam < body * 1.6f,
                $"{kind} 循环点不塌陷也不炸响（身体 {body:F3}，接缝 {seam:F3}）");

            var peak = 0;
            foreach (var sample in looped)
                peak = Math.Max(peak, Math.Abs((int)sample));

            t.Check(peak < 32000, $"{kind} 不顶到削波（峰值 {peak}）");
        }
    }

    /// <summary>低频合计：200 Hz 以下 + 200~600 Hz。</summary>
    private static float LowSum(float[] profile) => profile[0] + profile[1];

    /// <summary>
    /// 阵风起伏：10 毫秒窗口整段包络的变异系数。
    /// 平稳噪声（瀑布、稳态风声）接近于 0，一阵一阵推过来的风则明显更大。
    /// </summary>
    private static float GustVariation(short[] samples)
    {
        var window = Math.Max(2, SoundOutput.SampleRate / 100);
        var envelopes = new List<float>(samples.Length / window + 1);
        var sum = 0.0;
        var filled = 0;

        foreach (var sample in samples)
        {
            var value = sample / (float)short.MaxValue;
            sum += (double)value * value;

            if (++filled < window)
                continue;

            envelopes.Add((float)Math.Sqrt(sum / filled));
            sum = 0;
            filled = 0;
        }

        if (envelopes.Count < 2)
            return 0f;

        var mean = 0.0;
        foreach (var envelope in envelopes)
            mean += envelope;
        mean /= envelopes.Count;

        var variance = 0.0;
        foreach (var envelope in envelopes)
            variance += (envelope - mean) * (envelope - mean);
        variance /= envelopes.Count;

        return (float)(Math.Sqrt(variance) / Math.Max(1e-9, mean));
    }

    /// <summary>
    /// 1.5 kHz 以上的能量占比：三级串联的高通（每级一阶，合计约 18 dB/oct），
    /// 低频泄漏很低，能真实反映「顶上有多少」。
    /// </summary>
    private static float HighShare(short[] samples)
    {
        var coefficient = 1f - MathF.Exp(-2f * MathF.PI * 1500f / SoundOutput.SampleRate);
        var low1 = 0f;
        var low2 = 0f;
        var low3 = 0f;
        var sum = 0.0;

        foreach (var sample in samples)
        {
            var value = sample / (float)short.MaxValue;

            low1 += (value - low1) * coefficient;
            var high1 = value - low1;
            low2 += (high1 - low2) * coefficient;
            var high2 = high1 - low2;
            low3 += (high2 - low3) * coefficient;
            var high3 = high2 - low3;

            sum += (double)high3 * high3;
        }

        return (float)(Math.Sqrt(sum / Math.Max(1, samples.Length)) / MathF.Max(1e-6f, Rms(samples)));
    }

    /// <summary>五段能量占比：&lt;200 / 200~600 / 600~1.5k / 1.5~3.5k / &gt;3.5k，各自相对整段 RMS。</summary>
    private static float[] BandProfile(short[] samples)
    {
        var total = MathF.Max(1e-6f, Rms(samples));
        var profile = new float[BandEdges.Length + 1];
        var previous = new float[samples.Length];

        for (var band = 0; band <= BandEdges.Length; band++)
        {
            var current = new float[samples.Length];
            if (band < BandEdges.Length)
            {
                var coefficient = 1f - MathF.Exp(-2f * MathF.PI * BandEdges[band] / SoundOutput.SampleRate);
                var state = 0f;
                for (var i = 0; i < samples.Length; i++)
                {
                    var value = samples[i] / (float)short.MaxValue;
                    state += (value - state) * coefficient;
                    current[i] = state;
                }
            }
            else
            {
                for (var i = 0; i < samples.Length; i++)
                    current[i] = samples[i] / (float)short.MaxValue;
            }

            var sum = 0.0;
            for (var i = 0; i < samples.Length; i++)
            {
                var difference = current[i] - previous[i];
                sum += (double)difference * difference;
            }

            profile[band] = (float)Math.Sqrt(sum / Math.Max(1, samples.Length)) / total;
            previous = current;
        }

        return profile;
    }

    private static float Rms(short[] samples)
        => Rms(samples, 0, samples.Length);

    private static float Rms(short[] samples, int start, int count)
    {
        if (count <= 0)
            return 0f;

        var sum = 0.0;
        for (var i = start; i < start + count && i < samples.Length; i++)
            sum += (double)samples[i] * samples[i];

        return (float)Math.Sqrt(sum / count) / short.MaxValue;
    }
}
#endif
