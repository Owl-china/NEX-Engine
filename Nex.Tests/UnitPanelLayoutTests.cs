using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 选中单位面板的分组与排序：海陆空分三行、每行最多十个、
/// 关键单位（基地车 / 矿车 / 工程师）优先保留，同种单位按军衔排序。
/// </summary>
internal static class UnitPanelLayoutTests
{
    public static void Run(TestRunner t)
    {
        SplitsIntoArmyAirNavyRows(t);
        KeepsKeyUnitsWhenOverLimit(t);
        KeepsNavyRowWhenArmyRowIsFull(t);
        SameTypeSortedByRank(t);
    }

    /// <summary>陆军、空军、海军分别落到固定的三行；只选一种兵种时其它两行为空。</summary>
    private static void SplitsIntoArmyAirNavyRows(TestRunner t)
    {
        var world = new GameWorld(20, 20);

        var tank = world.Spawn("gtnk", 0, 2.5f, 2.5f, 3f);

        var plane = world.Spawn("gtnk", 0, 4.5f, 4.5f, 3f);
        plane.ConfigureAircraft(300f, 4, 0);

        var boat = world.Spawn("gtnk", 0, 6.5f, 6.5f, 3f);
        boat.ConfigureTransport(true, 0);

        var rows = UnitPanelLayout.Group(new List<Unit> { tank, plane, boat });

        t.Equal(UnitPanelLayout.RowCount, rows.Length, "面板固定三行");
        t.Check(rows[UnitPanelLayout.RowArmy].Contains(tank), "坦克归到陆军行");
        t.Check(rows[UnitPanelLayout.RowAir].Contains(plane), "飞机归到空军行");
        t.Check(rows[UnitPanelLayout.RowNavy].Contains(boat), "船只归到海军行");

        var onlyArmy = UnitPanelLayout.Group(new List<Unit> { tank });
        t.Check(onlyArmy[UnitPanelLayout.RowAir].Count == 0
            && onlyArmy[UnitPanelLayout.RowNavy].Count == 0, "只选陆军时其它两行为空");
    }

    /// <summary>某一行超过十个时只保留十个，基地车、矿车与工程师优先留下。</summary>
    private static void KeepsKeyUnitsWhenOverLimit(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var units = new List<Unit>();

        for (var i = 0; i < 8; i++)
            units.Add(world.Spawn("gtnk", 0, 2.5f + i, 2.5f, 3f));

        var mcv = world.Spawn("amcv", 0, 14.5f, 14.5f, 2f);
        var harv = world.Spawn("harv", 0, 16.5f, 14.5f, 2f);
        var engineer = world.Spawn("engineer", 0, 18.5f, 14.5f, 2f);
        units.Add(mcv);
        units.Add(harv);
        units.Add(engineer);

        var rows = UnitPanelLayout.Group(units);
        var shown = 0;
        foreach (var row in rows)
            shown += row.Count;

        t.Equal(UnitPanelLayout.MaxUnitsPerRow, shown, "陆军行超过上限时只显示十个");
        t.Check(rows[UnitPanelLayout.RowArmy].Contains(mcv), "基地车一定保留");
        t.Check(rows[UnitPanelLayout.RowArmy].Contains(harv), "矿车一定保留");
        t.Check(rows[UnitPanelLayout.RowArmy].Contains(engineer), "工程师一定保留");
    }

    /// <summary>每一行各自计数：陆军行满十个不会挤掉海军行的单位。</summary>
    private static void KeepsNavyRowWhenArmyRowIsFull(TestRunner t)
    {
        var world = new GameWorld(30, 30);
        var units = new List<Unit>();

        for (var i = 0; i < 11; i++)
            units.Add(world.Spawn("gtnk", 0, 2.5f + i, 2.5f, 3f));

        var boat = world.Spawn("gtnk", 0, 16.5f, 16.5f, 2f);
        boat.ConfigureTransport(true, 0);
        units.Add(boat);

        var rows = UnitPanelLayout.Group(units);

        t.Equal(UnitPanelLayout.MaxUnitsPerRow, rows[UnitPanelLayout.RowArmy].Count, "陆军行只保留十个");
        t.Equal(1, rows[UnitPanelLayout.RowNavy].Count, "海军行不受陆军行数量影响");
        t.Check(rows[UnitPanelLayout.RowNavy].Contains(boat), "海军单位单独占一行");
    }

    /// <summary>同种单位按军衔从高到低排，老兵排在前面。</summary>
    private static void SameTypeSortedByRank(TestRunner t)
    {
        var world = new GameWorld(20, 20);

        var rookie = world.Spawn("gtnk", 0, 2.5f, 2.5f, 3f);
        var veteran = world.Spawn("gtnk", 0, 4.5f, 2.5f, 3f);
        for (var i = 0; i < 3; i++)
            veteran.RegisterKill();

        t.Equal(1, veteran.Rank, "三次击杀后升为老兵");

        var rows = UnitPanelLayout.Group(new List<Unit> { rookie, veteran });
        t.Check(ReferenceEquals(rows[UnitPanelLayout.RowArmy][0], veteran), "同种单位按军衔从高到低");
    }
}
