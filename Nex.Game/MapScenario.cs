using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 原版地图开局：先按地图 INI 还原矿田、预置建筑与双方阵营，
/// 地图本身没有基地的一方才补基地车与矿车，最后交给电脑对手自己发展。
/// 只依赖世界逻辑，渲染层与地图选择界面共用这一份布阵。
/// </summary>
internal static class MapScenario
{
    /// <summary>基地车展开需要 4×4 的空地，找不到时逐圈往外找。</summary>
    private const int BaseFootprint = 4;
#if NEX_BETA
    internal static string EngineName(string code) =>
        OriginalUnits.Active?.FindCode(code)?.Type ?? UnitTypes.GetValueOrDefault(code) ?? code.ToLowerInvariant();
    internal static string BuildingName(string code) => BuildingTypes.GetValueOrDefault(code) ?? code.ToLowerInvariant();
#endif

    /// <summary>出生点缺失或落在水里时的搜索半径。</summary>
    private const int SearchRadius = 24;

    /// <summary>原版建筑 ID → 引擎建筑类型；引擎没有对应美术的一律跳过。</summary>
    private static readonly Dictionary<string, string> BuildingTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GACNST"] = BuildingCatalog.ConstructionYard,
        ["YACNST"] = BuildingCatalog.ConstructionYard,
#if NEX_BETA
        ["NACNST"] = BuildingCatalog.SovietConstructionYard,
#else
        ["NACNST"] = BuildingCatalog.ConstructionYard,
#endif
        ["GAREFN"] = BuildingCatalog.Refinery,
        ["YAREFN"] = BuildingCatalog.Refinery,
        ["NAREFN"] = BuildingCatalog.SovietRefinery,
        ["GAPOWR"] = BuildingCatalog.PowerPlant,
        ["YAPOWR"] = BuildingCatalog.PowerPlant,
        ["NAPOWR"] = BuildingCatalog.SovietPowerPlant,
        ["GABRCK"] = BuildingCatalog.Barracks,
        ["YABRCK"] = BuildingCatalog.Barracks,
        ["NAHAND"] = BuildingCatalog.SovietBarracks,
        ["GAWEAP"] = BuildingCatalog.WarFactory,
        ["YAWEAP"] = BuildingCatalog.WarFactory,
        ["NAWEAP"] = BuildingCatalog.SovietWarFactory,
        ["GATECH"] = BuildingCatalog.BattleLab,
        ["YATECH"] = BuildingCatalog.BattleLab,
        ["NATECH"] = BuildingCatalog.SovietBattleLab,
#if NEX_BETA
        ["ATESLA"] = BuildingCatalog.PrismTower,
        ["GTGCAN"] = BuildingCatalog.GrandCannon,
        ["NASAM"] = BuildingCatalog.Patriot,
        ["GAPILE"] = BuildingCatalog.Barracks,
        ["GASPST"] = BuildingCatalog.SpySat,
        ["GAWALL"] = BuildingCatalog.ConcreteWall,
#endif
        ["GAAIRC"] = BuildingCatalog.Airfield,
        ["YAAIRC"] = BuildingCatalog.Airfield,
        ["GAYARD"] = BuildingCatalog.NavalYard,
        ["YAYARD"] = BuildingCatalog.NavalYard,
        ["NAYARD"] = BuildingCatalog.SovietNavalYard,
        ["GAPILL"] = BuildingCatalog.Pillbox,
        ["YAPILL"] = BuildingCatalog.Pillbox,
        ["GAGUN"] = BuildingCatalog.GunTurret,
        ["YAGUN"] = BuildingCatalog.GunTurret,
        ["GADEPT"] = BuildingCatalog.ServiceDepot,
        ["NADEPT"] = BuildingCatalog.SovietServiceDepot,
        ["GAOREP"] = BuildingCatalog.OrePurifier,
        ["GAROBO"] = BuildingCatalog.RobotControlCenter,
        ["GASPYSAT"] = BuildingCatalog.SpySat,
        ["GAGAP"] = BuildingCatalog.GapGenerator,
        ["GACSPh"] = BuildingCatalog.Chronosphere,
        ["GAWEAT"] = BuildingCatalog.WeatherControl,
        ["GAGWALL"] = BuildingCatalog.ConcreteWall,
        ["NARADR"] = BuildingCatalog.SovietRadar,
        ["NAINDP"] = BuildingCatalog.SovietIndustrialPlant,
        ["NANRCT"] = BuildingCatalog.SovietNuclearReactor,
        ["NALASR"] = BuildingCatalog.SovietSentryGun,
        ["NAFLAK"] = BuildingCatalog.SovietFlakCannon,
        ["TESLA"] = BuildingCatalog.SovietTeslaCoil,
        ["NABNKR"] = BuildingCatalog.SovietBunker,
        ["NAIRON"] = BuildingCatalog.SovietIronCurtain,
        ["NAMISL"] = BuildingCatalog.SovietMissileSilo,
        ["NAWALL"] = BuildingCatalog.SovietWall,
    };

    /// <summary>原版单位 / 步兵 ID → 引擎类型；没有对应美术的会在渲染前再过滤一次。</summary>
    private static readonly Dictionary<string, string> UnitTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AMCV"] = "amcv",
        ["SMCV"] = "smcv",
        ["HARV"] = "harv",
        ["MTNK"] = "mtnk",
        ["HTNK"] = "htnk",
        ["GTNK"] = "gtnk",
        ["TTNK"] = "ttnk",
        ["FV"] = "fv",
        ["PRISM"] = "prism",
        ["MIRAGE"] = "mirage",
        ["BFRT"] = "bfort",
        ["ROBO"] = "robo",
        ["LCRF"] = "lcrf",
        ["ORCA"] = "orca",
        ["BEAG"] = "beag",
#if NEX_BETA
        ["F22"] = ProductCatalog.RaptorType,
#endif
        ["SHAD"] = "shad",
        ["CARRIER"] = "carrier",
        ["DEST"] = "dest",
        ["SUB"] = "sub",
        ["ASW"] = "asw",
        ["AEGIS"] = "aegis",
        ["V3"] = "v3",
        ["DRON"] = "dron",
        ["HTK"] = "htk",
        ["ZEP"] = "zep",
        ["SCHP"] = "schp",
        ["DTRUCK"] = "dtruck",
        ["HIND"] = "hind",
        ["SAPC"] = "sapc",
        ["HYD"] = "hyd",
        ["DRED"] = "dred",
        ["SQD"] = "sqd",
        ["SPYP"] = "spyp",
        ["E1"] = "gi",
        ["E2"] = "cons",
        ["ENGINEER"] = "engineer",
        ["LUNR"] = "lunr",
        ["FLAKT"] = "flakt",
        ["SHK"] = "shk",
        ["IVAN"] = "ivan",
        ["DESO"] = "deso",
        ["TERROR"] = "terror",
        ["BORIS"] = "boris",
        ["ADOG"] = "adog",
        ["GGI"] = "ggi",
        ["JUMPJET"] = "jumpjet",
        ["SPY"] = "spy",
        ["GHOST"] = "ghost",
        ["TANY"] = "tany",
        ["CLEG"] = "cleg",
        ["CCOMAND"] = "ccomand",
        ["PTROOP"] = "ptroop",
        ["SNIPE"] = "snipe",
    };

    /// <summary>原版阵营名 → 相对玩家的一侧；0 玩家、1 电脑、-1 中立。</summary>
    private static int OwnerSide(string owner, Faction playerFaction)
    {
        var value = owner.Trim().ToUpperInvariant();
        if (value.Length == 0 || value is "NEUTRAL" or "CIVILIAN" or "SPECIAL")
            return -1;

        var allied = value is "AMERICANS" or "BRITISH" or "FRENCH" or "GERMANS" or "KOREANS"
                     or "ALLIANCE" or "EUROPEANS";
        var soviet = value is "RUSSIANS" or "IRAQIS" or "CUBANS" or "LIBYANS" or "CONFEDERATION";
        if (value.StartsWith("YURI", StringComparison.Ordinal))
            return 1;

        if (allied)
            return playerFaction == Faction.Allied ? 0 : 1;

        if (soviet)
            return playerFaction == Faction.Soviet ? 0 : 1;

        // 未知阵营按电脑处理，避免地图里的敌军变成玩家的免费部队
        return 1;
    }

    /// <summary>原版建筑 ID 是否有引擎对应类型；渲染层据此决定要不要把建筑烘成静态景物。</summary>
    public static bool TryGetBuildingType(string type, out string engineType)
    {
        if (BuildingTypes.TryGetValue(type, out var mapped))
        {
            engineType = mapped;
            return true;
        }

        engineType = string.Empty;
        return false;
    }

    /// <summary>该地图归属是否中立（中立建筑不参与逻辑，只作为地图景物）。</summary>
    public static bool IsNeutralOwner(string owner, Faction faction) => OwnerSide(owner, faction) < 0;

#if NEX_BETA
    // Count mapped, non-neutral placements only. Blocked terrain can still prevent placement.
    internal static string OpeningLabel(MapFile map, Faction faction)
    {
        int own=0, enemy=0;
        bool yard=false;
        foreach (var p in map.Structures)
        {
            if (!TryGetBuildingType(p.Type,out var type)) continue;
            int side=OwnerSide(p.Owner,faction);
            if (side == Scenario.PlayerOwner) { own++; yard |= BuildingCatalog.IsConstructionYard(type); }
            else if (side == Scenario.EnemyOwner) enemy++;
        }
        return own+enemy == 0 ? "双方基地车开局" :
            $"预设 我 {own} / 敌 {enemy}  ·  {(yard ? "建造场" : "基地车")}";
    }
#endif

    public static void Build(GameWorld world, MapFile map, Faction faction, bool skirmish = false)
    {
#if !NEX_BETA
        faction = Faction.Allied;
#endif

        world.PlayerFaction = faction;

        // 1. 先恢复地图上的资源，独立于桥梁、静态景物与画质配置。
#if NEX_BETA
        var minerals = new MineralMap(BattleRules.Active?.Row("NexMineralMap"));
        minerals.Restore(world, map);
#else
        var hasOre = RestoreOre(world, map);
#endif

        // 2. 预置建筑：有引擎对应类型的直接摆进世界，中立的留作图上的静态景物
        var hasBase = new bool[2];
        var hasMcv = new bool[2];
        var hasHarvester = new bool[2];
        var yardCells = new (int X, int Y)[2];

        foreach (var placement in map.Structures)
        {
            var side = OwnerSide(placement.Owner, faction);
            if (side < 0 || !BuildingTypes.TryGetValue(placement.Type, out var engineType))
                continue;

            var definition = BuildingCatalog.Get(engineType);
            var structure = world.PlaceStructure(engineType, side, placement.X, placement.Y,
                definition.Width, definition.Height, 0);
            if (structure is null)
                continue;

            ApplyMapHealth(structure, placement.Health);
            if (BuildingCatalog.IsConstructionYard(engineType))
            {
                hasBase[side] = true;
                yardCells[side] = (placement.X, placement.Y);
            }
        }

        foreach (var placement in map.Units)
        {
            if (!UnitTypes.TryGetValue(placement.Type, out var engineType))
                continue;

            var side = OwnerSide(placement.Owner, faction);
            if (side < 0)
                continue;

            if (engineType == "amcv" || engineType == "smcv")
                hasMcv[side] = true;
            else if (engineType == "harv")
                hasHarvester[side] = true;
        }

        // 3. 地图没有基地 / 基地车 / 矿车的一方才补默认开局
        var center = (map.Width + map.Height - 1) / 2;
        var playerCell = FindBaseCell(world, WaypointOf(map, 0, center, center));
        var enemyOrigin = WaypointOf(map, 1, center + 4, center + 4);
#if NEX_BETA
        // Never move scripted objects. Separate only generated fallback vehicles.
        var enemyCell = FindBaseCell(world,enemyOrigin,
            skirmish && !hasBase[0] && !hasBase[1] && !hasMcv[0] && !hasMcv[1] ? playerCell : null);
#else
        var enemyCell = FindBaseCell(world,enemyOrigin);
#endif

        if (!hasBase[0] && !hasMcv[0])
            SpawnMcv(world, faction == Faction.Soviet ? "smcv" : "amcv", Scenario.PlayerOwner, playerCell);

        if (!hasBase[1] && !hasMcv[1])
            SpawnMcv(world, faction == Faction.Soviet ? "amcv" : "smcv", Scenario.EnemyOwner, enemyCell);

#if NEX_BETA
        // β：战役 / 遭遇战都不再预置矿车，双方都靠精炼厂附送或自行生产
#else
        if (!hasHarvester[0])
            SpawnNear(world, "harv", Scenario.PlayerOwner, hasBase[0] ? yardCells[0] : playerCell, 1.6f);

        if (!hasHarvester[1])
            SpawnNear(world, "harv", Scenario.EnemyOwner, hasBase[1] ? yardCells[1] : enemyCell, 1.6f);
#endif

        // 4. 空图沿用开局补矿。仅遭遇战额外检查原图矿格是否过少。
#if NEX_BETA
        minerals.SeedStarterFields(world, hasBase[0] ? yardCells[0] : playerCell,
            hasBase[1] ? yardCells[1] : enemyCell, BaseFootprint, skirmish);
#else
        if (!hasOre)
        {
            var playerOre = FindOreCell(world, hasBase[0] ? yardCells[0] : playerCell);
            var enemyOre = FindOreCell(world, hasBase[1] ? yardCells[1] : enemyCell);
            world.AddOreField(playerOre.X, playerOre.Y, 4, GameWorld.OrePerCell);
            world.AddOreField(enemyOre.X, enemyOre.Y, 4, GameWorld.OrePerCell);
        }
#endif
    }

    /// <summary>
    /// 把地图里的单位 / 步兵补进世界。等美术载入之后再调用，
    /// 让渲染层用 <paramref name="canRender"/> 过滤掉引擎没有模型或贴图的类型；
    /// <paramref name="sideFilter"/> 可按阵营再筛一层（综合试验场要清掉敌方单位）。
    /// </summary>
    public static void SpawnMapUnits(GameWorld world, MapFile map, Func<string, bool> canRender,
        Func<int, bool>? sideFilter = null)
    {
        foreach (var placement in map.Units)
            SpawnPlacement(world, placement, canRender, sideFilter);

        foreach (var placement in map.Infantry)
            SpawnPlacement(world, placement, canRender, sideFilter);
    }

    private static void SpawnPlacement(GameWorld world, MapPlacement placement, Func<string, bool> canRender,
        Func<int, bool>? sideFilter = null)
    {
        var side = OwnerSide(placement.Owner, world.PlayerFaction);
        if (side < 0)
            return;

        if (sideFilter is not null && !sideFilter(side))
            return;

#if NEX_BETA
        if (OriginalUnits.Active?.Excluded(placement.Type) == true) return;
        var engineType=EngineName(placement.Type);
        if (!canRender(engineType))
#else
        if (!UnitTypes.TryGetValue(placement.Type, out var engineType) || !canRender(engineType))
#endif
            return;

#if NEX_BETA
        var unit = world.SpawnProfile(engineType, side, placement.X + 0.5f, placement.Y + 0.5f, 1.6f);
#else
        var unit = world.Spawn(engineType, side, placement.X + 0.5f, placement.Y + 0.5f, 1.6f);
#endif
        unit.CanRetreat = false;
        ApplyMapHealth(unit, placement.Health);
    }

    /// <summary>地图里的耐久是 0~256 的比例；不是满血时按比例扣掉。</summary>
    private static void ApplyMapHealth(Structure structure, int health)
    {
        if (health <= 0 || health >= 256)
            return;

        structure.TakeDamage(structure.MaxHp * (1f - health / 256f));
    }

    private static void ApplyMapHealth(Unit unit, int health)
    {
        if (health <= 0 || health >= 256)
            return;

        unit.TakeDamage(unit.MaxHp * (1f - health / 256f));
    }

#if !NEX_BETA
    /// <summary>按 [Terrain] 恢复矿田，返回地图里是否真的有矿。</summary>
    private static bool RestoreOre(GameWorld world, MapFile map)
    {
        var hasOre = false;
        foreach (var overlay in map.Overlays)
        {
            var name = overlay.Name.ToUpperInvariant();
            if (name.StartsWith("GEM", StringComparison.Ordinal))
            {
                world.AddOreField(overlay.X, overlay.Y, 0, GameWorld.OrePerCell * 2);
                hasOre = true;
            }
            else if (name.StartsWith("TIB", StringComparison.Ordinal)
                     && !name.StartsWith("TIBTRE", StringComparison.Ordinal))
            {
                world.AddOreField(overlay.X, overlay.Y, 0, GameWorld.OrePerCell);
                hasOre = true;
            }
        }

        return hasOre;
    }
#endif

    /// <summary>读出生点；地图没写这个号时用给定的后备格。</summary>
    private static (int X, int Y) WaypointOf(MapFile map, int index, int fallbackX, int fallbackY)
        => map.Waypoints.TryGetValue(index, out var waypoint)
            ? (waypoint.X, waypoint.Y)
            : (fallbackX, fallbackY);

    private static void SpawnMcv(GameWorld world, string type, int owner, (int X, int Y) cell)
    {
        float offset = .5f;
#if NEX_BETA
        if(world.Experience.CenterMcv) offset=BaseFootprint / 2f - .5f;
#endif
        var unit = world.Spawn(type, owner, cell.X + offset, cell.Y + offset, 2f);
        unit.CanRetreat = false;
    }

    /// <summary>在基地周围找一格可站立的空地放矿车，找不到就贴着基地放。</summary>
    private static void SpawnNear(GameWorld world, string type, int owner, (int X, int Y) cell, float speed)
    {
        for (var radius = 1; radius <= 6; radius++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var x = cell.X + dx;
                    var y = cell.Y + dy;
                    if (world.TerrainAt(x, y) != TerrainType.Clear)
                        continue;

                    var unit = world.Spawn(type, owner, x + 0.5f, y + 0.5f, speed);
                    unit.CanRetreat = false;
                    return;
                }
            }
        }

        var fallback = world.Spawn(type, owner, cell.X + 0.5f, cell.Y + 0.5f, speed);
        fallback.CanRetreat = false;
    }

    /// <summary>找一块能容纳基地车的 4×4 空地；找不到时返回原点。</summary>
    private static (int X, int Y) FindBaseCell(GameWorld world, (int X, int Y) origin,
        (int X,int Y)? other = null)
    {
#if NEX_BETA
        // Prefer the closest safe footprint. Keep the widest available separation on a cramped island.
        int best=-1;
        var fallback=origin;
#endif
        for (var radius = 0; radius <= SearchRadius; radius++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    // 只检查当前这一圈，内圈已经在上一次迭代试过
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                        continue;

                    var x = origin.X + dx;
                    var y = origin.Y + dy;
#if NEX_BETA
                    if(world.Experience.CenterMcv)
                    {
                        if(!world.CanSettle(null,x,y,BaseFootprint,BaseFootprint)) continue;
                        if(other is {} anchor)
                        {
                            int u=x-anchor.X,v=y-anchor.Y,dist=u*u+v*v;
                            if(Math.Abs(u)<BaseFootprint && Math.Abs(v)<BaseFootprint) continue;
                            if(dist>best) { best=dist; fallback=(x,y); }
                            int min=world.Experience.MinStartCells;
                            if(dist<min*min) continue;
                        }
                        return (x,y);
                    }
#endif
                    if (HasClearArea(world, x, y))
                        return (x, y);
                }
            }
        }

#if NEX_BETA
        if(best>=0) return fallback;
#endif
        return origin;
    }

    private static bool HasClearArea(GameWorld world, int x, int y)
    {
        for (var dy = 0; dy < BaseFootprint; dy++)
            for (var dx = 0; dx < BaseFootprint; dx++)
                if (!world.IsInside(x + dx, y + dy) || world.TerrainAt(x + dx, y + dy) != TerrainType.Clear)
                    return false;

        return true;
    }

#if !NEX_BETA
    /// <summary>在基地外圈找一块空地撒矿，避开基地车要展开的 4×4。</summary>
    private static (int X, int Y) FindOreCell(GameWorld world, (int X, int Y) baseCell)
    {
        for (var radius = BaseFootprint; radius <= BaseFootprint + 10; radius++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                        continue;

                    var x = baseCell.X + dx;
                    var y = baseCell.Y + dy;
                    if (world.TerrainAt(x, y) == TerrainType.Clear)
                        return (x, y);
                }
            }
        }

        return (baseCell.X + BaseFootprint, baseCell.Y + BaseFootprint);
    }
#endif
}
