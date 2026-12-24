using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 悬浮单位：机器人坦克贴着地面浮空，寻路时可以越过水面，普通载具仍被水挡住；
/// 机器人转向更快，并且一边转弯一边前进。
/// </summary>
internal static class HoverTests
{
    public static void Run(TestRunner t)
    {
        RuleFlagsHover(t);
        SpawnCopiesHoverFlag(t);
        WaterBlocksGroundVehicles(t);
        HoverVehicleCrossesWater(t);
        RobotTurnsWhileMoving(t);
    }

    private static void RuleFlagsHover(TestRunner t)
    {
        var robo = UnitRules.Get("robo");
        t.Check(robo is not null && robo.Hover, "机器人坦克的规则开启悬浮");
        t.Check(robo is not null && robo.TurnWhileMoving, "机器人坦克的规则开启边转弯边移动");

        t.EqualFloat(300f, UnitCatalog.BodyTurnRateFor("robo"), "机器人坦克车体转速 300 度/秒");
        t.EqualFloat(360f, UnitCatalog.TurretTurnRateFor("robo"), "机器人坦克炮塔转速 360 度/秒");
        t.Check(UnitCatalog.TurretTurnRateFor("robo") > UnitCatalog.BodyTurnRateFor("robo"),
            "炮塔比车体更快");

        var gtnk = UnitRules.Get("gtnk");
        t.Check(gtnk is not null && !gtnk.Hover, "普通坦克不悬浮");
        t.Check(gtnk is not null && !gtnk.TurnWhileMoving, "普通坦克仍然先转身再移动");
    }

    private static void SpawnCopiesHoverFlag(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var robo = world.Spawn("robo", Scenario.PlayerOwner, 4.5f, 4.5f, 2f);
        var gtnk = world.Spawn("gtnk", Scenario.PlayerOwner, 6.5f, 4.5f, 2f);

        t.Check(robo.IsHovering, "机器人坦克生成后带悬浮标记");
        t.Check(robo.TurnsWhileMoving, "机器人坦克生成后带边转弯边移动标记");
        t.Check(!gtnk.IsHovering, "普通坦克生成后没有悬浮标记");
    }

    /// <summary>车头默认朝东、指令向西：机器人边走边转，普通坦克先转完再起步。</summary>
    private static void RobotTurnsWhileMoving(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var robo = world.Spawn("robo", Scenario.PlayerOwner, 6.5f, 6.5f, 2f);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 6.5f, 10.5f, 2f);

        world.OrderMove(robo, 2.5f, 6.5f);
        world.OrderMove(tank, 2.5f, 10.5f);

        // 0.25 秒还不够把车头掉 180 度（300 度/秒也要 0.6 秒），只有边走边转的车会挪位
        for (var i = 0; i < 5; i++)
            world.Update(0.05f);

        t.Check(robo.X < 6.2f, "机器人坦克边走边转，0.25 秒内已经起步");
        t.Check(MathF.Abs(tank.X - 6.5f) < 0.05f, "普通坦克还在原地转身，没有挪动");
    }

    /// <summary>横贯全图的水面：普通载具原地不动，悬浮单位能直接开过去。</summary>
    private static void WaterBlocksGroundVehicles(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        world.FillTerrain(0, 8, 16, 2, TerrainType.Water);

        t.Check(!world.IsPassable(4, 8), "水面默认不可通行");
        t.Check(world.IsPassable(4, 8, false, true), "允许过水时水面可通行");

        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 4.5f, 4.5f, 3f);
        world.OrderMove(tank, 4.5f, 12.5f);
        for (var i = 0; i < 120; i++)
            world.Update(0.05f);

        t.Check(tank.Y < 8f, "普通载具被水面挡住");
    }

    private static void HoverVehicleCrossesWater(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        world.FillTerrain(0, 8, 16, 2, TerrainType.Water);

        var robo = world.Spawn("robo", Scenario.PlayerOwner, 4.5f, 4.5f, 2f);
        world.OrderMove(robo, 4.5f, 12.5f);
        for (var i = 0; i < 120; i++)
            world.Update(0.05f);

        t.Check(robo.Y > 10f, "悬浮单位越过水面到达对岸");
    }
}
