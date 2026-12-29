#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

// Generation is independent of rendering and combat RNG. Only original deposits
// can seed adjacent cells, so a vein cannot expand across the whole map.
internal sealed class MineralCycleRules
{
    internal readonly record struct Species(int Capacity, int Gain, double Growth, double Spread,
        int SeedAmount, double DormantSeconds, double Threshold);
    internal readonly Species Ore, Gems;
    internal readonly double Period;
    internal readonly int Radius, TreeRadius, TreeAmount, Seed;
    internal readonly bool Trees, TreeGems, Enabled;

    internal MineralCycleRules(BattleRules rules)
    {
        var r = rules.Row("NexMineralGrowth");
        var map = rules.Row("NexMineralMap");
        Enabled = r.Has("Enabled", true);
        Period = r.Number("CycleSeconds", 15, .5, 3600);
        Seed = r.Int("Seed", 2741);
        Radius = r.Int("SpreadRadius", 1, 0, 8);
        Trees = r.Has("Trees", true);
        TreeGems = r.Has("TreeGems");
        TreeRadius = r.Int("TreeRadius", 3, 1, 12);
        TreeAmount = r.Int("TreeAmount", 5, 0, 100000);
        Ore = Read("Ore", GameWorld.OrePerCell, 180);
        Gems = Read("Gems", GameWorld.OrePerCell * 2, 0);

        Species Read(string kind, int capacity, int delay)
        {
            var source = rules.Row(rules.Economy[kind]);
            return new(map.Int(kind+"PerCell", capacity, 1, 100000),
                r.Int(kind+"Gain", 1, 0, 100000),
                r.Number(kind+"Chance", source.Number("GrowthPercentage", 0, 0, 1), 0, 1),
                r.Number(kind+"Spread", source.Number("SpreadPercentage", 0, 0, 1), 0, 1),
                r.Int(kind+"SeedAmount", 3, 1, 100000),
                r.Number(kind+"RegrowSeconds", delay, 0, 86400),
                r.Number(kind+"SpreadThreshold", 1, 0, 1));
        }
    }
}

public sealed partial class GameWorld
{
    // Original map deposits retain their species even when the last bale is taken.
    // They are not exposed as active ore or harvester targets while dormant.
    private readonly Dictionary<int, bool> _veins = new();
    private readonly Dictionary<int, double> _exhausted = new();
    private readonly HashSet<int> _oreTrees = new();
    private readonly List<int> _mineralKeys = new();
    private double _mineralClock, _mineralTime;
    private uint _mineralEpoch;

    public bool IsOreTree(int x, int y) => IsInside(x,y) && _oreTrees.Contains(CellKey(x,y));

    public void RegisterOreTree(int x, int y)
    {
        if (!IsInside(x,y)) return;
        int key = CellKey(x,y);
        _oreTrees.Add(key);
        PlaceMineral(key, false, 0, true);
    }

    private void PlaceMineral(int key, bool gem, int amount, bool source)
    {
        if (source)
        {
            if (amount > 0) _veins[key] = gem;
            else _veins.Remove(key);
        }
        _exhausted.Remove(key);
        if (amount > 0) _ore[key] = amount;
        else _ore.Remove(key);
        if (gem && amount > 0) _gemOreCells.Add(key);
        else _gemOreCells.Remove(key);
    }

    private void AdvanceMinerals(float dt, MineralCycleRules r)
    {
        if (!r.Enabled || dt <= 0 || (_ore.Count == 0 && _exhausted.Count == 0 && _oreTrees.Count == 0)) return;
        _mineralTime += dt;
        _mineralClock += dt;
        while (_mineralClock >= r.Period)
        {
            _mineralClock -= r.Period;
            _mineralEpoch++;
            MineralCycle(r);
        }
    }

    private void MineralCycle(MineralCycleRules r)
    {
        // A snapshot keeps a new neighbour from growing again on its creation tick.
        _mineralKeys.Clear();
        _mineralKeys.AddRange(_ore.Keys);
        foreach (int key in _mineralKeys)
        {
            bool gem = _gemOreCells.Contains(key);
            var s = gem ? r.Gems : r.Ore;
            int current = _ore[key];
            if (current < s.Capacity && s.Gain > 0 && s.Growth > 0 &&
                Fraction(key, 1) < s.Growth && Viable(key))
                _ore[key] = Math.Min(s.Capacity, current + s.Gain);
            if (r.Radius > 0 && s.Spread > 0 && current >= s.Capacity * s.Threshold &&
                _veins.ContainsKey(key) && Fraction(key, 2) < s.Spread && Viable(key))
                SeedNear(key, r.Radius, gem, s.SeedAmount, s.Capacity, false);
        }
        _mineralKeys.Clear();
        foreach (var (key, when) in _exhausted)
        {
            var s = _veins[key] ? r.Gems : r.Ore;
            if (s.DormantSeconds > 0 && _mineralTime - _mineralClock - when >= s.DormantSeconds && Viable(key))
                _mineralKeys.Add(key);
        }
        foreach (int key in _mineralKeys)
        {
            bool gem = _veins[key];
            var s = gem ? r.Gems : r.Ore;
            PlaceMineral(key, gem, Math.Min(s.SeedAmount, s.Capacity), false);
        }
        if (r.Trees && r.TreeAmount > 0)
            foreach (int tree in _oreTrees)
                SeedNear(tree, r.TreeRadius, r.TreeGems, r.TreeAmount,
                    r.TreeGems ? r.Gems.Capacity : r.Ore.Capacity, true);

        double Fraction(int key, uint stream) => MineralHash(key, r.Seed, stream) / 4294967296d;
    }

    // Fixed integer mixing makes results independent of machine, FPS and camera.
    private uint MineralHash(int key, int seed, uint stream)
    {
        unchecked
        {
            uint n = (uint)key * 0x9E3779B9u + (uint)seed + _mineralEpoch * 0x85ebca6bu + stream * 0xc2b2ae35u;
            n ^= n >> 16; n *= 0x7feb352du; n ^= n >> 15; n *= 0x846ca68bu;
            return n ^ (n >> 16);
        }
    }

    private bool Viable(int key) => !_oreTrees.Contains(key) &&
        TerrainAt(key % Width, key / Width) == TerrainType.Clear &&
        !IsOccupied(key % Width, key / Width) && IsPassable(key % Width, key / Width);

    private void SeedNear(int key, int radius, bool gem, int amount, int capacity, bool enrich)
    {
        int x = key % Width, y = key / Width, side = 2 * radius + 1, area = side * side;
        int offset = (int)(MineralHash(key, 0, 3) % (uint)area);
        for (int i = 0; i < area; i++)
        {
            int n = (i + offset) % area, dx = n % side - radius, dy = n / side - radius;
            if ((dx == 0 && dy == 0) || Math.Abs(dx) + Math.Abs(dy) > radius || !IsInside(x+dx,y+dy)) continue;
            int next = CellKey(x+dx,y+dy);
            int current = _ore.GetValueOrDefault(next);
            if (_exhausted.ContainsKey(next) || current >= capacity ||
                (current > 0 && (!enrich || _gemOreCells.Contains(next) != gem)) || !Viable(next)) continue;
            PlaceMineral(next, gem, Math.Min(capacity, current + amount), false);
            return;
        }
    }
}
#endif
