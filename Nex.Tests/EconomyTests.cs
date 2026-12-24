using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>建筑维修与出售：逐帧回血、按恢复量扣费、资金见底停工、出售退款与状态清理。</summary>
internal static class EconomyTests
{
    public static void Run(TestRunner t)
    {
        RepairBasics(t);
        RepairChargesAsItHeals(t);
        RepairStopsWhenFull(t);
        RepairRequiresFinishedBuilding(t);
        SellRefundsAndClearsRepair(t);
        DestroyedBuildingIsNotDismantled(t);
    }

    /// <summary>新世界里的建筑一律落在空地，初始资金 10000。</summary>
    private static GameWorld NewWorld()
    {
        var world = new GameWorld(16, 16);
        if (world.Credits != 10000)
            throw new InvalidOperationException("初始资金应为 10000");

        return world;
    }

    private static Structure Place(GameWorld world, string type, bool complete = true)
        => world.PlaceStructure(type, 0, 2, 2, 2, 2, BuildingCatalog.Get(type).Cost, complete)
            ?? throw new InvalidOperationException($"无法放置 {type}");

    private static void RepairBasics(TestRunner t)
    {
        var world = NewWorld();
        var plant = Place(world, BuildingCatalog.PowerPlant);

        t.Check(!world.IsRepairing(plant), "满血建筑默认不在维修中");
        t.Check(!world.ToggleRepair(plant), "满血建筑不能开始维修");

        plant.TakeDamage(400f);
        t.EqualFloat(500f, plant.Hp, "电厂受创后剩 500 耐久");

        t.Check(world.ToggleRepair(plant), "受损建筑可以开始维修");
        t.Check(world.IsRepairing(plant), "开始后进入维修状态");
        t.Equal(67, world.RepairCost(plant), "缺失 400/900 耐久的维修价为原造价 600 的 25% 向上取整");

        t.Check(!world.ToggleRepair(plant), "维修中再点一次返回 false 表示只是切换");
        t.Check(!world.IsRepairing(plant), "再点一次就停工");
    }

    private static void RepairChargesAsItHeals(TestRunner t)
    {
        var world = NewWorld();
        var plant = Place(world, BuildingCatalog.PowerPlant);
        plant.TakeDamage(400f);

        var creditsBefore = world.Credits;
        t.Check(world.ToggleRepair(plant), "受损建筑开始维修");

        world.Update(1f);
        t.Check(world.IsRepairing(plant), "一帧后仍在维修中");
        t.EqualFloat(612.5f, plant.Hp, "一秒恢复 900/8 = 112.5 点耐久");
        t.Equal(creditsBefore - 18, world.Credits, "这一秒的恢复量按 25% 造价比例扣 18 元");

        var creditsAfter = world.Credits;
        t.Check(!world.ToggleRepair(plant), "再点一次停工");
        world.Update(1f);
        t.EqualFloat(612.5f, plant.Hp, "停工后耐久不再上涨");
        t.Equal(creditsAfter, world.Credits, "停工后不再扣维修费");
    }

    private static void RepairStopsWhenFull(TestRunner t)
    {
        var world = NewWorld();
        var plant = Place(world, BuildingCatalog.PowerPlant);
        var creditsBefore = world.Credits;

        // 只剩 1 点耐久，相当于几乎把整栋楼修一遍
        plant.TakeDamage(899f);
        t.Check(world.ToggleRepair(plant), "残血建筑开始维修");

        for (var i = 0; i < 400 && world.IsRepairing(plant); i++)
            world.Update(0.05f);

        t.EqualFloat(900f, plant.Hp, "修满后耐久等于上限");
        t.Check(!world.IsRepairing(plant), "修满后自动退出维修状态");
        t.Equal(0, world.RepairCost(plant), "修满后维修价为 0");

        var spent = creditsBefore - world.Credits;
        t.Check(spent >= 148 && spent <= 150, $"修满一栋电厂共花约 150 元（25% 造价），实际 {spent}");
    }

    private static void RepairRequiresFinishedBuilding(TestRunner t)
    {
        var world = NewWorld();
        var plant = Place(world, BuildingCatalog.PowerPlant, complete: false);

        t.Check(plant.IsUnderConstruction, "不开工时建筑处于施工状态");
        t.Check(!world.ToggleRepair(plant), "施工中的建筑不能开始维修");
    }

    private static void SellRefundsAndClearsRepair(TestRunner t)
    {
        var world = NewWorld();
        var barracks = Place(world, BuildingCatalog.Barracks);
        barracks.TakeDamage(300f);

        var creditsBefore = world.Credits;
        t.Check(world.ToggleRepair(barracks), "兵营开始维修");
        world.Update(0.5f);
        var creditsAfterRepair = world.Credits;

        t.Equal(250, world.SellRefund(barracks), "出售返还造价 500 的一半");
        t.Check(world.Sell(barracks), "在线建筑可以出售");

        var refund = world.Credits - creditsAfterRepair;
        t.Check(refund >= 250 && refund <= 251, $"出售后返还约 250 元，实际 {refund}");
        t.Check(!world.IsRepairing(barracks), "出售后维修状态一并取消");
        t.Check(world.Structures.Count == 0, "出售后建筑从世界里移除");

        // 出售属于有序拆除：表现层据此不在原地补废墟焦痕
        t.Check(world.WasDismantled(barracks.Id), "出售的建筑记为有序拆除");
        world.ForgetDismantled(barracks.Id);
        t.Check(!world.WasDismantled(barracks.Id), "拆除记录被表现层消费后清空");

        t.Check(world.Credits < creditsBefore + 250, "维修期间扣掉的费用不会因出售退回");
    }

    /// <summary>被击毁的建筑不属于拆除，地面上仍要留废墟焦痕。</summary>
    private static void DestroyedBuildingIsNotDismantled(TestRunner t)
    {
        var world = NewWorld();
        var plant = Place(world, BuildingCatalog.PowerPlant);

        plant.TakeDamage(plant.MaxHp + 1f);
        world.Update(0.05f);

        t.Check(world.Structures.Count == 0, "被击毁的建筑离开场地");
        t.Check(!world.WasDismantled(plant.Id), "战损建筑不按拆除处理");
    }
}
