using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Nex.Core;

namespace Nex.App;

/// <summary>
/// 无头模拟：不创建窗口、不加载任何素材，直接以固定步长推进世界逻辑。
/// 用于验证战斗 AI（自动索敌、集火、低血撤退）、采矿经济与寻路是否按预期运转。
/// </summary>
internal static class SimulationReport
{
    private const int MapSize = 64;

    /// <summary>固定步长，与渲染帧率无关，保证结果可复现。</summary>
    private const float Step = 1f / 60f;

    private const float SummaryInterval = 10f;

    private sealed class Snapshot
    {
        public UnitState State;
        public float Hp;

        /// <summary>目标标识含类型前缀，避免单位与建筑各自从 0 编号时撞号。</summary>
        public string? TargetLabel;
    }

    public static string Run(float seconds)
    {
        // 无头模拟不读素材，但仍要读工程目录下的 rules\rulesmd.ini，
        // 这样改完 ini 就能用 --sim 直接验证数值变化
        Ra2Game.LoadRules(null);

        var world = new GameWorld(MapSize, MapSize);
        Scenario.Build(world);

        var report = new StringBuilder();
        report.AppendLine($"无头模拟 {seconds.ToString("F0", CultureInfo.InvariantCulture)} 秒，固定步长 1/60，"
            + $"初始单位 {world.Units.Count} 个，资金 {world.Credits}");

        var previous = new Dictionary<int, Snapshot>();
        var structures = new Dictionary<int, (string Type, int Owner, bool Constructing)>();
        var time = 0f;
        var nextSummary = SummaryInterval;

        while (time < seconds)
        {
            world.Update(Step);
            time += Step;

            LogUnitEvents(world, previous, time, report);
            LogStructureEvents(world, structures, time, report);

            if (time + 0.0001f >= nextSummary)
            {
                nextSummary += SummaryInterval;
                report.AppendLine(Summarize(world, time));
            }
        }

        report.AppendLine();
        report.AppendLine($"结束：资金 {world.Credits}，存活单位 {CountAlive(world)} 个，建筑 {world.Structures.Count} 座");

        return report.ToString();
    }

    /// <summary>建筑没有死亡动画，血量归零后直接从世界消失，这里记录被摧毁的时刻。</summary>
    private static void LogStructureEvents(GameWorld world, Dictionary<int, (string Type, int Owner, bool Constructing)> known,
        float time, StringBuilder report)
    {
        foreach (var structure in world.Structures)
        {
            var constructing = structure.IsUnderConstruction;
            known.TryGetValue(structure.Id, out var previous);

            if (previous.Type is null)
            {
                if (constructing)
                    report.AppendLine(Line(time, $"建筑 #{structure.Id} {OwnerName(structure.Owner)} {structure.Type} 开始建造"));
            }
            else if (previous.Constructing && !constructing)
            {
                report.AppendLine(Line(time, $"建筑 #{structure.Id} {OwnerName(structure.Owner)} {structure.Type} 建造完成"));
            }

            known[structure.Id] = (structure.Type, structure.Owner, constructing);
        }

        var alive = new HashSet<int>();
        foreach (var structure in world.Structures)
            alive.Add(structure.Id);

        List<int>? destroyed = null;
        foreach (var pair in known)
            if (!alive.Contains(pair.Key))
                (destroyed ??= new List<int>()).Add(pair.Key);

        if (destroyed is null)
            return;

        foreach (var id in destroyed)
        {
            var info = known[id];
            report.AppendLine(Line(time, $"建筑 #{id} {OwnerName(info.Owner)} {info.Type} 被摧毁"));
            known.Remove(id);
        }
    }

    /// <summary>逐单位比对前后状态：索敌、撤退、血量跨档、阵亡都在这里落日志。</summary>
    private static void LogUnitEvents(GameWorld world, Dictionary<int, Snapshot> previous, float time,
        StringBuilder report)
    {
        foreach (var unit in world.Units)
        {
            var previousState = previous.TryGetValue(unit.Id, out var snapshot) ? snapshot : null;
            var state = unit.State;
            var targetLabel = TargetLabel(unit.Target);

            if (previousState is null)
            {
                report.AppendLine(Line(time, $"#{unit.Id} {Owner(unit)} {unit.Type} 入场 hp={unit.Hp:F0}"
                    + $" 位于 ({unit.X:F1}, {unit.Y:F1})"));
            }
            else
            {
                if (previousState.State != state)
                    report.AppendLine(Line(time, DescribeTransition(unit, previousState.State, state, targetLabel)));

                // 同一帧可能一次跨过多道血线，只记录跨过的最低那一档，避免重复行
                var crossed = 0f;
                foreach (var threshold in new[] { 0.75f, 0.5f, 0.35f })
                {
                    if (previousState.Hp > unit.MaxHp * threshold && unit.Hp <= unit.MaxHp * threshold)
                        crossed = threshold;
                }

                if (crossed > 0f)
                {
                    report.AppendLine(Line(time, $"#{unit.Id} {Owner(unit)} {unit.Type} 血量降至 "
                        + $"{unit.Hp / unit.MaxHp * 100f:F0}%"));
                }

                if (previousState.TargetLabel != targetLabel && state == UnitState.Attacking)
                {
                    var targetType = unit.Target?.Type ?? "已消失";
                    report.AppendLine(Line(time, $"#{unit.Id} {Owner(unit)} {unit.Type} 锁定目标 "
                        + $"{targetLabel}（{targetType}）"));
                }
            }

            previous[unit.Id] = new Snapshot { State = state, Hp = unit.Hp, TargetLabel = targetLabel };
        }
    }

    private static string DescribeTransition(Unit unit, UnitState from, UnitState to, string? targetLabel)
    {
        var label = $"#{unit.Id} {Owner(unit)} {unit.Type} {StateName(from)}→{StateName(to)}";

        // 交火中离开攻击状态且血量低于阈值：就是 AI 主动脱离后撤
        if (from == UnitState.Attacking && to == UnitState.Moving && unit.Hp <= unit.MaxHp * 0.35f)
            return $"{label}（低血撤退）";

        if (to == UnitState.Attacking)
            return $"{label}（发现目标 {targetLabel}）";

        if (to == UnitState.Dying)
            return $"{label}（阵亡）";

        return label;
    }

    private static string Summarize(GameWorld world, float time)
    {
        var blueAlive = 0;
        var redAlive = 0;
        var fighting = 0;
        var retreating = 0;
        var targets = new Dictionary<string, int>();

        foreach (var unit in world.Units)
        {
            if (unit.IsDead)
                continue;

            if (unit.Owner == Scenario.PlayerOwner)
                blueAlive++;
            else
                redAlive++;

            if (unit.State == UnitState.Attacking)
            {
                fighting++;

                // 攻击中却停手后撤的单位血量一定偏低，用它统计撤退数量
                if (unit.Hp <= unit.MaxHp * 0.35f)
                    retreating++;

                var label = TargetLabel(unit.Target);
                if (label is not null)
                    targets[label] = targets.TryGetValue(label, out var count) ? count + 1 : 1;
            }
        }

        var focus = "-";
        var focusCount = 0;
        foreach (var pair in targets)
        {
            if (pair.Value > focusCount)
            {
                focus = pair.Key;
                focusCount = pair.Value;
            }
        }

        return Line(time, $"资金 {world.Credits} 蓝存活 {blueAlive} 红存活 {redAlive} "
            + $"交火 {fighting} 低血 {retreating} 集火 {focus}×{focusCount} 建筑 {world.Structures.Count}");
    }

    private static int CountAlive(GameWorld world)
    {
        var count = 0;
        foreach (var unit in world.Units)
            if (!unit.IsDead)
                count++;

        return count;
    }

    private static string Owner(Unit unit) => unit.Owner == Scenario.PlayerOwner ? "蓝" : "红";

    /// <summary>目标显示名：建筑加前缀，避免与单位编号混淆（两者各自从 0 开始编号）。</summary>
    private static string? TargetLabel(IDamageable? target)
    {
        if (target is null)
            return null;

        return target is Structure ? $"建筑#{target.Id}" : $"#{target.Id}";
    }

    private static string OwnerName(int owner) => owner == Scenario.PlayerOwner ? "蓝" : "红";

    private static string StateName(UnitState state) => state switch
    {
        UnitState.Idle => "待机",
        UnitState.Moving => "移动",
        UnitState.Attacking => "攻击",
        UnitState.Dying => "死亡中",
        UnitState.Dead => "尸体",
        UnitState.Deploying => "展开中",
        UnitState.Undeploying => "收起中",
        _ => "未知",
    };

    private static string Line(float time, string text) =>
        $"[{time.ToString("F1", CultureInfo.InvariantCulture),5}s] {text}";
}
