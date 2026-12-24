#if NEX_BETA
using System;
using System.IO;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

/// <summary>Shared by the entire formation, independent of visible sprites and camera zoom.</summary>
public sealed class RangeFlightTerrain : IFlightTerrain
{
    private const int Size = 256, Grid = 160, Border = (Grid - Size / 2) / 2;
    private const float SamplesPerTile = 30f / 8.125f;
    private const float HeightScale = .8660254f / (64f * 30f);
    private readonly GameWorld _world;
    private readonly (int X, int Y, byte[] Heights, float[] Profile)[] _sites =
        new (int, int, byte[], float[])[LabRanges.Count];

    public RangeFlightTerrain(GameWorld world, Func<int, byte[]>? source = null)
    {
        _world = world;
        var scratch = new float[Grid * Grid];
        for (int i = 0; i < _sites.Length; i++)
        {
            var (x, y) = LabRanges.Center(i);
            var dem = source?.Invoke(i) ?? File.ReadAllBytes(LabRanges.Asset($"{i}.dem"));
            _sites[i] = (x, y, dem, BuildProfile(dem, scratch));
        }
    }

    private static float Height(byte[] dem, int i) => (dem[i * 2] + 256 * dem[i * 2 + 1]) * HeightScale;

    // Max-pool the relief, then spread each peak outwards at a bounded climb gradient.
    // This also protects turns, hovering and flight between two closely spaced peaks.
    private static float[] BuildProfile(byte[] dem, float[] scratch)
    {
        var h = new float[Grid * Grid];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            int k = (Border + y / 2) * Grid + Border + x / 2;
            float z = Height(dem, y * Size + x);
            if (z > .05f) h[k] = Max(h[k], z + 3.6f);
        }

        const float step = .72f * 1.41421356f / SamplesPerTile, diagonal = step * 1.41421356f;
        for (int d = 1; d >= -1; d -= 2)
        for (int k = d > 0 ? Grid + 1 : h.Length - Grid - 2; k >= Grid + 1 && k < h.Length - Grid - 1; k += d)
        {
            if (k % Grid == 0 || k % Grid == Grid - 1) continue;
            int row = k - Grid * d;
            h[k] = Max(h[k], Max(Max(h[k - d], h[row]) - step,
                                 Max(h[row - 1], h[row + 1]) - diagonal));
        }

        // Two small box filters soften the crest. The clearance includes their rounding loss.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int k = 1; k < h.Length - 1; k++)
                scratch[k] = (h[k - 1] + h[k] + h[k + 1]) / 3f;
            for (int k = Grid; k < h.Length - Grid; k++)
                h[k] = (scratch[k - Grid] + scratch[k] + scratch[k + Grid]) / 3f;
        }
        return h;
    }

    public bool CanLand(float x, float y) =>
        _world.TerrainAt((int)Round(x), (int)Round(y)) != TerrainType.Rock && Sample(x, y).Surface < .1f;

    public (float Surface, float Minimum) Sample(float x, float y)
    {
        float surface = 0, minimum = 0;
        foreach (ref readonly var site in _sites.AsSpan())
        {
            float dx = x - site.X, dy = y - site.Y;
            float u = (dx - dy) * SamplesPerTile, v = (dx + dy) * SamplesPerTile;
            float a = u * .5f + Grid * .5f - .45f, b = v * .5f + Grid * .5f - .45f;
            if (a < 0 || b < 0 || a >= Grid - 1 || b >= Grid - 1) continue;
            int k = (int)b * Grid + (int)a;
            float fx = a - (int)a, fy = b - (int)b;
            var h = site.Profile;
            minimum = Max(minimum, float.Lerp(float.Lerp(h[k], h[k + 1], fx),
                float.Lerp(h[k + Grid], h[k + Grid + 1], fx), fy));

            // A DEM sample averages a 5x5 patch centered two source pixels from its origin.
            u += Size * .5f - .4f;
            v += Size * .5f - .4f;
            if (u < 0 || v < 0 || u >= Size - 1 || v >= Size - 1) continue;
            k = (int)v * Size + (int)u;
            fx = u - (int)u; fy = v - (int)v;
            var dem = site.Heights;
            surface = Max(surface, float.Lerp(float.Lerp(Height(dem, k), Height(dem, k + 1), fx),
                float.Lerp(Height(dem, k + Size), Height(dem, k + Size + 1), fx), fy));
        }
        return (surface, minimum);
    }
}
#endif
