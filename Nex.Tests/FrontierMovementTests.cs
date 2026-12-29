#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static class FrontierMovementTests
{
    internal static void Run(TestRunner t, GameWorld world)
    {
        t.Equal(1, GameWorld.RouteWorkers(199, 199, 1, 32L << 30), "单核复用原寻路器");
        t.Equal(1, GameWorld.RouteWorkers(999, 999, 20, 2L << 30), "大地图低内存限制额外寻路工作区");
        t.Check(GameWorld.RouteWorkers(199, 199, 20, 32L << 30) > 1, "可用内存足够时启用并行寻路");

        var fog = world.Fog;
        fog.FullVisibility = true;
        fog.Recompute(world, Scenario.PlayerOwner);
        long revision = fog.Revision;
        fog.Recompute(world, Scenario.PlayerOwner);
        t.Check(fog.IsVisible(0, 0) && revision == fog.Revision, "全图可见的重复刷新不增加修订号");
        fog.ForgetExploration();
        fog.Recompute(world, Scenario.PlayerOwner);
        t.Check(fog.IsVisible(0, 0) && fog.Revision == revision + 2, "清除探索后全图重新生效");
        fog.FullVisibility = false;
        fog.Recompute(world, Scenario.EnemyOwner);
        t.Check(fog.StateAt(0, 0) == FogState.Explored, "切换观察方并关闭全图后恢复真实视野");
        fog.Recompute(world, Scenario.PlayerOwner);
        t.Check(world.Units.Any(u => fog.IsVisible(u)) && !fog.IsVisible(0, 0), "己方单位局部视野恢复");

        var foot = world.Spawn("gi", Scenario.PlayerOwner, 99.25f, 100.25f, 2);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 99.5f, 101.5f, 2);
        var ship = world.Units.First(u => u.IsNaval);
        var hover = world.Spawn("robo", Scenario.PlayerOwner, 100.5f, 101.5f, 2);
        var goals = new[] { (99, 100), (119, 79), (61, 119), (126, 126), (130, 64), (93, 159),
            (158, 94), ((int)ship.X, (int)ship.Y), (-20, 300), (199, 0) };

        foreach (var u in new[] { foot, tank, hover, ship })
        {
            int grid = u.IsVehicle ? 1 : 2;
            int sx = (int)(u.X * grid), sy = (int)(u.Y * grid);
            var serial = new Pathfinder(world, grid);
            var worker = new Pathfinder(world, grid);
            var regions = new Pathfinder.RouteRegions();
            regions.Consider(u, goals.Length);
            regions.Build(worker, 1);
            var exempt = new[] { (sx, sy) };
            foreach (var (x, y) in goals)
            {
                int gx = x * grid, gy = y * grid;
                serial.UseMover(u);
                var cells = serial.FindPathAroundUnits(sx, sy, gx, gy, exempt,
                    u.CanCrushDecorations, u.IsHovering, u.IsNaval, u.PathClearance);
                bool avoid = cells != null;
                cells ??= serial.FindPath(sx, sy, gx, gy,
                    u.CanCrushDecorations, u.IsHovering, u.IsNaval, u.PathClearance);
                var route = worker.FindRoute(u, gx, gy, exempt, false, 1, regions);
                t.Check(cells == null ? route == null : route != null && cells.SequenceEqual(route),
                    $"前哨 {u.Type} 追击到 ({x},{y}) 的完整路径与串行一致");
                var expected = cells == null ? null : serial.SmoothPath(u.X, u.Y, cells, avoid, exempt,
                    u.CanCrushDecorations, u.IsHovering, u.IsNaval, u.PathClearance);
                var smooth = worker.FindRoute(u, gx, gy, exempt, true, 1, regions);
                t.Check(expected == null ? smooth == null : smooth != null && expected.SequenceEqual(smooth),
                    $"前哨 {u.Type} 绕行到 ({x},{y}) 的完整平滑航点与串行一致");
            }
        }

        // 选择地图中一块平坦空地，验证封路、起点脱困和同位置重新开放。
        int ax = -1, ay = -1;
        for (int y = 4; y < world.Height - 4 && ax == -1; y += 4)
        for (int x = 4; x < world.Width - 4; x += 4)
        {
            bool open = true;
            for (int j = -1; j <= 4; j++)
            for (int i = -1; i <= 4; i++)
                open &= world.IsPassable(x+i, y+j) && !world.HasUnitAt(x+i, y+j) &&
                    world.LevelAt(x+i, y+j) == world.LevelAt(x,y) && !world.IsBeach(x+i,y+j);
            if (open) { ax = x; ay = y; break; }
        }
        if (ax < 0) { t.Fail("前哨缺少平坦通行样本"); return; }
        var gate = new Pathfinder.RouteRegions();
        var finder = new Pathfinder(world);
        var u0 = world.Spawn("gtnk", 0, ax+.5f, ay+.5f, 2);
        bool Reaches(int batch)
        {
            gate.Reset();
            gate.Consider(u0, 1);
            gate.Build(finder, 1);
            return finder.FindRoute(u0, ax+2, ay, null, false, batch, gate) is { Count: > 0 };
        }
        world.FillTerrain(ax, ay, 1, 1, TerrainType.Rock);
        t.Check(Reaches(1), "被堵起点可沿合法边脱困");
        world.FillTerrain(ax-1, ay-1, 3, 3, TerrainType.Rock);
        world.FillTerrain(ax, ay, 1, 1, TerrainType.Clear);
        t.Check(!Reaches(2), "隔离区域不会误连");
        world.FillTerrain(ax-1, ay-1, 3, 3, TerrainType.Clear);
        t.Check(Reaches(3), "新批次重新采集解封的道路");

        // 多于一页，覆盖槽位 63/64 和 127/128。保留已离场单位的外部引用。
        var rows = Enumerable.Range(0, 132).Select(i =>
            world.Spawn("gi", 0, ax+.25f+(i%6)*.5f, ay+.25f+(i/6%6)*.5f, 2)).ToArray();
        world.Update(1f/60);
        foreach (var actor in world.Units) { actor.Stop(); actor.RequestDetour(); }
        world.Update(1f/60);
        t.Check(rows.All(a => !a.NeedsDetour), "跨页空闲请求在本轮清理");
        world.ClearUnits(0);
        var replacement = world.Spawn("gtnk", 0, ax+.5f, ay+.5f, 2);
        world.Update(1f/60);
        rows[0].MoveTo(ax+1.5f, ay+.5f);
        replacement.RequestDetour();
        world.Update(1f/60);
        t.Check(!replacement.NeedsDetour, "失效通知不能覆盖补员的唤醒");
        replacement.MoveTo(ax+2.5f, ay+.5f);
        world.Update(1f/60);
        t.Check(replacement.State == UnitState.Moving && replacement.GoalX == ax+2.5f, "静止单位重新下令立即生效");

        world.ClearUnits(Scenario.PlayerOwner);
        world.ClearUnits(Scenario.EnemyOwner);
        var crusher=world.Spawn("mtnk",Scenario.PlayerOwner,ax+.5f,ay+.5f,2);
        world.FillTerrain(ax,ay,2,1,TerrainType.Decoration);
        world.FillTerrain(ax,ay,1,1,TerrainType.Decoration);
        world.FillTerrain(ax+1,ay,1,1,TerrainType.Clear);
        world.ClearDecoration(ax+1,ay);
        world.Update(1f/60);
        t.Check(crusher.CanCrushDecorations && world.TerrainAt(ax,ay)==TerrainType.Clear,
            "覆盖和重复清除装饰不影响另一格的碾压");
        world.FillTerrain(ax,ay,1,1,TerrainType.Decoration);
        world.Update(1f/60);
        t.Check(world.TerrainAt(ax,ay)==TerrainType.Clear,"空场新增装饰后恢复检查");

        // 预先让火力页休眠，再命令跨页单位开火。检查弹道确实由世界取走并命中。
        world.ClearUnits(Scenario.PlayerOwner);
        for(int i=0;i<65;i++)
            world.Spawn("gi",Scenario.PlayerOwner,ax+.25f,ay+.25f,2);
        var shooter=world.Spawn("gtnk",Scenario.PlayerOwner,ax+1.5f,ay+1.5f,2);
        var target=world.Spawn("gtnk",Scenario.EnemyOwner,ax+3.5f,ay+1.5f,2,10000);
        foreach(var u in world.Units)u.Stop();
        world.Update(1f/60);
        float hp=target.Hp;
        shooter.Attack(target);
        bool consumed=true, fired=false;
        for(int i=0;i<240 && target.Hp>=hp;i++)
        {
            world.Update(1f/60);
            fired |= shooter.TimeSinceShot < 1f/60;
            consumed &= shooter.TakePendingShot()==null;
        }
        t.Check(fired && consumed && target.Hp<hp,"跨页待发目标在本步消费并生成有效弹道");
    }
}
#endif
