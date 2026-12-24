using System.IO;
using Nex.Engine.Native;

namespace Nex.Engine;

/// <summary>
/// 抓帧工具：直接从 Direct3D 后备缓冲读回像素并写成 BMP。
/// 与截屏不同，窗口停在其他窗口之后也照样能抓到画面，测试时不必把游戏窗口提到前台。
/// </summary>
public static class Screenshot
{
#if NEX_BETA
    public static void ReadRgba(int width, int height, byte[] buffer)
    {
        if (buffer.Length != checked(width * height * 4)) throw new System.ArgumentException(nameof(buffer));
        DxRenderer.Current.Read(width, height, buffer);
    }
#endif
    /// <summary>把当前后备缓冲的内容保存为 24 位 BMP。</summary>
    public static void SaveBmp(string path, int width, int height)
    {
        SaveBmpPixels(path, width, height, DxRenderer.Current.Read(width, height));
    }

    /// <summary>
    /// 把 CPU 像素（RGBA，默认行序自上而下）写成 24 位 BMP。
    /// 给烘焙预览这类没有图形设备的场景用。
    /// </summary>
    public static void SaveBmpPixels(string path, int width, int height, byte[] pixels, bool flipVertically = true)
    {
        // BMP 每行按 4 字节对齐
        var rowSize = (width * 3 + 3) / 4 * 4;
        var imageSize = rowSize * height;
        var headerSize = 54;

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);

        writer.Write((ushort)0x4D42);      // "BM"
        writer.Write(headerSize + imageSize);
        writer.Write(0);
        writer.Write(headerSize);

        writer.Write(40);                  // BITMAPINFOHEADER 长度
        writer.Write(width);
        writer.Write(height);              // 正高度表示自下而上
        writer.Write((ushort)1);           // 平面数
        writer.Write((ushort)24);          // 位深
        writer.Write(0);                   // 不压缩
        writer.Write(imageSize);
        writer.Write(2835);                // 72 DPI
        writer.Write(2835);
        writer.Write(0);
        writer.Write(0);

        var row = new byte[rowSize];
        for (var y = 0; y < height; y++)
        {
            var sourceY = flipVertically ? height - 1 - y : y;
            var source = sourceY * width * 4;
            for (var x = 0; x < width; x++)
            {
                var offset = source + x * 4;
                row[x * 3] = pixels[offset + 2];     // B
                row[x * 3 + 1] = pixels[offset + 1]; // G
                row[x * 3 + 2] = pixels[offset];     // R
            }

            writer.Write(row);
        }
    }
}
