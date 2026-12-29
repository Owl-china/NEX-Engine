#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed partial class TemperateView
{
    // Set once before the first bake. A shared TemperateHd can serve both a match and the lab.
    private SkirmishMountains? _skirmishMountains;
    internal int SkirmishPeakCount { get; private set; }
    internal void UseSkirmishMountains(string climate, int strength, RangeFlightTerrain terrain, MapFile map,
        int peakLimit, int peakWidth)
    {
        if (!TemperatePack.Fourth) return;
        _skirmishMountains = SkirmishMountains.Load(climate, strength, LabRanges.Asset,
            peakLimit > 0 ? peakWidth : 0);
        if (_skirmishMountains == null || peakLimit <= 0) return;
        // Insert before scenery registration. Ore, structures, units and all later art remain above it.
        foreach (var site in SkirmishMountainSites.Find(terrain.World, map, _skirmishMountains.Peaks, peakLimit))
        {
            var peak = site.Peak;
            terrain.Place(site.Placement);
            int x = site.X - peak.Width/2;
            int y = site.Y - peak.Height/2;
            IndexSprite(_sprites,new Sprite(peak.Rgba,peak.Width,peak.Height,x,y));
            SkirmishPeakCount++;
        }
    }
}

// Project the four non-volcanic ranges of this climate onto a continuous rock material.
// 只有实际放下的完整山峰登记高度。平铺岩壁纹理不叠加山体，也不改动通行格。
internal sealed class SkirmishMountains
{
    private const int Width = 1024, Height = 512;
    private readonly byte[] _pixels = new byte[Width * Height * 4];
    internal float Strength { get; }
    private SkirmishMountains(int strength) => Strength = Math.Clamp(strength, 0, 100) * .01f;

    internal readonly List<SkirmishMountainPeak> Peaks = new(4);

    internal static SkirmishMountains? Load(string climate, int strength, Func<string, string> asset, int peakWidth = 0)
    {
        int first = climate switch { "sno" => 0, "tem" => 4, "des" => 8, _ => -1 };
        if (first < 0 || strength <= 0) return null;
        var peaks = new List<(int Width, byte[] Pixels)>(4);
        SkirmishMountains? result = null;
        for (int i = first; i < first + 4; i++)
        {
            try
            {
                // The small BC7 silhouettes retain a full hill silhouette even at the lowest preset.
                var mountain = new MountainAsset(i, asset);
                if (mountain.Vents.Length != 0) continue;
                int w = mountain.PreviewWidth, h = mountain.PreviewHeight;
                var rgba = mountain.ReadPreview();
                result ??= new SkirmishMountains(strength);
                if (peakWidth > 0)
                {
                    int basis=Math.Clamp(peakWidth,56,160);
                    for(int step=4;step<=6;step++)
                    {
                        int size=basis*step/4;
                        result.Peaks.Add(new SkirmishMountainPeak(mountain,rgba,size));
                        if(size>=160) break;
                    }
                }
                ProjectRelief(rgba, mountain);
                peaks.Add((w, rgba));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Missing optional art leaves the other ranges available.
            }
        }
        if (result == null) return null;
        // Fixed staggering, independent of game RNG. A peak can wrap across all four atlas edges.
        for (int j = 0; j < 8; j++)
        for (int i = 0; i < 8; i++)
        {
            var peak = peaks[(i + j * 3 + (i * j >> 1)) % peaks.Count];
            result.Stamp(i * 128 + (j % 2) * 64, j * 64 + (i * 13 + j * 7) % 23, peak.Width, peak.Pixels);
        }
        return result;
    }

    // Same 8.125 world pixels/sample and 1/64 height units as RangeFlightTerrain.
    // Rasterize each DEM column back to front so the visible hillside wins at overhangs.
    private static void ProjectRelief(byte[] rgba, MountainAsset mountain)
    {
        int w = mountain.PreviewWidth, h = mountain.PreviewHeight;
        int left = mountain.Left, top = mountain.Top;
        Span<float> heights = stackalloc float[h];
        for (int x = 0; x < w; x++)
        {
            heights.Clear();
            float u = (left + 4 * x + 2) / MountainAsset.Spacing + MountainAsset.Center;
            int col = Math.Clamp((int)u, 0, MountainAsset.Size - 2);
            float t = Math.Clamp(u - col, 0, 1);
            float prev = 0, prevY = 0;
            for (int row = 0; row < MountainAsset.Size; row++)
            {
                int k = row * MountainAsset.Size + col;
                float z = float.Lerp(mountain.Elevation(k), mountain.Elevation(k+1), t);
                float y = ((row - MountainAsset.Center) * (MountainAsset.Spacing * .5f) - MountainAsset.Projection * z - top - 2) * .25f;
                if (row > 0 && y > prevY)
                {
                    for (int j = Math.Max(0, (int)MathF.Ceiling(prevY)); j < h && j < y; j++)
                        heights[j] = float.Lerp(prev, z, (j - prevY) / (y - prevY));
                }
                prev = z;
                prevY = y;
            }
            for (int j = 0; j < h; j++)
            {
                int p = 4 * (j * w + x) + 3;
                rgba[p] = (byte)(rgba[p] * Math.Clamp(heights[j] / 335f, 0, 1));
            }
        }
    }

    private static int Offset(int x, int y) => (((y & (Height-1)) * Width) + (x & (Width-1))) * 4;

    private void Stamp(int x, int y, int w, byte[] rgba)
    {
        int h = rgba.Length / (w * 4);
        for (int j = 0; j < h; j++)
        for (int i = 0; i < w; i++)
        {
            int p = (j * w + i) * 4;
            int q = Offset(x + i, y + j);
            if (rgba[p+3] > _pixels[q+3]) rgba.AsSpan(p, 4).CopyTo(_pixels.AsSpan(q, 4));
        }
    }

    private Vector4 At(int x, int y)
    {
        int p = Offset(x, y);
        return new(_pixels[p], _pixels[p+1], _pixels[p+2], _pixels[p+3] / 255f);
    }

    internal Vector4 Sample(float x, float y)
    {
        // Two mountain texels per world pixel, anchored to pixel centres across all zoom levels.
        x = x * 2 - .5f;
        y = y * 2 - .5f;
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        return Vector4.Lerp(Vector4.Lerp(At(i, j), At(i+1, j), x-i),
            Vector4.Lerp(At(i, j+1), At(i+1, j+1), x-i), y-j);
    }
}
#endif
