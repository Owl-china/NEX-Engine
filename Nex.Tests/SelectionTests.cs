using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 多选框选与编队的选人规则：替换/加选/切换、清空、编队存取、阵亡剔除与编队反查。
/// 这些规则都由 GameWorld 负责，双击同类与镜头居中在渲染层，靠这里的选择原语保证行为一致。
/// </summary>
internal static class SelectionTests
{
    public static void Run(TestRunner t)
    {
        SingleSelectReplaces(t);
        SelectManyFiltersDead(t);
        AddAndToggle(t);
        ClearAlsoDropsStructure(t);
        AssignAndRecallControlGroup(t);
        DeadMembersPruned(t);
        ControlGroupIndexLookup(t);
    }

    /// <summary>新开一个干净的世界并生成一名指定归属的步兵，避免用例之间互相影响。</summary>
    private static (GameWorld World, Unit Unit) SpawnOne(string type, int owner)
    {
        var world = new GameWorld(16, 16);
        var unit = world.Spawn(type, owner, 4f, 4f, 2f);
        unit.CanRetreat = false;
        return (world, unit);
    }

    private static void SingleSelectReplaces(TestRunner t)
    {
        var (world, first) = SpawnOne("gi", 0);
        var second = world.Spawn("gi", 0, 6f, 4f, 2f);
        second.CanRetreat = false;

        world.Select(first);
        t.Equal(1, world.SelectedUnits.Count, "单击选中一个单位");
        t.Check(world.IsSelected(first), "被点中的单位处于选中状态");

        // 不带修饰键的单击是替换选择，不会把上一批单位留在队列里
        world.Select(second);
        t.Equal(1, world.SelectedUnits.Count, "再次单击替换掉原来的选择");
        t.Check(!world.IsSelected(first), "原来的单位被顶掉");
        t.Check(world.IsSelected(second), "新点中的单位处于选中状态");
    }

    private static void SelectManyFiltersDead(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var aliveA = world.Spawn("gi", 0, 4f, 4f, 2f);
        var aliveB = world.Spawn("gi", 0, 6f, 4f, 2f);
        var dead = world.Spawn("gi", 0, 8f, 4f, 2f);
        dead.CanRetreat = false;
        dead.TakeDamage(dead.MaxHp);

        world.SelectMany(new[] { aliveA, aliveB, dead });
        t.Equal(2, world.SelectedUnits.Count, "整组选择会跳过已阵亡单位");
        t.Check(!world.IsSelected(dead), "阵亡单位不会被选进来");
    }

    private static void AddAndToggle(TestRunner t)
    {
        var (world, first) = SpawnOne("gi", 0);
        var second = world.Spawn("gi", 0, 6f, 4f, 2f);
        second.CanRetreat = false;

        world.Select(first);
        world.AddToSelection(second);
        t.Equal(2, world.SelectedUnits.Count, "加选后队列变成两个");

        // 重复加选同一个单位不应出现两份
        world.AddToSelection(second);
        t.Equal(2, world.SelectedUnits.Count, "重复加选同一个单位不会翻倍");

        // Ctrl 点选已在队列里的单位：把它摘出去
        world.ToggleSelection(second);
        t.Equal(1, world.SelectedUnits.Count, "切换已选中单位会把它移出队列");
        t.Check(world.IsSelected(first), "另一个单位仍保持选中");

        world.ToggleSelection(first);
        t.Equal(0, world.SelectedUnits.Count, "切换最后一个单位后队列为空");
    }

    private static void ClearAlsoDropsStructure(TestRunner t)
    {
        var (world, unit) = SpawnOne("gi", 0);
        var definition = BuildingCatalog.PowerPlantDef;
        var structure = world.PlaceStructure(
            definition.Type, 0, 2, 2, definition.Width, definition.Height, 0);
        t.Check(structure is not null, "测试用建筑摆放在空白地图上");

        world.Select(unit);
        world.SelectStructure(structure);
        t.Check(world.SelectedStructure == structure, "选中建筑时结构面板的目标生效");
        t.Equal(0, world.SelectedUnits.Count, "选中建筑会清空单位选择");

        world.ClearSelection();
        t.Check(world.SelectedStructure is null, "清空选择会一并清掉建筑目标");
        t.Equal(0, world.SelectedUnits.Count, "清空选择后单位队列为空");
    }

    private static void AssignAndRecallControlGroup(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var a = world.Spawn("gi", 0, 4f, 4f, 2f);
        var b = world.Spawn("gi", 0, 6f, 4f, 2f);
        a.CanRetreat = false;
        b.CanRetreat = false;
        var c = world.Spawn("gi", 0, 8f, 4f, 2f);
        c.CanRetreat = false;

        world.SelectMany(new[] { a, b });
        world.AssignControlGroup(1);
        t.Equal(2, world.ControlGroup(1).Count, "Ctrl+1 把当前选择存成编队 1");
        t.Check(world.HasControlGroup(1), "编队 1 存在");

        // 换一批选择再存到别的编号，原有编队不受影响
        world.SelectMany(new[] { c });
        world.AssignControlGroup(2);
        t.Equal(1, world.ControlGroup(2).Count, "编队 2 只包含新选的单位");
        t.Equal(2, world.ControlGroup(1).Count, "编队 1 的内容保持不变");

        // 呼出编队就是把整组替换进当前选择
        world.SelectMany(new[] { c });
        world.SelectMany(world.ControlGroup(1));
        t.Equal(2, world.SelectedUnits.Count, "呼出编队后当前选择就是编队成员");
        t.Check(world.IsSelected(a) && world.IsSelected(b), "编队成员重新处于选中状态");
        t.Check(!world.IsSelected(c), "不属于该编队的单位被顶掉");

        // 空选择按 Ctrl+编号等于清掉这个编队
        world.ClearSelection();
        world.AssignControlGroup(2);
        t.Check(!world.HasControlGroup(2), "空选择存编队会清掉对应编号");
    }

    private static void DeadMembersPruned(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var a = world.Spawn("gi", 0, 4f, 4f, 2f);
        var b = world.Spawn("gi", 0, 6f, 4f, 2f);
        a.CanRetreat = false;
        b.CanRetreat = false;

        world.SelectMany(new[] { a, b });
        world.AssignControlGroup(3);

        a.TakeDamage(a.MaxHp);
        t.Equal(1, world.ControlGroup(3).Count, "取编队时会自动剔掉阵亡成员");

        b.TakeDamage(b.MaxHp);
        t.Equal(0, world.ControlGroup(3).Count, "成员全部阵亡后编队为空");
        t.Check(!world.HasControlGroup(3), "空编队不再报告存在");
    }

    private static void ControlGroupIndexLookup(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var a = world.Spawn("gi", 0, 4f, 4f, 2f);
        var b = world.Spawn("gi", 0, 6f, 4f, 2f);
        a.CanRetreat = false;
        b.CanRetreat = false;

        world.SelectMany(new[] { a });
        world.AssignControlGroup(5);
        t.Equal(5, world.ControlGroupIndexOf(a), "单位能查到自己所在的编队号");

        t.Equal(0, world.ControlGroupIndexOf(b), "没存过编队的单位返回 0");

        // 同一单位存进多个编队时，反查按编号从小到大取第一个
        world.SelectMany(new[] { a });
        world.AssignControlGroup(2);
        t.Equal(2, world.ControlGroupIndexOf(a), "多编队归属时反查取编号小的");

        // 把编号小的那个编队清掉后，反查回落到另一个编队
        world.ClearSelection();
        world.AssignControlGroup(2);
        t.Equal(5, world.ControlGroupIndexOf(a), "清掉编队 2 后反查回落到编队 5");
    }
}
