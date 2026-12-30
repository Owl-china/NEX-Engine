#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class MotionFieldTests
{
    private static void Load(string ini) => MotionBindings.Apply(UnitRules.ParseSections(ini));

    public static void Run(TestRunner t)
    {
        Ra2Game.LoadRules(null);
        try
        {
            Profiles(t);
            Fields(t);
            Ground(t);
            Area(t);
            Flight(t);
            Impacts(t);
            MotionHandoffTests.Run(t);
        }
        finally { Ra2Game.LoadRules(null); }
    }

    private static void Advance(GameWorld w, int steps)
    {
        for (int i = 0; i < steps; ++i) w.Update(1f / 60);
    }

    private static void Profiles(TestRunner t)
    {
        var w = new GameWorld(180,180);
        var profiles = MotionRoster.Profiles().ToArray();
        t.Check(profiles.Length > 0 && OriginalUnits.Active!.Entries.All(entry =>
            profiles.Contains(entry.Type, StringComparer.OrdinalIgnoreCase)), "原版代号均能解析到驱动");
        var loaded = new Dictionary<string,Unit>(StringComparer.OrdinalIgnoreCase);
        foreach (string type in profiles)
        {
            float x = 3.5f + loaded.Count % 14 * 12, y = 3.5f + loaded.Count / 14 * 12;
            var u = w.Spawn(type, 0, x, y, 0);
            loaded[type] = u;
            t.Check(u.Driver == (u.IsAircraft ? u.IsHelicopter ? MovementDriver.Helicopter :
                type == "zep" && u.HasDrive ? MovementDriver.Airship : MovementDriver.FixedWing :
                u.IsVehicle ? MovementDriver.Surface : MovementDriver.Infantry) &&
                float.IsFinite(u.Speed) && u.Speed >= 0 && MotionBindings.WeightFor(u) > 0,
                "单位驱动和重量 " + type);

            // Keep external proxies out of the pilot test. A missile or wildlife body follows
            // its owner, while a teleporter resolves its destination at order time.
            if (u.IsWildlife || MotionRoster.MissileProfile(u) || u.IsTeleporter) continue;
            if (u.IsNaval) w.FillTerrain((int)x-2,(int)y-2,10,10,TerrainType.Water);
            if (u.IsAircraft) u.TakeOff();
            u.MoveAlong([(x+4,y+2),(x+6,y+5)]);
            for (int i=0;i<60;i++) u.Update(1f/60);
            float travel = Vector2.Distance(new(x,y),new(u.X,u.Y));
            t.Check(float.IsFinite(u.BodyAngle) && float.IsFinite(u.Altitude) &&
                float.IsFinite(travel) && (u.Speed==0 || travel>0) && travel<=u.Speed+0.1f,
                $"单位航点推进 {type} {travel:F3}/{u.Speed:F3}");
        }

        var hover = loaded["robo"];
        t.Check(hover.IsHovering && hover.Driver == MovementDriver.Surface && !hover.FreeOfGroundCells &&
            !hover.FreeOfGroundPush && GameWorld.AccessOf(hover) == MarineAccess.Hover, "悬浮车离水显示仍有地面碰撞");
        t.Check(loaded["sapc"].IsNaval && GameWorld.AccessOf(loaded["sapc"]) == MarineAccess.Amphibious &&
            loaded["lcrf"].IsHovering && GameWorld.AccessOf(loaded["lcrf"]) == MarineAccess.Hover,
            "两栖车与气垫艇不按船体吨位判断通行");
        var jet = loaded["jumpjet"];
        t.Check(jet.HasJetpack && jet.IsAirborne && jet.Driver == MovementDriver.Infantry &&
            jet.TerrainProbe == null && jet.BlockedByUnit == null && !jet.AcceptsPath(false),
            "喷气步兵保留步法和独立高度，免地面探针");
        t.Check(loaded["sub"].IsSubmerged && loaded["sub"].Driver == MovementDriver.Surface &&
            !loaded["dred"].AcceptsPath(true) && loaded["dred"].AcceptsPath(false), "潜航和水面舰艇的外力边界");
        t.Check(loaded["orca"].Driver == MovementDriver.FixedWing &&
            loaded["shad"].Driver == MovementDriver.Helicopter && loaded["cleg"].IsTeleporter,
            "固定翼、旋翼和超时空权限");
        t.Check(loaded["dlph"].Ship.Class == ShipClass.None && loaded["sqd"].Ship.Class == ShipClass.None,
            "水生单位无漩涡排水量");
        t.Check(MotionBindings.Skill("gtnk") == null && MotionBindings.Impact("105mm") == null &&
            MotionPaths.Get("NexGravityWell")?.Field != null && MotionPaths.Get("NexLiftColumn")?.Next?.Field != null,
            "力场示例可解析，实战绑定保持关闭");
    }

    private static void Fields(TestRunner t)
    {
        Load("""
            [Flow]
            Motion.Mode=Field
            Motion.Pull=3
            Motion.Swirl=2
            Motion.Lift=4
            Motion.CoreRadius=1
            Motion.WeightBias=0
            Motion.ResponseSeconds=0
            Motion.FieldRadius=10
            Motion.FullRadius=6
            [Bad]
            Motion.Mode=Field
            Motion.Pull=NaN
            [BadRange]
            Motion.Mode=Field
            Motion.Pull=1
            Motion.FieldRadius=2
            Motion.FullRadius=3
            [NoForce]
            Motion.Mode=Field
            [Radial]
            Motion.Mode=Field
            Motion.Pull=2
            Motion.ResponseSeconds=0.2
            Motion.WeightPower=0
            [Loop]
            Motion.Mode=Field
            Motion.Swirl=2
            Motion.Next=Loop
            """);
        t.Check(new[]{"Bad","BadRange","NoForce","Loop"}.All(n=>MotionPaths.Get(n)==null),
            "无效字段、反向作用范围、空配方和引用环逐项失效");
        MotionPath Path(string name, Vector3 start, float mass = 1) =>
            new(MotionPaths.Get(name)!, start, default, 1, weight:mass);
        var light = Path("Flow", new(5,0,0));
        var heavy = Path("Flow", new(5,0,0),4);
        var center = Path("Flow", default);
        var edge = Path("Flow", new(10,0,0));
        const float dt = .01f;
        foreach (var p in new[]{light,heavy,center,edge}) p.Step(dt,default);
        t.Check(Vector3.Distance(light.Position,new(4.97f,.02f,.04f)) < .00001f &&
            Vector3.Distance(heavy.Position,new(4.985f,.01f,.02f)) < .00001f,
            "径向、切向、垂直分量按载重组合");
        t.Check(center.Position == new Vector3(0,0,4*dt) && edge.Position==new Vector3(10,0,0),
            "轴心不产生任意横移，外沿无力");
        foreach (int hz in new[]{30,60,120})
        {
            var path = Path("Radial",new(8,0,0));
            for(int i=0; i<hz; i++) path.Step(1f/hz,default);
            t.EqualFloat(8-2*(1-.2f*(1-MathF.Exp(-5))),path.Position.X, $"解析阻尼与步频一致 {hz}");
        }

        var before = Path("Flow",new(5,0,0));
        Load("[Flow]\nMotion.Pull=-3\nMotion.Swirl=-2\nMotion.Lift=0");
        var after = Path("Flow",new(5,0,0));
        before.Step(dt,default);
        after.Step(dt,default);
        t.Check(before.Position == light.Position && after.Position.X > 5 && after.Position.Y < 0 &&
            after.Position.Z == 0,"覆盖层切换为反向排斥，已启动路径保留旧配方");

        var pulse = Path("NexLiftColumn",new(2,0,0));
        pulse.Step(.6f,default);
        t.Check(pulse.Position.Z is > 0 and <= 2.5f, "升力受高度上限约束");
        pulse.Step(1.1f,default);
        t.Check(pulse.Finished && pulse.Position.Z==0, "多段力场下放没有越过地面");
    }

    private static void Ground(TestRunner t)
    {
        var w = new GameWorld(48,48);
        var tank = w.Spawn("gtnk",0,10.5f,12.5f,2);
        var other = w.Spawn("gtnk",0,28.5f,17.5f,2);
        Load("""
            [Wall]
            Motion.Mode=Field
            Motion.Pull=40
            Motion.WeightPower=0
            Motion.ResponseSeconds=0
            [Lift]
            Motion.Mode=Field
            Motion.Lift=4
            Motion.WeightPower=0
            Motion.FieldRadius=4
            [Motion.Weights]
            gtnk=7.25
            """);
        t.EqualFloat(7.25f,MotionBindings.WeightFor(tank),"按具体型号覆盖外力重量");
        Load("[Motion.Weights]\ngtnk=default");
        t.EqualFloat(tank.Weight,MotionBindings.WeightFor(tank),"恢复车体重量");
        w.FillTerrain(13,12,1,1,TerrainType.Rock);
        t.Check(w.TryStartMotion(tank,"Wall",new(22.5f,12.5f,0),null,1,false),"地面牵引开始");
        w.Update(.2f);
        t.Check(!tank.InMotion && tank.X is > 10.5f and < 13 && w.HasVehicleAt((int)tank.X,12),
            "大步长牵引逐段停在岩墙前");
        t.Check(!w.TryStartMotion(other,"Lift",new(10,10,0),null,.5f,true) && other.PositionOwner==MotionOwner.Unit,
            "范围外不接管指令");
        t.Check(w.TryStartMotion(other,"Lift",new(other.X,other.Y,0),null,.1f,true),"原地升力开始");
        w.Update(.05f);
        t.Check(other.ExternallyLifted && !w.HasVehicleAt(28,17) && other.PositionOwner==MotionOwner.Path,
            "原地升空同帧让出占格");
        w.Update(.05f);
        t.Check(!other.InMotion && w.HasVehicleAt(28,17) && other.PositionOwner==MotionOwner.Unit,
            "原地落地同帧恢复占格");
        var held = w.Spawn("gi",0,11.25f,20.25f,1);
        held.EnterTransport(tank);
        t.Check(held.PositionOwner==MotionOwner.Cargo && !w.TryStartMotion(held,"Wall",default,null,1,false),
            "乘员不能被位移接管");
        other.TakeDamage(other.MaxHp*2);
        t.Check(other.PositionOwner==MotionOwner.Death && !w.TryStartMotion(other,"Wall",default,null,1,false),
            "死亡不重复接管");
    }

    private static void Area(TestRunner t)
    {
        Load("""
            [Motion.Skills]
            gtnk=NexGravityWell
            [NexGravityWell]
            Motion.MaxTargets=2
            """);
        var w = new GameWorld(60,60);
        var caster = w.Spawn("gtnk",0,10.5f,20.5f,3);
        var friend = w.Spawn("gtnk",0,18.5f,17.5f,3);
        var shield = w.Spawn("gtnk",1,17.5f,21.5f,3);
        shield.IsInvulnerable = true;
        t.Check(!w.UseMotionSkill(caster,18.5f,20.5f) && w.MotionCooldown(caster)==0,
            "没有可受力目标不消耗冷却");
        var first = w.Spawn("gtnk",1,21.5f,20.5f,3);
        var second = w.Spawn("gtnk",1,15.5f,20.5f,3);
        var third = w.Spawn("gtnk",1,18.5f,24.5f,3);
        t.Check(w.UseMotionSkill(caster,18.5f,20.5f) && w.MotionCooldown(caster)>0,
            "区域力场在技能提交时采集目标");
        t.Check(!caster.InMotion && !friend.InMotion && !shield.InMotion && first.InMotion && second.InMotion &&
            !third.InMotion && !w.UseMotionSkill(caster,18.5f,20.5f),"多桶候选保持编号顺序、数量上限和冷却");
        w.Update(.05f);
        t.Check(first.X<21.5f && second.X>15.5f && first.Y>20.5f && second.Y<20.5f,
            "区域内不同方向的单位向同一中心旋入");
        Load("[NexGravityWell]\nMotion.MaxTargets=2.5");
        t.Check(!caster.HasMotionSkill,"非法目标上限不降级成自身位移");
    }

    private static void Flight(TestRunner t)
    {
        Load("""
            [SideWind]
            Motion.Mode=Field
            Motion.Pull=2
            Motion.ResponseSeconds=0
            Motion.WeightPower=0
            Motion.AffectAir=yes
            [BadFlight]
            Motion.Mode=Field
            Motion.Swirl=1
            Motion.AffectAir=yes
            Motion.Next=NexJump
            """);
        var w=new GameWorld(80,80);
        var heli=w.Spawn("shad",0,30.5f,30.5f,4);
        var plane=w.Spawn("orca",0,42.5f,44.5f,4);
        bool Wind(Unit u) => w.TryStartMotion(u,"SideWind",new(u.X+6,u.Y,0),null,.5f,false);
        t.Check(!Wind(plane) && !Wind(heli),"未离地飞机禁止接收外力场");
        heli.TakeOff();
        plane.TakeOff();
        plane.MoveTo(63.5f,60.5f);
        Advance(w,55);
        t.Check(heli.IsAirborne && plane.IsAirborne && !w.TryStartMotion(plane,"BadFlight",default,null,1,true) &&
            !w.TryStartMotion(heli,"NexJump",default,null,1,true),"飞机拒绝绝对位移和混入地面段的链");
        float hx=heli.X,hy=heli.Y,hz=heli.Altitude,gx=plane.GoalX,gy=plane.GoalY;
        t.Check(Wind(heli) && Wind(plane) && !Wind(plane) && !plane.Suspended && plane.InFlightField &&
            !plane.InMotion,"空中叠加一次，保留飞行导航");
        w.Update(.1f);
        t.Check(MathF.Abs(heli.X-hx-.2f)<.0001f && heli.Y==hy && heli.Altitude>=hz &&
            plane.GoalX==gx && plane.GoalY==gy && plane.Altitude>.5f,
            "悬停受力一次，固定翼保持航点和高度");
        float last=heli.X;
        t.Check(w.CancelMotion(heli) && heli.X==last && heli.IsAirborne && !heli.InFlightField,
            "取消气流不传送到地面");
        plane.BeginLanding(54.5f,54.5f,0);
        t.Check(!plane.InFlightField && !Wind(plane) && plane.IsLanding,"进近交给飞行控制");
        t.Check(Wind(heli),"直升机可再次接受力场");
        heli.TakeDamage(heli.MaxHp*2);
        t.Check(heli.IsDead && !heli.InFlightField && heli.ActiveMotion==null &&
            heli.PositionOwner==MotionOwner.Death,"死亡交接不残留力场");
    }

    private static void Impacts(TestRunner t)
    {
        Load("[Motion.Impacts]\nPulse=NexRepulseField");
        var w=new GameWorld(48,48);
        var sender=w.Spawn("gtnk",0,6.5f,20.5f,3);
        var main=w.Spawn("gtnk",1,24.5f,20.5f,3,5000);
        var flank=w.Spawn("gtnk",1,26.5f,20.5f,3,5000);
        var ally=w.Spawn("gtnk",0,22.5f,20.5f,3,5000);
        var shot=new Shell(sender.X,sender.Y,10,.03f,main,shooter:sender,
            warhead:new WarheadRule { Name="PulseWH", CellSpread=3.5f }) { FiredWeapon="Pulse" };
        ((List<Shell>)w.Shells).Add(shot);
        w.Update(.05f);
        float hp=flank.Hp;
        t.Check(flank.InMotion && !ally.InMotion && hp<flank.MaxHp,"弹头复用原溅射候选，不给友军施力");
        w.Update(.05f);
        t.Check(flank.X>26.5f && flank.Hp==hp,"弹心排斥单独推进，不重复结算伤害");
    }
}
#endif
