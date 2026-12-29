#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class FrontierCombatTests
{
    private const int Player = Scenario.PlayerOwner;
    private const int Enemy = Scenario.EnemyOwner;

    private static Structure Put(GameWorld world,string type,int x,int y,int owner=Player,bool complete=true)
    {
        var def=BuildingCatalog.Get(type);
        if (def.NeedsWater) world.FillTerrain(x,y,def.Width,def.Height,TerrainType.Water);
        return world.PlaceStructure(type,owner,x,y,def.Width,def.Height,0,complete)
            ?? throw new InvalidOperationException("无法预置测试建筑 "+type);
    }

    internal static void Run(TestRunner t)
    {
        if (BattleRules.Active==null) Ra2Game.LoadRules(null);
        Restrictions(t);
        Specialists(t);
        Production(t);
        var fresh=new GameWorld(24,24);
        t.Check(fresh.AllowSuperWeapons && fresh.AllowMcvRedeploy && fresh.AllowStolenTech &&
            fresh.AllowNavalCombat && !fresh.MultiEngineer && fresh.BuildSpeedFactor==1f,
            "测试图规则不会污染后续对局");
    }

    private static void Restrictions(TestRunner t)
    {
        var w=new GameWorld(60,60) {AllowSuperWeapons=false,AllowMcvRedeploy=false,AllowNavalCombat=false};
        var yard=Put(w,BuildingCatalog.ConstructionYard,3,3);
        Put(w,BuildingCatalog.SovietNuclearReactor,12,3);
        Put(w,BuildingCatalog.BattleLab,20,3);
        Put(w,BuildingCatalog.SovietBattleLab,28,3);
        int credits=w.Credits;
        int x=3;
        foreach (var type in new[]{BuildingCatalog.WeatherControl,BuildingCatalog.Chronosphere,
            BuildingCatalog.SovietIronCurtain,BuildingCatalog.SovietMissileSilo})
        {
            var d=BuildingCatalog.Get(type);
            t.Check(!w.IsUnlocked(Player,type) &&
                w.PlaceStructure(type,Player,x,14,d.Width,d.Height,d.Cost)==null && w.Credits==credits,
                "禁止超武后不能直接付费建造 "+type);
            var source=Put(w,type,x,14);
            w.Update(.05f);
            t.Check(!w.GrantsSupport(source) && source.SuperWeaponCharge==0,"预置超武不能充能 "+type);
            source.AdvanceSuperWeapon(1);
            t.Check(!w.FireSuperWeapon(source,30,30) && source.IsSuperWeaponReady,"已充满的超武也不能发射 "+type);
            if (type==BuildingCatalog.WeatherControl)
                t.Check(!w.FireWeatherStorm(source,30,30),"直接调用风暴同样受限");
            x+=8;
        }
        t.Check(!w.BeginPackStructure(yard,20,20) && !yard.IsPacking,"关闭基地重部署后拒绝打包");
        w.AllowMcvRedeploy=true;
        t.Check(w.BeginPackStructure(yard,20,20),"重新允许基地打包");

        var dock=Put(w,BuildingCatalog.NavalYard,3,30);
        var sovietDock=Put(w,BuildingCatalog.SovietNavalYard,13,30,Enemy);
        t.Check(!w.IsUnlocked(Player,dock.Type) && !w.IsUnlocked(Enemy,sovietDock.Type) &&
            !w.EnqueueProduction(dock,ProductCatalog.DestroyerType) &&
            !w.QueueSidebarUnit(sovietDock,ProductCatalog.SovietTransportType) && w.Credits==credits,
            "双方不能建船厂或使用预置船厂造舰");
        w.FillTerrain(30,30,5,5,TerrainType.Water);
        var ship=w.Spawn(ProductCatalog.DestroyerType,Player,32.5f,32.5f,1);
        t.Check(w.GetUnit(ship.Id)==ship,"禁止造舰不影响预置舰队");
    }

    private static void Specialists(TestRunner t)
    {
        var w=new GameWorld(50,50) {AllowStolenTech=false,MultiEngineer=true};
        Put(w,BuildingCatalog.Barracks,3,3);
        var lab=Put(w,BuildingCatalog.SovietBattleLab,13,9,Enemy);
        var spy=w.Spawn(ProductCatalog.SpyType,Player,12.5f,10,1);
        w.OrderAttack(new[]{spy},lab);
        w.Update(.05f);
        t.Check(spy.Target==null && w.GetUnit(spy.Id)==spy && !w.IsProductUnlocked(Player,"civan"),
            "禁止窃取科技时不消耗间谍也不授予隐藏科技");
        var power=Put(w,BuildingCatalog.PowerPlant,20,9,Enemy);
        spy.SetPosition(19.5f,10);
        w.OrderAttack(new[]{spy},power);
        w.Update(.05f);
        t.Check(w.InBlackout(Enemy),"禁窃科技时仍可渗透电厂");

        var site=Put(w,BuildingCatalog.Barracks,20,20,Enemy);
        var a=w.Spawn(ProductCatalog.EngineerType,Player,19.5f,20.5f,1);
        var b=w.Spawn(ProductCatalog.EngineerType,Player,19.5f,21.5f,1);
        var c=w.Spawn(ProductCatalog.EngineerType,Player,30.5f,30.5f,1);
        w.OrderAttack(new[]{a,b,c},site);
        w.Update(.05f);
        w.Update(.05f);
        t.Check(site.Owner==Enemy && w.GetUnit(a.Id)==a && w.GetUnit(b.Id)==b,
            "仅两名工程师到位时等待，不跨帧累计人数");
        c.SetPosition(20.5f,19.5f);
        w.Update(.05f);
        t.Check(site.Owner==Player && w.GetUnit(a.Id)==null && w.GetUnit(b.Id)==null && w.GetUnit(c.Id)==null,
            "三名工程师同帧到位后占领并消耗三人");
        site.TakeDamage(20);
        var repair=w.Spawn(ProductCatalog.EngineerType,Player,19.5f,20.5f,1);
        w.OrderAttack(new[]{repair},site);
        w.Update(.05f);
        t.Check(site.Hp==site.MaxHp && w.GetUnit(repair.Id)==null,"多工程师模式下友军建筑仍可单人维修");
    }

    private static void Production(TestRunner t)
    {
        (GameWorld World,Structure Factory,Structure Site) Setup(float speed)
        {
            var world=new GameWorld(40,40) {PlayerFaction=Faction.Allied,BuildSpeedFactor=speed};
            Put(world,BuildingCatalog.ConstructionYard,2,2);
            Put(world,BuildingCatalog.PowerPlant,10,2);
            var factory=Put(world,BuildingCatalog.WarFactory,18,2);
            var site=Put(world,BuildingCatalog.Barracks,8,14,complete:false);
            t.Check(world.EnqueueProduction(factory,ProductCatalog.GrizzlyType),"灰熊进入生产队列");
            return (world,factory,site);
        }
        var a=Setup(1);
        var b=Setup(2);
        t.Equal(a.World.Credits,b.World.Credits,"快速生产不改变价格");
        var tank=ProductCatalog.Get(ProductCatalog.GrizzlyType)!;
        var siteDef=BuildingCatalog.Get(a.Site.Type);
        t.EqualFloat(a.World.ProductionSecondsFor(Player,tank)/2,b.World.ProductionSecondsFor(Player,tank),
            "双倍生产速度的单位预计工期减半");
        t.EqualFloat(a.World.ConstructionSecondsFor(Player,siteDef)/2,b.World.ConstructionSecondsFor(Player,siteDef),
            "双倍生产速度的建筑预计工期减半");
        a.World.Update(.1f);
        b.World.Update(.1f);
        t.Check(a.Site.BuildProgress>0 && a.World.ProductionProgress(a.Factory)>0,"建造与生产均已推进");
        t.EqualFloat(a.Site.BuildProgress*2,b.Site.BuildProgress,"实际施工进度随倍率变化");
        t.EqualFloat(a.World.ProductionProgress(a.Factory)*2,b.World.ProductionProgress(b.Factory),
            "实际生产进度随倍率变化");
    }
}
#endif
