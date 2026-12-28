#if NEX_BETA
using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;

internal static class AvionicsTests
{
    public static void Run(TestRunner t)
    {
        var cfg=new AvionicsRules().Apply(UnitRules.ParseSections("[AlliedAvionics]\nOnlineMs=850\nKeyRadar=0\nMarkerLimit=900\nCancelRefund=75\nUpgradeCost=255\nUpgradeMs=400\nScanRadius=15\nRepairPercent=11\n"));
        var other=cfg.Apply(UnitRules.ParseSections("[AlliedAvionics]\nUpgrade=no\nOnlineMs=?\n"));
        t.Check(cfg.OnlineMs==850 && cfg.KeyRadar==0 && cfg.MarkerLimit==64 && !other.Upgrade && other.OnlineMs==850,
            "航电配置分层、无绑定与越界回退");
        var motion=cfg.Apply(UnitRules.ParseSections("[AlliedAvionics]\nPanelSlideMs=700\nNoticeSlideMs=-1"));
        t.Check(cfg.PanelSlideMs==200 && cfg.NoticeSlideMs==140 &&
            motion.PanelSlideMs==500 && motion.NoticeSlideMs==0 &&
            motion.Apply(UnitRules.ParseSections("[AlliedAvionics]\nNoticeSlideMs=bad"))==motion,
            "航电面板与消息过渡的默认值、限幅及分层覆盖");
        var slide=new Nex.App.HudSlide();
        slide.Update(true,0,200,true);
        t.Check(slide.Offset(340,1)==340 && slide.Reveal==0,"面板起点在屏幕外");
        slide.Update(true,.1f,200,true);
        t.Check(slide.Offset(340,1)==85 && slide.Offset(64,1)==16,"指令栏、天气栏共用减速曲线");
        slide.Update(false,.1f,200,true);
        t.Check(slide.Retracting && slide.Offset(340,1)==85,"折返保留位置，命中立即失效");
        slide.Update(false,.2f,200,true);
        t.Check(!slide.Retracting && slide.Reveal==0,"面板收起完成");
        t.Check(slide.Notice(0,1,1000,140,true)==0 && slide.Notice(.14f,1,1000,140,true)==1 &&
            slide.Notice(.93f,1,1000,140,true) is >.74f and <.76f &&
            slide.Notice(1,1,1000,140,true)==0,"消息按时出现并在时限内退场");
        t.Check(slide.Notice(2,3,1000,140,false)==1 && slide.Notice(3,3,1000,140,false)==0,
            "关闭动效不改变消息时限");
        var floating=cfg.Apply(UnitRules.ParseSections("[AlliedAvionics]\nRailShortcuts=no"));
        t.Check(cfg.RailShortcuts && !floating.RailShortcuts &&
            floating.Apply(UnitRules.ParseSections("[AlliedAvionics]\nRailShortcuts=?"))==floating &&
            floating.Apply(UnitRules.ParseSections("[AlliedAvionics]\nRailShortcuts=yes"))==cfg &&
            floating.KeyWeather==cfg.KeyWeather && floating.KeyMark==cfg.KeyMark,
            "侧栏快捷键布局独立于天气与标记键位，支持分层覆盖");
        const string plant=BuildingCatalog.PowerPlant;
        var w=new GameWorld(48,48){Avionics=cfg};
        var s=w.PlaceStructure(plant,0,2,2,2,2,500,false)!;
        t.Check(w.Credits==9500 && s.BuildProgress==0 && s.IsUnderConstruction,"落地立即开工并扣款一次");
        t.Check(w.ToggleSite(s),"可以暂停施工");
        w.Update(1);
        t.Check(s.BuildProgress==0 && w.ToggleSite(s),"暂停冻结现场进度");
        w.Update(s.BuildSeconds+.01f);
        t.Check(s.BuildProgress==1 && s.IsUnderConstruction && w.PowerOutputFor(0)==0 && s.CommissionLeft>0,
            "待上线设施不发电");
        w.Update(.5f);
        t.Check(!w.HasCompletedStructure(0,plant),"等待阶段不解锁科技");
        w.Update(.4f);
        t.Check(w.HasCompletedStructure(0,plant)&&w.PowerOutputFor(0)>0&&!w.WithdrawSite(s),"按自定义时长接入电网，不能重复退款");
        var b=w.PlaceStructure(plant,0,6,2,2,2,400,false)!;
        bool loss=false;
        w.CombatLoss+=(_,_,_)=>loss=true;
        t.Check(w.WithdrawSite(b)&&!w.WithdrawSite(b)&&w.Credits==9400&&!loss,"撤销按实付比例结算一次，并排除主动拆除");
        var f=w.PlaceStructure(BuildingCatalog.WarFactory,0,9,2,5,3,0)!;
        var enemy=w.PlaceStructure(BuildingCatalog.WarFactory,1,15,2,5,3,0)!;
        t.Check(!w.ToggleLine(enemy)&&!w.UpgradeFactory(enemy)&&!w.NeedsUpgrade(1,"bfort"),"不接管敌方的科技或工厂");
        int funds=w.Credits;
        t.Check(w.NeedsUpgrade(0,"bfort")&&w.UpgradeFactory(f)&&!w.UpgradeFactory(f)&&w.Credits==funds-255,"升级只扣一次且按配置计费");
        w.BlackoutDrill=true;
        w.Update(.5f);
        t.Check(!f.Upgraded && f.UpgradeLeft>0,"停电暂停升级");
        w.BlackoutDrill=false;
        w.Update(.5f);
        t.Check(f.Upgraded && !w.NeedsUpgrade(0,"bfort") && !w.UpgradeFactory(f),"供电恢复，升级到二级");
        f.TakeDamage(f.MaxHp);
        w.Update(.1f);
        t.Check(loss&&w.NeedsUpgrade(0,"bfort"),"唯一的二级工厂损失后恢复科技限制");
        w.PlaceStructure(BuildingCatalog.ConstructionYard,0,2,10,4,4,0);
        var a=w.PlaceStructure(BuildingCatalog.Barracks,0,9,10,3,2,0)!;
        var d=w.PlaceStructure(BuildingCatalog.Barracks,0,9,15,3,2,0)!;
        var jobs=new List<ConsoleOrder>();
        t.Check(w.QueueSidebarUnit(a,"gi")&&w.QueueSidebarUnit(d,"gi")&&w.ToggleLine(a),"同名订单按生产设施区分");
        w.Update(.5f);
        w.ReadConsoleOrders(0,jobs);
        t.Check(jobs.Count==2 && jobs[0].Bill.Progress==0 && jobs[1].Bill.Progress>0,"仅暂停一条生产线");
        w.ToggleLine(a);
        w.Update(.25f);
        int cash=w.Credits;
        var bill=jobs[0].Bill;
        t.Check(bill.Progress>0 && w.WithdrawOrder(bill) && !w.WithdrawOrder(bill)&&w.Credits==cash+bill.Paid,"按具体订单退款，过期点击无效");
        var tank=w.Spawn("gtnk",0,20,20,1);
        tank.TakeDamage(tank.MaxHp*.5f);
        float health=tank.Hp;
        t.Check(w.UseFieldAbility(tank)&&tank.Hp>health&&!w.UseFieldAbility(tank),"应急抢修与独立冷却");
        t.EqualFloat(health+tank.MaxHp*.11f,tank.Hp,"自定义维修比例");
        var ifv=w.Spawn("fv",0,26,26,1);
        t.Check(w.UseFieldAbility(ifv)&&ifv.AbilityReadyAt>w.MatchSeconds,"空载步兵车可用侦察脉冲");
        w.Fog.Recompute(w,0);
        t.Check(w.Fog.IsVisible(38,26),"侦察扩展实际视野");
        w.Update(cfg.ScanSeconds+.1f);
        w.Fog.Recompute(w,0);
        t.Check(!w.Fog.IsVisible(38,26),"侦察到期后恢复常规视野");
        var list=new List<Unit>{tank};
        t.Check(!w.LandingClear(list,44,44)&&!w.LandingClear(list,2,2),"迷雾和楼体阻挡传送");
        w.Fog.RevealAll();
        t.Check(!w.LandingClear(list,44,44),"仅探索过的地形仍不能作为落点");
        t.Check(w.LandingClear(list,21,21),"合法可见落点");
        var old=new GameWorld(16,16);
        var oldSite=old.PlaceStructure(plant,0,2,2,2,2,500,false)!;
        old.Update(oldSite.BuildSeconds+.01f);
        t.Check(!oldSite.IsUnderConstruction && oldSite.CommissionLeft==0 && !old.NeedsUpgrade(0,"bfort")
            && !old.ToggleLine(a)&&!old.UpgradeFactory(f)&&!old.UseFieldAbility(ifv),"经典与旧增强对局不启用航电机制");
        var boatWorld=new GameWorld(16,16){Avionics=cfg};
        boatWorld.FillTerrain(8,0,8,16,TerrainType.Water);
        var boat=boatWorld.Spawn("lcrf",0,10.5f,5.5f,1);
        var cargo=boatWorld.Spawn("gtnk",0,7.5f,5.5f,2);
        boat.Cargo.Add(cargo);cargo.EnterTransport(boat);
        t.Check(boatWorld.UseFieldAbility(boat)&&boat.UnloadDelay<.35f,"快速卸载使用专属间隔");
        for(int i=0;i<6;i++)boatWorld.Update(.05f);
        t.Check(!cargo.IsLoaded&&!boat.IsUnloading,"快速卸载沿用有效落点判定");
    }
}
#endif
