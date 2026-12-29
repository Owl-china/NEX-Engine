#if NEX_BETA
using System;
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class FrontierOpponentTests
{
    internal static void Run(TestRunner t)
    {
        if(BattleRules.Active==null)Ra2Game.LoadRules(null);
        const int player=Scenario.PlayerOwner, enemy=Scenario.EnemyOwner;
        static GameWorld Prepare(Faction side,FrontierRules rules)
        {
            var world=new GameWorld(FrontierMap.Width,FrontierMap.Width);
            FrontierMap.Deploy(world,side,rules);
            FrontierOpponent.Spawn(world,rules);
            return world;
        }

        var options=new FrontierRules {Credits=12000,Opponent=0,ShortGame=true};
        var solo=Prepare(Faction.Allied,options);
        t.Check(solo.EnemyAi==null && !solo.HasBase(enemy) && !solo.TrackOutcome,
            "关闭电脑时不创建敌方基地，不启用胜负判定");

        foreach(var side in new[]{Faction.Allied,Faction.Soviet})
        {
            var mirror=options with {Opponent=3,OpponentSide=side==Faction.Allied?1:2,
                OpponentCredits=45678,OpponentDistance=19};
            var w=Prepare(side,mirror);
            FrontierOpponent.Spawn(w,mirror);
            var yard=w.Structures.Single(s=>s.Owner==enemy);
            var expected=side==Faction.Allied?BuildingCatalog.ConstructionYard:BuildingCatalog.SovietConstructionYard;
            t.Check(w.EnemyAi is {Difficulty:AiDifficulty.Hard} ai && ai.Faction==side && ai.Owner==enemy &&
                w.HasBase(player) && w.TrackOutcome && yard.Type==expected && w.Credits==12000 &&
                w.CreditsFor(enemy)==45678,"同阵营使用独立的基地、资金和困难电脑 "+side);
            t.Check(w.ProductionProfile(player,"harv") is {} miner &&
                w.ProductionProfile(enemy,"harv")?.Type==miner.Type,
                "镜像电脑按所选阵营解析共享矿车入口 "+side);
            t.Check(Math.Abs(yard.X-FrontierMap.Center)==19 && Math.Abs(yard.Y-FrontierMap.Center)==19 &&
                !FrontierMap.AtBase(yard.X,yard.Y) && !FrontierMap.Downtown(yard.X,yard.Y) &&
                w.OreAt(yard.X-5,yard.Y+1)>0,"电脑使用目标距离和独立矿区 "+side);
        }

        var empty=Prepare(Faction.Soviet,options with
            {Opponent=4,OpponentSide=0,OpponentCredits=-1,Base=false});
        t.Check(empty.EnemyAi is {Faction:Faction.Allied,Difficulty:AiDifficulty.Nightmare} &&
            empty.CreditsFor(enemy)==empty.Credits && !empty.TrackOutcome,
            "自动选择对家并跟随玩家资金，无玩家基地时保持沙盘");
        var poor=Prepare(Faction.Allied,options with
            {Opponent=1,OpponentSide=0,OpponentCredits=0,ShortGame=false});
        t.Check(poor.EnemyAi is {Faction:Faction.Soviet,Difficulty:AiDifficulty.Easy} &&
            poor.CreditsFor(enemy)==0 && !poor.TrackOutcome,"可独立设置零资金并关闭胜负判定");
    }
}
#endif
