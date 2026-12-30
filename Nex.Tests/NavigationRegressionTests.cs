using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static class NavigationRegressionTests
{
    private static void StructureCells(TestRunner t)
    {
        var w = new GameWorld(40, 32);
        var factory = w.PlaceStructure(BuildingCatalog.WarFactory, Scenario.PlayerOwner, 37, 29, 3, 3, 0, false)!;
        t.Check(w.PickStructure(37.25f, 29.5f) == factory && w.IsOccupied(37, 29) && !w.IsPassable(37, 29),
            "施工中的厂房也有占地");
        t.Check(w.IsOccupied(39, 31) && w.IsPassable(39, 31) && w.PickStructure(39.9f, 31.9f) == factory,
            "地图边缘的工厂门可通行、可点选，仍然占用地基");
        t.Check(!w.IsOccupied(-1, 29) && !w.IsOccupied(40, 30) && w.PickStructure(37, 32) == null,
            "越界查格不命中建筑");
        t.Check(w.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner, 39, 31, 1, 1, 0) == null,
            "门口不能重叠建造");
        factory.Capture(Scenario.EnemyOwner);
        t.Check(w.PickStructure(38, 30) == factory && !w.IsPassable(38, 30), "易主不丢失建筑占地");
        factory.TakeDamage(factory.MaxHp * 2);
        t.Check(!w.IsOccupied(38, 30) && w.IsPassable(38, 30) && w.PickStructure(38, 30) == null,
            "建筑死亡后立即放行，不必等待清理");
        var replacement = w.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner, 36, 28, 4, 4, 0)!;
#if NEX_BETA
        w.ClearStructures(Scenario.EnemyOwner);
#else
        w.Update(1f / 60);
#endif
        t.Check(w.PickStructure(39, 31) == replacement && !w.IsPassable(39, 31), "清理旧建筑不擦掉原地重建的基地");
        t.Check(w.BeginPackStructure(replacement, 20.5f, 16.5f), "新基地可以打包");
        for (int i = 0; i < 600 && w.Structures.Contains(replacement); i++) w.Update(1f / 60);
        t.Check(!w.IsOccupied(36, 28) && w.IsPassable(39, 31) && w.PickStructure(38, 30) == null,
            "基地收起后整个矩形重新通行");
#if NEX_BETA
        var old = w.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner, 5, 6, 2, 2, 0)!;
        old.TakeDamage(old.MaxHp * 2);
        var fresh = w.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner, 4, 5, 4, 4, 0)!;
        w.Update(1f / 60);
        t.Check(!w.Structures.Contains(old) && w.PickStructure(5, 6) == fresh && !w.IsPassable(5, 6),
            "正常战损清理不会抹掉后建地基");
        w.ClearStructures(Scenario.PlayerOwner);
        t.Check(!w.IsOccupied(5, 6) && w.PickStructure(7, 8) == null, "清场后不再保留建筑");
#endif
    }

    private static void DetourBoundaries(TestRunner t)
    {
        var corner = new GameWorld(16, 16);
        corner.FillTerrain(6, 6, 3, 3, TerrainType.Rock);
        corner.FillTerrain(6, 6, 1, 1, TerrainType.Clear);
        corner.FillTerrain(7, 7, 1, 1, TerrainType.Clear);
        var gates = new Pathfinder(corner);
        t.Check(gates.FindPathAroundUnits(6, 6, 7, 7) == null, "只有斜角接触的起点和终点不连通");
        corner.FillTerrain(6, 6, 1, 1, TerrainType.Rock);
        corner.FillTerrain(7, 6, 1, 1, TerrainType.Clear);
        t.Check(gates.FindPathAroundUnits(6, 6, 7, 7) is { Count: 2 } exit && exit[0] == (7, 6),
            "首条斜边不通，受阻起点仍可沿另一条正交边脱困");
        var heights = new byte[16 * 16];
        heights[6 * 16 + 6] = 12;
        corner.SetTileLevels(heights);
        t.Check(gates.FindPathAroundUnits(6, 6, 7, 7) == null, "起点豁免不允许跨越断崖");

        var map = new GameWorld(320, 9);
        map.FillTerrain(0, 0, 320, 9, TerrainType.Rock);
        map.FillTerrain(2, 4, 316, 1, TerrainType.Clear);
        var pf = new Pathfinder(map);
        foreach (int size in new[] { 127, 128, 129 })
        {
            int wall = 317 - size;
            map.FillTerrain(wall, 4, 1, 1, TerrainType.Rock);
            t.Check(pf.FindPathAroundUnits(2, 4, 317, 4) == null, $"尽头封闭的 {size} 格走廊确实不可达");
            map.FillTerrain(wall, 4, 1, 1, TerrainType.Clear);
            var raw = pf.FindPathAroundUnits(2, 4, 317, 4)!;
            var snapshot = raw.ToArray();
            var smooth = pf.SmoothPath(2.5f, 4.5f, raw, true);
            t.Check(raw.Count == 315 && raw.SequenceEqual(snapshot) && smooth[^1] == (317, 4),
                $"重新开放 {size} 格走廊，公开平滑接口保留原路径");
        }

        map.Spawn("gtnk", Scenario.PlayerOwner, 6.5f, 4.5f, 1f);
        map.Update(1f / 60);
        t.Check(pf.FindPathAroundUnits(3, 4, 10, 4) == null &&
            pf.FindPathAroundUnits(3, 4, 10, 4, [(6, 4)]) is { Count: 7 } &&
            pf.FindPathAroundUnits(3, 4, 6, 4) is { Count: 3 } &&
            pf.FindPathAroundUnits(3, 4, 10, 4) == null, "同一走廊的占位、豁免和目标特例逐单判定");
#if NEX_BETA
        var mover = map.Spawn("gtnk", Scenario.PlayerOwner, 3.5f, 4.5f, 1f);
        map.Update(1f / 60);
        List<(int X, int Y)>? Route(int batch) => pf.FindRoute(mover, 10, 4, [(3, 4)], false, batch);
        var route = Route(1);
        t.Check(route is { Count: 7 } && route.Contains((6, 4)), "车辆堵住唯一通道时，回退搜索仍可通过车辆格");
        map.FillTerrain(8, 4, 1, 1, TerrainType.Rock);
        t.Check(Route(2) == null, "硬避让失败后，回退搜索也不能穿岩墙");
        map.FillTerrain(8, 4, 1, 1, TerrainType.Clear);
        t.Check(Route(3) is { Count: 7 }, "同一终点重新开放时立即恢复通路");
        map.Spawn("gi", Scenario.PlayerOwner, 8.25f, 4.25f, 1f);
        map.Update(1f / 60);
        t.Check(Route(4) == null, "回退搜索仍然避让大格中的步兵");
#endif
    }

    public static void Run(TestRunner t)
    {
        StructureCells(t);
        DetourBoundaries(t);
#if NEX_BETA
        InfantryDirections(t);
        CoverageChanges(t);
#endif
        var world = new GameWorld(32, 18);
        world.FillTerrain(14, 0, 2, 18, TerrainType.Water);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 4.5f, 6.5f, 3f);
        var hover = world.Spawn("robo", Scenario.PlayerOwner, 5.5f, 9.5f, 3f);
        world.OrderMoveGroup(new[] { tank, hover }, 23.5f, 8.5f);
        t.Check(tank.State != UnitState.Moving && tank.GoalX < 14, "混编的普通坦克不获过水能力");
        t.Check(hover.State == UnitState.Moving && hover.GoalX > 16, "混编的悬浮车可过水");

        var sea = new GameWorld(32, 18);
        sea.FillTerrain(0, 0, 32, 18, TerrainType.Water);
        var ships = new[] {
            sea.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 4.5f, 4.5f, 2f),
            sea.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 4.5f, 8.5f, 2f)
        };
        sea.OrderMoveGroup(ships, 24.5f, 8.5f);
        t.Check(ships.All(u => u.GoalX > 20) && (ships[0].GoalX, ships[0].GoalY) != (ships[1].GoalX, ships[1].GoalY),
            "全水地图上两艘船分配不同水面槽位");

        var terrain = new GameWorld(14, 10);
        var finder = new Pathfinder(terrain);
        t.Check(finder.FindPath(2, 3, 10, 3) != null, "初始道路畅通");
        terrain.FillTerrain(5, 0, 1, 10, TerrainType.Rock);
        t.Check(finder.FindPath(2, 3, 10, 3) is null, "连续两次寻路间的地形改变立即生效");
        terrain.FillTerrain(5, 3, 1, 1, TerrainType.Clear);
        t.Check(finder.FindPath(2, 3, 10, 3) != null, "普通车辆通过一格缺口");
        UnitCatalog.SetFootprint("wide_test", 1.8f, 2.6f);
        var wide = terrain.Spawn("wide_test", Scenario.PlayerOwner, 2.5f, 3.5f, 2f);
        terrain.OrderMove(wide, 10.5f, 3.5f);
        t.Check(wide.State != UnitState.Moving, "宽车不从单格缺口挤过");
        t.Check(wide.CollisionLength > wide.CollisionWidth && wide.CollisionWidth > tank.CollisionWidth,
            "碰撞矩形保留长宽比例并随车型改变");
        t.Equal((3, 3), GameWorld.FormationBlockOf(wide), "车体长边达到三格时保留相应队形空间");
        terrain.FillTerrain(5, 2, 1, 3, TerrainType.Clear);
        terrain.OrderMove(wide, 10.5f, 3.5f);
        t.Check(wide.State == UnitState.Moving, "缺口拓宽后宽车能通过");

        terrain.FillTerrain(5, 0, 1, 10, TerrainType.Clear);
        var levels = new byte[140];
        levels[3 * 14 + 5] = 4;
        terrain.SetTileLevels(levels);
        var detour = finder.FindPath(2, 3, 10, 3)!;
        t.Check(finder.SmoothPath(2.5f, 3.5f, detour).Count > 1, "平滑路线不会穿越断崖");
        terrain.SetTileLevels(null);
        terrain.FillTerrain(3, 3, 1, 1, TerrainType.Rock);
        var corner = finder.FindPath(2, 3, 5, 6)!;
        t.Check(finder.SmoothPath(2.5f, 3.5f, corner).Count > 1, "正好经过封闭格角时不能斜穿");

        var map = new GameWorld(96, 96);
        map.FillTerrain(45, 0, 1, 74, TerrainType.Rock);
        var pf = new Pathfinder(map);
        var starts = Enumerable.Range(0, 80).Select(i => (X: 3 + i % 10, Y: 3 + i / 10)).ToArray();
        var goals = starts.Select(p => (X: p.X + 70, p.Y)).ToArray();
        var paths = pf.FindSlottedPaths(starts, goals);
        var shared = pf.FindPathsToSharedGoal(starts, 80, 7);
        for (var i = 0; i < starts.Length; i++)
        {
            t.Check(Legal(map, starts[i], goals[i], paths[i]), $"绕过长墙后到达独立槽位 {i}");
            t.Check(Legal(map, starts[i], (80, 7), shared[i]), $"共享追击路径逐格可走 {i}");
        }
        map.FillTerrain(45, 74, 1, 22, TerrainType.Rock);
        t.Check(pf.FindPathsToSharedGoal(starts, 80, 7).All(p => p == null), "封闭后不沿用上次的共享路径");

        var platoon = new GameWorld(20, 10);
        platoon.Spawn("gi", Scenario.PlayerOwner, 4.25f, 2.25f, 1f);
        platoon.Spawn("gi", Scenario.PlayerOwner, 7.25f, 2.25f, 1f);
        var sub = new Pathfinder(platoon, 2);
        var soldiers = Enumerable.Repeat((8, 4), 20).ToArray();
        var routes = sub.FindPathsToSharedGoal(soldiers, 30, 4);
#if NEX_BETA
        t.Check(routes.All(p => p is { Count: 22 } && p.Contains((14, 4)) && p[^1] == (30, 4)),
            "共享追击沿直线穿过其他步兵的小格");
#else
        t.Check(routes.All(p => p is { Count: > 0 } && !p.Contains((14, 4)) && p[^1] == (30, 4)),
            "共享追击允许从自己的步兵小格出发，避开其他已占小格");
#endif

        var rule = UnitRules.Get("gtnk")!;
        var oldScale = rule.CollisionScale;
        try
        {
            UnitRules.LoadFromIni("[GTNK]\nCollisionScale=0.9\n");
            var custom = world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, 2.5f, 3f);
            t.EqualFloat(custom.FootprintWidth * 0.9f, custom.CollisionWidth, "规则可按车型调整碰撞宽度");
            t.EqualFloat(custom.FootprintLength * 0.9f, custom.CollisionLength, "规则可按车型调整碰撞长度");
            t.Equal(tank.CargoSize, custom.CargoSize, "碰撞比例不改变运输占位");
            UnitRules.LoadFromIni("[GTNK]\nCollisionScale=NaN\n");
            t.EqualFloat(0.9f, rule.CollisionScale, "无效比例不污染已有设置");
        }
        finally
        {
            rule.CollisionScale = oldScale;
        }

        var traffic = new GameWorld(120, 48);
        for (var i = 0; i < 160; i++)
        {
            var u = traffic.Spawn("gtnk", Scenario.PlayerOwner, 1.5f + i % 20 * 6, 1.5f + i / 20 * 6, 3f);
            u.MoveTo(u.X + 3, u.Y);
            u.SidestepTo(u.X, u.Y);
        }
        for (var tick = 0; tick < 6; tick++) traffic.Update(0.05f);
        t.Check(traffic.Units.All(u => u.TargetX > u.X && !u.NeedsResume),
            "同帧 160 个侧移恢复请求不会因超出预算丢失");
    }

#if NEX_BETA
    private static void InfantryDirections(TestRunner t)
    {
        (int X, int Y)[] dirs = [(-1,-1), (-1,0), (-1,1), (0,1), (1,1), (1,0), (1,-1), (0,-1)];
        bool Aligned(Unit u, float x, float y)
        {
            float dx = u.X - x, dy = u.Y - y;
            if (dx == 0 && dy == 0) return true;
            return (dx == 0 || dy == 0 || MathF.Abs(MathF.Abs(dx) - MathF.Abs(dy)) < 0.00001f)
                && dirs[u.InfantryWalkFacing] == (Math.Sign(dx), Math.Sign(dy));
        }

        for (int i = 0; i < dirs.Length; i++)
        {
            var u = new Unit(i, "gi", 0, 8, 8, 2);
            u.MoveTo(8 + dirs[i].X, 8 + dirs[i].Y);
            u.Update(.1f);
            t.Equal(i, u.InfantryWalkFacing, $"步兵方向 {i} 对应原动画");
            t.Check(Aligned(u, 8, 8), $"步兵方向 {i} 行走方向与朝向一致");
            t.EqualFloat(.2f, MathF.Sqrt((u.X-8)*(u.X-8)+(u.Y-8)*(u.Y-8)), $"方向 {i} 步速");
        }

        var map = new GameWorld(32, 22);
        map.FillTerrain(12, 0, 1, 13, TerrainType.Rock);
        var group = new[] { map.Spawn("gi", 0, 3.25f, 3.25f, 2),
            map.Spawn("cons", 0, 4.75f, 3.25f, 2), map.Spawn("engineer", 0, 4.5f, 4.5f, 2) };
        map.OrderMoveGroup(group, 21.25f, 8.75f);
        var valid = true;
        var previous = new (float X, float Y)[group.Length];
        for (int tick = 0; tick < 1100; tick++)
        {
            for (int i = 0; i < group.Length; i++) previous[i] = (group[i].X, group[i].Y);
            map.Update(1f/30);
            for (int i = 0; i < group.Length; i++)
            {
                var u = group[i];
                valid &= Aligned(u, previous[i].X, previous[i].Y) && map.IsPassable((int)u.X, (int)u.Y);
            }
            if (tick == 7) map.OrderMove(group[0], 23.25f, 9.25f);
            if (group.All(u => u.State == UnitState.Idle)) break;
        }
        t.Check(valid, "编队、绕墙和途中改令全程八向");
        t.Check(group.All(u => u.X > 20 && u.X == u.GoalX && u.Y == u.GoalY), "八向步兵到达各自小格");

        var chaser = new Unit(1, "cons", 1, 2.1f, 3.4f, 2);
        var target = new Unit(2, "gi", 0, 22.5f, 10.75f, 0);
        chaser.Attack(target);
        valid = true;
        for (int tick = 0; tick < 300; tick++)
        {
            if (tick == 16) chaser.ChaseAlong([(6.75f, 7.25f), (12.25f, 8.25f)]);
            var (x, y) = (chaser.X, chaser.Y);
            chaser.Update(.05f);
            valid &= Aligned(chaser, x, y);
            if (!chaser.IsChasing) break;
        }
        t.Check(valid && chaser.X > 16 && !chaser.IsChasing, "直追和沿路径追击均按八向进入射程");

        var tank = new Unit(3, "gtnk", 0, 2, 2, 2);
        tank.MoveTo(12, 5);
        tank.Update(.1f);
        if (tank.HasDrive) tank.Update(.1f); // 首帧原地转正，第二帧直行。
        t.Check(tank.X > tank.Y && tank.Y > 2, "载具可沿非八向直线行驶");
    }
#endif

#if NEX_BETA
    // 不借用粗格缓存，独立按旧旋转矩形逐格枚举。等量换人后位置相同，车长和编号不同。
    private static void CoverageChanges(TestRunner t)
    {
        UnitCatalog.SetFootprint("nav_long", .6f, 3.6f);
        var world = new GameWorld(16,16) { EnemyAi=null, TrackOutcome=false };
        foreach (var type in new[] { "gi", "gtnk", "nav_long", "cons" })
        {
            world.ClearUnits(Scenario.PlayerOwner);
            var u = world.Spawn(type, Scenario.PlayerOwner, 4.5f, 4.5f, 1);
            bool match = true;
            for (int k=0; k<48; k++)
            {
                float x=4 + (k%3)*.49f, y=4 + (k%5)*.25f;
                u.SetPosition(x,y);
                u.SetBodyAngle(k * MathF.PI / 12);
                world.Update(1f/60);
                var (sin,cos)=MathF.SinCos(u.BodyAngle);
                float l=u.CollisionLength*.5f, w=u.CollisionWidth*.5f;
                float ex=MathF.Abs(cos)*l+MathF.Abs(sin)*w, ey=MathF.Abs(sin)*l+MathF.Abs(cos)*w;
                for (int j=0;j<16;j++)
                for (int i=0;i<16;i++)
                {
                    float dx=i+.5f-u.X, dy=j+.5f-u.Y;
                    bool marked = i==(int)u.X && j==(int)u.Y ||
                        i>=MathF.Floor(u.X-ex) && i<=MathF.Floor(u.X+ex) &&
                        j>=MathF.Floor(u.Y-ey) && j<=MathF.Floor(u.Y+ey) &&
                        MathF.Abs(dx*cos+dy*sin)<=l+.0001f && MathF.Abs(-dx*sin+dy*cos)<=w+.0001f;
                    match &= world.HasUnitAt(i,j)==marked && world.HasVehicleAt(i,j)==(marked && u.IsVehicle);
                }
            }
            t.Check(match,type+" 连续转向及等量补员后大格占地符合原旋转矩形");
        }

        var cross = new GameWorld(16,16) { EnemyAi=null, TrackOutcome=false };
        var longBody = cross.Spawn("nav_long",0,6.5f,7.25f,1);
        var foot = cross.Spawn("gi",1,6.5f,8.5f,1);
        longBody.SetBodyAngle(0);
        cross.Update(.001f);
        bool clear=!foot.IsDead;
        longBody.SetBodyAngle(MathF.PI/2);
        cross.Update(.001f);
        t.Check(clear && foot.IsDead, "位置不动但长车转向后，跨粗格的碾压立即更新");
    }
#endif

    private static bool Legal(GameWorld map, (int X, int Y) prev, (int X, int Y) goal,
        List<(int X, int Y)>? path)
    {
        if (path == null || path.Count == 0 || path[^1] != goal) return false;
        var visited = new HashSet<(int, int)> { prev };
        foreach (var p in path)
        {
            if (!visited.Add(p) || Math.Max(Math.Abs(p.X - prev.X), Math.Abs(p.Y - prev.Y)) != 1
                || !map.IsPassable(p.X, p.Y) || !map.IsPassable(p.X, prev.Y)
                || !map.IsPassable(prev.X, p.Y)) return false;
            prev = p;
        }
        return true;
    }
}
