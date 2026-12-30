#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class ProductionExperienceTests
{
    public static void Run(TestRunner t)
    {
        if(BattleRules.Active==null)Ra2Game.LoadRules(null);
        var world=new GameWorld(64,64){PlayerFaction=Faction.Allied,Experience=new(){SharedOnlineMs=1300}};
        Structure Put(string type,int x,int y,bool ready=true)
        {
            var d=BuildingCatalog.Get(type);
            return world.PlaceStructure(type,0,x,y,d.Width,d.Height,ready?0:d.Cost,ready)
                ??throw new InvalidOperationException($"测试建筑放置失败 {type} {x}/{y}");
        }
        var yard=Put(BuildingCatalog.ConstructionYard,3,3);
        Put(BuildingCatalog.PowerPlant,12,3);
        var first=Put(BuildingCatalog.WarFactory,3,15);
        const string tank=ProductCatalog.GrizzlyType;
        var single=world.PreviewProduct(tank);
        var second=Put(BuildingCatalog.WarFactory,14,15);
        var pair=world.PreviewProduct(tank);
        t.Check(single.Work>pair.Work&&pair.Work>0&&pair.Ahead==0,"双厂在购买前显示实际加速工期");
        for(int i=0;i<6;i++)t.Check(world.OrderFromSidebar(tank)!=null,"普通侧栏接受第 "+(i+1)+" 单");
        t.Check(world.ProductionQueueCount(first)==3&&world.ProductionQueueCount(second)==3,
            "双厂分单，首厂同型上限不阻塞另一条线");
        var orders=new List<ConsoleOrder>();
        world.ReadConsoleOrders(0,orders);
        t.Check(orders.Count==6&&Math.Abs(orders[0].Seconds-pair.Work)<.01f&&
            Math.Abs(world.PreviewProduct(tank).Wait-3*pair.Work)<.01f,"无副屏时的当前单与排队读数共用实时速度");
        var initial=orders[0].Bill;
        initial.Held=true;
        t.Check(world.PreviewProduct(tank).Producer==second.Id,"避开暂停的产线");
        initial.Held=false;
        long due=world.OutstandingProduction(0);
        int cash=world.Credits;
        world.Update(.5f);
        t.Check(initial.Paid>0&&due-world.OutstandingProduction(0)==cash-world.Credits,
            "生产待付只按真实扣款减少");
        var quote=world.CancellationQuote(tank,6);
        cash=world.Credits;
        for(int i=0;i<6;i++)world.CancelProduction(0,tank);
        t.Check(quote.Count==6&&quote.Refund==world.Credits-cash&&world.OutstandingProduction(0)==0,
            "多线批量取消报价等于实退");
        var site=Put(BuildingCatalog.PowerPlant,yard.X+yard.Width,yard.Y,false);
        float left=world.WorkSecondsLeft(site);
        Put(BuildingCatalog.ConstructionYard,26,12);
        var lab=BuildingCatalog.Get(BuildingCatalog.BattleLab);
        t.Check(world.WorkSecondsLeft(site)<left&&Math.Abs(world.OnlineSecondsLeft(site)-1.3f)<.001f,
            "增设建造场后施工缩短，设备上线用本局公共计时");
        t.Check(world.PreviewGrid(lab).Reserve==world.PowerFor(0)+BuildingCatalog.Get(site.Type).Power+lab.Power,
            "余电预览纳入在建电厂");
        cash=world.Credits;
        int refund=world.SellRefund(site);
        t.Check(refund==BuildingCatalog.Get(site.Type).Cost*AvionicsRules.Active.CancelRefund/100&&
            world.Sell(site)&&world.Credits==cash+refund,"未开启航电的付费工地使用相同报价和撤销比例");
        world.Avionics=new();
        cash=world.Credits;
        t.Check(!world.FactoryUpgradeEnabled&&!world.UpgradeFactory(first)&&world.Credits==cash,
            "关闭二级门槛后无法购买无收益的升级");
        t.Check(!world.IsProductUnlocked(0,"bfort"),"没有实验室时不得生产战斗要塞");
        Put(BuildingCatalog.BattleLab,30,24);
        t.Check(world.QueueSidebarUnit(first,"bfort"),"实验室建成后无须另买工厂升级");
        var hit=Put(BuildingCatalog.PowerPlant,25,25);
        hit.BeginConstruction();
        hit.AdvanceConstruction(.95f,1);
        hit.TakeDamage(50);
        hit.AdvanceConstruction(.1f,1);
        t.Check(Math.Abs(hit.Hp-hit.MaxHp+50)<.05f,"竣工保留施工时受到的伤害");
    }
}
#endif
