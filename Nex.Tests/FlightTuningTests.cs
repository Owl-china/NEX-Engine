#if NEX_BETA
using Nex.Core;
using Nex.App;
using System;

namespace Nex.Tests;

internal static class FlightTuningTests
{
    public static void ReadPanel(TestRunner t,string folder)
    {
        string Read(string name)=>System.IO.File.ReadAllText(System.IO.Path.Combine(folder,name));
        var loaded=OriginalUnits.Compose(Read("OriginalUnits.beta.ini")+"\n"+Read("OriginalBuildings.beta.ini"),Read("rulesmd.beta.ini"));
        loaded.Install();
        UnitRules.LoadFromSections(loaded.Sections);
        MotionBindings.Reset();MotionBindings.Apply(loaded.Sections);
        var world=new GameWorld(100,100);
        var ship=world.Spawn("shad",0,30,30,5);
        t.EqualFloat(6.75f,ship.FlightAltitude,"面板导出的夜鹰高度");
        t.EqualFloat(3.25f,ship.TurnRadius,"面板导出的夜鹰半径");
        var rotor=UnitRules.Get("shad")!;
        t.Check(rotor.Drive is { Drift:.32f,SlideDistance:2.75f } &&
            rotor.Flight is { ReverseAngle:160f,ReverseBrake:.2f,ReversePause:.4f },
            "面板导出的掉头和侧移规则通过同一套读取器生效");
        t.Check(UnitRules.Get("orca")!.Drive is { RollIn:.55f } &&
            UnitRules.Get("orca_cv")!.Drive is { RollIn:.65f } &&
            UnitRules.Get("beag_cv")!.Drive==null,"调试台固定翼动力按运行时代号独立写入");
        ship.TakeOff();
        ship.SetBodyAngle(0);
        ship.MoveTo(84,ship.Y);
        const float dt=1f/60;
        for(int i=0;i<180;i++)ship.Update(dt);
        ship.MoveTo(3,ship.Y);
        int held=0;
        for(int i=0;i<120;i++)
        {
            float before=ship.X;
            ship.Update(dt);
            if(before==ship.X) held++;
        }
        t.Check(Math.Abs(held-24)<=1,"调试台导出后实飞反向停顿 0.4 秒");
        t.Check(MotionBindings.HasPath("MedusaProjectile") &&
            MotionPaths.Get("NexHelix")?.RadiusGrow==.7f,"面板导出的神盾旋转弹道");
    }

    public static void Run(TestRunner t)
    {
        Ra2Game.LoadRules(null);
        try
        {
            var world=new GameWorld(100,100);
            var original=world.Spawn("orca",0,10,10,5);
            var normal=original.TurnRadius;
            UnitRules.LoadFromIni("""
                [ORCA]
                FlightAltitude=6.5
                Flight.TurnRate=90
                Flight.AircraftClimbRate=2
                Flight.PitchDegrees=12
                Flight.OrbitRadius=12
                [SHAD]
                FlightAltitude=5
                Flight.TurnRadius=3.25
                Flight.TurnRate=200
                Flight.HelicopterClimbRate=0.8
                Flight.BankDegrees=5
                """);
            var jet=world.Spawn("orca",0,15,15,5);
            var heli=world.Spawn("shad",0,40,40,5);
            t.EqualFloat(6.5f,jet.FlightAltitude,"固定翼高度");
            t.EqualFloat(12f,jet.OrbitRadius,"盘旋半径");
            t.EqualFloat(jet.Speed/(MathF.PI/2),jet.TurnRadius,"转速换算弧度");
            t.EqualFloat(3.25f,heli.TurnRadius,"旋翼转弯半径优先");
            t.EqualFloat(normal,original.TurnRadius,"已生成的飞机沿用原配置");
            jet.TakeOff();jet.SetBodyAngle(0);jet.MoveTo(15,70);
            heli.TakeOff();heli.SetBodyAngle(0);heli.MoveTo(40,90);
            for(int i=0;i<30;i++){jet.Update(1f/60);heli.Update(1f/60);}
            t.Check(MathF.Abs(jet.Altitude-1)<.02f && MathF.Abs(jet.BodyAngle-MathF.PI/4)<.02f,"实飞半秒转向和爬升");
            t.Check(jet.PitchAngle>0 && jet.PitchAngle<.21f,"机头俯仰角上限");
            t.Check(heli.Altitude<.42f && heli.Altitude>0 && MathF.Abs(heli.BankAngle)<.088f,"旋翼实飞爬升和倾侧");
            UnitRules.LoadFromIni("[ORCA]\nFlight.TurnRadius=-10\nFlight.TurnRate=NaN");
            t.EqualFloat(normal,world.Spawn("orca",0,55,55,5).TurnRadius,"无效参数恢复原转速");
        }
        finally {Ra2Game.LoadRules(null);}
    }
}
#endif
