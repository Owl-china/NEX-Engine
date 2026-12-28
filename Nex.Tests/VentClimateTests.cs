#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.Core;
using Nex.App;

namespace Nex.Tests;
internal static class VentClimateTests
{
    internal static void Run(TestRunner t)
    {
        string[] Read(string file)=>File.ReadAllLines(Path.Combine(AppContext.BaseDirectory,"Volcanic",file));
        string[] config=Read("eruption-climate.ini");
        var settings=new EruptionClimate(config);
        var modes=Ra2Game.WaveTrain.Load(Read("eruption-pulses.ini"),out int manual);
        var legacy=new EruptionClimate(null);
        t.Check(settings.Thaw && settings.Weather && settings.Cycle && settings.AutoStart.Length==0,
            "新局默认保持手动档，自然周期由每座火山单独开启");
        t.Check(!legacy.Thaw && !legacy.Cycle && legacy.Sample(WeatherType.Heat,1)==VentWeather.Clear,
            "旧素材包无气候配置时沿用手动喷发");
        var folded=new EruptionClimate([..config,"[Panel]","OpenOnDirectLaunch=0"]);
        t.Check(Enumerable.Range(12,12).All(i=>settings.ShowPanel("provingground",i+200,i)) &&
            !settings.ShowPanel("provingground",211,11) && !settings.ShowPanel("provingground",224,24) &&
            !settings.ShowPanel("provingground",0,12) && !settings.ShowPanel("worldmap",212,12) &&
            !folded.ShowPanel("provingground",222,22) && !legacy.ShowPanel("provingground",214,14),
            "仅直达火山时展开面板，普通进图、开关关闭和旧版配置不变");
        foreach(var weather in Enum.GetValues<WeatherType>())
            t.Check(settings.Sample(weather,0)==VentWeather.Clear,"零强度天气不影响喷发 "+weather);
        var storm=settings.Sample(WeatherType.Storm,1);
        t.Check(storm.Arc>0 && storm.Wind>0 && storm.Steam>0 && storm.Rim>0 &&
            settings.Sample(WeatherType.Sandstorm,1).Sand>0 && settings.Sample(WeatherType.Heat,1).Heat>1 &&
            settings.Sample(WeatherType.Blizzard,1).Steam>settings.Sample(WeatherType.Snow,1).Steam &&
            settings.Sample(WeatherType.Wind,1).Rim==0,"天气参数只影响对应的喷发机制");
        t.Check(settings.Sample(WeatherType.Storm,.5f)==VentWeather.Clear.Towards(storm,.5f),"半强度气象插值");
        var air=storm;
        for(int k=0;k<200;k++)air=air.Approach(VentWeather.Clear,.1f);
        t.Check(air==VentWeather.Clear,"转晴后不残留微量侧风和凝固偏移");
        foreach(var bad in new[]{"[Thaw]\nMeltSeconds=0","[Weather]\nHeat=0,0,NaN,0,0,0",
            "[Cycle]\nSeed=-2","[Cycle]\nAutoStart=24","[Cycle]\nShape03=1,1,0,0,0,0,0","[Weather]\nArcMin=9",
            "[Cycle]\nShardRadius=7,3","[Cycle]\nTremorSeconds=0","[Cycle]\nChargeStart=1.01","[Panel]\nOpenOnDirectLaunch=2"})
        {
            bool rejected=false;
            try{_=new EruptionClimate([..config,..bad.Split('\n')]);}
            catch(InvalidDataException){rejected=true;}
            t.Check(rejected,"拒绝越界气候配置 "+bad);
        }
        var fast=new EruptionClimate([..config,"[Cycle]","AutoStart=12,14,22","Seed=19",
            "Deep=1","Dormant=1","Active=1","Charge=1","Recovery=1","Jitter=0",
            "Shape03=1,1,0,1,0,0,99","[Weather]","Heat=0,0,1.35,0,0,0"]);
        t.Check(fast.AutoStart.SequenceEqual(new[]{12,14,22}) && fast.Sample(WeatherType.Heat,1).Heat==1.35f,
            "开局编号与天气表支持配置覆盖");
        var tuned=new EruptionClimate([..config,"[Cycle]","Jitter=0","Deep=1","Dormant=1","Active=1",
            "Shape01=1,1,100,0,0,0,0","ChargeStart=0.6","ShardRadius=5,9","TremorHz=6"]);
        var volcano=new VentCycle(12,tuned,12);
        volcano.Toggle(false);volcano.Step(1);volcano.Step(1);volcano.Step(1);
        t.Check(volcano.Phase==VentPhase.Charge && volcano.Pressure==.6f &&
            tuned.ShardRadius.Sample(.5f)==7 && tuned.TremorHz==6,"压力起点、震动和碎石范围可由配置覆盖");
        var fallback=modes.Take(4).ToArray();
        for(int site=12;site<24;site++)
        {
            var period=new VentCycle(site,fast,fast.Seed);
            for(int k=0;k<600;k++)period.Step(1f/60);
            t.Check(!period.Enabled && period.Phase==VentPhase.Off,"手动模式不自行喷发 "+site);
            period.Toggle(false);
            bool waking=false,tremor=false;
            for(int k=0;k<600;k++){
                period.Step(1f/60);
                waking|=period.Waking;tremor|=period.TremorDue;
            }
            t.Check(waking && tremor && period.Phase==VentPhase.Ready && period.Pressure==period.Limit,
                "每座火山都按模拟时间蓄压后待喷 "+site);
            int selected=fast.Select(site,modes,period.Pressure,.99f);
            t.Check(modes[selected].Supports(site) && (modes[selected].Preset=="Sustained")== (site%4==2),
                "持续狂暴仍为大盆专属 "+site);
            t.Check(fast.Select(site,fallback,period.Pressure,.99f) is >=0 and <4,"旧版四档兼容 "+site);
            bool eligible=true;
            for(int k=0;k<=100;k++){
                float p=float.Lerp(settings.Profiles[site%4].MinPressure,1,k/100f);
                int index=settings.Select(site,modes,p,(k*17%101)/101f);
                eligible&=index>=0 && modes[index].Supports(site) && settings.Thresholds[index]<=p;
            }
            t.Check(eligible,"低压不越级 "+site);
            period.Track(-1,10);t.Check(period.Phase==VentPhase.Warning,"临界沿用预警 "+site);
            period.Track(0,10);t.Check(period.Phase==VentPhase.Erupting,"进入主喷 "+site);
            period.Track(10,10);t.Check(period.Phase==VentPhase.Decline,"停止供浆后衰减 "+site);
            period.Recover();period.Step(1.2f);
            t.Check(period.Phase==VentPhase.Deep && period.Pressure==0,"恢复后重新深眠 "+site);
            period.Toggle(false);period.Step(5);
            t.Check(!period.Enabled && period.Cold==0 && modes[manual].Preset=="Medium","关掉自然周期恢复手动 "+site);
        }
        var mask=new ThawField(-110,-110,220,220);
        mask.Touch(0,0,0,10,0,2);mask.Touch(0,0,10,10,2,2);
        t.Check(mask.Count==0,"半径为零或已冷却的热源不创建融雪节点");
        mask.Touch(0,0,30,22,0,4);
        mask.Step(1,1,2,0);
        t.Check(mask.Exposure(0,0)==.5f && mask.Exposure(66,0)==0,"热源融雪只影响实际接触范围");
        mask.Step(2,1,2,1);
        t.Check(mask.Exposure(0,0)==1,"持续受热时积雪不会覆盖熔岩");
        mask.Stop(3);mask.Step(99,97,2,0);
        t.Check(mask.Exposure(0,0)==1,"无新降雪时露岩保留");
        mask.Step(100,1,2,.25f);
        t.Check(mask.Exposure(0,0)==.75f,"降雪逐步覆盖露岩");
        mask.Step(101,1,2,1);
        t.Check(mask.Count==0,"覆雪后释放局部融雪数据");

        var world=new GameWorld(32,32);
        world.AddVolcano(12,16,16,[(0,0,10,20)],[]);
        var source=world.Volcanoes[12];source.Begin((_,_)=>0);
        var small=source.EmitFragment(new(0,0,110),new(28,3,112),8,1,.07f,.1f);
        var large=source.EmitFragment(new(0,0,110),new(28,3,112),18,1,.07f,.1f);
        source.DriftRadius=settings.DriftRadius;source.WindAcceleration=new(12,0);
        for(int k=0;k<24;k++)world.Update(1f/60);
        t.Check(small.Started && small.Position.X>large.Position.X && small.Drift.X>0 && large.Drift==Vector2.Zero &&
            small.Position==small.At(small.Time),"风只影响实际释放的小飞石，碰撞与拖尾共用轨迹");
        var saved=small.At(small.Time);source.WindAcceleration=new(-13,0);
        t.Check(saved==small.At(small.Time),"中途转风不搬动在空中的飞石");
        source.Stop();t.Check(source.DriftRadius==0 && source.WindAcceleration==Vector2.Zero,"停喷清空风力");
        var rule=new OverlayRule("LAVA",.5f,8);
        var starter=new LavaSupply(12,8){RimCooling=2};
        world.GenerateOverlay(rule,8.5f,8.5f,starter);
        var tile=world.SurfaceOverlays[8*world.Width+8];
        t.Check(tile.Until[3*8+3]>tile.Until[3*8] && tile.Until[3*8+3]>world.SurfaceClock+7.9f,"雨天仅薄边提前凝固");
        for(int k=0;k<424;k++)world.Update(1f/60);
        t.Check(world.MoltenAt(8.48f,8.48f) && !world.MoltenAt(8.04f,8.48f),"退热后接触伤害与岩浆边缘一致");
        for(int y=0;y<32;y++)
        for(int x=0;x<32;x++)
        {
            float px=7+x/10f,py=7+y/10f;
            bool expected=false;
            for(int a=(int)MathF.Floor((px-.19f)*8);a<=(px+.19f)*8;a++)
            for(int b=(int)MathF.Floor((py-.19f)*8);b<=(py+.19f)*8;b++)
                if(world.SurfaceOverlays.TryGetValue((b>>3)*world.Width+(a>>3),out var cell))
                    expected|=cell.Until[(b&7)*8+(a&7)]>world.SurfaceClock;
            if(expected!=world.MoltenAt(px,py,.19f)){t.Check(false,"跨格接触应与逐点查询一致");return;}
        }
        t.Check(true,"跨格车辆接触查询 1024 组对照通过");
    }
}
#endif
