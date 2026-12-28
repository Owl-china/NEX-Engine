#if NEX_BETA
using System;
using System.IO;

namespace Nex.Engine;

// 每个逻辑像素只保留一个位。任一个子像素越过阈值即算命中，透明像素永不命中。
public class PixelCoverage
{
    public int Width { get; }
    public int Height { get; }
    private readonly uint[] _bits;

    public PixelCoverage(int width, int height, byte[] rgba, int scale = 1, int threshold = 12)
    {
        if (scale is not (1 or 2) || width < 1 || height < 1 || width % scale != 0 || height % scale != 0 ||
            (long)width * height * 4 != rgba.Length) throw new InvalidDataException("轮廓图集尺寸无效");
        Width = width / scale;
        Height = height / scale;
        _bits = new uint[(Width * Height + 31) / 32];
        for (int y=0; y<Height; y++)
        for (int x=0; x<Width; x++)
        {
            int p = (y * scale * width + x * scale) * 4 + 3;
            if (rgba[p] <= threshold && (scale == 1 || (rgba[p+4] <= threshold &&
                rgba[p+width*4] <= threshold && rgba[p+width*4+4] <= threshold))) continue;
            int i = y * Width + x;
            _bits[i >> 5] |= 1u << (i & 31);
        }
    }

    public bool Hit(int x, int y)
    {
        if ((uint)x >= Width || (uint)y >= Height) return false;
        int i = y * Width + x;
        return (_bits[i >> 5] & (1u << (i & 31))) != 0;
    }

    // 原始 SHP 把脚影和角色画在同一帧。只从最底部纯投影行向上跟踪相接的色段，
    // 保留头盔、衣物等处同一索引的孤立像素。此操作只修改选区，不修改原图与脚底锚点。
    public void ExcludeFootShadow(ReadOnlySpan<byte> indices, int stride, int dx, int dy, int shadow)
    {
        if (shadow <= 0 || shadow > 255 || stride <= 0 || indices.Length % stride != 0) return;
        int last = indices.LastIndexOfAnyExcept((byte)0);
        if (last < 0) return;
        int baseY = last / stride;
        if (indices.Slice(baseY * stride, stride).IndexOfAnyExcept((byte)0, (byte)shadow) >= 0) return;

        for (int y = baseY; y >= 0; y--)
        {
            var row = indices.Slice(y * stride, stride);
            bool removed = false;
            for (int x = 0; x < stride;)
            {
                if (row[x] != shadow) { x++; continue; }
                int start = x++;
                while (x < stride && row[x] == shadow) x++;
                bool joined = y == baseY;
                for (int i = System.Math.Max(0, start - 1); !joined && i <= x && i < stride; ++i)
                    joined = indices[(y + 1) * stride + i] == shadow && !Hit(dx + i, dy + y + 1);
                if (!joined || (uint)(dy + y) >= Height) continue;
                for (int i = start; i < x; ++i)
                {
                    if ((uint)(dx + i) >= Width) continue;
                    int k = (dy + y) * Width + dx + i;
                    _bits[k >> 5] &= ~(1u << (k & 31));
                    removed = true;
                }
            }
            if (!removed) break;
        }
    }
}
#endif
