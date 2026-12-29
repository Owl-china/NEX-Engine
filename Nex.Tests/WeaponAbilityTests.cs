#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    static partial void More(TestRunner t,BattleRules rules)
    {
        Bombs(t,rules);
        Strikes(t,rules);
        Radiation(t,rules);
        Parasites(t,rules);
        NavalOrders(t);
        CounterAndGuard(t);
    }

    static partial void Veterans(TestRunner t,BattleRules rules);

    private static void Bombs(TestRunner t,BattleRules rules)
    {
        var w=World(Faction.Soviet);
        var ivan=w.Spawn("ivan",0,19.5f,20,3);
        var tank=w.Spawn("gtnk",0,20,20,1,1200);
        t.Check(ivan.CanPlantBomb && w.BombCommand(ivan,tank),"伊文使用原版伊文弹头，可以炸己方单位");
        w.OrderAttack(new[]{ivan},tank);
        Advance(w,3);
        t.Check(w.TimedBombs.Count==1 && w.HasTimedBomb(tank) && tank.Hp==1200,"放置炸弹没有额外的直接命中伤害");
        ivan.SetPosition(5,5);
        tank.SetPosition(50,50);
        if(w.TimedBombs.Count!=0)
        {
            float time=w.TimedBombs[0].Detonation;
            t.Check(time>30&&time<34 && !w.OrderDetonate(tank),"伊文炸弹等待原版 450 帧，默认不可自行引爆");
            Advance(w,time-w.MatchSeconds-.1f);
            t.Check(tank.Hp==1200 && w.HasTimedBomb(tank),"附着炸弹跟随目标移动且不提前引爆");
            Advance(w,.25f);
            t.Check(!w.HasTimedBomb(tank) && Math.Abs(tank.Hp-750)<.01f,"伊文炸弹按 IvanDamage 造成 450 点中心伤害");
        }
        var site=Put(w,"power",10,20);
        ivan.SetPosition(9.9f,21);
        w.OrderAttack(new[]{ivan},site);
        Advance(w,5);
        t.Check(w.HasTimedBomb(site) && site.Hp==site.MaxHp,"建筑计时炸弹");
        var tech=w.Spawn("engineer",0,10,19.4f,3);
        t.Check(tech.CanDisarm && w.BombCommand(tech,site),"苏联工程师拆弹权限");
        w.OrderAttack(new[]{tech},site);
        Advance(w,2);
        t.Check(!w.HasTimedBomb(site) && !tech.IsDead && site.Hp==site.MaxHp,"工程师拆弹不消耗自身");
        ivan.SetPosition(49.5f,50);
        tech.SetPosition(50,49.5f);
        w.OrderAttack(new[]{ivan},tank);
        Advance(w,5);
        t.Check(w.BombCommand(tech,tank),"可对移动目标拆弹");
        w.OrderAttack(new[]{tech},tank);
        Advance(w,1);
        t.Check(!w.HasTimedBomb(tank) && !tech.IsDead,"移动目标拆弹");
        var danger=World();
        var killed=danger.Spawn("ivan",1,31,31,1);
        var near=danger.Spawn("gtnk",0,31.5f,31,1,2000);
        danger.DamageUnit(killed,killed.MaxHp);
        float after=near.Hp;
        Advance(danger,.2f);
        t.Check(after<2000&&after>=1550&&near.Hp==after,"伊文阵亡时只引爆一次携带的炸药");
    }

    private static void Strikes(TestRunner t,BattleRules rules)
    {
        var w=World(Faction.Soviet);
        var site=Put(w,"power",32,29,1);
        var boris=w.Spawn("boris",0,22,30,2);
        t.EqualFloat(12,boris.RangeAgainst(site),"鲍里斯对建筑用信标射程");
        t.EqualFloat(7,boris.RangeAgainst(w.Spawn("gi",0,4,4,2)),"鲍里斯对步兵仍用 AKM");
        w.OrderAttack(new[]{boris},site);
        int peak=0;
        bool fired=false;
        for(int i=0;i<600;i++)
        {
            w.Update(1f/30);
            peak=Math.Max(peak,w.Units.Count(u=>u.ProfileType=="bpln"));
            fired|=w.Shells.Any(s=>s.FiredWeapon=="Maverick3");
            if(site.IsDead)break;
        }
        t.Check(peak==2 && fired && site.IsDead,"鲍里斯引导两架米格使用 Maverick3 击毁建筑");
        Advance(w,30);
        t.Check(!w.Units.Any(u=>u.ProfileType=="bpln"),"空袭结束离场");
        var second=Put(w,"power",35,33,1);
        boris.SetPosition(25,33);
        w.OrderAttack(new[]{boris},second);
        Advance(w,1);
        boris.Stop();
        boris.SetPosition(3,3);
        Advance(w,10);
        t.EqualFloat(second.MaxHp,second.Hp,"引导中断不落弹");
    }

    private static void Radiation(TestRunner t,BattleRules rules)
    {
        var w=World(Faction.Soviet);
        var deso=w.Spawn("deso",0,22,22,3);
        var near=w.Spawn("cons",0,23,22,1,2000);
        var outside=w.Spawn("cons",0,40,22,1,2000);
        var immune=w.Spawn("warminer",0,22,23,1);
        deso.Deploy();
        Advance(w,4);
        t.Check(deso.IsDeployed && w.RadiationFields.Count==1 && w.RadiationAt(22,22)>0,"辐射工兵部署后建立辐射场");
        t.Check(near.Hp<near.MaxHp&&outside.Hp==outside.MaxHp,"辐射按格衰减，场外不受伤");
        t.Check(immune.Hp==immune.MaxHp&&deso.Hp==deso.MaxHp,"辐射免疫只保护有原版标志的目标");
        deso.Undeploy();
        Advance(w,40);
        t.Check(!deso.IsDeployed && w.RadiationFields.Count==0,"收起后残留辐射自然消退");
        var truck=w.Spawn("dtruck",0,40,45,3);
        w.DamageUnit(truck,truck.MaxHp);
        Advance(w,.2f);
        t.Check(w.RadiationFields.Count==1 && w.RadiationAt(40,45)>0,"自爆卡车按 Demobomb 留下辐射场");
    }

    private static void NavalOrders(TestRunner t)
    {
        foreach (string type in new[]{"sub","dlph"})
        foreach (string site in new[]{"gayard","nayard"})
        {
            var w=World();
            w.FillTerrain(12,10,30,40,TerrainType.Water);
            var dock=Put(w,site,22,22,1);
            var land=Put(w,"power",7,24,1);
            var u=w.Spawn(type,0,19.5f,24,1);
            t.Check(u.CanTargetStructure(dock) && !u.CanTargetStructure(land) &&
                w.CanTargetCell(u,20.5f,21.5f) && !w.CanTargetCell(u,10.5f,21.5f),
                type+" 分辨码头、陆地建筑和海陆落点");
            w.OrderAttackGround(new[]{u},20.5f,21.5f);
            var accepted=u.Target;
            w.OrderAttackGround(new[]{u},10.5f,21.5f);
            w.OrderAttack(new[]{u},land);
            t.Check(accepted is GroundTarget && u.Target==accepted && w.AttackFlashOf(land)==0,
                type+" 拒绝陆上攻击且不丢失已下达的海面强攻");
            w.OrderAttack(new[]{u},dock);
            t.Check(u.Target==dock && w.AttackFlashOf(dock)>0,type+" 接受攻击 "+site);
            Advance(w,4);
            t.Check(dock.Hp<dock.MaxHp && land.Hp==land.MaxHp,type+" 命中 "+site+"，陆上电厂无伤");
        }
        var coast=World();
        coast.FillTerrain(15,9,24,40,TerrainType.Water);
        var sub=coast.Spawn("sub",0,22,28,1);
        var boat=coast.Spawn("lcrf",1,18,28,1);
        coast.OrderAttack(new[]{sub},boat);
        t.Check(sub.Target==boat,"海面运输艇可被鱼雷锁定");
        boat.SetPosition(11,28);
        Advance(coast,.25f);
        t.Check(sub.Target!=boat && !sub.CanTargetUnit(boat),"运输艇上岸后解除鱼雷锁定");
        var dock2=Put(coast,"gayard",27,29,1);
        var squid=coast.Spawn("sqd",0,25,28,1);
        var aa=coast.Spawn("aegis",0,24,17,1);
        var fish=coast.Spawn("asw",0,21,17,1);
        t.Check(!squid.CanTargetStructure(dock2) && !aa.CanTargetStructure(dock2) && !fish.CanTargetStructure(dock2),
            "缠绕、防空和反潜机武器不能攻击船坞");
        t.Check(!coast.CanTargetCell(aa,21,24) && !coast.CanTargetCell(fish,21,24) &&
            !coast.CanTargetCell(squid,21,24) && coast.CanTargetCell(coast.Spawn("gtnk",0,6,9,1),21,24),
            "神盾、鱼鹰和乌贼不能强攻空水面，普通坦克保留 Ctrl 炮击");
        var swimmer=coast.Spawn("ghost",1,17,27,1);
        var dog=coast.Spawn("adog",0,10,29,1);
        t.Check(!dog.CanTargetUnit(swimmer) && sub.CanTargetUnit(swimmer),"水中海豹按水面目标判定");
        swimmer.SetPosition(11,27);
        t.Check(dog.CanTargetUnit(swimmer) && !sub.CanTargetUnit(swimmer),"上岸海豹按陆地目标判定");
    }

    private static void Parasites(TestRunner t,BattleRules rules)
    {
        var w=World();
        var drone=w.Spawn("dron",0,20,20,1);
        var tank=w.Spawn("gtnk",1,20.8f,20,1,800);
        w.OrderAttack(new[]{drone},tank);
        Advance(w,1.5f);
        t.Check(drone.IsLoaded && tank.Infested && !tank.Grappled && tank.Hp<800 && w.Infestations.Count==1,"恐怖机器人钻入载具并伤害载具");
        tank.SetPosition(30,30);
        Advance(w,4.4f);
        t.Check(drone.X>29 && tank.Hp<=700,"寄生者跟随受害者并周期攻击");
        w.DamageUnit(tank,tank.MaxHp);
        Advance(w,.2f);
        t.Check(!drone.IsLoaded && !drone.IsDead && !tank.Infested && w.Infestations.Count==0,"受害载具被毁后机器人离开");

        var sea=World();
        sea.FillTerrain(1,1,65,65,TerrainType.Water);
        var squid=sea.Spawn("sqd",1,21,20,1);
        var ship=sea.Spawn("dest",0,20,20,1);
        sea.OrderAttack(new[]{squid},ship);
        Advance(sea,1.5f);
        t.Check(ship.Grappled&&squid.IsLoaded,"巨型乌贼缠住舰船");
        var dolphin=sea.Spawn("dlph",0,16,20,1);
        sea.OrderAttack(new[]{dolphin},ship);
        Advance(sea,2.5f);
        t.Check(!ship.Grappled && !squid.IsLoaded,"海豚使用声波解除缠绕");
    }
}
#endif
