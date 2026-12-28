#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;

namespace Nex.App;

// 只影响景物的外观。地形占用仍由原有 CanDecorate、TryPickTree 和岩石撒点判定。
internal sealed record LandscapeRules
{
    internal bool Enabled { get; init; } = true;
    internal int RockVariants { get; init; } = 12;
    internal int ShadowPercent { get; init; } = 118;
    internal int GroveSpan { get; init; } = 5;
    internal int GroveMix { get; init; } = 74;
    internal int CanopyThreshold { get; init; } = 68;
    internal int ForestNeighbors { get; init; } = 5;
    internal int HabitatRadius { get; init; } = 2;
    internal int EdgeCover { get; init; } = 21;
    internal int FernChance { get; init; } = 65;
    internal int ForestLitter { get; init; } = 12;
    internal int FlowerBands { get; init; } = 44;
    internal int FlowerCenter { get; init; } = 60;
    internal int FlowerWidth { get; init; } = 11;
    internal int RootInset { get; init; } = 24;
    internal int BankGroups { get; init; } = 68;
    internal int DryScrub { get; init; } = 18;
    internal int TalusChance { get; init; } = 17;
    internal int TalusRise { get; init; } = 1;
    internal int[] Tall { get; init; } = [3,4,5,7,8,10,12,15,25,26,27];
    internal int[] Edge { get; init; } = [1,2,6,9,11,13,14,16,17,18,19];
    internal int[] SnowTall { get; init; } = [20,21,22,23,24,25,26,27,28];
    internal int[] SnowEdge { get; init; } = [2,4,6,9,12,14,16,17,18,19,21,23,25];
    internal int[] Palms { get; init; } = [20,21,22,23,24];

    internal LandscapeRules Overlay(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("NaturalLandscape", out var s)) return this;
        int Number(string key, int value, int min = 0, int max = 100) =>
            s.TryGetValue(key, out string? raw) && int.TryParse(raw, out int result)
                ? Math.Clamp(result, min, max) : value;
        int[] Palette(string key, int[] fallback)
        {
            if (!s.TryGetValue(key, out var raw)) return fallback;
            var indices = raw.Split(',').Select(x => int.TryParse(x, out int i) ? i : 0)
                .Where(i => i is >= 1 and <= 28).Distinct().ToArray();
            return indices.Length > 0 ? indices : fallback;
        }
        return this with {
            Enabled = Number("Enabled", Enabled ? 1 : 0, 0, 1) != 0,
            RockVariants = Number("RockVariants", RockVariants, 5, 12),
            ShadowPercent = Number("ShadowPercent", ShadowPercent, 50, 150),
            GroveSpan = Number("GroveSpan", GroveSpan, 2, 24),
            GroveMix = Number("GroveMix", GroveMix),
            CanopyThreshold = Number("CanopyThreshold", CanopyThreshold),
            ForestNeighbors = Number("ForestNeighbors", ForestNeighbors, 1, 80),
            HabitatRadius = Number("HabitatRadius", HabitatRadius, 1, 4),
            EdgeCover = Number("EdgeCover", EdgeCover),
            FernChance = Number("FernChance", FernChance),
            ForestLitter = Number("ForestLitter", ForestLitter),
            FlowerBands = Number("FlowerBands", FlowerBands),
            FlowerCenter = Number("FlowerCenter", FlowerCenter, 0, 100),
            FlowerWidth = Number("FlowerWidth", FlowerWidth, 1, 50),
            RootInset = Number("RootInset", RootInset, 0, 50),
            BankGroups = Number("BankGroups", BankGroups),
            DryScrub = Number("DryScrub", DryScrub),
            TalusChance = Number("TalusChance", TalusChance),
            TalusRise = Number("TalusRise", TalusRise, 1, 8),
            Tall = Palette("Tall", Tall), Edge = Palette("Edge", Edge),
            SnowTall = Palette("SnowTall", SnowTall), SnowEdge = Palette("SnowEdge", SnowEdge),
            Palms = Palette("Palms", Palms)
        };
    }

    // 树冠、地被等先按原有透明度换算。深影只按剩余余量加深，保留岩石暗部层次。
    internal byte ShadowAlpha(byte mask, float opacity = 1f)
    {
        float a = mask * opacity;
        float weight = ShadowPercent > 100 ? Math.Min(a, 255f - a) : a;
        return (byte)MathF.Round(a + weight * ((ShadowPercent - 100) * .01f));
    }

    // 只处理入图后独立的投影缓冲，先于根部泥土和街具周边的地面沉积。
    internal void ScaleShadow(byte[] rgba, float opacity = 1f)
    {
        if (ShadowPercent == 100 && opacity == 1f) return;
        for (int i = 3; i < rgba.Length; i += 4)
            rgba[i] = ShadowAlpha(rgba[i], opacity);
    }

    internal static bool NaturalTheater(string extension, string? mapName) =>
        extension is ".tem" or ".sno" or ".des" &&
        (mapName?.Trim().ToUpperInvariant() is null or "" or "TEMPERATE" or "SNOW" or "DESERT");

    // 沿用原有河海分类和留空带。只让相邻的岸边小物更容易属于同一种。
    internal float BankPick(float original, float cluster, float roll)
        => roll * 100 < BankGroups ? cluster : original;

    // 同一片林子共用排列，邻格在同一组中错开。原图指定的树号不会经过这里。
    internal int Species(int x,int y,int count,int fallback,bool snow,bool island,
                          float density,float mix,float rotation)
    {
        if (mix * 100 >= GroveMix || count < 2) return fallback;
        if (count == 3) return (x + 2*y + (int)(rotation*count)) % count;
        bool interior = density * 100 >= CanopyThreshold;
        var group = snow ? (interior ? SnowTall : SnowEdge)
            : island ? Palms : interior ? Tall : Edge;
        int slot = (x + (group.Length > 2 ? 2 : 1)*y + (int)(rotation*group.Length)) % group.Length;
        int id = group[slot] - 1;
        return (uint)id < (uint)count ? id : fallback;
    }
}

// 入图时生成的临时邻域信息，与镜头、渲染质量和模拟随机数都无关。
internal sealed class VegetationNeighborhood(int size, int radius)
{
    private readonly byte[] _cells = new byte[size*size];
    private const byte Stone = 128;
    internal void Note(int x, int y, bool rock)
    {
        for(int j = Math.Max(0,y-radius); j <= Math.Min(size-1,y+radius); j++)
        for(int i = Math.Max(0,x-radius); i <= Math.Min(size-1,x+radius); i++)
        {
            ref byte cell = ref _cells[j*size+i];
            if (rock) cell |= Stone;
            else if ((cell & 127) < 127) cell++;
        }
    }
    internal int Trees(int x,int y) => _cells[y*size+x] & 127;
    internal bool Rocky(int x,int y) => (_cells[y*size+x] & Stone) != 0;
}

public sealed partial class Ra2Game
{
    private static LandscapeRules _loadedLandscape = new();
    private LandscapeRules _landscape = new();
    private bool _naturalArt;
    private bool _naturalField => _naturalArt && _landscape.Enabled;

    private void BeginLandscape()
    {
        _landscape = _loadedLandscape;
        _naturalArt = FieldEnabled && _launchMode is not ("urban" or "citygallery") &&
            LandscapeRules.NaturalTheater(_theater.Extension, _map?.Theater);
    }

    private bool IsPalmZone(int x,int y) => _earth != null ? _earth.Cell(x,y) == EarthMap.Biome.Forest :
        _weatherLab && _map != null && x+y < WeatherLabMap.Center*2-64;

    private int GroveTree(int x, int y, int zone, int count, int original)
    {
        var profile = _zoneTheaters[zone];
        if (!_naturalField || (profile == TheaterProfile.Desert ? count != 3 : count < 28))
            return original;
        bool island = IsPalmZone(x,y);
        int span = _landscape.GroveSpan;
        return _landscape.Species(x,y,count,original,profile==TheaterProfile.Snow,island,
            ClusterNoise(x,y),Hash01(x*29+271,y*83+941),Hash01(x/span+233,y/span+751));
    }

    private bool AtRockFoot(int x,int y)
    {
        int Height(int i,int j) => _labCorners != null ? _labCorners[i,j] : TileLevelAtCell(i,j);
        int top = Height(x,y) + _landscape.TalusRise;
        return Height(x-1,y)>=top || Height(x+1,y)>=top || Height(x,y-1)>=top || Height(x,y+1)>=top;
    }

    private void ScatterUnderstory(PlantingMap zones, VegetationNeighborhood habitat)
    {
        // 先完成所有骨骸与岸线布景，再补充零碰撞的林下植物和山脚碎石。
        for (int y=1;y<_mapSize-1;y++)
        for (int x=1;x<_mapSize-1;x++)
        {
            if (!zones.CanPlant(x,y) || _world.TerrainAt(x,y)!=TerrainType.Clear) continue;
            if (_weatherLab && Math.Abs(x-WeatherLabMap.Center)<=7 && Math.Abs(y-WeatherLabMap.Center)<=9) continue;
            var climate=_zoneTheaters[TerrainZoneAt(x,y)];
            bool dry=climate==TheaterProfile.Desert, snow=climate==TheaterProfile.Snow;
            int neighbors=habitat.Trees(x,y);
            bool rocky=habitat.Rocky(x,y);
            float roll=Hash01(131*x+123,79*y+323)*100;
            bool talus=roll<_landscape.TalusChance && AtRockFoot(x,y);
            bool brush=dry && rocky && roll<_landscape.DryScrub;
            bool interior=neighbors>=_landscape.ForestNeighbors;
            bool litter=interior && !dry && !snow && roll<_landscape.ForestLitter;
            bool edge=!interior && neighbors>0 && !dry && roll<_landscape.EdgeCover;
            bool bloom=false;
            if (!dry && !snow && neighbors==0 && !rocky && roll<_landscape.FlowerBands)
            {
                float offset=Math.Abs(ClusterNoise(x+101,y+909)*100-_landscape.FlowerCenter);
                bloom=roll<_landscape.FlowerBands*(1-offset/_landscape.FlowerWidth);
            }
            if (!(talus||brush||litter||edge||bloom)) continue;
            if (!CanDecorate(x,y) || _world.OreAt(x-1,y)>0 || _world.OreAt(x+1,y)>0 ||
                _world.OreAt(x,y-1)>0 || _world.OreAt(x,y+1)>0) continue;
            // 与普通花草共用同一个抽样值。低档省掉的格子也不会再画其他花草。
            if (Hash01(71*x+13,89*y+57)*100 >= GraphicsQuality.Active.CoverPercent) continue;
            float pick=Hash01(47*x+953,107*y+413);
            string zone=dry?"des":snow?"sno":"tem";
            DecorationSprite? sprite;
            if (talus) sprite=GroundPlant($"{zone}_talus_{(int)(pick*3)}");
            else if (litter) sprite=NatureSprite(NatureKind.Litter,pick<.5f);
            else if (brush) sprite=GroundPlant($"des_bush_{(int)(pick*4)}");
            else if (edge && !snow && Hash01(x+476,y+196)*100<_landscape.FernChance)
                sprite=GroundPlant($"tem_fern_{(int)(pick*3)}");
            else if (edge) sprite=GroundPlant($"{zone}_bush_{(int)(pick*(snow?4:6))}");
            else sprite=GroundPlant($"tem_bloom_{(int)(Hash01(x/6+573,y/6+329)*6)+6*(int)(pick*3)}");
            if (sprite==null) continue;
            zones.Reserve(x,y,0);
            float inset=_landscape.RootInset*.01f, span=1-2*inset;
            AddGroundDetail(sprite,x,y,inset+span*Hash01(31*x+49,19*y+7),inset+span*Hash01(67*x+39,11*y+43));
        }
    }
}
#endif
