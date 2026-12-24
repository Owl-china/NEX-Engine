#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 顺序与自然地形图鉴相同。编号 13 的多种骨骸由 ScatterRemains 单独撒点。
    private enum NatureKind
    {
        Reed = 1, Cattail, WaterGrass, Log, DeadTree, Stump, Litter,
        Shells, Driftwood, Pebbles, Sandstone, DryBrush,
        Ice = 14, Drift, SnowWood
    }

    private DecorationSprite? NatureSprite(NatureKind kind, bool second)
        => NatureSprite($"{(int)kind:D2}{(second ? 'B' : 'A')}");

    private DecorationSprite? NatureSprite(string id, int radius = 0)
    {
        string key = "nature/" + id;
        if (!_mapArt.TryGetValue(key, out var sprite))
        {
            if (FieldImage("nature", id, 832, 256) is { } image)
                sprite = DecodeFieldSprite(image, true, DetailImage("nature", id, 832, 512));
            if (sprite != null) sprite.GroundRadius = radius;
            _mapArt[key] = sprite;
        }
        return sprite;
    }

    private void ScatterNature(PlantingMap zones)
    {
        foreach (var d in _decorations)
        {
            zones.Reserve(d.CellX,d.CellY,0);
            if (IsTreeSprite(d.Sprite)) zones.Woodland(d.CellX,d.CellY);
        }
        if (_map != null)
            foreach (var o in _map.Overlays)
                if (o.Name.StartsWith("TREE", StringComparison.OrdinalIgnoreCase))
                    zones.Woodland(o.X,o.Y);

        ScatterRemains(zones);
        for (int y = 1; y < _mapSize-1; y++)
        for (int x = 1; x < _mapSize-1; x++)
        {
            bool shore = zones.CanDressBank(x,y);
            if (!shore && !zones.CanPlant(x,y)) continue;
            float roll = Hash01(x*127+313,y*107+317);
            if (roll >= (shore ? .67f : .071f)) continue;
            if (_world.TerrainAt(x,y) != TerrainType.Clear) continue;
            if (_weatherLab && Math.Abs(x-WeatherLabMap.Center)<=7 && Math.Abs(y-WeatherLabMap.Center)<=9) continue;
            var climate = _zoneTheaters[TerrainZoneAt(x,y)];
            float pick = Hash01(41*x+691,71*y+319);
            float patch = ClusterNoise(x+73,y+281);
            float u = .23f + .54f*Hash01(97*x+152,53*y+24);
            float v = .23f + .54f*Hash01(67*x+32,109*y+38);
            NatureKind kind;
            if (shore)
            {
                int mask = WaterNeighborMask(x,y);
                if (mask == 0 || climate == TheaterProfile.Snow) continue;
                bool fresh = _earth != null
                    ? _earth.Cell(x-1,y) == EarthMap.Biome.River || _earth.Cell(x+1,y) == EarthMap.Biome.River ||
                      _earth.Cell(x,y-1) == EarthMap.Biome.River || _earth.Cell(x,y+1) == EarthMap.Biome.River
                    : _weatherLab && _map != null && PlantingMap.InlandBank(x-y,x+y-2*WeatherLabMap.Center);
                if (fresh)
                {
                    if (roll >= .05f+.62f*Math.Clamp((patch-.26f)*2.1f,0,1)) continue;
                    kind = pick < .42f ? NatureKind.Reed : pick < .76f ? NatureKind.Cattail : NatureKind.WaterGrass;
                    // 根部靠近有水的一侧，水草比挺水植物更贴近水线。
                    float inset = kind == NatureKind.WaterGrass ? .02f : .19f;
                    if ((mask&1)!=0) v=inset;
                    else if ((mask&4)!=0) v=1-inset;
                    if ((mask&2)!=0) u=1-inset;
                    else if ((mask&8)!=0) u=inset;
                }
                else
                {
                    if (roll >= .028f+.32f*Math.Clamp((patch-.35f)*2.5f,0,1)) continue;
                    kind = pick < .42f ? NatureKind.Shells : pick < .57f ? NatureKind.Driftwood : NatureKind.Pebbles;
                }
            }
            else if (climate == TheaterProfile.Desert)
            {
                if (roll >= .009f+.041f*patch) continue;
                kind = pick < .33f ? NatureKind.Sandstone : NatureKind.DryBrush;
            }
            else if (climate == TheaterProfile.Snow)
            {
                if (roll >= .012f+.044f*patch) continue;
                kind = pick < .26f ? NatureKind.Ice : pick < .78f ? NatureKind.Drift : NatureKind.SnowWood;
            }
            else
            {
                if (!zones.InWoodland(x,y) || roll >= .012f+.059f*patch) continue;
                kind = pick < .21f ? NatureKind.Log : pick < .34f ? NatureKind.DeadTree :
                    pick < .56f ? NatureKind.Stump : NatureKind.Litter;
            }
            if (!CanDecorate(x,y) || _world.OreAt(x-1,y)>0 || _world.OreAt(x+1,y)>0 ||
                _world.OreAt(x,y-1)>0 || _world.OreAt(x,y+1)>0) continue;
            if (NatureSprite(kind, Hash01(x*59+313,y*37+11) < .5f) is not { } sprite) continue;
            AddGroundDetail(sprite,x,y,u,v);
            // 只占用本次撒点的空位，不修改通行、建造、资源或原有树木的阻挡格。
            zones.Reserve(x,y,0);
        }
    }

    private void AddGroundDetail(DecorationSprite sprite, int x, int y, float u, float v)
    {
        var (sx,sy) = TerrainCanvasPosition(x,y);
        int px = sx+30-sprite.Width/2+(int)MathF.Round((u-v)*30);
        int py = sy-(sprite.BaseRow-6)+(int)MathF.Round((u+v-GroundLevel(x+u,y+v))*15);
        _decorations.Add((sprite,px,py,x,y));
    }
}
#endif

