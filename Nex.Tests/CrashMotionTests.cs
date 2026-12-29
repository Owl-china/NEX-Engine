#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class CrashMotionTests
{
    private const string Rules = """
        [Bindings]
        $fixed=Test
        $rotor=Test
        [Defaults]
        Fall.LinearInertia=1
        Fall.SpeedScale=1
        Fall.AngularInertia=1
        Fall.VerticalInertia=1
        Fall.WindResponse=2
        Fall.AngularDamping=1
        Fall.Drag=0.1
        Fall.Pitch=0
        Fall.WingTorque=2
        Fall.TailPitchTorque=2
        Fall.Mass=4
        Fragments.WindResponse=1
        Fragments.UseCentroids=1
        [Type.Parent]
        Vxl=Scheduled
        Release.1.Part=Port
        Release.1.Seconds=0
        [Type.Test]
        Base=Parent
        Fall.VerticalDrag=0.08
        """;

    private static Unit Plane(bool helicopter=false, int steps=40)
    {
        var u=new Unit(61,"motion-test",Scenario.PlayerOwner,20,20,4,100);
        u.ConfigureAircraft(3,1,0);
        u.ConfigureHelicopter(helicopter);
        u.TakeOff();
        for(int i=0;i<steps;i++) u.Update(.05f);
        return u;
    }
    private static Vector3 Position(Unit u) => new(u.X,u.Y,u.Altitude);

    private static void CrashTimeScale(TestRunner t)
    {
        const float tick=1f/120;
        var rules=Rules.Replace("$rotor=Test","$rotor=Test\ngtnk=Test");
        DeathTypes.LoadIni(rules);
        var normal=Plane();
        normal.TakeDamage(100);
        DeathTypes.LoadIni(rules.Replace("[Defaults]","[Defaults]\nFall.TimeScale=2"));
        var fast=Plane();
        t.Check(normal.ActiveDeath!.Fall.TimeScale==1 && Position(fast)==Position(normal),
            "旧表保持原速，倍率不改变正常飞行");
        fast.TakeDamage(100);
        t.Check(fast.ActiveDeath!.Fall.TimeScale==2 && fast.FailureVelocity==normal.FailureVelocity,
            "继承倍率不放大初始动量");
        normal.Update(2*tick);
        fast.Update(tick);
        t.Check(Position(fast)==Position(normal) && fast.Fragments.Single().Position==normal.Fragments.Single().Position,
            "相同坠机模拟时间下机身和断翼同步");
        t.EqualFloat(tick,fast.CrashParticles[0].Age,"烟火粒子仍用对局秒");
        for (int i=0;i<600 && fast.IsCrashing;i++)
        {
            fast.Update(tick);
            normal.Update(2*tick);
        }
        t.Check(!fast.IsCrashing && !normal.IsCrashing && Position(fast)==Position(normal) &&
            fast.CrashImpactEnergy==normal.CrashImpactEnergy && fast.CrashImpactEnergy>0,
            "相同子步的撞击位置和能量一致");
        fast.Update(tick);
        normal.Update(2*tick);
        t.Check(fast.Fragments.Select(p=>p.Position).SequenceEqual(normal.Fragments.Select(p=>p.Position)),
            "主机触地后碎片继续以同一倍率运动");
        t.EqualFloat(tick,fast.DeadTime,"残骸计时保持原速");
        var tank=new Unit(75,"gtnk",Scenario.PlayerOwner,20,20,3,100);
        tank.TakeDamage(100);
        tank.Update(tick);
        t.Check(tank.Fragments.Count==5 && tank.Fragments.All(p=>p.Age==tick),
            "地面载具共用相同类型时碎片不提速");
        foreach(var value in new[]{"0","-1","3.01"})
        {
            bool rejected=false;
            try { DeathTypes.LoadIni(rules+"\nFall.TimeScale="+value); }
            catch(InvalidDataException) { rejected=true; }
            t.Check(rejected && DeathTypes.Named("Test").Item2.Fall.TimeScale==2,
                $"拒绝无效的坠机倍率 {value} 并保留原表");
        }
    }

    private static void ContactAndRest(TestRunner t)
    {
        var f=DeathTypes.Named("Test").Item2.Fragments;
        var zero=Vector3.Zero;
        var slope=new GameWorld(32,32);
        slope.SetCrashTerrain((x,y)=>.2f*x,(x,y)=>CrashSurfaceKind.Ground);
        foreach (int hz in new[]{30,60,120})
        {
            float dt=1f/hz;
            var angles=new Vector3(2*MathF.Tau+.1f,-MathF.Tau-.04f,1);
            var still=new AirFragment{Position=new(9,8,0),Velocity=new(0,0,-.2f),Angles=angles};
            still.Step(dt,f,null,zero);
            t.Check(still.Settled && still.Velocity==zero && still.Spin==zero && still.Angles==angles,
                $"多圈低速接地不倒转 {hz} Hz");
            var moving=new AirFragment{Position=new(9,8,0),Velocity=new(.6f,0,-.2f),Angles=angles};
            moving.Step(dt,f,null,zero);
            t.Check(!moving.Settled && Vector3.Distance(angles,moving.Angles)<=f.MaxLevelSpeed*dt+.00001f,
                $"滑动时按最短角有限回正 {hz} Hz");

            var chip=new AirFragment {Position=new(12,12,0),Ground=2.4f,Velocity=new(.3f,0,-.2f),
                Angles=new(.4f,.1f,0),Spin=new(1,0,.5f),Mass=.5f};
            for (int i=0;i<2*hz;i++) chip.Step(dt,f,slope,zero);
            var locked=(chip.Position,chip.Angles);
            for (int i=0;i<6*hz;i++) chip.Step(dt,f,slope,Vector3.UnitX);
            t.Check(chip.Settled && (chip.Position,chip.Angles)==locked && chip.Velocity==zero && chip.Spin==zero,
                $"坡面碎片锁定后六秒位置和朝向不变 {hz} Hz");
            var bounce=new AirFragment {Position=new(6,6,.02f),Velocity=new(.1f,0,-3f),Spin=Vector3.One};
            bounce.Step(dt,f,null,zero);
            t.Check(!bounce.Settled && bounce.Velocity.Z>0,$"高速触地保留第一次正常弹跳 {hz} Hz");
            for (int i=0;i<3*hz;i++) bounce.Step(dt,f,null,zero);
            t.Check(bounce.Settled && bounce.Position.Z==0 && bounce.Spin==zero,$"反弹后稳定停住 {hz} Hz");
        }
        DeathTypes.LoadIni(Rules+"\nFragments.RestSpeed=0.6\nFragments.RestSpin=0.7\n");
        var tuned=DeathTypes.Named("Test").Item2.Fragments;
        var a=new AirFragment{Velocity=new(.4f,0,0),Spin=new(.5f,0,0)};
        var b=new AirFragment{Velocity=a.Velocity,Spin=a.Spin};
        a.Step(1f/60,f,null,zero);
        b.Step(1f/60,tuned,null,zero);
        t.Check(!a.Settled && b.Settled,"INI 覆盖静止阈值改变接地行为");
        DeathTypes.Load(null);
        foreach(var kind in Enum.GetValues<CrashKind>())
        {
            var u=Plane();
            u.SetCrashPreview(kind);
            u.TakeDamage(100);
            var contacts=new System.Collections.Generic.Dictionary<AirPart,(Vector3,Vector3)>();
            bool stable=true,lockedMetal=false;
            for (int step=0;step<480;step++)
            {
                u.Update(1f/60);
                foreach(var p in u.Fragments)
                {
                    if(contacts.TryGetValue(p.Part,out var pose))
                        stable &= p.Settled && pose==(p.Position,p.Angles) && p.Spin==zero && p.Velocity==zero;
                    else if(p.Settled) contacts[p.Part]=(p.Position,p.Angles);
                }
                foreach(var m in u.CrashParticles)
                    if(m.Kind==CrashParticle.Metal && m.RestAge>0 && m.Age>m.RestAge)
                    {
                        lockedMetal=true;
                        stable &= m.MotionAge==m.RestAge && m.V==zero && m.P.Z==0;
                    }
            }
            t.Check(stable && lockedMetal && contacts.Count==5,$"{kind} 大块与小金属屑停止后不再翻转");
        }
    }

    public static void Run(TestRunner t)
    {
        string? conditions=DeathConditions.CurrentText;
        string events=DeathEvents.CurrentText;
        try
        {
            DeathConditions.Load(null);
            DeathEvents.Load(null);
            CrashTimeScale(t);
            DeathTypes.LoadIni(Rules);
            var hovering=Plane(true,65);
            var origin=Position(hovering);
            hovering.TakeDamage(100);
            t.Check(hovering.FailureVelocity.LengthSquared()<.00001f,"悬停不强行添加巡航速度或下沉速度");
            while(hovering.IsCrashing && hovering.DeadTime<10) hovering.Update(.02f);
            t.Check(!hovering.IsCrashing && hovering.X==origin.X && hovering.Y==origin.Y &&
                hovering.CrashImpactSpeed>0 && hovering.CrashImpactEnergy>0,"无风悬停垂直触地具有非零动能");
            t.EqualFloat(2*hovering.CrashImpactSpeed*hovering.CrashImpactSpeed,hovering.CrashImpactEnergy,
                "质量与三维速度共同影响接触能量");

            var climbing=Plane(true,5);
            var h=climbing.Altitude;
            climbing.TakeDamage(100);
            climbing.Update(.05f);
            t.Check(climbing.Altitude>h,"垂直起飞被击落后保留向上惯性");

            var turning=Plane();
            var p=Position(turning);
            float heading=turning.BodyAngle;
            turning.Update(.05f);
            var velocity=(Position(turning)-p)/.05f;
            var yawRate=MathF.IEEERemainder(turning.BodyAngle-heading,MathF.Tau)/.05f;
            heading=turning.BodyAngle;
            turning.TakeDamage(100);
            t.Check(Vector3.Distance(velocity,turning.FailureVelocity)<.0001f,
                "取最后完整运动帧的线速度，方向与大小都延续");
            turning.Update(.01f);
            t.Check(MathF.Abs(yawRate)>.001f && MathF.Abs(heading+yawRate*.01f-turning.BodyAngle)<.0001f,
                "致死帧延续原有转弯角速度");
            t.Check(turning.ActiveDeath is { Fall.Drag:.1f,Fall.VerticalDrag:.08f, Release.Length:1 },
                "INI 默认值和父类型的释放列表均可继承");

            var left=Plane();
            left.TakeDamage(100);
            left.Update(.32f);
            DeathTypes.LoadIni(Rules.Replace("Part=Port","Part=Starboard"));
            var right=Plane();
            right.TakeDamage(100);
            right.Update(.32f);
            t.Check(left.CrashRoll>right.CrashRoll+.05f,"改变 INI 断翼侧引起反向滚转力矩");
            DeathTypes.LoadIni(Rules.Replace("Part=Port","Part=Tail"));
            var tail=Plane();
            tail.TakeDamage(100);
            tail.Update(.32f);
            t.Check(tail.PitchAngle<right.PitchAngle-.02f,"失尾后累计俯仰失稳");

            var centers=new Vector3?[5];
            centers[(int)AirPart.Port]=new Vector3(.1f,-.31f,.16f);
            AirframeGeometry.Register("motion-test",centers);
            DeathTypes.LoadIni(Rules);
            var split=Plane(true);
            split.SetBodyAngle(0);
            split.TakeDamage(100);
            var port=split.Fragments.Single();
            t.Check(Vector3.Distance(port.Position,Position(split)+centers[1]!.Value)<.0001f,
                "按实际模型的分区质心脱落，保留局部高度");

            var wind=new GameWorld(48,48);
            wind.SetWeather(WeatherType.Wind,1);
            wind.WindDirection=2;
            for(int i=0;i<40;i++) wind.Update(.05f);
            var light=Plane(true);
            light.CrashWorld=wind;
            light.TakeDamage(100);
            DeathTypes.LoadIni(Rules.Replace("Fall.Mass=4","Fall.Mass=12"));
            var heavy=Plane(true);
            heavy.CrashWorld=wind;
            heavy.TakeDamage(100);
            light.Update(.28f);
            heavy.Update(.28f);
            t.Check(light.X>heavy.X && heavy.X>20 && light.Fragments[0].Position.X>heavy.Fragments[0].Position.X,
                "相同横风下轻机体和轻碎片漂移更多");
            bool rejected=false;
            try { DeathTypes.LoadIni(Rules.Replace("LinearInertia=1","LinearInertia=2")); }
            catch (InvalidDataException) { rejected=true; }
            t.Check(rejected && DeathTypes.Named("Test").Item2.Fall.Mass==12,"无效惯性被拒，保留上一份配置");
            DeathTypes.LoadText(DeathTypes.DefaultText());
            t.Check(DeathTypes.Contains("K") && DeathTypes.Named("D").Item2.Release.Length==4,"旧 JSON 回退可读取十种预设");
            DeathTypes.LoadIni(Rules);
            ContactAndRest(t);
        }
        finally
        {
            AirframeGeometry.Clear();
            DeathTypes.Load(null);
            DeathConditions.LoadText(conditions);
            DeathEvents.LoadText(events);
        }
    }
}
#endif
