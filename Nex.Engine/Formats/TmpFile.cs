using System;
using System.Collections.Generic;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>
/// TMP 模板中的单个地块。
///
/// 每个地块是一块 60×30 的等距菱形：像素按行从中间向外扩宽再收窄，
/// 可选附带深度数据（z）和矩形扩展区（崖壁、悬挑等超出本格的美术）。
/// NEX 包使用独立的 BC7 颜色及材质通道。控制值 0 始终透明。
/// </summary>
public sealed class TmpImage
{
    public int X { get; init; }
    public int Y { get; init; }
    public int ExtraX { get; init; }
    public int ExtraY { get; init; }
    public int ExtraWidth { get; init; }
    public int ExtraHeight { get; init; }

    public uint Flags { get; init; }
    public byte Height { get; init; }
    public byte TerrainType { get; init; }
    public byte RampType { get; init; }

    public byte RadarRedLeft { get; init; }
    public byte RadarGreenLeft { get; init; }
    public byte RadarBlueLeft { get; init; }
    public byte RadarRedRight { get; init; }
    public byte RadarGreenRight { get; init; }
    public byte RadarBlueRight { get; init; }

    /// <summary>按菱形和扩展区顺序解出的原生颜色。仅离线导入和格式测试可为空。</summary>
    public byte[]? TileRgba { get; init; }
    public byte[]? ExtraRgba { get; init; }
    internal TileLight? Light { get; init; }

    public (byte R, byte G, byte B) GroundColor(int pixel, Palette palette) =>
        TileRgba is { } c ? (c[4*pixel],c[4*pixel+1],c[4*pixel+2]) : palette.GetColor(TileData[pixel]);

    /// <summary>材质控制值，长度固定为 BlockWidth*BlockHeight/2。</summary>
    public byte[] TileData { get; init; } = Array.Empty<byte>();

    /// <summary>逐像素深度：值越大越靠近观察者。</summary>
    public byte[]? ZData { get; init; }

    /// <summary>扩展区像素，尺寸 ExtraWidth*ExtraHeight。</summary>
    public byte[]? ExtraData { get; init; }

    /// <summary>扩展区的逐像素深度。</summary>
    public byte[]? ExtraZData { get; init; }

    public bool HasExtraData => (Flags & 0x01) != 0;
    public bool HasZData => (Flags & 0x02) != 0;
    public bool HasDamagedData => (Flags & 0x04) != 0;

#if NEX_BETA
    /// <summary>
    /// 是否是一块纯平面地面：没有斜坡、没有崖壁/悬挑扩展、也没有抬高。
    /// 这类地块与同号瓦片的其他变体图可以随意互换，铺出来不会错位。
    /// </summary>
    public bool IsFlatGround => !IsEmpty && Height == 0 && RampType == 0 && !HasExtraData;
#endif

    /// <summary>偏移为 0 的空地块：索引表里用它占位，不包含任何图形。</summary>
    public bool IsEmpty => TileData.Length == 0;
}

/// <summary>
/// TMP(TS/RA2) 地形模板读取器。
///
/// 文件头是模板列数、行数、单格像素宽高；随后是每个地块的绝对文件偏移。
/// 偏移 0 表示空地块。非空地块的 52 字节头依次给出：
/// 格内偏移 X/Y、三个数据区偏移、扩展区 X/Y/宽/高、标志位、
/// 地块高度、地表类型、斜坡类型、两侧雷达色，之后顺序排列
/// 菱形像素 → 深度数据 → 扩展区像素 → 扩展区深度数据。
/// </summary>
public sealed class TmpFile
{
    public int Width { get; }
    public int Height { get; }
    public int BlockWidth { get; }
    public int BlockHeight { get; }
    public IReadOnlyList<TmpImage> Images { get; }
    /// <summary>Stable cache identity of the validated NXT/BC7 pair and its template record.</summary>
    public ReadOnlyMemory<byte> GroundRevision { get; internal init; }
    public int GroundOffset { get; internal init; }

    /// <summary>单格像素数量，即 TMP 中菱形数据的长度（宽*高/2）。</summary>
    public int PixelsPerTile => BlockWidth * BlockHeight / 2;

    internal TmpFile(int width, int height, int blockWidth, int blockHeight, IReadOnlyList<TmpImage> images)
    {
        Width = width;
        Height = height;
        BlockWidth = blockWidth;
        BlockHeight = blockHeight;
        Images = images;
    }

    public static TmpFile Parse(byte[] data)
    {
        if (data.Length < 16)
            throw new InvalidDataException("TMP 文件过短");

        var width = ReadInt32(data, 0);
        var height = ReadInt32(data, 4);
        var blockWidth = ReadInt32(data, 8);
        var blockHeight = ReadInt32(data, 12);

        if (width <= 0 || height <= 0 || blockWidth <= 0 || blockHeight <= 0)
            throw new InvalidDataException("TMP 模板尺寸异常");

        if (blockWidth > 4096 || blockHeight > 4096)
            throw new InvalidDataException("TMP 单格尺寸异常");

        var count = width * height;
        if (16L + count * 4L > data.Length)
            throw new InvalidDataException("TMP 偏移表越界");

        var images = new List<TmpImage>(count);
        for (var i = 0; i < count; i++)
            images.Add(ParseImage(data, ReadInt32(data, 16 + i * 4), blockWidth, blockHeight));

        return new TmpFile(width, height, blockWidth, blockHeight, images);
    }

    private static TmpImage ParseImage(byte[] data, int offset, int blockWidth, int blockHeight)
    {
        // 偏移 0 是索引表里的空占位，直接返回一块透明地块
        if (offset <= 0 || offset + 52 > data.Length)
            return new TmpImage();

        var x = ReadInt32(data, offset);
        var y = ReadInt32(data, offset + 4);
        var extraZDataOffset = ReadInt32(data, offset + 16);
        var extraX = ReadInt32(data, offset + 20);
        var extraY = ReadInt32(data, offset + 24);
        var extraWidth = ReadInt32(data, offset + 28);
        var extraHeight = ReadInt32(data, offset + 32);
        var flags = ReadUInt32(data, offset + 36);
        var height = data[offset + 40];
        var terrainType = data[offset + 41];
        var rampType = data[offset + 42];

        var cursor = offset + 52;
        var pixelCount = blockWidth * blockHeight / 2;
        var tileData = ReadBlock(data, cursor, pixelCount);
        cursor += pixelCount;

        var hasZ = (flags & 0x02) != 0;
        var hasExtra = (flags & 0x01) != 0;

        byte[]? zData = null;
        if (hasZ)
        {
            zData = ReadBlock(data, cursor, pixelCount);
            cursor += pixelCount;
        }

        byte[]? extraData = null;
        byte[]? extraZData = null;
        if (hasExtra)
        {
            var extraCount = Math.Abs(extraWidth * extraHeight);
            extraData = ReadBlock(data, cursor, extraCount);
            cursor += extraCount;

            // 扩展区深度只有同时存在 z 数据和扩展区时才有意义，
            // 且文件里确实写入了这块偏移才读
            if (hasZ && extraZDataOffset > 0 && extraZDataOffset < data.Length)
                extraZData = ReadBlock(data, cursor, extraCount);
        }

        return new TmpImage
        {
            X = x,
            Y = y,
            ExtraX = extraX,
            ExtraY = extraY,
            ExtraWidth = extraWidth,
            ExtraHeight = extraHeight,
            Flags = flags,
            Height = height,
            TerrainType = terrainType,
            RampType = rampType,
            RadarRedLeft = data[offset + 43],
            RadarGreenLeft = data[offset + 44],
            RadarBlueLeft = data[offset + 45],
            RadarRedRight = data[offset + 46],
            RadarGreenRight = data[offset + 47],
            RadarBlueRight = data[offset + 48],
            TileData = tileData,
            ZData = zData,
            ExtraData = extraData,
            ExtraZData = extraZData,
        };
    }

    /// <summary>读取一段数据；文件末尾截断时用透明像素补齐，避免单个坏文件拖垮整张地图。</summary>
    private static byte[] ReadBlock(byte[] data, int offset, int count)
    {
        if (count <= 0)
            return Array.Empty<byte>();

        if (offset < 0 || offset >= data.Length)
            return new byte[count];

        var available = Math.Min(count, data.Length - offset);
        var block = new byte[count];
        Array.Copy(data, offset, block, 0, available);
        return block;
    }

    private static uint ReadUInt32(byte[] data, int offset) =>
        data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);

    private static int ReadInt32(byte[] data, int offset) => (int)ReadUInt32(data, offset);
}
