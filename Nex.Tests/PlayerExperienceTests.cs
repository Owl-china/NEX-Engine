#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.Core;
using Nex.App;

namespace Nex.Tests;

internal static class PlayerExperienceTests
{
    internal static void Run(TestRunner t)
    {
        var config=new PlayerExperience().Apply(UnitRules.ParseSections(
            "[PlayerExperience]\nKeepMcvHealth=yes\nRespectSelection=yes\nSharedOnlineMs=900\nMinStartCells=25\nStopOnNoPath=yes"));
        var overrideConfig=config.Apply(UnitRules.ParseSections(
            "[PlayerExperience]\nSharedOnlineMs=0\nGuideSeconds=0\nAlertCount=99\nConfirmExit=no\nReviewKey=0\n"));
        t.Check(config.SharedOnlineMs==900 && overrideConfig is {SharedOnlineMs:0,GuideSeconds:0,AlertCount:16,
            ConfirmExit:false,ReviewKey:0,KeepMcvHealth:true},"分层覆盖公共上线、引导、回看与提示上限");
        GameWorld Fixture(PlayerExperience cfg)
        {
            var w=new GameWorld(FrontierMap.Width,FrontierMap.Width){Experience=cfg};
            FrontierMap.Deploy(w,Faction.Allied,new FrontierRules{Base=false,Fleet=false,Tanks=0,Opponent=0});
            return w;
        }
        static void Advance(GameWorld w,int frames)
        {
            for(int i=0;i<frames;i++) w.Update(1f/60);
        }
        foreach(bool deck in new[]{false,true})
        {
            var w=Fixture(config);
            if(deck) w.Avionics=new AvionicsRules{OnlineMs=7500};
            foreach(int owner in new[]{0,1})
            {
                var site=w.PlaceStructure("power",owner,20+owner*12,20,2,2,300,false)!;
                t.EqualFloat(.9f,w.SiteOnlineSeconds,"界面不改变本局公共延迟");
                w.Update(site.BuildSeconds+.1f);
                t.Check(site.IsUnderConstruction && site.CommissionLeft>0,"双方均等待公共时长");
                Advance(w,56);
                t.Check(!site.IsUnderConstruction,"上线后立即可用");
            }
        }
        var radar=new DrawerRules();
        t.Check(radar.ShowMiniRadarLayers(true,false,false) && !radar.ShowMiniRadarLayers(true,false,true) &&
            !radar.ShowMiniRadarLayers(false,false,false) && !radar.ShowMiniRadarLayers(true,true,false),
            "小雷达离线、低电或受扰时不显示图层、不响应工厂点击");
        t.Check(!radar.CanPickRadarFactory(true,true) && !radar.CanPickRadarFactory(false,false) &&
            radar.CanPickRadarFactory(true,false),"雷达保护部队选择，隐藏生产图层时不拾取工厂");
        var compat=radar.Apply(UnitRules.ParseSections("[AlliedDrawer]\nRadarKeepUnits=no\nRadarFactoryLayerOnly=no"));
        t.Check(compat.CanPickRadarFactory(false,true) && !(compat with {RadarLayers=false}).CanPickRadarFactory(true,false),
            "雷达兼容开关可分层覆盖，禁用图层时不拾取");
        var alarms=new RecentAttacks();
        t.Check(alarms.Record(10,10,1,config)&&!alarms.Record(11,10,2,config)&&alarms.Record(60,60,3,config),
            "近距离连续受击仅更新同一位置");
        var peek=alarms.Next(4,config,false);
        t.Check(peek is {X:60,Count:2} && alarms.Next(4,config,true)==peek && alarms.Next(4,config,true) is {X:11},
            "预览不消费警报，短按从预览位置轮巡");
        t.Check(alarms.Next(23,config,false) is {X:60,Count:1} && alarms.Next(24,config,false)==null &&
            alarms.Next(24,config,true)==null,"过期位置无法预览或跳转");
        alarms.Record(1,1,25,config);
        alarms.Record(30,30,26,config);
        alarms.Record(60,60,27,config);
        alarms.Next(28,config,true);
        alarms.Next(28,config,true);
        alarms.Record(1,1,42,config);
        alarms.Record(30,30,43,config);
        t.Check(alarms.Next(48,config,true) is {X:1,Number:2,Count:2},"前项过期后仍定位到轮巡中的下一处");
        alarms.Clear();
        t.Check(alarms.Next(0,config,false)==null,"新对局不沿用上一局位置");
        var mine=Fixture(config);
        mine.AddOreField(72,72,2,80);
        var truck=mine.Spawn("harv",0,65.5f,69.5f,2f);
        mine.OrderHarvest(truck,72,72);
        mine.CancelHarvest(truck);
        var keyPath=Path.Combine(Path.GetTempPath(),Path.GetRandomFileName());
        try
        {
            var keys=KeyBindings.Load(keyPath);
            t.Check(mine.MiningResumeSeconds(truck)>0 && Ra2Game.MinerHelp(mine,truck,keys)?.Contains("自动复工")==true,
                "普通中断读取真实复工计时");
            mine.OrderPlayerStop(truck);
            t.Check(mine.MiningPaused(truck) && mine.MiningResumeSeconds(truck)==null &&
                Ra2Game.MinerHelp(mine,truck,keys)?.Contains("Alt+H")==true,"明确停采只提示恢复键，不显示倒计时");
            var draft=keys.Copy();
            (draft["NexHarvest"],draft["StopObject"])=(draft["StopObject"],draft["NexHarvest"]);
            t.Check(keys.Save(draft,keyPath) && Ra2Game.MinerHelp(mine,truck,keys)?.Contains("S 自动采矿")==true,
                "复工提示同步玩家实际改键");
            draft["NexHarvest"]=0;
            t.Check(keys.Save(draft,keyPath) && Ra2Game.MinerHelp(mine,truck,keys)?.Contains("未绑定")==true,
                "取消绑定不显示旧按键");
        }
        finally { File.Delete(keyPath); }
        mine.OrderHarvest(truck);
        t.Check(!mine.MiningPaused(truck) && mine.AssignedMineOf(truck)==null && mine.MiningResumeSeconds(truck)==null,
            "采矿指令恢复自动派矿并清空停采提示");
        t.Check(!new UnitDetailStyle().Apply(UnitRules.ParseSections("[UnitDetails]\nShowMinerHelp=no")).ShowMinerHelp,
            "矿车操作提示可独立关闭");
        var field=Fixture(config);
        var yard=field.PlaceStructure(BuildingCatalog.ConstructionYard,0,76,78,4,4,0)!;
        yard.TakeDamage(yard.MaxHp*.4f);
        field.SelectStructure(yard);
        t.Check(field.BeginPackStructure(yard,77.5f,79.5f),"收起受损基地");
        var tank=field.Spawn("gtnk",0,90.5f,80.5f,2);
        field.Select(tank);
        Advance(field,120);
        var mcv=field.Units.Single(x=>x.Type=="amcv");
        t.Check(field.Selected==tank && Math.Abs(mcv.Hp/mcv.MaxHp-.6f)<.001f,"收起后不夺走新选择且继承耐久");
        mcv.Deploy();
        Advance(field,150);
        var restored=field.Structures.Single(s=>BuildingCatalog.IsConstructionYard(s.Type));
        t.Check(!restored.IsUnderConstruction && Math.Abs(restored.Hp/restored.MaxHp-.6f)<.001f,
            "再次展开不免费修复");
        t.Check(!field.CanSettle(null,76,78,4,4) && field.CanSettle(null,80,80,4,4),
            "补车与展开复用同一地基占用规则");
        field.FillTerrain(108,0,4,FrontierMap.Width,TerrainType.Water);
        field.OrderMove(tank,90.5f,92.5f);
        Advance(field,20);
        t.Check(tank.State==UnitState.Moving,"可达移动已开始");
        field.OrderMove(tank,118.5f,99.5f);
        t.Check(tank.State!=UnitState.Moving,"跨不可达水域不会沿旧路线移动");
        var antiAir=field.Spawn("aegis",0,108.5f,80.5f,2);
        var enemy=field.Spawn("htnk",1,100.5f,80.5f,2);
        t.Check(field.TryOrderAttack([antiAir],enemy)==null && field.TryOrderAttack([antiAir,tank],enemy)==tank,
            "全员拒绝和部分接受采用实际应答者");
        t.Check(field.TryOrderLoad([tank],antiAir)==null,"不能运载时不应答");
        var text=new BattleReport(field,"中等","盟军","五境前哨").ToText("fixture");
        t.Check(text.Contains("五境前哨") && text.Contains("采矿收入") && text.Contains("终局仍存") &&
            text.Contains(GameWorld.BaseObjective),"战报带地图、规则、账本与目标类别");
    }
}
#endif
