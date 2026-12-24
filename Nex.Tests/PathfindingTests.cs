using System;
using System.Collections.Generic;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 群体寻路与路径平滑：多源流场路径合法、可达性与 A* 一致，
/// 队形槽位唯一可通行，500 单位的群体指令能一次下发。
/// </summary>
internal static class PathfindingTests
{
    public static void Run(TestRunner t)
    {
        FlowFieldPathsAreLegal(t);
        FlowFieldMatchesAStarReachability(t);
        SharedGoalPathsAreLegal(t);
        SmoothPathStaysOffWalls(t);
        FormationSlotsAreUniqueAndPassable(t);
        LargeGroupMoveOrdersEveryUnit(t);
        MixedFormationBlocksDoNotOverlap(t);
    #if NEX_BETA
        VehiclesFormationPacksTight(t);
        VehiclesArriveAdjacent(t);
    #endif
        InfantrySubGridPathIsLegal(t);
        FourInfantryShareOneCell(t);
#if NEX_BETA
        InfantryPassThrough(t);
        InfantryStopTogether(t);
#else
        OccupiedSubCellIsHardBlocked(t);
#endif
        InfantryDoNotShareSubCell(t);
        NearbyClickPicksNearestFreeSubCell(t);
        VehicleDoesNotEnterInfantryBigCell(t);
    }

    /// <summary>步兵哪怕只占大格的一个小格，载具也不能把整车开进这个大格。</summary>
    private static void VehicleDoesNotEnterInfantryBigCell(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        world.Spawn("gi", Scenario.PlayerOwner, 8.25f, 8.25f, 1f);
        var harvester = world.Spawn("harv", Scenario.PlayerOwner, 8.5f, 6.5f, 2f);

        world.OrderMove(harvester, 8.5f, 8.5f);

        var entered = false;
        foreach (var point in harvester.Waypoints)
        {
            if ((int)MathF.Floor(point.X) == 8 && (int)MathF.Floor(point.Y) == 8)
                entered = true;
        }

        t.Check(!entered, "载具的路线不会经过站着步兵的大格");
    }

    /// <summary>点击的小格已被占时，应选离点击点最近的空小格，而不是同圈里更远的斜对角小格。</summary>
    private static void NearbyClickPicksNearestFreeSubCell(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var mover = world.Spawn("gi", Scenario.PlayerOwner, 4.5f, 4.5f, 1f);

        // 点击的小格 (17,17) 已经站了一个友军
        world.Spawn("gi", Scenario.PlayerOwner, 8.75f, 8.75f, 1f);

        world.OrderMove(mover, 8.6f, 8.6f);

        var goalSubX = (int)MathF.Floor(mover.GoalX * 2f);
        var goalSubY = (int)MathF.Floor(mover.GoalY * 2f);
        var distance = Math.Max(Math.Abs(goalSubX - 17), Math.Abs(goalSubY - 17));

        t.Check(goalSubX != 17 || goalSubY != 17, "不会落回已被占的小格");
        t.Check(distance <= 1, "落点紧挨点击的小格，而不是跳到更远的格子");
    }

    /// <summary>槽位寻路给出的每条路径都必须逐格相邻、可通行，并落在各自的目标格上。</summary>
    private static void FlowFieldPathsAreLegal(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        for (var y = 0; y < 19; y++)
            PlaceWall(world, 8, y);

        var starts = new List<(int X, int Y)> { (2, 4), (3, 5), (2, 6), (-1, 4) };
        var goals = new List<(int X, int Y)> { (12, 4), (12, 5), (13, 3), (12, 6) };

        var paths = new Pathfinder(world).FindSlottedPaths(starts, goals);

        t.Equal(starts.Count, paths.Length, "寻路返回与起点一一对应的路径");
        t.Check(paths[3] is null, "地图外的起点判为不可达");

        for (var i = 0; i < 3; i++)
        {
            var path = paths[i];
            t.Check(path is not null && path.Count > 0, $"起点 {i} 有路径");

            if (path is null || path.Count == 0)
                continue;

            t.Check(path[^1] == goals[i], $"起点 {i} 的路径落在自己的槽位");

            var previousX = starts[i].X;
            var previousY = starts[i].Y;
            var legal = true;
            foreach (var cell in path)
            {
                var dx = Math.Abs(cell.X - previousX);
                var dy = Math.Abs(cell.Y - previousY);
                if (dx > 1 || dy > 1 || (dx == 0 && dy == 0) || !world.IsPassable(cell.X, cell.Y))
                    legal = false;

                // 斜走时两个正交格也必须能走，否则就是贴着墙角穿过
                if (dx == 1 && dy == 1 && (!world.IsPassable(cell.X, previousY) || !world.IsPassable(previousX, cell.Y)))
                    legal = false;

                previousX = cell.X;
                previousY = cell.Y;
            }

            t.Check(legal, $"起点 {i} 的路径逐格合法");
        }
    }

    /// <summary>同一目标的群体追击：每个单位都拿到逐格合法的路径，且长度与单独 A* 一致。</summary>
    private static void SharedGoalPathsAreLegal(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        for (var y = 0; y < 19; y++)
            PlaceWall(world, 8, y);

        var starts = new List<(int X, int Y)> { (2, 4), (3, 5), (2, 6), (3, 2), (-1, 4) };
        var goalX = 12;
        var goalY = 4;

        var finder = new Pathfinder(world);
        var paths = finder.FindPathsToSharedGoal(starts, goalX, goalY);

        t.Equal(starts.Count, paths.Length, "共享目标寻路返回与起点一一对应的路径");
        t.Check(paths[4] is null, "地图外的起点判为不可达");

        for (var i = 0; i < 4; i++)
        {
            var path = paths[i];
            t.Check(path is not null && path.Count > 0, $"起点 {i} 有追击路径");

            if (path is null || path.Count == 0)
                continue;

            t.Check(path[^1] == (goalX, goalY), $"起点 {i} 的路径落在共享目标格");

            var previousX = starts[i].X;
            var previousY = starts[i].Y;
            var legal = true;
            foreach (var cell in path)
            {
                var dx = Math.Abs(cell.X - previousX);
                var dy = Math.Abs(cell.Y - previousY);
                if (dx > 1 || dy > 1 || (dx == 0 && dy == 0) || !world.IsPassable(cell.X, cell.Y))
                    legal = false;

                if (dx == 1 && dy == 1 && (!world.IsPassable(cell.X, previousY) || !world.IsPassable(previousX, cell.Y)))
                    legal = false;

                previousX = cell.X;
                previousY = cell.Y;
            }

            t.Check(legal, $"起点 {i} 的追击路径逐格合法");
        }

        // 距离场只是启发式，不能改变结果：共享寻路与单独 A* 的长度必须一致
        var solo = finder.FindPath(starts[0].X, starts[0].Y, goalX, goalY);
        t.Equal(solo?.Count ?? -1, paths[0]?.Count ?? -1, "共享距离场不破坏路径最优性");
    }

    /// <summary>流场与 A* 的可达性必须一致：能到的都能到，不能到的都判空。</summary>
    private static void FlowFieldMatchesAStarReachability(TestRunner t)
    {
        var world = new GameWorld(24, 24);

        // 用岩石围出一间封闭小屋，里面的单位无论如何都走不出去
        world.FillTerrain(17, 15, 5, 1, TerrainType.Rock);
        world.FillTerrain(17, 19, 5, 1, TerrainType.Rock);
        world.FillTerrain(17, 16, 1, 3, TerrainType.Rock);
        world.FillTerrain(21, 16, 1, 3, TerrainType.Rock);

        var finder = new Pathfinder(world);
        var sealedStart = (19, 17);
        var openStart = (2, 4);
        var goal = (12, 4);

        var paths = finder.FindSlottedPaths(new[] { sealedStart, openStart }, new[] { goal, goal });

        t.Check(paths[0] is null, "封闭小屋里的单位由槽位寻路判为不可达");
        t.Check(finder.FindPath(sealedStart.Item1, sealedStart.Item2, goal.Item1, goal.Item2) is null,
            "同一个封闭起点由 A* 判为不可达");
        t.Check(paths[1] is not null, "开阔地上的单位由槽位寻路判为可达");
        t.Check(finder.FindPath(openStart.Item1, openStart.Item2, goal.Item1, goal.Item2) is not null,
            "同一个开阔起点由 A* 判为可达");
    }

    /// <summary>平滑后的航点必须都是原路径上的格，连线也不能穿墙。</summary>
    private static void SmoothPathStaysOffWalls(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        for (var y = 0; y < 15; y++)
            PlaceWall(world, 8, y);

        var finder = new Pathfinder(world);
        var raw = finder.FindPath(2, 4, 15, 4);
        t.Check(raw is not null && raw.Count > 0, "绕墙的原始路径存在");
        if (raw is null || raw.Count == 0)
            return;

        var smoothed = finder.SmoothPath(2.5f, 4.5f, raw);

        t.Check(smoothed.Count > 0, "平滑后仍有航点");
        t.Check(smoothed.Count < raw.Count, "平滑后航点数量减少");
        t.Check(smoothed[^1] == raw[^1], "平滑不会改变最终目的地");

        // 平滑航点必须是原路径的子序列
        var cursor = 0;
        var isSubsequence = true;
        foreach (var waypoint in smoothed)
        {
            while (cursor < raw.Count && raw[cursor] != waypoint)
                cursor++;

            if (cursor >= raw.Count)
            {
                isSubsequence = false;
                break;
            }

            cursor++;
        }

        t.Check(isSubsequence, "平滑航点来自原路径且顺序不变");

        // 用比内部采样更细的步长复核每条直线段，确认没有擦着墙穿过去
        var fromX = 2.5f;
        var fromY = 4.5f;
        var crossesWall = false;
        foreach (var waypoint in smoothed)
        {
            var toX = waypoint.X + 0.5f;
            var toY = waypoint.Y + 0.5f;
            var length = MathF.Sqrt((toX - fromX) * (toX - fromX) + (toY - fromY) * (toY - fromY));
            var steps = Math.Max(1, (int)MathF.Ceiling(length / 0.1f));
            for (var i = 1; i <= steps; i++)
            {
                var x = (int)MathF.Floor(fromX + (toX - fromX) * i / steps);
                var y = (int)MathF.Floor(fromY + (toY - fromY) * i / steps);
                if (!world.IsPassable(x, y))
                    crossesWall = true;
            }

            fromX = toX;
            fromY = toY;
        }

        t.Check(!crossesWall, "平滑后的直线段不穿过墙");
    }

    /// <summary>队形槽位必须互不重复、全部可通行，并且按圈向外扩展。</summary>
    private static void FormationSlotsAreUniqueAndPassable(TestRunner t)
    {
        var world = new GameWorld(30, 30);

        // 点击点本身落在岩石上，槽位要自动跳到外围的空地
        world.FillTerrain(13, 13, 4, 4, TerrainType.Rock);

        var slots = world.BuildFormationSlots(14, 14, 40);
        t.Equal(40, slots.Count, "能在岩石区周围凑齐 40 个槽位");

        var seen = new HashSet<(int X, int Y)>();
        var allPassable = true;
        var allUnique = true;
        foreach (var slot in slots)
        {
            if (!seen.Add(slot))
                allUnique = false;
            if (!world.IsPassable(slot.X, slot.Y))
                allPassable = false;
        }

        t.Check(allUnique, "槽位互不重复");
        t.Check(allPassable, "槽位全部可通行");

        var farthest = 0;
        foreach (var slot in slots)
            farthest = Math.Max(farthest, Math.Max(Math.Abs(slot.X - 14), Math.Abs(slot.Y - 14)));

        t.Check(farthest <= 5, "40 个槽位收拢在点击点附近的 11×11 范围内");
    }

    /// <summary>500 个单位的群体指令：全部下发、目标格可通行且分散在点击点周围。</summary>
    private static void LargeGroupMoveOrdersEveryUnit(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        var units = new List<Unit>(500);
        for (var i = 0; i < 500; i++)
        {
            var x = 2 + i % 25;
            var y = 2 + i / 25;
            units.Add(world.Spawn("gi", Scenario.PlayerOwner, x + 0.5f, y + 0.5f, 1f));
        }

        world.OrderMoveGroup(units, 48.5f, 48.5f);

        var moving = 0;
        var passableGoals = 0;
        var nearClick = 0;
        var distinctGoals = new HashSet<(int X, int Y)>();
        foreach (var unit in units)
        {
            if (unit.State == UnitState.Moving)
                moving++;

            var goalX = (int)MathF.Floor(unit.GoalX);
            var goalY = (int)MathF.Floor(unit.GoalY);
            if (world.IsPassable(goalX, goalY))
                passableGoals++;

            if (Math.Abs(goalX - 48) <= 12 && Math.Abs(goalY - 48) <= 12)
                nearClick++;

            distinctGoals.Add(((int)MathF.Floor(unit.GoalX * 2f), (int)MathF.Floor(unit.GoalY * 2f)));
        }

        t.Equal(500, moving, "500 个单位全部收到移动指令");
        t.Equal(500, passableGoals, "每个单位的目标格都可通行");
        t.Equal(500, nearClick, "目标都落在点击点附近的队形区域");
        t.Equal(500, distinctGoals.Count, "500 个步兵各自占据一个互不重复的小格");
    }

    /// <summary>
    /// 混合编队：步兵 1×1、载具 2×2。每个单位占的方块必须互不重叠、全部可通行，
    /// 目标格落在自己的方块内，抵达后才不会靠碰撞推挤解叠。
    /// </summary>
    private static void MixedFormationBlocksDoNotOverlap(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        var units = new List<Unit>(500);
        for (var i = 0; i < 500; i++)
        {
            var x = 2 + i % 25;
            var y = 2 + i / 25;

            // 每五个里有一辆载具，混合比例接近实战里的装甲+步兵编队
            var type = i % 5 == 0 ? "gtnk" : "gi";
            units.Add(world.Spawn(type, Scenario.PlayerOwner, x + 0.5f, y + 0.5f, 1f));
        }

        var expectedVehicles = 0;
        var expectedInfantry = 0;
        foreach (var unit in units)
        {
            if (unit.IsVehicle)
                expectedVehicles++;
            else
                expectedInfantry++;
        }

        world.OrderMoveGroup(units, 40.5f, 40.5f);

        var movingVehicles = 0;
        var movingInfantry = 0;
        var claimedVehicleCells = new HashSet<int>();
        var claimedInfantrySubCells = new HashSet<int>();
        var seenVehicleCells = new HashSet<int>();
        var noOverlap = true;
        var goalsPassable = true;
        var blocksPassable = true;
        var goalInsideBlock = true;

        // 先把载具占的大格收集起来：步兵的小格不能落进车体占位块
        foreach (var unit in units)
        {
            if (!unit.IsVehicle || unit.State != UnitState.Moving)
                continue;

            var goalX = (int)MathF.Floor(unit.GoalX);
            var goalY = (int)MathF.Floor(unit.GoalY);
            var (width, height) = GameWorld.FormationBlockOf(unit);
            var (minX, minY) = GameWorld.FormationBlockOrigin(goalX, goalY, width, height);

            for (var y = minY; y < minY + height; y++)
                for (var x = minX; x < minX + width; x++)
                    claimedVehicleCells.Add(y * 64 + x);
        }

        foreach (var unit in units)
        {
            if (unit.State != UnitState.Moving)
                continue;

            var goalX = (int)MathF.Floor(unit.GoalX);
            var goalY = (int)MathF.Floor(unit.GoalY);
            if (!world.IsPassable(goalX, goalY))
                goalsPassable = false;

            if (unit.IsVehicle)
            {
                movingVehicles++;

                var (width, height) = GameWorld.FormationBlockOf(unit);
                var (minX, minY) = GameWorld.FormationBlockOrigin(goalX, goalY, width, height);

                if (goalX < minX || goalX >= minX + width || goalY < minY || goalY >= minY + height)
                    goalInsideBlock = false;

                for (var y = minY; y < minY + height; y++)
                {
                    for (var x = minX; x < minX + width; x++)
                    {
                        if (!world.IsPassable(x, y))
                            blocksPassable = false;

                        if (!seenVehicleCells.Add(y * 64 + x))
                            noOverlap = false;
                    }
                }
            }
            else
            {
                movingInfantry++;

                // 步兵占的是 2×2 小格：同一大格里的四个步兵互不重叠，也不能压到载具
                if (!world.IsPassable(goalX, goalY))
                    blocksPassable = false;

                if (claimedVehicleCells.Contains(goalY * 64 + goalX))
                    noOverlap = false;

                var subX = (int)MathF.Floor(unit.GoalX * 2f);
                var subY = (int)MathF.Floor(unit.GoalY * 2f);
                if (!claimedInfantrySubCells.Add(subY * 128 + subX))
                    noOverlap = false;
            }
        }

        t.Equal(500, movingVehicles + movingInfantry, "混合编队的 500 个单位全部收到移动指令");
        t.Equal(expectedVehicles, movingVehicles, "所有载具都分到了槽位");
        t.Equal(expectedInfantry, movingInfantry, "所有步兵都分到了槽位");
        t.Check(goalsPassable, "每个单位的目标格可通行");
        t.Check(blocksPassable, "占位方块的每一格都可通行");
        t.Check(goalInsideBlock, "载具目标格落在自己的占位方块内");
        t.Check(noOverlap, "载具方块与步兵小格互不重叠");
    }

#if NEX_BETA
    /// <summary>
    /// 载具队形要像原版一样聚拢：九辆坦克围着点击点排成紧挨着的 3×3，
    /// 而不是每辆车各自占一块 2×2、整队散成每隔一格站一辆。
    /// </summary>
    private static void VehiclesFormationPacksTight(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var units = new List<Unit>(9);
        for (var i = 0; i < 9; i++)
            units.Add(world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, 2.5f + i, 1f));

        world.OrderMoveGroup(units, 12.5f, 12.5f);

        var goals = new HashSet<(int X, int Y)>();
        var farthest = 0;
        foreach (var unit in units)
        {
            var goalX = (int)MathF.Floor(unit.GoalX);
            var goalY = (int)MathF.Floor(unit.GoalY);
            goals.Add((goalX, goalY));
            farthest = Math.Max(farthest, Math.Max(Math.Abs(goalX - 12), Math.Abs(goalY - 12)));
        }

        t.Equal(9, goals.Count, "九辆坦克各占一个互不重复的格子");
        t.Equal(1, farthest, "九辆坦克紧挨着排成 3×3");
    }

    /// <summary>
    /// 九辆坦克真的走到位后要紧挨着挤成一小团，而不是各守自己的格子散开；
    /// 停稳后仍然一格一辆，不会两辆车压在同一格上。
    /// </summary>
    private static void VehiclesArriveAdjacent(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var units = new List<Unit>(9);
        for (var i = 0; i < 9; i++)
            units.Add(world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, 2.5f + i, 1f));

        world.OrderMoveGroup(units, 12.5f, 12.5f);
        for (var i = 0; i < 600; i++)
            world.Update(0.05f);

        var idle = 0;
        var cells = new HashSet<(int X, int Y)>();
        var minX = int.MaxValue;
        var maxX = int.MinValue;
        var minY = int.MaxValue;
        var maxY = int.MinValue;
        foreach (var unit in units)
        {
            if (unit.State == UnitState.Idle)
                idle++;

            var cellX = (int)MathF.Floor(unit.X);
            var cellY = (int)MathF.Floor(unit.Y);
            cells.Add((cellX, cellY));
            minX = Math.Min(minX, cellX);
            maxX = Math.Max(maxX, cellX);
            minY = Math.Min(minY, cellY);
            maxY = Math.Max(maxY, cellY);
        }

        t.Equal(9, idle, "九辆坦克都停稳");
        t.Equal(9, cells.Count, "九辆坦克各占一格");
        t.Check(maxX - minX <= 2 && maxY - minY <= 2,
            $"九辆坦克收拢成一小团（{maxX - minX + 1}×{maxY - minY + 1}）");
    }
#endif

    /// <summary>步兵专用 2×2 小格寻路：路径逐小格相邻、每个小格所属大格可通行。</summary>
    private static void InfantrySubGridPathIsLegal(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        for (var y = 0; y < 19; y++)
            PlaceWall(world, 8, y);

        // 起点大格 (2,4) → 小格 (4,8)；目标大格 (12,4) → 小格 (25,8)
        var path = new Pathfinder(world, 2).FindPath(4, 8, 25, 8);
        t.Check(path is not null && path.Count > 0, "小格寻路能找到路径");

        if (path is null || path.Count == 0)
            return;

        t.Check(path[^1] == (25, 8), "小格路径落在目标小格");

        var legal = true;
        var previousX = 4;
        var previousY = 8;
        foreach (var cell in path)
        {
            var dx = Math.Abs(cell.X - previousX);
            var dy = Math.Abs(cell.Y - previousY);
            if (dx > 1 || dy > 1 || (dx == 0 && dy == 0) || !world.IsPassable(cell.X / 2, cell.Y / 2))
                legal = false;

            previousX = cell.X;
            previousY = cell.Y;
        }

        t.Check(legal, "小格路径逐格相邻且所属大格可通行");
    }

    /// <summary>同一个大格最多站四个步兵：第五个会被分到相邻大格的小格。</summary>
    private static void FourInfantryShareOneCell(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var units = new List<Unit>(5);
        for (var i = 0; i < 5; i++)
            units.Add(world.Spawn("gi", Scenario.PlayerOwner, 2.5f + i, 2.5f, 1f));

        // 点击点落在 (8,8) 大格的右下小格中心
        world.OrderMoveGroup(units, 8.75f, 8.75f);

        var goals = new HashSet<(int X, int Y)>();
        var inClickedCell = 0;
        var allMoving = true;
        foreach (var unit in units)
        {
            if (unit.State != UnitState.Moving)
                allMoving = false;

            var subX = (int)MathF.Floor(unit.GoalX * 2f);
            var subY = (int)MathF.Floor(unit.GoalY * 2f);
            goals.Add((subX, subY));

            if (subX / 2 == 8 && subY / 2 == 8)
                inClickedCell++;
        }

        t.Check(allMoving, "五个步兵都收到移动指令");
        t.Equal(5, goals.Count, "五个步兵各占一个互不重复的小格");
        t.Equal(4, inClickedCell, "同一个大格正好站四个步兵，第五个分到相邻大格");
    }

    /// <summary>
    /// 步兵之间没有体积碰撞，但落点仍按 2×2 小格分配：
    /// 一群人走到同一个落点区域后，任意两人都不会被分到同一个小格。
    /// </summary>
    private static void InfantryDoNotShareSubCell(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var units = new List<Unit>(12);
        for (var i = 0; i < 12; i++)
            units.Add(world.Spawn("gi", Scenario.PlayerOwner, 2.5f + i * 0.5f, 2.5f, 1.5f));

        world.OrderMoveGroup(units, 10.5f, 10.5f);

        for (var i = 0; i < 160; i++)
            world.Update(0.05f);

        var subCells = new HashSet<(int X, int Y)>();
        foreach (var unit in units)
            subCells.Add(((int)MathF.Floor(unit.X * 2f), (int)MathF.Floor(unit.Y * 2f)));

        t.Equal(units.Count, subCells.Count, "十二个步兵各占一个互不重复的小格");
    }

#if NEX_BETA
    private static void InfantryPassThrough(TestRunner t)
    {
        var world = new GameWorld(24, 12);
        world.FillTerrain(0, 0, 24, 5, TerrainType.Rock);
        world.FillTerrain(0, 6, 24, 6, TerrainType.Rock);
        var guard = world.Spawn("gi", 0, 9.25f, 5.25f, 2);
        world.Spawn("cons", 0, 9.25f, 5.75f, 2);
        var finder = new Pathfinder(world, 2);
        var normal = finder.FindPath(4, 10, 32, 10);
        var detour = finder.FindPathAroundUnits(4, 10, 32, 10);
        t.Check(normal is { Count: 28 } && normal.Contains((18, 10)) &&
            detour is { Count: 28 } && detour.Contains((18, 10)), "一格宽通道站满步兵，普通和绕行寻路仍直达");
        var a = world.Spawn("gi", 0, 2.25f, 5.25f, 2);
        var b = world.Spawn("gi", 0, 16.25f, 5.25f, 2);
        world.OrderMove(a, 17.25f, 5.25f);
        world.OrderMove(b, 1.25f, 5.25f);
        bool met = false, straight = true;
        for (int i = 0; i < 600; i++)
        {
            world.Update(.05f);
            met |= (int)(a.X*2) == (int)(b.X*2);
            straight &= a.Y == 5.25f && b.Y == 5.25f && guard.X == 9.25f && guard.Y == 5.25f;
        }
        t.Check(straight && met && a.X == 17.25f && b.X == 1.25f, "相向行走可重叠穿过，待命者原地不动");
        world.Spawn("gtnk", 0, 12.5f, 5.5f, 1);
        t.Check(finder.FindPath(4, 10, 32, 10) == null, "步兵仍不能穿过堵路的坦克");
    }

    private static void InfantryStopTogether(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var guard = world.Spawn("gi", 0, 9.25f, 9.25f, 2);
        var squad = new List<Unit>();
        for (int i = 0; i < 10; i++)
        {
            var u = world.Spawn("gi", 0, 9.29f, 9.32f, 2);
            u.MoveTo(16.75f, 9.75f);
            world.OrderStop(u);
            squad.Add(u);
        }
        for (int i = 0; i < 100; i++) world.Update(.05f);
        var occupied = new HashSet<(float, float)> { (guard.X, guard.Y) };
        bool parked = guard.X == 9.25f && guard.Y == 9.25f;
        foreach (var u in squad)
            parked &= u.State == UnitState.Idle && u.X % .5f == .25f && u.Y % .5f == .25f &&
                Math.Abs(u.X-9.29f) < 2 && Math.Abs(u.Y-9.32f) < 2 && occupied.Add((u.X,u.Y));
        t.Check(parked, "多人同时停止时保留原驻兵，按附近小格分散停靠");

        var crowd = new GameWorld(30, 30);
        for (int i = 0; i < 196; i++)
            crowd.OrderStop(crowd.Spawn("gi", 0, 12.25f, 12.25f, 2));
        for (int i = 0; i < 130; i++) crowd.Update(.05f);
        occupied.Clear();
        bool separated = true;
        foreach (var u in crowd.Units)
            separated &= u.State == UnitState.Idle && u.X % .5f == .25f && u.Y % .5f == .25f &&
                occupied.Add((u.X, u.Y));
        t.Check(separated && occupied.Count == 196, "同点停止 196 人可向外继续寻找小格");

        var passing = world.Spawn("gi", 0, 3.25f, 3.25f, 2);
        world.OrderMove(passing, 18.25f, 3.25f);
        var incoming = world.Spawn("gi", 0, 3.25f, 10.25f, 2);
        world.OrderMove(incoming, 3.25f, 3.25f);
        t.Check(incoming.GoalX == 3.25f && incoming.GoalY == 3.25f, "经过的步兵不抢占落点");
        var late = world.Spawn("gi", 0, 3.25f, 3.25f, 2);
        for (int i = 0; i < 300; i++) world.Update(.05f);
        t.Check(late.X == 3.25f && late.Y == 3.25f && incoming.State == UnitState.Idle &&
            (incoming.X, incoming.Y) != (late.X, late.Y), "行军途中落点被占，到达后重新选位");
    }
#else
    /// <summary>已被步兵占着的小格对其它步兵是硬阻挡。</summary>
    private static void OccupiedSubCellIsHardBlocked(TestRunner t)
    {
        var world = new GameWorld(24, 24);

        // 在 (8,8) 大格的左上小格（小格 16,16）站一个步兵
        world.Spawn("gi", Scenario.PlayerOwner, 8.25f, 8.25f, 1f);

        var path = new Pathfinder(world, 2).FindPath(4, 16, 17, 17);
        t.Check(path is not null && path.Count > 0, "绕开占位小格的路径存在");

        if (path is null)
            return;

        t.Check(!path.Contains((16, 16)), "路径不会穿过已被占的小格");
    }

#endif

    private static void PlaceWall(GameWorld world, int x, int y)
    {
        var definition = BuildingCatalog.Get(BuildingCatalog.ConcreteWall);
        world.PlaceStructure(BuildingCatalog.ConcreteWall, Scenario.PlayerOwner, x, y,
            definition.Width, definition.Height, 0);
    }
}
