using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>
/// 军衔角标贴图：照现实军士军衔画 V 形条纹（chevron）。
/// 新兵不画，老兵一道、精英两道、王牌三道、英雄四道，等级即条纹数，一眼数得清。
/// 条纹角度按美军臂章那种「宽而浅」的比例做，图案按 4×4 超采样算覆盖率，
/// 边缘不会有硬锯齿，金属色自上而下做渐变。
/// </summary>
internal static class RankInsignia
{
    /// <summary>角标贴图宽度（屏幕像素）。</summary>
    public const int Width = 24;

    /// <summary>角标贴图高度（屏幕像素）。</summary>
    public const int Height = 20;

    private const int Samples = 4;

    /// <summary>V 形条纹半宽：条纹从中心向两侧各展开这么多像素。</summary>
    private const float HalfWidth = 7.5f;

    /// <summary>单个 V 形的纵深（顶点到底端的垂直距离）。</summary>
    private const float Depth = 3.4f;

    /// <summary>相邻条纹的垂直间距。</summary>
    private const float RowStep = 4.0f;

    /// <summary>条纹线宽。</summary>
    private const float Stroke = 1.7f;

    private const float CenterX = Width / 2f;

    /// <summary>按军衔生成贴图，下标即军衔编号；下标 0（新兵）不生成，保持 null。</summary>
    public static Texture[] Build()
    {
        var badges = new Texture[Unit.MaxRank + 1];
        for (var rank = 1; rank <= Unit.MaxRank; rank++)
            badges[rank] = Texture.FromPixels(Width, Height, Rasterize(rank));

        return badges;
    }

    private static byte[] Rasterize(int rank)
    {
        var totalRows = rank;
        var top = (Height - ((totalRows - 1) * RowStep + Depth)) / 2f;

        var pixels = new byte[Width * Height * 4];

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var alphaSum = 0f;
                var redSum = 0f;
                var greenSum = 0f;
                var blueSum = 0f;

                for (var sy = 0; sy < Samples; sy++)
                {
                    for (var sx = 0; sx < Samples; sx++)
                    {
                        var px = x + (sx + 0.5f) / Samples;
                        var py = y + (sy + 0.5f) / Samples;

                        float r;
                        float g;
                        float b;
                        float a;

                        if (InStripes(px, py, totalRows, top))
                        {
                            // 金属金：顶端偏亮的暖金，底端压成古铜色
                            var shade = py / Height;
                            r = 1f;
                            g = 0.96f - 0.30f * shade;
                            b = 0.60f - 0.46f * shade;
                            a = 1f;
                        }
                        else if (InRoundedRect(px, py, 0f, Width, Height, 2f)
                            && !InRoundedRect(px, py, 1f, Width - 1f, Height - 1f, 1.4f))
                        {
                            // 徽章描边，衬在草地上也能看清边界
                            r = 0.74f;
                            g = 0.59f;
                            b = 0.24f;
                            a = 1f;
                        }
                        else if (InRoundedRect(px, py, 1f, Width - 1f, Height - 1f, 1.4f))
                        {
                            r = 0.11f;
                            g = 0.13f;
                            b = 0.18f;
                            a = 0.92f;
                        }
                        else
                        {
                            continue;
                        }

                        redSum += r * a;
                        greenSum += g * a;
                        blueSum += b * a;
                        alphaSum += a;
                    }
                }

                if (alphaSum <= 0f)
                    continue;

                var offset = (y * Width + x) * 4;
                pixels[offset] = (byte)(redSum / alphaSum * 255f);
                pixels[offset + 1] = (byte)(greenSum / alphaSum * 255f);
                pixels[offset + 2] = (byte)(blueSum / alphaSum * 255f);
                pixels[offset + 3] = (byte)(alphaSum / (Samples * Samples) * 255f);
            }
        }

        return pixels;
    }

    /// <summary>是否落在任意一道 V 形条纹上。每道条纹按「两段粗线段」判定。</summary>
    private static bool InStripes(float px, float py, int rows, float top)
    {
        for (var i = 0; i < rows; i++)
        {
            var apexY = top + i * RowStep;
            if (NearSegment(px, py, CenterX - HalfWidth, apexY + Depth, CenterX, apexY)
                || NearSegment(px, py, CenterX, apexY, CenterX + HalfWidth, apexY + Depth))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>点到线段的距离不超过半个线宽，即认为落在笔画上。</summary>
    private static bool NearSegment(float px, float py, float x1, float y1, float x2, float y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var lengthSquared = dx * dx + dy * dy;

        var t = lengthSquared <= 1e-6f
            ? 0f
            : ((px - x1) * dx + (py - y1) * dy) / lengthSquared;
        t = MathF.Max(0f, MathF.Min(1f, t));

        var offsetX = px - (x1 + dx * t);
        var offsetY = py - (y1 + dy * t);
        var radius = Stroke * 0.5f;

        return offsetX * offsetX + offsetY * offsetY <= radius * radius;
    }

    /// <summary>圆角矩形命中测试，用于徽章底板与描边。</summary>
    private static bool InRoundedRect(float px, float py, float left, float right, float bottom, float radius)
    {
        if (px < left || px > right || py < 0f || py > bottom)
            return false;

        var innerLeft = left + radius;
        var innerRight = right - radius;
        var innerTop = radius;
        var innerBottom = bottom - radius;

        if ((px >= innerLeft && px <= innerRight) || (py >= innerTop && py <= innerBottom))
            return true;

        var cornerX = px < innerLeft ? innerLeft : innerRight;
        var cornerY = py < innerTop ? innerTop : innerBottom;
        var offsetX = px - cornerX;
        var offsetY = py - cornerY;

        return offsetX * offsetX + offsetY * offsetY <= radius * radius;
    }
}
