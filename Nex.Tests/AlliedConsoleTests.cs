#if NEX_BETA
using System.Collections.Generic;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class AlliedConsoleTests
{
    public static void Run(TestRunner t)
    {
        var defaults=new AlliedConsoleRules();
        var edited=defaults.Apply(UnitRules.ParseSections("[AlliedConsole]\nVehicleTabs=no\nBatch=3\nLensZoom=999\nHoldMs=385\n"));
        var merged=edited.Apply(UnitRules.ParseSections("[AlliedConsole]\nLensZoom=2\nBatch=bad\n"));
        t.Check(!edited.VehicleTabs && edited.Batch==3 && edited.LensZoom==6 && edited.HoldMs==385,
            "盟军交互 INI 识别开关、时序、批量并限制越界倍率");
        t.Check(!merged.VehicleTabs && merged.LensZoom==2 && merged.Batch==3 && defaults.Batch==5 && defaults.OriginalLabels,
            "分层覆盖保留既有值和原图默认值");
        var slower=defaults.Apply(UnitRules.ParseSections("[AlliedConsole]\nBuildStep1=38\n"));
        t.Equal(GameWorld.MaxProductionQueue,defaults.Apply(UnitRules.ParseSections("[AlliedConsole]\nBatch=99\n")).Batch,
            "批量下单不超过单类生产上限");
        t.Check(defaults.ConstructionStage(25)=="主体装配" && slower.ConstructionStage(25)=="基础施工"
            && slower.ConstructionStage(74)=="设备接入" && slower.ConstructionStage(98)=="系统自检"
            && slower.ConstructionStage(100)=="已上线","配置切换实际施工提示，满进度才显示上线");

        var w=new GameWorld(40,40);
        w.PlaceStructure(BuildingCatalog.ConstructionYard,0,2,2,4,4,0);
        w.PlaceStructure(BuildingCatalog.PowerPlant,0,6,2,2,2,0);
        var first=w.PlaceStructure(BuildingCatalog.Barracks,0,2,7,3,2,0)!;
        var other=w.PlaceStructure(BuildingCatalog.Barracks,0,10,7,3,2,0)!;
        t.Check(w.QueueSidebarUnit(first,"gi") && w.QueueSidebarUnit(first,"engineer")
            && w.QueueSidebarUnit(other,"gi"),"两条生产线分别下单");
        w.Update(1);
        var jobs=new List<ConsoleOrder>();
        w.ReadConsoleOrders(1,jobs);
        t.Equal(0,jobs.Count,"调度隐藏其他阵营订单");
        w.ReadConsoleOrders(0,jobs);
        t.Check(jobs.Count==3 && jobs[0].AtFront && !jobs[1].AtFront && jobs[2].AtFront,"只标记各厂队首");
        var a=jobs[0];var b=jobs[1];var c=jobs[2];
        int cash=w.Credits;
        float progress=a.Bill.Progress;
        t.Check(!w.MoveConsoleOrder(1,a.Bill,b.Bill) && !w.MoveConsoleOrder(0,a.Bill,c.Bill),
            "拒绝越权或跨生产线拖动");
        t.Check(progress>0 && w.MoveConsoleOrder(0,a.Bill,b.Bill),"支持移走已有进度的队首");
        w.ReadConsoleOrders(0,jobs);
        t.Check(jobs[0].Bill==b.Bill && jobs[1].Bill==a.Bill && jobs[0].AtFront && !jobs[1].AtFront
            && w.Credits==cash && jobs[1].Seconds==a.Seconds,"队列换序保留计时、付款和原订单");
        w.Update(.25f);
        t.EqualFloat(progress,a.Bill.Progress,"移至后方的订单暂停施工");
        t.Check(w.MoveConsoleOrder(0,a.Bill,b.Bill),"支持向前换序");
        int beforeCancel=w.Credits,paid=a.Bill.Paid;
        w.CancelActiveBill(0,"gi");
        t.Check(!w.MoveConsoleOrder(0,a.Bill,b.Bill) && w.Credits==beforeCancel+paid,"拖动中取消的订单只退实付金额且不能重新插入");
        t.Equal((long)w.Credits,10000L+w.ConsoleIncome-w.ConsoleExpenses,"收支含实际付款和退款");
        t.Check(w.ConsoleIncome>0 && w.ConsoleExpenses>0,"退款与支出单独统计");

        var sea=new GameWorld(16,16);
        sea.FillTerrain(8,0,8,16,TerrainType.Water);
        var ship=sea.Spawn("lcrf",0,10.5f,5.5f,1);
        var one=sea.Spawn("gtnk",0,7.5f,5.5f,2);
        var two=sea.Spawn("gtnk",0,7.5f,6.5f,2);
        foreach(var u in new[]{one,two}) { ship.Cargo.Add(u);u.EnterTransport(ship); }
        t.Check(!w.OrderSingleExit(0,ship,one) && !sea.OrderSingleExit(1,ship,one)
            && !sea.OrderSingleExit(0,ship,ship),"跨世界、跨阵营和非乘员指令无效");
        t.Check(sea.OrderSingleExit(0,ship,one) && one.IsLoaded && ship.PassengerAtExit(0)==two,
            "单人下车遵循间隔，保留原卸载顺序");
        for(int i=0;i<30;i++)sea.Update(.05f);
        t.Check(!one.IsLoaded && two.IsLoaded && !ship.IsUnloading && ship.Cargo.Count==1,
            "仅指定乘员下车并停止");
        sea.OrderUnloadAll(ship);
        for(int i=0;i<30;i++)sea.Update(.05f);
        t.Check(!two.IsLoaded && ship.Cargo.Count==0,"之后仍能正常全部卸载");

        var schedule=new WeatherScheduler(72);
        var control=new WeatherScheduler(72);
        schedule.Update(.1f,".tem");control.Update(.1f,".tem");
        var forecast=schedule.Forecast;
        t.Check(forecast.HasValue && forecast==schedule.Forecast,"排程预报稳定可读");
        bool agree=true;
        for(int i=0;i<500;i++)
        {
            _=schedule.Forecast;
            agree &= Equals(schedule.Update(1,".tem"),control.Update(1,".tem"));
        }
        t.Check(agree,"预报不改变天气时序或随机序列");
    }
}
#endif
