#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;
using Nex.App;

namespace Nex.Tests;

internal static class LabOptionsTests
{
    internal static void Run(TestRunner t)
    {
        var sources=UnitRules.ParseSections("""
            [Frontier]
            Credits=60990
            TechLevel=4
            StartView=3
            [ProvingGroundSetup]
            StartView=9
            StartFaction=Soviet
            StartWeather=Rain
            Credits=32450
            LabHour=22
            Tanks=2
            [PerformanceSetup]
            StressPerSide=4000
            GameSpeed=125
            PerformanceHud=yes
            """);
        var maps=new[]{MenuAction.OpenFrontier,MenuAction.OpenFrontierVolcano,MenuAction.OpenProvingGround,MenuAction.OpenPerfTest};
        t.Check(maps.Select(FrontierOptions.PathFor).Distinct().Count()==4,"四张图个人路径互相独立");
        foreach(var action in maps)
        {
            var options=new FrontierOptions([sources],action:action);
            var keys=FrontierSetup.Keys(action).ToArray();
            t.Check(keys.Length==keys.Distinct().Count() && keys.All(k=>!options.Changed(k)) &&
                options.Overrides().Length==0,options.Title+" 字段唯一且沿用本图默认");
            options["GameSpeed"]=75;
            options["StartFaction"]=1;
            var restored=new FrontierOptions([sources],options.Overrides(),action);
            t.Check(restored.Selection().GameSpeed==75 && restored.Faction==Faction.Soviet,options.Title+" 个人配置往返");
            restored.Reset();
            t.Check(restored.Overrides().Length==0,options.Title+" 恢复本图默认");
        }
        var lab=new FrontierOptions([sources],action:MenuAction.OpenProvingGround);
        t.Check(lab.StartView==9 && lab.ViewCount==10 && lab["Credits"]==32450 && lab["LabHour"]==22 &&
            lab.WeatherName=="Rain" && lab["TechLevel"]==0,"综合图可选最后一个观测点，不继承五境科技上限");
        lab["LabHour"]=1;
        lab["LockHour"]=1;
        lab["HideWeatherPanel"]=1;
        lab["LabAnimalLimit"]=0;
        lab["Fleet"]=0;
        lab["TechLevel"]=5;
        lab["BuildSpeed"]=175;
        var labRules=new FrontierOptions([sources],lab.Overrides(),MenuAction.OpenProvingGround).Selection();
        var world=new GameWorld(24,24);
        FrontierMap.ApplyBattleRules(world,labRules);
        t.Check(labRules is {LabHour:1,LockHour:true,HideWeatherPanel:true,LabAnimalLimit:0,Fleet:false}
            && world.PlayerTechLevel==5 && world.BuildSpeedFactor==1.75f,"观测时间、面板、舰队和对局规则生效");
        var perf=new FrontierOptions([sources],lab.Overrides(),MenuAction.OpenPerfTest);
        t.Check(perf.ViewCount==0 && perf["StressPerSide"]==4000 && perf["GameSpeed"]==125 &&
            perf["PerformanceHud"]==1 && perf.Overrides()=="","性能场不接受其他图的设置");
        var limit=new FrontierOptions([sources],"[PerformanceSetup]\nStressPerSide=25000\nCredits=0\nOpponent=3\nStartView=8",MenuAction.OpenPerfTest);
        t.Check(limit["StressPerSide"]==20000 && limit.Selection().Opponent==0 && !limit.Overrides().Contains("Credits"),
            "压测规模受限，过滤不适用的经济、电脑和镜头参数");
        var volcano=new FrontierOptions([sources],"[Frontier]\nFleet=yes\nOpponent=4\nCredits=5800\nTechLevel=1\nGameSpeed=50\nAllowSuperWeapons=no",MenuAction.OpenFrontierVolcano);
        t.Check(volcano.ViewCount==9 && volcano.StartView==FrontierVolcano.SummitView && volcano["Tanks"]==5 &&
            volcano["VolcanoScale"]==63 && volcano["AshDensity"]==105 && !volcano.Overrides().Contains("Opponent"),
            "火山使用独立布局，屏蔽电脑与预置舰船开关");
        var rules=volcano.Selection();
        var camp=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        FrontierMap.Deploy(camp,Faction.Allied,rules,camp:volcano.Volcano!.Camp,interactive:true);
        t.Check(camp.Credits==5800 && camp.PlayerTechLevel==1 && !camp.AllowSuperWeapons && rules.GameSpeed==50,
            "火山哨站加载资金、科技、游戏速度和作战限制");
        var standard=new FrontierOptions([sources],lab.Overrides());
        t.Check(standard.StartView==3 && standard["Credits"]==60990 && standard["TechLevel"]==4 &&
            FrontierSetup.Keys(standard.Action).Count()==36,"五境原设置和视角保留");
    }
}
#endif
