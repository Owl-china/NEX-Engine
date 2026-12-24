using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 盟军科技建筑：维修厂、机器人控制中心、间谍卫星、矿石精炼器、
/// 裂缝发生器、超时空传送仪的注册、科技树与被动功能。
/// </summary>
internal static class AlliedBuildingsTests
{
    private static readonly string[] TechBuildings =
    {
        BuildingCatalog.ServiceDepot, BuildingCatalog.RobotControlCenter,
        BuildingCatalog.SpySat, BuildingCatalog.OrePurifier,
        BuildingCatalog.GapGenerator, BuildingCatalog.Chronosphere,
    };

    public static void Run(TestRunner t)
    {
        AllTypesAreRegistered(t);
        ServiceDepotRepairsVehicles(t);
        OrePurifierRaisesOreValue(t);
        SpySatRevealsTerrain(t);
        GapGeneratorHidesUnits(t);
    }

    private static void AllTypesAreRegistered(TestRunner t)
    {
        foreach (var type in TechBuildings)
        {
            t.Check(BuildingCatalog.Contains(type), $"{type} 在建筑清单里");
            t.Equal(type, BuildingCatalog.Get(type).Type, $"{type} 能查到自己的定义");
        }

        t.EqualFloat(-25f, BuildingCatalog.Get(BuildingCatalog.ServiceDepot).Power, "维修厂耗电 25");
        t.EqualFloat(-100f, BuildingCatalog.Get(BuildingCatalog.RobotControlCenter).Power, "机器人控制中心耗电 100");
        t.EqualFloat(-100f, BuildingCatalog.Get(BuildingCatalog.SpySat).Power, "间谍卫星耗电 100");
        t.EqualFloat(-200f, BuildingCatalog.Get(BuildingCatalog.OrePurifier).Power, "矿石精炼器耗电 200");
        t.EqualFloat(-100f, BuildingCatalog.Get(BuildingCatalog.GapGenerator).Power, "裂缝发生器耗电 100");
        t.EqualFloat(-200f, BuildingCatalog.Get(BuildingCatalog.Chronosphere).Power, "超时空传送仪耗电 200");
    }

    private static void ServiceDepotRepairsVehicles(TestRunner t)
    {
        // 维修厂只修同归属载具：三种情况分开放，避免测试单位互相开火影响血量
        var friendlyWorld = NewWorld();
        Place(friendlyWorld, BuildingCatalog.ServiceDepot, Scenario.PlayerOwner, 5, 5);
        var friendly = friendlyWorld.Spawn("gtnk", Scenario.PlayerOwner, 9.5f, 6.5f, 1.8f);
        friendly.TakeDamage(200f);
        var friendlyBefore = friendly.Hp;
        for (var i = 0; i < 40; i++)
            friendlyWorld.Update(0.05f);
        t.Check(friendly.Hp > friendlyBefore, "维修厂修复半径内的友军载具");

        var enemyWorld = NewWorld();
        Place(enemyWorld, BuildingCatalog.ServiceDepot, Scenario.PlayerOwner, 5, 5);
        var enemy = enemyWorld.Spawn("gtnk", Scenario.EnemyOwner, 9.5f, 6.5f, 1.8f);
        enemy.TakeDamage(200f);
        var enemyBefore = enemy.Hp;
        for (var i = 0; i < 40; i++)
            enemyWorld.Update(0.05f);
        t.EqualFloat(enemyBefore, enemy.Hp, "维修厂不修敌方载具");

        var infantryWorld = NewWorld();
        Place(infantryWorld, BuildingCatalog.ServiceDepot, Scenario.PlayerOwner, 5, 5);
        var infantry = infantryWorld.Spawn("gi", Scenario.PlayerOwner, 9.5f, 6.5f, 1.5f);
        infantry.TakeDamage(50f);
        var infantryBefore = infantry.Hp;
        for (var i = 0; i < 40; i++)
            infantryWorld.Update(0.05f);
        t.EqualFloat(infantryBefore, infantry.Hp, "维修厂不修步兵");
    }

    private static void OrePurifierRaisesOreValue(TestRunner t)
    {
        var world = NewWorld();
        var baseValue = world.OreValuePerUnit(Scenario.PlayerOwner);
        t.Check(baseValue > 0, "没有精炼器时矿石仍有基础收益");

        Place(world, BuildingCatalog.OrePurifier, Scenario.PlayerOwner, 5, 5);

        t.Equal(baseValue + baseValue / 4, world.OreValuePerUnit(Scenario.PlayerOwner),
            "矿石精炼器让卸矿收益提高 25%");
        t.Equal(baseValue, world.OreValuePerUnit(Scenario.EnemyOwner), "敌方没有精炼器时收益不变");
    }

    private static void SpySatRevealsTerrain(TestRunner t)
    {
        var world = NewWorld();
        var fog = new FogOfWar(24, 24);

        fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Unexplored, fog.StateAt(20, 20), "开局远处地形未探索");

        Place(world, BuildingCatalog.SpySat, Scenario.PlayerOwner, 5, 5);
        fog.Recompute(world, Scenario.PlayerOwner);

        t.Check(fog.StateAt(20, 20) != FogState.Unexplored, "间谍卫星建成后全图地形变为已探索");
        t.Check(fog.StateAt(20, 20) != FogState.Visible, "间谍卫星只揭开地形，不提供实时视野");
    }

    private static void GapGeneratorHidesUnits(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.GapGenerator, Scenario.EnemyOwner, 5, 5);

        var hidden = world.Spawn("cons", Scenario.EnemyOwner, 7.5f, 7.5f, 2f);
        var attacker = world.Spawn("gi", Scenario.PlayerOwner, 12.5f, 7.5f, 2f);

        world.OrderAttack(new[] { attacker }, hidden);
        t.Check(attacker.Target is null, "裂缝发生器掩盖的敌方单位无法被点名攻击");

        var visible = world.Spawn("cons", Scenario.EnemyOwner, 12.5f, 15.5f, 2f);
        world.OrderAttack(new[] { attacker }, visible);
        t.Check(attacker.Target == visible, "不在裂缝发生器范围内的敌人仍可正常锁定");
    }

    private static GameWorld NewWorld() => new(24, 24);

    private static Structure Place(GameWorld world, string type, int owner, int x, int y)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, owner, x, y, definition.Width, definition.Height, 0, true)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }
}
