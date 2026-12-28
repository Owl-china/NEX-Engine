#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static partial class VortexInteractionTests
{
    private static void WindLoads(TestRunner t)
    {
        var world=Scene(WeatherType.Tornado);
        string dir=AppContext.BaseDirectory;
        var sections=UnitRules.ParseSections(File.ReadAllText(Path.Combine(dir,"rules","rulesmd.beta.ini")));
        WeatherEvents.Apply(sections);
        Config("[Weather.Tornado]\nTravel=0\nRiseSeconds=.2");
        var rule=WeatherEvents.Find(WeatherType.Tornado)!.Impact;
        var inf=sections["Weather.Weight.Infantry"];
        var veh=sections["Weather.Weight.Vehicle"];
        var art=UnitRules.ParseSections(File.ReadAllText(Path.Combine(dir,"rules","artmd.ini")));
        var profiles=sections["NexUnitVariants"].Keys.Where(id=>
            sections.TryGetValue(id,out var fields) && fields.TryGetValue("Wildlife",out var flag) && flag=="yes")
            .ToDictionary(id=>art[sections[id]["Image"]]["Image"],id=>id,StringComparer.OrdinalIgnoreCase);
        float Animal(string key)=>WeatherEvents.AnimalWeight(key,rule,profiles[key]);
        using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(dir,"Assets","Wildlife","species.json")));
        foreach(var animal in json.RootElement.EnumerateArray())
        {
            var id=animal.GetProperty("Atlas").GetString()!;
            t.Check(profiles.TryGetValue(id,out var type) && inf.ContainsKey(type) && Animal(id)>0,"已配置野生动物受风重量 "+id);
        }
        // 生产目录之外还包括地图角色、舰载变体、阵营共用操作入口的不同型号。
        var roster=OriginalUnits.Compose(File.ReadAllText(Path.Combine(dir,"rules","OriginalUnits.beta.ini")),
            File.ReadAllText(Path.Combine(dir,"rules","rulesmd.beta.ini")));
        foreach(var actor in roster.Entries)
        {
            var group=actor.Family=="InfantryTypes" ? inf : veh;
            t.Check(group.TryGetValue(actor.Type,out var raw) && float.TryParse(raw,
                System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float value)
                && value is >=.01f and <=128f,"已显式设置 Beta 型号抗风重量 "+actor.Type);
        }
        t.Check(inf.Count+veh.Count==roster.Entries.Count && rule.CrashTypes.All(id=>veh.ContainsKey(id)),
            "抗风配置与 Beta 型号一一对应，摔爆清单只含登记车型");
        foreach(var field in typeof(ProductCatalog).GetFields())
            if(field.IsLiteral && field.Name.EndsWith("Type") && field.GetRawConstantValue() is string type)
                t.Check((UnitCatalog.IsInfantry(type)?inf:veh).ContainsKey(type),"已配置生产单位受风重量 "+type);
        t.Check(!inf.Keys.Intersect(veh.Keys,StringComparer.OrdinalIgnoreCase).Any(),"步兵与车辆重量键不重叠");

        var dog=world.Spawn("adog",0,2,2,2);
        var gi=world.Spawn("gi",0,2,6,2);
        var tesla=world.Spawn("shk",0,2,10,2);
        var tank=world.Spawn("gtnk",0,2,14,2);
        var heavy=world.Spawn("mtnk",0,2,18,2);
        float Weight(Unit u)=>WeatherEvents.UnitWeight(u,rule);
        t.Check(Weight(dog)<Weight(gi) && Weight(gi)<Weight(tesla) && Weight(tesla)<Weight(tank) &&
            Weight(tank)<Weight(heavy) && Weight(tank)==3.5f,"装备与车体的抗风重量顺序");
        var rhino=world.SpawnProfile("htnk",0,6,2,2);
        rhino.ConfigureSizeAndWeight(3,3.5f);
        t.Check(Weight(rhino)==4.5f && Weight(heavy)==8.2f && Weight(tank)<=rule.CrashWeight &&
            Weight(rhino)<=rule.CrashWeight && Weight(heavy)>rule.LiftWeight && rule.RandomLanding,
            "原版基础重量相同时仍可分开灰熊、犀牛和天启");
        t.Check(Weight(world.SpawnProfile("harv",0,6,6,2))==6.15f &&
            Weight(world.SpawnProfile("warminer",0,6,10,2))==6.8f,"共享采矿操作的两种单位读取实际型号的抗风值");
        t.Check(Animal("Frog")<Animal("RedFox") && Animal("RedFox")<Animal("Reindeer") &&
            Animal("Reindeer")<Animal("Bison"),"动物重量按物种分档");
        Advance(world,25);
        var field0=world.Vortex;
        bool Lift(float load)=>VortexFlight.CanLift(field0,0,load);
        t.Check(Lift(Weight(gi)) && Lift(Weight(tank)) && !Lift(Weight(heavy)) && !Lift(Animal("Bison")),
            "满强度风眼卷起步兵和中型车，重坦和野牛不离地");
        var position=field0.Center+Vector2.UnitX*.8f;
        var priorSpeed=float.MaxValue;
        var priorSlip=float.MaxValue;
        foreach(float load in new[]{.01f,.06f,.17f,.34f,.49f,.68f,.72f,1,1.08f,2,3.5f,4.5f,8.2f,26,128})
        {
            var slip=new VortexSlip();
            float distance=slip.Step(field0,position,Tick,load,true).Length();
            float speed=field0.GroundFlow(position,load).Length();
            t.Check(speed>0 && speed<priorSpeed && distance>0 && distance<priorSlip,"地面流速和起步位移随重量递减 "+load);
            priorSpeed=speed;priorSlip=distance;
        }
        float h=float.MaxValue,range=float.MaxValue;
        foreach(float load in new[]{.1f,.6f,1.1f,2,3.5f,4.5f})
        {
            var flight=new VortexFlight(field0,position,load);
            for(int i=0;i<132;i++)flight.Step(field0,Tick);
            flight.Release();
            float d=Vector2.Distance(flight.Position,flight.Target);
            t.Check(flight.Height<h && d<range,"同一阶段卷升高度和甩出距离递减 "+load);
            h=flight.Height;range=d;
        }
        var original=(tank.CargoSize,tank.Weight);
        Config("[Weather.Weight.Vehicle]\ngtnk=9\n[Weather.Weight.Infantry]\nGI=8\n[Weather.Weight.Animal]\nBISON=.11\nFrog=-5");
        Config("[Weather.Weight.Vehicle]\nGTNK=Infinity\n[Weather.Weight.Animal]\nBison=NaN\nSikaDoe=999");
        t.Check(!Lift(Weight(gi)) && !Lift(Weight(tank)) && Lift(Animal("Bison")) &&
            Animal("Frog")==.01f && Animal("SikaDoe")==128 && Weight(tank)==9,"重量覆盖、限幅、非有限值回退生效");
        t.Check((tank.CargoSize,tank.Weight)==original,"天气规则不改爆炸吨位与运输占位");
        Config("[Weather.Weight.Vehicle]\ngtnk=default\n[Weather.Weight.Infantry]\ngi=default");
        t.Check(Weight(tank)==tank.Weight && Weight(gi)==rule.InfantryWeight,"显式还原原单位及类别重量");
        WeatherEvents.Reset();
        t.Check(Animal("Bison")==rule.AnimalWeight && Weight(heavy)==heavy.Weight,"重开后清除重量覆盖");

        (float Move,float Lean) Sim(float weight)
        {
            var w=Scene(WeatherType.Tornado,"LiftWeight=0");
            Config(FormattableString.Invariant($"[Weather.Weight.Infantry]\ngi={weight}"));
            var u=w.Spawn("gi",0,18.5f,16.5f,1);
            Advance(w,19);
            return (Vector2.Distance(new(u.X,u.Y),new(18.5f,16.5f)),MathF.Abs(u.VortexLean));
        }
        var light=Sim(.35f);
        var normal=Sim(.72f);
        var armor=Sim(1.32f);
        t.Check(light.Move>normal.Move && normal.Move>armor.Move && armor.Move>0 && light.Lean>normal.Lean &&
            normal.Lean>armor.Lean,"只改 INI 能改变同一个单位的实测侧移、侧倾");
    }

    private static void WindFire(TestRunner t)
    {
        // 关掉捕获必死时，验证独立的持续灼伤、无敌和死亡原因仍按原流程生效。
        var w=Scene(WeatherType.FireWhirl,"FatalInfantry=no");
        var soldier=w.Spawn("gi",0,16.5f,16.5f,0,25);
        int deaths=0;
        bool sawBurn=false;
        float deathHeight=0;
        for(int i=0;i<150;i++)
        {
            w.Update(Tick);
            sawBurn|=soldier.LiftedByVortex && soldier.VortexHeight>0 && soldier.VortexFire>0;
            foreach(var hit in w.VortexImpacts)
                if(hit.Kind==VortexContact.Ash)deathHeight=hit.Height;
            deaths+=w.VortexImpacts.Count(h=>h.Kind==VortexContact.Ash && h.Object==soldier.Id);
        }
        t.Check(sawBurn && deathHeight>12 && deaths==1 && soldier.IsDead && soldier.ReducedToAsh && soldier.DyingTime==0 &&
            !w.Units.Contains(soldier) && w.UnitsLost(0)==1,"步兵在空中着火，保持实际高度化灰一次，不倒地、不留尸体，正常计损");
        w=Scene(WeatherType.FireWhirl,"BurnToAsh=no\nAirBurnOnly=no\nLiftWeight=0");
        soldier=w.Spawn("gi",0,16.5f,16.5f,0,15);
        Advance(w,18);
        t.Check(soldier.State==UnitState.Dying && !soldier.ReducedToAsh,"化灰开关关闭时走通常步兵死亡流程");
        w=Scene(WeatherType.FireWhirl,"FatalInfantry=no");
        var guard=w.Spawn("gi",0,16.5f,16.5f,0,20);
        guard.IsInvulnerable=true;
        Advance(w,70);
        t.Check(guard.Hp==20 && guard.LiftedByVortex && !guard.ReducedToAsh,"火区不绕过无敌和血量判定");
        guard.IsInvulnerable=false;
        w.DamageUnit(guard,50);
        t.Check(guard.State==UnitState.Dying && !guard.ReducedToAsh,"有余火时其他死因不误判为化灰");

        w=Scene(WeatherType.FireWhirl);
        Advance(w,35);
        var flight=new VortexFlight(w.Vortex,w.Vortex.Center,.05f);
        VortexHeat animal=default;
        float harm=0;
        for(int i=0;i<150 && harm<28;i++)
        {
            harm+=animal.AdvanceLiving(w.Vortex,1,Tick,flight);
            flight.Step(w.Vortex,Tick);
            w.Update(Tick);
        }
        t.Check(harm>=28 && flight.Height>25 && !flight.Falling && animal.AshOnDeath,
            "动物卷起后才能灼伤，低血量动物也在高空化灰");
        animal=default;
        t.Check(animal.AdvanceLiving(w.Vortex,1,Tick,null)==0 && !animal.Active,
            "未进上升气流的动物不会在地面提前烧死");

        w=Scene(WeatherType.FireWhirl,"VehicleBurnSeconds=.55\nVehicleContactDPS=20\nBurnDPS=16");
        var car=w.Spawn("fv",0,16.5f,16.5f,1,500);
        Advance(w,20);
        t.Check(car.VortexFire>0 && !car.LiftedByVortex && car.Hp<500,"轻车只着火，火龙卷不再将它卷起");
        float hp=car.Hp;
        Advance(w,80);
        t.Check(car.VortexFire==0 && car.Hp<hp,"停在火区会受热，车火按第一次点燃计时且不永久续火");
        hp=car.Hp;
        w.SetWeather(WeatherType.Clear,0);w.Weather.SnapToTarget();
        Advance(w,40);
        t.Check(car.VortexFire==0 && car.Hp==hp,"已熄火再离场不会凭空续烧");
        w.SetWeather(WeatherType.FireWhirl,1);w.Weather.SnapToTarget();
        w.Vortex.RequestSite(w,WeatherType.FireWhirl,new(car.X,car.Y));
        Advance(w,16);
        hp=car.Hp;
        w.SetWeather(WeatherType.Clear,0);w.Weather.SnapToTarget();
        Advance(w,6);
        t.Check(car.Hp<hp && car.VortexFire>0,"重新接触可再次点燃，提前离开受剩余燃烧伤害");
        Advance(w,50);
        hp=car.Hp;Advance(w,80);
        t.Check(car.Hp==hp && car.VortexFire==0,"燃烧结束后停止余火伤害");
        w=Scene(WeatherType.FireWhirl,"VehicleBurnSeconds=0");
        car=w.Spawn("fv",0,16.5f,16.5f,0,500);
        Advance(w,40);
        t.Check(car.VortexFire==0 && car.Hp<500,"车火持续时间可置零，保留接触伤害");
        w=Scene(WeatherType.FireWhirl);
        car=w.Spawn("gtnk",0,16.5f,16.5f,0,12);
        Advance(w,20);
        t.Check(car.IsDead && !car.ReducedToAsh,"载具火焰致死保留正常车辆死亡流程");
    }

    private static void WindPlants(TestRunner t)
    {
        WeatherEvents.Reset();
        var rule=WeatherEvents.Find(WeatherType.Tornado)!.Impact;
        var tree=new Windfall(Vector2.UnitX,72,12,.35f,rule);
        for(int i=0;i<23;i++)tree.Step(Tick,.35f);
        float speed=tree.Speed;
        for(int i=0;i<20;i++)tree.Step(Tick,.35f);
        t.Check(tree.Speed>speed && tree.ImpactAt<0 && tree.PullAt<0,"倒树受重力矩加速，树根固定");
        for(int i=0;i<180;i++)tree.Step(Tick,.35f);
        t.Check(tree.Still && tree.Angle==tree.Stop && tree.Speed==0 && tree.ImpactAt>0 &&
            MathF.Abs(tree.Projected.Y*72+12)<.01f,"触地后停止，坡高和树冠厚度收进接触角");
        var pose=tree.Projected;
        tree.Step(10,1);
        t.Check(tree.Projected==pose && tree.PullAt<0,"倒地后不会被追来的风重新卷走");
        var broken=new Windfall(Vector2.UnitX,72,12,.92f,rule);
        var quick=new Windfall(Vector2.UnitX,72,12,.92f,rule);
        for(int i=0;i<90;i++){broken.Step(Tick,1);if(i%2==0)quick.Step(Tick*2,1);}
        t.Check(broken.PullAt>0 && broken.ImpactAt<0 && MathF.Abs(broken.PullAt-quick.PullAt)<.0001f,
            "强风先倾后卷起，固定子步的断裂时刻一致");
        Config("[Weather.Tornado]\nWoodPieces=0\n[Weather.TreeFall]\nBounce=0\nGravity=450\nRestSeconds=15");
        var altered=new Windfall(Vector2.UnitX,72,12,.99f,WeatherEvents.Find(WeatherType.Tornado)!.Impact);
        altered.Step(2,1);
        t.Check(altered.PullAt<0 && altered.Still && altered.ImpactAt>0 && altered.ImpactAt<tree.ImpactAt &&
            WeatherEvents.TreeFall.RestSeconds==15,"折断数量、重力、回弹和停留时间可配");
        foreach(var weather in new[]{WeatherType.Tornado,WeatherType.DustDevil,WeatherType.FireWhirl})
        foreach(bool treeType in new[]{false,true})
        {
            var w=Scene(weather);
            Advance(w,16);
            var air=new PlantFlight(w.Vortex,w.Vortex.Center+Vector2.UnitX*.46f,treeType);
            bool intact=false,split=false,done=false,finite=true;
            float lowest=float.MaxValue;
            for(int i=0;i<240 && !done;i++)
            {
                w.Update(Tick);
                done=air.Step(w.Vortex,Tick);
                if(!air.Split && air.Flight.Height>2)intact=true;
                if(air.Split && air.Alpha>0)
                {
                    split=true;
                    lowest=MathF.Min(air.Flight.Height,lowest);
                    var offset=air.Offset(.6f,-.9f);
                    finite&=float.IsFinite(offset.X+offset.Y);
                }
            }
            t.Check(finite && intact && split && air.SplitHeight>=air.Rule.BreakHeight*air.Flight.HeightLimit &&
                lowest>0 && done && air.Flight.Height>0,weather+" 整株先离地再分解，碎片消失时仍在空中 "+treeType);
        }
    }

    private static void WindCrash(TestRunner t)
    {
        (Unit Unit,int Lift,int Drop,int Explosions,float Peak,bool Premature,int Losses) Run(string type,
            float mass,string cfg="",bool invincible=false,bool calm=false)
        {
            var w=Scene(WeatherType.Tornado,Face("Nose")+cfg);
            var u=w.Spawn(type,0,16.5f,16.5f,1,400);
            u.ConfigureSizeAndWeight(2,mass);
            u.IsInvulnerable=invincible;
            int lift=0,drop=0;
            bool premature=false;
            float peak=0;
            var ids=new System.Collections.Generic.HashSet<int>();
            for(int i=0;i<260;i++)
            {
                if(calm && i==55){w.SetWeather(WeatherType.Clear,0);w.Weather.SnapToTarget();}
                w.Update(Tick);
                peak=MathF.Max(peak,u.VortexHeight);
                lift+=w.VortexImpacts.Count(e=>e.Kind==VortexContact.Lift);
                drop+=w.VortexImpacts.Count(e=>e.Kind==VortexContact.Drop);
                foreach(var e in w.Effects)
                    if(e.Kind==EffectKind.Explosion && MathF.Abs(e.X-u.X)<.01f && MathF.Abs(e.Y-u.Y)<.01f)
                        ids.Add(e.Id);
                premature|=drop==0 && (u.IsDead || ids.Count>0);
            }
            return (u,lift,drop,ids.Count,peak,premature,w.UnitsLost(0));
        }

        foreach(var tank in new[]{"gtnk","robo","mirage"})
        {
            var r=Run(tank,3.5f);
            t.Check(r.Lift==1 && r.Drop==1 && r.Peak>24 && !r.Premature && r.Explosions==1 && r.Losses==1 &&
                r.Unit.IsDead && r.Unit.LethalHit?.Origin.Cause==DeathCause.VortexImpact,"轻坦车头先触地仅摔爆一次 "+tank);
        }
        foreach(bool allow in new[]{false,true})
        {
            var w=Scene(WeatherType.Tornado,"MoveDisabled="+(allow?"yes":"no"));
            var stopped=w.Spawn("robo",0,16.5f,16.5f,1,400);
            stopped.Disabled=true;
            Advance(w,55);
            t.Check(stopped.Disabled && stopped.LiftedByVortex==allow,
                "停机履带受风开关不改变停机状态 "+allow);
        }
        var heavy=Run("htnk",4.5f,"CrashWeight=3.5");
        t.Check(heavy.Lift==1 && heavy.Drop==1 && heavy.Unit.Hp is >0 and <400 && heavy.Explosions==0,
            "自定义重量上限仍可豁免重坦");
        t.Check(Run("gtnk",3.51f,"CrashWeight=3.5").Unit.Hp>0 && Run("gtnk",3,"CrashWeight=0").Unit.Hp>0 &&
            Run("gtnk",3,"CrashHeight=300").Unit.Hp>0 && Run("gtnk",3,"CrashTypes=robo").Unit.Hp>0,
            "摔爆重量、开关、抛出高度、车型名单均可独立配置");
        var soldier=Run("gi",.65f);
        t.Check(soldier.Unit.LostInVortex && soldier.Lift==1 && soldier.Drop==0 &&
            soldier.Explosions==0 && soldier.Losses==1,"步兵卷入即阵亡，不使用坦克的触地爆炸");
        t.Check(!Run("fv",2).Unit.IsDead && !Run("car",1.4f).Unit.IsDead &&
            !Run("gi",.65f,"FatalInfantry=no").Unit.IsDead && Run("htnk",4.5f).Unit.IsDead,
            "运输车、民用车和关闭必死的步兵不误判，重坦车头着地仍摔爆");
        var early=Run("gtnk",3.5f,calm:true);
        var safe=Run("gtnk",3.5f,invincible:true);
        t.Check(!early.Unit.IsDead && early.Drop==1 && early.Explosions==0 && safe.Unit.Hp==400 &&
            safe.Explosions==0,"中途消散只按实际落差结算，摔爆不绕过无敌");
    }
}
#endif
