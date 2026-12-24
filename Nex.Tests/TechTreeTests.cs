using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>科技树前置解锁：前置链配置、按完工状态解锁、前置拆除后重新上锁。</summary>
internal static class TechTreeTests
{
    public static void Run(TestRunner t)
    {
        CatalogPrerequisites(t);
        UnlockChain(t);
        UnfinishedPrerequisite(t);
        ScenarioDeployUnlocksBuildings(t);
        SellingPrerequisiteLocksAgain(t);
        ProductRequiresTechBuilding(t);
#if NEX_BETA
        SovietTechChain(t);
#endif
    }

    private static void CatalogPrerequisites(TestRunner t)
    {
        t.Check(BuildingCatalog.ConstructionYardDef.Requires is null, "基地主建筑没有前置，是科技树的根");
        t.Equal(BuildingCatalog.ConstructionYard, BuildingCatalog.PowerPlantDef.Requires, "电厂前置基地主建筑");
        t.Equal(BuildingCatalog.PowerPlant, BuildingCatalog.RefineryDef.Requires, "精炼厂前置电厂");
        t.Equal(BuildingCatalog.PowerPlant, BuildingCatalog.BarracksDef.Requires, "兵营前置电厂");
        t.Equal(BuildingCatalog.Barracks, BuildingCatalog.WarFactoryDef.Requires, "兵工厂前置兵营");
        t.Equal(BuildingCatalog.Barracks, BuildingCatalog.AirfieldDef.Requires, "空军指挥部与兵工厂并列，同样前置兵营");
        t.Equal(BuildingCatalog.WarFactory, BuildingCatalog.BattleLabDef.Requires, "作战实验室前置兵工厂");
        t.Equal(BuildingCatalog.BattleLab, BuildingCatalog.WeatherControlDef.Requires, "天气控制机前置作战实验室");
        t.Equal(BuildingCatalog.Barracks, BuildingCatalog.PillboxDef.Requires, "碉堡前置兵营");
        t.Equal(BuildingCatalog.WarFactory, BuildingCatalog.GunTurretDef.Requires, "机枪塔前置兵工厂");
        t.Equal(BuildingCatalog.WarFactory, BuildingCatalog.ServiceDepotDef.Requires, "维修厂前置兵工厂");
        t.Equal(BuildingCatalog.WarFactory, BuildingCatalog.RobotControlCenterDef.Requires, "机器人控制中心前置兵工厂");
        t.Equal(BuildingCatalog.BattleLab, BuildingCatalog.SpySatDef.Requires, "间谍卫星前置作战实验室");
        t.Equal(BuildingCatalog.BattleLab, BuildingCatalog.OrePurifierDef.Requires, "矿石精炼器前置作战实验室");
        t.Equal(BuildingCatalog.BattleLab, BuildingCatalog.GapGeneratorDef.Requires, "裂缝发生器前置作战实验室");
        t.Equal(BuildingCatalog.BattleLab, BuildingCatalog.ChronosphereDef.Requires, "超时空传送仪前置作战实验室");
        t.Equal(BuildingCatalog.RobotControlCenter, ProductCatalog.Robot.Requires, "机器人坦克前置机器人控制中心");
#if NEX_BETA
        t.Equal(BuildingCatalog.ConstructionYard, BuildingCatalog.SovietPowerPlantDef.Requires, "磁能反应堆前置建造厂");
        t.Equal(BuildingCatalog.SovietPowerPlant, BuildingCatalog.SovietBarracksDef.Requires, "苏军兵营前置磁能反应堆");
        t.Check(RequiresAll(BuildingCatalog.SovietWarFactoryDef.Requires,
                BuildingCatalog.SovietRefinery, BuildingCatalog.SovietBarracks),
            "苏军战车工厂要矿厂 + 兵营（原版 NAWEAP 前置 PROC + NAHAND）");
        t.Equal(BuildingCatalog.SovietRefinery, BuildingCatalog.SovietRadarDef.Requires, "苏军雷达塔前置矿厂");
        t.Check(RequiresAll(BuildingCatalog.SovietBattleLabDef.Requires,
                BuildingCatalog.SovietWarFactory, BuildingCatalog.SovietRadar),
            "苏军作战实验室要战车工厂 + 雷达塔（原版 NATECH 前置 NAWEAP + RADAR）");
        t.Equal(BuildingCatalog.SovietBattleLab, BuildingCatalog.SovietNuclearReactorDef.Requires, "核反应堆前置苏军作战实验室");
        t.Check(RequiresAll(BuildingCatalog.SovietIndustrialPlantDef.Requires,
                BuildingCatalog.SovietBattleLab, BuildingCatalog.SovietRefinery),
            "工业工厂要作战实验室 + 矿厂（原版 NAINDP 前置 NATECH + PROC）");
        t.Equal(BuildingCatalog.SovietRadar, BuildingCatalog.SovietTeslaCoilDef.Requires, "磁能线圈前置雷达塔");
        t.Equal(BuildingCatalog.SovietBattleLab, ProductCatalog.Boris.Requires, "鲍里斯前置苏军作战实验室");
        t.Equal(BuildingCatalog.SovietBattleLab, ProductCatalog.Apocalypse.Requires, "天启坦克前置苏军作战实验室");

        // 苏军单位的前置按原版 Prerequisite= 写：雷达塔解锁防空步兵/V3/磁能坦克，
        // 磁暴步兵与雌鹿只写兵营/战车工厂，不被过度上锁
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.FlakTrooper.Requires, "防空步兵前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.CrazyIvan.Requires, "疯狂伊文前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.Desolator.Requires, "辐射工兵前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.Terrorist.Requires, "恐怖分子前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.TeslaTank.Requires, "磁能坦克前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.V3Launcher.Requires, "V3 火箭车前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.DemoTruck.Requires, "自爆卡车前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietRadar, ProductCatalog.SeaScorpion.Requires, "海蝎前置苏军雷达塔");
        t.Equal(BuildingCatalog.SovietServiceDepot, ProductCatalog.SovietMcv.Requires, "苏军基地车前置维修厂");
        t.Equal<string?>(null, ProductCatalog.TeslaTrooper.Requires, "磁暴步兵只要兵营就能造");
        t.Equal<string?>(null, ProductCatalog.Hind.Requires, "雌鹿只要战车工厂（机场）就能造");
#endif

        // 每一条前置都必须指向清单里真实存在的建筑，否则科技树会静默锁死
        foreach (var definition in BuildingCatalog.All)
        {
            foreach (var requirement in BuildingCatalog.RequiresList(definition.Requires))
                t.Check(BuildingCatalog.Contains(requirement),
                    $"{definition.Type} 的前置 {requirement} 存在于建筑清单");
        }
    }

    /// <summary>Requires 里是否包含全部这些前置（逗号分隔的多条前置用）。</summary>
    private static bool RequiresAll(string? requires, params string[] types)
    {
        var list = BuildingCatalog.RequiresList(requires);
        foreach (var type in types)
        {
            var found = false;
            foreach (var item in list)
                if (item == type)
                    found = true;

            if (!found)
                return false;
        }

        return true;
    }

    private static GameWorld NewWorld() => new(16, 16);

    /// <summary>直接摆一栋已完工建筑；测试只关心科技树，因此不扣钱。</summary>
    private static Structure Place(GameWorld world, string type, int x, int y, bool complete = true)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, 0, x, y, definition.Width, definition.Height, 0, complete)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }

    private static void UnlockChain(TestRunner t)
    {
        var world = NewWorld();

        t.Check(!world.IsUnlocked(0, BuildingCatalog.PowerPlant), "没有基地主建筑时电厂是锁着的");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Refinery), "没有基地主建筑时精炼厂也是锁着的");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Barracks), "没有基地主建筑时兵营也是锁着的");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.GunTurret), "没有兵工厂时机枪塔是锁着的");

        Place(world, BuildingCatalog.ConstructionYard, 1, 1);
        t.Check(world.IsUnlocked(0, BuildingCatalog.PowerPlant), "展开出主建筑后只能先造电厂");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Refinery), "电厂还没造，精炼厂锁着");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Barracks), "电厂还没造，兵营锁着");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.WarFactory), "兵工厂也还锁着");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Airfield), "空军指挥部也还锁着");

        Place(world, BuildingCatalog.PowerPlant, 10, 2);
        t.Check(world.IsUnlocked(0, BuildingCatalog.Refinery), "造出电厂后解锁精炼厂");
        t.Check(world.IsUnlocked(0, BuildingCatalog.Barracks), "造出电厂后同时解锁兵营");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.WarFactory), "兵营还没造，兵工厂仍锁着");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Airfield), "兵营还没造，空军指挥部也锁着");

        Place(world, BuildingCatalog.Barracks, 12, 2);
        t.Check(world.IsUnlocked(0, BuildingCatalog.WarFactory), "造出兵营后解锁兵工厂");
        t.Check(world.IsUnlocked(0, BuildingCatalog.Airfield), "造出兵营后同时解锁空军指挥部");
        t.Check(world.IsUnlocked(0, BuildingCatalog.Pillbox), "兵营同时解锁碉堡");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.BattleLab), "作战实验室仍要等兵工厂");

        Place(world, BuildingCatalog.WarFactory, 1, 6);
        t.Check(world.IsUnlocked(0, BuildingCatalog.BattleLab), "造出兵工厂后解锁作战实验室");
        t.Check(world.IsUnlocked(0, BuildingCatalog.NavalYard), "海军船坞同样要兵工厂");
        t.Check(world.IsUnlocked(0, BuildingCatalog.ServiceDepot), "维修厂同样要兵工厂");
        t.Check(world.IsUnlocked(0, BuildingCatalog.RobotControlCenter), "机器人控制中心同样要兵工厂");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.SpySat), "间谍卫星还要作战实验室");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.OrePurifier), "矿石精炼器还要作战实验室");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.GapGenerator), "裂缝发生器还要作战实验室");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Chronosphere), "超时空传送仪还要作战实验室");

        // 机器人坦克要等机器人控制中心，而不是有兵工厂就能造
        t.Check(!world.IsProductUnlocked(0, ProductCatalog.Robot.UnitType), "没有机器人控制中心时机器人坦克锁着");
        Place(world, BuildingCatalog.RobotControlCenter, 8, 10);
        t.Check(world.IsProductUnlocked(0, ProductCatalog.Robot.UnitType), "造出机器人控制中心后解锁机器人坦克");

        Place(world, BuildingCatalog.BattleLab, 1, 11);
        t.Check(world.IsUnlocked(0, BuildingCatalog.SpySat), "造出作战实验室后解锁间谍卫星");
        t.Check(world.IsUnlocked(0, BuildingCatalog.OrePurifier), "造出作战实验室后解锁矿石精炼器");
        t.Check(world.IsUnlocked(0, BuildingCatalog.GapGenerator), "造出作战实验室后解锁裂缝发生器");
        t.Check(world.IsUnlocked(0, BuildingCatalog.Chronosphere), "造出作战实验室后解锁超时空传送仪");
#if NEX_BETA
        t.Check(!world.IsProductUnlocked(0, ProductCatalog.Boris.UnitType), "没有苏军作战实验室时鲍里斯锁着");
        Place(world, BuildingCatalog.SovietBattleLab, 12, 11);
        t.Check(world.IsProductUnlocked(0, ProductCatalog.Boris.UnitType), "造出苏军作战实验室后解锁鲍里斯");

        // 苏军生产建筑与盟军同类建筑共用产品表
        t.Equal(BuildingCatalog.Barracks, BuildingCatalog.FactoryKind(BuildingCatalog.SovietBarracks),
            "苏军兵营按兵营类别生产");
        t.Equal(BuildingCatalog.WarFactory, BuildingCatalog.FactoryKind(BuildingCatalog.SovietWarFactory),
            "苏军战车工厂按战车工厂类别生产");
        t.Equal(BuildingCatalog.NavalYard, BuildingCatalog.FactoryKind(BuildingCatalog.SovietNavalYard),
            "苏军船坞按船坞类别生产");
        t.Check(BuildingCatalog.IsRefinery(BuildingCatalog.SovietRefinery), "苏军矿厂共用卸矿逻辑");
#endif

        // 其他归属不受玩家建筑影响
        t.Check(!world.IsUnlocked(1, BuildingCatalog.PowerPlant), "敌方没有主建筑，电厂仍是锁着的");
    }

    private static void UnfinishedPrerequisite(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.ConstructionYard, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 10, 2, complete: false);

        t.Check(!world.IsUnlocked(0, BuildingCatalog.Refinery), "施工中的电厂不算数，精炼厂仍锁着");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Barracks), "施工中的电厂不算数，兵营仍锁着");
    }

    private static void ScenarioDeployUnlocksBuildings(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        Scenario.Build(world);

        t.Check(!world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.PowerPlant),
            "开局只有基地车，电厂锁着");
        t.Check(!world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.Refinery),
            "开局只有基地车，精炼厂锁着");

        Unit? mcv = null;
        foreach (var unit in world.Units)
            if (unit.Type == "amcv")
                mcv = unit;

        t.Check(mcv is not null, "布景里有一辆基地车");
        if (mcv is null)
            return;

        mcv.Deploy();

        // 展开动作之后主建筑还要播完施工动画才算完工，解锁要等到那时候
        for (var i = 0; i < 200; i++)
        {
            world.Update(0.05f);

            var done = false;
            foreach (var structure in world.Structures)
            {
                if (structure.Type == BuildingCatalog.ConstructionYard
                    && structure.Owner == Scenario.PlayerOwner
                    && !structure.IsUnderConstruction)
                {
                    done = true;
                }
            }

            if (done)
                break;
        }

        var yard = false;
        foreach (var structure in world.Structures)
            if (structure.Type == BuildingCatalog.ConstructionYard
                && structure.Owner == Scenario.PlayerOwner)
                yard = true;

        t.Check(yard, "基地车展开成基地主建筑");
        t.Check(!world.Units.Contains(mcv), "展开后基地车本身从场上移除");
        t.Check(world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.PowerPlant),
            "展开出主建筑后电厂解锁");
        t.Check(!world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.Refinery),
            "开局没有预置建筑，精炼厂仍要等电厂");
        t.Check(!world.IsUnlocked(Scenario.PlayerOwner, BuildingCatalog.Barracks),
            "开局没有预置建筑，兵营仍要等电厂");
    }

    /// <summary>高级载具要作战实验室建成后才能下单；低阶载具不受影响。</summary>
    private static void ProductRequiresTechBuilding(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.ConstructionYard, 1, 1);
        Place(world, BuildingCatalog.Refinery, 6, 2);
        Place(world, BuildingCatalog.PowerPlant, 10, 2);
        Place(world, BuildingCatalog.Barracks, 12, 2);
        var factory = Place(world, BuildingCatalog.WarFactory, 1, 7);

        t.Check(world.IsProductUnlocked(0, ProductCatalog.GrizzlyType), "灰熊坦克有兵工厂就解锁");
        t.Check(!world.IsProductUnlocked(0, ProductCatalog.PrismType), "没有作战实验室时光棱坦克锁着");

        var before = world.Credits;
        t.Check(!world.EnqueueProduction(factory, ProductCatalog.PrismType), "锁着时不能下单");
        t.Equal(before, world.Credits, "下单被拒时不扣钱");

        Place(world, BuildingCatalog.BattleLab, 1, 11);

        t.Check(world.IsProductUnlocked(0, ProductCatalog.PrismType), "作战实验室建成后光棱坦克解锁");
        t.Check(world.EnqueueProduction(factory, ProductCatalog.PrismType), "解锁后可以下单");
    }

    private static void SellingPrerequisiteLocksAgain(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.ConstructionYard, 1, 1);
        Place(world, BuildingCatalog.Refinery, 6, 2);
        Place(world, BuildingCatalog.PowerPlant, 10, 2);
        var barracks = Place(world, BuildingCatalog.Barracks, 12, 2);

        t.Check(world.IsUnlocked(0, BuildingCatalog.WarFactory), "有兵营时兵工厂解锁");
        t.Check(world.Sell(barracks), "卖掉兵营");

        t.Check(!world.IsUnlocked(0, BuildingCatalog.WarFactory), "兵营没了，兵工厂重新上锁");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Pillbox), "碉堡也随之重新上锁");
        t.Check(world.IsUnlocked(0, BuildingCatalog.Refinery), "无关的精炼厂保持解锁");
    }

#if NEX_BETA
    /// <summary>苏军科技线：战车工厂要矿厂 + 兵营，作战实验室要战车工厂 + 雷达塔，
    /// 雷达塔再解锁 V3 / 磁能坦克这些雷达级单位，任一前置被拆掉就重新上锁。</summary>
    private static void SovietTechChain(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.ConstructionYard, 1, 1);
        Place(world, BuildingCatalog.SovietPowerPlant, 6, 1);
        Place(world, BuildingCatalog.SovietBarracks, 10, 1);

        t.Check(!world.IsUnlocked(0, BuildingCatalog.SovietWarFactory), "只有兵营没有矿厂时苏军战车工厂锁着");

        var refinery = Place(world, BuildingCatalog.SovietRefinery, 1, 6);
        t.Check(world.IsUnlocked(0, BuildingCatalog.SovietWarFactory), "矿厂 + 兵营都建成后苏军战车工厂解锁");

        Place(world, BuildingCatalog.SovietWarFactory, 9, 6);
        t.Check(!world.IsUnlocked(0, BuildingCatalog.SovietBattleLab), "没有雷达塔时苏军作战实验室锁着");

        t.Check(!world.IsProductUnlocked(0, ProductCatalog.V3Launcher.UnitType), "没有雷达塔时 V3 锁着");
        t.Check(world.IsProductUnlocked(0, ProductCatalog.TeslaTrooper.UnitType), "磁暴步兵只要有兵营就能造");

        Place(world, BuildingCatalog.SovietRadar, 6, 6);
        t.Check(world.IsUnlocked(0, BuildingCatalog.SovietBattleLab), "雷达塔建成后苏军作战实验室解锁");
        t.Check(world.IsProductUnlocked(0, ProductCatalog.V3Launcher.UnitType), "雷达塔建成后 V3 解锁");
        t.Check(world.IsProductUnlocked(0, ProductCatalog.TeslaTank.UnitType), "雷达塔建成后磁能坦克解锁");
        t.Check(world.IsProductUnlocked(0, ProductCatalog.SeaScorpion.UnitType), "雷达塔建成后海蝎解锁");
        t.Check(!world.IsProductUnlocked(0, ProductCatalog.SovietMcv.UnitType), "没有维修厂时苏军基地车锁着");

        t.Check(world.Sell(refinery), "卖掉矿厂");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.SovietWarFactory), "矿厂没了，苏军战车工厂重新上锁");
    }
#endif
}
