#if NEX_BETA
using System;
using Nex.Engine.Audio;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>四种天气的风，音色各自独立。</summary>
public enum WindKind
{
    /// <summary>常规刮风：中有风，气声松、阵风慢。</summary>
    Breeze,

    /// <summary>暴风雨：低沉厚实、呼啸音偏低、阵风又急又深。</summary>
    Storm,

    /// <summary>隆冬北极的风：不用任何窄带哨音，只有一大片低频气流与干冷空气，起落很慢。</summary>
    Blizzard,

    /// <summary>沙尘暴：干燥、厚中频，风里夹着打在身上的沙粒。</summary>
    Sand,
}

/// <summary>
/// 四种天气的风声，程序合成。
///
/// 原版音效包只有 `_Amb_WindPlains` / `_Amb_WindCold` 两段风声，四种天气共用，听起来一模一样。
/// 这里按各自的气象特征合成四段独立的循环风声，都用同一套「分层 + 阵风」结构，
/// 只是每层的中心频率、尖锐度、阵风快慢与颗粒感不同：
///
///   层            | 常规刮风        | 暴风雨        | 隆冬北极风          | 沙尘暴
///   --------------|----------------|---------------|---------------------|--------------
///   低频厚度      | 620 Hz 松弛     | 240 Hz 很厚   | 140 Hz + 45 Hz 闷响 | 520 Hz 厚而干
///   宽气流        | 无              | 无            | 180~600 Hz 主体 + 180~320 Hz 低 Q 空腔感 | 无
///   窄带呼啸      | 1150 Hz 温和    | 520 Hz 低沉   | 无（增益 0）        | 900 Hz 中性
///   高频气声      | 极少            | 中量（雨沫）  | 无（关闭）          | 极少（干燥）
///   顶端          | —               | —             | 末尾串三级一阶低通（460 Hz，约 18 dB/oct） | —
///   阵风周期      | 慢，7.5 秒      | 急，3.6 秒    | 6.5 秒 + 11 秒两层，深度 0.85 | 3 秒
///   沙粒颗粒      | 无              | 无            | 无                  | 有，每秒约三百颗
///
/// 北极风的频谱是照雪原实录音像（视频第 20 秒起那段）对齐的：
/// 参考 <200 Hz 占 50%、200~600 Hz 占 49%、600 Hz 以上只有 1~2%；本实现为 56% / 42% / 2%。
///
/// 采样本身不做首尾淡入淡出——它是循环声，接缝由混音层 <see cref="SoundLoop"/> 等功率交叉淡化，
/// 淡淡的首尾反而会在循环点掉音量。
/// </summary>
public static class WindSoundSynth
{
    /// <summary>合成第 <paramref name="kind"/> 种风的循环采样（8 秒上下，可直接交给混音层循环）。</summary>
    public static SoundClip CreateWind(WindKind kind)
        => new(BuildWindSamples(kind), SoundOutput.SampleRate);

    private static short[] BuildWindSamples(WindKind kind)
    {
        const int rate = SoundOutput.SampleRate;

        // 长度各不相同：同样是 8 秒左右的循环，错开之后几种天气来回切也不会听出同一个周期
        var (seconds, seed) = kind switch
        {
            WindKind.Breeze => (8.0f, 20261219),
            WindKind.Storm => (9.0f, 20261220),
            WindKind.Blizzard => (8.0f, 20261221),
            _ => (7.5f, 20261222),
        };

        // 音色差异全在这张表里：低频厚度的截止、呼啸层的中心与尖锐度、气声量、阵风的深浅与快慢
        var bodyHz = kind switch { WindKind.Breeze => 620f, WindKind.Storm => 240f, WindKind.Blizzard => 140f, _ => 520f };
        var whistleHz = kind switch { WindKind.Breeze => 1150f, WindKind.Storm => 520f, WindKind.Blizzard => 0f, _ => 900f };
        var whistleQ = kind switch { WindKind.Breeze => 3.2f, WindKind.Storm => 4.6f, WindKind.Blizzard => 2f, _ => 2.0f };
        var whistleGain = kind switch { WindKind.Breeze => 0.8f, WindKind.Storm => 1.3f, WindKind.Blizzard => 0f, _ => 1.1f };
        var hissGain = kind switch { WindKind.Breeze => 0.03f, WindKind.Storm => 0.20f, WindKind.Blizzard => 0f, _ => 0.04f };
        var rumbleGain = kind switch { WindKind.Breeze => 0.10f, WindKind.Storm => 0.55f, WindKind.Blizzard => 0.45f, _ => 0.18f };
        var gustDepth = kind switch { WindKind.Breeze => 0.45f, WindKind.Storm => 0.80f, WindKind.Blizzard => 0.85f, _ => 0.65f };
        var gustSeconds = kind switch { WindKind.Breeze => 7.5f, WindKind.Storm => 3.6f, WindKind.Blizzard => 6.5f, _ => 3.0f };
        var gritPerSecond = kind == WindKind.Sand ? 300f : 0f;

        // 目标响度（RMS）：暴风雨最猛，常规风最轻；音色靠频谱区分，不靠一味加大音量
        var targetRms = kind switch { WindKind.Breeze => 0.115f, WindKind.Storm => 0.185f, WindKind.Blizzard => 0.100f, _ => 0.170f };

        var count = (int)(rate * seconds);
        var buffer = new float[count];
        var random = new Random(seed);

        var bodyCoef = OnePole(bodyHz);
        var rumbleCoef = OnePole(kind switch { WindKind.Storm => 85f, WindKind.Blizzard => 45f, _ => 150f });
        var hissCoef = OnePole(kind == WindKind.Blizzard ? 1800f : 3200f);
        var svfDamping = 1f / Math.Clamp(whistleQ, 1f, 20f);

        // 隆冬北极的风：照雪原实录音像的频谱做——能量几乎全在 600 Hz 以下，
        // 600 Hz 以上只有百分之几。所以最后再串三级一阶低通（约 18 dB/oct）把顶上全削掉；
        // 同时不要窄带呼啸（whistleGain = 0），高频气声也关掉（hissGain = 0）。
        var isArctic = kind == WindKind.Blizzard;
        var midLowCoef = OnePole(180f);
        var midHighCoef = OnePole(600f);
        var hollowDamping = 1f / 0.7f;
        var arcticLpCoef = OnePole(460f);
        var midLow = 0f;
        var midHigh = 0f;
        var hollowLow = 0f;
        var hollowBand = 0f;
        var drift = 0f;
        var lp1 = 0f;
        var lp2 = 0f;
        var lp3 = 0f;

        var body = 0f;
        var rumble = 0f;
        var hissLow = 0f;
        var svfLow = 0f;
        var svfBand = 0f;
        var gust = 0.7f;
        var grit = 0f;

        for (var i = 0; i < count; i++)
        {
            var white = (float)(random.NextDouble() * 2.0 - 1.0);

            // 阵风：慢速随机游走叠一层正弦。风忽大忽小、起落平滑，不会出现音量台阶
            gust += (float)(random.NextDouble() * 2.0 - 1.0) * 0.0007f;
            gust = Math.Clamp(gust, 0.05f, 1f);
            var lfo = 0.5f + 0.5f * MathF.Sin(i / (float)rate / gustSeconds * MathF.PI * 2f);
            var swing = 0.5f * gust + 0.5f * lfo;

            // 北极风再叠一层更慢的呼吸，两个周期错开，听不出循环节拍
            if (isArctic)
            {
                var second = 0.5f + 0.5f * MathF.Sin(i / (float)rate / (gustSeconds * 1.7f) * MathF.PI * 2f + 1.3f);
                swing = 0.6f * swing + 0.4f * second;
            }

            var envelope = 1f - gustDepth + gustDepth * swing;

            // 厚度层：一阶低通。北极风切得最低，只有一大片空气在动
            body += (white - body) * bodyCoef;

            // 更低的一层闷响：北极风给得最足，是那种把胸口压住的低频
            rumble += (white - rumble) * rumbleCoef;

            // 气声层：高通后的细碎噪声。北极风切在 1.2 kHz、量很少，只在阵风峰头才明显，
            // 所以不会变成一条一直响的沙沙水声
            hissLow += (white - hissLow) * hissCoef;

            // 呼啸层：状态变量带通，中心频率随阵风上下漂移；北极风这一层增益为 0，即完全不用
            var cut = MathF.Min(whistleHz * (0.72f + 0.5f * swing), rate / 8f);
            var f = 2f * MathF.Sin(MathF.PI * cut / rate);
            svfLow += f * svfBand;
            svfBand += f * (white - svfLow - svfDamping * svfBand);
            if (svfBand > 4f || svfBand < -4f)
            {
                svfLow = 0f;
                svfBand = 0f;
            }

            // 北极风的两层宽气流：
            //   150~500 Hz 一整段，是风的主体；再叠一段极低 Q 的空腔共鸣（Q≈0.8），
            //   它宽到没有音高，只给一点「空旷、透冷」的腔体感，不会变成哨音
            var midBand = 0f;
            var hollow = 0f;
            if (isArctic)
            {
                midLow += (white - midLow) * midLowCoef;
                midHigh += (white - midHigh) * midHighCoef;
                midBand = (midHigh - midLow) * 2.0f;

                var hollowCut = MathF.Min(180f + 140f * swing, rate / 8f);
                var f3 = 2f * MathF.Sin(MathF.PI * hollowCut / rate);
                hollowLow += f3 * hollowBand;
                hollowBand += f3 * (white - hollowLow - hollowDamping * hollowBand);
                if (hollowBand > 4f || hollowBand < -4f)
                {
                    hollowLow = 0f;
                    hollowBand = 0f;
                }

                hollow = hollowBand * 0.5f;

                // 很慢的漂移，让干冷空气的沙沙底子时厚时薄
                drift += (float)(random.NextDouble() * 2.0 - 1.0) * 0.00018f;
                drift = Math.Clamp(drift, -1f, 1f);
            }

            // 沙粒：稀疏的短促颗粒，一颗颗抽在脸上，颗粒用风的低频噪声染色，所以是干砂而不是冰粒
            if (gritPerSecond > 0f)
            {
                if (random.NextDouble() < gritPerSecond / rate)
                    grit = 0.6f + (float)random.NextDouble() * 0.4f;

                grit *= 0.996f;
            }

            // 北极风的高频只跟阵风峰头走（swing²），风一大才有那层冷冽的沙沙，风一落就干净
            var airGain = isArctic
                ? hissGain * (0.12f + 0.88f * swing * swing) * (0.7f + 0.5f * drift)
                : hissGain;

            var value = body * 1.0f
                        + rumble * rumbleGain
                        + svfBand * whistleGain
                        + (white - hissLow) * airGain
                        + midBand
                        + hollow
                        + grit * (body * 2.6f + (white - hissLow) * 0.5f);

            // 北极风最后串三级一阶低通（约 520 Hz、18 dB/oct）：照雪原录音把 600 Hz 以上全部压掉，
            // 剩下的就是那种闷而厚、没有水声的风
            if (isArctic)
            {
                lp1 += (value - lp1) * arcticLpCoef;
                lp2 += (lp1 - lp2) * arcticLpCoef;
                lp3 += (lp2 - lp3) * arcticLpCoef;
                value = lp3;
            }

            buffer[i] = value * envelope;
        }

        return Normalize(buffer, targetRms);
    }

    /// <summary>一阶低通的系数（直接给采样率下的截止频率）。</summary>
    private static float OnePole(float hertz)
        => 1f - MathF.Exp(-2f * MathF.PI * MathF.Min(hertz, SoundOutput.SampleRate / 3f) / SoundOutput.SampleRate);

    /// <summary>
    /// 按目标响度归一化：各层滤波器的增益随参数浮动很大，这里统一把 RMS 拉到目标值，
    /// 只留音色差异。峰值再压进满刻度的 95%，避免个别阵风顶到削波。
    /// </summary>
    private static short[] Normalize(float[] buffer, float targetRms)
    {
        var sum = 0.0;
        for (var i = 0; i < buffer.Length; i++)
            sum += (double)buffer[i] * buffer[i];

        var rms = (float)Math.Sqrt(sum / Math.Max(1, buffer.Length));
        var scale = rms > 1e-6f ? targetRms / rms : 1f;

        var result = new short[Math.Max(1, buffer.Length)];
        for (var i = 0; i < buffer.Length; i++)
        {
            var value = Math.Clamp(buffer[i] * scale, -0.95f, 0.95f);
            result[i] = (short)(value * short.MaxValue);
        }

        return result;
    }
}
#endif
