#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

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
    {
        var sprite=NatureSprite($"{(int)kind:D2}{(second ? 'B' : 'A')}");
        if (sprite != null && kind == NatureKind.DeadTree) sprite.StandingDetail = true;
        if (sprite != null && kind is NatureKind.Reed or NatureKind.Cattail or NatureKind.WaterGrass or NatureKind.DryBrush)
            sprite.Sways=true;
        return sprite;
    }

    private DecorationSprite? NatureSprite(string id, int radius = 0)
    {
        string key = "nature/" + id;
        if (!_mapArt.TryGetValue(key, out var sprite))
        {
            if (FieldLayers("nature",id,416,256) is {} layers)
                sprite = DecodeFieldSprite(layers.Body,layers.Shadow,true,
                    id[..2] is "01" or "02" or "03" or "12" ? SceneMaterial.Foliage : SceneMaterial.Stone);
            if (sprite != null) sprite.GroundRadius = radius;
            _mapArt[key] = sprite;
        }
        return sprite;
    }

    // 雪堆覆盖近一整格。仅在本格有岸线曲面时检查四角，避免邻格的水面误伤干地。
    private static bool WetBankDrift(NatureKind kind, bool shore, Shoreline? bank, int x, int y) =>
        kind == NatureKind.Drift && shore && bank?.Patch(x,y) != null &&
        (bank.WetCorner(x,y) > 0 || bank.WetCorner(x+1,y) > 0 ||
         bank.WetCorner(x,y+1) > 0 || bank.WetCorner(x+1,y+1) > 0);

    private void ScatterNature(PlantingMap zones, VegetationNeighborhood? habitat)
    {
        foreach (var d in _decorations)
        {
            zones.Reserve(d.CellX,d.CellY,0);
            if (IsTreeSprite(d.Sprite))
            {
                zones.Woodland(d.CellX,d.CellY);
                habitat?.Note(d.CellX,d.CellY,false);
            }
            else if (habitat != null && _zoneRocks[TerrainZoneAt(d.CellX,d.CellY)].Contains(d.Sprite))
                habitat.Note(d.CellX,d.CellY,true);
        }
        if (_map != null)
            foreach (var o in _map.Overlays)
                if (o.Name.StartsWith("TREE", StringComparison.OrdinalIgnoreCase))
                {
                    zones.Woodland(o.X,o.Y);
                    habitat?.Note(o.X,o.Y,false);
                }
                else if (o.Name.StartsWith("TROCK",StringComparison.OrdinalIgnoreCase) ||
                         o.Name.StartsWith("SROCK",StringComparison.OrdinalIgnoreCase))
                    habitat?.Note(o.X,o.Y,true);

        if (RemasterSkirmish && MatchArt.NatureDensity==0) return;
        ScatterRemains(zones);
        float density=RemasterSkirmish ? MatchArt.NatureDensity*.01f : 1;
        int seed=RemasterSkirmish ? MatchArt.Seed%8191 : 0;
        for (int y = 1; y < _mapSize-1; y++)
        for (int x = 1; x < _mapSize-1; x++)
        {
            bool shore = zones.CanDressBank(x,y);
            if (!shore && !zones.CanPlant(x,y)) continue;
            float roll = Hash01(x*127+313,y*107+317+seed)/density;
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
                var basins=_oceanMesh.Fresh;
                bool mapped=!_weatherLab && basins is { Rules.BankPlants:true } &&
                    climate!=TheaterProfile.Snow && basins.Get(x,y).Full;
                var edge=mapped && _shoreline?.IsBeach(x,y)==true ? _shoreline.Patch(x,y) : null;
                if (mask==0 && edge==null || (climate==TheaterProfile.Snow && !RemasterSkirmish)) continue;
                if (mapped && edge==null && _shoreline?.HasChannel(x,y)==true) continue;
                bool fresh = _earth != null
                    ? _earth.Cell(x-1,y) == EarthMap.Biome.River || _earth.Cell(x+1,y) == EarthMap.Biome.River ||
                      _earth.Cell(x,y-1) == EarthMap.Biome.River || _earth.Cell(x,y+1) == EarthMap.Biome.River
                    : mapped ? true
                    : _temperateView?.Geography is {} geography ? geography.Inland(x,y)
                    : RemasterSkirmish ? _matchLandscape!.Inland(x,y)
                    : _weatherLab && _map != null && PlantingMap.InlandBank(x-y,x+y-2*WeatherLabMap.Center);
                if (_naturalField)
                    pick = _landscape.BankPick(pick, ClusterNoise(x+343,y+239), Hash01(x*53+23,y*37+41));
                if (climate == TheaterProfile.Snow)
                {
                    if (roll >= .06f+.22f*patch) continue;
                    kind = pick<.57f ? NatureKind.Ice : pick<.85f ? NatureKind.Drift : NatureKind.SnowWood;
                }
                else if (fresh)
                {
                    if (roll >= .05f+.62f*Math.Clamp((patch-.26f)*2.1f,0,1)) continue;
                    kind = pick < .42f ? NatureKind.Reed : pick < .76f ? NatureKind.Cattail : NatureKind.WaterGrass;
                    // 根部靠近有水的一侧，水草比挺水植物更贴近水线。
                    float inset = kind == NatureKind.WaterGrass ? .02f : .19f;
                    if (edge!=null)
                    {
                        if(!InlandField.TryPlant(edge,inset,ref u,ref v))continue;
                    }
                    else
                    {
                        if ((mask&1)!=0) v=inset;
                        else if ((mask&4)!=0) v=1-inset;
                        if ((mask&2)!=0) u=1-inset;
                        else if ((mask&8)!=0) u=inset;
                    }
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
                if (!zones.InWoodland(x,y))
                {
                    if (!RemasterSkirmish || roll>=.015f*patch) continue;
                    kind = pick < .62f ? NatureKind.Pebbles : NatureKind.Litter;
                }
                else if (roll >= .012f+.059f*patch) continue;
                else kind = pick < .21f ? NatureKind.Log : pick < .34f ? NatureKind.DeadTree :
                    pick < .56f ? NatureKind.Stump : NatureKind.Litter;
            }
            if (!CanDecorate(x,y) || _world.OreAt(x-1,y)>0 || _world.OreAt(x+1,y)>0 ||
                _world.OreAt(x,y-1)>0 || _world.OreAt(x,y+1)>0) continue;
            if (NatureSprite(kind, Hash01(x*59+313,y*37+11) < .5f) is not { } sprite) continue;
            if (!WetBankDrift(kind,shore,_shoreline,x,y))
                AddGroundDetail(sprite,x,y,u,v);
            // 只占用本次撒点的空位，不修改通行、建造、资源或原有树木的阻挡格。
            zones.Reserve(x,y,0);
        }
    }

    // 枯树和普通树共用场景排序。保留散布时的格内落点，不能在绘制时用树冠中心反推。
    // IsGroundCover 仍负责原有的可建造性、移除和风场规则。
    private readonly Dictionary<(int X,int Y),(float X,float Y)> _standingRoots = new();

    private void QueueDecoration(int index)
    {
        var d = _decorations[index];
        if (!d.Sprite.IsGroundCover)
            _drawOrder.Add(SceneItem.Point(d.CellX+.8f, d.CellY+.8f, index));
        else if (d.Sprite.StandingDetail && _standingRoots.TryGetValue((d.CellX,d.CellY), out var root))
            _drawOrder.Add(SceneItem.Point(root.X, root.Y, index));
        else
            DrawDecorationBody(d);
    }

    private void AddGroundDetail(DecorationSprite sprite, int x, int y, float u, float v)
    {
        if (sprite.StandingDetail) _standingRoots[(x,y)] = (x+u,y+v);
        var (sx,sy) = TerrainCanvasPosition(x,y);
        int px = sx+30-sprite.Width/2+(int)MathF.Round((u-v)*30);
        int py = sy-(sprite.BaseRow-6)+(int)MathF.Round((u+v-GroundLevel(x+u,y+v))*15);
        _decorations.Add((sprite,px,py,x,y));
    }
}
#endif

