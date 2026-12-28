#if NEX_BETA
using System;
using System.Linq;
using System.IO;
using Nex.Core;
using Nex.App;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class AlliedAbilityTests
{
    private static void Tick(GameWorld world,int frames)
    {
        for (int i=0;i<frames;i++) world.Update(1f/30);
    }
    private static Unit Add(GameWorld world,string type,int owner=0,float x=10.5f,float y=10.5f)
        => world.Spawn(type,owner,x,y,1);
    private static Structure Site(GameWorld world,string type,int owner=1,int x=11,int y=10)
    {
        var b=BuildingCatalog.Get(type);
        return world.PlaceStructure(type,owner,x,y,b.Width,b.Height,0) ?? throw new Exception(type);
    }
    private static void Board(Unit vehicle,Unit passenger)
    {
        passenger.EnterTransport(vehicle);
        vehicle.Cargo.Add(passenger);
        vehicle.RefreshIfvMode();
    }
    public static void Run(TestRunner t)
    {
        string? dir=Environment.GetEnvironmentVariable("RA2_DIR");
        using var assets=dir!=null && File.Exists(Path.Combine(dir,"ra2.mix")) ? Ra2AssetLibrary.Open(dir) : null;
        Ra2Game.LoadRules(assets);
        var products=BuildTabCatalog.Items(BuildTab.Infantry).Concat(BuildTabCatalog.Items(BuildTab.Vehicles));
        foreach (var item in products)
        {
            var type=item.ProductType!;
            var unit=Add(new GameWorld(32,32),type);
            t.Check(unit.Ability!=null && unit.MaxHp>0 && unit.Speed>0,type+" 载入盟军能力与运动表");
        }
        Infantry(t);
        Control(t);
        Vehicles(t);
        Fleet(t);
        string beta=MotionTests.ReadBetaRules() ?? throw new FileNotFoundException("Beta 单位表");
        try
        {
            WeaponRules.LoadFromIni(beta.Replace("StrikeCount=3","StrikeCount=1").Replace("LethalBite=yes","LethalBite=no"));
            var w=new GameWorld(48,48);
            var c=Add(w,"carrier");
            var b=Site(w,BuildingCatalog.Barracks,1,26);
            w.OrderAttack(new[]{c},b);
            Tick(w,130);
            t.Equal(1,w.Units.Count(p=>p.IsStrikeCraft),"INI 修改舰载机编队规模");
            t.Check(Add(w,"adog").Ability is {Bite:false},"INI 可取消军犬致命扑咬");
        }
        finally { Ra2Game.LoadRules(assets); }
    }
    private static void Infantry(TestRunner t)
    {
        var w=new GameWorld(40,40);
        var fly=Add(w,"jumpjet",1,16);
        var g=Add(w,"ggi");
        var tank=Add(w,"gtnk",0,5);
        t.Check(fly.IsAirborne && !tank.CanTargetUnit(fly) && !g.CanTargetUnit(fly),"飞行兵按空中单位筛选");
        g.ToggleDeploy();
        Tick(w,45);
        t.Check(g.IsDeployed && g.CanTargetUnit(fly) && !tank.CanCrush(g) && g.WeaponName=="MissileLauncher","重装大兵部署防空、防碾压");
        g.ToggleDeploy();
        Tick(w,45);
        t.Check(g.WeaponName=="M60" && tank.CanCrush(g),"收起后恢复步枪和可碾压");
        w=new(40,40);
        var gi=Add(w,"gi");
        gi.ToggleDeploy(); Tick(w,45);
        t.Check(gi.IsDeployed && gi.WeaponName=="Para" && gi.AttackDamage==25,"美国大兵切换部署武器");
        w=new(40,40);
        var bunker=Site(w,BuildingCatalog.SovietBunker,0);
        gi=Add(w,"gi",0,5);
        w.OrderAttack(new[]{gi},bunker);
        Tick(w,120);
        t.Check(gi.IsLoaded && w.GarrisonSize(bunker)==1 && bunker.Hp==bunker.MaxHp,"美国大兵进入己方战斗碉堡");
        var opponent=Add(w,"smcv",1,15);
        Tick(w,50);
        t.Check(opponent.Hp<opponent.MaxHp && w.Evacuate(bunker) && !gi.IsLoaded,"驻军射击并撤出");
        w=new(40,40);
        var dog=Add(w,"adog");
        var spy=Add(w,"spy",1,11.5f);
        spy.SpyDisguised=true;
        w.OrderAttack(new[]{dog},spy);
        Tick(w,35);
        t.Check(spy.IsDead,"军犬识破伪装并击杀");
        w=new(40,40);
        var stealth=Add(w,"spy",1,13);
        stealth.SpyDisguised=true;
        var watcher=Add(w,"gi");
        w.OrderAttack(new[]{watcher},stealth);
        Tick(w,15);
        t.Check(watcher.Target==null && stealth.Hp==stealth.MaxHp,"普通步兵无法识破伪装");
        w=new(40,40);
        var repair=Site(w,BuildingCatalog.PowerPlant,0);
        repair.TakeDamage(55);
        var eng=Add(w,"engineer",0,4.5f);
        w.OrderAttack(new[]{eng},repair);
        Tick(w,130);
        t.Check(repair.Hp==repair.MaxHp && !w.Units.Contains(eng),"工程师走近己方建筑并完成维修");
        w=new(40,40);
        var seal=Add(w,"ghost");
        var dest=Add(w,"aegis",1,11.6f);
        w.OrderAttack(new[]{seal},dest);
        Tick(w,4);
        t.Check(seal.IsHovering && !dest.IsDead,"两栖海豹安放延迟炸药");
        Tick(w,65);
        t.Check(dest.IsDead,"海豹炸毁舰船");
        w=new(40,40);
        var guarded=Site(w,BuildingCatalog.PowerPlant,0);
        var bomber=Add(w,"ccomand",1);
        w.OrderAttack(new[]{bomber},guarded);
        Tick(w,2);
        t.Check(w.HasCharge(guarded),"工程师到达前炸药已放置");
        var defuser=Add(w,"engineer",0,10.5f,11);
        w.OrderAttack(new[]{defuser},guarded);
        Tick(w,2);
        t.Check(!w.HasCharge(guarded) && w.Units.Contains(defuser),"工程师拆除定时炸药");
        w=new(40,40);
        var hero=Add(w,"tany");
        var victim=Add(w,"htnk",1,11.7f);
        w.OrderAttack(new[]{hero},victim);
        Tick(w,65);
        t.Check(victim.IsDead && !hero.IsDead,"谭雅炸毁载具");
        t.Check(Add(w,"ccomand").HasC4,"超时空突击队携带炸药");
        t.Check(!Add(w,"snipe").CanTargetUnit(tank),"狙击手不攻击载具");
    }

    private static void Control(TestRunner t)
    {
        var w=new GameWorld(40,40);
        var power=Site(w,BuildingCatalog.PowerPlant);
        var spy=Add(w,"spy");
        w.OrderAttack(new[]{spy},power);
        Tick(w,2);
        t.Check(!w.HasPower(1) && !w.Units.Contains(spy),"间谍切断敌方供电并离场");
        w=new(40,40);
        var refn=Site(w,BuildingCatalog.Refinery);
        spy=Add(w,"spy");
        int a=w.CreditsFor(0),b=w.CreditsFor(1);
        w.OrderAttack(new[]{spy},refn);
        Tick(w,3);
        t.Check(w.CreditsFor(1)==b-b/2 && w.CreditsFor(0)==a+b/2,"间谍按比例转移矿厂资金");
        w=new(40,40);
        var baseSite=Site(w,BuildingCatalog.Barracks);
        spy=Add(w,"spy");
        int before=w.Credits;
        w.OrderCashRaid(new[]{spy},baseSite);
        Tick(w,3);
        t.Check(w.Credits==before+1000 && w.Units.Contains(spy),"保留独立的间谍窃款指令和间谍本人");
        w=new(40,40);
        var psi=Add(w,"ptroop");
        var target=Add(w,"cons",1,14);
        t.Check(!psi.CanTargetUnit(Add(w,"tany",1,30)),"英雄心控免疫");
        w.OrderAttack(new[]{psi},target);
        Tick(w,2);
        t.Equal(0,target.Owner,"心控生效");
        psi.TakeDamage(9999);
        Tick(w,2);
        t.Equal(1,target.Owner,"控制者死亡恢复原归属");
        w=new(40,40);
        var leg=Add(w,"cleg");
        w.OrderMove(leg,20.5f,10.5f);
        t.Check(leg.X>19 && leg.PhaseDelay>0,"跃迁距离产生恢复时间");
        Tick(w,160);
        target=Add(w,"cons",1,23);
        w.OrderAttack(new[]{leg},target);
        Tick(w,5);
        t.Check(target.BeingErased && target.Hp==target.MaxHp,"抹除期间定身且不按普通武器扣血");
        leg.Stop(); Tick(w,1);
        t.Check(!target.BeingErased,"中止抹除恢复行动");
        w.OrderAttack(new[]{leg},target);
        Tick(w,50);
        t.Check(target.IsDead,"持续照射完成抹除");
    }

    private static void Vehicles(TestRunner t)
    {
        foreach (var (type,gun) in new[]{("gi","CRM60"),("engineer","RepairBullet"),("snipe","AWPE"),
            ("cleg","CRNeutronRifle"),("ggi","CRMissileLauncher"),("ghost","CRMP5"),("adog","HoverMissile")})
        {
            var w=new GameWorld(32,32);
            var ifv=Add(w,"fv");
            var p=Add(w,type);
            t.Check(ifv.CanCarry(p),type+" 能进入步兵车");
            Board(ifv,p);
            t.Equal(gun,ifv.WeaponName,type+" 步兵车武器");
            ifv.Cargo.Clear(); ifv.RefreshIfvMode();
            t.Check(ifv.WeaponName=="HoverMissile" && ifv.SalvoCount==2,"卸载恢复双导弹");
        }
        var garage=new GameWorld(40,40);
        var mechanic=Add(garage,"fv");
        Board(mechanic,Add(garage,"engineer"));
        var hurt=Add(garage,"gtnk",0,16);
        hurt.TakeDamage(110);
        garage.OrderAttack(new[]{mechanic},hurt);
        Tick(garage,70);
        t.Check(hurt.Hp>=hurt.MaxHp-60 && mechanic.X>11,"维修车保留自动维修并能按命令接近目标维修");
        var arena=new GameWorld(40,40);
        var fortress=Add(arena,"bfort");
        for (int i=0;i<5;i++)
        {
            var p=Add(arena,"ggi");
            t.Check(fortress.CanCarry(p),"要塞装载第"+(i+1)+"人");
            Board(fortress,p);
        }
        t.Check(!fortress.CanCarry(Add(arena,"gi")),"战斗要塞载员上限");
        var plane=Add(arena,"jumpjet",1,16);
        Tick(arena,40);
        t.Check(plane.Hp<plane.MaxHp,"要塞载员独立对空");
        arena=new(40,40);
        var robo=Add(arena,"robo");
        Tick(arena,1);
        t.Check(robo.Disabled,"没有控制中心时停机");
        Tick(arena,3);
        t.Check(arena.SelectionVoice(robo)=="RobotTankSelectDeactivated" &&
            arena.SoundCues.Count(x=>x.Name=="RobotTankOffline")==1,"停机选择回应与单次断电事件");
        Site(arena,BuildingCatalog.PowerPlant,0,3,3);
        Site(arena,BuildingCatalog.RobotControlCenter,0,6,3);
        Tick(arena,1);
        t.Check(!robo.Disabled && robo.IsHovering,"有电且有控制中心恢复悬浮坦克");
        Tick(arena,3);
        t.Check(arena.SelectionVoice(robo)=="RobotTankSelect" &&
            arena.SoundCues.Count(x=>x.Name=="RobotTankOnline")==1,"恢复选择回应与单次通电事件");
        arena=new(40,40);
        var prism=Add(arena,"prism");
        var victim=Add(arena,"smcv",1,16);
        var near=Add(arena,"smcv",1,18);
        arena.OrderAttack(new[]{prism},victim);
        Tick(arena,55);
        t.Check(victim.Hp<victim.MaxHp && near.Hp<near.MaxHp,"光棱主光束折射到邻近目标");
        var tank=Add(arena,"gtnk");
        for (int i=0;i<Unit.EliteKillCount;i++) tank.RegisterKill();
        t.Check(tank.WeaponName=="105mmE" && tank.FireOnMove,"精英灰熊换炮且保留移动射击");
    }

    private static void Fleet(TestRunner t)
    {
        var w=new GameWorld(48,48);
        var carrier=Add(w,"carrier");
        var target=Site(w,BuildingCatalog.Barracks,1,26);
        w.OrderAttack(new[]{carrier},target);
        Tick(w,39);
        t.Check(!w.Units.Any(u=>u.IsStrikeCraft),"航母初始等待 20 逻辑帧");
        Tick(w,2);
        t.Equal(1,w.Units.Count(u=>u.IsStrikeCraft),"第一架黄蜂单独出架");
        Tick(w,80);
        t.Equal(3,w.Units.Count(u=>u.IsStrikeCraft),"航母分次起飞三架攻击机");
        t.Check(w.Units.Where(u=>u.IsStrikeCraft).All(u=>u.ProfileType=="hornet" && u.WeaponName=="HornetBomb" &&
            u.MaxHp==75 && u.Speed==UnitRules.Get("hornet")!.Speed),"舰载黄蜂使用自身武器、速度和生命");
        for (int i=0;i<3;i++) t.Check(w.SpawnParkedAircraft("beag_cv",carrier)!=null,"自带编队不挤占自造舰载机");
        Tick(w,390);
        t.Check(target.Hp<target.MaxHp,"舰载编队实际攻击建筑");
        target.TakeDamage(target.MaxHp);
        carrier.Stop();
        Tick(w,240);
        t.Check(!w.Units.Any(u=>u.IsStrikeCraft && !u.IsDead),"满甲板时攻击编队仍能回收");
        w=new(48,48);
        var sub=Add(w,"sub",1,17);
        var d=Add(w,"dest");
        var aa=Add(w,"aegis");
        t.Check(!sub.CanTargetUnit(Add(w,"gi")) && sub.CanTargetUnit(d),"潜艇仅攻击海上目标");
        t.Check(!aa.CanTargetUnit(d) && aa.CanTargetUnit(Add(w,"jumpjet")),"神盾仅防空");
        t.Check(w.Units.Any(u=>u.HomeCarrierId==d.Id && u.AntiSubOnly),"驱逐舰保留反潜机");
        w.OrderAttack(new[]{d},sub);
        t.Check(w.Units.Any(u=>u.HomeCarrierId==d.Id && u.Target==sub),"手动攻击水下目标立即派出反潜机");
        t.Check(Add(w,"lcrf").CanCarry(Add(w,"amcv")),"登陆艇可装基地车");
        var shad=Add(w,"shad");
        t.Check(shad.CanCarry(Add(w,"gi")) && !shad.CanCarry(Add(w,"gtnk")),"夜鹰运兵，拒载坦克");
        foreach (var type in new[]{"orca","beag","orca_cv","beag_cv"})
        {
            var air=new GameWorld(48,48);
            var fighter=Add(air,type);
            var ground=Add(air,"smcv",1,18);
            air.OrderAttack(new[]{fighter},ground);
            Tick(air,150);
            t.Check(fighter.GroundAmmo==0 && fighter.AirAmmo==2 && ground.Hp<ground.MaxHp,type+" 对地攻击不消耗空空弹");
        }
    }
}
#endif
