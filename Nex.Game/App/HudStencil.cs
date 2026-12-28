#if NEX_BETA
using System;
using Ink = (byte R, byte G, byte B);
using Point = (float X, float Y);

namespace Nex.App;

// 只在创建 HUD 纹理时使用。在设计坐标内画实色面和描边，再对每个目标像素做覆盖采样。
// 每格单独解析，边界不读相邻格。引擎使用直通 alpha，透明样本只计入覆盖率。
internal sealed class HudStencil(int width, int height, int designWidth, int designHeight)
{
    private const int Samples = 8;
    private readonly int _stride = width * Samples;
    private readonly float _sx = width * Samples / (float)designWidth;
    private readonly float _sy = height * Samples / (float)designHeight;
    private readonly int[] _ink = new int[width * height * Samples * Samples];

    private static int Pack(Ink c) => 0x1000000 | c.R << 16 | c.G << 8 | c.B;
    internal void Clear() => Array.Clear(_ink);

    // 扫描线沿奇偶规则填充，包含左边界和上边界。相邻金属切面不留缝。
    internal void Face(Ink color, params ReadOnlySpan<Point> points)
    {
        Span<float> nodes = stackalloc float[points.Length];
        int value = Pack(color);
        for (int row = 0; row < height * Samples; row++)
        {
            float y = (row + .5f) / _sy;
            var a = points[^1];
            int count = 0;
            foreach (var b in points)
            {
                if ((a.Y > y) != (b.Y > y))
                    nodes[count++] = (a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y)) * _sx;
                a = b;
            }
            if (count == 0) continue;
            nodes[..count].Sort();
            for (int i = 0; i < count; i += 2)
            {
                int left = Math.Clamp((int)MathF.Ceiling(nodes[i] - .5f), 0, _stride);
                int end = Math.Clamp((int)MathF.Ceiling(nodes[i + 1] - .5f), 0, _stride);
                _ink.AsSpan(row * _stride + left, end - left).Fill(value);
            }
        }
    }

    internal void Line(Ink color, float weight, params ReadOnlySpan<Point> points)
    {
        float r = weight * .5f;
        int value = Pack(color);
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i-1];
            var b = points[i];
            float dx = b.X-a.X, dy = b.Y-a.Y;
            float inv = 1 / Math.Max(1e-9f, dx*dx + dy*dy);
            int x0 = Math.Max(0, (int)((Math.Min(a.X,b.X)-r)*_sx));
            int x1 = Math.Min(_stride, (int)MathF.Ceiling((Math.Max(a.X,b.X)+r)*_sx));
            int y0 = Math.Max(0, (int)((Math.Min(a.Y,b.Y)-r)*_sy));
            int y1 = Math.Min(height*Samples, (int)MathF.Ceiling((Math.Max(a.Y,b.Y)+r)*_sy));
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                float u = (x+.5f)/_sx-a.X, v = (y+.5f)/_sy-a.Y;
                float t = Math.Clamp((u*dx + v*dy)*inv, 0, 1);
                u -= t*dx;
                v -= t*dy;
                if (u*u+v*v <= r*r) _ink[y*_stride+x] = value;
            }
        }
    }

    internal void Outline(Ink color, float weight, params ReadOnlySpan<Point> shape)
    {
        Line(color, weight, shape);
        Line(color, weight, shape[^1], shape[0]);
    }

    internal void Write(byte[] rgba, int stride, int left = 0, int top = 0)
    {
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int r = 0, g = 0, b = 0, n = 0;
            for (int j = 0; j < Samples; j++)
            {
                int start = (y*Samples+j)*_stride + x*Samples;
                for (int i = start; i < start+Samples; i++)
                {
                    int c = _ink[i];
                    if (c == 0) continue;
                    r += (c >> 16) & 255;
                    g += (c >> 8) & 255;
                    b += c & 255;
                    n++;
                }
            }
            int p = ((y+top)*stride+x+left)*4;
            if (n == 0) continue;
            rgba[p] = (byte)((r+n/2)/n);
            rgba[p+1] = (byte)((g+n/2)/n);
            rgba[p+2] = (byte)((b+n/2)/n);
            rgba[p+3] = (byte)((n*255+Samples*Samples/2)/(Samples*Samples));
        }
    }
}
#endif
