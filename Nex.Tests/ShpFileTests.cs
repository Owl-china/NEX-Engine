using System;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.Tests;

/// <summary>
/// SHP 帧解析：宽高为 0 的占位帧放行，真正有像素的未知编码仍然在载入阶段报错。
/// 起因是 E-DAY 的 ngmisl.shp：六帧全是 0×0、格式字节 4，属于屏蔽原画用的占位文件。
/// </summary>
internal static class ShpFileTests
{
    public static void Run(TestRunner t)
    {
        PlaceholderFramesParse(t);
        UnknownEncodingStillThrows(t);
    }

    /// <summary>占位 SHP 没有像素数据，格式字节是多少都不该让整份文件读失败。</summary>
    private static void PlaceholderFramesParse(TestRunner t)
    {
        var shp = ShpFile.Parse(BuildShp(238, 202, 6, width: 0, height: 0, format: 4));

        t.Equal(6, shp.Frames.Count, "占位 SHP 的帧数照常读出");
        t.Equal(238, shp.CanvasWidth, "占位 SHP 的画布宽照常读出");
        t.Equal(0, shp.Frames[0].Width, "占位帧宽为 0");
        t.Equal(0, shp.Frames[0].Height, "占位帧高为 0");
        t.Equal(0, shp.Frames[0].Pixels.Length, "占位帧解出来是空像素");
    }

    /// <summary>有真实像素的帧用了编码 4 时仍然要报错，别把坏素材当正常。</summary>
    private static void UnknownEncodingStillThrows(TestRunner t)
    {
        var threw = false;
        try
        {
            ShpFile.Parse(BuildShp(16, 16, 1, width: 16, height: 16, format: 4));
        }
        catch (InvalidDataException)
        {
            threw = true;
        }

        t.Check(threw, "非空帧用了未知编码仍然在载入阶段报错");
    }

    /// <summary>拼一份只有帧表、没有像素数据的 SHP，帧偏移故意指向文件之外。</summary>
    private static byte[] BuildShp(int canvasWidth, int canvasHeight, int frames, int width, int height,
        byte format)
    {
        var data = new byte[8 + frames * 24];
        data[2] = (byte)(canvasWidth & 0xFF);
        data[3] = (byte)(canvasWidth >> 8);
        data[4] = (byte)(canvasHeight & 0xFF);
        data[5] = (byte)(canvasHeight >> 8);
        data[6] = (byte)(frames & 0xFF);
        data[7] = (byte)(frames >> 8);

        for (var i = 0; i < frames; i++)
        {
            var header = 8 + i * 24;
            data[header + 4] = (byte)(width & 0xFF);
            data[header + 5] = (byte)(width >> 8);
            data[header + 6] = (byte)(height & 0xFF);
            data[header + 7] = (byte)(height >> 8);
            data[header + 8] = format;

            var offset = data.Length + 100;
            data[header + 20] = (byte)(offset & 0xFF);
            data[header + 21] = (byte)((offset >> 8) & 0xFF);
            data[header + 22] = (byte)((offset >> 16) & 0xFF);
            data[header + 23] = (byte)((offset >> 24) & 0xFF);
        }

        return data;
    }
}
