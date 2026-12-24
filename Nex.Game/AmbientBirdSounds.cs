#if NEX_BETA
using System;
using System.IO;
using Nex.Engine.Audio;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 天气里的鸟叫：极热沙漠的秃鹫、雾霾里的布谷鸟、刮风与沙尘暴里的乌鸦。
/// 声音是真实录音，编译时以嵌入资源的形式打进 Nex.Game.dll（Assets/Birds/*.wav，
/// 22050 Hz 单声道 16 位 PCM），运行期直接从程序集里读出来播放；
/// 万一资源缺失或格式不认识，退回下面那套程序合成，保证任何时候都有声音。
/// 每种各三个变体，随机播放时不至于听出重复。
///
/// 录音来源与授权：
///   · cuckoo_0 / cuckoo_1：Xeno-canto XC552150（CC BY-SA 4.0）
///   · cuckoo_2：SoundDino 免费音效 cuckoo-cuckoo（sounddino.com，免费使用）
///   · vulture_0：Xeno-canto XC423932（CC BY-NC-SA 4.0）
///   · vulture_1 / vulture_2：SoundDino 免费音效 vulture bird（sounddino.com，免费使用）
///   · crow_0 / crow_1：Xeno-canto XC533768（CC BY-SA 4.0）
///   · crow_2：Xeno-canto Carrion Crow call, Bosjes van Poot（CC BY-SA 3.0）
/// 素材已裁剪到两三秒，做了带通、降噪与首尾淡入淡出，峰值对齐到约 -3 dBFS，听感更清楚。
/// </summary>
public static class AmbientBirdSounds
{
    /// <summary>每种鸟叫的变体数量。</summary>
    public const int VariantCount = 3;

    /// <summary>第 variant 号秃鹫叫声（0~2），返回可直接混音的采样。</summary>
    public static SoundClip CreateVulture(int variant)
        => LoadRecording("vulture", variant)
           ?? new SoundClip(BuildVultureSamples(variant), SoundOutput.SampleRate);

    /// <summary>第 variant 号布谷鸟叫声（0~2），返回可直接混音的采样。</summary>
    public static SoundClip CreateCuckoo(int variant)
        => LoadRecording("cuckoo", variant)
           ?? new SoundClip(BuildCuckooSamples(variant), SoundOutput.SampleRate);

    /// <summary>第 variant 号乌鸦叫声（0~2），返回可直接混音的采样。</summary>
    public static SoundClip CreateCrow(int variant)
        => LoadRecording("crow", variant)
           ?? new SoundClip(BuildCrowSamples(variant), SoundOutput.SampleRate);

    /// <summary>
    /// 从程序集里取出 Assets/Birds/{kind}_{variant}.wav 并解析成采样。
    /// 资源清单名带命名空间前缀（Nex.App.Assets.Birds.*），这里按结尾匹配，
    /// 找不到资源或内容不是能识别的 WAV 时返回 null，交给调用方退回合成。
    /// </summary>
    private static SoundClip? LoadRecording(string kind, int variant)
    {
        variant = Math.Abs(variant) % VariantCount;
        var suffix = $"Birds.{kind}_{variant}.wav";

        var assembly = typeof(AmbientBirdSounds).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                continue;

            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null)
                continue;

            var samples = ReadWave(stream);
            if (samples is { Length: > 0 })
                return new SoundClip(samples, SoundOutput.SampleRate);
        }

        return null;
    }

    /// <summary>
    /// 解析最小的 RIFF/WAVE：只认 16 位 PCM。
    /// 多声道平均成单声道；采样率与引擎不同时按线性插值重采样
    /// （素材只有两三秒，这点音质损失可以忽略，不值得为它引入重采样器）。
    /// </summary>
    private static short[]? ReadWave(Stream stream)
    {
        using var reader = new BinaryReader(stream);
        if (stream.Length < 44)
            return null;

        if (new string(reader.ReadChars(4)) != "RIFF")
            return null;

        reader.ReadInt32();
        if (new string(reader.ReadChars(4)) != "WAVE")
            return null;

        var channels = 0;
        var sampleRate = 0;
        var bits = 0;
        var data = Array.Empty<byte>();

        while (stream.Position + 8 <= stream.Length)
        {
            var id = new string(reader.ReadChars(4));
            var size = reader.ReadInt32();

            // 块长度不可信时按剩余字节数截断，避免越界或死循环
            if (size < 0 || stream.Position + size > stream.Length)
                size = (int)(stream.Length - stream.Position);

            if (id == "fmt ")
            {
                reader.ReadInt16();             // 压缩格式，PCM 是 1
                channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadInt32();             // 每秒字节数
                reader.ReadInt16();             // 块对齐
                bits = reader.ReadInt16();
                if (size > 16)
                    stream.Seek(size - 16, SeekOrigin.Current);
            }
            else if (id == "data")
            {
                // 嵌入录音已经是混音器需要的单声道小端 PCM，直接填最终缓冲。
                // 只对末尾完整采样块走快速路径，保留多块、混音和重采样的原有处理。
                if (channels == 1 && sampleRate == SoundOutput.SampleRate && bits == 16 &&
                    BitConverter.IsLittleEndian && size >= 2 && size % 2 == 0 && stream.Position + size == stream.Length)
                {
                    var pcm = new short[size / 2];
                    stream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan()));
                    return pcm;
                }
                data = reader.ReadBytes(size);
            }
            else
            {
                stream.Seek(size, SeekOrigin.Current);
            }

            // 奇数长度的块后面有一个补齐字节
            if (size % 2 != 0 && stream.Position < stream.Length)
                stream.Seek(1, SeekOrigin.Current);
        }

        if (channels <= 0 || sampleRate <= 0 || bits != 16 || data.Length < 2)
            return null;

        var frames = data.Length / (2 * channels);
        if (frames <= 0)
            return null;

        var mono = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            var sum = 0;
            for (var c = 0; c < channels; c++)
                sum += BitConverter.ToInt16(data, (i * channels + c) * 2);

            mono[i] = sum / (float)channels / short.MaxValue;
        }

        var targetLength = sampleRate == SoundOutput.SampleRate
            ? frames
            : (int)((long)frames * SoundOutput.SampleRate / sampleRate);

        if (targetLength <= 0)
            return null;

        var samples = new short[targetLength];
        if (sampleRate == SoundOutput.SampleRate)
        {
            for (var i = 0; i < frames; i++)
                samples[i] = (short)Math.Clamp(mono[i] * short.MaxValue, short.MinValue, short.MaxValue);

            return samples;
        }

        var ratio = sampleRate / (double)SoundOutput.SampleRate;
        for (var i = 0; i < targetLength; i++)
        {
            var position = i * ratio;
            var index = (int)position;
            var fraction = (float)(position - index);
            var a = mono[Math.Min(index, frames - 1)];
            var b = mono[Math.Min(index + 1, frames - 1)];

            samples[i] = (short)Math.Clamp((a + (b - a) * fraction) * short.MaxValue,
                short.MinValue, short.MaxValue);
        }

        return samples;
    }

    /// <summary>
    /// 合成秃鹫（录音缺失时的兜底）：两到三声嘶哑的下滑叫，锯齿波打底接近鸟类鸣管的弛豫振荡，
    /// 叠上气声模拟嘶哑的砂纸感；每个音节快速起音、尾巴收干，音节之间留出空白。
    /// variant 0 低沉盘旋、1 尖利、2 三声连叫且最长。
    /// </summary>
    private static short[] BuildVultureSamples(int variant)
    {
        variant = Math.Abs(variant) % VariantCount;

        var seconds = variant switch { 0 => 1.5f, 1 => 1.75f, _ => 2.2f };
        var count = (int)(SoundOutput.SampleRate * seconds);
        var buffer = new float[count];
        var random = new Random(20261218 + variant * 613);

        var basePitch = variant switch { 0 => 455f, 1 => 590f, _ => 405f };
        var syllables = variant == 2 ? 3 : 2;
        var syllableSeconds = variant == 2 ? 0.42f : 0.55f;
        var syllableSpacing = variant == 2 ? 0.64f : 0.77f;

        for (var s = 0; s < syllables; s++)
        {
            var start = (int)(SoundOutput.SampleRate * (0.12f + s * syllableSpacing));
            var length = (int)(SoundOutput.SampleRate * syllableSeconds);
            var phase = 0f;
            var rasp = 0f;

            for (var i = 0; i < length && start + i < count; i++)
            {
                var t = i / (float)length;

                // 快速起音、慢慢收尾，像鸟类短促的叫声而不是连续的音调
                var envelope = t < 0.1f ? t / 0.1f : MathF.Pow(1f - (t - 0.1f) / 0.9f, 1.7f);

                // 尾音下滑 + 轻微颤音，避免听起来像合成器的长音
                var vibrato = 1f + 0.05f * MathF.Sin(t * length / (float)SoundOutput.SampleRate
                    * MathF.Tau * 6.5f);
                var frequency = basePitch * (1.25f - 0.45f * t) * vibrato;

                phase += frequency / SoundOutput.SampleRate;
                phase -= MathF.Floor(phase);

                // 锯齿波 + 两三个谐波：粗粝但仍有明确的音高
                var tone = 2f * phase - 1f;
                tone = tone * 0.6f
                    + MathF.Sin(phase * MathF.Tau * 2f) * 0.25f
                    + MathF.Sin(phase * MathF.Tau * 3f) * 0.15f;

                // 随音高起伏的气声，做出秃鹫特有的沙哑
                var white = (float)(random.NextDouble() * 2.0 - 1.0);
                rasp += (white - rasp) * 0.3f;
                var raspGain = 0.25f + 0.2f * MathF.Abs(tone);

                buffer[start + i] += (tone * 0.55f + rasp * raspGain) * envelope;
            }
        }

        return Finish(buffer, 0.6f);
    }

    /// <summary>
    /// 合成布谷鸟（录音缺失时的兜底）：两声圆润的下行口哨（高的「布谷」+ 低的「谷」），
    /// 正弦波为主、掺一点二次谐波与气声，尾音微微下滑；
    /// variant 0 常规、1 音更高节奏更慢、2 带一记远处的回声。
    /// </summary>
    private static short[] BuildCuckooSamples(int variant)
    {
        variant = Math.Abs(variant) % VariantCount;

        var (highPitch, lowPitch) = variant switch
        {
            0 => (690f, 545f),
            1 => (765f, 610f),
            _ => (640f, 505f),
        };

        var noteSeconds = variant == 1 ? 0.34f : 0.3f;
        var seconds = variant switch { 0 => 1.45f, 1 => 1.62f, _ => 2.4f };
        var count = (int)(SoundOutput.SampleRate * seconds);
        var buffer = new float[count];
        var random = new Random(20261219 + variant * 733);

        void AddNote(float startTime, float pitch, float duration, float gain)
        {
            var start = (int)(SoundOutput.SampleRate * startTime);
            var length = (int)(SoundOutput.SampleRate * duration);
            var phase = 0f;
            var breath = 0f;

            for (var i = 0; i < length && start + i < count; i++)
            {
                var t = i / (float)length;

                // 口哨：起音很软，尾巴按幂次收掉
                var envelope = t < 0.06f ? t / 0.06f : MathF.Pow(1f - (t - 0.06f) / 0.94f, 1.3f);

                // 尾音略下滑，是布谷鸟叫最典型的地方
                var frequency = pitch * (1.02f - 0.08f * t);
                phase += frequency / SoundOutput.SampleRate;
                phase -= MathF.Floor(phase);

                var tone = MathF.Sin(phase * MathF.Tau) + 0.12f * MathF.Sin(phase * MathF.Tau * 2f);

                var white = (float)(random.NextDouble() * 2.0 - 1.0);
                breath += (white - breath) * 0.12f;

                buffer[start + i] += (tone * 0.75f + breath * 0.12f) * envelope * gain;
            }
        }

        // 一问一答：前一声短而高，后一声长而低
        AddNote(0.06f, highPitch, noteSeconds, 1f);
        AddNote(0.06f + noteSeconds + 0.08f, lowPitch, noteSeconds * 1.8f, 0.85f);

        // 第三个变体：隔一秒从远处再应一声，明显更轻，像山谷里的回音
        if (variant == 2)
        {
            AddNote(1.15f, highPitch, noteSeconds, 0.4f);
            AddNote(1.15f + noteSeconds + 0.08f, lowPitch, noteSeconds * 1.8f, 0.32f);
        }

        return Finish(buffer, 0.42f);
    }

    /// <summary>
    /// 合成乌鸦（录音缺失时的兜底）：两到三声干硬的「嘎——」，比秃鹫低、比布谷鸟粗。
    /// 锯齿波打底再叠气声，起音带一点爆发的沙哑，尾音略下滑；variant 1 三声连叫、2 最哑。
    /// </summary>
    private static short[] BuildCrowSamples(int variant)
    {
        variant = Math.Abs(variant) % VariantCount;

        var basePitch = variant switch { 0 => 470f, 1 => 530f, _ => 420f };
        var caws = variant == 1 ? 3 : 2;
        var cawSeconds = variant == 1 ? 0.26f : 0.32f;
        var spacing = variant == 1 ? 0.4f : 0.52f;
        var seconds = 0.14f + (caws - 1) * spacing + cawSeconds + 0.45f;
        var count = (int)(SoundOutput.SampleRate * seconds);
        var buffer = new float[count];
        var random = new Random(20261220 + variant * 911);

        for (var c = 0; c < caws; c++)
        {
            var start = (int)(SoundOutput.SampleRate * (0.14f + c * spacing));
            var length = (int)(SoundOutput.SampleRate * cawSeconds);
            var phase = 0f;
            var rasp = 0f;

            for (var i = 0; i < length && start + i < count; i++)
            {
                var t = i / (float)length;

                // 起音很冲、收尾拖一点，是乌鸦「嘎」的典型包络
                var envelope = t < 0.08f ? t / 0.08f : MathF.Pow(1f - (t - 0.08f) / 0.92f, 1.5f);

                // 尾音下滑，同时带一点抖，避免听着像定频方波
                var wobble = 1f + 0.03f * MathF.Sin(t * length / (float)SoundOutput.SampleRate
                    * MathF.Tau * 9f);
                var frequency = basePitch * (1.08f - 0.18f * t) * wobble;

                phase += frequency / SoundOutput.SampleRate;
                phase -= MathF.Floor(phase);

                // 奇偶谐波都给一点，声音偏“劈”，不像口哨那样圆
                var tone = (2f * phase - 1f) * 0.5f
                    + MathF.Sin(phase * MathF.Tau * 2f) * 0.3f
                    + MathF.Sin(phase * MathF.Tau * 3f) * 0.18f;

                var white = (float)(random.NextDouble() * 2.0 - 1.0);
                rasp += (white - rasp) * 0.45f;

                buffer[start + i] += (tone * 0.7f + rasp * 0.3f) * envelope;
            }
        }

        return Finish(buffer, 0.55f);
    }

    /// <summary>把浮点波形归一化到目标峰值、首尾淡入淡出，转成 16 位单声道采样。</summary>
    private static short[] Finish(float[] buffer, float peak)
    {
        var max = 0f;
        for (var i = 0; i < buffer.Length; i++)
            max = MathF.Max(max, MathF.Abs(buffer[i]));

        var scale = max > 1e-5f ? peak / max : 0f;
        var fadeLength = MathF.Max(1f, SoundOutput.SampleRate * 0.015f);
        var samples = new short[buffer.Length];

        for (var i = 0; i < buffer.Length; i++)
        {
            var fade = MathF.Min(1f, MathF.Min(i / fadeLength, (buffer.Length - 1 - i) / fadeLength));
            samples[i] = (short)Math.Clamp(buffer[i] * scale * fade * short.MaxValue,
                short.MinValue, short.MaxValue);
        }

        return samples;
    }
}
#endif
