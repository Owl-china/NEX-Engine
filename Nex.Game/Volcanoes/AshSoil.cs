#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;

namespace Nex.App;

// 落灰、玄武岩板与硫华均锚定在地图投影平面。各档共享同一地貌与裂隙。
internal sealed class AshSoil
{
    const int Width = 1024, Height = Width / 2;
    readonly Vector3[] bed = new Vector3[Width * Height];
    readonly float[] dust;
    readonly int scale;
    readonly uint salt;

    internal AshSoil(GraphicsQuality quality, int seed)
    {
        salt = unchecked((uint)seed);
        scale = quality.TerrainFactor;
        dust = new float[256 * 128 * scale * scale];
        float grit = quality.FieldDetail ? 10 : quality.VolcanicAshDetail ? 8 : 5;
        for (int i = 0; i < dust.Length; i++)
            dust[i] = Noise(i, 0, 551) * grit;

        Parallel.For(0, Height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, j =>
        {
            for (int i = 0; i < Width; i++)
                bed[i + j * Width] = Bake(i, 2 * j);
        });
        if (quality.CoverPercent > 0) Scatter(quality.CoverPercent);
    }

    uint Hash(int x, int y, int layer)
    {
        unchecked
        {
            uint h = salt ^ (uint)x * 0x9e3779b9u ^ (uint)y * 0x68bc21ebu ^ (uint)layer * 0x85ebca6bu;
            h = (h ^ (h >> 16)) * 0x7feb352du;
            h = (h ^ (h >> 15)) * 0x846ca68bu;
            return h ^ (h >> 16);
        }
    }

    float Noise(int x, int y, int layer) => (Hash(x, y, layer) & 65535) / 32767.5f - 1;
    static float Ease(float t) => t * t * (3 - 2 * t);
    static float Ramp(float t) => Ease(Math.Clamp(t, 0, 1));

    // 以同一周期环绕所有八度，包括扭曲后落在负坐标处的样点。
    float Field(float x, float y, int pitch, int layer)
    {
        x /= pitch;
        y /= pitch;
        int u = (int)MathF.Floor(x), v = (int)MathF.Floor(y), mask = Width / pitch - 1;
        int u0 = u & mask, u1 = (u + 1) & mask, v0 = v & mask, v1 = (v + 1) & mask;
        float a = Ease(x - u), b = Ease(y - v);
        return float.Lerp(
            float.Lerp(Noise(u0, v0, layer), Noise(u1, v0, layer), a),
            float.Lerp(Noise(u0, v1, layer), Noise(u1, v1, layer), a), b);
    }

    // 只在薄灰层下露出断续裂隙。相邻岩板的边缘略高，缝中为深色玄武岩。
    float Fissure(float x, float y)
    {
        int a = (int)MathF.Floor(x / 32), b = (int)MathF.Floor(y / 32);
        float near = float.MaxValue, next = float.MaxValue;
        for (int j = b - 1; j <= b + 1; j++)
        for (int i = a - 1; i <= a + 1; i++)
        {
            uint h = Hash(i & 31, j & 31, 773);
            float dx = x - (32 * i + 5 + (h & 255) * .086f);
            float dy = y - (32 * j + 5 + ((h >> 8) & 255) * .086f);
            float d = dx * dx + dy * dy;
            next = MathF.Min(next, MathF.Max(near, d));
            near = MathF.Min(near, d);
        }
        float gap = MathF.Sqrt(next) - MathF.Sqrt(near);
        return 8 * Ramp(1 - gap / 5) - 44 * Ramp(1 - gap / 2.5f);
    }

    Vector3 Bake(int x, int y)
    {
        float grain = Noise(x, y, 32);
        float grit = Field(x, y, 4, 12);
        float u = x + 21 * Field(x, y, 64, 8) + 4 * Field(x, y, 16, 9) + 1.2f * grit;
        float v = y + 18 * Field(x, y, 64, 19) + 3 * Field(x, y, 8, 25) + .65f * grain;
        float cloud = Field(u, v, 128, 1);
        float ash = Field(u, v, 32, 2);
        float shard = Field(u, v, 8, 3);
        float exposed = Ramp((Field(u, v, 64, 5) - .32f + .24f * shard) * 2.3f);
        float luma = 10 * cloud + 8 * ash + 6 * shard + 6 * grit + 7 * grain;
        if (exposed > 0)
            luma += exposed * (Fissure(x + .21f * (u - x), y + .24f * (v - y)) - 6 + 5 * grit);

        // 硫华集中在局部风化带，随灰粒由暗锈褐色过渡到赭黄。
        float sulfur = Ramp((Field(u, 2 * v, 64, 6) + .26f * ash + .15f * grit + .12f * grain - .6f) * 2.7f);
        return new Vector3(92, 81, 83) + new Vector3(luma)
            + new Vector3(6, 1, -5) * (ash + .4f * grit)
            + new Vector3(45, 21, -11) * sulfur;
    }

    void Scatter(int amount)
    {
        // 同一组碎砾位置随画质增加密度，跨图集边缘写回另一侧。
        for (int i = 0; i < 16 * amount; i++)
        {
            uint h = Hash(i, 0, 145);
            int x = (int)(h & 1023), y = (int)((h >> 10) & 511);
            float r = .8f + 2.4f * MathF.Pow((h >> 19) / 8192f, 4);
            float tilt = Noise(i, 0, 9) * .6f;
            for (int j = -2; j <= 3; j++)
            for (int k = -4; k <= 5; k++)
            {
                float a = (k + tilt * j) / r, b = 1.65f * j / r;
                float shadow = Ramp(1.6f - (a - .46f) * (a - .46f) - (b - .52f) * (b - .52f));
                float face = Ramp(1.5f - a * a - b * b + .2f * Noise(k, j, i));
                ref var c = ref bed[((x + k) & (Width - 1)) + ((y + j) & (Height - 1)) * Width];
                c = Vector3.Lerp(c * (1 - .35f * shadow), c * (.84f - .20f * a - .26f * b), face);
            }
        }
    }

    internal Vector3 Sample(float x, float y)
    {
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        int a = i & (Width - 1), b = (i + 1) & (Width - 1);
        int p = (j & (Height - 1)) * Width, q = ((j + 1) & (Height - 1)) * Width;
        var color = Vector3.Lerp(Vector3.Lerp(bed[p + a], bed[p + b], x - i),
                                 Vector3.Lerp(bed[q + a], bed[q + b], x - i), y - j);
        int sx = (int)MathF.Floor(x * scale) & (256 * scale - 1);
        int sy = (int)MathF.Floor(y * scale) & (128 * scale - 1);
        return Vector3.Clamp(color + new Vector3(dust[sy * 256 * scale + sx]), Vector3.Zero, new Vector3(255));
    }
}
#endif
