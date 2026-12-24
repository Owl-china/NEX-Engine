#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    // UpdateFleet 写完后，水面投影线程只读本帧的可见艇与波源。
    private readonly record struct Source(Vector2 Center, Vector2 Pulse, Vector2 Forward, float Radius, float Power);
    private readonly List<Source> _submarines = new();

    public void ClearSubmarines() => _submarines.Clear();

    public void RegisterSubmarine(Vector2 center, Vector2 pulse, Vector2 forward, float age, float strength)
    {
        float power = age is >= 0 and < 2.35f ? Saturate(age * 6) * MathF.Exp(-age * 1.03f) * strength : 0;
        _submarines.Add(new(center, pulse, forward, .24f + age * 1.32f, power));
    }

    private int NearbySubmarines(int x, int y, Span<int> indices)
    {
        var mid = new Vector2(x + .5f, y + .5f);
        int count = 0;
        for (int i = 0; i < _submarines.Count && count < indices.Length; i++)
        {
            var s = _submarines[i];
            if (Vector2.DistanceSquared(mid, s.Center) < 25 ||
                (s.Power > 0 && Vector2.DistanceSquared(mid, s.Pulse) < 49))
                indices[count++] = i;
        }
        return count;
    }

    private (float Lift, float Foam, float Light, float Halo) Disturbance(Vector2 point, ReadOnlySpan<int> nearby, float noise)
    {
        float lift = 0, foam = 0, light = 0, halo = 0;
        foreach (int index in nearby)
        {
            var s = _submarines[index];
            halo = MathF.Max(halo, Saturate((16 - Vector2.DistanceSquared(point, s.Center)) / 12));
            if (s.Power <= 0) continue;
            var v = point - s.Pulse;
            float a = Vector2.Dot(v, s.Forward);
            float b = v.X * s.Forward.Y - v.Y * s.Forward.X;
            float d = MathF.Sqrt(a * a * .61f + b * b) + .034f * MathF.Sin(10 * a + 4 * b) + noise * .08f;
            float q = (d - s.Radius) * 8;
            if (q < -8 || q > 4) continue;
            float crest = MathF.Exp(-q * q * .76f);
            float trough = MathF.Exp(-.58f * (q + 1.69f) * (q + 1.69f));
            float secondary = MathF.Exp(-.57f * (q + 3.7f) * (q + 3.7f));
            float cap = crest * Saturate(.69f + noise * 1.7f);
            lift += s.Power * (crest - .49f * trough + .30f * secondary) * .158f;
            foam = MathF.Max(foam, s.Power * (cap + .27f * secondary));
            light += s.Power * (crest * 43 - trough * 16 + secondary * 15);
        }
        return (Math.Clamp(lift, -.2f, .3f), foam, light, halo);
    }

    private static uint Refract(uint color, Vector2 point, float depth, float t, float shift, float halo)
    {
        float window = halo * Smooth((9 - depth) / 6);
        if (window > 0)
        {
            float x = point.X, y = point.Y;
            float band = MathF.Sin(12 * x + 2 * y + 1.6f * MathF.Sin(8 * y + t) + t * .74f)
                       + MathF.Sin(12 * y - 5 * x + 1.5f * MathF.Sin(7 * x - t * .8f) - t * .6f);
            shift += window * (MathF.Exp(-8 * band * band) * 22 + MathF.Sin(x * 3 + y * 1.65f + t * .64f) * 4);
        }
        else if (shift == 0) return color;
        return Pack((color & 255) + .68f * shift, ((color >> 8) & 255) + shift + window * 9,
            (color >> 16) + shift + window * 5);
    }
}
#endif
