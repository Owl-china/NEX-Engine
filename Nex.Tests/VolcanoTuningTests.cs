#if NEX_BETA
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class VolcanoTuningTests
{
    private static VolcanoTuning Read(string text) => new(UnitRules.ParseSections(text));

    public static void Run(TestRunner t)
    {
        string path=Path.Combine(AppContext.BaseDirectory,"Volcanic",VolcanoTuning.FileName);
        var sections=UnitRules.ParseSections(File.ReadAllText(path));
        var file=Ra2Game.ReadVolcanoTuning(path);
        var legacy=Ra2Game.ReadVolcanoTuning(path+".missing");
        t.Check(ReferenceEquals(legacy,VolcanoTuning.Default),"旧素材包缺少火山参数时仍可开局");
        t.Equal(59,VolcanoTuning.Settings.Count,"火山互动参数总数");
        static float Value(VolcanoTuning rules,VolcanoTuning.Setting s)
        {
            object group=s.Section switch
            {
                "LavaDamage"=>rules.Damage, "LavaTracks"=>rules.Tracks, "LavaFlow"=>rules.Flow,
                "VolcanicRocks"=>rules.Rocks, "SummitSnow"=>rules.Snow, "ImpactShake"=>rules.Shake,
                _=>throw new InvalidDataException(s.Section)
            };
            return Convert.ToSingle(group.GetType().GetProperty(s.Key)!.GetValue(group),CultureInfo.InvariantCulture);
        }
        foreach(var s in VolcanoTuning.Settings)
        {
            string name=s.Section+"."+s.Key;
            t.EqualFloat((float)s.Default,Value(legacy,s),name+" 缺键默认值");
            bool valid=sections.TryGetValue(s.Section,out var section) && section.ContainsKey(s.Key);
            t.Check(valid,name+" 随构建分发");
            if(!valid)continue;
            double n=double.Parse(section![s.Key],CultureInfo.InvariantCulture);
            t.Check(n>=s.Min && n<=s.Max && (!s.Whole || Math.Truncate(n)==n),name+" 参数范围");
            t.EqualFloat((float)n,Value(file,s),name+" 客户端读取");
            section[s.Key]=(s.Min==s.Default?s.Max:s.Min).ToString(CultureInfo.InvariantCulture);
        }
        var changed=new VolcanoTuning(sections);
        foreach(var s in VolcanoTuning.Settings)
            t.EqualFloat((float)(s.Min==s.Default?s.Max:s.Min),Value(changed,s),s.Section+"."+s.Key+" 独立覆盖");
        var bad=Read("[LavaDamage]\nUnitDps=NaN\nBuildingDps=-1\n[LavaFlow]\nSamplesPerTile=2.5\n"+
            "PioneerSpeed=Infinity\n[VolcanicRocks]\nFragmentsPerImpact=999\n[ImpactShake]\nMaxPulses=-8");
        t.Check(bad.Damage.UnitDps==60 && bad.Damage.BuildingDps==0 && bad.Flow.SamplesPerTile==4 &&
            bad.Flow.PioneerSpeed==3.6f && bad.Rocks.FragmentsPerImpact==48 && bad.Shake.MaxPulses==0,
            "手改异常数值逐项回退或限制，其他组不受影响");
        t.Check(new GameWorld(16,16).VolcanoRules==legacy && legacy.Shake.MaxPulses==64 &&
            legacy.Tracks.CarryLimit==1600 && legacy.Damage.BuildingDps==199 && legacy.Rocks.Gravity==660 &&
            legacy.Rocks.FragmentsPerImpact==9,"默认值不受另一局覆盖影响");
        Overlays(t);
        Routes(t);
        Projectiles(t);
        Snow(t);
    }

    private static void Overlays(TestRunner t)
    {
        foreach(int d in new[]{0,20})
        {
            var world=new GameWorld(32,32){VolcanoRules=Read($"[LavaDamage]\nUnitDps={d}\nBuildingDps={d*2}")};
            var tank=world.Spawn(ProductCatalog.GrizzlyType,0,8.5f,8.5f,2);
            var plant=world.PlaceStructure(BuildingCatalog.PowerPlant,0,14,14,2,2,0)!;
            float health=tank.Hp,power=plant.Hp;
            int hits=0;
            world.UnitBurned+=(_,_)=>hits++;
            world.LavaDamage+=_=>hits++;
            world.GenerateOverlay(new("LAVA",.6f,10),8.5f,8.5f);
            world.GenerateOverlay(new("LAVA",.6f,10),13.9f,15);
            world.Update(.1f);
            t.EqualFloat(health-d*.1f,tank.Hp,"地面载具实际扣血 "+d);
            t.EqualFloat(power-d*.2f,plant.Hp,"岩浆接触建筑边缘实际扣血 "+d);
            t.Equal(d==0?0:2,hits,"关闭灼伤时不触发命中事件");
        }

        static GameWorld Drive(string values,float density=1)
        {
            var w=new GameWorld(32,32){VolcanoRules=Read("[LavaDamage]\nUnitDps=0\n[LavaTracks]\n"+values)};
            var tank=w.Spawn(ProductCatalog.GrizzlyType,0,8,8.5f,2);
            w.GenerateOverlay(new("LAVA",.4f,10),8.5f,8.5f,density:density,origin:7);
            w.Update(.02f);
            tank.SetPosition(9.4f,8.5f);
            w.Update(.02f);
            return w;
        }
        foreach(string value in new[]{"CarryLimit=0","PickupThreshold=255","PickupAmount=0","ReleaseAmount=0",
            "CarryLimit=8\nReleaseThreshold=9","DropSeconds=0"})
            t.Equal(0,Drive(value).DragDeposits,"按配置停止拖浆 "+value);
        // Require a dry tread before release so the edge of the original 10 s pool
        // cannot mask the independent lifetime of a shorter deposit.
        var drag=Drive("PickupThreshold=0\nCarryLimit=40\nPickupAmount=40\nReleaseThreshold=40\nReleaseAmount=40\nDropSeconds=0.5");
        t.Equal(1,drag.DragDeposits,"携带上限仅够一次完整释放");
        var drop=drag.SurfaceOverlays.Values.SelectMany(tile=>tile.Until)
            .Where(until=>until>0 && until<2).ToArray();
        t.Check(drop.Length>0 && drop.All(until=>Math.Abs(until-drag.SurfaceClock-.5f)<.0001f),"拖出的岩浆按独立时长冷却");
        t.Check(drag.SurfaceOverlays.Values.Any(tile=>tile.Until.Any(until=>until==10)),"短时拖浆不截断原熔池寿命");
        for(int i=0;i<6;i++)drag.Update(.1f);
        t.Check(drop.All(until=>until<drag.SurfaceClock) && drag.MoltenAt(8.5f,8.5f),"拖浆先冷却时原熔池仍有热量");
        var thin=Drive("PickupThreshold=0\nPickupAmount=255\nReleaseThreshold=1\nReleaseAmount=1",.02f);
        t.Check(thin.DragDeposits>0 && thin.SurfaceOverlays.Values.All(tile=>tile.Depth.Max()<10),
            "低阈值拾取薄层不能令剩余深度下溢");
        var clean=Drive("PickupThreshold=0\nPickupAmount=255\nReleaseAmount=0",.02f);
        t.Check(!clean.MoltenAt(8.5f,8.65f) && clean.MoltenAt(8.5f,8.5f),
            "履带取空的薄层不再灼伤，履带之间仍有熔体");
        var slow=Drive("PickupThreshold=0\nCarryLimit=40\nReleaseAmount=40\nDropSeconds=12");
        var tracks=slow.SurfaceOverlays.Values.SelectMany(tile=>tile.Until.Select((until,i)=>(until,tile.Pool[i])))
            .Where(q=>q.until>11).ToArray();
        t.Check(tracks.Length>0 && tracks.All(q=>q.Item2 && Math.Abs(q.until-slow.SurfaceClock-12)<.0001f),
            "长时拖浆仍为独立熔滴，不接入主河道");
    }

    private static void Routes(TestRunner t)
    {
        var start=new Vector2(5.5f,15);
        var goal=new Vector2(24.5f,15);
        foreach(int samples in new[]{1,4,8})
        {
            var w=new GameWorld(32,32){VolcanoRules=Read($"[LavaFlow]\nSamplesPerTile={samples}\nMargin=4\nWallCost=2")};
            w.PlaceStructure(BuildingCatalog.PowerPlant,0,14,14,2,2,0);
            var field=new LavaFlowField(start,goal,1,new LavaSupply(12,80),rules:w.VolcanoRules.Flow);
            t.Check(field.Refresh(w) && field.Length>0 && field.Bends>0 && !field.Refresh(w),
                "不同采样精度绕开建筑并缓存 "+samples);
            bool dry=true;
            for(float d=0;d<field.Length;d+=.04f)
            {
                var p=field.At(d);
                if(p.X>=14 && p.X<16 && p.Y>=14 && p.Y<16)dry=false;
            }
            t.Check(dry,"改采样精度后不穿过地基 "+samples);
            w.ClearStructures(0);
            t.Check(field.Refresh(w) && field.Bends==0,"移除地基后直连 "+samples);
        }
        var world=new GameWorld(32,32);
        var supply=new LavaSupply(12,80);
        for(float x=start.X;x<9;x+=.1f)world.GenerateOverlay(new("LAVA",.25f,5),x,15,supply);
        float Rejoin(string backoff)
        {
            var cfg=Read("[LavaFlow]\nReconnectStep=0.125\nReconnectRadius=0\nReconnectBackoff="+backoff);
            var field=new LavaFlowField(start,goal,1,supply,rules:cfg.Flow);
            field.Refresh(world);
            field.Reconnect(world);
            t.Check(field.Redirecting && field.Distance>0,"沿热流重新接续 "+backoff);
            return field.Distance;
        }
        t.EqualFloat(.5f,Rejoin("0")-Rejoin("0.5"),"重连距离按格计算");
    }

    private static void Projectiles(TestRunner t)
    {
        foreach(string drag in new[]{"0","0.00001","2"})
        {
            var w=new GameWorld(32,32){VolcanoRules=Read("[VolcanicRocks]\nGravity=400\nDragFactor="+drag+
                "\nMaxBounces=2\nMinBounceSpeed=1\nHorizontalRetention=0.5\nVerticalRetention=0.8"+
                "\nDamageBase=40\nDamagePerRadius=2\nBlastRadius=50\nBlastRadiusScale=1.5")};
            w.AddVolcano(12,10,10,[(0,0,0,0)],[0,0]);
            var v=w.Volcanoes[12];
            v.Begin((_,_)=>0);
            var shot=v.Rocks.Launch(10,100,2,.2f);
            var b=v.EmitFragment(new(0,0,100),new(100*shot.Scale,0,shot.Vertical),10,0,shot.Drag);
            t.Check(b.Gravity==400 && Vector3.Distance(b.At(shot.Span),new(100,0,0))<.001f,
                "预报与实体弹道使用相同重力和阻力 "+drag);
            t.Check(v.Rocks.Damage(10,.5f)==30 && v.Rocks.Blast(10)==65,"撞击伤害及半径 "+drag);
            int hits=0;
            v.GroundContact+=body=>{if(body.Kind==VolcanoBodyType.Shard)hits++;};
            var shard=v.EmitFragment(new(0,0,10),new(80,0,80),3,0,0,secondary:true);
            for(int i=0;i<600 && !shard.Stopped;i++)v.Step(1f/120);
            t.Check(shard.Stopped && hits==1 && shard.Bounces==2 && Math.Abs(shard.Initial.X-20)<.0001f,
                "两次反弹只触发一次碎片撞击 "+drag);
        }
    }

    private static void Snow(TestRunner t)
    {
        var snow=Read("[SummitSnow]\nInitialDesert=0.2\nInitialTemperate=0.3\nInitialSnow=1.5\n"+
            "LightSnowRate=0.1\nSnowRate=0.2\nHeavySnowRate=0.3\nBlizzardRate=0.4\nDesertRateScale=0.5\n"+
            "DesertMelt=0.1\nTemperateMelt=0.2\nSnowMelt=0.3\nHeatMelt=0.4").Snow;
        var types=new[]{WeatherType.LightSnow,WeatherType.Snow,WeatherType.HeavySnow,WeatherType.Blizzard};
        float[] mass=[snow.Initial(0),snow.Initial(1),snow.Initial(2)];
        t.Check(mass.SequenceEqual(new[]{.2f,.3f,1.5f}),"三种气候的初始积雪独立读取");
        for(int i=0;i<types.Length;i++)
        {
            float rate=(i+1)*.1f;
            float[] layer=[.2f,.3f,1.5f];
            float local=Ra2Game.StepSummitSnow(snow,layer,types[i],.5f,2);
            t.EqualFloat(.5f*rate,local,"热区回填降雪量 "+types[i]);
            t.EqualFloat(.2f+.5f*rate,layer[0],"沙漠倍率 "+types[i]);
            t.EqualFloat(.3f+rate,layer[1],"常温积雪 "+types[i]);
            t.EqualFloat(1.5f+rate,layer[2],"雪地积雪 "+types[i]);
        }
        Array.Fill(mass,2f);
        Ra2Game.StepSummitSnow(snow,mass,WeatherType.Clear,1,1);
        t.Check(mass.SequenceEqual(new[]{1.9f,1.8f,1.7f}),"晴天分气候融化");
        Ra2Game.StepSummitSnow(snow,mass,WeatherType.Clear,1,100);
        t.Check(mass.SequenceEqual(new[]{.2f,.3f,1.5f}),"普通融化不低于各气候基线");
        Ra2Game.StepSummitSnow(snow,mass,WeatherType.Heat,1,100);
        t.Check(mass.All(amount=>amount==0),"高温融雪可低于初始积雪");
        var still=Read("[SummitSnow]\nLightSnowRate=0").Snow;
        Array.Fill(mass,2f);
        Ra2Game.StepSummitSnow(still,mass,WeatherType.LightSnow,1,10);
        t.Check(mass.All(amount=>amount==2),"停止积累并不等于晴天融雪");
    }
}
#endif
