#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static partial class VortexInteractionTests
{
    private static Unit Flying(GameWorld w,bool rotor=false,float hp=400,float altitude=3,float weight=3)
    {
        var u=w.Spawn(rotor ? "shad" : "orca",0,16.5f,16.5f,3,hp);
        u.ConfigureAircraft(altitude,3,2);
        u.ConfigureHelicopter(rotor);
        u.ConfigureSizeAndWeight(2,weight);
        u.TakeOff();
        for(int i=0;i<360;i++)u.Update(Tick);
        u.SetPosition(16.5f,16.5f);
        u.MoveTo(28,16);
        return u;
    }

    private static void WindAircraft(TestRunner t)
    {
        foreach(var type in new[]{WeatherType.Tornado,WeatherType.DustDevil,WeatherType.FireWhirl,WeatherType.Waterspout})
        foreach(bool rotor in new[]{false,true})
        {
            bool fire=type==WeatherType.FireWhirl;
            // 直升机取 0% 验证失败分支，固定翼即使取 100% 也不能复飞。
            var w=Scene(type,rotor ? "HelicopterRecoveryChance=0" : "HelicopterRecoveryChance=100",type==WeatherType.Waterspout);
            Advance(w,24);
            var u=Flying(w,rotor);
            string title=$"{type} {u.Type}";
            float entry=u.Altitude,high=entry,tilt=0,travel=0;
            int lifts=0,ejects=0,drops=0,heating=0;
            bool airborne=true,correct=true,alive=true;
            for(int k=0;k<260;k++)
            {
                var p=new Vector2(u.X,u.Y);
                float before=u.Hp;
                w.Update(Tick);
                foreach(var hit in w.VortexImpacts.Where(c=>c.Object==u.Id))
                {
                    if(hit.Kind==VortexContact.Lift)lifts++;
                    if(hit.Kind==VortexContact.Drop)drops++;
                    if(hit.Kind==VortexContact.Eject)
                    {
                        ejects++;
                        correct&=hit.FatalCapture && hit.Source==type;
                    }
                }
                if(ejects>0)break;
                airborne&=u.Suspended && u.LiftedByVortex && u.IsAirborne;
                alive&=!u.IsDead && u.Hp>0;
                if(u.Hp<before && u.VortexFire>0)heating++;
                if(!fire)correct&=u.Hp==400 && u.VortexFire==0;
                high=Math.Max(high,u.Altitude);
                tilt=Math.Max(tilt,Math.Abs(u.BankAngle)+Math.Abs(u.PitchAngle));
                travel+=Vector2.Distance(p,new(u.X,u.Y));
            }
            t.Check(lifts==1 && ejects==1 && drops==0 && airborne && alive && !u.LiftedByVortex,
                $"{title} 只卷入和甩出一次，不走地面落地流程 {lifts}/{ejects}/{drops} {airborne}/{alive}");
            t.Check(tilt>.04f && high>entry+.15f && travel>1,
                $"{title} 飞行高度上继续抬升，偏转且位移 {tilt:F2}/{entry:F1}→{high:F1}/{travel:F2}");
            t.Check(correct && (fire ? heating>60 : heating==0) && u.VortexFire==0,
                $"{title} 仅在火柱内持续受伤，燃烧帧 {heating}");
            t.Check(u.IsDead && u.IsCrashing && u.HasAirframeFailure && u.Altitude>.5f &&
                u.LethalHit?.Origin.Cause==(fire ? DeathCause.FireWhirl : DeathCause.VortexImpact),
                $"{title} 抛射当步交接机体死亡动作 {u.IsDead}/{u.IsCrashing}/{u.DeathTypeId}");
            var at=new Vector2(u.X,u.Y);
            Advance(w,30);
            t.Check(u.IsCrashing && Vector2.Distance(at,new(u.X,u.Y))>.25f && !u.LiftedByVortex,
                $"{title} 失控后边甩飞边坠落，不再恢复导航或重复捕获");
            Advance(w,690);
            t.Check(u.IsDead && !u.IsCrashing && u.CrashImpactEnergy>0,
                $"{title} 随后实际撞地或入水，动能 {u.CrashImpactEnergy}");
        }

        HelicopterRecovery(t);
        CheckWindHandoff(t);
        WindTrajectory(t);
        AircraftLimits(t);
        // 通过同一架飞机验证载荷上限、天气特定开关以及高度过滤，避免不同机型初始姿态干扰。
        bool Caught(string options,float weight=3,float altitude=3)
        {
            var w=Scene(WeatherType.DustDevil,options);
            Advance(w,24);
            var u=Flying(w,altitude:altitude,weight:weight);
            Advance(w,1);
            return u.LiftedByVortex;
        }
        t.Check(Caught("AircraftWeightLimit=6",2) && !Caught("AircraftWeightLimit=6",8),
            "风柱不能卷入超出升力上限的重型机");
        t.Check(!Caught("[Weather.Weight.Vehicle]\norca=20") && Caught("[Weather.Weight.Vehicle]\norca=2",20),
            "飞行器优先使用机型的天气重量");
        t.Check(!Caught("Aircraft=no") && !Caught("AircraftRadius=0") && !Caught("Height=100",altitude:5),
            "可分别关闭飞机卷吸，超过柱顶的飞机正常穿越");
        foreach(bool fire in new[]{false,true})
        {
            var w=Scene(fire ? WeatherType.FireWhirl : WeatherType.DustDevil);
            Advance(w,24);
            var u=Flying(w,hp:12);
            Advance(w,32);
            t.Check(u.LiftedByVortex && u.Hp==(fire ? 1 : 12),"低血量飞机由火柱烧至临界后仍被甩出");
            w.SetWeather(WeatherType.Clear,0);
            w.Weather.SnapToTarget();
            Advance(w,50);
            t.Check(!u.LiftedByVortex && u.IsDead && u.IsCrashing && u.HasAirframeFailure,
                "中途转晴仍按卷入源执行脱离和坠机");
        }
    }

    private static void HelicopterRecovery(TestRunner t)
    {
        foreach(var (type,chance) in new[]{
            (WeatherType.Tornado,25),(WeatherType.DustDevil,60),
            (WeatherType.FireWhirl,10),(WeatherType.Waterspout,50)})
        {
            // 两个极值分别由这里的直升机复飞样本和 WindAircraft 的必坠样本覆盖。
            bool sea=type==WeatherType.Waterspout;
            var w=Scene(type,"HelicopterRecoveryChance=100",sea);
            Advance(w,24);
            var u=Flying(w,rotor:true);
            float goalX=u.GoalX,goalY=u.GoalY,entry=u.Altitude;
            int ammo=u.Ammo;
            int lifts=0,ejects=0;
            for(int i=0;i<280 && ejects==0;i++)
            {
                w.Update(Tick);
                foreach(var e in w.VortexImpacts.Where(e=>e.Object==u.Id))
                {
                    if(e.Kind==VortexContact.Lift)lifts++;
                    if(e.Kind==VortexContact.Eject && !e.FatalCapture && e.Source==type)ejects++;
                }
            }
            float expected=type==WeatherType.FireWhirl ? 400-48*2.35f : 400;
            t.Check(lifts==1 && ejects==1 && !u.IsDead && !u.IsCrashing && !u.LiftedByVortex &&
                u.IsAirborne && Math.Abs(u.Hp-expected)<.005f && u.VortexFire==0 && u.Ammo==ammo &&
                Math.Abs(u.PitchAngle)+Math.Abs(u.BankAngle)<.01f && Math.Abs(u.Altitude-entry)<.01f,
                $"{type} 直升机拉平后保留弹药和已受伤害，生命 {u.Hp:F2}，卷入与脱离 {lifts}/{ejects}");
            var goal=new Vector2(goalX,goalY);
            float remaining=Vector2.Distance(goal,new(u.X,u.Y));
            Advance(w,40);
            t.Check(!u.LiftedByVortex && u.IsAirborne && u.GoalX==goalX && u.GoalY==goalY &&
                Vector2.Distance(goal,new(u.X,u.Y))<remaining-.25f,
                $"{type} 复飞后继续接近原目的地 {u.State} {u.GoalX}/{u.GoalY}");

            // 同时卷入多架直升机，捕获后直接切天气。每架机只按原风柱抽取一次。
            w=Scene(type,"MaxLifted=64",sea);
            Advance(w,24);
            var fleet=Enumerable.Range(0,48).Select(_=>Flying(w,rotor:true)).ToArray();
            w.Update(Tick);
            bool captured=fleet.All(a=>a.LiftedByVortex);
            var expectedSafe=fleet.Where(a=>(a.VortexSample(w.Vortex.Generation,w.MatchSeconds)>>9)*
                (100d/8388608)<chance).Select(a=>a.Id).ToHashSet();
            w.SetWeather(WeatherType.Clear,0);
            w.Weather.SnapToTarget();
            Advance(w,52);
            var survived=fleet.Where(a=>!a.IsDead).Select(a=>a.Id).ToHashSet();
            t.Check(captured && expectedSafe.Count>0 && expectedSafe.Count<fleet.Length &&
                survived.SetEquals(expectedSafe) && fleet.All(a=>!a.LiftedByVortex && (a.IsDead ? a.IsCrashing : a.IsAirborne)),
                $"{type} 默认复飞率 {chance}%，风柱消失不重抽，预期 {expectedSafe.Count} 实际 {survived.Count}");
        }

        // 同一架飞机真正重入时才重新判定，保持冷却与天气切换相互独立。
        var world=Scene(WeatherType.DustDevil,"HelicopterRecoveryChance=100\nLiftCooldown=0");
        Advance(world,24);
        var heli=Flying(world,rotor:true);
        Advance(world,10);
        Config("[Weather.DustDevil]\nHelicopterRecoveryChance=0");
        world.SetWeather(WeatherType.Clear,0);
        world.Weather.SnapToTarget();
        Advance(world,50);
        bool first=!heli.IsDead && !heli.LiftedByVortex;
        world.SetWeather(WeatherType.DustDevil,1);
        world.Weather.SnapToTarget();
        world.Vortex.RequestSite(world,WeatherType.DustDevil,new(16.5f,16.5f));
        heli.SetPosition(16.5f,16.5f);
        Advance(world,100);
        t.Check(first && heli.IsDead && heli.IsCrashing,
            "修改配置不改变已卷入的复飞结果，同一架直升机再次卷入时使用新概率");
    }

    private static void CheckWindHandoff(TestRunner t)
    {
        // 覆盖现有全部固定翼死亡动作，尤其是以绝对横滚角驱动的 F、J。
        foreach(var mode in Enum.GetValues<CrashKind>())
        {
            var w=Scene(WeatherType.Waterspout,water:true);
            Advance(w,24);
            var u=Flying(w);
            u.SetCrashPreview(mode);
            Vector3 previous=default;
            float bank=0,pitch=0,yaw=0;
            for(int i=0;i<240 && !u.IsDead;i++)
            {
                previous=new(u.X,u.Y,u.Altitude);
                bank=-u.BankAngle;
                pitch=u.PitchAngle;
                yaw=u.BodyAngle;
                w.Update(Tick);
            }
            string id=FlightCrashSystem.Codes[(int)mode].ToString();
            var actual=new Vector3(u.X,u.Y,u.Altitude);
            var velocity=(actual-previous)/Tick;
            float turn=MathF.IEEERemainder(u.BodyAngle-yaw,MathF.Tau);
            var spin=new Vector3(u.CrashRoll-bank,u.PitchAngle-pitch,turn);
            t.Check(u.IsCrashing && u.HasAirframeFailure && u.DeathTypeId==id && u.CrashParticles.Count>0 &&
                Vector3.Distance(actual,u.DeathPosition)<.001f && Vector3.Distance(u.FailureVelocity,velocity)<.001f,
                $"死亡动作 {id} 从最后的机体位置和实测速度启动 {u.DeathTypeId}/{velocity}/{u.FailureVelocity}");
            var angles=new Vector3(u.CrashRoll,u.PitchAngle,u.BodyAngle);
            w.Update(Tick);
            var next=new Vector3(u.CrashRoll,u.PitchAngle,u.BodyAngle)-angles;
            next.Z=MathF.IEEERemainder(next.Z,MathF.Tau);
            t.Check(Vector3.Distance(spin,next)<.025f && Vector3.Distance(u.FailureVelocity,velocity)<.35f,
                $"死亡动作 {id} 首帧无横滚重置、偏航反转或速度跳变 {spin} → {next}");
            Advance(w,720);
            t.Check(u.IsDead && !u.IsCrashing && u.CrashImpactEnergy>0,
                $"死亡动作 {id} 完整播放至碰撞 {u.CrashImpactEnergy:F2}");
        }

        // 对比同一初始状态的有风与无残余风。前一刻位置和速度应一致，随后的轨迹和转动才有差异。
        static (Vector3 Entry,Vector3 Speed,Vector3 End,Vector3 Angles) Throw(string settings)
        {
            var world=Scene(WeatherType.DustDevil,"AircraftEjectSeconds=.45\n"+settings);
            Advance(world,24);
            var unit=Flying(world);
            unit.SetCrashPreview(CrashKind.Glide);
            for(int i=0;i<180 && !unit.IsCrashing;i++)world.Update(Tick);
            var at=unit.DeathPosition;
            var velocity=unit.FailureVelocity;
            Advance(world,27);
            return(at,velocity,new(unit.X,unit.Y,unit.Altitude),new(unit.CrashRoll,unit.PitchAngle,unit.BodyAngle));
        }
        var calm=Throw("AircraftEjectSpeed=0\nAircraftEjectSpin=0");
        var wind=Throw("AircraftEjectSpeed=6\nAircraftEjectSpin=3");
        var radial=Throw("AircraftEjectSpeed=6\nAircraftEjectSpin=3\nAircraftEjectAngle=90");
        t.Check(calm.Entry==wind.Entry && calm.Speed==wind.Speed &&
            Vector3.Distance(calm.End,wind.End)>.32f && Vector3.Distance(calm.Angles,wind.Angles)>.1f &&
            Vector3.Distance(radial.End,wind.End)>.2f,
            "离柱瞬间保留原动量，残余风速、方向和扭矩由气象配置分别控制");
    }

    private static void WindTrajectory(TestRunner t)
    {
        // 使用相同机型和死亡动作，比较实际的脱离速度、过顶点和后续航迹。
        static (Vector3 Release,Vector3 Velocity,float Crest,Vector3 After,bool Water) Measure(int hz,string setup="")
        {
            // 完整的惯性滑翔可能超过 16 格，留出两侧水域，防止飞到场外后被按陆地处理。
            WeatherEvents.Reset();
            Config("[Weather.Waterspout]\nRiseSeconds=.2\nTravel=0\n"+setup);
            var w=new GameWorld(100,100);
            w.FillTerrain(0,0,100,100,TerrainType.Water);
            w.SetWeather(WeatherType.Waterspout,1);
            w.Weather.SnapToTarget();
            if(!w.Vortex.RequestSite(w,WeatherType.Waterspout,new(50.5f,50.5f)))throw new Exception("海龙卷选点");
            Advance(w,24);
            var u=Flying(w);
            u.SetPosition(50.5f,50.5f);
            u.MoveTo(62,50);
            u.SetCrashPreview(CrashKind.Skip);
            float dt=1f/hz;
            for(int i=0;i<4*hz && !u.IsDead;i++)w.Update(dt);
            Vector3 origin=new(u.X,u.Y,u.Altitude);
            var v=u.FailureVelocity;
            float crest=0;
            Vector3 after=default;
            for(int i=0;i<hz*2 && u.IsCrashing;i++)
            {
                w.Update(dt);
                if(i+1==hz)after=new(u.X,u.Y,u.Altitude);
                crest=MathF.Max(crest,u.Altitude-origin.Z);
            }
            bool falling=u.Altitude<origin.Z+crest && u.FailureVelocity.Z<0;
            for(int i=0;i<hz*12 && u.IsCrashing;i++)w.Update(dt);
            return(origin,v,falling ? crest : 0,after,u.CrashInWater && u.IsDead && !u.IsCrashing && u.CrashImpactEnergy>0);
        }
        var normal=Measure(60);
        foreach(int hz in new[]{30,60,120})
        {
            var m=hz==60 ? normal : Measure(hz);
            float startError=Vector3.Distance(m.Release,normal.Release);
            float flightError=Vector3.Distance(m.After,normal.After);
            t.Check(m.Water && m.Velocity.Z>0 && m.Crest>.025f && m.After!=default,
                $"{hz} Hz 海龙卷甩出后先惯性上冲再下坠入水 {m.Velocity.Z:F3}/{m.Crest:F3}/{m.After.Z-m.Release.Z:F3}/{m.Water}");
            t.Check(startError<.35f && flightError<.7f,
                $"{hz} Hz 甩出点与其后一秒的轨迹接近 60 Hz，偏差 {startError:F3}/{flightError:F3} 格");
        }
        var late=Measure(60,"AircraftClimbFraction=0");
        var loose=Measure(60,"AircraftPullSpeed=0\nAircraftEyeFraction=.2\nAircraftResponseSeconds=.4");
        t.Check(late.Release.Z<normal.Release.Z-.25f && late.Crest>0 &&
            Vector3.Distance(loose.Release,normal.Release)>.25f,
            $"INI 可分别改变前段上升比例和风眼内轨迹 {normal.Release} → {late.Release}/{loose.Release}");
    }

    private sealed class RaisedFlightTerrain : IFlightTerrain
    {
        public (float Surface,float Minimum) Sample(float x,float y) => (4,6);
        public bool CanLand(float x,float y) => false;
    }

    private static void AircraftLimits(TestRunner t)
    {
        {
            var w=Scene(WeatherType.DustDevil);
            Advance(w,24);
            var u=Flying(w);
            w.Update(Tick);
            w.SetFlightTerrain(new RaisedFlightTerrain());
            Advance(w,2);
            t.Check(u.LiftedByVortex && u.Altitude==6 && w.UnitMotionPosition(u).Z==u.Altitude &&
                MathF.Abs(u.RenderWindHeight(.5f)-u.Altitude*AlliedPresentation.Active.CellPixels)<.001f,
                "避障升高时机体、弹道碰撞和卷尘共用实际航高");
        }
        foreach(int hz in new[]{30,60,120})
        {
            const float dps=48,seconds=2.35f;
            var w=Scene(WeatherType.FireWhirl);
            Advance(w,24);
            var u=Flying(w,hp:150);
            float dt=1f/hz;
            var p=new Vector2(u.X,u.Y);
            w.Update(dt);
            t.Check(u.LiftedByVortex && Vector2.Distance(p,new(u.X,u.Y))<=u.Speed*dt+.001f,
                $"{hz} Hz 捕获当步不重复移动");
            for(int i=0;i<hz*4 && u.LiftedByVortex && u.VortexFire==0;i++)w.Update(dt);
            for(int i=0;i<hz*4 && u.VortexFire>0;i++)w.Update(dt);
            t.Check(!u.LiftedByVortex && u.IsCrashing && MathF.Abs(u.HpBeforeLastHit-(150-dps*seconds))<.005f,
                $"{hz} Hz 火柱按实际接触时长灼伤，甩出前剩 {u.HpBeforeLastHit:F3}");
        }

        {
            var w=Scene(WeatherType.FireWhirl,
                "CarrySeconds=0.5\nAircraftDPS=20\nAircraftBurnFloor=7\nAircraftCrash=no\nAircraftEjectSeconds=.2");
            Advance(w,24);
            var u=Flying(w,hp:12);
            Advance(w,50);
            t.Check(!u.LiftedByVortex && !u.IsDead && u.Hp==7 && u.IsAirborne && u.VortexFire==0,
                "INI 改变火柱的灼伤下限、卷吸时长、甩出时长和结局");
            u.SetPosition(16.5f,16.5f);
            Advance(w,1);
            t.Check(!u.LiftedByVortex && u.Hp==7,"刚恢复飞行的飞机不被同一风柱立刻卷回");
        }
        {
            var w=Scene(WeatherType.Tornado);
            Advance(w,24);
            var u=Flying(w);
            u.IsInvulnerable=true;
            Advance(w,24);
            t.Check(u.LiftedByVortex && u.Hp==400,"无敌机体卷入时保留机体和姿态");
            w.SetWeather(WeatherType.DustDevil,1);
            w.Weather.SnapToTarget();
            Advance(w,36);
            t.Check(!u.LiftedByVortex && u.IsCrashing && u.LethalHit?.Origin.Cause==DeathCause.VortexImpact,
                "致命风柱被替换时，已卷入的飞机仍按原风柱结果坠机");
        }
        {
            var w=Scene(WeatherType.Waterspout,"SurfaceShips=no",true);
            Advance(w,24);
            var carrier=w.Spawn(ProductCatalog.CarrierType,Scenario.PlayerOwner,16.5f,16.5f,1);
            var parked=w.SpawnParkedAircraft(ProductCatalog.CarrierIntruderType,carrier);
            Advance(w,36);
            t.Check(parked is {IsDockedOnCarrier:true,LiftedByVortex:false,IsDead:false},
                "海龙卷不卷走停在航母甲板上的机体");
        }
        {
            var w=Scene(WeatherType.FireWhirl);
            var def=BuildingCatalog.Get(BuildingCatalog.Airfield);
            var field=w.PlaceStructure(BuildingCatalog.Airfield,Scenario.PlayerOwner,15,15,def.Width,def.Height,0,true)!;
            var parked=w.SpawnParkedAircraft(ProductCatalog.IntruderType,field);
            Advance(w,45);
            t.Check(parked is {IsAirborne:false,LiftedByVortex:false,IsDead:false} && parked.Hp==parked.MaxHp,
                "留在机场的飞机不会被卷入或烧伤");
        }
        {
            var w=Scene(WeatherType.Tornado,"MaxLifted=1");
            Advance(w,24);
            var u=Flying(w);
            var v=Flying(w,rotor:true);
            var far=Flying(w,weight:8);
            far.SetPosition(2,2);
            w.Update(Tick);
            t.Check(u.LiftedByVortex && !v.LiftedByVortex && !far.LiftedByVortex,
                "飞行器遵守风柱名额上限");
            w.DamageUnit(u,u.Hp,null,new DamageOrigin(DeathCause.FireWhirl));
            Advance(w,1);
            t.Check(u.IsCrashing && !u.LiftedByVortex && v.LiftedByVortex &&
                !w.VortexImpacts.Any(i=>i.Kind==VortexContact.Eject && i.Object==u.Id),
                "途中受外部致命伤不再由风柱重复击毁，释放出的名额可接收后续飞机");
        }
        {
            var w=Scene(WeatherType.Tornado);
            Advance(w,24);
            var f=w.Vortex;
            bool covers=true;
            for(int i=0;i<90;i++)
            {
                float column=f.Profile!.ColumnHeight(f.Growth);
                for(int j=0;j<=20;j++)
                {
                    var axis=f.Center+VortexField.Tiles(f.Path().At(j/20f)*column);
                    var arm=axis-f.Center;
                    Vector2 outward=arm.LengthSquared()>0 ? Vector2.Normalize(arm) : Vector2.UnitX;
                    covers&=f.NearColumn(axis+outward*(f.Profile.Impact.AircraftRadius-.001f));
                }
                covers&=!f.NearColumn(new(1,1));
                w.Update(Tick);
            }
            t.Check(covers,"远距筛选完整覆盖弯曲柱轴从根部到顶端每层的捕获边缘");
        }
    }
}
#endif
