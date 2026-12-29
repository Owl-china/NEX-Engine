#if NEX_BETA
using System;
using System.IO;
using Nex.App;
using Nex.Core;
namespace Nex.Tests;

internal static class FrontierOptionsTests
{
    internal static void Run(TestRunner t)
    {
        var ini=UnitRules.ParseSections("""
            [Frontier]
            Credits=12345
            StartFaction=Soviet
            StartView=6
            StartWeather=Blizzard
            TechLevel=4
            [SkirmishArt.Frontier]
            AnimalLimit=155
            """);
        var form=new FrontierOptions([ini]);
        t.Check(form["Credits"]==12345 && form.Faction==Faction.Soviet && form.StartView==6 &&
            form.WeatherName=="Blizzard" && form["AnimalLimit"]==155 && form.Overrides()=="","项目 INI 作为默认值");
        form["Credits"]=0;
        form["TechLevel"]=1;
        form["Base"]=0;
        form["Tanks"]=0;
        form["Fleet"]=0;
        form["StartWeather"]=0;
        form["OceanSites"]=0;
        form["AnimalLimit"]=42;
        var delta=UnitRules.ParseSections(form.Overrides());
        var scene=new FrontierRules().Apply(ini).Apply(delta);
        var world=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        FrontierMap.Deploy(world,form.Faction,scene);
        t.Check(world.PlayerTechLevel==1 && world.Credits==0 && world.PlayerFaction==Faction.Soviet &&
            world.Units.Count==0 && world.Structures.Count==0 && scene.StartWeather==null,
            "自定义零资金、科技、空场与天气应用到新世界");
        var art=new SkirmishArtRules();
        art.Merge(ini);
        art.Merge(delta);
        t.Check(art.Resolve("tem","Frontier",0) is {AnimalLimit:42,OceanSites:0} &&
            art.Resolve("tem","001",0).AnimalLimit!=42,"生态和海域参数只覆盖前哨");
        var saved=form.Overrides();
        t.Check(!saved.Contains("StartFaction")&&!saved.Contains("StartView"),"只保存有变化的选项");
        var changed=UnitRules.ParseSections("[Frontier]\nStartFaction=Allied\nStartView=2");
        var loaded=new FrontierOptions([ini,changed],saved);
        t.Check(loaded.StartView==2 && loaded.Faction==Faction.Allied && loaded["Credits"]==0 &&
            loaded["TechLevel"]==1 && loaded.WeatherName==null,"重进沿用个人设置，其他值跟随项目更新");
        var corrupt=new FrontierOptions([ini],"[Frontier]\nTechLevel=20\nCredits=-800\nStartView=999\nStartWeather=Nonsense\nStudioLive=yes\n[SkirmishArt.Frontier]\nAnimalLimit=-99");
        t.Check(corrupt["TechLevel"]==10 && corrupt["Credits"]==0 && corrupt.StartView==8 &&
            corrupt.WeatherName=="Blizzard" && corrupt["AnimalLimit"]==0 &&
            !corrupt.Overrides().Contains("StudioLive"),"越界参数收敛，无效键或天气不覆盖项目值");
        var battle=new FrontierOptions([ini],"""
            [Frontier]
            Opponent=2
            OpponentSide=1
            OpponentDistance=26
            OpponentCredits=0
            ShortGame=yes
            Tanks=10
            GameSpeed=125
            BuildSpeed=200
            AllowSuperWeapons=no
            AllowMcvRedeploy=no
            AllowStolenTech=no
            AllowNavalCombat=no
            MultiEngineer=yes
            ExploreMap=yes
            Reveal=no
            Blackout=yes
            CaptureTeamSize=7
            """);
        var selection=new FrontierRules().Apply(UnitRules.ParseSections(battle.Overrides()));
        var test=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        FrontierMap.Deploy(test,Faction.Allied,selection);
        t.Check(selection is {Opponent:2,OpponentSide:1,OpponentDistance:26,OpponentCredits:0,
            ShortGame:true,GameSpeed:125} && test.Units.Count==10,"保存及加载电脑、节奏和十辆初始坦克");
        t.Check(!test.AllowSuperWeapons && !test.AllowMcvRedeploy && !test.AllowStolenTech &&
            !test.AllowNavalCombat && test.MultiEngineer && test.CaptureTeamSize==3 &&
            test.BlackoutDrill && test.BuildSpeedFactor==2 && test.Fog.IsExplored(1,1) && !test.Fog.FullVisibility,
            "作战规则、地形探索与断电部署到单局，个人文件不能改项目工程师人数");
        var bounds=new FrontierRules().Apply(UnitRules.ParseSections(
            "[Frontier]\nOpponent=22\nOpponentCredits=-500\nOpponentDistance=1\nGameSpeed=0\nBuildSpeed=9999\nCaptureTeamSize=4"));
        t.Check(bounds is {Opponent:4,OpponentCredits:-1,OpponentDistance:12,GameSpeed:25,BuildSpeed:500,CaptureTeamSize:4},
            "对手和速度范围及项目工程师人数");
        battle.Reset();
        t.Check(battle.Overrides()=="" && battle["Opponent"]==0 && battle["AllowNavalCombat"]==1 &&
            battle["GameSpeed"]==100 && battle["OpponentCredits"]==-1,"恢复默认清空作战选项");
        string file=Path.Combine(Path.GetTempPath(),$"nex-frontier-{Guid.NewGuid():N}.ini");
        try
        {
            form.Save(file);
            var restored=new FrontierOptions([ini],File.ReadAllText(file));
            t.Check(restored.Overrides()==saved,"开局后个人 INI 保存及重新读取");
            restored.Reset();
            restored.Save(file);
            t.Check(new FrontierOptions([ini],File.ReadAllText(file)).Overrides()=="","重置后清除旧的个人覆盖");
        }
        finally {File.Delete(file);}
        form.Reset();
        t.Check(form.Overrides()=="" && form["Credits"]==12345 && form["TechLevel"]==4,"恢复项目默认");
    }
}
#endif
