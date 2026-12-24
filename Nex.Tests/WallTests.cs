using System;
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 围墙：单格阻挡工事，兵营解锁，能挡住寻路与通行，被打掉后格子恢复通行。
/// </summary>
internal static class WallTests
{
    public static void Run(TestRunner t)
    {
        CatalogDefinesWall(t);
        WallNeedsBarracks(t);
        WallBlocksMovement(t);
        PlacementAcceptsWallNearBase(t);
        DestroyedWallOpensCell(t);
    }

    private static void CatalogDefinesWall(TestRunner t)
    {
        var wall = BuildingCatalog.Get(BuildingCatalog.ConcreteWall);

        t.Check(BuildingCatalog.IsWall(BuildingCatalog.ConcreteWall), "混凝土墙属于围墙类建筑");

        t.Equal(1, wall.Width, "围墙占地 1 格宽");
        t.Equal(1, wall.Height, "围墙占地 1 格高");
        t.Equal(100, wall.Cost, "围墙造价 100");
        t.EqualFloat(300f, wall.MaxHp, "围墙耐久 300");
        t.Equal(BuildingCatalog.Barracks, wall.Requires, "围墙以兵营为前置");
        t.Check(BuildingCatalog.All.Contains(BuildingCatalog.ConcreteWallDef), "围墙在可建造清单里");
    }

    private static void WallNeedsBarracks(TestRunner t)
    {
        var world = NewWorld();

        t.Check(!world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.ConcreteWall), "没有兵营时围墙锁着");

        BuildBase(world);

        t.Check(world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.ConcreteWall), "兵营建好后解锁围墙");
    }

    private static void WallBlocksMovement(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.ConcreteWall, 5, 5);

        t.Check(!world.IsPassable(5, 5), "围墙所在的格子不可通行");

        var path = new Pathfinder(world).FindPath(2, 5, 9, 5);
        t.Check(path is not null, "挡了一格后依然能绕过去");
        t.Check(path is not null && path.All(cell => cell != (5, 5)), "寻路结果不会穿过墙格");
    }

    private static void PlacementAcceptsWallNearBase(TestRunner t)
    {
        var world = NewWorld();
        BuildBase(world);

        var wall = BuildingCatalog.Get(BuildingCatalog.ConcreteWall);

        // 基地主建筑占 1..4 格，6,6 距它 2 格，仍在建造范围内
        var near = BuildPlacement.Evaluate(world, wall, 6.5f, 6.5f);
        t.Equal(PlacementStatus.Ready, near.Status, "基地旁的空地可以放围墙");
        t.Equal(6, near.OriginX, "1 格建筑直接落在光标格");
        t.Equal(6, near.OriginY, "1 格建筑直接落在光标格");

        var far = BuildPlacement.Evaluate(world, wall, 14.5f, 14.5f);
        t.Equal(PlacementStatus.OutOfRange, far.Status, "离基地太远放不了围墙");

        Place(world, BuildingCatalog.ConcreteWall, 6, 6);
        var occupied = BuildPlacement.Evaluate(world, wall, 6.5f, 6.5f);
        t.Equal(PlacementStatus.Occupied, occupied.Status, "已经有墙的格子不能再放");
    }

    private static void DestroyedWallOpensCell(TestRunner t)
    {
        var world = NewWorld();
        var wall = Place(world, BuildingCatalog.ConcreteWall, 5, 5);

        t.Check(!world.IsPassable(5, 5), "围墙挡住格子");

        wall.TakeDamage(wall.MaxHp);
        world.Update(0.05f);

        t.Check(!world.Structures.Contains(wall), "被摧毁的围墙从场上移除");
        t.Check(world.IsPassable(5, 5), "围墙倒下后格子恢复通行");
    }

    private static GameWorld NewWorld() => new(16, 16);

    /// <summary>直接摆一栋已完工建筑；测试不关心花费，统一按 0 元落子。</summary>
    private static Structure Place(GameWorld world, string type, int x, int y)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, Scenario.PlayerOwner, x, y,
            definition.Width, definition.Height, 0)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }

    /// <summary>按科技树顺序摆出基地：主建筑 → 精炼厂 → 电厂 → 兵营。</summary>
    private static void BuildBase(GameWorld world)
    {
        Place(world, BuildingCatalog.ConstructionYard, 1, 1);
        Place(world, BuildingCatalog.Refinery, 6, 1);
        Place(world, BuildingCatalog.PowerPlant, 11, 1);
        Place(world, BuildingCatalog.Barracks, 13, 4);
    }
}
