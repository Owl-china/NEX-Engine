#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    private static void CounterAndGuard(TestRunner t)
    {
        var w=World();
        var gi=w.Spawn("gi",0,20,20,1);
        gi.Deploy();
        Advance(w,2);
        t.Check(gi.IsDeployed && !gi.UsesExperience && gi.CombatRankLimit==4,"实战使用五级计数");
        var victim=w.Spawn("smcv",1,22,20,1,5000);
        w.OrderAttack([gi],victim);
        t.Check(!float.IsFinite(gi.InfantryFireTime),"只接到命令尚未实际射击");
        for(int i=0;i<100 && !float.IsFinite(gi.InfantryFireTime);i++)w.Update(1f/60);
        t.Check(float.IsFinite(gi.InfantryFireTime),"部署攻击有实际射击周期");
        victim.SetPosition(40,20);
        Advance(w,1);
        t.Check(gi.IsDeployed && gi.State==UnitState.Idle && gi.Target==null && !gi.IsChasing &&
            !float.IsFinite(gi.InfantryFireTime),"部署中途丢失目标回到沙包待命");
        var next=w.Spawn("smcv",1,22,21,1,5000);
        Advance(w,2);
        t.Check(gi.Target==next && next.Hp<next.MaxHp,"放弃旧目标后重新开火");
        next.SetPosition(45,20);
        Advance(w,1);
        t.Check(gi.State==UnitState.Idle && gi.Target==null,"自动警戒也会脱战");
        var foot=w.Spawn("gi",0,12,20,1);
        w.OrderAttack([foot],victim);
        Advance(w,.3f);
        t.Check(foot.IsChasing && foot.Target==victim && !float.IsFinite(foot.InfantryFireTime),"手动追击不播放原地射击");
        var ladder=World();
        var soldier=ladder.Spawn("gi",0,8,8,1);
        soldier.GrantVeterancy();
        t.Check(soldier.Kills==0 && soldier.RankCounter==3 && soldier.NextRankCount==8,"授衔补计数但不伪造击杀");
        var tank=ladder.Spawn("gtnk",0,15,15,1);
        var enemy=ladder.Spawn("smcv",1,17,15,1);
        enemy.TakeDamage(enemy.Hp-1);
        ladder.OrderAttack([tank],enemy);
        Advance(ladder,3);
        t.Check(enemy.IsDead && tank.RankCounter==1 && tank.Kills==1,"实弹击毁计一次，与造价无关");
        for(int n=2;n<=26;n++)
        {
            tank.RegisterKill();
            t.Equal(n>=25?4:n>=15?3:n>=8?2:n>=3?1:0,tank.Rank,"实战累计 "+n+" 杀");
        }
        t.Check(tank.RankName=="英雄" && tank.Kills==26 && tank.NextRankCount==0 &&
            tank.WeaponName=="105mmE","最高级继续计数并保留精英武器");
        var dog=ladder.Spawn("adog",0,6,5,1);
        dog.RegisterKill();
        t.Check(!dog.CanPromote && dog.Kills==0,"无晋升资格不计数");
    }

    static partial void Veterans(TestRunner t,BattleRules rules)
    {
        var w=World();
        var tank=w.Spawn("gtnk",0,14,14,3);
        float baseHit=tank.AttackDamage,baseSpeed=tank.Speed,reload=tank.AttackCooldown;
        var head=WarheadRules.Get("AP");
        float initial=tank.DamageMultiplierFor(head);
        t.Check(tank.UsesExperience && tank.CanPromote && tank.CombatRankLimit==2,"原版实战采用造价经验，上限精英");
        for(int i=0;i<3;i++)tank.Credit(700,700,rules);
        t.Check(tank.Rank==0 && tank.Experience==MathF.BitDecrement(1),"三次同价击毁按原版逐次截断，经验恰低于 1");
        tank.Credit(700,700,rules);
        t.Equal(1,tank.Rank,"第四次同价击毁达到老兵");
        t.EqualFloat(baseHit*1.1f,tank.AttackDamage,"FIREPOWER 取全局 1.1");
        t.EqualFloat(baseSpeed*1.2f,tank.Speed,"FASTER 取全局 1.2");
        t.EqualFloat(initial/1.5f,tank.DamageMultiplierFor(head),"STRONGER 取全局 1.5");
        t.EqualFloat(9,tank.PromotedSight(9),"VeteranSight=0 保持正常视野");
        t.EqualFloat(reload,tank.AttackCooldown,"灰熊老兵无 ROF");
        tank.Credit(15000,700,rules);
        t.Check(tank.Rank==2 && tank.Experience==2 && tank.WeaponName=="105mmE","实战经验封顶后使用精英武器");
        t.EqualFloat(baseSpeed*1.2f,tank.Speed,"精英继承老兵速度，重叠能力不重复相乘");
        t.EqualFloat(WeaponRules.Get("105mmE")!.Cooldown!.Value*.6f,tank.AttackCooldown,"精英 ROF 按精英武器重新计算");
        var gi=w.Spawn("gi",0,30,30,1);
        gi.GrantVeterancy();
        t.Check(gi.Rank==1 && gi.Kills==0 && gi.Experience==1,"授予老兵不伪造击杀");
        gi.Deploy();
        Advance(w,2);
        gi.Credit(600,200,rules);
        t.Check(gi.IsDeployed && gi.WeaponName=="ParaE" && gi.Rank==2,"已部署步兵晋升应用 EliteSecondary");
        var dog=w.Spawn("adog",0,34,33,2);
        dog.Credit(8000,200,rules);
        t.Check(!dog.CanPromote && dog.Experience==0 && dog.Kills==0,"警犬 Trainable=no");
        var jets=w.Spawn("beag",0,44,40,9);
        jets.Credit(8000,1200,rules);
        t.Check(jets.Elite && Math.Abs(jets.AttackDamage-WeaponRules.Get("Maverick2E")!.Damage!.Value*1.1f)<.01f,"黑鹰精英实际挂载使用晋升伤害");

        var heal=World();
        var apoc=heal.Spawn("mtnk",0,12,12,2);
        var veteran=heal.Spawn("gtnk",0,16,12,2);
        var rookie=heal.Spawn("gtnk",0,16,16,2);
        var tanya=heal.Spawn("tany",0,13,14,2);
        veteran.Credit(9000,700,rules);
        foreach(var u in new[]{apoc,veteran,rookie,tanya})u.TakeDamage(10);
        for(int i=0;i<13;i++) heal.Update(1f/15);
        t.EqualFloat(apoc.MaxHp-10,apoc.Hp,"自愈在全局第 14 帧之前不触发");
        heal.Update(1f/15);
        t.Check(apoc.Hp==apoc.MaxHp-9 && veteran.Hp==veteran.MaxHp-9 && tanya.Hp==tanya.MaxHp-9,"原生和精英自愈同步，高于半血也生效");
        t.EqualFloat(rookie.MaxHp-10,rookie.Hp,"无自愈标志的新兵不回复");
        Advance(heal,12);
        t.Check(apoc.Hp==apoc.MaxHp && veteran.Hp==veteran.MaxHp && tanya.Hp==tanya.MaxHp,"天启、谭雅及精英均可回复至满耐久");

        var real=World();
        var killer=real.Spawn("gtnk",0,20,20,2);
        var site=Put(real,"power",23,19,1);
        site.TakeDamage(site.MaxHp-1);
        real.OrderAttack(new[]{killer},site);
        Advance(real,2);
        t.Check(site.IsDead && killer.Kills==1 && killer.Experience>.38f && killer.Experience<.39f,"实弹击毁敌方建筑获得造价经验");
        var enemy=real.Spawn("gtnk",1,23,20,2);
        enemy.GrantVeterancy();
        enemy.TakeDamage(enemy.Hp-1);
        real.OrderAttack(new[]{killer},enemy);
        Advance(real,5);
        t.Check(enemy.IsDead && killer.Rank==1 && killer.Kills==2,"击毁老兵目标获得双倍造价经验");
        var ally=real.Spawn("gtnk",0,23,20,2);
        ally.TakeDamage(ally.Hp-1);
        float xp=killer.Experience;
        real.OrderAttack(new[]{killer},ally);
        Advance(real,5);
        t.Check(ally.IsDead && killer.Kills==2 && killer.Experience==xp,"强攻友军不奖励战功");
    }
}
#endif
