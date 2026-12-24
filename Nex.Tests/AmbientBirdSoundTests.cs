#if NEX_BETA
using System;
using Nex.App;

namespace Nex.Tests;

/// <summary>
/// 天气鸟叫的素材：秃鹫与布谷鸟各三个变体，采样非空、响度合理、首尾淡出，
/// 且三个变体的时长互不相同，随机播放时听得出来是三种叫法。
/// </summary>
internal static class AmbientBirdSoundTests
{
    public static void Run(TestRunner t)
    {
        t.Equal(3, AmbientBirdSounds.VariantCount, "每种鸟叫三个变体");

        // 九个录音文件必须真的打进程序集：少了任何一个，运行期会悄悄退回合成，
        // 听感立刻穿帮，所以在打包这一层就卡住
        var resources = typeof(AmbientBirdSounds).Assembly.GetManifestResourceNames();
        for (var variant = 0; variant < AmbientBirdSounds.VariantCount; variant++)
        {
            t.Check(HasResource(resources, $"Birds.cuckoo_{variant}.wav"), $"布谷鸟变体 {variant} 的录音已嵌入");
            t.Check(HasResource(resources, $"Birds.vulture_{variant}.wav"), $"秃鹫变体 {variant} 的录音已嵌入");
            t.Check(HasResource(resources, $"Birds.crow_{variant}.wav"), $"乌鸦变体 {variant} 的录音已嵌入");
        }

        var vultureLengths = new int[AmbientBirdSounds.VariantCount];
        for (var variant = 0; variant < AmbientBirdSounds.VariantCount; variant++)
        {
            var clip = AmbientBirdSounds.CreateVulture(variant);
            vultureLengths[variant] = clip.Samples.Length;

            CheckClip(t, clip.Samples, $"秃鹫变体 {variant}", 1.2f, 0.3f);
        }

        t.Check(vultureLengths[0] != vultureLengths[1]
            && vultureLengths[1] != vultureLengths[2]
            && vultureLengths[0] != vultureLengths[2], "秃鹫三个变体时长各不相同");

        var cuckooLengths = new int[AmbientBirdSounds.VariantCount];
        for (var variant = 0; variant < AmbientBirdSounds.VariantCount; variant++)
        {
            var clip = AmbientBirdSounds.CreateCuckoo(variant);
            cuckooLengths[variant] = clip.Samples.Length;

            CheckClip(t, clip.Samples, $"布谷鸟变体 {variant}", 1.2f, 0.2f);
        }

        t.Check(cuckooLengths[0] != cuckooLengths[1]
            && cuckooLengths[1] != cuckooLengths[2]
            && cuckooLengths[0] != cuckooLengths[2], "布谷鸟三个变体时长各不相同");

        var crowLengths = new int[AmbientBirdSounds.VariantCount];
        for (var variant = 0; variant < AmbientBirdSounds.VariantCount; variant++)
        {
            var clip = AmbientBirdSounds.CreateCrow(variant);
            crowLengths[variant] = clip.Samples.Length;

            CheckClip(t, clip.Samples, $"乌鸦变体 {variant}", 1.2f, 0.3f);
        }

        t.Check(crowLengths[0] != crowLengths[1]
            && crowLengths[1] != crowLengths[2]
            && crowLengths[0] != crowLengths[2], "乌鸦三个变体时长各不相同");

        // 三种鸟叫都用真实录音并对齐到约 -3 dBFS 的峰值，放进风声里也听得清楚
        t.Check(Peak(AmbientBirdSounds.CreateVulture(0).Samples) > 0.55f
            && Peak(AmbientBirdSounds.CreateCuckoo(0).Samples) > 0.55f
            && Peak(AmbientBirdSounds.CreateCrow(0).Samples) > 0.55f, "三种鸟叫都足够响");

        // 同一变体重复取到的波形必须一致，避免每次播放都重新随机出不同声音
        var first = AmbientBirdSounds.CreateCuckoo(1).Samples;
        var second = AmbientBirdSounds.CreateCuckoo(1).Samples;
        var identical = first.Length == second.Length;
        for (var i = 0; identical && i < first.Length; i++)
            identical = first[i] == second[i];

        t.Check(identical, "同一变体每次取到的波形一致");
    }

    /// <summary>采样长度、峰值、非静音与首尾淡出。</summary>
    private static void CheckClip(TestRunner t, short[] samples, string label, float minSeconds,
        float minPeak)
    {
        t.Check(samples.Length > 22050 * minSeconds, $"{label} 时长足够");

        var peak = Peak(samples);
        t.Check(peak >= minPeak && peak <= 1f, $"{label} 峰值在合理范围");

        var energy = 0.0;
        for (var i = 0; i < samples.Length; i++)
            energy += Math.Abs(samples[i]);

        t.Check(energy / samples.Length > 100.0, $"{label} 不是静音");

        t.Check(Math.Abs(samples[0]) < 200 && Math.Abs(samples[^1]) < 200, $"{label} 首尾淡出");
    }

    private static bool HasResource(string[] names, string suffix)
    {
        foreach (var name in names)
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static float Peak(short[] samples)
    {
        var peak = 0;
        for (var i = 0; i < samples.Length; i++)
            peak = Math.Max(peak, Math.Abs((int)samples[i]));

        return peak / (float)short.MaxValue;
    }
}
#endif
