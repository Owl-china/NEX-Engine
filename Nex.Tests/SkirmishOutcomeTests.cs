using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 遭遇战胜负：建筑与基地车都被拔掉的一方出局，
/// 场上剩下的散兵不会把一局已经打完的仗继续拖下去。
/// </summary>
internal static class SkirmishOutcomeTests
{
    public static void Run(TestRunner t)
    {
        OngoingWithBothBases(t);
        VictoryWhenEnemyBaseGone(t);
        DefeatWhenPlayerBaseGone(t);
        StrayUnitsDoNotBlockVictory(t);
        McvCountsAsBase(t);
        TrackingDisabledKeepsOngoing(t);
        ScenarioStartsOngoing(t);
        MatchSecondsAccumulate(t);
        UnitLossesCountedOnce(t);
        StructureLossesIgnoreSell(t);
        MatchReportMatchesBanner(t);
    }

    private static void OngoingWithBothBases(TestRunner t)
    {
        var world = new GameWorld(32, 32) { TrackOutcome = true };
        PlaceYard(world, Scenario.PlayerOwner, 2, 2);
        PlaceYard(world, Scenario.EnemyOwner, 20, 20);

        world.Update(0.05f);

        t.Equal(SkirmishOutcome.Ongoing, world.Outcome, "双方都有基地时对局继续进行");
    }

    private static void VictoryWhenEnemyBaseGone(TestRunner t)
    {
        var world = new GameWorld(32, 32) { TrackOutcome = true };
        PlaceYard(world, Scenario.PlayerOwner, 2, 2);
        var enemyYard = PlaceYard(world, Scenario.EnemyOwner, 20, 20);

        world.Update(0.05f);
        enemyYard.TakeDamage(enemyYard.MaxHp * 2f);
        world.Update(0.05f);

        t.Equal(SkirmishOutcome.Victory, world.Outcome, "敌方基地被拔掉后判定胜利");
    }

    private static void DefeatWhenPlayerBaseGone(TestRunner t)
    {
        var world = new GameWorld(32, 32) { TrackOutcome = true };
        var playerYard = PlaceYard(world, Scenario.PlayerOwner, 2, 2);
        PlaceYard(world, Scenario.EnemyOwner, 20, 20);

        world.Update(0.05f);
        playerYard.TakeDamage(playerYard.MaxHp * 2f);
        world.Update(0.05f);

        t.Equal(SkirmishOutcome.Defeat, world.Outcome, "我方基地被拔掉后判定失败");
    }

    /// <summary>布景里那架不参战的靶机不会让对局永远打不完：敌方没有基地就算赢。</summary>
    private static void StrayUnitsDoNotBlockVictory(TestRunner t)
    {
        var world = new GameWorld(32, 32) { TrackOutcome = true };
        PlaceYard(world, Scenario.PlayerOwner, 2, 2);
        var enemyYard = PlaceYard(world, Scenario.EnemyOwner, 20, 20);

        world.Spawn("cons", Scenario.EnemyOwner, 24.5f, 24.5f, 2f);
        world.Spawn("gi", Scenario.PlayerOwner, 10.5f, 10.5f, 2.4f);

        enemyYard.TakeDamage(enemyYard.MaxHp * 2f);
        world.Update(0.05f);

        t.Equal(SkirmishOutcome.Victory, world.Outcome, "敌方只剩散兵也算基地被拔掉");
    }

    /// <summary>还没展开的基地车就是玩家的基地：打掉它才算输。</summary>
    private static void McvCountsAsBase(TestRunner t)
    {
        var world = new GameWorld(32, 32) { TrackOutcome = true };
        var mcv = world.Spawn("amcv", Scenario.PlayerOwner, 6.5f, 6.5f, 2f);
        PlaceYard(world, Scenario.EnemyOwner, 20, 20);

        world.Update(0.05f);
        t.Equal(SkirmishOutcome.Ongoing, world.Outcome, "只有基地车时对局还在继续");

        mcv.TakeDamage(mcv.MaxHp * 2f);
        world.Update(0.05f);
        t.Equal(SkirmishOutcome.Defeat, world.Outcome, "基地车被打掉后判定失败");
    }

    private static void TrackingDisabledKeepsOngoing(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        PlaceYard(world, Scenario.EnemyOwner, 4, 4);

        world.Update(0.05f);

        t.Equal(SkirmishOutcome.Ongoing, world.Outcome, "没打开胜负统计时世界不做判定");
    }

    private static void ScenarioStartsOngoing(TestRunner t)
    {
        var world = new GameWorld(64, 64) { TrackOutcome = true };
        Scenario.Build(world);
        world.Update(0.05f);

        t.Equal(SkirmishOutcome.Ongoing, world.Outcome, "遭遇战布景开局双方都有基地");
    }

    private static void MatchSecondsAccumulate(TestRunner t)
    {
        var world = new GameWorld(16, 16) { TrackOutcome = true };
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(MathF.Abs(world.MatchSeconds - 1f) < 0.001f, "对局用时按帧累加");
    }

    private static void UnitLossesCountedOnce(TestRunner t)
    {
        var world = new GameWorld(16, 16) { TrackOutcome = true };
        var enemy = world.Spawn("cons", Scenario.EnemyOwner, 6.5f, 6.5f, 2f);
        var ally = world.Spawn("gi", Scenario.PlayerOwner, 8.5f, 8.5f, 2.4f);

        enemy.TakeDamage(enemy.MaxHp * 2f);
        ally.TakeDamage(ally.MaxHp * 2f);
        for (var i = 0; i < 10; i++)
            world.Update(0.05f);

        t.Equal(1, world.UnitsLost(Scenario.EnemyOwner), "敌方阵亡单位只记一次损失");
        t.Equal(1, world.UnitsLost(Scenario.PlayerOwner), "我方阵亡单位只记一次损失");
    }

    private static void StructureLossesIgnoreSell(TestRunner t)
    {
        var world = new GameWorld(32, 32) { TrackOutcome = true };
        PlaceYard(world, Scenario.PlayerOwner, 2, 2);

        var power = BuildingCatalog.PowerPlantDef;
        var plant = world.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner,
            10, 2, power.Width, power.Height, 0);
        t.Check(plant is not null, "放下电厂");
        if (plant is null)
            return;

        world.Update(0.05f);
        t.Check(world.Sell(plant), "卖掉电厂");
        world.Update(0.05f);
        t.Equal(0, world.StructuresLost(Scenario.PlayerOwner), "出售的建筑不算战损");

        var enemyYard = PlaceYard(world, Scenario.EnemyOwner, 20, 20);
        enemyYard.TakeDamage(enemyYard.MaxHp * 2f);
        world.Update(0.05f);
        t.Equal(1, world.StructuresLost(Scenario.EnemyOwner), "被击毁的建筑计入战损");
    }

    /// <summary>
    /// 战报与结算横幅共用同一份统计：胜负、用时、双方战损都对得上，
    /// 落盘的文本里也要能读到这些数字与生成时间。
    /// </summary>
    private static void MatchReportMatchesBanner(TestRunner t)
    {
        var world = new GameWorld(32, 32) { TrackOutcome = true };
        PlaceYard(world, Scenario.PlayerOwner, 2, 2);
        var enemyYard = PlaceYard(world, Scenario.EnemyOwner, 20, 20);

        world.Spawn("gi", Scenario.PlayerOwner, 8.5f, 8.5f, 2.4f);
        var enemyTank = world.Spawn("htnk", Scenario.EnemyOwner, 24.5f, 24.5f, 1.5f);

        // 先跑 4 秒，让对局用时累加起来
        for (var i = 0; i < 80; i++)
            world.Update(0.05f);

        enemyTank.TakeDamage(enemyTank.MaxHp * 2f);
        enemyYard.TakeDamage(enemyYard.MaxHp * 2f);
        world.Update(0.05f);

        var report = new BattleReport(world, "普通", "盟军");

        t.Check(report.Victory, "战报记录了胜利");
        t.Equal("任务完成", report.Title, "战报标题与结算横幅一致");
        t.Equal(4, report.Seconds, "战报用时按整秒记账");
        t.Equal("00:04", report.Duration, "战报用时格式化成分秒");
        t.Equal(1, report.EnemyUnitsLost, "战报刊出敌军战损");
        t.Equal(1, report.EnemyStructuresLost, "战报刊出敌方被拆的建筑");
        t.Equal(0, report.PlayerUnitsLost, "战报刊出我军战损");

        var text = report.ToText("2026-12-11 20:00:00");
        t.Check(text.Contains("任务完成"), "落盘战报含胜负标题");
        t.Check(text.Contains("阵营 盟军 · 难度 普通 · 用时 00:04"), "落盘战报含阵营、难度与用时");
        t.Check(text.Contains("敌军损失 1 个单位 · 1 座建筑"), "落盘战报含敌军战损");
        t.Check(text.Contains("2026-12-11 20:00:00"), "落盘战报含生成时间");
    }

    private static Structure PlaceYard(GameWorld world, int owner, int x, int y)
    {
        var definition = BuildingCatalog.ConstructionYardDef;
        return world.PlaceStructure(BuildingCatalog.ConstructionYard, owner, x, y,
                   definition.Width, definition.Height, 0)
               ?? throw new InvalidOperationException("无法放置基地主建筑");
    }
}
