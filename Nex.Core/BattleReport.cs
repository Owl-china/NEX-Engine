using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 一局遭遇战的战后统计：结算横幅与落盘的战报共用这一份数据，
/// 屏幕上看到的数字和写进文件里的永远一致。
/// </summary>
public sealed class BattleReport
{
    public BattleReport(GameWorld world, string difficultyLabel, string factionLabel, string battlefield = "")
    {
        Victory = world.Outcome == SkirmishOutcome.Victory;
        DifficultyLabel = difficultyLabel;
        FactionLabel = factionLabel;
        Seconds = Math.Max(0, (int)MathF.Round(world.MatchSeconds));

        EnemyUnitsLost = world.UnitsLost(Scenario.EnemyOwner);
        EnemyStructuresLost = world.StructuresLost(Scenario.EnemyOwner);
        PlayerUnitsLost = world.UnitsLost(Scenario.PlayerOwner);
        PlayerStructuresLost = world.StructuresLost(Scenario.PlayerOwner);
        Credits = world.Credits;
#if NEX_BETA
        var flow=world.Ledger;
        _economy=$"采矿收入 {flow.Mining} · 支出 {flow.Spending} · 剩余资金 {Credits}";
        _scenario=$"战场 {battlefield} · 初始资金 {flow.Opening} · 退款 {flow.Refunds}" +
            Environment.NewLine + GameWorld.BaseObjective + " · " + GameWorld.BaseTieRule +
            Environment.NewLine + "终局仍存  我方 "+world.RemainingBaseTargets(Scenario.PlayerOwner)+
            " · 敌方 "+world.RemainingBaseTargets(Scenario.EnemyOwner);
        _detail=!world.HasBase(Scenario.PlayerOwner) && !world.HasBase(Scenario.EnemyOwner)
            ? GameWorld.BaseTieRule : (Victory ? "敌方" : "我方") + "已失去全部有效建筑和基地车";
#else
        _economy=$"剩余资金 {Credits}";
#endif
    }

    /// <summary>玩家这一局是否打赢了。</summary>
    public bool Victory { get; }
    private readonly string _economy;
#if NEX_BETA
    private readonly string _scenario;
#endif

    /// <summary>电脑难度的显示名，由调用方传入（核心层不关心文案）。</summary>
    public string DifficultyLabel { get; }

    /// <summary>玩家阵营的显示名，同样由调用方传入。</summary>
    public string FactionLabel { get; }

    /// <summary>对局用时，按整秒记。</summary>
    public int Seconds { get; }

    public int EnemyUnitsLost { get; }
    public int EnemyStructuresLost { get; }
    public int PlayerUnitsLost { get; }
    public int PlayerStructuresLost { get; }

    /// <summary>战斗结束时玩家手里剩下的资金。</summary>
    public int Credits { get; }

    /// <summary>结算横幅的大标题。</summary>
    public string Title => Victory ? "任务完成" : "任务失败";

    /// <summary>结算横幅的副标题：一句话说明这一局是怎么结束的。</summary>
#if NEX_BETA
    public string Detail => _detail;
    private readonly string _detail;
#else
    public string Detail => Victory
        ? "敌方基地已被摧毁，战场归于平静"
        : "我方基地已被摧毁，部队失去补给";
#endif

    /// <summary>用时，格式化成 mm:ss。</summary>
    public string Duration => $"{Seconds / 60:D2}:{Seconds % 60:D2}";

    /// <summary>结算横幅逐行显示的统计，落盘战报也原样使用这几行。</summary>
    public IReadOnlyList<string> Lines => new[]
    {
        $"阵营 {FactionLabel} · 难度 {DifficultyLabel} · 用时 {Duration}",
        $"敌军损失 {EnemyUnitsLost} 个单位 · {EnemyStructuresLost} 座建筑",
        $"我军损失 {PlayerUnitsLost} 个单位 · {PlayerStructuresLost} 座建筑",
        _economy,
    };

    /// <summary>
    /// 落盘的纯文本战报。生成时间由调用方传入，同一局用同一个时间算两次得到完全相同的文本，
    /// 既方便测试比对，也避免正文里混进不确定的时间。
    /// </summary>
    public string ToText(string savedAt)
    {
        var lines = new List<string>
        {
            "NEX Engine 遭遇战战报",
            savedAt,
            string.Empty,
            Title,
            Detail,
            string.Empty,
        };

#if NEX_BETA
        lines.Add(_scenario);
#endif
        lines.AddRange(Lines);
        lines.Add(string.Empty);
        lines.Add("战报由 NEX Engine 在对局结束时自动生成");

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}
