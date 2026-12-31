#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    private static GameWorld World(Faction faction=Faction.Allied) => new(72,72) {PlayerFaction=faction};
    private static Structure Put(GameWorld w,string type,int x,int y,int owner=0)
    {
        var def=BuildingCatalog.Get(type);
        if(def.NeedsWater) w.FillTerrain(x,y,def.Width,def.Height,TerrainType.Water);
        return w.PlaceStructure(type,owner,x,y,def.Width,def.Height,0) ??
            throw new InvalidOperationException($"fixture {type} {x}/{y} could not be placed");
    }
    private static void Advance(GameWorld w,float seconds)
    {
        for(int i=0;i<(int)Math.Ceiling(seconds*30);i++)w.Update(1f/30);
    }

    public static void Run(TestRunner t)
    {
        string? dir=Environment.GetEnvironmentVariable("RA2_DIR");
        using var assets = dir!=null && File.Exists(Path.Combine(dir,"ra2.mix")) ? Ra2AssetLibrary.Open(dir) : null;
        Ra2Game.LoadRules(assets);
        var rules=BattleRules.Active ?? throw new InvalidOperationException("OriginalBuildingTypes not installed");
        Bindings(t,rules);
        Recipes(t,rules);
        Docks(t);
        Income(t,rules);
        BuildingRepair(t,rules);
        Defenses(t,rules);
        Access(t);
        Extra(t,rules);
        Services(t,rules);
        Further(t,rules);
        GuardOrders(t,rules);
        MissileInterception(t,false);
        Launchers(t,"v3",1,20,460,200);
        Launchers(t,"dred",2,20,160,300);
        Launchers(t,"vlad",2,20,160,300);
        Overrides(t,assets);
    }

    private static void BuildingRepair(TestRunner t,BattleRules rules)
    {
        var w=World();
        var a=Put(w,"power",11,10);
        var b=Put(w,"napowr",19,10);
        var enemy=Put(w,"napowr",35,10,1);
        bool Cue(string name)=>w.SoundCues.Any(c=>c.Name==name);
        t.Check(!w.ToggleRepair(a)&&Cue("MenuScold")&&!w.IsRepairing(a),"满血拒绝维修并发出提示");
        w.ClearSoundCues();
        enemy.TakeDamage(80);
        t.Check(w.ToggleRepair(enemy)&&w.SoundCues.Count==0&&w.AttackFlashOf(enemy)==0,"对手开修不触发我方反馈");
        a.TakeDamage(9);
        b.TakeDamage(80);
        t.Check(w.ToggleRepair(a)&&w.ToggleRepair(b)&&w.AttackFlashOf(a)==1&&w.AttackFlashOf(b)==1,
            "两种电厂开修时分别闪光");
        t.Check(w.SoundCues.Count==2&&w.SoundCues[0].Name=="EVA_Repairing"&&w.SoundCues[0].Position==null&&
            w.SoundCues[1].Name=="MenuClick"&&w.SoundCues[1].Position!=null,"批量维修只播一次阵营通告与位置点击声");
        w.ClearSoundCues();
        t.Check(!w.ToggleRepair(b)&&!w.IsRepairing(b)&&w.SoundCues.Count==1&&Cue("MenuClick"),"手动关修只播点击");
        w.ClearSoundCues();
        int cash=w.Credits;
        Advance(w,2);
        t.Check(w.AttackFlashOf(a)==0&&!w.IsRepairing(a)&&a.Hp==a.MaxHp&&w.Credits==cash-2*rules.RepairStepCost(a)
            &&w.SoundCues.Count==0,"手动修满两步结算，静默结束");
        w.AddCredits(0,-w.Credits);
        float old=b.Hp;
        w.ToggleRepair(b);
        w.ClearSoundCues();
        Advance(w,1);
        t.Check(!w.IsRepairing(b)&&b.Hp==old&&w.SoundCues.Count==0,"缺钱停修不回血不播完工声");
        a.TakeDamage(60);
        w.ToggleRepair(a);
        w.ClearSoundCues();
        var engineer=w.Spawn("engineer",0,10.5f,10.5f,1);
        w.OrderAttack(new[]{engineer},a);
        Advance(w,.5f);
        t.Check(a.Hp==a.MaxHp&&!w.IsRepairing(a)&&Cue("BuildingRepaired")&&!Cue("EVA_Repairing"),
            "工程师立即完成维修，取消后续扣费并播放完工声");
        t.Check(Enumerable.Range(0,14).All(i=>GameWorld.WrenchFrame(i,3)==i%7)&&
            GameWorld.WrenchFrame(13,1)==6&&GameWorld.WrenchFrame(14,1)==0&&GameWorld.WrenchFrame(2,7)==6,
            "扳手的七帧循环与速度换算");
    }

    private static void Bindings(TestRunner t,BattleRules rules)
    {
        t.Equal(39,rules.Sites.Count,"双方建筑含美军空指部变体");
        foreach(var site in rules.Sites)
        {
            var def=BuildingCatalog.Get(site.Type);
            var row=site.Original;
            int First(string key,int fallback=0) => row.TryGetValue(key,out var n)?int.Parse(n,CultureInfo.InvariantCulture):fallback;
            t.Equal(site.Type,def.Type,site.Id+" 目录映射");
            t.Equal(First("Cost"),def.Cost,site.Id+" 造价");
            t.Equal(First("Power"),def.Power,site.Id+" 发电和耗电");
            t.EqualFloat(First("Strength"),def.MaxHp,site.Id+" 耐久");
            t.EqualFloat(First("Sight"),FogOfWar.SightRadiusForStructure(site.Type),site.Id+" 实际视野");
            t.Equal(First("Adjacent"),site.Adjacent,site.Id+" 建造距离");
            t.Equal(row.GetValueOrDefault("Prerequisite"),def.Requires,site.Id+" 原始前置");
            t.Equal(rules.Row("OriginalFoundations")[site.Id],$"{def.Width}x{def.Height}",site.Id+" 原版占地");
            var w=World();
            var placed=Put(w,def.Type,12,12);
            t.EqualFloat(First("Strength"),placed.MaxHp,site.Id+" 实际建成耐久");
            t.Equal(First("Power"),w.PowerFor(0),site.Id+" 实际净电力");
            t.Equal(rules.Row("NexUnitArmor").Int(row["Armor"]),GameWorld.ArmorFor(placed),site.Id+" 受击护甲");
            t.Equal(First("Cost")/2,w.SellRefund(placed),site.Id+" 出售");
            t.Equal(site.Capturable,GameWorld.CanCapture(placed),site.Id+" 工程师");
            t.Equal(site.Spyable,GameWorld.CanInfiltrate(placed),site.Id+" 间谍");
            t.Equal(site.Repairable,GameWorld.CanRepairSite(placed),site.Id+" 维修许可");
            if(site.Limit==1)t.Check(w.SiteLimitReached(0,site.Type),site.Id+" 限建包含已建成建筑");
            if(site.Primary is {} gun)
            {
                t.EqualFloat(rules.Row(gun).Value("Range"),GameWorld.DefenseRadius(site.Type),site.Id+" 防御半径");
                t.EqualFloat(rules.Row(gun).Value("Damage"),WeaponRules.Get(gun)!.Damage!.Value,site.Id+" 实际炮弹");
                t.EqualFloat(rules.Row(gun).Frames("ROF"),WeaponRules.Get(gun)!.Cooldown!.Value,site.Id+" 实际冷却");
            }
        }
        foreach(var b in BuildingCatalog.All)
            t.Check(b.Type==BuildingCatalog.GunTurret || rules.Site(b.Type)!=null,b.Type+" 原建筑或扩展机枪塔");
    }

    private static void Recipes(TestRunner t,BattleRules rules)
    {
        foreach(var side in new[]{Faction.Allied,Faction.Soviet})
        {
            var w=World(side);
            var buildings=BuildTabCatalog.Items(BuildTab.Structures,side).Concat(BuildTabCatalog.Items(BuildTab.Defenses,side))
                .Select(d=>d.StructureType!).Append(side==Faction.Allied?"gacnst":"nacnst").Distinct().ToList();
            var products=BuildTabCatalog.Items(BuildTab.Infantry,side).Concat(BuildTabCatalog.Items(BuildTab.Vehicles,side)).ToArray();
            var actual=new Dictionary<string,Structure>();
            int index=0;
            foreach(string type in buildings)
            {
                actual.Add(type,Put(w,type,4+index%6*10,6+index/6*10));
                index++;
            }
            foreach(var p in products)
            {
                string type=p.ProductType!;
                var product=ProductCatalog.Get(type)!;
                var actor=w.ProductionProfile(0,type)!;
                var note=side+" "+actor.Id;
                t.Equal(BuildingCatalog.FactoryKind(p.FactoryType!),product.FactoryType,note+" 菜单和生产厂一致");
                t.Check(ProductCatalog.ForFactory(p.FactoryType!).Contains(product),note+" 工厂有对应入口");
                if(product.CarrierDeck)continue;
                if(type==ProductCatalog.RaptorType)
                    t.Check(actor.Variant && actor.Cost==1800 && product.Cost==actor.Cost,note+" 独立造价");
                else
                    t.Equal(int.TryParse(actor.Original.GetValueOrDefault("Cost"),out int price)?price:product.Cost,actor.Cost??product.Cost,note+" 原始造价");
                bool stolen=type is "ccomand" or "civan";
                t.Equal(!stolen,w.IsProductUnlocked(0,type),note+" 科技树齐全时的解锁");
                if(stolen)continue;
                var producer=actual[p.FactoryType!];
                w.AddCredits(0,30000);
                t.Check(w.EnqueueProduction(producer,type),note+" 实际下单成功");
                w.CancelProduction(0,type);
                foreach(var group in rules.Requirements(actor.Id,side))
                {
                    var matches=group.Where(actual.ContainsKey).Select(n=>actual[n]).Distinct().ToList();
                    t.Check(matches.Count>0,note+" 同阵营可满足 "+string.Join("/",group));
                    if(matches.Count!=1)continue;
                    var missing=matches[0];
                    var copy=World(side);
                    foreach(var (name,s) in actual)if(s!=missing)Put(copy,name,s.X,s.Y);
                    t.Check(!copy.IsProductUnlocked(0,type),note+" 缺少 "+missing.Type+" 时禁止");
                }
            }
            foreach(string type in buildings)
            {
                if(rules.Site(type) is not {} site || BuildingCatalog.IsConstructionYard(type))continue;
                var copy=World(side);
                foreach(var (name,s) in actual)if(name!=type)Put(copy,name,s.X,s.Y);
                t.Check(copy.IsUnlocked(0,type),side+" "+type+" 可建成且未被自身上限误锁");
                foreach(var group in rules.Requirements(site.Id,side))
                {
                    var missing=World(side);
                    foreach(var (name,s) in actual)if(name!=type && !group.Contains(name))Put(missing,name,s.X,s.Y);
                    t.Check(!missing.IsUnlocked(0,type),side+" "+type+" 缺前置 "+string.Join("/",group));
                }
            }
        }
        var table=rules.Row("NexBuildTimes");
        t.EqualFloat(.24f,table.Value("Scale"),"默认工期换算倍率");
        var checkedIds=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        float Expected(string code,float fallback)
        {
            if (table[code]==null) return fallback;
            checkedIds.Add(code);
            return (float)(table.Number(code,0)*.24);
        }
        // Default purchase times are game seconds, before any factory or power modifier.
        foreach(var side in new[]{Faction.Allied,Faction.Soviet})
        {
            var stock=World(side);
            foreach(var tab in new[]{BuildTab.Structures,BuildTab.Defenses,BuildTab.Infantry,BuildTab.Vehicles})
            foreach(var entry in BuildTabCatalog.Items(tab,side))
            {
                if(entry.StructureType is {} id)
                {
                    var b=BuildingCatalog.Get(id);
                    var site=rules.Site(id);
                    float expected=Expected(site?.Id??id,
                        rules.Seconds(site?.Cost??b.Cost,site?.BuildMultiplier??1,site?.Wall??false));
                    t.EqualFloat(expected,stock.NewSiteSeconds(b),side+" "+id+" 自动施工工期");
                }
                else if(entry.ProductType is {} type)
                {
                    var p=ProductCatalog.Get(type)!;
                    var actor=stock.ProductionProfile(0,type)!;
                    float expected=Expected(actor.Id,
                        rules.Seconds(actor.Cost??p.Cost,actor.BuildTimeMultiplier,infantry:tab==BuildTab.Infantry));
                    t.EqualFloat(expected,stock.ProductionSecondsFor(0,p),side+" "+type+" 自动生产工期");
                    t.EqualFloat(expected,stock.PreviewProduct(type).Work,side+" "+type+" 侧栏基础工期");
                }
            }
        }
        t.Equal(80,checkedIds.Count,"两阵营 80 项时间表均有实际建造入口");
        foreach(string id in new[]{"refinery","narefn","warfactory","naweap"})
            t.EqualFloat(19.2f,BuildingCatalog.Get(id).BuildSeconds,id+" 按 80 秒换算");
        t.EqualFloat(1.92f,ProductCatalog.Gi.Time,"美国大兵按 8 秒换算");
        t.EqualFloat(.96f,ProductCatalog.Conscript.Time,"动员兵不受旧最低生产阶段限制");
        t.EqualFloat(10.8f,ProductCatalog.Get("htnk")!.Time,"犀牛按 45 秒换算");
        t.EqualFloat(57.6f,ProductCatalog.SpyPlane.Time,"侦察机按 240 秒换算");
        t.EqualFloat(11.52f,ProductCatalog.Intruder.Time,"陆基入侵者按 48 秒换算");
        t.EqualFloat(16.8f,ProductCatalog.CarrierIntruder.Time,"表外舰载机独立计时");
        t.EqualFloat(.96f,BuildingCatalog.ConcreteWallDef.BuildSeconds,"围墙不重复乘围墙系数");
        t.EqualFloat(0,ProductionClock.TableSeconds("32","0"),"关闭表定倍率恢复自动工期");
        var economy=World();
        Put(economy,BuildingCatalog.WarFactory,3,5);
        var tank=ProductCatalog.Grizzly;
        t.EqualFloat(.5f,economy.SpeedFactorFor(0),"空电时按原版下限");
        t.EqualFloat(13.44f,economy.ProductionSecondsFor(0,tank),"断电灰熊完整工期");
        Put(economy,"power",10,5);
        t.EqualFloat(6.72f,economy.ProductionSecondsFor(0,tank),"满电灰熊完整工期");
        Put(economy,BuildingCatalog.WarFactory,15,5);
        t.EqualFloat(5.376f,economy.ProductionSecondsFor(0,tank),"表定秒数仍享受多厂加速");
        Put(economy,"naindp",24,7);
        t.Equal(525,economy.ProductionCostFor(0,tank),"工业工厂按车辆分类打折");
        t.Equal(375,economy.ProductionCostFor(0,ProductCatalog.Dolphin),"工业工厂同样影响海军单位");
        t.Equal(1200,economy.ProductionCostFor(0,ProductCatalog.Intruder),"真正的飞机按 AircraftCostBonus 计价");
    }

    private static void Docks(TestRunner t)
    {
        foreach(var (name,side) in new[]{("shad",Faction.Allied),("schp",Faction.Soviet),("zep",Faction.Soviet),("hind",Faction.Soviet)})
        {
            var w=World(side);
            var factory=Put(w,side==Faction.Allied?"warfactory":"naweap",6,6);
            Put(w,side==Faction.Allied?"power":"napowr",16,6);
            if(side==Faction.Soviet)Put(w,"natech",25,6);
            t.Check(!ProductCatalog.NeedsBerth(name)&&!w.HasFreeAirfieldBerth(0),name+" 无机场");
            t.Check(w.EnqueueProduction(factory,name),name+" 战车工厂接单");
            Advance(w,w.ProductionSecondsFor(0,ProductCatalog.Get(name)!)+2);
            var unit=w.Units.FirstOrDefault(u=>u.Type==name);
            t.Check(unit is {IsAircraft:true,IsAirborne:true,HomeAirfieldId:null},name+" 出厂直接升空且未占机场机位");
        }
        var full=World();
        var airfield=Put(full,"gaairc",20,20);
        var plant=Put(full,"warfactory",5,5);
        for(int i=0;i<4;i++)t.Check(full.EnqueueProduction(airfield,"orca"),"机场预留 "+(i+1)+" 号机位");
        t.Check(!full.EnqueueProduction(airfield,"beag")&&full.EnqueueProduction(plant,"shad"),"机场满位只拦截机场飞机");
    }

    private static void Income(TestRunner t,BattleRules rules)
    {
        var w=World();
        t.Check(w.OreValuePerUnit(0)==25 && w.GemValuePerUnit(0)==50,"矿物两种计价");
        Put(w,"gaorep",3,30);
        t.Check(w.OreValuePerUnit(0)==31 && w.GemValuePerUnit(0)==62,"精炼器断电仍累计原版加成");
        Put(w,"refinery",6,5);
        var truck=w.Spawn("harv",0,25.5f,25.5f,1);
        w.AddGemField(25,25,1,250);
        int before=w.Credits;
        w.OrderHarvest(truck,25,25);
        Advance(w,11);
        t.Equal(1250,w.Credits-before,"20 份宝石整仓精炼含零头");
        var b=Put(w,"power",33,33);
        b.TakeDamage(9);
        int price=rules.RepairStepCost(b);
        t.Check(w.ToggleRepair(b) && w.RepairCost(b)==2*price,"维修预计两步");
        before=w.Credits;
        Advance(w,2);
        t.Check(w.Credits==before-2*price && b.Hp==b.MaxHp && !w.IsRepairing(b),"维修费用与耐久一起结算");
        var wall=Put(w,"nawall",40,40);
        wall.TakeDamage(20);
        t.Check(!w.ToggleRepair(wall) && w.RepairCost(wall)==0,"围墙不能用普通维修");
        var r=World();
        var refinery=r.PlaceStructure("narefn",0,6,6,4,3,0,false)!;
        Advance(r,refinery.BuildSeconds+.2f);
        t.Check(r.Units.Any(u=>u.ProfileType=="warminer"),"苏军矿厂按原版 FreeUnit 赠送武装矿车");
    }

    private static void Defenses(TestRunner t,BattleRules rules)
    {
        var w=World();
        Put(w,"power",2,2);
        Put(w,"naflak",12,12);
        var tank=w.Spawn("gtnk",1,14,12,0);
        var flyer=w.Spawn("jumpjet",1,21,12,0);
        Advance(w,.1f);
        t.Check(tank.Hp==tank.MaxHp && flyer.Hp<flyer.MaxHp,"高射炮越过近处坦克打九格外飞行兵");
        var pill=World();
        Put(pill,"gapill",12,12);
        var light=pill.Spawn("gtnk",1,17.5f,12.5f,1);
        Advance(pill,.1f);
        t.EqualFloat(50*WarheadRules.Get("SA")!.ModifierFor(light.ArmorTier),light.MaxHp-light.Hp,"碉堡使用 SA 装甲倍率");
        foreach(var (n,power,expected) in new[]{(0,false,0),(1,false,0),(2,false,200),(3,false,300),(0,true,200),(1,true,300)})
        {
            var b=World();
            if(power)Put(b,"power",4,4);
            var coil=Put(b,"tesla",20,20);
            for(int i=0;i<n;i++)b.Spawn("shk",0,19.5f+i,19.5f,1);
            var victim=b.Spawn("gi",1,26.5f,20.5f,1,2000);
            Advance(b,.1f);
            t.EqualFloat(expected,victim.MaxHp-victim.Hp,$"磁暴线圈供电 {power} 充能 {n} 人");
            t.EqualFloat(coil.MaxHp,coil.Hp,"充能不误伤本方线圈");
        }
        var linked=World();
        Put(linked,"power",4,4);
        Put(linked,"atesla",20,20);
        Put(linked,"atesla",18,20);
        var enemy=linked.Spawn("gtnk",1,27.5f,20.5f,1,2000);
        Advance(linked,.1f);
        t.EqualFloat(300,enemy.MaxHp-enemy.Hp,"单座支援按主塔基础伤害增加 150%");
        var cannon=World();
        Put(cannon,"power",4,4);
        Put(cannon,"gtgcan",20,20);
        var near=cannon.Spawn("gi",1,22,21,1,2000);
        Advance(cannon,.2f);
        t.Check(cannon.Shells.Count==0 && near.Hp==near.MaxHp,"巨炮三格内盲区");
        var far=cannon.Spawn("gi",1,32,21,1,2000);
        Advance(cannon,1.2f);
        t.Check(far.Hp<far.MaxHp&&near.Hp==near.MaxHp,"巨炮打击远处目标");
    }

    private static void Access(TestRunner t)
    {
        var w=World();
        var engineer=w.Spawn("engineer",0,10,11,1);
        var spy=w.Spawn("spy",0,12,10,1);
        var gun=Put(w,"gapill",11,11,1);
        w.OrderAttack(new[]{engineer,spy},gun);
        t.Check(engineer.Target==null && spy.Target==null,"拒绝占领与渗透防御塔");
        var lab=Put(w,"natech",13,9,1);
        Put(w,"barracks",20,20);
        t.Check(!w.IsProductUnlocked(0,"civan"),"渗透前禁止超时空伊文");
        w.OrderAttack(new[]{spy},lab);
        Advance(w,.7f);
        t.Check(w.IsProductUnlocked(0,"civan")&&!w.IsProductUnlocked(0,"ccomand"),"苏军实验室只解锁超时空伊文");
        var allied=Put(w,"gatech",32,32,1);
        var spy2=w.Spawn("spy",0,31.5f,33,1);
        w.OrderAttack(new[]{spy2},allied);
        Advance(w,.7f);
        t.Check(w.IsProductUnlocked(0,"ccomand")&&!w.IsProductUnlocked(0,"ptroop"),"盟军实验室只解锁超时空突击队");
    }

    private static void Overrides(TestRunner t,Ra2AssetLibrary? assets)
    {
        string path=Path.Combine(AppContext.BaseDirectory,"rules");
        string Read(string file)=>File.ReadAllText(Path.Combine(path,file+".beta.ini"));
        var original=Read("OriginalUnits")+"\n"+Read("OriginalBuildings");
        var probe = new Unit(0,"engineer",0,1,1,1);
        probe.ConfigureWeaponName(null);
        bool changed = !probe.CanDisarm;
        probe.ConfigureWeaponName("defusekit");
        t.Check(changed && probe.CanDisarm, "换枪后按当前武器名查询拆弹标志，忽略大小写");
        try
        {
            var data=OriginalUnits.Compose(original,Read("rulesmd")+
                "\n[NexBuildTimes]\nScale=0.5\n[GAPOWR]\nCost=777\nStrength=456\nPower=333\nSight=12\nPrerequisite=GAPILE\nArmor=steel\n"+
                "[Vulcan2]\nDamage=77\nRange=9\n[Riparius]\nValue=83\n[General]\nRepairStep=25\nURepairRate=.002\nReloadRate=.1\nChronoTrigger=no\nBuildSpeed=.3\nVeteranRatio=1\nVeteranSpeed=1.5\nVeteranSight=1.5\nVeteranCap=1\n[NexVeterancy]\nCostExperience=yes\nHealPerPulse=5\n[NexSpecialWeapons]\nAirstrikes=no\n[CombatDamage]\nIvanTimedDelay=30\nIvanDamage=125\n"+
                "[NAINDP]\nUnitsCostBonus=0.6\n[GAAIRC]\nNumberOfDocks=2\n[GTNK]\nOpportunityFire=no\nCanRetaliate=no\n[NexCombat]\nGuardMinimumRatio=.1\nNavalOpportunityFire=no\n[V3BODY]\nStrength=125\n[V3]\nSpawnRegenRate=180\n[General]\nV3RocketTiltFrames=20\nV3RocketDamage=231\n[CARRIER]\nSpawnsNumber=2\n[HORNET]\nStrength=111\nPrimary=HornetBombE\n[CLEG]\nPrerequisiteOverride=GAPOWR\n[NexIntel]\nRadar=no\nSonar=no\nBaseNormal=no\nAreaMultiplier=3\n[ChronoSphereSpecial]\nRange=2.4\n[SUB]\nNavalTargeting=6\nLandTargeting=0\n[DEST]\nNavalTargeting=0\n");
            data.Install();
            UnitRules.LoadFromSections(data.Sections);
            InfantryRules.LoadFromSections(data.Sections);
            WeaponRules.LoadFromSections(data.Sections);
            var w=World();
            var b=Put(w,"power",3,3);
            t.Check(b.MaxHp==456 && w.PowerFor(0)==333 && BuildingCatalog.Get("power").Cost==777,"重载改变建筑实际属性");
            t.Check(GameWorld.ArmorFor(b)==8 && FogOfWar.SightRadiusForStructure("power")==12,"重载改变建筑护甲与视野");
            var targetWorld=World();
            var chrono=Put(targetWorld,"gacsph",5,5);
            targetWorld.Spawn("gtnk",0,22.5f,22.5f,1);
            t.Check(GameWorld.SupportCellWidth("gacsph")==5 && targetWorld.CanTargetChrono(chrono,20,20) &&
                !targetWorld.CanTargetChrono(chrono,19,20) && GameWorld.SupportCellWidth("nairon")==3,
                "改超时空 Range 后 5×5 预览匹配边角及外侧判定，铁幕仍是 3×3");
            var ocean=World();
            ocean.FillTerrain(10,10,40,40,TerrainType.Water);
            var attacker=ocean.Spawn("sub",0,14,12,1);
            var port=Put(ocean,"gayard",18,10,1);
            t.Check(!attacker.CanTargetStructure(port) && !attacker.CanHitSubmarines &&
                !ocean.CanTargetCell(attacker,15,12) && ocean.CanTargetCell(attacker,5,12),
                "海陆目标覆盖改变实际攻击区域");
            t.Check(!ocean.Spawn("dest",0,23,19,1).CanLaunchAsw,"取消 NavalTargeting=1 后不自动或手动放飞反潜机");
            CheckIntelChanges(t,w);
            SpawnerChanges(t);
            GuardChanges(t);
            MissileInterception(t,true);
            t.Check(!w.IsUnlocked(0,"power"),"重载后的前置未满足");
            Put(w,"barracks",10,12);
            t.Check(w.IsUnlocked(0,"power"),"重载后的前置可以满足");
            t.Check(w.OreValuePerUnit(0)==83 && BattleRules.Active!.RepairStep==25,"矿物和维修参数热加载");
            t.Check(Math.Abs(ProductCatalog.Grizzly.Time-14f)<.001f && GameWorld.DefenseRadius("gapill")==9,"修改工期和防御范围");
            Put(w,"gapill",20,20);
            var u=w.Spawn("gi",1,28,20,1,2000);
            Advance(w,.1f);
            t.EqualFloat(77*WarheadRules.Get("SA")!.ModifierFor(u.ArmorTier),u.MaxHp-u.Hp,"覆盖武器实际改变伤害");
            Put(w,"naindp",30,30);
            t.Equal(420,w.ProductionCostFor(0,ProductCatalog.Grizzly),"工业工厂倍率热加载");
            var custom=World();
            var ivan=custom.Spawn("ivan",0,10,10,1);
            var tank=custom.Spawn("gtnk",0,10,11,1);
            var apoc=custom.Spawn("mtnk",0,30,30,1);
            var boris=custom.Spawn("boris",0,20,20,1);
            t.EqualFloat(7,boris.RangeAgainst(b),"热加载关闭空袭信标后重新用 AKM");
            float speed=tank.Speed;
            tank.Credit(700,700,BattleRules.Active!);
            t.Check(tank.Rank==1 && tank.CombatRankLimit==1 && tank.Speed==speed*1.5f &&
                tank.PromotedSight(5)==7,"修改 VeteranRatio、速度、视野和上限改变实战晋升");
            apoc.TakeDamage(40);
            custom.OrderAttack(new[]{ivan},tank);
            Advance(custom,1.1f);
            t.Check(apoc.Hp==apoc.MaxHp-35,"INI 每次自愈改为 5");
            t.Check(custom.HasTimedBomb(tank) && custom.TimedBombs[0].Detonation<3.2f,"热加载伊文定时器改为 30 帧");
            ivan.SetPosition(25,15);
            Advance(custom,3);
            t.Check(!custom.HasTimedBomb(tank) && Math.Abs(tank.Hp-(tank.MaxHp-125/1.5f))<.01f,
                "伊文自定义伤害与老兵护甲共同生效");
            var changes=BattleRules.Active!;
            t.EqualFloat(6,custom.GroundSupplySeconds(custom.Spawn("orca",0,40,40,2),changes),"修改 ReloadRate 改变实际补给计时");
            t.EqualFloat(16/15f,GameWorld.WarpSeconds(changes,12),"关闭 ChronoTrigger 只留最小延迟");
            var garage=Put(custom,"gadept",36,34);
            var damaged=custom.Spawn("gtnk",0,35.5f,35,2);
            damaged.TakeDamage(100);
            custom.OrderService(damaged,garage);
            Advance(custom,.15f);
            t.EqualFloat(damaged.MaxHp-75,damaged.Hp,"修改 URepairRate 和 RepairStep 改变维修厂计费节拍和步进");
            var pad=Put(w,"gaairc",32,17);
            t.Check(w.EnqueueProduction(pad,"orca")&&w.EnqueueProduction(pad,"orca")&&!w.EnqueueProduction(pad,"orca"),"机场数值限制排队");
            OriginalUnits.Compose(original,Read("rulesmd")+"\n[NexSpecialWeapons]\nTimedBombs=no\n").Install();
            t.Check(!probe.CanDisarm, "关闭定时炸弹后已存在的单位不能拆弹");
            void InstallTraining(string training)
            {
                var data=OriginalUnits.Compose(original,Read("rulesmd")+"\n[NexVeterancy]\n"+training+"\n");
                data.Install();
                UnitRules.LoadFromSections(data.Sections);
                InfantryRules.LoadFromSections(data.Sections);
                WeaponRules.LoadFromSections(data.Sections);
            }
            InstallTraining("CostExperience=no\nRankSteps=初始:0:1:1,二级:1:1.1:1,三级:2:1.2:1,四级:3:1.3:1,五级:4:1.4:1,六级:6:1.6:0.8");
            var six=World().Spawn("gi",0,8,8,1);
            for(int i=0;i<7;i++)six.RegisterKill();
            t.Check(six.Rank==5 && six.RankName=="六级" && six.Kills==7 && six.NextRankCount==0,"修改配置扩到六级，无固定四级索引封顶");
            InstallTraining("CostExperience=yes");
            Veterans(t,BattleRules.Active!);
        }
        finally { Ra2Game.LoadRules(assets); }
        t.Check(probe.CanDisarm, "重新载入原规则后恢复现有单位的拆弹权限");
        t.Equal(800,BuildingCatalog.Get("power").Cost,"重载还原实际建筑造价");
        t.EqualFloat(5.5f,GameWorld.DefenseRadius("gapill"),"重载还原实际武器射程");
    }

    static partial void Extra(TestRunner t,BattleRules rules);
    static partial void Further(TestRunner t,BattleRules rules);
}
#endif
