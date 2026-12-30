#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>Map mineral import. Never add packed minerals to the static decoration list.</summary>
internal sealed class MineralMap
{
    // Zero-based declaration order in the reference [OverlayTypes], not its sparse INI keys.
    const string DefaultOre = "102-121,127-166", DefaultGems = "27-38";
    enum Kind : byte { None, Ore, Gems }
    readonly Kind[] kinds = new Kind[256];
    readonly RuleRow settings;
    readonly int ore, gems, levels;

    internal MineralMap(RuleRow? row)
    {
        settings = row ?? new RuleRow(new Dictionary<string,string>());
        ore = settings.Int("OrePerCell",GameWorld.OrePerCell,1,100000);
        gems = settings.Int("GemsPerCell",GameWorld.OrePerCell*2,1,100000);
        levels = settings.Int("DensityLevels",12,1,256);
        SetIds("OreOverlayIds",DefaultOre,Kind.Ore);
        SetIds("GemOverlayIds",DefaultGems,Kind.Gems);
    }

    void SetIds(string key, string fallback, Kind kind)
    {
        bool Parse(string text)
        {
            if (text.Equals("none",StringComparison.OrdinalIgnoreCase)) return true;
            var ranges = new List<(int First,int Last)>();
            foreach (string part in text.Split(',',StringSplitOptions.TrimEntries))
            {
                string[] pair = part.Split('-');
                if (pair.Length > 2 || !byte.TryParse(pair[0],out byte first) ||
                    !byte.TryParse(pair[^1],out byte last) || first > last || last == 255) return false;
                ranges.Add((first,last));
            }
            foreach (var (first,last) in ranges)
                Array.Fill(kinds,kind,first,last-first+1);
            return true;
        }
        if (settings[key] is not {} value || !Parse(value)) Parse(fallback);
    }

    internal bool Restore(GameWorld world, MapFile map)
    {
        bool any = false;
        if (settings.Has("RegisterOreTrees",true))
            foreach (var item in map.Overlays)
                if (item.Name.StartsWith("TIBTRE",StringComparison.OrdinalIgnoreCase))
                    world.RegisterOreTree(item.X,item.Y);
        if (settings.Has("ReadOverlayPack",true) && PackedOverlay.Plane(map.OverlayPack) is {} types)
        {
            // A corrupt density layer must not lose the locations from a sound ID layer.
            var density = settings.Has("UseOverlayData",true) ? PackedOverlay.Plane(map.OverlayDataPack) : null;
            any = RestorePacked(world,map.Tiles,types,density);
        }

        // Named deposits (also used by generated scenarios) override a packed cell, never stack.
        if (!settings.Has("ReadNamedFields",true)) return any;
        foreach (var item in map.Overlays)
        {
            int x = item.X, y = item.Y;
            if (item.Name.StartsWith("TIBTRE",StringComparison.OrdinalIgnoreCase)) continue;
            if (item.Name.StartsWith("GEM",StringComparison.OrdinalIgnoreCase))
                any |= Place(world,x,y,Kind.Gems,null);
            else if (item.Name.StartsWith("TIB",StringComparison.OrdinalIgnoreCase))
                any |= Place(world,x,y,Kind.Ore,null);
        }
        return any;
    }

    internal bool RestorePacked(GameWorld world, IReadOnlyList<MapTileEntry> tiles, byte[] types, byte[]? density)
    {
        const int side = PackedOverlay.Row;
        if (types.Length != side*side) return false;
        if (density?.Length != types.Length) density = null;
        bool any = false;
        foreach (var tile in tiles)
        {
            int x = tile.X, y = tile.Y;
            if ((uint)x >= side || (uint)y >= side) continue;
            int index = y*side+x;
            if (kinds[types[index]] is Kind.None) continue;
            any |= Place(world,x,y,kinds[types[index]],density?[index]);
        }
        return any;
    }

    bool Place(GameWorld world, int x, int y, Kind kind, byte? frame)
    {
        if (!world.IsInside(x,y) || world.TerrainAt(x,y)!=TerrainType.Clear ||
            !world.IsPassable(x,y) || world.IsOccupied(x,y) || world.IsOreTree(x,y)) return false;
        int full = kind == Kind.Gems ? gems : ore;
        // Frame 0 is the sparsest visible deposit. Absence is represented by overlay ID 255.
        int amount = frame is {} f ? (full*Math.Min(f+1,levels)+levels-1)/levels : full;
        if (kind == Kind.Gems) world.AddGemField(x,y,0,amount);
        else world.AddOreField(x,y,0,amount);
        return true;
    }

    /// <summary>Seed empty maps and sparse skirmishes without replacing any authored deposits.</summary>
    internal void SeedStarterFields(GameWorld world, (int X,int Y) home, (int X,int Y) enemy, int footprint, bool skirmish)
    {
        // Count valid cells after both overlay layers have been merged. Stop as soon as
        // we have enough. A campaign with even one deposit keeps its original economy.
        int minimum = skirmish ? settings.Int("SkirmishMinCells",8,0,4096) : 0;
        int count = 0;
        foreach (var _ in world.OreCells())
            if (++count >= minimum) return;
        if (count == 0 && !settings.Has("FallbackIfEmpty",true)) return;

        int radius = settings.Int("FallbackRadius",4,0,12);
        int search = settings.Int("FallbackSearchRadius",14,footprint,64);
        bool Reserved((int X,int Y) origin,int x,int y) =>
            (uint)(x-origin.X)<footprint && (uint)(y-origin.Y)<footprint;
        void Seed((int X,int Y) origin)
        {
            // Flood locally from the base, excluding cliff jumps and disconnected shoreline islands.
            int cx = origin.X, cy = origin.Y;
            var visited = new HashSet<(int X,int Y)>();
            var open = new Queue<(int X,int Y)>();
            void Visit(int x,int y)
            {
                if (Math.Abs(x-cx)>search+radius || Math.Abs(y-cy)>search+radius ||
                    world.TerrainAt(x,y)!=TerrainType.Clear || !world.IsPassable(x,y) || !visited.Add((x,y))) return;
                open.Enqueue((x,y));
            }
            if (world.IsPassable(cx,cy)) Visit(cx,cy);
            else for (int i=0;i<footprint;i++)
            {
                Visit(cx+i,cy-1); Visit(cx+i,cy+footprint);
                Visit(cx-1,cy+i); Visit(cx+footprint,cy+i);
            }
            while (open.TryDequeue(out var cell))
            {
                int x=cell.X, y=cell.Y;
                if (world.CanStep(x,y,x-1,y)) Visit(x-1,y);
                if (world.CanStep(x,y,x+1,y)) Visit(x+1,y);
                if (world.CanStep(x,y,x,y-1)) Visit(x,y-1);
                if (world.CanStep(x,y,x,y+1)) Visit(x,y+1);
            }
            visited.RemoveWhere(p=>Reserved(home,p.X,p.Y) || Reserved(enemy,p.X,p.Y) ||
                world.IsOccupied(p.X,p.Y) || world.IsOreTree(p.X,p.Y) || world.OreAt(p.X,p.Y)>0);
            int best=0, bx=0, by=0, full=1+2*radius*(radius+1);
            // Prefer the nearest complete diamond. Keep a smaller valid patch on cramped maps.
            for(int r=footprint;r<=search && best<full;r++)
            for(int y=cy-r;y<=cy+r && best<full;y++)
            for(int x=cx-r;x<=cx+r && best<full;x++)
            {
                if ((Math.Abs(x-cx)!=r && Math.Abs(y-cy)!=r) || !visited.Contains((x,y))) continue;
                int score=0;
                for(int dy=-radius;dy<=radius;dy++)
                {
                    int half=radius-Math.Abs(dy);
                    for(int dx=-half;dx<=half;dx++)
                        if (visited.Contains((x+dx,y+dy))) score++;
                }
                if (score>best) { best=score; bx=x; by=y; }
            }
            if (best==0) return;
            foreach (var (x,y) in visited)
                if (Math.Abs(x-bx)+Math.Abs(y-by)<=radius) world.AddOreField(x,y,0,ore);
        }
        Seed(home);
        Seed(enemy);
    }
}
#endif
