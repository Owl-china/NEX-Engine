using System;
using System.Collections.Generic;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>SHP(TS/RA2) 单个帧：索引色像素 + 在画布中的位置。</summary>
public sealed class ShpFrame
{
    private readonly byte[] _data;
    private readonly int _dataOffset;
    private readonly byte _format;
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;

    /// <summary>解码结果缓存：帧第一次被真正绘制时才生成像素。</summary>
    private byte[]? _pixels;

    internal ShpFrame(byte[] data, int x, int y, int width, int height, byte format, int offset)
    {
        X = x;
        Y = y;

        // 宽高补齐到偶数，避免半像素偏移
        Width = width + (width & 1);
        Height = height + (height & 1);

        _sourceWidth = width;
        _sourceHeight = height;
        _data = data;

        // 空帧或越界偏移都按全透明处理，与整份文件损坏时原来的行为一致
        _dataOffset = offset <= 0 || offset >= data.Length ? 0 : offset;
        _format = format;
    }

    public int X { get; }

    public int Y { get; }

    /// <summary>像素宽高（已补齐到偶数）。</summary>
    public int Width { get; }

    public int Height { get; }

    /// <summary>
    /// 索引色像素，行优先，0 表示透明。
    /// 按需解码：整份 SHP 有几百帧但只用其中一两帧时（例如鼠标指针），
    /// 载入阶段不必为用不到的帧分配并解开像素；结果缓存在帧上，重复绘制不会重复解码。
    /// </summary>
    public byte[] Pixels => _pixels ??= Decode();

    private byte[] Decode()
    {
        var pixels = new byte[Width * Height];

        if (_dataOffset == 0 || _sourceWidth == 0 || _sourceHeight == 0 || _dataOffset >= _data.Length)
            return pixels;

        var data = _data;
        var cursor = _dataOffset;

        switch (_format)
        {
            case 0:
            case 1:
                for (var row = 0; row < _sourceHeight; row++)
                {
                    Array.Copy(data, cursor, pixels, Width * row, Math.Min(_sourceWidth, data.Length - cursor));
                    cursor += _sourceWidth;
                }
                break;

            case 2:
                // 每行自带一个长度前缀（含前缀本身的 2 字节），行长逐行不同；
                // 只读一次前缀会让后续每一行都错位，解出来是一条条彩色噪点
                for (var row = 0; row < _sourceHeight; row++)
                {
                    if (cursor + 2 > data.Length)
                        break;

                    var rowLength = ShpFile.ReadUInt16(data, cursor) - 2;
                    cursor += 2;
                    if (rowLength <= 0)
                        continue;

                    Array.Copy(data, cursor, pixels, Width * row, Math.Min(rowLength, data.Length - cursor));
                    cursor += rowLength;
                }
                break;

            case 3:
                for (var row = 0; row < _sourceHeight; row++)
                {
                    var rowLength = ShpFile.ReadUInt16(data, cursor) - 2;
                    cursor += 2;
                    ShpFile.DecodeZeroRle(data, cursor, rowLength, pixels, Width * row);
                    cursor += rowLength;
                }
                break;
        }

        return pixels;
    }
}

/// <summary>
/// SHP(TS/RA2) 精灵文件读取器。
///
/// 文件头 8 字节：0、画布宽、画布高、帧数；
/// 之后每帧 24 字节：x、y、宽、高、格式、11 字节保留、数据偏移（绝对偏移）。
/// 帧数据有三种编码：0/1 为整行原样存放，2 为长度前置的行，3 为按行 RLE 零压缩。
/// </summary>
public sealed class ShpFile
{
    public int CanvasWidth { get; }
    public int CanvasHeight { get; }
    public IReadOnlyList<ShpFrame> Frames { get; }

    private ShpFile(int canvasWidth, int canvasHeight, IReadOnlyList<ShpFrame> frames)
    {
        CanvasWidth = canvasWidth;
        CanvasHeight = canvasHeight;
        Frames = frames;
    }

    public static ShpFile Parse(byte[] data)
    {
        if (data.Length < 8)
            throw new InvalidDataException("SHP 文件过短");

        var canvasWidth = ReadUInt16(data, 2);
        var canvasHeight = ReadUInt16(data, 4);
        var frameCount = ReadUInt16(data, 6);

        if (8 + frameCount * 24 > data.Length)
            throw new InvalidDataException("SHP 帧表越界");

        var frames = new List<ShpFrame>(frameCount);
        for (var i = 0; i < frameCount; i++)
            frames.Add(ParseFrame(data, 8 + i * 24));

        return new ShpFile(canvasWidth, canvasHeight, frames);
    }

    private static ShpFrame ParseFrame(byte[] data, int header)
    {
        var x = ReadUInt16(data, header);
        var y = ReadUInt16(data, header + 2);
        var width = ReadUInt16(data, header + 4);
        var height = ReadUInt16(data, header + 6);
        var format = data[header + 8];
        var offset = ReadUInt32(data, header + 20);

        // 格式在载入时就校验，损坏的 SHP 仍然在载入阶段报错，
        // 而不是等到第一次画到某一帧时才崩。
        // 但宽或高为 0 的空帧本来就没有像素数据，格式字节是什么都无所谓：
        // MOD 里常用这种占位 SHP 屏蔽原画（例如 E-DAY 的 ngmisl.shp 六帧全是 0×0、格式 4），
        // 没必要因为占位帧的格式字段让整份素材读失败
        if (width > 0 && height > 0 && format > 3)
            throw new InvalidDataException($"未知的 SHP 帧格式 {format}");

        // 只建帧描述，像素留到首次访问 Pixels 时再解
        return new ShpFrame(data, x, y, width, height, format, (int)offset);
    }

    /// <summary>RLE 零压缩：0 后跟一个计数表示连续透明像素，其余字节为字面像素。</summary>
    internal static void DecodeZeroRle(byte[] source, int offset, int length, byte[] dest, int destOffset)
    {
        var end = offset + length;
        var index = offset;
        var target = destOffset;

        while (index < end)
        {
            var command = source[index++];
            if (command == 0)
            {
                if (index >= end)
                    break;

                var count = source[index++];
                target += count;
            }
            else
            {
                if (target < dest.Length)
                    dest[target] = command;
                target++;
            }
        }
    }

    internal static int ReadUInt16(byte[] data, int offset) => data[offset] | (data[offset + 1] << 8);

    private static uint ReadUInt32(byte[] data, int offset) =>
        data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);
}
