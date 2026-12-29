#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.App;

// 普通设置页与 NEX Studio 共用基地选址和经济部署。调试台自带策略快照，独立于菜单偏好。
internal static class FrontierOpponent
{
    internal static Faction Opposite(Faction side)=>side==Faction.Allied?Faction.Soviet:Faction.Allied;

    internal static void Spawn(GameWorld world,FrontierRules rules)
    {
        if(rules.Opponent==0 || world.EnemyAi!=null)return;
        var enemy=rules.OpponentSide switch
        {
            1=>Faction.Allied,
            2=>Faction.Soviet,
            _=>Opposite(world.PlayerFaction)
        };
        int credits=rules.OpponentCredits<0?rules.Credits:rules.OpponentCredits;
        Spawn(world,enemy,(AiDifficulty)(rules.Opponent-1),rules.OpponentDistance,credits);
        world.TrackOutcome=rules.ShortGame && rules.Base && world.HasBase(Scenario.PlayerOwner);
    }

    internal static void Spawn(GameWorld world,Faction enemy,AiDifficulty difficulty,int distance,
        int credits,string? policyText=null)
    {
        const int owner=Scenario.EnemyOwner;
        var yard=enemy==Faction.Soviet?BuildingCatalog.SovietConstructionYard:BuildingCatalog.ConstructionYard;
        var building=BuildingCatalog.Get(yard);
        int c=FrontierMap.Center;
        // Nearest usable flat site on the temperate side. Avoid the player's production area.
        var candidates=(from sign in new[]{1,-1}
                        from dx in Enumerable.Range(10,22) from dy in Enumerable.Range(10,22)
                        let x=c+sign*dx let y=c+sign*dy
                        where !FrontierMap.AtBase(x,y) && !FrontierMap.Downtown(x,y)
                        orderby Math.Abs(dx-distance)+Math.Abs(dy-distance)
                        select (x,y)).ToArray();
        for(int margin=2;margin>=0;--margin)
        foreach(var (x,y) in candidates)
        {
            if(!world.CanPlace(x-margin,y-margin,building.Width+margin*2,building.Height+margin*2))continue;
            if(world.PlaceStructure(yard,owner,x,y,building.Width,building.Height,0)==null)continue;
            world.AddCredits(owner,credits-world.CreditsFor(owner),GameWorld.LedgerEntry.Opening);
            world.AddOreField(x-5,y+1,2,80);
            world.EnemyAi=new SkirmishAi(world,owner,enemy,difficulty,policyText);
            return;
        }
        throw new InvalidOperationException("五境前哨没有可用的测试电脑基地位置。");
    }
}
#endif
