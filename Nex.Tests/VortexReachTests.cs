#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static partial class VortexInteractionTests
{
    private static void WindReach(TestRunner t)
    {
        var beta=UnitRules.ParseSections(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","rulesmd.beta.ini")));
        foreach(var (type,old,radius) in new[]{
            (WeatherType.Tornado,1.85f,2.8f), (WeatherType.DustDevil,.95f,1.4f),
            (WeatherType.FireWhirl,1.42f,1.72f), (WeatherType.Waterspout,1.62f,2.42f)})
        {
            bool sea=type==WeatherType.Waterspout;
            var w=Scene(type,"",sea);
            var defaults=WeatherEvents.Find(type)!.Impact;
            WeatherEvents.Apply(beta);
            Config($"[Weather.{type}]\nTravel=0\nRiseSeconds=.2\nPullSpeed=0\nSwirlSpeed=0");
            Advance(w,24);
            var v=w.Vortex;
            var f=v.Profile!.Impact;
            t.Check(f.CoreRadius==radius && f.SwirlRadius==old && f.StripRadius==radius &&
                f.OrbitRadius==defaults.OrbitRadius && f.StripRadius==defaults.StripRadius &&
                f.CoreRadius==defaults.CoreRadius && f.StripNearest && f.StripCount==defaults.StripCount &&
                f.StripInterval==defaults.StripInterval && f.MaxLifted==defaults.MaxLifted &&
                f.LiftShear==defaults.LiftShear && f.BreakForce==defaults.BreakForce,
                $"{type} 地面、植被、风眼和数量上限与实际 Beta 规则一致");
            float d=(old+radius)*.5f;
            float light=f.LiftWeight*.2f;
            t.Check(VortexFlight.CanLift(v,radius,light) && VortexFlight.CanLift(v,d,light,out float lift) &&
                lift>0 && !VortexFlight.CanLift(v,radius+.01f,light) && v.ForceAt(radius+.01f)>0 &&
                v.ForceAt(f.ForceRadius)==0 && !VortexFlight.CanLift(v,d,f.LiftWeight+1),
                $"{type} 新增环带能卷起轻物，边界外只有推力，超重仍不离地");
            var flight=new VortexFlight(v,v.Center+Vector2.UnitX*d,light);
            for(int i=0;i<MathF.Ceiling(f.CarrySeconds*.52f/Tick);i++)flight.Step(v,Tick);
            t.Check(flight.Height>0 && !flight.Falling && Vector2.Distance(flight.Axis,flight.Position)<old,
                $"{type} 外环卷入后回到原尺度的空中轨道");
            // 把试验单位放在新旧范围中间。尘卷风按真实的低载重上限单独配置。
            Config("[Weather.Weight.Infantry]\ngi=0.1");
            var u=w.Spawn("gi",0,16.5f+d,16.5f,1,120);
            Advance(w,2);
            t.Check(u.LostInVortex && w.UnitsLost(0)==1 && w.WindLosses.Count==1,
                $"{type} 新增环带实际触发一次步兵卷入");
            w.RegisterWindPlant(16+(int)radius,16,150,false);
            w.RegisterWindPlant(17+(int)radius,16,151,false);
            Advance(w,18);
            t.Check(w.WindPlantRemoved(16+(int)radius,16,true) && !w.WindPlantRemoved(17+(int)radius,16,true),
                $"{type} 植被只在设定半径内清除");
        }

        const string stop="PullSpeed=0\nSwirlSpeed=0";
        var edge=Scene(WeatherType.Tornado,stop);
        Advance(edge,20);
        var soldier=edge.Spawn("gi",0,19.1f,16.5f,2,250);
        var gray=edge.Spawn("gtnk",0,16.5f,19.1f,2,500);
        gray.ConfigureSizeAndWeight(2,3.5f);
        var heavy=edge.Spawn("mtnk",0,13.9f,16.5f,2,500);
        heavy.ConfigureSizeAndWeight(2,8.2f);
        var outside=edge.Spawn("gi",0,16.5f,13.5f,2,250);
        Advance(edge,8);
        t.Check(soldier.LostInVortex && gray.LiftedByVortex && gray.VortexHeight>0 &&
                !heavy.LiftedByVortex && !outside.IsDead && !outside.LiftedByVortex,
            "距风眼 2.6 格的步兵和灰熊卷起，重坦和 3 格外的步兵留地");

        var crowd=Scene(WeatherType.Tornado,stop);
        Advance(crowd,20);
        for(int y=-2;y<=2;y++)
        for(int x=-2;x<=2;x++)crowd.Spawn("gi",0,16.5f+.92f*x,16.5f+.92f*y,1,110);
        Advance(crowd,1);
        int captured=crowd.VortexImpacts.Count(h=>h.FatalCapture);
        t.Check(captured==25 && crowd.UnitsLost(0)==25 && crowd.WindLosses.Count==25,
            $"同一模拟步卷走完整的 5×5 步兵阵列，实际 {captured}");
        Advance(crowd,162);
        t.Check(crowd.UnitsLost(0)==25 && crowd.WindLosses.Count==0,"整队演出结束后不重复计损");

        foreach(bool nearest in new[]{true,false})
        {
            var grove=Scene(WeatherType.Tornado,"StripCount=1\nStripInterval=.05\nStripNearest="+(nearest?"yes":"no"));
            Advance(grove,24);
            grove.RegisterWindPlant(14,15,31,true);
            grove.RegisterWindPlant(16,16,32,true);
            grove.RegisterWindPlant(16,16,33,false);
            var events=new System.Collections.Generic.List<int>();
            for(int i=0;i<30;i++)
            {
                grove.Update(Tick);
                foreach(var e in grove.VortexImpacts)events.Add(e.Object);
            }
            t.Check(events.SequenceEqual(nearest?new[]{32,31,33}:new[]{31,32,33}),
                "植被优先级、旧顺序覆盖和重复清理 "+nearest);
        }

        foreach(var type in new[]{WeatherType.Tornado,WeatherType.DustDevil})
        {
            var field=Scene(type);
            Advance(field,30);
            var v=field.Vortex;
            var rule=v.Profile!.Impact;
            float d=rule.CoreRadius-.15f;
            bool can=VortexFlight.CanLift(v,d,rule.LiftWeight*WeatherEvents.TreeFall.TreeLoad,out float lift);
            float side=v.ForceAt(d);
            var tree=new Windfall(Vector2.UnitX,72,12,side,rule);
            for(int i=0;i<110;i++)tree.Step(Tick,side,can?lift:0);
            t.Check(side<rule.BreakForce && tree.PullAt>0 && tree.ImpactAt<0,
                $"{type} 水平风弱而升力足够，外环树木腾空");
            var left=new Windfall(Vector2.UnitX,72,12,1,rule);
            left.Step(2,1,0);
            t.Check(left.PullAt<0 && left.ImpactAt>0,"风柱移走后不凭残余水平力卷起树木 "+type);
        }

        var custom=Scene(WeatherType.Tornado,"CoreRadius=1.3\nOrbitRadius=0\nStripRadius=.1\nLiftShear=0");
        Advance(custom,24);
        var impact=custom.Vortex.Profile!.Impact;
        t.Check(impact.SwirlRadius==1.3f && !VortexFlight.CanLift(custom.Vortex,1.31f,1) &&
            VortexFlight.CanLift(custom.Vortex,1.29f,impact.LiftWeight),"自定义核心半径及跟随模式生效");
        custom=Scene(WeatherType.Tornado,"ForceRadius=1.1\nCoreRadius=9\nOrbitRadius=9\nStripRadius=0");
        Advance(custom,24);
        impact=custom.Vortex.Profile!.Impact;
        t.Check(impact.CoreRadius==1.1f && impact.SwirlRadius==1.1f && impact.StripRadius==0,
            "升力区不超出进风区，绕行范围不超出升力区，植被独立开关保留");
    }
}
#endif
