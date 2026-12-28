using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 单位避让与体积碰撞：对向单位不会互相卡死，重叠的载具会被推开（步兵之间无体积碰撞），
/// 被静止友军挡住时会侧移/绕行继续赶路。
/// </summary>
internal static class TrafficTests
{
    public static void Run(TestRunner t)
    {
        HeadOnUnitsReachGoals(t);
        InfantryIdleSlots(t);
        StationaryFriendIsDetoured(t);
        PackedGroupKeepsMoving(t);
        TouchingVehiclesCanMove(t);
        CrowdedGroupsDoNotStall(t);
        StructureDoorwaysAreWalkable(t);
#if NEX_BETA
        VehicleYieldTests.Run(t);
        RefillTraffic(t);
#endif
    }

#if NEX_BETA
    private static void RefillTraffic(TestRunner t)
    {
        var world = new GameWorld(96, 96) { EnemyAi = null, TrackOutcome = false };
        void Reinforce()
        {
            for (int i = 0; i < 256; i++)
                world.Spawn("cons", Scenario.EnemyOwner, 55.5f + i % 16, 55.5f + i / 16, 1f);
        }
        Reinforce();
        var tanks = new List<Unit>();
        for (int y = 6; y <= 30; y += 8)
        {
            var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, y + .5f, 3f);
            world.Spawn("gi", Scenario.PlayerOwner, 6.5f, y + .5f, 1f);
            tank.MoveTo(14.5f, y + .5f);
            tanks.Add(tank);
        }
        for (int i = 0; i < 200; i++)
        {
            if (i == 24)
            {
                // Keep the count unchanged while moving every survivor to a new slot.
                world.ClearUnits(Scenario.EnemyOwner);
                Reinforce();
            }
            world.Update(.05f);
        }
        t.Check(tanks.TrueForAll(u => !u.IsDead && u.X > 9),
            "大队等量补员后，原有车队保留指令并绕开静止友军");
    }
#endif

    /// <summary>
    /// 精炼厂与战争工厂占地最右下角那一格是门口（混凝土坡道所在格）：
    /// 对单位可通行，但仍然算建筑占地，不能在上面盖楼；占地内其余格子依旧不可走。
    /// </summary>
    private static void StructureDoorwaysAreWalkable(TestRunner t)
    {
        foreach (var definition in new[] { BuildingCatalog.RefineryDef, BuildingCatalog.WarFactoryDef })
        {
            var world = new GameWorld(20, 20);
            var structure = world.PlaceStructure(definition.Type, Scenario.PlayerOwner,
                4, 6, definition.Width, definition.Height, 0);
            if (structure is null)
            {
                t.Fail($"{definition.Type} 放置失败");
                continue;
            }

            t.Check(world.IsPassable(structure.DoorX, structure.DoorY),
                $"{definition.Type} 最右下角门口格可通行");
            t.Check(world.IsOccupied(structure.DoorX, structure.DoorY),
                $"{definition.Type} 门口格仍属于占地，不能在上面盖楼");

            for (var ty = structure.Y; ty < structure.Y + structure.Height; ty++)
                for (var tx = structure.X; tx < structure.X + structure.Width; tx++)
                {
                    if (structure.IsDoorCell(tx, ty))
                        continue;

                    t.Check(!world.IsPassable(tx, ty),
                        $"{definition.Type} 占地内 ({tx},{ty}) 仍不可通行");
                }
        }

        // 载具从门外开上坡道：门口格必须真的走得到
        var truckWorld = new GameWorld(20, 20);
        var refinery = truckWorld.PlaceStructure(BuildingCatalog.Refinery, Scenario.PlayerOwner,
            4, 6, 4, 3, 0);
        if (refinery is null)
        {
            t.Fail("精炼厂放置失败，无法验证门口通行");
            return;
        }

        var dockX = refinery.DoorX + 0.5f;
        var dockY = refinery.DoorY + 0.5f;
        var tank = truckWorld.Spawn("gtnk", Scenario.PlayerOwner,
            refinery.DoorX + 3.5f, refinery.DoorY + 2.5f, 3f);

        truckWorld.OrderMove(tank, dockX, dockY);
        for (var i = 0; i < 200; i++)
            truckWorld.Update(0.05f);

        t.Check(MathF.Abs(tank.X - dockX) < 1f && MathF.Abs(tank.Y - dockY) < 1f,
            "载具能开进矿场右下角门口格");
    }

    /// <summary>两个单位对向而行：后下令的一方让路，双方都能到达目的地。</summary>
    private static void HeadOnUnitsReachGoals(TestRunner t)
    {
        var world = new GameWorld(24, 16);
        var a = world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, 8.5f, 3f);
        var b = world.Spawn("gtnk", Scenario.PlayerOwner, 20.5f, 8.5f, 3f);

        a.MoveTo(20.5f, 8.5f);
        b.MoveTo(2.5f, 8.5f);

        for (var i = 0; i < 420; i++)
            world.Update(0.05f);

        t.Check(MathF.Abs(a.X - 20.5f) < 0.8f && MathF.Abs(a.Y - 8.5f) < 0.8f,
            "先下令的载具到达对侧目的地");
        t.Check(MathF.Abs(b.X - 2.5f) < 0.8f && MathF.Abs(b.Y - 8.5f) < 0.8f,
            "后下令的载具让路后也到达目的地");
        t.Check(!a.IsDead && !b.IsDead, "避让过程不会互相碾死");
    }

    /// <summary>同格出生时检查待命站位与分离方式。</summary>
    private static void InfantryIdleSlots(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var a = world.Spawn("gi", Scenario.PlayerOwner, 5.5f, 5.5f, 1f);
        var b = world.Spawn("gi", Scenario.PlayerOwner, 5.5f, 5.5f, 1f);

        for (var i = 0; i < 10; i++)
            world.Update(0.05f);

#if NEX_BETA
        t.Check(a.X == 5.5f && a.Y == 5.5f, "先占位的待命步兵不会被挤走");
        t.Check(b.State == UnitState.Idle && ((int)(a.X * 2), (int)(a.Y * 2)) !=
            ((int)(b.X * 2), (int)(b.Y * 2)), "同格出生的另一名步兵就近入位");
#else
        var apart = MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y);
        t.Check(apart < 0.05f, "重叠出生的两个步兵不会被体积推挤分开");
#endif
    }

    /// <summary>坦克被静止的友军步兵挡在路上：不碾压，自己绕过去继续赶路。</summary>
    private static void StationaryFriendIsDetoured(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, 5.5f, 3f);
        var friend = world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 5.5f, 1f);

        tank.MoveTo(12.5f, 5.5f);
        for (var i = 0; i < 200; i++)
            world.Update(0.05f);

        t.Check(!friend.IsDead, "己方步兵挡车但不会被碾死");
        t.Check(tank.X > 8f, "载具绕开静止友军继续赶路");
    }

    /// <summary>
    /// 三辆坦克追击完挤成一个斜向贴住的紧凑队形（玩家截图里的形态）后，
    /// 再收到新的移动指令时不会互相顶死。
    /// </summary>
    private static void PackedGroupKeepsMoving(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var a = world.Spawn("gtnk", Scenario.PlayerOwner, 5.5f, 5.5f, 3f);
        var b = world.Spawn("gtnk", Scenario.PlayerOwner, 6.5f, 6.5f, 3f);
        var c = world.Spawn("gtnk", Scenario.PlayerOwner, 7.5f, 7.5f, 3f);
        var prey = world.Spawn("gi", Scenario.EnemyOwner, 18.5f, 18.5f, 1f);

        a.Attack(prey);
        b.Attack(prey);
        c.Attack(prey);

        for (var i = 0; i < 600; i++)
            world.Update(0.05f);

        world.OrderMoveGroup(new[] { a, b, c }, 3.5f, 3.5f);
        for (var i = 0; i < 120; i++)
            world.Update(0.05f);

        t.Check(a.X < 13.5f, "追击挤成一团后仍能接受新的移动指令");
        t.Check(!a.IsDead && !b.IsDead && !c.IsDead, "拥挤移动过程不会互相碾死");
    }

    /// <summary>
    /// 三辆坦克斜向贴在一起（截图里的形态）时收到移动指令：车体互相顶住也不能停住不动。
    /// </summary>
    private static void TouchingVehiclesCanMove(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var a = world.Spawn("gtnk", Scenario.PlayerOwner, 10.5f, 10.5f, 3f);
        var b = world.Spawn("gtnk", Scenario.PlayerOwner, 11.5f, 11.5f, 3f);
        var c = world.Spawn("gtnk", Scenario.PlayerOwner, 12.5f, 12.5f, 3f);

        world.OrderMoveGroup(new[] { a, b, c }, 16.5f, 16.5f);

        for (var i = 0; i < 300; i++)
            world.Update(0.05f);

        t.Check(a.X > 12.5f, "贴住的坦克 a 继续前进");
        t.Check(b.X > 12.5f, "贴住的坦克 b 继续前进");
        t.Check(c.X > 13.5f, "贴住的坦克 c 继续前进");
        t.Check(!a.IsDead && !b.IsDead && !c.IsDead, "拥挤移动过程不会互相碾死");

        // 到位之后再跑一段：先到的车不能被后到的队友一路顶开，
        // 否则队形会散，落单的车还会停在离目的地好几格的空地上
        var arrivedX = new[] { a.X, b.X, c.X };
        var arrivedY = new[] { a.Y, b.Y, c.Y };
        for (var i = 0; i < 200; i++)
            world.Update(0.05f);

        var drift = MathF.Abs(a.X - arrivedX[0]) + MathF.Abs(a.Y - arrivedY[0])
            + MathF.Abs(b.X - arrivedX[1]) + MathF.Abs(b.Y - arrivedY[1])
            + MathF.Abs(c.X - arrivedX[2]) + MathF.Abs(c.Y - arrivedY[2]);
        t.Check(drift < 0.6f, "到位后的单位不会被后续队友顶离原位");
    }

    /// <summary>
    /// 压力扫描：成团出生、朝同一目标挤，或把集结点点到别人身上，
    /// 检测是否有单位长时间原地不动。
    /// </summary>
    private static void CrowdedGroupsDoNotStall(TestRunner t)
    {
        var stalls = 0;

        // 场景 1：成团出生，全部挤向同一个角落
        for (var seed = 0; seed < 40; seed++)
        {
            var world = new GameWorld(20, 20);
            var units = new List<Unit>();
            var rng = new Random(seed);

            for (var i = 0; i < 8; i++)
                units.Add(world.Spawn("gtnk", Scenario.PlayerOwner,
                    8.5f + rng.Next(0, 4), 8.5f + rng.Next(0, 4), 3f));

            // 框选后右键，让队形自己分配槽位（游戏里的实际路径）
            world.OrderMoveGroup(units, 2.5f, 2.5f);

            if (DetectStall(world, units))
                stalls++;
        }

        // 场景 2：点在自己脚下（队形槽位和现有站位重叠）
        for (var seed = 0; seed < 20; seed++)
        {
            var world = new GameWorld(20, 20);
            var units = new List<Unit>();
            var rng = new Random(seed);

            for (var i = 0; i < 4; i++)
                units.Add(world.Spawn("gtnk", Scenario.PlayerOwner,
                    8.5f + rng.Next(0, 3), 8.5f + rng.Next(0, 3), 3f));

            world.OrderMoveGroup(units, 9.5f, 9.5f);
            if (DetectStall(world, units))
                stalls++;
        }

        // 场景 3：点在一辆没被选中的友军车上
        for (var seed = 0; seed < 20; seed++)
        {
            var world = new GameWorld(20, 20);
            var units = new List<Unit>();
            var rng = new Random(seed);

            for (var i = 0; i < 4; i++)
                units.Add(world.Spawn("gtnk", Scenario.PlayerOwner,
                    4.5f + rng.Next(0, 3), 4.5f + rng.Next(0, 3), 3f));

            world.Spawn("gtnk", Scenario.PlayerOwner, 12.5f, 12.5f, 3f);
            world.OrderMoveGroup(units, 12.5f, 12.5f);
            if (DetectStall(world, units))
                stalls++;
        }

        t.Equal(0, stalls, "压力扫描没有出现长时间原地不动");
    }

    /// <summary>跑 30 秒，检查这群单位是否长时间原地不动。</summary>
    private static bool DetectStall(GameWorld world, List<Unit> units)
    {
        var lastX = new float[units.Count];
        var lastY = new float[units.Count];
        for (var i = 0; i < units.Count; i++)
        {
            lastX[i] = units[i].X;
            lastY[i] = units[i].Y;
        }

        var stalledWindows = 0;
        for (var frame = 0; frame < 600; frame++)
        {
            world.Update(0.05f);
            if (frame % 20 != 19)
                continue;

            var moved = 0f;
            var pending = false;
            for (var i = 0; i < units.Count; i++)
            {
                // 只要还没走到目的地就算「应该还在赶路」，不要求状态仍是 Moving：
                // 之前绕行失败会静默 Stop，只看 Moving 的检测会漏掉这种永久僵住
                var dx = units[i].GoalX - units[i].X;
                var dy = units[i].GoalY - units[i].Y;
                if (!units[i].IsDead && dx * dx + dy * dy > 2.25f)
                    pending = true;

                moved += MathF.Abs(units[i].X - lastX[i]) + MathF.Abs(units[i].Y - lastY[i]);
                lastX[i] = units[i].X;
                lastY[i] = units[i].Y;
            }

            // 还有单位在赶路却集体不动，才算卡死；已经到位的待机不算
            if (pending && moved < 0.2f)
                stalledWindows++;
            else
                stalledWindows = 0;

            if (stalledWindows >= 10)
                return true;
        }

        return false;
    }
}
