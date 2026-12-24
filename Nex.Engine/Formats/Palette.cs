using System;
using System.Collections.Generic;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>
/// 调色板（.pal）：256 项 × 3 字节，每个分量 0~63（6 位）。
/// 索引 0 视为透明。
/// </summary>
public sealed class Palette
{
    private readonly byte[] _rgba;

    private (byte R, byte G, byte B)[]? _shadeTable;

    private int _shadeTableLevels;

    public int Count => _rgba.Length / 4;

    /// <summary>内部 RGBA 表（256 项 × 4 字节），供逐像素地形渲染直接查表。</summary>
    public byte[] RgbaTable => _rgba;

    private Palette(byte[] rgba)
    {
        _rgba = rgba;
    }

    public static Palette Load(byte[] data)
    {
        if (data.Length < 768)
            throw new InvalidDataException("调色板数据不足 768 字节");

        var rgba = new byte[256 * 4];
        for (var i = 0; i < 256; i++)
        {
            rgba[i * 4] = Expand(data[i * 3]);
            rgba[i * 4 + 1] = Expand(data[i * 3 + 1]);
            rgba[i * 4 + 2] = Expand(data[i * 3 + 2]);
            rgba[i * 4 + 3] = i == 0 ? (byte)0 : (byte)255;
        }

        return new Palette(rgba);
    }

    public static Palette LoadFile(string path)
    {
        return Load(File.ReadAllBytes(path));
    }

    /// <summary>取单个调色板条目的 RGB 分量。</summary>
    public (byte R, byte G, byte B) GetColor(int index)
    {
        var offset = (index & 0xFF) * 4;
        return (_rgba[offset], _rgba[offset + 1], _rgba[offset + 2]);
    }

    /// <summary>
    /// 生成「颜色索引 + 亮度档位 → 颜色」的查表。
    /// 原版的体素明暗不是在 RGB 上乘一个亮度系数，而是在调色板里换索引：
    /// 调色板把同一色系排成一条亮度渐变的色带，压暗就是把索引往同一条色带的暗端挪。
    /// 这样颜色始终留在同一色系里，不会像相乘那样一变暗就发灰、掉饱和度。
    ///
    /// 色带不能简单按 16 色分块：有的块里塞了两条不同色系的带（例如 192~199 是浅蓝、
    /// 200~203 是红），照块搜索会把蓝色换成红色，画面上就出现红蓝杂色的花斑。
    /// 所以这里按「亮度单调、色相不跳」实际切分出每条色带，只在同一条带内挪索引。
    /// </summary>
    public (byte R, byte G, byte B)[] ShadeTable(int levels)
    {
        if (levels < 2)
            levels = 2;

        if (_shadeTable is not null && _shadeTableLevels == levels)
            return _shadeTable;

        // 切分色带：亮度回升、跨度过大或色相突变都说明进入了另一条色带
        var bandStarts = new List<int> { 0 };
        var bandEnds = new List<int>();
        var bandOf = new int[256];
        var direction = 0;

        for (var index = 1; index < 256; index++)
        {
            var previous = GetColor(index - 1);
            var current = GetColor(index);
            var delta = Luminance(current) - Luminance(previous);
            var sign = delta > 0.5f ? 1 : delta < -0.5f ? -1 : 0;

            var boundary = MathF.Abs(delta) > 40f || HueJump(previous, current) > 45f;
            if (!boundary && sign != 0 && direction != 0 && sign != direction)
                boundary = true; // 亮度趋势反转，色带结束

            if (boundary)
            {
                bandEnds.Add(index - 1);
                bandStarts.Add(index);
                direction = 0;
            }

            if (sign != 0)
                direction = sign;

            bandOf[index] = bandStarts.Count - 1;
        }

        bandEnds.Add(255);

        var table = new (byte R, byte G, byte B)[256 * levels];

        for (var index = 0; index < 256; index++)
        {
            var baseColor = GetColor(index);
            var baseLuminance = Luminance(baseColor);
            var bandStart = bandStarts[bandOf[index]];
            var bandEnd = bandEnds[bandOf[index]];

            for (var level = 0; level < levels; level++)
            {
                var target = baseLuminance * level / (levels - 1);
                var best = index;
                var bestDistance = float.MaxValue;

                for (var candidate = bandStart; candidate <= bandEnd; candidate++)
                {
                    if (candidate == 0)
                        continue;

                    var distance = MathF.Abs(Luminance(GetColor(candidate)) - target);
                    if (distance >= bestDistance)
                        continue;

                    bestDistance = distance;
                    best = candidate;
                }

                table[index * levels + level] = GetColor(best);
            }
        }

        _shadeTable = table;
        _shadeTableLevels = levels;
        return table;
    }

    private static float Luminance((byte R, byte G, byte B) color)
        => 0.299f * color.R + 0.587f * color.G + 0.114f * color.B;

    /// <summary>相邻两色的色相距离（0~180）：接近灰阶的颜色没有稳定色相，视为同一色系。</summary>
    private static float HueJump((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        if (Saturation(a) < 0.12f || Saturation(b) < 0.12f)
            return 0f;

        var difference = MathF.Abs(Hue(a) - Hue(b));
        return difference > 180f ? 360f - difference : difference;
    }

    private static float Saturation((byte R, byte G, byte B) color)
    {
        var max = MathF.Max(color.R, MathF.Max(color.G, color.B)) / 255f;
        var min = MathF.Min(color.R, MathF.Min(color.G, color.B)) / 255f;
        return max <= 0.001f ? 0f : (max - min) / max;
    }

    private static float Hue((byte R, byte G, byte B) color)
    {
        var r = color.R / 255f;
        var g = color.G / 255f;
        var b = color.B / 255f;
        var max = MathF.Max(r, MathF.Max(g, b));
        var min = MathF.Min(r, MathF.Min(g, b));
        var delta = max - min;
        if (delta < 0.01f)
            return 0f;

        float hue;
        if (max == r)
            hue = 60f * (g - b) / delta;
        else if (max == g)
            hue = 60f * (b - r) / delta + 120f;
        else
            hue = 60f * (r - g) / delta + 240f;

        return (hue % 360f + 360f) % 360f;
    }

    /// <summary>把索引色画布铺到目标 RGBA 画布上（源帧左上角位于 dx, dy）。</summary>
    public byte[] Blit(byte[] indices, int frameWidth, int frameHeight, int canvasWidth, int canvasHeight, int dx, int dy)
    {
        var canvas = new byte[canvasWidth * canvasHeight * 4];

        for (var y = 0; y < frameHeight; y++)
        {
            var targetY = dy + y;
            if (targetY < 0 || targetY >= canvasHeight)
                continue;

            for (var x = 0; x < frameWidth; x++)
            {
                var targetX = dx + x;
                if (targetX < 0 || targetX >= canvasWidth)
                    continue;

                var source = indices[y * frameWidth + x];
                if (source == 0)
                    continue;

                var target = (targetY * canvasWidth + targetX) * 4;
                canvas[target] = _rgba[source * 4];
                canvas[target + 1] = _rgba[source * 4 + 1];
                canvas[target + 2] = _rgba[source * 4 + 2];
                canvas[target + 3] = _rgba[source * 4 + 3];
            }
        }

        return canvas;
    }

    /// <summary>把索引色图像转换成 RGBA 像素，索引 0 视为透明。</summary>
    public byte[] ToRgba(byte[] indices)
    {
        var rgba = new byte[indices.Length * 4];
        for (var i = 0; i < indices.Length; i++)
        {
            var index = indices[i];
            if (index == 0)
                continue;

            rgba[i * 4] = _rgba[index * 4];
            rgba[i * 4 + 1] = _rgba[index * 4 + 1];
            rgba[i * 4 + 2] = _rgba[index * 4 + 2];
            rgba[i * 4 + 3] = _rgba[index * 4 + 3];
        }

        return rgba;
    }

    /// <summary>把一段连续的调色板条目替换为指定色带（用于阵营颜色重映射）。</summary>
    public Palette Remap(int startIndex, IReadOnlyList<(byte R, byte G, byte B)> colors)
    {
        var copy = (byte[])_rgba.Clone();
        for (var i = 0; i < colors.Count && startIndex + i < 256; i++)
        {
            var target = (startIndex + i) * 4;
            copy[target] = colors[i].R;
            copy[target + 1] = colors[i].G;
            copy[target + 2] = colors[i].B;
            copy[target + 3] = 255;
        }

        return new Palette(copy);
    }

    private static byte Expand(byte value) => (byte)((value << 2) | (value >> 4));
}
