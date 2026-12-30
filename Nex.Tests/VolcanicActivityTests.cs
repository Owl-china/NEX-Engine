#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.App;
using static System.MathF;

namespace Nex.Tests;

internal static class VolcanicActivityTests
{
    internal static void Run(TestRunner t)
    {
        string folder=Path.Combine(AppContext.BaseDirectory,"Volcanic");
        string config=Path.Combine(folder,"terrain-activity.ini");
        string climate=Path.Combine(folder,"eruption-climate.ini");
        string pulses=Path.Combine(folder,"eruption-pulses.ini");
        var modes=Ra2Game.WaveTrain.Load(File.ReadAllLines(pulses),out int selected);
        var calendar=EruptionClimate.Open(climate);
        var rules=TerrainActivityRules.Parse(File.ReadAllText(config));
        // The playlist has no scalar default. SeaEruptionTests checks the
        // identity, interval and full weighted contents of each shipped group.
        var defaults=new TerrainActivityRules { Eruptions=new()
        {
            Groups=rules.Eruptions.Groups,
            Audio=new() { Cues=rules.Eruptions.Audio.Cues }
        } };
        t.Check(rules==defaults,"火山动态所有标量默认值与 Beta 输出的 INI 一致");
        var invalid=TerrainActivityRules.Parse("""
            [activity]
            Shape=0
            Travel=99
            Drops=800
            [sea]
            Spacing=9
            Bubbles=300
            Period=NaN
            [Rock]
            Spacing=1200
            Stones=-21
            Clearance=-9
            [Air]
            Ash=10001
            Wind=-401
            Embers=-1
            Refraction=999
            """);
        t.Check(invalid is {Shape:1,Travel:2,Drops:120,SeaSpacing:55,Bubbles:1.6f,BankSpacing:640,
            Stones:0,Clearance:0,Ash:100,Wind:-120,Embers:0,Refraction:2} && invalid.SeaPeriod==rules.SeaPeriod,
            "动态火山按节限幅，拒绝非有限时长");
        const int seed=7351;
        TerrainActivity Clock(TerrainActivityRules cfg)=>new(cfg,calendar,modes,selected,seed);
        var quick=Clock(rules);
        quick.Preview();
        var train=modes[selected];
        t.Check(quick.Phase==VentPhase.Warning && quick.Age==-train.Warning && quick.Events==1,
            "快速预览进入已配置的整段预警");
        quick.Advance(train.Warning-.5f);
        t.Check(quick.Warning>.5f && quick.BuildUp>0 && quick.Pressure==0,"预警先蓄压，不提前喷浆");
        quick.Input(true);
        quick.Advance(train.Warning+.5f);
        t.Check(quick.Phase==VentPhase.Erupting && Abs(quick.Age-.5f)<.0001f &&
            quick.Pressure==train.Pressure(.5f) && quick.BuildUp==train.BuildUp(.5f) &&
            quick.FlowTime>quick.Time && quick.Events==1,"脉冲沿用原波形，空格不叠加喷发");
        float expectedTime=quick.FlowTime,expectedHeat=quick.Heat;
        quick.Advance(train.Warning+.5f);
        t.Check(quick.FlowTime==expectedTime && quick.Heat==expectedHeat,"重复渲染同一帧不推进热量或流速");
        quick.Advance(train.Warning+train.Tail+1);
        t.Check(quick.Phase==VentPhase.Decline,"最后一波之后进入衰减");
        quick.Advance(train.Warning+train.End+.2f);
        quick.Input(true);
        t.Check(quick.Events==1 && quick.Phase==VentPhase.Recovery && quick.Pressure==0 && quick.Heat<expectedHeat,
            "波列结束恢复，持续按键不重复触发");
        quick.Input(false);
        quick.Input(true);
        t.Check(quick.Events==2 && quick.Phase==VentPhase.Warning,"释放空格后可以再次预警");
        var steady=Clock(rules);
        var skipped=Clock(rules);
        HashSet<VentPhase> phases=new();
        float previous=-1;
        bool monotone=true;
        for(int frame=0;frame<=240*320;frame++)
        {
            steady.Advance(frame/240f);
            monotone&=steady.FlowTime>previous;
            previous=steady.FlowTime;
            phases.Add(steady.Phase);
        }
        skipped.Advance(320);
        t.Check(monotone && steady.Events>=2 && phases.IsSupersetOf(new[]{VentPhase.Deep,VentPhase.Dormant,
            VentPhase.Active,VentPhase.Charge,VentPhase.Warning,VentPhase.Erupting,VentPhase.Decline,VentPhase.Recovery}),
            "自然周期经历深眠至恢复并再次喷发，240Hz 下无倒流");
        t.Check(steady.Events==skipped.Events && steady.Phase==skipped.Phase &&
            steady.Heat==skipped.Heat && steady.FlowTime==skipped.FlowTime &&
            steady.Pressure==skipped.Pressure,"跳帧和逐帧推进得到相同的喷发、热量和流场");
        skipped.Advance(0);
        skipped.Advance(320);
        t.Check(steady.FlowTime==skipped.FlowTime && steady.Heat==skipped.Heat,"回到开局再推进可复现");
        var off=Clock(rules with {Enabled=false});
        off.Preview();off.Input(true);off.Advance(600);
        t.Check(off.Phase==VentPhase.Off && off.FlowTime==600 && off.Heat==0,"关闭增强后保留原流速");
        var missing=TerrainActivity.Open(config,config+".absent",pulses,seed);
        missing.Preview();missing.Advance(60);
        t.Check(missing.Phase==VentPhase.Off && missing.CrustShare==train.CrustShare,
            "缺少周期表时仍保留原岩浆结壳配置");
        var noTrain=new TerrainActivity(rules,calendar,[],0,seed);
        noTrain.Preview();noTrain.Advance(500);
        t.Check(noTrain.Phase==VentPhase.Off && noTrain.CrustShare==Ra2Game.WaveTrain.DefaultCrustShare,
            "波列不可用时回退日常活动，不触发空波列");
        var overrideFile=Path.GetTempFileName();
        try
        {
            File.WriteAllText(overrideFile,"[Activity]\nManual=0\nQuickPreview=0\nStartCharge=-1\n[Sea]\nBubbles=0\n[Air]\nRefraction=0\n");
            var changed=TerrainActivity.Open(overrideFile,climate,pulses,seed);
            changed.Preview();changed.Input(true);changed.Advance(1);
            t.Check(changed.Phase==VentPhase.Deep && changed.Events==0 && changed.Cold>0 &&
                changed.Config.Bubbles==0 && changed.Config.Refraction==0,"改写 INI 并重读后从深眠开始，关闭手动触发、气泡和折射");
            File.WriteAllText(overrideFile,"[Activity]\nCycle=0\n");
            var ambient=TerrainActivity.Open(overrideFile,climate,pulses,seed);
            ambient.Preview();ambient.Advance(500);
            t.Check(ambient.Config.Enabled && ambient.Events==0 && ambient.Phase==VentPhase.Off,
                "可以单独关闭喷发而保留日常地形");
        }
        finally {File.Delete(overrideFile);}

        var skin=VolcanicTerrain.BubbleDetail(Ra2Game.BasaltSkin);
        t.Check(skin.Length==256*256*4 && skin.AsSpan().SequenceEqual(VolcanicTerrain.BubbleDetail(Ra2Game.BasaltSkin))
            && skin.Where((_,i)=>i%4==3).All(x=>x==255) && skin.Where((_,i)=>i%4==1).Distinct().Count()>60,
            "气泡复用玄武岩纹理，冷壳明暗分布稳定，透明度交由弧面控制");
        var mask=VolcanicTerrain.JointPixels();
        bool edges=true;
        for(int j=0;j<512;j++)
            foreach(int col in new[]{0,63,64,127})edges&=mask[(j*128+col)*4+3]==0;
        t.Check(mask.Length==128*512*4 && edges && mask.AsSpan().SequenceEqual(VolcanicTerrain.JointPixels()),
            "地裂冷壳与发光内层边缘透明，生成可重复");
        var basis=new VolcanicRules();
        t.Check(Ra2Game.VolcanicView(basis,8)==Ra2Game.VolcanicView(basis,5) &&
            Ra2Game.VolcanicView(basis,9)==basis,"预警镜头复用原裂谷和群岛");
        t.Check((basis with {DrillUnits="bad|GTNK,63,65|fv,?,15"}).DrillOrders().Single()==("gtnk",63,65),
            "地裂留白与车辆出生读取同一组初始位置并忽略损坏项");
        foreach(int view in new[]{1,5})
        {
            var settings=Ra2Game.VolcanicView(basis,view);
            using var low=new VolcanicTerrain(settings,GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080));
            using var high=new VolcanicTerrain(settings,GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080));
            t.Check(low.Boils.Count>0 && low.Banks.Count>0 && low.Fissures.Count>0 &&
                low.Boils.SequenceEqual(high.Boils) &&
                low.Banks.Select(x=>x.Impact).SequenceEqual(high.Banks.Select(x=>x.Impact)) &&
                low.Fissures.Select(x=>x.Root).SequenceEqual(high.Fissures.Select(x=>x.Root)),
                settings.Title+" 极低到超高使用相同的沸点、崖口与气孔");
            t.Check(low.Boils.All(b=>low.Distance(b.Position.X,b.Position.Y)<-30) &&
                low.Banks.All(b=>low.Distance(b.Impact.X,b.Impact.Y)<-20 && b.Lip.Y<b.Impact.Y) &&
                low.Fissures.All(f=>low.Distance(f.Root.Position.X,f.Root.Position.Y+settings.Relief*15)>0),
                settings.Title+" 气泡、落石和地裂分布符合实际高差与岸线");
            var passability=high.Map.Tiles.Select(c=>high.At(c.X,c.Y)).ToArray();
            low.Activity.Preview();high.Activity.Preview();
            high.Activity.Advance(13.4f);
            low.Activity.Advance(5);low.Activity.Advance(13.4f);
            t.Check(low.Activity.Heat==high.Activity.Heat && low.Activity.FlowTime==high.Activity.FlowTime &&
                passability.SequenceEqual(high.Map.Tiles.Select(c=>high.At(c.X,c.Y))),
                settings.Title+" 画质与喷发均不改变地格、通行和喷发节奏");
        }
    }
}
#endif
