using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 阵营选择与开局阵容：玩家选苏军时，基地车、初始部队与科技树前置都换成苏军，
/// 盟军开局保持原有阵容不变。
/// </summary>
internal static class FactionTests
{
    public static void Run(TestRunner t)
    {
        DefaultFaction(t);
        AlliedScenario(t);
#if NEX_BETA
        SovietScenario(t);
        SovietDeployUnlocksSovietTech(t);
        SovietSharedAirfield(t);
        SovietPackReturnsSovietMcv(t);
#endif
    }

    private static void DefaultFaction(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        t.Equal(Faction.Allied, world.PlayerFaction, "世界默认按盟军");
    }

    private static void AlliedScenario(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        Scenario.Build(world);

        t.Equal(Faction.Allied, world.PlayerFaction, "默认布景把世界标记为盟军");
        t.Check(world.Units.Any(u => u.Type == "amcv" && u.Owner == Scenario.PlayerOwner),
            "盟军开局有一辆盟军基地车");
        t.Check(world.Units.Any(u => u.Type == "gtnk" && u.Owner == Scenario.PlayerOwner),
            "盟军开局有灰熊坦克");
    }

#if NEX_BETA
    private static void SovietScenario(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        Scenario.Build(world, Faction.Soviet);

        t.Equal(Faction.Soviet, world.PlayerFaction, "布景把世界标记为苏军");
        t.Check(world.Units.Any(u => u.Type == "smcv" && u.Owner == Scenario.PlayerOwner),
            "苏军开局有苏军基地车");
        t.Check(!world.Units.Any(u => u.Type == "amcv" && u.Owner == Scenario.PlayerOwner),
            "苏军玩家拿不到盟军基地车");
        t.Check(world.Units.Any(u => u.Type == "htnk" && u.Owner == Scenario.PlayerOwner),
            "苏军开局有犀牛坦克");
        t.Check(world.Units.Any(u => u.Type == "htk" && u.Owner == Scenario.PlayerOwner),
            "苏军开局有防空履带车");
        t.Check(world.Units.Any(u => u.Type == "mtnk" && u.Owner == Scenario.PlayerOwner),
            "苏军开局有天启坦克");
        t.Check(!world.Units.Any(u => u.Type == "gtnk"), "苏军开局不再出现盟军灰熊");
        t.Check(world.Units.Any(u => u.Type == "gi" && u.Owner == Scenario.EnemyOwner),
            "敌方换成盟军步兵");
        t.Check(world.Units.Any(u => u.Type == "zep" && u.Owner == Scenario.PlayerOwner),
            "地图右上的调试布景换成苏军空军");
    }

    /// <summary>苏军基地车展开后，科技树只解锁苏军磁能反应堆，盟军电厂链不会掺进来。</summary>
    private static void SovietDeployUnlocksSovietTech(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        Scenario.Build(world, Faction.Soviet);

        var mcv = world.Units.First(u => u.Type == "smcv" && u.Owner == Scenario.PlayerOwner);
        mcv.Deploy();

        // 展开动作之后主建筑还要播完施工动画才算完工
        for (var i = 0; i < 200; i++)
        {
            world.Update(0.05f);
            if (world.HasCompletedStructure(Scenario.PlayerOwner, BuildingCatalog.ConstructionYard))
                break;
        }

        t.Check(world.HasCompletedStructure(Scenario.PlayerOwner, BuildingCatalog.ConstructionYard),
            "苏军基地车展开成基地主建筑");
        t.Check(world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.SovietPowerPlant),
            "展开后只能先造苏军磁能反应堆");
        t.Check(!world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.SovietBarracks),
            "磁能反应堆没造好，苏军兵营仍锁着");
        t.Check(!world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.Refinery),
            "没有盟军电厂，盟军精炼厂同样锁着");
    }

    /// <summary>两阵营共用机场：苏军矿厂建成后机场就该解锁
    /// （原版 GAAIRC 前置 GAREFN + GACNST），不能再要盟军兵营与盟军电厂。</summary>
    private static void SovietSharedAirfield(TestRunner t)
    {
        var world = new GameWorld(16, 16);

        var yardDef = BuildingCatalog.ConstructionYardDef;
        world.PlaceStructure(BuildingCatalog.ConstructionYard, 0, 1, 1,
            yardDef.Width, yardDef.Height, 0);
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Airfield), "没有矿厂时机场锁着");

        var refineryDef = BuildingCatalog.SovietRefineryDef;
        world.PlaceStructure(BuildingCatalog.SovietRefinery, 0, 1, 6,
            refineryDef.Width, refineryDef.Height, 0);

        t.Check(world.IsUnlocked(0, BuildingCatalog.Airfield), "苏军矿厂建成后共用机场解锁");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Barracks), "苏军阵营不会因此解锁盟军兵营链");
    }

    /// <summary>苏军玩家把基地打包回基地车时，还原出来的必须是苏军基地车。</summary>
    private static void SovietPackReturnsSovietMcv(TestRunner t)
    {
        var world = new GameWorld(32, 32) { PlayerFaction = Faction.Soviet };

        var yardDef = BuildingCatalog.ConstructionYardDef;
        var yard = world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner,
            6, 6, yardDef.Width, yardDef.Height, 0);
        t.Check(yard is not null, "放下基地主建筑");
        if (yard is null)
            return;

        t.Check(world.BeginPackStructure(yard, 12.5f, 12.5f), "基地主建筑可以打包");

        for (var i = 0; i < 200; i++)
        {
            world.Update(0.05f);
            if (world.Units.Any(u => u.Type == "smcv" && u.Owner == Scenario.PlayerOwner))
                break;
        }

        t.Check(world.Units.Any(u => u.Type == "smcv" && u.Owner == Scenario.PlayerOwner),
            "苏军基地打包后还原成苏军基地车");
        t.Check(!world.Units.Any(u => u.Type == "amcv"), "不会还原成盟军基地车");
    }
#endif
}
