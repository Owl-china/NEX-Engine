#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static partial class DriveTests
{
    static readonly string[] Fleet = ["dest","aegis","dred","carrier","hyd","vlad","cdest","cruise","tug"];
    static readonly string[] Cushions = ["robo","lcrf","sapc"];

    private static void FleetAndDrift(TestRunner t)
    {
        foreach(var type in Fleet)
        {
            var ship = Spawn(type);
            var p = UnitRules.Get(type)!.Drive;
            t.Check(ship.IsNaval && !ship.IsHovering && !ship.IsSubmarine &&
                p is { Acceleration:0, Braking:1.4f, Flight:null, Pivot:false, Drift:0 }, type+" 共用水面推进，保留原舵");
            Straight(t,type,0,1.4f,60);
            ship.MoveTo(75,ship.Y);RunFor(ship,60);
            ship.MoveTo(15,ship.Y);
            bool pivot = false, resumed = false;
            for(int i=0; i<600; i++)
            {
                var prev = At(ship);
                ship.Update(Tick);
                if (prev == At(ship)) pivot = true;
                else { resumed = MathF.Abs((prev.X-ship.X)/Tick-ship.Speed) < .001f; break; }
            }
            t.Check(pivot && resumed,type+" 大转向仍先转舵，转正首步全速");
        }
        foreach(var type in Cushions)
        {
            foreach(int fps in new[]{30,60,144})
            foreach(int sign in new[]{-1,1,0})
            {
                var u=Spawn(type);
                float dt=1f/fps;
                u.MoveTo(80,u.Y);
                for(int i=0;i<fps;i++)u.Update(dt);
                var corner=At(u);
                var goal=corner+(sign==0?new Vector2(-12,0):new Vector2(0,12*sign));
                u.MoveTo(goal.X,goal.Y);
                float min=float.MaxValue, dip=0, overshoot=0, pitch=0;
                for(int i=0;i<fps*12 && u.State==UnitState.Moving;i++)
                {
                    var pos=At(u);u.Update(dt);
                    if (i<fps) min=MathF.Min(min,(At(u)-pos).Length()/dt);
                    dip=MathF.Max(dip,u.DriveDip);
                    pitch=MathF.Min(pitch,u.DrivePitch);
                    overshoot=MathF.Max(overshoot,u.X-corner.X);
                }
                string sample=$"{type} {fps}Hz {sign}";
                if(fps==60 && sign>=0) Console.WriteLine($"glide {sample} min={min:F3}, carry={overshoot:F3}, dip={dip:F3}");
                t.Check(overshoot>.1f && min>u.Speed-.002f && At(u)==goal && u.State==UnitState.Idle &&
                    !u.NeedsDetour, sample+" 改令惯性过渡保持速度、收敛到终点");
                t.Check(dip>0 && dip<=Unit.HoverHeight && pitch<0 && u.DriveDip<.0001f && u.Altitude==0,
                    sample+" 压身回弹只作用于显示");
            }
            var path=Spawn(type);
            path.MoveAlong([(45.5f,40.5f),(45.5f,55.5f)]);
            bool slipped=false;
            for(int i=0;i<840 && path.State==UnitState.Moving;i++)
            {
                path.Update(Tick);
                slipped|=path.X>45.6f && path.Y>40.5f;
            }
            t.Check(slipped && At(path)==new Vector2(45.5f,55.5f),type+" 航点之间连续漂移");
            var blocked=Spawn(type);
            blocked.MoveTo(75,blocked.Y);RunFor(blocked,60);
            float wall=blocked.X;
            blocked.BlockedByUnit=(float x,float _,out Unit? b)=>{b=null;return x>wall;};
            blocked.MoveTo(wall,70);RunFor(blocked,12);
            t.Check(blocked.X==wall && blocked.Y>40.5f && blocked.DriveDip==0,type+" 拒绝穿越障碍的侧滑，仍可沿直线行进");
            blocked.Stop();
            t.Check(blocked.DriveSpeed==0 && blocked.DriveDip==0,type+" 停止清除余速");
        }
        var pursuit=Spawn("robo");
        pursuit.MoveTo(80,pursuit.Y); RunFor(pursuit,60);
        var redirect=At(pursuit);
        var enemy=new Unit(99,"htnk",1,redirect.X,redirect.Y+18,0,2000);
        pursuit.Attack(enemy);
        pursuit.Update(Tick);
        t.Check(pursuit.X>redirect.X && pursuit.Y>redirect.Y && pursuit.DriveDip>0,
            "机器人坦克从移动切换至追击时复用原速度");
        bool fired=false;
        for(int i=0;i<600 && !fired;i++)
        {
            pursuit.Update(Tick);
            fired=pursuit.TakePendingShot()!=null;
        }
        t.Check(fired,"漂移后仍能追入原射程开火");
        var custom=UnitRules.ParseSections(MotionTests.ReadBetaRules()!);
        custom["Drive.robo"]["DriftSeconds"]="0";
        custom["Drive.lcrf"]["DriftDip"]="0";
        custom["Drive.lcrf"]["DriftPitch"]="0";
        custom["Drive.dest"]["BrakeSeconds"]="0.6";
        custom["Drive.aegis"]=new(){["Enabled"]="no"};
        UnitRules.LoadFromSections(custom);
        t.Check(!Spawn("aegis").HasDrive && UnitRules.Get("dred")!.Drive?.Braking==.6f,
            "动力绑定读取共用制动，单舰禁用优先");
        foreach(var type in Cushions)
        {
            var u=Spawn(type);
            u.MoveTo(80,u.Y);RunFor(u,60);
            float x=u.X;u.MoveTo(x,70);RunFor(u,3);
            t.Check((u.X>x)==(type!="robo") && u.DriveDip==0 && u.DrivePitch==0,
                type+" 漂移和压身可独立关闭");
        }
        Ra2Game.LoadRules(null);
    }

    private static void RotorCorners(TestRunner t)
    {
        static Unit Cruise(int fps)
        {
            var u=Spawn("shad");
            u.MoveTo(85,u.Y);
            for(int i=0;i<fps*3;i++)u.Update(1f/fps);
            return u;
        }
        // A tiny sideways drift is still a visible stall. Measure both actual
        // ground speed and progress along the new order, not just (!= origin).
        foreach(int fps in new[]{30,60,144})
        {
            float dt=1f/fps;
            foreach(int angle in new[]{-90,89,90,91,135,149})
            {
                var u=Cruise(fps);
                var start=At(u);
                var axis=MotionKinematics.Forward(angle*MathF.PI/180,1);
                var goal=start+axis*15;
                u.MoveTo(goal.X,goal.Y);
                float min=u.Speed,peak=0,progress=0;
                for(int i=0;i<fps*4 && u.State==UnitState.Moving;i++)
                {
                    if(angle==91 && i%5==0)u.MoveTo(goal.X,goal.Y);
                    var before=At(u);
                    u.Update(dt);
                    float speed=Vector2.Distance(At(u),before)/dt;
                    if(i<fps/2)min=MathF.Min(min,speed);
                    if(i+1==(int)MathF.Round(.3f*fps))progress=Vector2.Dot(At(u)-start,axis);
                    peak=MathF.Max(peak,speed);
                }
                if(angle==90)Console.WriteLine($"rotor corner {fps}Hz min={min:F3} progress@0.3s={progress:F3}");
                t.Check(min>u.Speed*.98f && peak<=u.Speed+.003f && progress>(angle>91 ? .4f : 1f)
                    && At(u)==goal && u.State==UnitState.Idle && u.DriveSpeed==0,
                    $"夜鹰 {fps}Hz {angle}° 转向保持速度、沿新航向推进并停准");
            }
            foreach(int distance in new[]{1,2,4})
            {
                var u=Cruise(fps);
                var goal=At(u)+new Vector2(0,distance);
                u.MoveTo(goal.X,goal.Y);
                for(int i=0;i<fps*1.4f;i++)u.Update(dt);
                t.Check(At(u)==goal && u.State==UnitState.Idle && u.DriveSpeed==0,
                    $"夜鹰 {fps}Hz 直角改飞 {distance} 格不反复制动");
            }
        }
        var chase=Cruise(60);
        var from=At(chase);
        chase.Attack(new GameWorld(100,100).Spawn("gtnk",1,from.X,from.Y+20,0));
        RunFor(chase,18);
        t.Check(chase.IsChasing && chase.Y-from.Y>1 && chase.DriveSpeed>chase.Speed*.98f,
            "夜鹰转向追击也能保持速度");

        var trial=UnitRules.ParseSections(MotionTests.ReadBetaRules()!);
        trial["Drive.shad"]["DriftSeconds"]="0";
        UnitRules.LoadFromSections(trial);
        var instant=Cruise(60);
        var at=At(instant);
        instant.MoveTo(at.X,at.Y+15);
        instant.Update(Tick);
        t.Check(instant.X==at.X && MathF.Abs(instant.Y-at.Y-instant.Speed*Tick)<.0001f,
            "横向余速时间为零时首步沿新方向全速平移");
        Ra2Game.LoadRules(null);
    }

    private static void Reversals(TestRunner t)
    {
        Ra2Game.LoadRules(null);
        RotorCorners(t);
        foreach(string type in new[]{"shad","schp","schd","hind"})
        {
            string key="["+type.ToUpperInvariant()+"]\nFlight.HelicopterReverseAngle=150\n";
            Unit Flying(int fps)
            {
                var u=Spawn(type);u.MoveTo(85,u.Y);
                for(int i=0;i<fps*3;i++)u.Update(1f/fps);
                return u;
            }
            // Sample the shipped values before applying any override for this type.
            t.Check(UnitRules.Get(type)!.Flight is { ReversePause:.3f,ReverseBrake:-1,ReverseAngle:150 },
                type+" 默认掉头保持原制动，刹停后停顿 0.3 秒");
            foreach(int fps in new[]{30,60,144})
            {
                float dt=1f/fps;
                var u=Flying(fps);
                var p=At(u);
                u.MoveTo(10,p.Y);
                int held=0,firstStop=-1;
                var profile=UnitRules.Get(type)!.Drive;
                float stopTime=-1,resumeTime=-1;
                for(int i=0;i<fps*2;i++)
                {
                    var before=At(u);
                    float previous=u.DriveSpeed;
                    u.Update(dt);
                    // A brake or restart can take just part of a tick. Interpolate
                    // each zero-speed crossing from the observed linear velocity.
                    if(profile!=null)
                    {
                        if(previous>0 && u.DriveSpeed==0 && stopTime<0)
                            stopTime=i*dt+profile.Braking*previous/u.Speed;
                        if(previous==0 && u.DriveSpeed>0 && stopTime>=0 && resumeTime<0)
                            resumeTime=(i+1)*dt-profile.Acceleration*u.DriveSpeed/u.Speed;
                    }
                    if(At(u)!=before)continue;
                    if(firstStop<0)firstStop=i;
                    if(++held==3)u.MoveTo(10,p.Y);
                }
                float brake=profile?.Braking??0;
                float hold=profile!=null?resumeTime-stopTime:held*dt;
                if(fps==60 || profile!=null)
                    Console.WriteLine($"default reversal {type} {fps}Hz brake={(profile!=null?stopTime:firstStop*dt):F4}s hold={hold:F4}s wholeTicks={held}");
                float tolerance=profile!=null ? .0001f : dt;
                t.Check(MathF.Abs(firstStop*dt-brake)<=dt+.0001f && MathF.Abs(hold-.3f)<=tolerance &&
                    (fps!=60 || held==18) && u.X<p.X, $"{type} {fps}Hz 制动、等待分开，重复下令不延长停顿");
            }
            var chase=Flying(60);
            var enemy=new GameWorld(100,100).Spawn("gtnk",1,8,chase.Y,0);
            chase.Attack(enemy);
            int chaseHold=0;
            for(int i=0;i<100;i++)
            {
                var at=At(chase);
                chase.Update(Tick);
                if(At(chase)==at)chaseHold++;
            }
            t.Check(chase.IsChasing && chaseHold==18,type+" 追击反向时同样停顿 0.3 秒");
            UnitRules.LoadFromIni(key+"Flight.HelicopterReverseBrakeSeconds=-1\nFlight.HelicopterReversePauseSeconds=0");
            var original=Flying(60);
            float from=original.X;
            original.MoveTo(10,original.Y);
            original.Update(Tick);
            t.Check(original.X>from,type+" 零停顿只取消等待，保留原有速度变化或转头前飞");
            UnitRules.LoadFromIni(key+"Flight.HelicopterReverseBrakeSeconds=0.2\nFlight.HelicopterReversePauseSeconds=0.4");
            foreach(int fps in new[]{30,60,144})
            {
                float dt=1f/fps;
                var u=Flying(fps);
                var p=At(u);
                u.MoveTo(10,p.Y);
                int held=0;
                float heading=0;
                for(int i=0;i<fps*2;i++)
                {
                    var before=At(u);
                    if (i==fps/3) u.MoveTo(10,p.Y);
                    u.Update(dt);
                    if (before==At(u))
                    {
                        if(held==0)heading=u.BodyAngle;
                        held++;
                    }
                }
                if(fps==60)Console.WriteLine($"reverse {type} held={held*dt:F3}s, dx={u.X-p.X:F3}");
                t.Check(MathF.Abs(held*dt-.4f)<=dt+.0001f && u.X<p.X && MathF.Abs(u.BodyAngle-heading)>.01f,
                    $"{type} {fps}Hz 反向停顿一次且允许转头，重复指令不重置");
            }
            var side=Flying(60);
            side.MoveTo(side.X,80);
            int still=0;
            for(int i=0;i<60;i++){var at=At(side);side.Update(Tick);if(at==At(side))still++;}
            t.Check(still==0,type+" 直角转向不触发掉头等待");
            var cancel=Flying(60);
            cancel.MoveTo(10,cancel.Y);RunFor(cancel,20);
            var heldAt=At(cancel);
            cancel.MoveTo(85,cancel.Y);cancel.Update(Tick);
            t.Check(At(cancel)!=heldAt,type+" 新的同向指令取消掉头等待");
            cancel.Stop();
            UnitRules.LoadFromIni(key+"Flight.HelicopterReverseBrakeSeconds=0\nFlight.HelicopterReversePauseSeconds=0");
            var quick=Flying(60);
            var atStart=At(quick);
            quick.MoveTo(10,quick.Y);quick.Update(Tick);
            t.Check(At(quick)!=atStart && (type!="shad" || quick.X<atStart.X), type+" 零制动与零停顿立即继续飞行");
            UnitRules.LoadFromIni(key+"Flight.HelicopterReverseBrakeSeconds=0\nFlight.HelicopterReversePauseSeconds=0.05");
            var brief=Flying(60);
            brief.MoveTo(5,brief.Y);
            int stopped=0;
            for(int i=0;i<60;i++)
            {
                var at=At(brief);
                brief.Update(Tick);
                if(At(brief)==at)stopped++;
            }
            t.Check(Math.Abs(stopped-3)<=1,type+" 等待短于转头时间时只停一次");
            foreach(int degrees in new[]{149,150,180})
            {
                var probe=Flying(60);
                var origin=At(probe);
                var aim=origin+MotionKinematics.Forward(degrees*MathF.PI/180,30);
                probe.MoveTo(aim.X,aim.Y);probe.Update(Tick);
                t.Check((At(probe)==origin)==(degrees>=150),type+" 掉头触发角 "+degrees);
                probe.Stop();
                var stoppedAt=At(probe);
                probe.MoveTo(90,probe.Y);probe.Update(Tick);
                t.Check(At(probe)!=stoppedAt,type+" 停止清除等待 "+degrees);
            }
        }
        Ra2Game.LoadRules(null);
    }
}
#endif
