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

    private static void Reversals(TestRunner t)
    {
        Ra2Game.LoadRules(null);
        foreach(string type in new[]{"shad","schp","schd","hind"})
        {
            string key="["+type.ToUpperInvariant()+"]\nFlight.HelicopterReverseAngle=150\n";
            UnitRules.LoadFromIni(key+"Flight.HelicopterReverseBrakeSeconds=0.2\nFlight.HelicopterReversePauseSeconds=0.4");
            Unit Flying(int fps)
            {
                var u=Spawn(type);u.MoveTo(85,u.Y);
                for(int i=0;i<fps*3;i++)u.Update(1f/fps);
                return u;
            }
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
            foreach(string brake in new[]{"-1","0","0.2","5"})
            {
                UnitRules.LoadFromIni(key+"Flight.HelicopterReverseBrakeSeconds="+brake+"\nFlight.HelicopterReversePauseSeconds=0");
                foreach(int fps in new[]{30,60,144})
                {
                    float dt=1f/fps;
                    var quick=Flying(fps);
                    var origin=At(quick);
                    quick.MoveTo(10,origin.Y);
                    quick.Update(dt);
                    float first=(origin.X-quick.X)/dt;
                    float minimum=first;
                    float turn=MathF.Abs(quick.BodyAngle);
                    for(int i=1;i<fps;i++)
                    {
                        if(i==fps/4)quick.MoveTo(10,origin.Y);
                        float last=quick.X;
                        quick.Update(dt);
                        minimum=MathF.Min(minimum,(last-quick.X)/dt);
                    }
                    if(fps==60 && brake=="-1")
                        Console.WriteLine($"redirect {type} first={first:F4}, min={minimum:F4}, cruise={quick.Speed:F4}, yaw={turn:F3}");
                    string sample=$"{type} {fps}Hz 制动 {brake} 秒、零停顿";
                    t.Check(MathF.Abs(first-quick.Speed)<.003f && turn>0 && turn<MathF.PI,
                        sample+" 首帧保速反向，机头逐渐转动");
                    t.Check(minimum>=quick.Speed-.003f && MathF.Abs(quick.Y-origin.Y)<.003f,
                        sample+" 连续改令和机头回正期间不刹停、不回摆");
                }
            }
            var diagonal=Flying(60);
            var start=At(diagonal);
            var axis=MotionKinematics.Forward(150*MathF.PI/180,1);
            var target=start+axis*24;
            diagonal.MoveTo(target.X,target.Y);
            diagonal.Update(Tick);
            t.Check(Vector2.Distance(At(diagonal)-start,axis*diagonal.Speed*Tick)<.0001f,
                type+" 达到触发角即沿新方向位移");
            var near=Flying(60);
            float end=near.X-1;
            near.MoveTo(end,near.Y);
            bool direct=true;
            for(int i=0;i<180 && near.State==UnitState.Moving;i++)
            {
                float old=near.X;
                near.Update(Tick);
                direct&=near.X<old && near.X>=end-.0001f;
            }
            t.Check(direct && near.State==UnitState.Idle && MathF.Abs(near.X-end)<.0001f &&
                near.DriveSpeed==0,type+" 近距掉头直接接入到点制动，不冲过目标");
            if(type=="shad")
            {
                var partial=Spawn(type);
                partial.MoveTo(85,partial.Y);
                RunFor(partial,12);
                float v=partial.DriveSpeed,x=partial.X;
                partial.MoveTo(10,partial.Y);
                partial.Update(Tick);
                t.Check(partial.X<x && v>0 && partial.DriveSpeed>=v && partial.DriveSpeed<partial.Speed,
                    $"爬升初段掉头保留夜鹰起步进度，速度 {v:F3} 到 {partial.DriveSpeed:F3}，位移 {partial.X-x:F4}");
            }
            var chase=Flying(60);
            var enemy=new GameWorld(100,100).Spawn("gtnk",1,8,chase.Y,0);
            chase.Attack(enemy);
            float prior=chase.X;
            chase.Update(Tick);
            t.Check(chase.IsChasing && chase.X<prior,type+" 零停顿追击首帧移向身后目标");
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
