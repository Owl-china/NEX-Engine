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
#if NEX_BETA
        IndexedMembership(t);
        IndexedTeamEvents(t);
#endif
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

#if NEX_BETA
    private static void IndexedTeamEvents(TestRunner t)
    {
        GameWorld NewWorld() => new(64, 64) { EnemyAi = null, TrackOutcome = false };

        static Unit[] Fill(GameWorld w, Unit last)
        {
            var members = new Unit[65];
            for (int i = 0; i < 64; ++i)
                members[i] = w.Spawn("gi", 0, 22.5f + 2 * (i % 8), 30.5f + 2 * (i / 8), 2);
            members[64] = last;
            w.SelectMany(members);
            w.AssignControlGroup(10);
            return members;
        }

        var dock = NewWorld();
        dock.FillTerrain(8, 0, 8, 16, TerrainType.Water);
        var ship = dock.Spawn("lcrf", 0, 10.5f, 5.5f, 1);
        var tank = dock.Spawn("gtnk", 0, 7.5f, 5.5f, 2);
        var crew = Fill(dock, tank);
        t.Check(dock.IsSelected(tank) && dock.ControlGroupIndexOf(tank) == 10, "装船前第十组与选择已建索引");
        dock.OrderLoad([tank], ship);
        dock.Update(.05f);
        t.Check(tank.IsLoaded && !dock.IsSelected(tank) && dock.ControlGroupIndexOf(tank) == 0 &&
            dock.ControlGroup(10).Count == 64 && dock.IsSelected(crew[63]), "装船后移除成员并保留其余选择");
        dock.SelectMany(crew[1..64]);
        dock.AssignControlGroup(2);
        dock.SelectMany(dock.ControlGroup(10));
        t.Check(dock.Selected == crew[0] && dock.SelectedUnits.Count == 64 &&
            dock.ControlGroupIndexOf(crew[0]) == 10 && dock.ControlGroupIndexOf(crew[1]) == 2,
            "跨队召回保留首选单位和最低编号标识");

        var psi = NewWorld();
        var trooper = psi.Spawn("ptroop", 1, 8.5f, 8.5f, 2.5f);
        var victim = psi.Spawn("cons", 0, 12.5f, 8.5f, 2f);
        var team = Fill(psi, victim);
        t.Check(psi.IsSelected(victim) && psi.ControlGroupIndexOf(victim) == 10, "控制前已建立编队索引");
        psi.OrderAttack(new[] { trooper }, victim);
        psi.Update(.1f);
        t.Check(victim.Owner == 1 && !psi.IsSelected(victim) && psi.ControlGroupIndexOf(victim) == 0 &&
            psi.ControlGroup(10).Count == 64 && psi.ControlGroupIndexOf(team[0]) == 10, "易主后编队与选择立即同步");

        var barracks = NewWorld();
        barracks.Avionics = new();
        barracks.EnableDrawer(new DrawerRules());
        barracks.PlaceStructure(BuildingCatalog.ConstructionYard, 0, 2, 2, 4, 4, 0);
        barracks.PlaceStructure(BuildingCatalog.PowerPlant, 0, 2, 8, 2, 2, 0);
        barracks.PlaceStructure(BuildingCatalog.Barracks, 0, 9, 10, 3, 2, 0);
        var old = barracks.Spawn("gi", 0, 20, 20, 2);
        var main = Fill(barracks, old);
        t.Check(barracks.ControlGroupIndexOf(old) == 10, "大编队补员前有完整标识");
        old.TakeDamage(old.MaxHp);
        barracks.Update(.2f);
        t.Check(barracks.ControlGroup(10).Count == 64 && barracks.ControlGroupIndexOf(main[0]) == 10 &&
            barracks.ControlGroupIndexOf(old) == 0, "阵亡后重建余下 64 人的编队索引");
        barracks.AutoTeams.Add(10);
        for (int i = 0; i < 160 && barracks.ControlGroup(10).Count < 65; ++i)
            barracks.Update(.1f);
        var group = barracks.ControlGroup(10);
        var fresh = group[^1];
        t.Check(group.Count == 65 && fresh != old && fresh != main[63] && !barracks.IsSelected(fresh) &&
            barracks.ControlGroupIndexOf(fresh) == 10, "自动补员追加到已建立索引的编队且不抢选中");
        barracks.SelectMany(group);
        t.Check(barracks.IsSelected(fresh) && barracks.Selected == main[0] && barracks.SelectedUnits.Count == 65,
            "召回大编队时包含新成员且顺序不变");
    }

    private static void IndexedMembership(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        var pool = new Unit[144];
        for (int i = 0; i < pool.Length; i++)
            pool[i] = world.Spawn("gi", 0, 2.5f + (i % 16) * 2, 2.5f + (i / 16) * 2, 2f);
        var live = world.SelectedUnits;
        foreach (int count in new[] { 1, 63, 64, 65, 128 })
        {
            world.SelectMany(pool[..count]);
            t.Check(live.Count == count && live[0] == pool[0] && world.IsSelected(pool[count - 1]) &&
                !world.IsSelected(pool[count]), "替换选择时只读视图和成员查询一致 " + count);
            world.AddToSelection(pool[count]);
            world.AddToSelection(pool[count]);
            t.Check(live.Count == count + 1 && live[count] == pool[count] && world.IsSelected(pool[count]),
                "加选成员只出现一次 " + count);
            world.ToggleSelection(pool[count - 1]);
            t.Check(live.Count == count && !world.IsSelected(pool[count - 1]) && world.IsSelected(pool[count]),
                "等量换人立即更新成员查询 " + count);
        }
        world.SelectMany(pool[..96]);
        world.AssignControlGroup(8);
        world.SelectMany(pool[32..128]);
        world.AssignControlGroup(3);
        t.Check(world.ControlGroupIndexOf(pool[31]) == 8 && world.ControlGroupIndexOf(pool[33]) == 3 &&
            world.ControlGroupIndexOf(pool[129]) == 0, "大编队反查保留最低编号和独立快照");
        var old = world.ControlGroup(3);
        world.SelectMany(pool[48..]);
        world.AssignControlGroup(3);
        t.Check(old[0] == pool[32] && world.ControlGroup(3)[0] == pool[48] &&
            world.ControlGroupIndexOf(pool[33]) == 8, "等长替换编队不复用旧成员");
        var duplicate = new List<Unit>(pool[..96]) { pool[1] };
        world.SelectMany(duplicate);
        t.Check(world.IsSelected(pool[1]) && live.Count == 97, "批量选择保留重复输入");
        world.ToggleSelection(pool[1]);
        t.Check(live.Count == 96 && live[^1] == pool[1] && live[1] == pool[2] && world.IsSelected(pool[1]),
            "单次切换只移除首个重复引用");
        world.ModifySelection(new[] { pool[1], pool[1], pool[109], pool[110] }, true);
        t.Check(!world.IsSelected(pool[1]) && world.IsSelected(pool[110]) && live[^2] == pool[109] &&
            live[^1] == pool[110], "大选择的反选去重和追加顺序");
        world.ModifySelection(new[] { pool[104], pool[107] }, false);
        t.Check(world.IsSelected(pool[104]) && live[^1] == pool[107], "已建索引后批量追加");
        var victim = pool[60];
        t.Check(world.IsSelected(victim) && world.ControlGroupIndexOf(victim) == 3, "阵亡前预热选择和编队");
        victim.TakeDamage(victim.MaxHp * 2);
        t.Check(world.ControlGroup(3).Count == 95 && world.ControlGroupIndexOf(victim) == 8,
            "取出编队只清理该编队的死亡成员");
        world.Update(1f / 60);
        t.Check(!world.IsSelected(victim) && world.ControlGroupIndexOf(victim) == 0,
            "模拟步清理已建立索引的阵亡成员");
        world.ModifySelection(live, true);
        t.Check(live.Count == 0 && !world.IsSelected(pool[109]), "直接反选只读视图安全清空");
        world.SelectMany(pool[..90]);
        t.Check(world.IsSelected(pool[4]), "清空后重建选择");
        world.ClearSelection();
        world.SelectMany(pool[70..]);
        t.Check(!world.IsSelected(pool[4]) && world.IsSelected(pool[140]), "清空后不复用旧索引");
    }
#endif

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
