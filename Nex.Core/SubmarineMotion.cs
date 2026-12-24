#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public static class SubmarineMotion
{
    // 水线附近取一片水域的平均值，跨格时不会随海底单点突变。
    public static float DepthFactor(WaterDepthMap map, Vector2 position)
    {
        float sum = 0;
        for (int i = -2; i <= 2; i++)
        for (int j = -2; j <= 2; j++)
            sum += map.DepthAt(position.X + .43f * i, position.Y + .43f * j);
        float t = Math.Clamp((sum / 25 - 3.2f) / 8.4f, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // 只影响可见姿态。索敌、移动和 X 键反向仍由 Unit 控制。
    public static ShipMotion Apply(ShipMotion wave, float depth, float bottom, bool diving)
    {
        float response = float.Lerp(1, .055f, depth);
        float trim = (diving ? -.22f : .27f) * MathF.Sqrt(MathF.Max(0, MathF.Sin(MathF.PI * depth)));
        return wave with
        {
            Heave = wave.Heave * response - .07f - depth * (.65f + .78f * bottom),
            Pitch = wave.Pitch * response + trim, Roll = wave.Roll * response,
            Surge = wave.Surge * response, Sway = wave.Sway * response
        };
    }

    public static bool CrossedSurface(float previous, float current, bool diving) =>
        diving ? previous > -.22f && current <= -.22f : previous < -.40f && current >= -.40f;
}
#endif
