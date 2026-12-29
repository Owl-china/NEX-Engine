#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

internal sealed record MountainFlightRules
{
    internal float Clearance { get; init; } = 3.6f;
    internal float Gradient { get; init; } = .72f;
    internal float LandingHeight { get; init; } = .10f;
    internal float ProfileThreshold { get; init; } = .05f;

    internal MountainFlightRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("MountainFlight", out var section)) return this;
        float Read(string key, float fallback, float lo, float hi) =>
            float.TryParse(section.GetValueOrDefault(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                && float.IsFinite(f) ? Math.Clamp(f, lo, hi) : fallback;
        return this with
        {
            Clearance = Read(nameof(Clearance), Clearance, 1f, 8f),
            Gradient = Read(nameof(Gradient), Gradient, .35f, .8f),
            LandingHeight = Read(nameof(LandingHeight), LandingHeight, 0, 1f),
            ProfileThreshold = Read(nameof(ProfileThreshold), ProfileThreshold, 0, .25f)
        };
    }
}

/// <summary>本局实际放置的山峰。相同素材和比例共享净空场，不持有纹理或地图的固定坐标。</summary>
public sealed class RangeFlightTerrain : IFlightTerrain
{
    private const int Size = MountainAsset.Size;
    private const float SamplesPerTile = 30f / MountainAsset.Spacing;
    private readonly MountainFlightRules _rules;
    private readonly Dictionary<(MountainAsset,float,float), Approach> _profiles = new();
    private sealed record Entry(MountainPlacement Site, Approach Profile);
    private readonly List<Entry> _sites = new();
    // 每个查询块覆盖 8×8 格。只在摆放时建索引，边界按整个净空场计算，包含山脚外的爬升坡。
    private const int Shift = 3;
    private readonly int _columns;
    private readonly List<Entry>?[] _blocks;
    internal GameWorld World { get; }
    internal int Count => _sites.Count;
    internal MountainPlacement this[int index] => _sites[index].Site;
    internal int ProfileCount => _profiles.Count;

    public RangeFlightTerrain(GameWorld world) : this(world, new MountainFlightRules()) { }

    internal RangeFlightTerrain(GameWorld world, MountainFlightRules rules)
    {
        World = world;
        _rules = rules;
        _columns = ((world.Width - 1) >> Shift) + 1;
        _blocks = new List<Entry>?[_columns * (((world.Height - 1) >> Shift) + 1)];
    }

    internal void Place(MountainPlacement site)
    {
        if (!(site.ScaleX > 0 && site.ScaleY > 0 && float.IsFinite(site.ScaleX) && float.IsFinite(site.ScaleY)
              && float.IsFinite(site.X) && float.IsFinite(site.Y)))
            throw new ArgumentOutOfRangeException(nameof(site));
        var key = (site.Asset, site.ScaleX, site.ScaleY);
        if (!_profiles.TryGetValue(key, out var profile))
            _profiles.Add(key, profile = new Approach(site, _rules));
        var entry = new Entry(site,profile);
        _sites.Add(entry);
        float radius = profile.Radius;
        int x0 = Math.Max(0, (int)Floor(site.X - radius)) >> Shift;
        int y0 = Math.Max(0, (int)Floor(site.Y - radius)) >> Shift;
        int x1 = Math.Min(World.Width-1, (int)Ceiling(site.X + radius)) >> Shift;
        int y1 = Math.Min(World.Height-1, (int)Ceiling(site.Y + radius)) >> Shift;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
            (_blocks[y*_columns+x] ??= new()).Add(entry);
        // 空场景、仅加载纹理的地图不安装避障器。首座山同时通知此前已出生的飞行器。
        if (_sites.Count == 1) World.SetFlightTerrain(this);
    }

    // 与原始 1:1 模型同一采样间距。先缩放几何，再按世界距离外扩，安全净空不随缩略图缩小。
    private sealed class Approach
    {
        private readonly float[] _height;
        private readonly int _grid;
        internal float Radius => _grid / SamplesPerTile;

        internal Approach(MountainPlacement site, MountainFlightRules rules)
        {
            float step = rules.Gradient * MathF.Sqrt(2) / SamplesPerTile, diagonal = step * MathF.Sqrt(2);
            Span<int> col = stackalloc int[Size], row = stackalloc int[Size];
            for (int i = 0; i < Size; i++)
            {
                col[i] = (int)Floor((i - Size / 2) * (.5f * site.ScaleX));
                row[i] = (int)Floor((i - Size / 2) * (.5f * site.ScaleY));
            }
            // 低爬升率或高净空也要有完整的进出坡，不在固定矩形边界截断。
            float reach = Max(-col[0], -row[0]);
            float gain = site.ScaleY / 30f;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float z = site.Asset.Projected(y * Size + x) * gain;
                if (z > rules.ProfileThreshold)
                    reach = Max(reach, Max(Abs(col[x]), Abs(row[y])) + (z + rules.Clearance) / step);
            }
            int half = checked((int)Ceiling(reach) + 4);
            int grid = _grid = checked(half * 2);
            var h = _height = new float[checked(grid * grid)];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float z = site.Asset.Projected(y * Size + x) * gain;
                if (z <= rules.ProfileThreshold) continue;
                int k = (half + row[y]) * grid + half + col[x];
                h[k] = Max(h[k], z + rules.Clearance);
            }
            for (int d = 1; d >= -1; d -= 2)
            for (int k = d > 0 ? grid + 1 : h.Length - grid - 2; k >= grid + 1 && k < h.Length - grid - 1; k += d)
            {
                if (k % grid == 0 || k % grid == grid - 1) continue;
                int previous = k - grid * d;
                h[k] = Max(h[k], Max(Max(h[k - d], h[previous]) - step,
                                     Max(h[previous - 1], h[previous + 1]) - diagonal));
            }
            // 仍使用两次 3×3 平滑。外圈留白，保证进出净空场连续。
            var scratch = new float[h.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int k = 1; k < h.Length - 1; k++)
                    scratch[k] = (h[k - 1] + h[k] + h[k + 1]) / 3f;
                for (int k = grid; k < h.Length - grid; k++)
                    h[k] = (scratch[k - grid] + scratch[k] + scratch[k + grid]) / 3f;
            }
        }

        internal bool TrySample(float u, float v, out float minimum)
        {
            float a = u * .5f + _grid * .5f - .45f, b = v * .5f + _grid * .5f - .45f;
            minimum = 0;
            if (a < 0 || b < 0 || a >= _grid - 1 || b >= _grid - 1) return false;
            int k = (int)b * _grid + (int)a;
            float fx = a - (int)a, fy = b - (int)b;
            var h = _height;
            minimum = float.Lerp(float.Lerp(h[k], h[k + 1], fx),
                float.Lerp(h[k + _grid], h[k + _grid + 1], fx), fy);
            return true;
        }
    }

    public bool CanLand(float x, float y)
    {
        if (World.TerrainAt((int)Floor(x), (int)Floor(y)) == TerrainType.Rock) return false;
        float h = Sample(x, y).Surface;
        return h == 0 || h < _rules.LandingHeight;
    }

    public (float Surface, float Minimum) Sample(float x, float y)
    {
        var candidates = _sites;
        if (x >= 0 && x < World.Width && y >= 0 && y < World.Height)
        {
            candidates = _blocks[((int)y >> Shift)*_columns + ((int)x >> Shift)];
            if (candidates == null) return default;
        }
        float surface = 0, minimum = 0;
        foreach (var (site, profile) in candidates)
        {
            float dx = x - site.X, dy = y - site.Y;
            float u = (dx - dy) * SamplesPerTile, v = (dx + dy) * SamplesPerTile;
            if (!profile.TrySample(u, v, out var safe)) continue;
            minimum = Max(minimum, safe);
            surface = Max(surface, site.Asset.Surface(u / site.ScaleX, v / site.ScaleY) * site.ScaleY);
        }
        return (surface, minimum);
    }
}

public sealed partial class Ra2Game
{
    private MountainFlightRules _mountainFlight = new();
    private RangeFlightTerrain MountainTerrain =>
        _world.FlightTerrain as RangeFlightTerrain ?? new RangeFlightTerrain(_world, _mountainFlight);
}
#endif
