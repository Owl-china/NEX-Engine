using Nex.App;

namespace Nex.Tests;

/// <summary>征服模式逻辑：六边形地图、移动、占领、战斗与招募。</summary>
internal static class ConquestTests
{
    public static void Run(TestRunner t)
    {
        var game = new ConquestGame();

        t.Equal(14, ConquestGame.Columns, "征服地图列数");
        t.Equal(10, ConquestGame.Rows, "征服地图行数");

        t.Check(game.Cell(0, 4).IsCity, "玩家指挥部是城市");
        t.Equal(ConquestSide.Player, game.Cell(0, 4).CityOwner, "玩家指挥部归属");
        t.Equal(ConquestSide.Enemy, game.Cell(11, 4).CityOwner, "敌方指挥部归属");
        t.Equal(3, game.CityCount(ConquestSide.Player), "玩家初始城市数");
        t.Equal(3, game.CityCount(ConquestSide.Enemy), "敌方初始城市数");
        t.Equal(4, game.UnitCount(ConquestSide.Player), "玩家初始部队数");
        t.Equal(4, game.UnitCount(ConquestSide.Enemy), "敌方初始部队数");

        t.Equal(1, ConquestGame.Distance(0, 4, 1, 4), "相邻格距离为 1");
        t.Equal(0, ConquestGame.Distance(6, 2, 6, 2), "同格距离为 0");

        var neighborCount = 0;
        foreach (var _ in game.Neighbors(5, 4))
            neighborCount++;
        t.Equal(6, neighborCount, "内部格有 6 个邻居");

        var infantry = game.Units[0];
        t.Equal(ConquestUnitKind.Infantry, infantry.Kind, "第一个单位是步兵");

        var reach = game.Reachable(infantry);
        t.Check(reach.ContainsKey((0, 4)), "步兵可以走到相邻城市");
        t.Check(!reach.ContainsKey((0, 1)), "山地不可进入");

        // 贴近海洋的步兵不能走进海里；贴近山脚的步兵也上不了山
        var coastWalker = game.SpawnUnit(ConquestSide.Player, ConquestUnitKind.Infantry, 8, 7);
        t.Check(!game.Reachable(coastWalker).ContainsKey((9, 7)), "海洋不可进入");

        var hillWalker = game.SpawnUnit(ConquestSide.Player, ConquestUnitKind.Infantry, 1, 1);
        t.Check(!game.Reachable(hillWalker).ContainsKey((1, 0)), "山脚不能登上山脉");

        // 中立城市：移动上去直接易主
        var capturer = game.SpawnUnit(ConquestSide.Player, ConquestUnitKind.Infantry, 4, 3);
        t.Check(game.MoveUnit(capturer, 5, 3), "步兵进入中立城市");
        t.Equal(ConquestSide.Player, game.Cell(5, 3).CityOwner, "中立城市被占领");
        t.Equal(4, game.CityCount(ConquestSide.Player), "占领后玩家城市数增加");
        t.Check(capturer.Moved, "移动后单位行动结束");

        // 战斗：相邻坦克打步兵，步兵会反击
        var attacker = game.SpawnUnit(ConquestSide.Player, ConquestUnitKind.Tank, 4, 4);
        var defender = game.SpawnUnit(ConquestSide.Enemy, ConquestUnitKind.Infantry, 4, 3);
        var defenderHp = defender.Hp;
        var attackerHp = attacker.Hp;

        t.Check(game.CanAttack(attacker, defender), "相邻敌人可以攻击");
        t.Check(game.AttackUnit(attacker, defender), "攻击指令生效");
        t.Check(defender.Hp < defenderHp, "守方受到伤害");
        t.Check(attacker.Hp < attackerHp, "守方存活时反击");
        t.Check(attacker.Moved && attacker.Attacked, "攻击后不能再行动");

        // 招募：扣钱并在空闲城市生成新单位
        var unitCount = game.UnitCount(ConquestSide.Player);
        var money = game.PlayerMoney;
        t.Check(game.TryRecruit(ConquestUnitKind.Infantry), "资金足够时招募成功");
        t.Equal(unitCount + 1, game.UnitCount(ConquestSide.Player), "招募后部队数增加");
        t.Equal(money - ConquestGame.RecruitCost(ConquestUnitKind.Infantry), game.PlayerMoney,
            "招募扣除对应资金");

        // AI 至少能执行一步，并且整个敌方回合能在有限步内走完
        game.BeginEnemyTurn();
        t.Check(game.AiStep(), "敌方 AI 能执行行动");

        var aiSteps = 0;
        while (game.AiStep() && aiSteps < 500)
            aiSteps++;

        t.Check(aiSteps < 500, "敌方回合能在有限步内结束");
        game.BeginPlayerTurn();
        t.Equal(2, game.TurnNumber, "敌方回合结束后进入第 2 回合");
    }
}
