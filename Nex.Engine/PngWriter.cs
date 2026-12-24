using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Nex.Engine;

/// <summary>
/// 极简 PNG 编码器：只写 8 位 RGBA（颜色类型 6）、无隔行、每行 filter 0。
/// 与 PngDecoder 正好对称，游戏素材烘焙完直接落盘成 PNG 就能被读回来。
/// </summary>
public static class PngWriter
{
    public static void Save(string path, int width, int height, byte[] rgba)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "PNG 尺寸必须大于 0");

        if (rgba.Length != width * height * 4)
            throw new ArgumentException("像素缓冲长度与尺寸不匹配", nameof(rgba));

        // 先按行拼上 filter 字节（0 = 不过滤），再整体 zlib 压缩
        var raw = new byte[height * (width * 4 + 1)];
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * (width * 4 + 1);
            raw[rowStart] = 0;
            Array.Copy(rgba, y * width * 4, raw, rowStart + 1, width * 4);
        }

        using var output = new MemoryStream();
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        WriteChunk(output, "IHDR", BuildHeader(width, height));
        WriteChunk(output, "IDAT", Compress(raw));
        WriteChunk(output, "IEND", Array.Empty<byte>());

        File.WriteAllBytes(path, output.ToArray());
    }

    private static byte[] BuildHeader(int width, int height)
    {
        var header = new byte[13];
        WriteInt32BigEndian(header, 0, width);
        WriteInt32BigEndian(header, 4, height);
        header[8] = 8;      // 位深
        header[9] = 6;      // 颜色类型：RGBA
        header[10] = 0;     // 压缩方法
        header[11] = 0;     // 过滤方法
        header[12] = 0;     // 不隔行
        return header;
    }

    private static byte[] Compress(byte[] raw)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(raw, 0, raw.Length);

        return compressed.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        WriteInt32BigEndian(stream, data.Length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        var crc = Crc32(typeBytes, data);
        WriteInt32BigEndian(stream, unchecked((int)crc));
    }

    private static void WriteInt32BigEndian(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static void WriteInt32BigEndian(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    /// <summary>PNG 的 CRC-32（与 ZIP 同一套多项式，反射算法）。</summary>
    private static uint Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;

        foreach (var value in first)
            crc = Step(crc, value);
        foreach (var value in second)
            crc = Step(crc, value);

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint Step(uint crc, byte value)
    {
        crc ^= value;
        for (var bit = 0; bit < 8; bit++)
            crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;

        return crc;
    }
}
