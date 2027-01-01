#if NEX_BETA
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class SidebarProductionTests
{
    public static void Run(TestRunner t)
    {
        var exits=new GameWorld(60,60);
        exits.PlaceStructure(BuildingCatalog.ConstructionYard,0,2,2,4,4,0);
        exits.PlaceStructure(BuildingCatalog.PowerPlant,0,7,2,2,2,0);
        var west=exits.PlaceStructure(BuildingCatalog.Barracks,0,3,12,3,2,0)!;
        var east=exits.PlaceStructure(BuildingCatalog.Barracks,0,43,12,3,2,0)!;
        var vehicles=exits.PlaceStructure(BuildingCatalog.WarFactory,0,23,22,5,4,0)!;
        var enemy=exits.PlaceStructure(BuildingCatalog.Barracks,1,33,42,3,2,0)!;
        t.Check(exits.SetPrimaryExit(west) && exits.QueueSidebarUnit(west,"gi"),"主兵营开始生产");
        exits.Update(2);
        var bill=exits.ActiveBill(0,"gi")!;
        float progress=bill.Progress;
        t.Check(exits.SetPrimaryExit(east) && exits.SetPrimaryExit(vehicles) && !exits.SetPrimaryExit(enemy)
            && east.PrimaryExit && vehicles.PrimaryExit && !west.PrimaryExit && progress>0 &&
            exits.ActiveBill(0,"gi")==bill && bill.Progress==progress,"切换主厂不变更进度、其他类别和敌方");
        for(int i=0;i<600 && exits.Units.Count==0;i++)exits.Update(.1f);
        t.Check(exits.Units.Count==1 && exits.Units[0].X>35,"在产步兵改从新主兵营出厂");
        east.Capture(1);
        t.Check(!east.PrimaryExit && exits.QueueSidebarUnit(west,"gi"),"易主清除主厂");
        for(int i=0;i<600 && exits.Units.Count==1;i++)exits.Update(.1f);
        t.Check(exits.Units.Count==2 && exits.Units[1].X<15,"失去主厂恢复原出口");

        var w = new GameWorld(40, 40);
        foreach (string type in new[] { BuildingCatalog.PowerPlant, BuildingCatalog.SovietPowerPlant })
        {
            var map = new GameWorld(40, 40);
            var def = BuildingCatalog.Get(type);
            t.Check(!BuildPlacement.CanSelect(map, type), "没有建造厂不能选址");
            var yard = map.PlaceStructure(BuildingCatalog.ConstructionYard, 0, 2, 2, 4, 4, 0)!;
            int initial = map.PowerOutputFor(0);
            t.Check(BuildPlacement.CanSelect(map, type), "展开后可直接选址");
            t.Check(!BuildPlacement.Evaluate(map, def, 3, 3).CanPlace, "重叠不可放置");
            var site = BuildPlacement.Evaluate(map, def, 7, 2);
            t.Check(site.CanPlace && map.Credits == 10000 && map.ConstructionCount(0) == 0, "预览不扣款也不施工");
            var plant = map.PlaceStructure(type, 0, site.OriginX, site.OriginY,
                def.Width, def.Height, def.Cost, complete: false)!;
            t.Check(plant.IsUnderConstruction && plant.BuildProgress == 0, "放置即从首帧开工");
            t.Equal(10000 - def.Cost, map.Credits, "放置只扣一次造价");
            map.Update(def.BuildSeconds * .5f);
            t.EqualFloat(.5f, plant.BuildProgress, "施工动画结束后继续推进工期");
            t.Equal(initial, map.PowerOutputFor(0), "施工中没有供电");
            t.Check(!map.HasCompletedStructure(0, type), "施工中不计入科技前置");
            map.Update(def.BuildSeconds * .5f);
            t.Check(!plant.IsUnderConstruction && map.HasCompletedStructure(0, type), "工期结束自动上线");
            t.Equal(initial + def.Power, map.PowerOutputFor(0), "上线后供电");
            t.Equal(10000 - def.Cost, map.Credits, "完工不再扣款");
            map.AddCredits(0, -map.Credits);
            t.Equal(PlacementStatus.NoCredits, BuildPlacement.Evaluate(map, def, 7, 5).Status, "余额不足不能落地");
            map.Sell(yard);
            t.Check(!BuildPlacement.CanSelect(map, type), "失去建造厂取消选址");
        }
        w.PlaceStructure(BuildingCatalog.ConstructionYard, 0, 2, 2, 4, 4, 0);
        w.PlaceStructure(BuildingCatalog.PowerPlant, 0, 6, 2, 2, 2, 0);
        var barracks = w.PlaceStructure(BuildingCatalog.Barracks, 0, 2, 7, 3, 2, 0)!;
        w.AddCredits(0, -5000);
        t.Check(w.QueueSidebarUnit(barracks, "gi") && w.QueueSidebarUnit(barracks, "engineer"), "步兵下单");
        w.Update(2);
        t.Equal(4950, w.Credits, "仅队首扣费");
        t.Check(w.ActiveBill(0, "engineer") == null, "排队中不显示进度");
        w.ActiveBill(0, "gi")!.Held = true;
        w.Update(2);
        t.Equal(4950, w.Credits, "暂停的步兵阻塞同厂队列");
        w.CancelProduction(0, "engineer");
        t.Equal(4950, w.Credits, "取消未付款的订单不能刷钱");
        w.CancelActiveBill(0, "gi");
        t.Equal(5000, w.Credits, "步兵退款");
        w.AddCredits(0, -4980);
        w.QueueSidebarUnit(barracks, "gi");
        w.Update(4);
        t.Check(w.ActiveBill(0, "gi")!.Waiting, "步兵资金不足等待");
        w.AddCredits(0, 180);
        w.Update(9);
        t.Check(w.QueuedCountFor(0, "gi") == 0 && w.Units.Count == 1 && w.Credits == 0, "补款完成后出兵一次");
        w.AddCredits(0, 5000);
        var ore = BuildingCatalog.RefineryDef;
        var refinery = w.PlaceStructure(ore.Type, 0, 6, 5, ore.Width, ore.Height, ore.Cost, complete: false)!;
        w.Update(2);
        t.Check(refinery.IsUnderConstruction && w.Units.Count == 1, "矿场施工中不送矿车");
        w.Update(ore.BuildSeconds);
        t.Equal(2, w.Units.Count, "矿场完工才附送矿车");
        w.Update(1);
        t.Equal(2, w.Units.Count, "附送一次");
    }
}
#endif
