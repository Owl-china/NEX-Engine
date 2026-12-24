using System;
using System.Collections.Generic;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>
/// 体素调色板（.vpl）：体素模型专用的调色板，与 .pal 的区别在于它自带明暗表。
///
/// 文件结构（按本项目实测的 voxels.vpl 归纳）：
/// 头部 16 字节：阵营色起点 16 / 阵营色终点 31 / 明暗档数 32 / 固定标记 CDCDCDCD；
/// 接着 256 项 × 3 字节的基色（8 位 RGB）；
/// 最后是「档数 × 256」字节的索引表，每张表把 256 个颜色索引映射到该亮度档位下的调色板索引。
/// 表按「最暗 → 最亮」排列（实测：索引 16 的浅红在表 0 上落到更暗的 23、在表 31 上回到 16）。
///
/// 这样明暗就不是靠 RGB 乘亮度系数，也不是自己切分色带去猜，而是原版编好的现成色阶，
/// 因此色相、饱和度在任何档位都保持原样，不会出现发灰或跳到别的色带。
/// </summary>
public sealed class VplFile
{
    private const int HeaderSize = 16;
    private const int PaletteBytes = 256 * 3;

    private readonly (byte R, byte G, byte B)[] _colors;
    private readonly byte[] _shadeIndices;

    private VplFile((byte R, byte G, byte B)[] colors, byte[] shadeIndices, int levels, int houseStart, int houseEnd)
    {
        _colors = colors;
        _shadeIndices = shadeIndices;
        Levels = levels;
        HouseStart = houseStart;
        HouseEnd = houseEnd;
    }

    /// <summary>明暗档数（本文件为 32，档 0 最暗、最后一档最亮）。</summary>
    public int Levels { get; }

    /// <summary>阵营色索引区间的起点。</summary>
    public int HouseStart { get; }

    /// <summary>阵营色索引区间的终点（含）。</summary>
    public int HouseEnd { get; }

    /// <summary>取基色表中的 RGB（不含明暗处理）。</summary>
    public (byte R, byte G, byte B) GetColor(int index)
        => _colors[index & 0xFF];

    /// <summary>
    /// 生成「颜色索引 + 亮度档位 → 颜色」的查表，布局与 <see cref="Palette.ShadeTable"/> 一致，
    /// 方便体素烘焙直接替换数据来源。
    /// </summary>
    /// <param name="levels">需要的档数，会按比例映射到 VPL 自带的档位。</param>
    /// <param name="housePalette">阵营色来源：其阵营色区间内的颜色会覆盖 VPL 基色，用于玩家/敌方重新上色。</param>
    public (byte R, byte G, byte B)[] ShadeTable(int levels, Palette? housePalette)
    {
        if (levels < 2)
            levels = 2;

        var table = new (byte R, byte G, byte B)[256 * levels];

#if NEX_BETA
        // 高光收束：原版最后几档对浅色涂装来说全是同一格近白色，整块装甲糊成一片死白，
        // 顶面、侧面、背光面之间的明暗全被吃掉。这里把档位落点压进每色可用色阶的前若干比例，
        // 最亮处降到亮灰而不是纯白；再用 gamma 把中间调拉开，装甲重新有凹凸层次。
        // 两个参数都可用环境变量在启动时覆盖，方便反复试：
        //   RA2_VPL_CAP=n     最亮能用到色阶的百分比，默认 0.85，1 等于不压
        //   RA2_VPL_GAMMA=n   中间调 gamma，默认 1，大于 1 中低档更暗、层次更强
        //   RA2_VPL_TUNE=0    关掉高光收束，回到原版直接取档（用于对比）
        var highlightCap = EnvFloat("RA2_VPL_CAP", 0.85f, 0.2f, 1f);
        var shadeGamma = EnvFloat("RA2_VPL_GAMMA", 1f, 0.3f, 3f);
        var shadeTuning = EnvFloat("RA2_VPL_TUNE", 1f, 0f, 1f) > 0.5f;
#else
        var highlightCap = 1f;
        var shadeGamma = 1f;
        var shadeTuning = false;
#endif

        // 请求的档数与文件自带档数一致时，直接按原版档位逐张取表：
        // 原版着色公式算出的档位就是 .vpl 的下标，任何重映射都会偏离原样
        var exact = levels == Levels;

        for (var index = 0; index < 256; index++)
        {
            // 每种颜色的可用档位并不都是满 32 档：越亮的颜色越早被夹到同一格，
            // 照满档线性取档会让中段直接跳到最亮，整个车体一片死白。
            // 这里先量出该颜色真正还有变化的最后一档，再按比例落档，亮部因此保留层次。
            var usableEnd = Levels - 1;
            if (!exact || shadeTuning)
            {
                var brightest = _shadeIndices[(Levels - 1) * 256 + index];
                for (var k = 1; k < Levels; k++)
                {
                    if (_shadeIndices[k * 256 + index] == brightest)
                    {
                        usableEnd = k;
                        break;
                    }
                }

                if (usableEnd < 1)
                    usableEnd = 1;
            }

            for (var level = 0; level < levels; level++)
            {
                int sourceLevel;
                if (shadeTuning)
                {
                    var normalized = levels > 1 ? level / (float)(levels - 1) : 1f;
                    sourceLevel = (int)MathF.Round(MathF.Pow(normalized, shadeGamma) * usableEnd * highlightCap);
                    if (sourceLevel > Levels - 1)
                        sourceLevel = Levels - 1;
                }
                else
                {
                    sourceLevel = exact ? level : level * usableEnd / (levels - 1);
                }

                var shaded = _shadeIndices[sourceLevel * 256 + index];

                table[index * levels + level] = housePalette is not null && shaded >= HouseStart && shaded <= HouseEnd
                    ? housePalette.GetColor(shaded)
                    : _colors[shaded];
            }
        }

        return table;
    }

    public static VplFile LoadFile(string path)
    {
        return Parse(File.ReadAllBytes(path));
    }

    public static VplFile Parse(byte[] data)
    {
        if (data.Length < HeaderSize + PaletteBytes)
            throw new InvalidDataException("VPL 数据不足：缺少基色调色板");

        // 头部的三个字段与实测文件内容吻合：阵营色 16~31、明暗 32 档；末 4 字节是固定标记
        var houseStart = BitConverter.ToInt32(data, 0);
        var houseEnd = BitConverter.ToInt32(data, 4);
        var levels = BitConverter.ToInt32(data, 8);
        if (levels < 2 || levels > 256 || houseStart < 0 || houseEnd <= houseStart || houseEnd >= 256)
            throw new InvalidDataException($"VPL 头无效：阵营色 {houseStart}~{houseEnd}，{levels} 档");

        var colors = new (byte R, byte G, byte B)[256];
        for (var i = 0; i < 256; i++)
        {
            var offset = HeaderSize + i * 3;
            colors[i] = (data[offset], data[offset + 1], data[offset + 2]);
        }

        var shadeBytes = data.Length - HeaderSize - PaletteBytes;
        if (shadeBytes != levels * 256)
            throw new InvalidDataException($"VPL 明暗表长度异常：{shadeBytes} 字节，期望 {levels * 256}");

        var shadeIndices = new byte[shadeBytes];
        Array.Copy(data, HeaderSize + PaletteBytes, shadeIndices, 0, shadeBytes);

        return new VplFile(colors, shadeIndices, levels, houseStart, houseEnd);
    }

#if NEX_BETA
    /// <summary>读取环境变量里的浮点参数，缺失或非法时用默认值，并夹在给定范围内。</summary>
    private static float EnvFloat(string name, float fallback, float min, float max)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw)
            || !float.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
            return fallback;

        return Math.Clamp(value, min, max);
    }
#endif
}
