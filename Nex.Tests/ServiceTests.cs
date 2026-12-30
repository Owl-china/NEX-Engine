#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    private static void Services(TestRunner t,BattleRules rules)
    {
        var w=World();
        var bay=Put(w,"gadept",15,15);
        Put(w,"power",3,3);
        var a=w.Spawn("gtnk",0,14.5f,16,2);
        var b=w.Spawn("gtnk",0,16,14.5f,2);
        a.TakeDamage(16);
        b.TakeDamage(80);
        int cash=w.Credits;
        Advance(w,1.5f);
        t.Check(a.Hp==284&&b.Hp==220&&w.Credits==cash,"维修厂不再免费治疗附近车辆");
        t.Check(w.OrderService(a,bay)&&w.OrderService(b,bay),"两辆受损坦克可依次申请维修");
        Advance(w,.8f);
        t.Check(a.Hp==284&&b.Hp==220,"维修厂未到第一个 URepairRate 时段不加血");
        Advance(w,.3f);
        t.Check(a.Hp==292&&b.Hp==220&&w.Credits==cash-2,"一席维修第一辆，维修八点扣两元");
        Advance(w,2.1f);
        t.Check(a.Hp==300&&b.Hp==228&&w.Credits==cash-6,"修满自动空出泊位让第二辆进入");
        w.OrderMove(b,6,7);
        Advance(w,2);
        t.EqualFloat(228,b.Hp,"主动离开取消维修");
        w.AddCredits(0,-w.Credits);
        a.TakeDamage(40);
        w.OrderService(a,bay);
        Advance(w,1.3f);
        t.Check(a.Hp==260 && w.Credits==0,"余额不足不免费修车或透支");
        w.AddCredits(0,20);
        Advance(w,1.1f);
        t.Check(a.Hp==268 && w.Credits==18,"资金恢复后继续");
        var landed=w.Spawn("gi",0,17,14,2);
        landed.TakeDamage(30);
        t.Check(!w.OrderService(landed,bay),"车辆维修厂不修步兵");
        var sea=World();
        sea.FillTerrain(30,30,30,30,TerrainType.Water);
        var port=Put(sea,"gayard",34,34);
        var boat=sea.Spawn("dest",0,33.5f,35.5f,1);
        boat.TakeDamage(65);
        t.Check(!sea.CanService(boat,bay) && !w.CanService(b,port) && sea.OrderService(boat,port),
            "船坞只接收己方舰艇，陆地维修厂只接收陆地车辆");
        Advance(sea,1.1f);
        t.EqualFloat(boat.MaxHp-57,boat.Hp,"造船厂按原版步进修船");
        var patch=World();
        var medic=patch.Spawn("fv",0,34,34,1);
        var engineer=patch.Spawn("engineer",0,35,34,2);
        engineer.EnterTransport(medic);
        medic.Cargo.Add(engineer);
        medic.RefreshIfvMode();
        var first=patch.Spawn("gtnk",0,34,35,1);
        var next=patch.Spawn("gtnk",0,34,33,1);
        first.TakeDamage(160);
        next.TakeDamage(160);
        patch.OrderAttack(new[]{medic},first);
        Advance(patch,4.9f);
        t.Check(first.Hp==190&&next.Hp==140,"维修车首次回复 50 点，只修指定目标");
        Advance(patch,.8f);
        t.Check(first.Hp==240&&next.Hp==140,"RepairBullet 间隔 80 帧，无额外光环叠加");

        var unit=World();
        var guard=unit.Spawn("gtnk",0,20,20,1);
        var outOfRange=unit.Spawn("smcv",1,28,20,1);
        Advance(unit,1);
        t.Check(guard.Target==null,"未设 GuardRange 时不从九格外自动追击");
        outOfRange.SetPosition(24,20);
        Advance(unit,.6f);
        t.Check(guard.Target==outOfRange,"进入武器射程后自动索敌");
        var missiles=World();
        var launcher=missiles.Spawn("v3",0,10,10,1);
        var enemy=missiles.Spawn("smcv",1,24,10,1);
        Advance(missiles,1);
        t.Check(launcher.Target==null && launcher.ScanRange(enemy,1)==9,"V3 警戒 9 格");
        missiles.OrderAttack(new[]{launcher},enemy);
        Advance(missiles,.5f);
        t.Check(launcher.Target==enemy&&launcher.RangeAgainst(enemy)==18,"手动命令保持 18 格射程");
        t.EqualFloat(53f/15,GameWorld.WarpSeconds(rules,10),"十格瞬移按 2560/48 取 53 帧");
        t.EqualFloat(16f/15,GameWorld.WarpSeconds(rules,1),"短距离瞬移最少 16 帧");

        var air=World();
        var runway=Put(air,"gaairc",10,10);
        var aim=Put(air,"power",30,10,1);
        var jet=air.Spawn("orca",0,15,10,6);
        jet.ConfigureAircraft(jet.FlightAltitude,1,0);
        jet.SetHomeAirfield(runway.Id);
        jet.TakeOff();
        jet.Attack(aim);
        t.EqualFloat(18,air.GroundSupplySeconds(jet,rules),"原版 ReloadRate=.3 读取为单精度后是 270 帧");
        for(int i=0;i<1200 && !(jet.ParkedPadIndex>=0 && !jet.IsLanding && !jet.IsAirborne && jet.GroundAmmo==0);i++)
            air.Update(1f/30);
        t.Check(jet.ParkedPadIndex>=0 && jet.GroundAmmo==0,"入侵者完成攻击并返航停稳");
        Advance(air,17.7f);
        t.Check(jet.GroundAmmo==0 && air.RearmProgressOf(jet,AircraftWeaponKind.Ground)>.95f,"机场不提前补弹");
        air.OrderAttack(new[]{jet},aim);
        t.Check(jet.ParkedPadIndex>=0 && !jet.IsAirborne && air.RearmProgressOf(jet,AircraftWeaponKind.Ground)>.95f,
            "空弹仓点名拒绝，不中断停机补给");
        Advance(air,.6f);
        t.Equal(1,jet.GroundAmmo,"机场 18 秒后补满");
        var carrier=sea.Spawn("dest",0,44,44,1);
        var asw=sea.Units.FirstOrDefault(u=>u.HomeCarrierId==carrier.Id);
        t.Check(asw!=null && sea.GroundSupplySeconds(asw,rules)==10,"驱逐舰反潜机按母舰装填 150 帧");

        var troops=World();
        var bunker=Put(troops,"nabnkr",20,20);
        var gi=troops.Spawn("gi",0,19.6f,21,1);
        var cons=troops.Spawn("cons",0,21,19.6f,1);
        troops.OrderAttack(new[]{gi,cons},bunker);
        Advance(troops,1);
        t.EqualFloat(6,GameWorld.OccupantReach(bunker,rules),"二格碉堡驻军有效射程 5+1");
        var test=troops.Spawn("smcv",1,26,21,1,5000);
        troops.Update(.01f);
        t.Check(troops.Shells.Count(s=>s.Target==test)==1,"多个驻军共用武器冷却，不并发齐射");
        Advance(troops,1);
        t.Check(test.Hp<test.MaxHp,"驻军持续轮射");

        var bus=World();
        var fort=bus.Spawn("bfort",0,19,19,1);
        var crew=bus.Spawn("gi",0,19,19,1);
        crew.EnterTransport(fort);
        fort.Cargo.Add(crew);
        var foe=bus.Spawn("smcv",1,25.8f,19,1,5000);
        bus.Update(.01f);
        t.Check(bus.Shells.Any(s=>s.Shooter==fort && s.Target==foe && s.FiredWeapon=="Para" && s.Damage==30),
            "战斗要塞乘客按 OpenTransportWeapon=1 使用 Para，射程 5+2，伤害 25×1.2=30");
    }
}
#endif
