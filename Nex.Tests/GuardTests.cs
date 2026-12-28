#if NEX_BETA
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    private static void GuardOrders(TestRunner t,BattleRules rules)
    {
        var fixtures=World();
        foreach(var entry in OriginalUnits.Active!.Entries.Where(a=>!a.Variant && a.Family=="VehicleTypes"))
        {
            bool expected=rules.Actor(entry.Type).Has("OpportunityFire");
            t.Check(UnitRules.Get(entry.Type)?.FireOnMove==expected,entry.Id+" 移动开火表");
        }
        foreach(var type in new[]{"dest","aegis","gtnk","htnk","mtnk","ttnk","htk","hyd","fv","robo"})
        {
            var w=World();
            if(UnitRules.Get(type)!.Naval)w.FillTerrain(0,0,72,72,TerrainType.Water);
            if(type=="robo"){Put(w,"power",2,2);Put(w,"garobo",6,2);}
            var gun=w.Spawn(type,0,10.5f,10.5f,1);
            var target=w.Spawn(type=="aegis"?"jumpjet":"smcv",1,14.5f,13.5f,1,5000);
            w.OrderMove(gun,47.5f,10.5f);
            bool fired=false;
            for(int i=0;i<62;i++)
            {
                w.Update(1f/30);
                if(w.Shells.Any(s=>s.Shooter==gun && s.Target==target))fired=true;
            }
            var on=rules.Actor(gun.ProfileType).Has("OpportunityFire");
            t.Check(gun.FireOnMove==on && fired==on && gun.State==UnitState.Moving && !gun.IsChasing,
                type+" 行进索敌不改路线，要求 "+on+" 实际 "+fired+" 状态 "+gun.State);
        }
        var mirage=fixtures.Spawn("mirage",0,8,8,1);
        var dummy=fixtures.Spawn("smcv",1,11,8,1,5000);
        Advance(fixtures,.4f);
        t.Check(mirage.Target==dummy,"幻影警戒发现射程内敌军");
        dummy.SetPosition(27,8);
        Advance(fixtures,.35f);
        t.Check(mirage.State==UnitState.Idle && !mirage.IsChasing,"幻影 CanApproachTarget=no 被动警戒不追击");
        fixtures.OrderAttack(new[]{mirage},dummy);
        Advance(fixtures,.5f);
        t.Check(mirage.Target==dummy && mirage.IsChasing,"手动攻击仍可让幻影追击");
        var hit=World();
        var tank=hit.Spawn("gtnk",0,10,10,1);
        var enemy=hit.Spawn("htnk",1,14,10,1);
        var next=hit.Spawn("htnk",1,14,13,1);
        hit.DamageUnit(tank,1,enemy);
        t.Check(tank.Target==enemy,"警戒时收到伤害立即锁定可反击的敌人");
        hit.DamageUnit(tank,1,next);
        t.Check(tank.Target==enemy,"再受伤不抢当前目标");
        var bomb=hit.Spawn("terror",0,13,11,1);
        hit.DamageUnit(bomb,1,enemy);
        t.Check(bomb.Target==null,"CanRetaliate=no 的恐怖分子不自动冲锋");
        var infantry=hit.Spawn("gi",1,13,8,1);
        var destroyer=hit.Spawn("tnkd",0,12,9,1);
        var seal=hit.Spawn("ghost",0,15,10,1);
        t.Check(destroyer.EffectiveAgainst(infantry) && !seal.EffectiveAgainst(enemy) &&
            seal.EffectiveAgainst(enemy,true),"原版 2% 与 1% 边界使用双精度表和单精度阈值");
    }

    private static void GuardChanges(TestRunner t)
    {
        var lab=World();
        var gun=lab.Spawn("gtnk",0,10,10,1);
        var vehicle=lab.Spawn("smcv",1,12,10,1);
        lab.DamageUnit(gun,1,vehicle);
        t.Check(!gun.FireOnMove && gun.Target==null,"本地关闭灰熊机会射击与反击");
        var ship=lab.Spawn("aegis",0,40,42,1);
        t.Check(!ship.FireOnMove,"关闭无炮塔舰船机会射击");
        t.Check(!lab.Spawn("tnkd",0,16,19,1).EffectiveAgainst(lab.Spawn("gi",1,18,19,1)),
            "警戒护甲倍率提高到 0.1 后排除 2% 目标");
    }
}
#endif
