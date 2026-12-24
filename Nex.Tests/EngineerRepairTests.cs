using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 工程师占领与一厂多产品：工程师贴到敌方已完工建筑后易主并消耗自身；
/// 同时验证一座工厂多产品排队、各自计费与退款的规则。
/// </summary>
internal static class EngineerRepairTests
{
    public static void Run(TestRunner t)
    {
        EngineerCapturesEnemyBuilding(t);
        EngineerCannotCaptureOwnBuilding(t);
        EngineerCannotCaptureUnderConstruction(t);
        CaptureClearsOriginalProduction(t);
        FactoryProducesTwoProducts(t);
        QueueLimitsAndRefundArePerProduct(t);
    }

    private static GameWorld NewWorld()
    {
        var world = new GameWorld(24, 24);
        if (world.Credits != 10000)
            throw new InvalidOperationException("初始资金应为 10000");

        return world;
    }

    private static Structure Place(GameWorld world, string type, int owner, int x, int y,
        bool complete = true)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, owner, x, y, definition.Width, definition.Height,
            definition.Cost, complete)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }

    private static void EngineerCapturesEnemyBuilding(TestRunner t)
    {
        var world = NewWorld();
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.EnemyOwner, 8, 8);

        // 兵营占 (8,8)~(9,9)，工程师站在左边贴墙的位置：到建筑矩形的距离只有半格
        var engineer = world.Spawn(ProductCatalog.EngineerType, Scenario.PlayerOwner, 7.5f, 9f, 2.4f);
        world.OrderAttack(new[] { engineer }, barracks);

        world.Update(0.01f);

        t.Equal(Scenario.PlayerOwner, barracks.Owner, "工程师接触敌楼后建筑易主");
        t.Equal(0, world.Units.Count, "占领后工程师被消耗，不留在场上");
        t.Check(!world.IsSelected(engineer), "被消耗的工程师从选择里剔除");
    }

    private static void EngineerCannotCaptureOwnBuilding(TestRunner t)
    {
        var world = NewWorld();
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.PlayerOwner, 8, 8);
        var engineer = world.Spawn(ProductCatalog.EngineerType, Scenario.PlayerOwner, 7.5f, 9f, 2.4f);
        world.OrderAttack(new[] { engineer }, barracks);

        world.Update(0.01f);

        t.Equal(Scenario.PlayerOwner, barracks.Owner, "己方建筑不会被工程师改归属");
        t.Equal(1, world.Units.Count, "工程师仍然留在场上");
    }

    private static void EngineerCannotCaptureUnderConstruction(TestRunner t)
    {
        var world = NewWorld();
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.EnemyOwner, 8, 8, complete: false);
        var engineer = world.Spawn(ProductCatalog.EngineerType, Scenario.PlayerOwner, 7.5f, 9f, 2.4f);
        world.OrderAttack(new[] { engineer }, barracks);

        world.Update(0.01f);

        t.Equal(Scenario.EnemyOwner, barracks.Owner, "施工中的建筑不能占领");
        t.Equal(1, world.Units.Count, "工程师没有被消耗");
    }

    private static void CaptureClearsOriginalProduction(TestRunner t)
    {
        var world = NewWorld();
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.EnemyOwner, 8, 8);
        t.Check(world.EnqueueProduction(barracks, ProductCatalog.GiType), "敌楼先排了一个 GI");

        var engineer = world.Spawn(ProductCatalog.EngineerType, Scenario.PlayerOwner, 7.5f, 9f, 2.4f);
        world.OrderAttack(new[] { engineer }, barracks);
        world.Update(0.01f);

        t.Equal(Scenario.PlayerOwner, barracks.Owner, "建筑已经易主");
        t.Equal(0, world.QueuedCountFor(Scenario.EnemyOwner, ProductCatalog.GiType),
            "易主后原主人的生产队列被清空");
    }

    private static void FactoryProducesTwoProducts(TestRunner t)
    {
        var world = NewWorld();
        // 有电才按全速生产：兵营耗电，先放一座电厂把电力拉正
        Place(world, BuildingCatalog.PowerPlant, Scenario.PlayerOwner, 12, 8);
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.PlayerOwner, 8, 8);

        t.Check(world.EnqueueProduction(barracks, ProductCatalog.EngineerType), "兵营可以生产工程师");
        t.Check(world.EnqueueProduction(barracks, ProductCatalog.GiType), "同一座兵营还能并排排 GI");

        for (var i = 0; i < 200 && world.ProductionQueueCount(barracks) > 0; i++)
            world.Update(0.1f);

        t.Equal(0, world.ProductionQueueCount(barracks), "两种产品都已完成");

        var engineer = false;
        var gi = false;
        foreach (var unit in world.Units)
        {
            if (unit.Type == ProductCatalog.EngineerType)
                engineer = true;
            else if (unit.Type == ProductCatalog.GiType)
                gi = true;
        }

        t.Check(engineer, "工程师已经出厂");
        t.Check(gi, "GI 已经出厂");
    }

    private static void QueueLimitsAndRefundArePerProduct(TestRunner t)
    {
        var world = NewWorld();
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.PlayerOwner, 8, 8);
        var credits = world.Credits;

        t.Check(world.EnqueueProduction(barracks, ProductCatalog.EngineerType), "先排一个工程师");
        t.Equal(credits - 500, world.Credits, "工程师扣 500");
        t.Equal(1, world.ProductionQueueCount(barracks, ProductCatalog.EngineerType), "工程师队列为 1");
        t.Equal(0, world.ProductionQueueCount(barracks, ProductCatalog.GiType), "GI 队列仍为 0");

        t.Check(!world.EnqueueProduction(barracks, ProductCatalog.GrizzlyType),
            "兵营不能生产坦克");
        t.Check(!ProductCatalog.CanProduce(barracks.Type, ProductCatalog.MirageType),
            "兵营造不了幻影坦克");

        t.Check(world.CancelProduction(Scenario.PlayerOwner, ProductCatalog.EngineerType),
            "取消工程师会退款");
        t.Equal(credits, world.Credits, "退款后资金回到原值");
        t.Equal(0, world.ProductionQueueCount(barracks, ProductCatalog.EngineerType),
            "取消后工程师队列清空");

        // 每种产品各有 5 个的上限：同一座兵营排满 5 个工程师后第 6 个失败
        for (var i = 0; i < 5; i++)
            t.Check(world.EnqueueProduction(barracks, ProductCatalog.EngineerType), $"第 {i + 1} 个工程师入队");

        t.Check(!world.EnqueueProduction(barracks, ProductCatalog.EngineerType),
            "同一种产品排满 5 个后不能再排");
    }
}
