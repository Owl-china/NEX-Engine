using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Nex.Engine;

/// <summary>解码后的图像，像素为 RGBA 顺序。</summary>
public readonly record struct DecodedImage(int Width, int Height, byte[] Rgba);

/// <summary>
/// 自研 PNG 解码器：支持 8 位深、颜色类型 2（RGB）/ 3（调色板）/ 6（RGBA）。
/// 仅使用 BCL 的 DeflateStream 解压，不依赖任何图像库。
/// </summary>
public static class PngDecoder
{
    public static DecodedImage Decode(string path)
    {
        return Decode(File.ReadAllBytes(path));
    }

    public static DecodedImage Decode(byte[] data)
    {
        if (data.Length < 8 || data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47)
            throw new InvalidDataException("不是有效的 PNG 文件");

        var position = 8;
        var width = 0;
        var height = 0;
        var bitDepth = 0;
        var colorType = 0;
        byte[]? palette = null;
        byte[]? transparency = null;

        using var idat = new MemoryStream();

        while (position < data.Length)
        {
            var length = ReadInt32BigEndian(data, position);
            position += 4;

            var type = Encoding.ASCII.GetString(data, position, 4);
            position += 4;

            var chunkStart = position;
            position += length + 4; // 跳过数据与 CRC

            switch (type)
            {
                case "IHDR":
                    width = ReadInt32BigEndian(data, chunkStart);
                    height = ReadInt32BigEndian(data, chunkStart + 4);
                    bitDepth = data[chunkStart + 8];
                    colorType = data[chunkStart + 9];

                    if (data[chunkStart + 12] != 0)
                        throw new NotSupportedException("不支持隔行扫描的图像");

                    if (bitDepth != 8)
                        throw new NotSupportedException($"仅支持 8 位深，当前为 {bitDepth}");
                    break;

                case "PLTE":
                    palette = new byte[length];
                    Array.Copy(data, chunkStart, palette, 0, length);
                    break;

                case "tRNS":
                    transparency = new byte[length];
                    Array.Copy(data, chunkStart, transparency, 0, length);
                    break;

                case "IDAT":
                    idat.Write(data, chunkStart, length);
                    break;

                case "IEND":
                    position = data.Length;
                    break;
            }
        }

        if (width <= 0 || height <= 0)
            throw new InvalidDataException("缺少有效的 IHDR 数据");

        var channels = colorType switch
        {
            2 => 3,
            3 => 1,
            6 => 4,
            _ => throw new NotSupportedException($"不支持的颜色类型 {colorType}"),
        };

        var stride = width * channels;
        var raw = Inflate(idat, height * (stride + 1));
        var unfiltered = Unfilter(raw, width, height, channels);

#if NEX_BETA
        // RGBA8 图集已经是上传格式，不再逐像素复制一遍。
        if (colorType == 6) return new DecodedImage(width, height, unfiltered);
#endif
        var rgba = ToRgba(unfiltered, width, height, colorType, palette, transparency);
        return new DecodedImage(width, height, rgba);
    }

    private static byte[] Inflate(MemoryStream idat, int expectedLength)
    {
        idat.Position = 0;
        var compressed = idat.ToArray();

        // PNG 的 IDAT 为 zlib 流，前两个字节是 zlib 头
        using var stream = new DeflateStream(new MemoryStream(compressed, 2, compressed.Length - 2), CompressionMode.Decompress);
        var buffer = new byte[expectedLength];
        var read = 0;

        while (read < expectedLength)
        {
            var got = stream.Read(buffer, read, expectedLength - read);
            if (got <= 0)
                break;

            read += got;
        }

        if (read < expectedLength)
            throw new InvalidDataException("图像数据不完整");

        return buffer;
    }

    private static byte[] Unfilter(byte[] raw, int width, int height, int channels)
    {
        var stride = width * channels;
        var result = new byte[stride * height];

        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var source = y * (stride + 1) + 1;
            var target = y * stride;

#if NEX_BETA
            if (filter == 0)
            {
                Buffer.BlockCopy(raw, source, result, target, stride);
                continue;
            }
#endif
            for (var x = 0; x < stride; x++)
            {
                var left = x >= channels ? result[target + x - channels] : 0;
                var up = y > 0 ? result[target - stride + x] : 0;
                var upLeft = y > 0 && x >= channels ? result[target - stride + x - channels] : 0;

                var value = (int)raw[source + x];
                value += filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, upLeft),
                    _ => throw new InvalidDataException($"未知的行过滤器 {filter}"),
                };

                result[target + x] = (byte)value;
            }
        }

        return result;
    }

    private static byte[] ToRgba(byte[] source, int width, int height, int colorType, byte[]? palette, byte[]? transparency)
    {
        var count = width * height;
        var rgba = new byte[count * 4];

        for (var i = 0; i < count; i++)
        {
            switch (colorType)
            {
                case 6:
                    rgba[i * 4] = source[i * 4];
                    rgba[i * 4 + 1] = source[i * 4 + 1];
                    rgba[i * 4 + 2] = source[i * 4 + 2];
                    rgba[i * 4 + 3] = source[i * 4 + 3];
                    break;

                case 2:
                    rgba[i * 4] = source[i * 3];
                    rgba[i * 4 + 1] = source[i * 3 + 1];
                    rgba[i * 4 + 2] = source[i * 3 + 2];
                    rgba[i * 4 + 3] = 255;
                    break;

                case 3:
                    if (palette is null)
                        throw new InvalidDataException("调色板图像缺少 PLTE");

                    var index = source[i];
                    rgba[i * 4] = palette[index * 3];
                    rgba[i * 4 + 1] = palette[index * 3 + 1];
                    rgba[i * 4 + 2] = palette[index * 3 + 2];
                    rgba[i * 4 + 3] = transparency is not null && index < transparency.Length ? transparency[index] : (byte)255;
                    break;
            }
        }

        return rgba;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);

        if (pa <= pb && pa <= pc)
            return a;

        return pb <= pc ? b : c;
    }

    private static int ReadInt32BigEndian(byte[] data, int offset)
    {
        return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
    }
}
