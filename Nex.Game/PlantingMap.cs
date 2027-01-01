#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>先确定海滩与缓冲带，再决定阻挡格和可见物，避免留下不可见的树木障碍。</summary>
public sealed class PlantingMap
{
    private readonly int _size;
    private readonly byte[] _flags;
    private const byte Natural = 1, Coastal = 2, Reserved = 4, NearWater = 8, Bank = 16, Woods = 32,
        InlandSand = 64, RemainsGap = 128;

    public PlantingMap(int size)
    {
        _size = size;
        _flags = new byte[size * size];
    }

    private void Mark(int x, int y, int radius, byte flag)
    {
        int first = Math.Max(0, x-radius), last = Math.Min(_size-1, x+radius);
        for (int j = Math.Max(0, y-radius); j <= Math.Min(_size-1, y+radius); j++)
            for (int i = first; i <= last; i++)
                _flags[j * _size + i] |= flag;
    }

    public void Water(int x, int y)
    {
        // 水边的陆格是潮间带，连同它向内陆的一圈均留白，包括斜对角。
        Mark(x, y, 2, Coastal);
        Mark(x, y, 5, NearWater);
    }

    public void Beach(int x, int y)
    {
        Mark(x,y,1,Coastal);
        _flags[y*_size+x] |= Bank;
    }
    public bool CanDressBank(int x,int y) =>
        (_flags[y*_size+x] & (Natural|Bank)) != 0 &&
        (_flags[y*_size+x] & (Coastal|Reserved)) == Coastal;
    public void Woodland(int x,int y)
    {
        Mark(x,y,2,Woods);
        // 等距视角下，树干和仙人掌会遮住同一屏幕列后方的矮物件。
        Mark(x-1,y-1,0,RemainsGap);
        Mark(x-2,y-2,0,RemainsGap);
    }
    public bool InWoodland(int x,int y) => (_flags[y*_size+x] & Woods) != 0;

    // 综合试验场的林河、内湖、绿洲均在主海岸以南，东部两条水道为海湾。
    // 仅用于已经确认和水域相邻的岸格，避开河口与北部列岛。
    public static bool InlandBank(int u,int v) => v >= 60 && u < 208;
    public void Sand(int x, int y)
    {
        if ((_flags[y*_size+x] & NearWater) != 0) Beach(x,y);
        else _flags[y*_size+x] |= InlandSand;
    }

    public bool NearShore(int x,int y) => (_flags[y*_size+x] & NearWater) != 0;

    public bool CanScatterRemains(int x,int y)
    {
        byte cell = _flags[y*_size+x];
        return (cell & (Natural|InlandSand)) != 0 && (cell & (Coastal|Reserved|RemainsGap)) == 0;
    }

    public void ReserveRemains(int x,int y,int radius)
    {
        Reserve(x,y,radius);
        // 只给其他骨骸留间距，范围外的花草和岩石沿用原有密度。
        Mark(x,y,radius==2 ? 15 : 6,RemainsGap);
    }

    public static int RemainsRadius(char kind) => kind switch
    {
        'L' => 2,                         // 约 161 像素的棘龙骨架
        'F' or 'M' or 'O' => 1,           // 骆驼、人马、巨型沙蝎
        _ => 0
    };

    public static char PickRemains(bool nearWater,float roll,float pick)
    {
        // 鱼骨和人鱼只放在水边缓冲带以外的干地。人类和其他奇异品种单独选址。
        if (nearWater && roll < .012f) return pick < .20f ? 'K' : 'I';
        if (roll >= .0032f) return '\0';
        return "ABCDEFGH"[Math.Clamp((int)(pick*8),0,7)];
    }
    public void NaturalGround(int x, int y) => _flags[y*_size+x] |= Natural;
    public void Reserve(int x, int y, int radius) => Mark(x,y,radius,Reserved);
    public bool IsCoast(int x, int y) => (_flags[y*_size+x] & Coastal) != 0;
    public bool CanPlant(int x, int y) => (_flags[y*_size+x] & (Natural|Coastal|Reserved)) == Natural;

    // 与综合试验场的连续沙带共用边界。内陆干沙不属于海滩。
    public const double BeachEnd = 4.3;
    public static double ShoreDistance(double ground, double patch) => ground - .65 * patch;
}

public sealed partial class Ra2Game
{
    private PlantingMap? _planting;

    private void PreparePlanting()
    {
        _planting = null;
        if (_flatPerf) return;
        var zones = _planting = new PlantingMap(_mapSize);
        if (_map == null)
        {
            for (int y = 0; y < _mapSize; y++)
            for (int x = 0; x < _mapSize; x++)
            {
                if (_world.TerrainAt(x,y) == TerrainType.Water) zones.Water(x,y);
                else zones.NaturalGround(x,y);
            }
            return;
        }

        var sand = new List<(int X, int Y)>();
        foreach (var tile in _map.Tiles)
        {
            int x = tile.X, y = tile.Y;
            if ((uint)x >= _mapSize || (uint)y >= _mapSize) continue;
            if (_world.TerrainAt(x,y) == TerrainType.Water)
            {
                // 大片深海不必重复扩边。
                if (WaterNeighborMask(x,y) != 15 || _world.TerrainAt(x-1,y-1) != TerrainType.Water
                    || _world.TerrainAt(x-1,y+1) != TerrainType.Water || _world.TerrainAt(x+1,y-1) != TerrainType.Water
                    || _world.TerrainAt(x+1,y+1) != TerrainType.Water) zones.Water(x,y);
                continue;
            }
            if (InFrontier)
            {
                if (_inlet?.Reserved(x,y)==true || FrontierMap.AtBase(x,y) || FrontierMap.Downtown(x,y) ||
                    FrontierMap.DistanceFromVent(x,y)<19 || _world.TerrainAt(x,y)!=TerrainType.Clear)
                    zones.Reserve(x,y,0);
                else if (WaterNeighborMask(x,y)!=0) zones.Beach(x,y);
                else zones.NaturalGround(x,y);
                continue;
            }
            if (_weatherLab)
            {
                if (_earth!=null)
                {
                    if (WaterNeighborMask(x,y)!=0) zones.Beach(x,y);
                    else if (_earth.Cell(x,y)!=EarthMap.Biome.Ice) zones.NaturalGround(x,y);
                    continue;
                }
                double d = WeatherLabMap.Ground(x-y, x+y-2*WeatherLabMap.Center);
                if (d < 6 && PlantingMap.ShoreDistance(d, WeatherLabMap.Patch(x,y)) <= PlantingMap.BeachEnd)
                    zones.Beach(x,y);
                else zones.NaturalGround(x,y);
                continue;
            }
            var catalog = _mapTileCatalog;
            if (_theaterFallback || catalog == null || !catalog.TryResolveTile(tile.TileIndex, out int set, out _))
                continue;
            if (set == catalog.ShorePieces) { zones.Water(x,y); zones.Beach(x,y); }
            else if (set == catalog.SandTile ||
                string.Equals(catalog.GetSet(set)?.FileName,"dlat",StringComparison.OrdinalIgnoreCase)) sand.Add((x,y));
            else if (set == catalog.ClearTile || set == catalog.GreenTile ||
                (RemasterSkirmish && catalog.GetSet(set)?.FileName.ToLowerInvariant() is "glat" or "clat" or "ruff"))
                zones.NaturalGround(x,y);
        }
        foreach (var (x,y) in sand)
        {
            zones.Sand(x,y);
            if (RemasterSkirmish && !zones.IsCoast(x,y)) zones.NaturalGround(x,y);
        }
        if (RemasterSkirmish)
        {
            foreach (var start in _map.Waypoints.Values)
                zones.Reserve(start.X,start.Y,MatchArt.StartClearance);
            foreach (var tile in _map.Tiles)
                if (_world.IsInside(tile.X,tile.Y) && _pavedCells?[tile.Y*_mapSize+tile.X]==true)
                    zones.Reserve(tile.X,tile.Y,0);
        }
        foreach (var o in _map.Overlays) zones.Reserve(o.X,o.Y,0);
        foreach (var b in _map.Structures) zones.Reserve(b.X,b.Y,3);
    }

    private bool SkipBeachObject(string name, int x, int y) =>
        (_planting?.IsCoast(x,y) == true || _world.TerrainAt(x,y) == TerrainType.Water) &&
        (name.StartsWith("TREE",StringComparison.OrdinalIgnoreCase)
         || name.StartsWith("TROCK",StringComparison.OrdinalIgnoreCase)
         || name.StartsWith("SROCK",StringComparison.OrdinalIgnoreCase));

    private DecorationSprite? GroundPlant(string key)
    {
        if (_mapArt.TryGetValue(key, out var sprite)) return sprite;
        if (FieldLayers("plants",key,160,128) is {} layers)
        {
            var body=layers.Body;
            var shadow=layers.Shadow.Rgba;
            _landscape.ScaleShadow(shadow, BuildingShadowAlpha);
            bool half=_naturalArt && !DetailEnabled;
            var pixels=half ? HalfFieldBody(body.Rgba,160,128) : body.Rgba;
            sprite=new DecorationSprite(pixels,shadow,80,64,54,2,half?2:body.Width/80)
            {
                IsGroundCover=true, Material=!_naturalArt ? SceneMaterial.None :
                    key.Contains("_talus_",StringComparison.Ordinal) ? SceneMaterial.Stone : SceneMaterial.Foliage
            };
        }
        if (sprite!=null && !key.Contains("_talus_",StringComparison.Ordinal)) sprite.WindLoose=true;
        _mapArt[key] = sprite;
        return sprite;
    }

    private void PlantGroundCover()
    {
        var zones = _planting;
        _planting = null;
        if (zones == null || !FieldEnabled || _launchMode == "riverbank" || _theater == TheaterProfile.Lunar) return;
        int before = _decorations.Count;
        VegetationNeighborhood? habitat = _naturalField && GraphicsQuality.Active.CoverPercent > 0
            ? new VegetationNeighborhood(_mapSize, _landscape.HabitatRadius) : null;
        ScatterNature(zones, habitat);
        if (habitat != null)
            ScatterUnderstory(zones, habitat);
        float densityScale=RemasterSkirmish ? MatchArt.CoverDensity*.01f : 1;
        int offset=RemasterSkirmish ? MatchArt.Seed%8191 : 0;
        for (int y = 1; y < _mapSize-1; y++)
        for (int x = 1; x < _mapSize-1; x++)
        {
            if (!zones.CanPlant(x,y) || _world.TerrainAt(x,y) != TerrainType.Clear) continue;
            if (_weatherLab && Math.Abs(x-WeatherLabMap.Center) <= 7 && Math.Abs(y-WeatherLabMap.Center) <= 9) continue;
            if(densityScale<=0)continue;
            float chance = Hash01(29*x+473+offset,53*y+177)/densityScale;
            if (chance >= .34f) continue;
            // 只筛选额外花草，位置与时间、镜头、战斗随机数无关。
            int cover = GraphicsQuality.Active.CoverPercent;
            if (cover < 100 && Hash01(71*x+13, 89*y+57)*100 >= cover) continue;
            var climate = _zoneTheaters[TerrainZoneAt(x,y)];
            bool desert = climate == TheaterProfile.Desert, winter = climate == TheaterProfile.Snow;
            bool urban = climate == TheaterProfile.Urban || climate == TheaterProfile.NewUrban;
            float patch = ClusterNoise(x+379,y+503);
            if (_matchLandscape is {} field)
            {
                var soil=field.Cell(x,y);
                patch=Math.Clamp(patch+.21f*soil.X+.28f*soil.Y-.19f*soil.Z+.12f*(.5f-soil.W),0,1);
            }
            float density = .027f + .31f * Math.Clamp((patch-.35f)*2.25f,0,1);
            if (chance >= density * (winter ? .34f : desert ? .46f : urban ? .32f : 1f)) continue;
            if (!CanDecorate(x,y)) continue;
            if (_world.OreAt(x-1,y)>0 || _world.OreAt(x+1,y)>0 || _world.OreAt(x,y-1)>0 || _world.OreAt(x,y+1)>0) continue;
            float group = ClusterNoise(x+101,y+909);
            if(!winter && !desert && zones.InWoodland(x,y) && RemasterSkirmish)group*=.52f;
            float pick = Hash01(43*x+1,73*y+91);
            string name = winter ? "sno" : desert ? "des" : "tem";
            string kind;
            int variants;
            if (!winter && group > (desert ? .77f : .58f) && pick < .58f)
            {
                kind = "bloom";
                variants = desert ? 2 : 6;
            }
            else if (!winter && !desert && group < .39f && pick < .48f)
            {
                kind = "fern";
                variants = 3;
            }
            else if (pick < .67f)
            {
                kind = "bush";
                variants = winter || desert ? 4 : 6;
            }
            else
            {
                kind = "grass";
                variants = winter ? 3 : 4;
            }
            float seed = Hash01(13*x+72,19*y+6);
            // 一簇花共用一组花色，但各自的茎叶形态、朝向和花量不同。
            int index = kind == "bloom"
                ? (int)(Hash01(x/6+573,y/6+329)*variants) + (int)(seed*3)*variants
                : (int)(seed*variants);
            if (GroundPlant($"{name}_{kind}_{index}") is not { } sprite) continue;
            // 在格子内扰动根部位置，坡高和投影仍以实际落点为准。
            float u = .19f+.62f*Hash01(73*x+3,97*y+31);
            float v = .19f+.62f*Hash01(43*x+37,11*y+7);
            AddGroundDetail(sprite,x,y,u,v);
        }
        if (_decorations.Count != before)
            _decorations.Sort(static (a,b) => (a.CellX+a.CellY).CompareTo(b.CellX+b.CellY));
    }
}
#endif
