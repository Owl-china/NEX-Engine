#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine.Formats;

namespace Nex.Engine;

// 实时体素用的材质与局部遮蔽。凹凸信息只在建模时求一次，与 HVA 姿态和相机无关。
internal static class VoxelFinish
{
    internal static readonly bool Enabled = Environment.GetEnvironmentVariable("NEX_VOXEL_FINISH") != "0";

    // 旧素材的记录法线有时朝向薄板背面。保留曲面趋势，同时让朝上的甲板能接到天空光。
    internal static Vector3 Normal(Vector3 stored, Vector3 face)
    {
        float agreement = Math.Clamp(Vector3.Dot(stored, face), 0, 1);
        return Vector3.Normalize(Vector3.Lerp(face, stored, .32f + .46f * agreement));
    }

    // 四角各一个字节，低位从左下开始。采样面外一层的三格，区分遮挡和外露的倒角。
    internal static uint Corners(int[] blocks, int k, int du, int dv, int outward,
        int x, int y, int w, int h, int width, int height, bool edge)
    {
        int left = x > 0 ? -du : 0, right = x + w < width ? du : 0;
        int bottom = y > 0 ? -dv : 0, top = y + h < height ? dv : 0;
        uint Corner(int cell, int a, int b)
        {
            int front = cell + outward;
            bool sa = !edge && a != 0 && blocks[front + a] != 0;
            bool sb = !edge && b != 0 && blocks[front + b] != 0;
            if (sa && sb) return 118;
            bool diagonal = !edge && a != 0 && b != 0 && blocks[front + a + b] != 0;
            if (sa || sb) return diagonal ? 140u : 169u;
            if (diagonal) return 190;
            bool ea = a == 0 || blocks[cell + a] == 0;
            bool eb = b == 0 || blocks[cell + b] == 0;
            return ea && eb ? 255u : ea || eb ? 246u : 214u;
        }
        int across = (w - 1) * du, up = (h - 1) * dv;
        return Corner(k, left, bottom) | Corner(k + across, right, bottom) << 8 |
            Corner(k + across + up, right, top) << 16 | Corner(k + up, left, top) << 24;
    }

    internal readonly record struct Material(Vector3 Albedo, float Gloss, byte Steel);
    internal static Material[] Materials(Palette palette, VplFile? vpl)
    {
        var result = new Material[256];
        for (int i = 0; i < result.Length; i++)
        {
            bool team = i >= (vpl?.HouseStart ?? 16) && i <= (vpl?.HouseEnd ?? 31);
            var c = team || vpl == null ? palette.GetColor(i) : vpl.GetColor(i);
            var baseColor = new Vector3(c.R, c.G, c.B);
            float luma = Vector3.Dot(baseColor, new(.26f, .61f, .13f));
            float chroma = Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
            // 黑色橡胶和深缝的反光要弱。阵营涂装保留色相，压住大块纯色。
            float metal = Math.Clamp((luma - 25) / 68, 0, 1) * Math.Clamp(1.25f - chroma / 110, .2f, 1);
            // 按原始基色区分银灰装甲与彩漆。蓝灰钢板偏蓝约 24 级，不能只认纯灰。
            float neutral = Math.Clamp((48f - chroma) / 21f, 0, 1);
            float steel = team ? 0 : neutral * Math.Clamp((luma - 45f) / 32f, 0, 1);
            result[i] = new(Vector3.Lerp(baseColor, new Vector3(luma), team ? .27f : .46f),
                team ? .49f : .12f + .88f * metal, (byte)MathF.Round(255 * steel));
        }
        return result;
    }

}
#endif
