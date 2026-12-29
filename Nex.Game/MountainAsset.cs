#if NEX_BETA
using System;
using System.Globalization;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.App;

// 文件名相同的山体使用同一原点。DEM 的高程基于山脚平面，不能从贴图的外框高度推算。
internal sealed class MountainAsset
{
    internal const int Size = 256;
    internal const float Spacing = 8.125f, Center = Size * .5f - .4f;
    internal const float Projection = .8660254f, Units = 64f;
    internal readonly int Id;
    internal readonly int[] Rects;
    internal readonly (int X,int Y,int H,int R)[] Vents;
    internal readonly (int X,int Y,int W,int H) River;
    internal readonly byte[] Heights;
    private readonly string _preview;
    internal int Left => Rects[0];
    internal int Top => Rects[1] - 16;
    internal int Width => Rects[2];
    internal int Height => Rects[3] + 16;
    internal int PreviewWidth => (Width + 3) / 4;
    internal int PreviewHeight => (Height + 3) / 4;

    internal MountainAsset(int id, Func<string,string>? path = null)
    {
        Id = id;
        path ??= LabRanges.Asset;
        string meta = path($"{id}.txt");
        _preview = path($"{id}.small.dds");
        var data = File.ReadAllText(meta).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var values = new int[data.Length];
        for (int i = 0; i < data.Length; i++)
            if (!int.TryParse(data[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]))
                throw new InvalidDataException($"Invalid mountain registration: {meta}");
        // 喷口列表、可选流道、四档积雪 × 两侧光照的裁切框。
        if (values.Length < 33 || values[0] < 0 || values[0] > (values.Length - 33) / 4 ||
            values.Length != 33 + 4 * values[0] + (values[0] > 0 ? 4 : 0))
            throw new InvalidDataException($"Incomplete mountain registration: {meta}");
        int n = 1;
        Vents = new (int,int,int,int)[values[0]];
        for (int i = 0; i < Vents.Length; i++)
            Vents[i] = (values[n++], values[n++], values[n++], values[n++]);
        if (Vents.Length > 0) River = (values[n++], values[n++], values[n++], values[n++]);
        Rects = values[n..];
        if (Width is < 1 or > 2048 || Height is < 17 or > 1040 ||
            Left is < -2048 or > 0 || Top is < -1040 or > -16)
            throw new InvalidDataException($"Invalid mountain dimensions: {meta}");

        string dem = path($"{id}.dem");
        Heights = File.ReadAllBytes(dem);
        if (Heights.Length != Size * Size * 2 || !Heights.AsSpan().ContainsAnyExcept((byte)0))
            throw new InvalidDataException($"Missing or invalid mountain elevation: {dem}");
    }

    internal byte[] ReadPreview() => Bc7Dds.MaskedPanel(_preview, PreviewWidth, PreviewHeight).Rgba;

    // 16 位小端，1/64 个未投影像素。单位高度为 30 个投影像素。
    internal float Elevation(int i) => (Heights[2*i] + Heights[2*i+1] * 256) / Units;
    internal float Projected(int i) => Elevation(i) * Projection;

    internal float Surface(float u, float v)
    {
        u += Center;
        v += Center;
        if (u < 0 || v < 0 || u >= Size - 1 || v >= Size - 1) return 0;
        int k = (int)v * Size + (int)u;
        float x = u - (int)u, y = v - (int)v;
        return float.Lerp(float.Lerp(Projected(k), Projected(k+1), x),
                          float.Lerp(Projected(k+Size), Projected(k+Size+1), x), y) / 30f;
    }
}

// X/Y 指未抬升的山脚格心。缩略图按整数像素裁切，两个方向的最终倍率可能略有差别。
internal readonly record struct MountainPlacement(
    MountainAsset Asset, float X, float Y, float ScaleX, float ScaleY, int BaseLevel)
{
    internal float ProjectedX => (X - Y) * 30f;
    internal float ProjectedY => (X + Y - BaseLevel) * 15f;
}
#endif
