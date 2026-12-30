#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    static partial void Extra(TestRunner t,BattleRules rules)
    {
        PowerPresentationTests.World(t,rules);
        Powers(t,rules);
        CombatFeedback(t);
        More(t,rules);
    }
    static partial void More(TestRunner t,BattleRules rules);

    private static void Powers(TestRunner t,BattleRules rules)
    {
        foreach(var (code,time,range) in new[]{
            ("gaweat",600,7f),("namisl",600,7f),("nairon",300,1.4f),("gacsph",420,1.4f),
            ("gatech",300,3.4f),("natech",300,3.4f),("naradr",240,0f),("gaairc",240,0f)})
        {
            t.EqualFloat(time,GameWorld.SuperWeaponChargeSecondsFor(code),code+" 充能秒数");
            t.EqualFloat(range,GameWorld.SuperWeaponRadiusFor(code),code+" 瞄准半径");
            var w=World();
            var b=Put(w,code,10,10);
            Advance(w,1);
            bool grid=code is not ("naradr" or "gaairc");
            t.Check((grid?b.SuperWeaponCharge==0:b.SuperWeaponCharge>0),code+" 低电力充能");
            Put(w,"nanrct",30,30);
            float start=b.SuperWeaponCharge;
            Advance(w,2);
            t.Check(Math.Abs((b.SuperWeaponCharge-start)*time-2)<.001f,code+" 实际两秒充能");
        }
        var one=World();
        var shield=Put(one,"gatech",10,10);
        var second=Put(one,"gatech",20,20);
        var station=Put(one,"nanrct",23,29);
        var farSite=Put(one,"power",34,35);
        int ironEvents=0;
        one.PowerPresented+=s=>{if(s.Beat is PowerBeat.Curtain or PowerBeat.Protected)ironEvents++;};
        shield.AdvanceSuperWeapon(1);
        Advance(one,.1f);
        t.Check(second.IsSuperWeaponReady && one.FireSuperWeapon(second,25,31),"实验室同类能力只累计一份");
        t.Check(station.IsInvulnerable && !farSite.IsInvulnerable && !one.HasPower(0),"力场护盾按位置保护并停电");
        t.Equal(0,ironEvents,"力场护盾不误播铁幕");
        t.Check(!shield.IsSuperWeaponReady&&!second.IsSuperWeaponReady && !one.FireSuperWeapon(shield,25,31),"重复建筑不可连放护盾");
        Advance(one,34);
        t.Check(!station.IsInvulnerable&&!one.HasPower(0),"护盾到期早于停电恢复");
        Advance(one,34);
        t.Check(one.HasPower(0)&&shield.SuperWeaponCharge>0&&shield.SuperWeaponCharge<.02f,"停电结束继续充能");

        var iron=World();
        Put(iron,"nanrct",3,3);
        var tower=Put(iron,"nairon",10,10);
        var tank=iron.Spawn("gtnk",0,24.5f,24.5f,1);
        var foot=iron.Spawn("gi",0,23.5f,23.5f,1);
        var foe=iron.Spawn("htnk",1,25.5f,25.5f,1);
        var outside=iron.Spawn("htnk",1,26.5f,24.5f,1);
        tower.AdvanceSuperWeapon(1);
        t.Check(iron.FireSuperWeapon(tower,24.5f,24.5f),"铁幕实际释放");
        t.Check(tank.IsInvulnerable && foe.IsInvulnerable && foot.IsDead && !outside.IsInvulnerable,
            "原版 3×3 地面范围，保护敌我载具，杀伤步兵");
        Advance(iron,49);
        t.Check(tank.IsInvulnerable,"铁幕第 49 秒仍有效");
        Advance(iron,1.2f);
        t.Check(!tank.IsInvulnerable,"铁幕 750 帧结束");

        t.Check(GameWorld.SupportCellWidth("gacsph")==3 && GameWorld.SupportCellWidth("nairon")==3,
            "超时空、铁幕的 1.4 格半径对应 3×3 方阵");
        var chrono=World();
        var machine=Put(chrono,"gacsph",10,10);
        Put(chrono,"power",4,4);
        var local=chrono.Spawn("gtnk",0,25.5f,24.5f,1);
        var hostile=chrono.Spawn("htnk",1,23.5f,24.5f,1);
        var human=chrono.Spawn("gi",0,25.5f,25.5f,1);
        var tele=chrono.Spawn("cleg",0,24.5f,23.5f,1);
        machine.AdvanceSuperWeapon(1);
        t.Check(chrono.RequiresChronoSource(machine) && chrono.FireChronoFrom(machine,24,24,41,41),"超时空两次点击");
        t.Check(local.X==42.5f && hostile.X==40.5f && human.IsDead && tele.Y==40.5f,
            "保持源区双方单位相对位置，超时空步兵免疫有机传送伤害");
        chrono.OrderMove(local,49,41);
        Advance(chrono,1.5f);
        t.Check(local.X>43,"传送后能继续移动");

        var blast=World();
        var silo=Put(blast,"namisl",20,20);
        Put(blast,"power",6,6);
        var central=blast.Spawn("gi",0,51,51,1,2000);
        var edge=blast.Spawn("gi",0,60,51,1,2000);
        var remote=blast.Spawn("gi",0,63,51,1,2000);
        silo.AdvanceSuperWeapon(1);
        t.Check(blast.FireSuperWeapon(silo,51,51),"核弹实际释放");
        Advance(blast,GameWorld.NukeTravelTime+.1f);
        t.Check(central.MaxHp-central.Hp>550&&edge.MaxHp-edge.Hp<100&&edge.Hp<edge.MaxHp&&remote.Hp==remote.MaxHp,
            "核爆对友方也按弹头半径和距离衰减");

        foreach(bool sell in new[]{false,true})
        {
            var reactor=World();
            var building=Put(reactor,"nanrct",25,25);
            var neighbor=reactor.Spawn("gi",0,30,27,1,2000);
            if(sell)reactor.Sell(building);
            else building.TakeDamage(building.MaxHp);
            Advance(reactor,.1f);
            float hurt=neighbor.MaxHp-neighbor.Hp;
            t.Check(sell?hurt==0:hurt is >175 and <230,sell?"卖核电站不爆炸":"核电站被摧毁触发半威力核爆");
        }

        var storm=World();
        var machine2=Put(storm,"gaweat",8,8);
        Put(storm,"power",3,3);
        var lab=Put(storm,"gatech",34,34,1);
        machine2.AdvanceSuperWeapon(1);
        t.Check(storm.FireSuperWeapon(machine2,35,35),"释放闪电风暴");
        Advance(storm,16);
        t.Check(storm.WeatherStrikeVersion==0&&lab.Hp==lab.MaxHp,"闪电预警 250 帧内不打击");
        Advance(storm,4);
        t.Check(storm.WeatherStrikeVersion>0&&lab.Hp<lab.MaxHp,"风暴的 IonWH 弹头有实际伤害");
        Advance(storm,12);
        t.Equal(0,storm.WeatherStorms.Count,"最后一朵云消失后风暴结束");

        var support=World();
        var air=Put(support,"gaairc",8,8);
        air.AdvanceSuperWeapon(1);
        t.Check(support.FireSuperWeapon(air,35,36)&&support.Units.Any(u=>u.Type=="pdplane"),"美军空指部派出运输机");
        Advance(support,22);
        t.Equal(8,support.Units.Count(u=>u.Type=="gi"),"美国伞兵从原版列表取得 8 人");
        t.Check(support.Units.All(u=>u.Type!="pdplane"),"伞兵运输机离场");
        var recon=World(Faction.Soviet);
        var radar=Put(recon,"naradr",9,9);
        var shared=Put(recon,"gaairc",4,4);
        t.Check(!recon.GrantsSupport(shared),"苏军扩展机场不附送美国伞兵");
        radar.AdvanceSuperWeapon(1);
        t.Check(recon.FireSuperWeapon(radar,40,35),"苏军雷达派出侦察机");
        Advance(recon,22);
        t.Check(recon.Fog.IsExplored(40,35)&&recon.Units.All(u=>u.Type!="spyp"),"侦察机沿途拍照后离场");
    }
}
#endif
