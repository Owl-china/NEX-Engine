#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class MotionHandoffTests
{
    internal static void Run(TestRunner t)
    {
        MotionBindings.Apply(UnitRules.ParseSections("""
            [Sweep]
            Motion.Mode=Field
            Motion.Swirl=24
            Motion.ResponseSeconds=0
            Motion.WeightPower=0
            [Follow]
            Motion.Mode=Field
            Motion.Origin=Source
            Motion.Pull=3
            Motion.WeightPower=0
            Motion.ResponseSeconds=0
            Motion.SyncFacing=no
            [AirFlow]
            Motion.Mode=Field
            Motion.Pull=3
            Motion.Lift=9
            Motion.HeightLimit=8
            Motion.WeightPower=0
            Motion.ResponseSeconds=0
            Motion.AffectAir=yes
            [Station]
            Motion.Mode=Field
            Motion.Lift=2
            Motion.WeightPower=0
            Motion.ResponseSeconds=0
            [Motion.Skills]
            dest=NexLiftColumn
            gtnk=NexGravityWell
            [NexGravityWell]
            Motion.MaxTargets=24
            """));
        Sweep(t);
        Landing(t);
        Source(t);
        Sea(t);
        Air(t);
        Special(t);
        VortexInteractionTests.MotionTakeover(t);
    }

    private static void Sweep(TestRunner t)
    {
        var w = new GameWorld(48,48);
        var start = new Vector3(25.5f,20.5f,0);
        var frame = new MotionFrame(new(20.5f,20.5f,0), start, 0, 0);
        var path = new MotionPath(MotionPaths.Get("Sweep")!, start, frame, 1);
        const float dt = .65f;
        path.Step(dt, frame);
        t.Check(path.Position.X < 17 && path.Position.Y < 24, "无障碍旋转终点与起点之间的弦不接触岩墙");
        w.FillTerrain(19,25,3,2,TerrainType.Rock);
        var u = w.Spawn("gtnk",0,start.X,start.Y,3);
        t.Check(w.TryStartMotion(u,"Sweep",frame.Target,null,1,false), "弧线扫掠开始");
        w.Update(dt);
        t.Check(!u.InMotion && u.X >= 22 && u.Y >= 24 && w.HasVehicleAt((int)u.X,(int)u.Y),
            $"长步长旋转在实际弧线的岩墙前停止 {u.X}/{u.Y}");
    }

    private static void Landing(TestRunner t)
    {
        var w = new GameWorld(80,80);
        for (int i=0;i<63;i++) w.Spawn("gtnk",0,2.5f+(i%9)*3,2.5f+i/9*3,3);
        var a = w.Spawn("gtnk",0,40.5f,40.5f,3);
        var b = w.Spawn("gtnk",0,50.5f,40.5f,3);
        var goal = new Vector3(45.5f,40.5f,0);
        bool Lift(Unit u) => w.TryStartMotion(u,"Station",default,null,.1f,true);
        w.Update(.05f);
        t.Check(w.Units[63]==a && w.Units[64]==b && Lift(a) && Lift(b), "跨过 64 位活动页的单位同时被升起");
        w.Update(.05f);
        t.Check(!w.HasVehicleAt(40,40) && !w.HasVehicleAt(50,40), "跨页原地起飞释放两个格子");
        w.Update(.05f);
        t.Check(w.HasVehicleAt(40,40) && w.HasVehicleAt(50,40) && !a.InMotion && !b.InMotion,
            "跨页原地落地恢复两个格子");
        bool Jump(Unit u) => w.TryStartMotion(u,"NexJump",goal,null,.4f,true);
        t.Check(Jump(a) && Jump(b), "同一帧两车跳向同一落点");
        for(int i=0;i<25;i++) w.Update(1f/60);
        t.Check(!a.InMotion && !b.InMotion && a.X==goal.X && a.Y==goal.Y &&
            ((int)b.X!=45 || (int)b.Y!=40) && w.HasVehicleAt(45,40) && w.HasVehicleAt((int)b.X,(int)b.Y),
            $"先落地者当步进入碰撞索引，后落地者改选空位 {a.X}/{a.Y} {b.X}/{b.Y}");
        t.Check(Lift(a) && w.CancelMotion(a) && Lift(a), "跨页取消后同帧启动新段");
        w.Update(.05f);
        t.Check(a.InMotion && !w.HasVehicleAt(45,40), "已取消的记录不会清理新路径");
        a.EnterTransport(b);
        w.Update(.1f);
        t.Check(a.PositionOwner==MotionOwner.Cargo && a.ActiveMotion==null && !w.HasVehicleAt(45,40),
            "装载打断后旧记录不能恢复占格");
    }

    private static void Source(TestRunner t)
    {
        var w = new GameWorld(48,48);
        var u = w.Spawn("gtnk",0,20.5f,20.5f,3);
        var source = w.Spawn("gtnk",0,12.5f,20.5f,3);
        t.Check(w.TryStartMotion(u,"Follow",default,source,0,false), "来源跟随允许脚本持有");
        w.Update(.1f);
        float x = u.X;
        source.TeleportTo(32.5f,20.5f);
        w.Update(.1f);
        float x2 = u.X;
        source.TakeDamage(source.MaxHp*2);
        source.SetPosition(1.5f,1.5f);
        w.Update(.1f);
        t.Check(x<20.5f && x2>x && u.X>x2 && u.Y==20.5f && u.ActiveMotion?.Source==null &&
            w.CancelMotion(u) && !u.Suspended, "来源移动、死亡后保留最后有效中心并可显式取消");
    }

    private static void Sea(TestRunner t)
    {
        var w = new GameWorld(64,64);
        w.FillTerrain(0,0,64,64,TerrainType.Water);
        var sea = w.PrepareSea();
        sea.SetGyre(new(25.5f,25.5f),new NavalRules());
        var ship = w.Spawn("dest",0,29.5f,25.5f,3);
        var sub = w.Spawn("sub",0,34.5f,25.5f,3);
        w.Update(.05f);
        t.Check(ship.CurrentContact != null && !w.TryStartMotion(sub,"Follow",default,ship,1,false),
            "海流接触水面舰艇，潜航目标拒绝贴地路径");
        t.Check(w.TryStartMotion(ship,"Follow",default,sub,.1f,false), "水面舰艇可被水平牵引");
        float x=ship.X;
        w.Update(.05f);
        t.Check(ship.X>x && ship.CurrentContact==null && ship.InMotion, "专属位移期间海流不重复推进");
        w.Update(.05f);
        w.Update(.05f);
        t.Check(!ship.InMotion && ship.CurrentContact!=null, "交还控制后恢复海流");
        w.FillTerrain(31,27,3,3,TerrainType.Clear);
        var victim=w.Spawn("gtnk",1,32.5f,28.5f,3);
        t.Check(ship.HasMotionSkill && w.UseMotionSkill(ship,victim.X,victim.Y) &&
            victim.ExternallyLifted && !ship.ExternallyLifted, "舰艇远程施放升力，施法者自身无需离水");
    }

    private static void Air(TestRunner t)
    {
        var w = new GameWorld(64,64);
        var jet = w.Spawn("jumpjet",0,24.5f,25.5f,3);
        var heli = w.Spawn("shad",0,24.5f,32.5f,3);
        heli.TakeOff();
        for (int i=0;i<180;i++) w.Update(1f/60);
        float z=jet.Altitude, h=heli.Altitude, x=jet.X;
        bool Flow(Unit u) => w.TryStartMotion(u,"AirFlow",new(u.X+4,u.Y,0),null,.1f,false);
        t.Check(Flow(jet) && Flow(heli), "喷气步兵与悬停直升机都能接收显式气流");
        w.Update(.05f);
        t.Check(jet.X>x && jet.Altitude==z && heli.Altitude>h && !w.HasVehicleAt((int)heli.X,(int)heli.Y),
            "喷气只接受水平分量，旋翼机可上升且不占格");
        w.Update(.05f);
        t.Check(!jet.InFlightField && !heli.InFlightField && jet.IsAirborne && heli.IsAirborne,
            "气流结束不触发地面落位");
        var ground = w.Spawn("gtnk",0,10.5f,19.5f,3);
        t.Check(Flow(heli) && w.TryStartMotion(ground,"Station",default,null,1,true), "离场前两种控制权有效");
        w.ClearUnits(0);
        t.Check(heli.ActiveMotion==null && ground.ActiveMotion==null && w.Units.Count==0,
            "移除当步解除飞行叠加和地面路径");
        w.Update(.05f);
        t.Check(!w.HasVehicleAt(10,19) && !heli.InFlightField && !ground.InMotion, "离场后不补落地或占格");

        var frame = new MotionFrame(new(6,0,0),default,0,0);
        var above = new MotionPath(MotionPaths.Get("AirFlow")!, new(2,0,12), frame,1);
        above.Step(.5f,frame);
        t.Check(above.Position.Z==12 && above.Position.X>2, "高于限制的飞行器不向下瞬移");
    }

    private static void Special(TestRunner t)
    {
        var w = new GameWorld(80,80);
        var chrono = w.Spawn("cleg",0,4.25f,10.25f,2);
        w.FillTerrain(9,0,1,22,TerrainType.Rock);
        w.OrderMove(chrono,18.25f,10.25f);
        t.Check(chrono.X>17 && chrono.PhaseDelay>0 && chrono.PositionOwner==MotionOwner.Suspended &&
            !w.TryStartMotion(chrono,"Station",default,null,1,true), "超时空跨墙瞬移，相位延迟内不叠加路径");
        var heli = w.Spawn("shad",1,34.5f,31.5f,3);
        heli.TakeOff();
        for (int i=0;i<180;i++) heli.Update(1f/60);
        var jet = w.Spawn("jumpjet",1,30.5f,32.5f,3);
        var hover = w.Spawn("robo",1,33.5f,34.5f,3);
        var caster = w.Spawn("gtnk",0,24.5f,32.5f,3);
        var parked = w.Spawn("orca_cv",1,32.5f,30.5f,3);
        var carrier = w.Spawn("carrier",1,50.5f,60.5f,3);
        parked.SetHomeCarrier(carrier.Id);
        parked.SetParkedPad(0);
        t.Check(w.UseMotionSkill(caster,32.5f,32.5f) && heli.InFlightField && jet.InFlightField &&
            hover.InMotion && !hover.ExternallyLifted && parked.PositionOwner==MotionOwner.Deck &&
            parked.ActiveMotion==null, "同一圈内分别交给旋翼、喷气、悬浮和甲板控制");
        var late = w.Spawn("gtnk",1,31.5f,35.5f,3);
        w.Update(.05f);
        t.Check(!late.InMotion && !late.InFlightField, "施放后进入区域的对象不会被重复枚举");
    }
}

internal static partial class VortexInteractionTests
{
    internal static void MotionTakeover(TestRunner t)
    {
        foreach (bool rotor in new[] {true,false})
        {
            var w=Scene(WeatherType.Tornado);
            Advance(w,24);
            var plane=Flying(w,rotor);
            t.Check(w.TryStartMotion(plane,"AirFlow",new(17,16,0),null,1,false),
                $"风柱捕获前允许气流 {plane.Type}");
            w.Update(Tick);
            t.Check(plane.LiftedByVortex && plane.PositionOwner==MotionOwner.Wind &&
                plane.ActiveMotion==null && !w.TryStartMotion(plane,"AirFlow",default,null,1,false) &&
                w.VortexImpacts.Count(i=>i.Object==plane.Id && i.Kind==VortexContact.Lift)==1,
                $"风柱独占后原气流退出且只卷起一次 {plane.Type}");
        }
    }
}
#endif
