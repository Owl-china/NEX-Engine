using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 战争迷雾的三态规则：初始只亮己方周围、移动后旧区转已探索、
/// 敌方不会给玩家提供视野、单位阵亡后视野收缩，以及边缘与越界查询不崩。
/// </summary>
internal static class FogTests
{
    public static void Run(TestRunner t)
    {
        InitialRevealsOnlyAroundOwnForces(t);
        MovingTurnsOldAreaExplored(t);
        EnemyDoesNotRevealAndIsHiddenInFog(t);
        DeadUnitStopsRevealing(t);
        StructureRevealsAndStopsWhenLost(t);
        UnderConstructionStructureDoesNotReveal(t);
        WorldUpdateRecomputesAutomatically(t);
        EdgesAndOutOfBounds(t);
        var world = PlayerAt(4.5f, 4.5f, out var unit);
        var fog = world.Fog;
        fog.Recompute(world, Scenario.PlayerOwner);
        long first = fog.Revision;
        fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(first, fog.Revision, "相同视野可复用迷雾缓存");
        unit.SetPosition(11.5f, 11.5f);
        fog.Recompute(world, Scenario.PlayerOwner);
        t.Check(fog.Revision > first, "视野变化使缓存失效");
        long moved = fog.Revision;
        fog.RevealAll();
        t.Check(fog.Revision > moved, "揭开未探索区域使缓存失效");
        long revealed = fog.Revision;
        fog.RevealAll();
        t.Equal(revealed, fog.Revision, "重复揭开地图不重建缓存");
#if NEX_BETA
        world.ClearUnits(Scenario.PlayerOwner);
#else
        // Alpha 没有场景清场命令，通过正常阵亡和尸体清理留下编号空洞。
        unit.TakeDamage(unit.MaxHp);
        for (int step = 0; step < 600 && world.GetUnit(unit.Id) != null; step++)
            world.Update(1f / 60);
#endif
        var replacement = world.Spawn("gi", Scenario.PlayerOwner, 1f, 1f, 2f);
        t.Check(world.GetUnit(unit.Id) is null && world.GetUnit(replacement.Id) == replacement,
            "删除单位留下编号空洞后仍可定位单位");
    }

    private static GameWorld NewWorld() => new(16, 16);

    private static GameWorld PlayerAt(float x, float y, out Unit unit)
    {
        var world = NewWorld();
        unit = world.Spawn("gi", Scenario.PlayerOwner, x, y, 2f);
        unit.CanRetreat = false;
        return world;
    }

    private static void InitialRevealsOnlyAroundOwnForces(TestRunner t)
    {
        var world = PlayerAt(4.5f, 4.5f, out _);

        // 世界构造完成后还没推进，此时迷雾应全部是未探索
        t.Equal(FogState.Unexplored, world.Fog.StateAt(4, 4), "重算前脚下也是未探索");

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Visible, world.Fog.StateAt(4, 4), "己方单位脚下进入视野");
        t.Equal(FogState.Visible, world.Fog.StateAt(10, 4), "视野半径边缘（6 格）可见");
        t.Equal(FogState.Unexplored, world.Fog.StateAt(11, 4), "视野半径外保持未探索");
        t.Equal(FogState.Unexplored, world.Fog.StateAt(15, 15), "地图另一头仍是未探索");
    }

    private static void MovingTurnsOldAreaExplored(TestRunner t)
    {
        var world = PlayerAt(4.5f, 4.5f, out var unit);

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Visible, world.Fog.StateAt(4, 4), "移动前旧位置可见");

        // 直接改站位模拟走远后的下一帧，避免依赖寻路步长
        unit.SetPosition(12.5f, 12.5f);
        world.Fog.Recompute(world, Scenario.PlayerOwner);

        t.Equal(FogState.Explored, world.Fog.StateAt(4, 4), "离开后旧位置降为已探索");
        t.Equal(FogState.Visible, world.Fog.StateAt(12, 12), "新位置进入视野");
        t.Check(!world.Fog.IsVisible(4, 4), "已探索不等于当前可见");
        t.Check(world.Fog.IsExplored(4, 4), "已探索的格子不会退回全黑");
    }

    private static void EnemyDoesNotRevealAndIsHiddenInFog(TestRunner t)
    {
        var world = NewWorld();
        var player = world.Spawn("gi", Scenario.PlayerOwner, 4.5f, 4.5f, 2f);
        player.CanRetreat = false;
        var enemy = world.Spawn("cons", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);
        enemy.CanRetreat = false;

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Unexplored, world.Fog.StateAt(12, 12), "敌方单位不会给玩家提供视野");
        t.Check(!world.Fog.IsVisible(enemy), "迷雾里的敌方单位不可见");

        // 玩家走近后，敌方所在格才进入视野
        player.SetPosition(10.5f, 10.5f);
        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Visible, world.Fog.StateAt(12, 12), "走近后敌方所在格可见");
        t.Check(world.Fog.IsVisible(enemy), "走近后敌方单位可见");
    }

    private static void DeadUnitStopsRevealing(TestRunner t)
    {
        var world = PlayerAt(4.5f, 4.5f, out var unit);

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Visible, world.Fog.StateAt(8, 4), "阵亡前单位周围可见");

        unit.TakeDamage(unit.MaxHp);
        t.Check(unit.IsDead, "测试前置：单位已阵亡");

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Explored, world.Fog.StateAt(4, 4), "阵亡后脚下只剩已探索");
        t.Equal(FogState.Explored, world.Fog.StateAt(8, 4), "阵亡后周围降为已探索");
        t.Check(!world.Fog.IsVisible(8, 4), "阵亡单位不再提供视野");
    }

    private static void StructureRevealsAndStopsWhenLost(TestRunner t)
    {
        var world = NewWorld();
        var definition = BuildingCatalog.PowerPlantDef;
        var structure = world.PlaceStructure(
            definition.Type, Scenario.PlayerOwner, 2, 2, definition.Width, definition.Height, 0);

        if (structure is null)
        {
            t.Fail("测试前置：电厂无法放置");
            return;
        }

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Visible, world.Fog.StateAt(10, 2), "电厂提供半径 8 的视野");
        t.Equal(FogState.Unexplored, world.Fog.StateAt(11, 2), "电厂视野外仍是未探索");

        structure.TakeDamage(structure.MaxHp);
        t.Check(structure.IsDead, "测试前置：建筑已被摧毁");

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Explored, world.Fog.StateAt(10, 2), "建筑被毁后视野收回");
        t.Check(!world.Fog.IsVisible(structure), "被毁建筑不再提供视野");
    }

    private static void UnderConstructionStructureDoesNotReveal(TestRunner t)
    {
        var world = NewWorld();
        var definition = BuildingCatalog.PowerPlantDef;
        world.PlaceStructure(definition.Type, Scenario.PlayerOwner, 2, 2,
            definition.Width, definition.Height, 0, complete: false);

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Unexplored, world.Fog.StateAt(2, 2), "施工中的建筑不提供视野");
        t.Equal(FogState.Unexplored, world.Fog.StateAt(10, 2), "施工中的建筑周围也未探索");
    }

    private static void WorldUpdateRecomputesAutomatically(TestRunner t)
    {
        var world = PlayerAt(4.5f, 4.5f, out _);

        t.Equal(FogState.Unexplored, world.Fog.StateAt(4, 4), "推进世界前迷雾未计算");

        world.Update(1f / 60f);
        t.Equal(FogState.Visible, world.Fog.StateAt(4, 4), "世界推进一帧后迷雾自动点亮");
    }

    private static void EdgesAndOutOfBounds(TestRunner t)
    {
        var world = PlayerAt(0.5f, 0.5f, out _);

        world.Fog.Recompute(world, Scenario.PlayerOwner);
        t.Equal(FogState.Visible, world.Fog.StateAt(0, 0), "贴角单位能看见自己的格子");
        t.Equal(FogState.Unexplored, world.Fog.StateAt(-1, 0), "负坐标按未探索处理");
        t.Equal(FogState.Unexplored, world.Fog.StateAt(0, -1), "上方越界按未探索处理");
        t.Equal(FogState.Unexplored, world.Fog.StateAt(16, 16), "超出地图按未探索处理");
        t.Check(!world.Fog.IsVisible(-1, -1), "越界查询不会报告可见");
        t.Check(!world.Fog.IsExplored(16, 16), "越界查询不会报告已探索");
    }
}
