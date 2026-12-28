#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    private static void MissileInterception(TestRunner t,bool custom)
    {
        var w=World(Faction.Soviet);
        var v3=w.Spawn("v3",0,8,12,1);
        var target=w.Spawn("amcv",1,24,12,1,5000);
        w.OrderAttack(new[]{v3},target);
        Unit? body=null;
        for(int i=0;i<120 && body==null;i++)
        {
            w.Update(1f/30);
            body=w.Units.SingleOrDefault(u=>u.IsMissileBody);
        }
        t.Check(body!=null && body.Type=="v3rocket" && body.ArmorTier==11 && body.Hp==(custom?125:50) &&
            body.IsSpawned && body.IsAirTarget && !body.Selectable,"导弹视作子体，生命、特殊护甲、空中属性与不可选生效");
        if(body==null)return;
        var shell=w.Shells.Single(x=>x.MissileBody==body);
        t.EqualFloat(16/UnitRules.Get("v3rocket")!.Speed,shell.TravelTime,"导弹飞行时间由弹体速度换算");
        Advance(w,.4f);
        t.Check(shell.X==body.X && shell.Y==body.Y && body.Altitude==shell.Altitude && body.Altitude>0,
            "可命中位置逐帧跟随实际飞行弹道");
        w.DamageUnit(body,40,target);
        t.Check(!body.IsDead && body.Hp==body.MaxHp-40,"一次 40 伤害不能拦截整枚导弹");
        w.DamageUnit(body,35,target);
        if(custom)
        {
            t.Check(!body.IsDead && body.Hp==50,"提高子弹体生命后第二次伤害也不足以拦截");
            return;
        }
        Advance(w,3);
        t.Check(body.IsDead && !w.Units.Contains(body) && !w.Shells.Contains(shell) && target.Hp==target.MaxHp && w.UnitsLost(0)==0,
            "击落导弹不产生对地伤害，不留下目标，不计为部队阵亡");
        var defense=World();
        Put(defense,"power",27,20,1);
        var pad=Put(defense,"nasam",18,14,1);
        var launcher=defense.Spawn("v3",0,8,12,1);
        var goal=defense.Spawn("amcv",1,24,12,1,5000);
        defense.OrderAttack(new[]{launcher},goal);
        bool engaged=false;
        for(int i=0;i<180;i++)
        {
            defense.Update(1f/30);
            if(defense.Shells.Any(s=>s.FiredWeapon=="RedEye2" && s.Target is Unit {IsMissileBody:true}))engaged=true;
        }
        t.Check(engaged && goal.Hp==goal.MaxHp && !defense.Units.Any(u=>u.IsMissileBody),
            "通电爱国者使用自身武器自动拦截 V3 并保护地面目标");
        t.Check(pad.Hp==pad.MaxHp,"空中命中不波及地面");
    }
}
#endif
