using System;
using Nex.Core;

#if NEX_BETA
namespace Nex.Tests;

/// <summary>
/// 苏军建筑与科技树（β）：17 座建筑的注册、生产工厂类别、
/// 苏军维修厂、工业工厂折扣以及矿厂/工厂的共用逻辑。
/// </summary>
internal static class SovietBuildingsTests
{
    private static readonly string[] SovietBuildings =
    {
        BuildingCatalog.SovietPowerPlant, BuildingCatalog.SovietBarracks, BuildingCatalog.SovietRefinery,
        BuildingCatalog.SovietWarFactory, BuildingCatalog.SovietRadar, BuildingCatalog.SovietNavalYard,
        BuildingCatalog.SovietServiceDepot, BuildingCatalog.SovietBattleLab,
        BuildingCatalog.SovietNuclearReactor, BuildingCatalog.SovietIndustrialPlant,
        BuildingCatalog.SovietWall, BuildingCatalog.SovietSentryGun, BuildingCatalog.SovietFlakCannon,
        BuildingCatalog.SovietTeslaCoil, BuildingCatalog.SovietBunker,
        BuildingCatalog.SovietIronCurtain, BuildingCatalog.SovietMissileSilo,
    };

    public static void Run(TestRunner t)
    {
        AllTypesAreRegistered(t);
        SovietFactoriesProduceSharedProducts(t);
        SovietDepotRepairsVehicles(t);
        IndustrialPlantDiscountsVehicles(t);
    }

    private static void AllTypesAreRegistered(TestRunner t)
    {
        foreach (var type in SovietBuildings)
        {
            t.Check(BuildingCatalog.Contains(type), $"{type} 在建筑清单里");
            t.Equal(type, BuildingCatalog.Get(type).Type, $"{type} 能查到自己的定义");
        }

        t.EqualFloat(150f, BuildingCatalog.Get(BuildingCatalog.SovietPowerPlant).Power, "磁能反应堆供电 150");
        t.EqualFloat(2000f, BuildingCatalog.Get(BuildingCatalog.SovietNuclearReactor).Power, "核反应堆供电 2000");
        t.EqualFloat(400f, BuildingCatalog.Get(BuildingCatalog.SovietSentryGun).MaxHp, "哨戒炮耐久 400");
        t.EqualFloat(600f, BuildingCatalog.Get(BuildingCatalog.SovietTeslaCoil).MaxHp, "磁能线圈耐久 600");
    }

    private static void SovietFactoriesProduceSharedProducts(TestRunner t)
    {
        var world = NewWorld();
        var barracks = Place(world, BuildingCatalog.SovietBarracks, Scenario.PlayerOwner, 2, 2);
        var factory = Place(world, BuildingCatalog.SovietWarFactory, Scenario.PlayerOwner, 6, 2);
        var yard = Place(world, BuildingCatalog.SovietNavalYard, Scenario.PlayerOwner, 12, 2);
        var refinery = Place(world, BuildingCatalog.SovietRefinery, Scenario.PlayerOwner, 2, 8);

        t.Check(world.EnqueueProduction(barracks, ProductCatalog.ConscriptType), "苏军兵营能造动员兵");
        t.Check(world.EnqueueProduction(factory, ProductCatalog.RhinoType), "苏军战车工厂能造犀牛坦克");
        t.Check(world.EnqueueProduction(yard, ProductCatalog.SovietTransportType), "苏军船坞能造运输艇");
        t.Check(!world.EnqueueProduction(barracks, ProductCatalog.RhinoType), "兵营不能造坦克");

        // 建造栏图标靠 CanProduce 判断「手上有对应的工厂」，苏军建筑要按工厂类别认
        t.Check(ProductCatalog.CanProduce(barracks.Type, ProductCatalog.ConscriptType),
            "苏军兵营按兵营类别认出动员兵");
        t.Check(ProductCatalog.CanProduce(factory.Type, ProductCatalog.RhinoType),
            "苏军战车工厂按战车工厂类别认出犀牛坦克");
        t.Check(!ProductCatalog.CanProduce(barracks.Type, ProductCatalog.RhinoType),
            "苏军兵营认不出坦克");

        t.Check(BuildingCatalog.IsRefinery(refinery.Type), "苏军矿厂算作矿厂");
        t.Check(BuildingCatalog.IsRefinery(BuildingCatalog.Refinery), "盟军精炼厂同样算矿厂");
        t.Check(!BuildingCatalog.IsRefinery(BuildingCatalog.PowerPlant), "电厂不算矿厂");
    }

    private static void SovietDepotRepairsVehicles(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.SovietServiceDepot, Scenario.PlayerOwner, 5, 5);
        var tank = world.Spawn("htnk", Scenario.PlayerOwner, 10.5f, 6.5f, 1.8f);
        tank.TakeDamage(200f);

        var before = tank.Hp;
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(tank.Hp > before, "苏军维修厂修复半径内的友军载具");
    }

    private static void IndustrialPlantDiscountsVehicles(TestRunner t)
    {
        var world = NewWorld();
        var fullPrice = world.ProductionCostFor(Scenario.PlayerOwner, ProductCatalog.Rhino);
        t.Equal(ProductCatalog.Rhino.Cost, fullPrice, "没有工业工厂时按原价生产");

        Place(world, BuildingCatalog.SovietIndustrialPlant, Scenario.PlayerOwner, 5, 5);

        var discounted = world.ProductionCostFor(Scenario.PlayerOwner, ProductCatalog.Rhino);
        t.Equal((int)MathF.Ceiling(ProductCatalog.Rhino.Cost * 0.75f), discounted,
            "工业工厂让载具造价降低 25%");
        t.Equal(ProductCatalog.Conscript.Cost,
            world.ProductionCostFor(Scenario.PlayerOwner, ProductCatalog.Conscript),
            "工业工厂不影响步兵造价");
    }

    private static GameWorld NewWorld() => new(24, 24);

    private static Structure Place(GameWorld world, string type, int owner, int x, int y)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, owner, x, y, definition.Width, definition.Height, 0, true)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }
}
#endif
