using System;
using Nex.Engine.Formats;

namespace Nex.Tests;

/// <summary>
/// VPL 明暗表：β 版对最亮几档做了收束，压掉成片的死白、让亮部仍有层次；
/// 暗部必须原样保留，整体亮度必须保持单调。
/// </summary>
internal static class VplShadeTests
{
    public static void Run(TestRunner t)
    {
#if NEX_BETA
        HighlightsKeepGradient(t);
#endif
    }

#if NEX_BETA
    private static void HighlightsKeepGradient(TestRunner t)
    {
        var vpl = SyntheticVpl();
        var previousTune = Environment.GetEnvironmentVariable("RA2_VPL_TUNE");
        var previousCap = Environment.GetEnvironmentVariable("RA2_VPL_CAP");

        try
        {
            Environment.SetEnvironmentVariable("RA2_VPL_TUNE", "0");
            var raw = vpl.ShadeTable(32, null);

            Environment.SetEnvironmentVariable("RA2_VPL_TUNE", "1");
            Environment.SetEnvironmentVariable("RA2_VPL_CAP", "0.85");
            var tuned = vpl.ShadeTable(32, null);

            const int color = 100;
            t.Equal((byte)255, raw[color * 32 + 31].R, "原版最亮档直接落到纯白");
            t.Equal((byte)255, raw[color * 32 + 25].R, "原版高档位挤在同一格白色上");

            t.Check(tuned[color * 32 + 31].R is > 200 and < 240, "收束后最亮档从纯白降到亮灰");
            t.Check(tuned[color * 32 + 25].R < tuned[color * 32 + 31].R, "亮部重新有明暗层次");

            t.Equal(raw[color * 32].R, tuned[color * 32].R, "暗部档位保持原样");

            var monotonic = true;
            for (var level = 1; level < 32; level++)
            {
                if (tuned[color * 32 + level].R < tuned[color * 32 + level - 1].R)
                    monotonic = false;
            }

            t.Check(monotonic, "收束后档位仍然逐档变亮，不会倒挂");
        }
        finally
        {
            Environment.SetEnvironmentVariable("RA2_VPL_TUNE", previousTune);
            Environment.SetEnvironmentVariable("RA2_VPL_CAP", previousCap);
        }
    }

    /// <summary>
    /// 造一份最小 VPL：颜色 100 是一条「0~19 档逐渐变亮、20~31 档全挤到纯白」的典型色阶，
    /// 正好复现原版浅色涂装过曝的样子。
    /// </summary>
    private static VplFile SyntheticVpl()
    {
        const int levels = 32;
        var data = new byte[16 + 256 * 3 + levels * 256];

        BitConverter.GetBytes(16).CopyTo(data, 0);
        BitConverter.GetBytes(31).CopyTo(data, 4);
        BitConverter.GetBytes(levels).CopyTo(data, 8);
        data[12] = 0xCD;
        data[13] = 0xCD;
        data[14] = 0xCD;
        data[15] = 0xCD;

        // 基色：下标即灰度值
        for (var i = 0; i < 256; i++)
        {
            var offset = 16 + i * 3;
            data[offset] = (byte)i;
            data[offset + 1] = (byte)i;
            data[offset + 2] = (byte)i;
        }

        // 明暗表：先全部映射回自身，再给颜色 100 铺一条会提前饱和的色阶
        var shadeOffset = 16 + 256 * 3;
        for (var level = 0; level < levels; level++)
        {
            for (var index = 0; index < 256; index++)
                data[shadeOffset + level * 256 + index] = (byte)index;

            data[shadeOffset + level * 256 + 100] = (byte)(level < 20 ? 200 + level : 255);
        }

        return VplFile.Parse(data);
    }
#endif
}
