using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 选中单位面板的分组与排序规则。
/// 面板按兵种分成三行：陆军在最下、空军居中、海军在最上；
/// 每行最多显示固定数量，超出时按重要程度取舍，基地车与矿车这类关键单位一定保留。
/// </summary>
public static class UnitPanelLayout
{
    /// <summary>每行最多显示的单位数量，多出来的按优先级丢掉；海陆空互不挤占。</summary>
    public const int MaxUnitsPerRow = 10;

    /// <summary>兵种行数：陆军、空军、海军。</summary>
    public const int RowCount = 3;

    /// <summary>陆军所在行（面板最下一行）。</summary>
    public const int RowArmy = 0;

    /// <summary>空军所在行（中间）。</summary>
    public const int RowAir = 1;

    /// <summary>海军所在行（最上）。</summary>
    public const int RowNavy = 2;

    /// <summary>
    /// 把选中单位按兵种归行，再在每行内排序并截到 <see cref="MaxUnitsPerRow"/>。
    /// 返回数组的下标与 <see cref="RowArmy"/> / <see cref="RowAir"/> / <see cref="RowNavy"/> 对应。
    /// </summary>
    public static List<Unit>[] Group(IReadOnlyList<Unit> units)
    {
        var rows = new List<Unit>[RowCount];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = new List<Unit>();

        foreach (var unit in units)
            rows[RowOf(unit)].Add(unit);

        foreach (var row in rows)
        {
            row.Sort(CompareOrder);
            if (row.Count > MaxUnitsPerRow)
                row.RemoveRange(MaxUnitsPerRow, row.Count - MaxUnitsPerRow);
        }

        return rows;
    }

    /// <summary>单位所属的行：海军优先判定，其次是空军，其余都算陆军。</summary>
    public static int RowOf(Unit unit) => unit.IsNaval ? RowNavy : unit.IsAircraft ? RowAir : RowArmy;

    /// <summary>
    /// 排序：关键单位在前（基地车 &gt; 矿车 &gt; 工程师），同种单位按军衔从高到低，
    /// 最后用编号兜底，保证每次绘制顺序稳定。
    /// </summary>
    public static int CompareOrder(Unit a, Unit b)
    {
        var priority = Priority(b.Type).CompareTo(Priority(a.Type));
        if (priority != 0)
            return priority;

        var type = string.CompareOrdinal(a.Type, b.Type);
        if (type != 0)
            return type;

        var rank = b.Rank.CompareTo(a.Rank);
        return rank != 0 ? rank : a.Id.CompareTo(b.Id);
    }

    /// <summary>关键单位的显示优先级：基地车最高，其次矿车与工程师，普通部队为 0。</summary>
    public static int Priority(string type) => type switch
    {
        "amcv" or "smcv" => 3,
        "harv" => 2,
        "engineer" => 1,
        _ => 0,
    };
}
