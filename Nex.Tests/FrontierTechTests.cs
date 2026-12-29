#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class FrontierTechTests
{
    internal static void Run(TestRunner t)
    {
        // 与 StockParityTests 使用相同的 Beta 原版快照及本地覆盖。
        if (BattleRules.Active == null) Ra2Game.LoadRules(null);
        const int player = Scenario.PlayerOwner;
        var world = new GameWorld(60,60) { PlayerFaction=Faction.Allied, PlayerTechLevel=1 };
        Structure Put(string type,int x,int y,int owner=player)
        {
            var d=BuildingCatalog.Get(type);
            return world.PlaceStructure(type,owner,x,y,d.Width,d.Height,0)
                ?? throw new InvalidOperationException("测试建筑未能预置 "+type);
        }

        Put(BuildingCatalog.ConstructionYard,2,2);
        Put(BuildingCatalog.PowerPlant,9,2);
        var barracks=BuildingCatalog.Get(BuildingCatalog.Barracks);
        t.Check(BuildPlacement.CanSelect(world,BuildingCatalog.PowerPlant) &&
            !BuildPlacement.CanSelect(world,barracks.Type),"一级科技允许电厂但不允许兵营");
        int before=world.Credits;
        t.Check(world.PlaceStructure(barracks.Type,player,16,2,barracks.Width,barracks.Height,barracks.Cost)==null &&
            world.Credits==before,"付费直接放置不能绕过科技等级，也不扣款");

        var factory=Put(BuildingCatalog.WarFactory,2,12);
        const string tank=ProductCatalog.GrizzlyType;
        t.Check(world.RequiredTechLevel(player,tank,false)==2 &&
            !world.EnqueueProduction(factory,tank) && !world.QueueSidebarUnit(factory,tank) &&
            world.QueuedCountFor(player,tank)==0 && world.Credits==before,
            "灰熊按原版 MTNK 等级限制，两个下单入口均保持队列和资金不变");
        Put(BuildingCatalog.SovietConstructionYard,30,2,Scenario.EnemyOwner);
        Put(BuildingCatalog.SovietPowerPlant,37,2,Scenario.EnemyOwner);
        t.Check(world.IsUnlocked(Scenario.EnemyOwner,BuildingCatalog.SovietBarracks),
            "玩家科技上限不限制测试对手");

        world.PlayerTechLevel=2;
        t.Check(BuildPlacement.CanSelect(world,barracks.Type) &&
            world.PlaceStructure(barracks.Type,player,16,2,barracks.Width,barracks.Height,barracks.Cost)!=null &&
            world.EnqueueProduction(factory,tank),"二级科技开放兵营与灰熊");
        const string plane=ProductCatalog.CarrierIntruderType;
        var carrier=world.Spawn(ProductCatalog.CarrierType,player,30.5f,30.5f,1);
        t.Check(world.RequiredTechLevel(player,plane,false)==3 &&
            !world.IsProductUnlocked(player,plane) && !world.QueueSidebarUnit(carrier,plane),
            "舰载变体沿用母型科技等级，航母订单受限");

        world.PlayerTechLevel=10;
        t.Check(world.IsProductUnlocked(player,plane) && !world.IsProductUnlocked(player,ProductCatalog.PrismType),
            "最高科技仍需作战实验室才能生产光棱坦克");
        Put(BuildingCatalog.BattleLab,10,12);
        world.PlayerTechLevel=7;
        t.Check(!world.IsProductUnlocked(player,ProductCatalog.PrismType),"前置齐全后仍受科技上限约束");
        world.PlayerTechLevel=8;
        t.Check(world.QueueSidebarUnit(factory,ProductCatalog.PrismType) &&
            new GameWorld(12,12).PlayerTechLevel==0,"八级开放光棱坦克，其他对局默认无上限");
    }
}
#endif
