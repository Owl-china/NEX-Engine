using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 登陆艇（原版运输船）：只能在水面行驶，按 Size 占用载员容量装载载具，
/// 靠岸后可以把船上的单位卸到陆地上。
/// </summary>
internal static class TransportTests
{
    public static void Run(TestRunner t)
    {
#if NEX_BETA
        TransportDoorsTests.Run(t);
#endif
        LandingCraftIsNaval(t);
        ShipsOnlySailOnWater(t);
        HoveringShipCrossesShoreline(t);
        VehiclesWalkOntoShip(t);
        BoardingIsOneAtATime(t);
        UnloadStopsTheShip(t);
        UnloadAllIsReverseOrder(t);
        LoadAndUnloadVehicles(t);
        CapacityLimitsLoading(t);
        NavalYardBuildsShipOnWater(t);
    }

    private static void LandingCraftIsNaval(TestRunner t)
    {
        var lcrf = UnitRules.Get("lcrf");
        t.Check(lcrf is not null && lcrf.Naval, "登陆艇从船坞的水面出港");
        t.Check(lcrf is not null && lcrf.Hover, "登陆艇悬浮，可以越过岸线");
        t.Check(lcrf is not null && lcrf.Passengers == 12, "登陆艇载员容量 12");
        t.Check(lcrf is not null && lcrf.Size == 16, "登陆艇本身占位 16，装不进别的船");
    }

    /// <summary>左侧陆地、右侧水面的小地图。</summary>
    private static GameWorld WaterWorld()
    {
        var world = new GameWorld(16, 16);
        world.FillTerrain(8, 0, 8, 16, TerrainType.Water);
        return world;
    }

    private static void ShipsOnlySailOnWater(TestRunner t)
    {
        var world = WaterWorld();
        t.Check(!world.IsPassable(2, 2, false, false, true), "不悬浮的船不能开上陆地");
        t.Check(world.IsPassable(10, 5, false, false, true), "不悬浮的船只能在水面通行");
        t.Check(!world.IsPassable(10, 5, false, false, false), "普通载具不能走水面");
    }

    /// <summary>悬浮的登陆艇是两栖的：水面与陆地都能开，来回穿过岸线。</summary>
    private static void HoveringShipCrossesShoreline(TestRunner t)
    {
        var world = WaterWorld();
        t.Check(world.IsPassable(10, 5, false, true, true), "悬浮船能在水面通行");
        t.Check(world.IsPassable(2, 2, false, true, true), "悬浮船能在陆地通行");

        var ship = world.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 3f);
        t.Check(ship.IsHovering, "登陆艇生成时带上了悬浮");

        // 水面 → 陆地
        world.OrderMove(ship, 3.5f, 5.5f);
        for (var i = 0; i < 160; i++)
            world.Update(0.05f);
        t.Check(ship.X < 8f, "登陆艇越过岸线开上陆地");

        // 陆地 → 水面
        world.OrderMove(ship, 13.5f, 5.5f);
        for (var i = 0; i < 160; i++)
            world.Update(0.05f);
        t.Check(ship.X > 8f, "登陆艇能从陆地开回水面");
    }

    /// <summary>悬浮船停在陆地上时，载具要自己开到登船点。</summary>
    private static void VehiclesWalkOntoShip(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var ship = world.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 1f);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 4.5f, 5.5f, 2f);

        world.OrderLoad(new[] { tank }, ship);

#if NEX_BETA
        t.Check(tank.GoalX<ship.X && MathF.Abs(tank.GoalY-ship.Y)<.6f,"上船目标在艇尾坡道前");
#else
        t.Equal((int)MathF.Floor(ship.X), (int)MathF.Floor(tank.GoalX), "上船目标取运输船所在的列");
        t.Equal((int)MathF.Floor(ship.Y), (int)MathF.Floor(tank.GoalY), "上船目标取运输船所在的行");
#endif

        // 离得还远时不能凭空装船，得自己开过去
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);
        t.Check(!tank.IsLoaded, "离船还远时不会提前上船");
        t.Check(tank.X > 5f, "载具自己朝船开过去");

        for (var i = 0; i < 400 && !tank.IsLoaded; i++)
            world.Update(0.05f);
        t.Check(tank.IsLoaded, "开到船边走进船体才装进船里");
        t.EqualFloat(ship.X, tank.X, "上船后位置钉在船上");
    }

    /// <summary>多个载具同时到达船边时，船要一个一个收，不能同一帧全进去。</summary>
    private static void BoardingIsOneAtATime(TestRunner t)
    {
        var world = WaterWorld();
        var ship = world.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 1f);
        var first = world.Spawn("gtnk", Scenario.PlayerOwner, 7.5f, 5.5f, 2f);
        var second = world.Spawn("gtnk", Scenario.PlayerOwner, 7.5f, 6.5f, 2f);

        world.OrderLoad(new[] { first, second }, ship);
        world.Update(0.05f);
        t.Equal(1, ship.Cargo.Count, "同一帧只有一个载具上船");

        // 过了上船间隔，第二个才跟着进去
        for (var i = 0; i < 20 && ship.Cargo.Count < 2; i++)
            world.Update(0.05f);
        t.Equal(2, ship.Cargo.Count, "过一会儿第二个也上船");
    }

    /// <summary>卸货时运输船必须停住；一开动就取消剩余的卸货队列。</summary>
    private static void UnloadStopsTheShip(TestRunner t)
    {
        var world = WaterWorld();
        var ship = world.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 3f);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 7.5f, 5.5f, 2f);

        ship.Cargo.Add(tank);
        tank.EnterTransport(ship);

        world.OrderMove(ship, 13.5f, 5.5f);
        world.Update(0.05f);
        t.Check(ship.State == UnitState.Moving, "测试前置：船正在航行");

        world.OrderUnloadAll(ship);
        t.Check(ship.State == UnitState.Idle, "按 F 卸货时运输船先停下来");

        // 边走边卸不行：重新下达移动指令会取消剩下的卸载
        world.OrderMove(ship, 13.5f, 5.5f);
        world.Update(0.05f);
        t.Check(!ship.IsUnloading, "船一开动就取消剩余卸载");
        t.Check(tank.IsLoaded, "还没卸下来的乘客留在船上");
    }

    /// <summary>按 F 卸货：最后上船的先下来，两个乘客之间隔一段时间。</summary>
    private static void UnloadAllIsReverseOrder(TestRunner t)
    {
        var world = WaterWorld();
        var ship = world.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 1f);
        var first = world.Spawn("gtnk", Scenario.PlayerOwner, 5.5f, 3.5f, 2f);
        var second = world.Spawn("gtnk", Scenario.PlayerOwner, 5.5f, 7.5f, 2f);

        // 按「先上 first、再上 second」的顺序装船
        ship.Cargo.Add(first);
        first.EnterTransport(ship);
        ship.Cargo.Add(second);
        second.EnterTransport(ship);

        world.OrderUnloadAll(ship);
        t.Check(ship.IsUnloading, "按下卸货后船进入逐个放人的状态");

        // 刚按下的这一小会儿还没人下车
        world.Update(0.05f);
        t.Check(first.IsLoaded && second.IsLoaded, "卸货有一个间隔，不会同一帧全放出来");

        // 过了间隔，最后上船的 second 先下来
        for (var i = 0; i < 8; i++)
            world.Update(0.05f);
        t.Check(!second.IsLoaded, "最后上船的先下来");
        t.Check(first.IsLoaded, "先上船的还在船上");

        // 再过一段，first 才下来，船舱清空
        for (var i = 0; i < 8; i++)
            world.Update(0.05f);
        t.Check(!first.IsLoaded, "接着放出下一个乘客");
        t.Equal(0, ship.Cargo.Count, "全部放完后船舱清空");
        t.Check(!ship.IsUnloading, "放完后自动结束卸货状态");
    }

    private static void LoadAndUnloadVehicles(TestRunner t)
    {
        var world = WaterWorld();
        var ship = world.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 3f);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 6.5f, 5.5f, 2f);

        world.OrderLoad(new[] { tank }, ship);
        for (var i = 0; i < 240 && !tank.IsLoaded; i++)
            world.Update(0.05f);

        t.Check(tank.IsLoaded, "坦克走到船边就上船");
        t.Check(ship.Cargo.Contains(tank), "船上的载货清单里有这辆坦克");
        t.Equal(3, ship.CargoUsed, "坦克占用 3 点载员容量");

        // 船上的载具跟着船走
        world.OrderMove(ship, 9.5f, 7.5f);
        for (var i = 0; i < 60; i++)
            world.Update(0.05f);
        t.EqualFloat(ship.X, tank.X, "船上的载具位置跟着船走");

        // 按 F 才会卸货，放到最近的岸上
        world.OrderUnloadAll(ship);
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);
        t.Check(!tank.IsLoaded, "按 F 之后乘客下船");
        t.Equal(0, ship.Cargo.Count, "卸载后船舱清空");
        t.Equal(TerrainType.Clear, world.TerrainAt((int)MathF.Floor(tank.X), (int)MathF.Floor(tank.Y)),
            "单位被卸到陆地上");
    }

    private static void CapacityLimitsLoading(TestRunner t)
    {
        var world = WaterWorld();
        var ship = world.Spawn("lcrf", Scenario.PlayerOwner, 10.5f, 5.5f, 3f);

        var tanks = new List<Unit>();
        for (var i = 0; i < 5; i++)
            tanks.Add(world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f + i * 1.2f, 3.5f + i, 2f));

        for (var i = 0; i < 4; i++)
        {
            t.Check(ship.CanCarry(tanks[i]), $"第 {i + 1} 辆坦克装得下");
            ship.Cargo.Add(tanks[i]);
        }

        t.Equal(12, ship.CargoUsed, "四辆 Size=3 的坦克正好占满 12 点容量");
        t.Check(!ship.CanCarry(tanks[4]), "第五辆坦克装不下");
    }

    /// <summary>海军船坞只能落在水面上，造出来的登陆艇也要从水面出厂。</summary>
    private static void NavalYardBuildsShipOnWater(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        world.FillTerrain(4, 4, 12, 10, TerrainType.Water);

        var power = BuildingCatalog.PowerPlantDef;
        world.PlaceStructure(power.Type, Scenario.PlayerOwner, 4, 2, power.Width, power.Height, 0);

        var yard = world.PlaceStructure(BuildingCatalog.NavalYard, Scenario.PlayerOwner,
            6, 6, BuildingCatalog.NavalYardDef.Width, BuildingCatalog.NavalYardDef.Height, 0);
        t.Check(yard is not null, "海军船坞可以建在水面上");
        if (yard is null)
            return;

        t.Check(world.EnqueueProduction(yard, ProductCatalog.LandingCraftType), "船坞可以下单登陆艇");

        for (var i = 0; i < 400 && !world.Units.Any(unit => unit.Type == "lcrf"); i++)
            world.Update(0.1f);

        var ship = world.Units.FirstOrDefault(unit => unit.Type == "lcrf");
        t.Check(ship is not null, "船坞完工后造出登陆艇");
        if (ship is null)
            return;

        t.Equal(TerrainType.Water,
            world.TerrainAt((int)MathF.Floor(ship.X), (int)MathF.Floor(ship.Y)),
            "登陆艇出在水面上");
    }
}
