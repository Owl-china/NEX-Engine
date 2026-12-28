using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Nex.Engine;

namespace Nex.App;

/// <summary>
/// 运行时文字渲染：用 GDI 把字符串画进 32 位 DIB，再转成 OpenGL 纹理缓存起来。
/// 引擎本身没有字体系统，主菜单与征服模式的界面文字靠这里生成，
/// 这样不必为每个汉字手绘 16×16 点阵，也能显示任意中文。
/// </summary>
internal static class UiText
{
    private readonly record struct TextKey(string Text, int PixelHeight, int Color, bool Fine);

    private static readonly Dictionary<TextKey, Texture> Cache = new();
    private static Texture? _fallback;

    /// <summary>在指定位置画一行文字，左上角对齐；pixelHeight 是字符高度（像素）。</summary>
    public static void Draw(SpriteRenderer renderer, string text, float left, float top,
        float pixelHeight, (byte R, byte G, byte B) color, float alpha = 1f, bool fine = false)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var texture = Get(text, pixelHeight, color, fine);
        renderer.Draw(texture, MathF.Round(left), MathF.Round(top), texture.Width, texture.Height, alpha);
    }

    /// <summary>测量一行文字绘制后的像素尺寸，供面板排版使用。</summary>
    public static (float Width, float Height) Measure(string text, float pixelHeight, bool fine = false)
    {
        if (string.IsNullOrEmpty(text))
            return (0f, pixelHeight);

        var texture = Get(text, pixelHeight, (255, 255, 255), fine);
        return (texture.Width, texture.Height);
    }

    private static Texture Get(string text, float pixelHeight, (byte R, byte G, byte B) color, bool fine)
    {
        var height = Math.Clamp((int)MathF.Round(pixelHeight), 8, 160);
        var key = new TextKey(text, height, color.R << 16 | color.G << 8 | color.B, fine);

        if (Cache.TryGetValue(key, out var cached))
            return cached;

        var texture = Render(text, fine ? 2*height : height, color, fine);
#if NEX_BETA
        // 滚动浏览上万条素材时限制 GDI 字符串纹理占用。
        if (Cache.Count>=1024)
        {
            using var keys=Cache.GetEnumerator();
            if(keys.MoveNext())
            {
                var oldest=keys.Current;
                Cache.Remove(oldest.Key);
                if (!ReferenceEquals(oldest.Value,_fallback)) oldest.Value.Dispose();
            }
        }
#endif
        Cache[key] = texture;
        return texture;
    }

    /// <summary>
    /// 两遍绘制：先用内存 DC 与目标字体测出文字宽度，再建同尺寸的顶向下 DIB，
    /// 用透明背景把文字画上去。像素的亮度就是抗锯齿覆盖率，直接当透明度用。
    /// </summary>
    private static Texture Render(string text, int pixelHeight, (byte R, byte G, byte B) color, bool fine)
    {
        var hdc = IntPtr.Zero;
        var font = IntPtr.Zero;
        var bitmap = IntPtr.Zero;
        var previousFont = IntPtr.Zero;
        var previousBitmap = IntPtr.Zero;

        try
        {
            hdc = Gdi.CreateCompatibleDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero)
                return Fallback;

            font = Gdi.CreateFontW(-pixelHeight, 0, 0, 0, fine ? 500 : 600, 0, 0, 0,
                1, 0, 0, 4, 0, "Microsoft YaHei");
            if (font == IntPtr.Zero)
                return Fallback;

            previousFont = Gdi.SelectObject(hdc, font);
            Gdi.GetTextExtentPoint32W(hdc, text, text.Length, out var size);

            var padding = Math.Max(fine ? 4 : 2, pixelHeight / 10);
            var width = Math.Max(1, size.Width + padding * 2);
            var height = Math.Max(1, size.Height + padding);

            var info = new Gdi.BitmapInfo
            {
                Header = new Gdi.BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<Gdi.BitmapInfoHeader>(),
                    Width = width,
                    Height = -height, // 负高度表示顶向下，内存首行就是画面顶行
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0,
                },
            };

            bitmap = Gdi.CreateDIBSection(hdc, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
                return Fallback;

            previousBitmap = Gdi.SelectObject(hdc, bitmap);

            Gdi.SetBkMode(hdc, 1); // TRANSPARENT
            Gdi.SetTextColor(hdc, (uint)(color.R | color.G << 8 | color.B << 16));
            Gdi.TextOutW(hdc, padding, fine ? 2 : 1, text, text.Length);

            var raw = new byte[width * height * 4];
            Marshal.Copy(bits, raw, 0, raw.Length);

            // DIB 是 BGRA；把文字颜色归一化后作为 RGB，亮度折算成 alpha
            var maxColor = Math.Max(color.R, Math.Max(color.G, color.B));
            var rgba = new byte[width * height * 4];
            for (var i = 0; i < width * height; i++)
            {
                var b = raw[i * 4];
                var g = raw[i * 4 + 1];
                var r = raw[i * 4 + 2];
                var coverage = Math.Max(r, Math.Max(g, b));
                var alpha = maxColor == 0 ? 0 : Math.Clamp(coverage * 255 / maxColor, 0, 255);

                rgba[i * 4] = color.R;
                rgba[i * 4 + 1] = color.G;
                rgba[i * 4 + 2] = color.B;
                rgba[i * 4 + 3] = (byte)alpha;
            }

            // 小字号按两倍高度排字，只在建缓存时合并覆盖率。最终的字距和着色均使用原生像素。
            if (fine)
            {
                int w=(width+1)/2, h=(height+1)/2;
                var compact=new byte[w*h*4];
                for (int y=0; y<h; y++)
                for (int x=0; x<w; x++)
                {
                    int p=(y*w+x)*4, a=0;
                    for (int j=2*y; j<Math.Min(height,2*y+2); j++)
                    for (int i=2*x; i<Math.Min(width,2*x+2); i++)
                        a+=rgba[(j*width+i)*4+3];
                    (compact[p],compact[p+1],compact[p+2],compact[p+3])=(color.R,color.G,color.B,(byte)((a+2)/4));
                }
                return Texture.FromPixels(w,h,compact);
            }
            return Texture.FromPixels(width, height, rgba);
        }
        catch
        {
            return Fallback;
        }
        finally
        {
            if (hdc != IntPtr.Zero)
            {
                if (previousBitmap != IntPtr.Zero)
                    Gdi.SelectObject(hdc, previousBitmap);
                if (previousFont != IntPtr.Zero)
                    Gdi.SelectObject(hdc, previousFont);

                Gdi.DeleteObject(bitmap);
                Gdi.DeleteObject(font);
                Gdi.DeleteDC(hdc);
            }
        }
    }

    private static Texture Fallback
    {
        get
        {
            _fallback ??= Texture.FromPixels(1, 1, new byte[] { 255, 255, 255, 0 });
            return _fallback;
        }
    }

    /// <summary>只在这里用到的最小 GDI 绑定，不引用 System.Drawing。</summary>
    private static class Gdi
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Size
        {
            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BitmapInfoHeader
        {
            public uint Size;
            public int Width;
            public int Height;
            public ushort Planes;
            public ushort BitCount;
            public uint Compression;
            public uint SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public uint ClrUsed;
            public uint ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BitmapInfo
        {
            public BitmapInfoHeader Header;
            public uint Colors;
        }

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation,
            int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision,
            uint clipPrecision, uint quality, uint pitchAndFamily, string faceName);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetTextExtentPoint32W(IntPtr hdc, string text, int length, out Size size);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern bool TextOutW(IntPtr hdc, int x, int y, string text, int length);

        [DllImport("gdi32.dll")]
        public static extern int SetBkMode(IntPtr hdc, int mode);

        [DllImport("gdi32.dll")]
        public static extern uint SetTextColor(IntPtr hdc, uint color);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo info, uint usage,
            out IntPtr bits, IntPtr section, uint offset);
    }
}
