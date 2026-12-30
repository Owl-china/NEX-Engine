using System;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine;

namespace Nex.Tests;

/// <summary>侧边栏四个页签：快捷键映射、建造条目、切换状态机、标签条几何与命中。</summary>
internal static class BuildTabsTests
{
    // 与运行时一致的侧边栏尺寸：原版 168 像素宽、1 倍像素绘制的右侧界面条
    private const float SidebarLeftProbe = 1752f;
    private const float SidebarWidthProbe = 168f;
    private const float BarTopProbe = 142f;
    private const float BarHeightProbe = 16f;

    public static void Run(TestRunner t)
    {
        HotkeyMapping(t);
        CatalogItems(t);
        HotkeyStateMachine(t);
        TabBarGeometry(t);
    }

    private static void HotkeyMapping(TestRunner t)
    {
        t.Equal(BuildTabCatalog.TabCount, Enum.GetValues<BuildTab>().Length, "页签数量与枚举项数一致");
        t.Equal(BuildTabCatalog.TabCount, BuildTabCatalog.Hotkeys.Length, "快捷键数量与页签数量一致");

        t.Equal(Key.Q, BuildTabCatalog.Hotkeys[(int)BuildTab.Structures], "主建造栏快捷键是 Q");
        t.Equal(Key.W, BuildTabCatalog.Hotkeys[(int)BuildTab.Defenses], "防御建造快捷键是 W");
        t.Equal(Key.E, BuildTabCatalog.Hotkeys[(int)BuildTab.Infantry], "步兵快捷键是 E");
        t.Equal(Key.R, BuildTabCatalog.Hotkeys[(int)BuildTab.Vehicles], "载具快捷键是 R");
    }

    private static void CatalogItems(TestRunner t)
    {
        var structures = BuildTabCatalog.Items(BuildTab.Structures);
        t.Equal(13, structures.Length, "盟军主建造栏有 13 个建筑");
        t.Equal(BuildingCatalog.Refinery, structures[0].StructureType, "第 1 项是炼油厂");
        t.Equal(BuildingCatalog.PowerPlant, structures[1].StructureType, "第 2 项是电厂");
        t.Equal(BuildingCatalog.Barracks, structures[2].StructureType, "第 3 项是兵营");
        t.Equal(BuildingCatalog.WarFactory, structures[3].StructureType, "第 4 项是兵工厂");
        t.Equal(BuildingCatalog.Airfield, structures[4].StructureType, "第 5 项是空军指挥部");
        t.Equal(BuildingCatalog.BattleLab, structures[5].StructureType, "第 6 项是作战实验室");
        t.Equal(BuildingCatalog.WeatherControl, structures[6].StructureType, "第 7 项是天气控制机");
        t.Equal(BuildingCatalog.ServiceDepot, structures[7].StructureType, "第 8 项是维修厂");
        t.Equal(BuildingCatalog.RobotControlCenter, structures[8].StructureType, "第 9 项是机器人控制中心");
        t.Equal(BuildingCatalog.SpySat, structures[9].StructureType, "第 10 项是间谍卫星");
        t.Equal(BuildingCatalog.OrePurifier, structures[10].StructureType, "第 11 项是矿石精炼器");
        t.Equal(BuildingCatalog.Chronosphere, structures[11].StructureType, "第 12 项是超时空传送仪");
        t.Equal(BuildingCatalog.NavalYard, structures[12].StructureType, "第 13 项是海军船坞");
        t.Equal(1000, structures[0].Cost, "炼油厂造价 1000");
        t.Equal(600, structures[1].Cost, "电厂造价 600");
        t.Equal(500, structures[2].Cost, "兵营造价 500");
        t.Equal(1200, structures[3].Cost, "兵工厂造价 1200");
        t.Equal(1000, structures[4].Cost, "空军指挥部造价 1000");
        t.Equal(2000, structures[5].Cost, "作战实验室造价 2000");
        t.Equal(5000, structures[6].Cost, "天气控制机造价 5000");
        t.Equal(800, structures[7].Cost, "维修厂造价 800");
        t.Equal(600, structures[8].Cost, "机器人控制中心造价 600");
        t.Equal(1500, structures[9].Cost, "间谍卫星造价 1500");
        t.Equal(2500, structures[10].Cost, "矿石精炼器造价 2500");
        t.Equal(2500, structures[11].Cost, "超时空传送仪造价 2500");
        t.Equal(1000, structures[12].Cost, "海军船坞造价 1000");
        t.Check(structures.All(item => item.ProductType is null), "主建造栏的条目都不是产品");

        var defenses = BuildTabCatalog.Items(BuildTab.Defenses);
#if NEX_BETA
        t.Equal(7, defenses.Length, "盟军防御页签有 7 个建筑");
#else
        t.Equal(4, defenses.Length, "盟军防御页签有 4 个建筑");
#endif
        t.Equal(BuildingCatalog.Pillbox, defenses[0].StructureType, "第 1 项是碉堡");
        t.Equal(BuildingCatalog.GunTurret, defenses[1].StructureType, "第 2 项是机枪塔");
        t.Equal(BuildingCatalog.GapGenerator, defenses[2].StructureType, "第 3 项是裂缝发生器");
        t.Equal(BuildingCatalog.ConcreteWall, defenses[3].StructureType, "第 4 项是围墙");
        t.Equal(400, defenses[0].Cost, "碉堡造价 400");
        t.Equal(600, defenses[1].Cost, "机枪塔造价 600");
        t.Equal(1000, defenses[2].Cost, "裂缝发生器造价 1000");
        t.Equal(100, defenses[3].Cost, "围墙造价 100");

        var infantry = BuildTabCatalog.Items(BuildTab.Infantry);
#if NEX_BETA
        t.Equal(12, infantry.Length, "盟军步兵页签有 12 个产品");
#else
        t.Equal(2, infantry.Length, "α 版步兵页签有 2 个产品");
#endif
        t.Equal(BuildingCatalog.Barracks, infantry[0].FactoryType, "步兵由兵营生产");
        t.Equal("gi", infantry[0].ProductType, "第 1 个步兵产品是 GI");
        t.Equal(200, infantry[0].Cost, "GI 造价取产品目录的 200");
        t.Check(infantry[0].StructureType is null, "步兵条目不进入放置模式");
        t.Equal("engineer", infantry[1].ProductType, "第 2 个步兵产品是工程师");
        t.Equal(500, infantry[1].Cost, "工程师造价取产品目录的 500");
#if NEX_BETA
        t.Equal(ProductCatalog.AttackDogType, infantry[2].ProductType, "第 3 个步兵产品是警犬");
        t.Equal(ProductCatalog.SniperType, infantry[11].ProductType, "最后一项是狙击手");
        t.Check(infantry.All(item => item.FactoryType == BuildingCatalog.Barracks),
            "盟军步兵全部由兵营生产");
#endif

        var vehicles = BuildTabCatalog.Items(BuildTab.Vehicles);
#if NEX_BETA
        t.Equal(20, vehicles.Length, "盟军载具页签有 20 个产品");
#else
        t.Equal(18, vehicles.Length, "盟军载具页签有 18 个产品");
#endif
        t.Check(vehicles.Take(8).All(item => item.FactoryType == BuildingCatalog.WarFactory),
            "前 8 个载具产品由兵工厂生产");
        t.Check(vehicles.Skip(8).Take(5).All(item => item.FactoryType == BuildingCatalog.NavalYard),
            "五种舰船由海军船坞生产");
#if NEX_BETA
        t.Check(vehicles[13].FactoryType==BuildingCatalog.WarFactory &&
            vehicles[16].FactoryType==BuildingCatalog.WarFactory,"坦克杀手和夜鹰由车厂生产");
        t.Check(vehicles.Skip(14).Where(v=>v.ProductType!=ProductCatalog.NightHawkType)
            .All(v=>v.FactoryType==BuildingCatalog.Airfield),"固定翼飞机保留空军页签");
        t.Check(!vehicles.Any(v=>v.ProductType==ProductCatalog.SubmarineType),"盟军船坞不再列出苏军潜艇");
#else
        t.Check(vehicles.Skip(13).All(item => item.FactoryType == BuildingCatalog.Airfield),
            "三种机型与两种舰载型由空军指挥部生产");
#endif

        var expectedVehicles = new (string Type, int Cost)[]
        {
            ("gtnk", 700),
            ("harv", 1400),
            ("fv", 600),
            ("mirage", 1000),
            ("prism", 1200),
            ("robo", 600),
            ("bfort", 2000),
            ("amcv", 2000),
            ("lcrf", 900),
            ("dest", 1000),
            ("aegis", 1200),
            ("carrier", 200),
#if NEX_BETA
            ("dlph", 500),
            ("tnkd", 900),
#else
            ("sub", 1000),
#endif
            ("orca", 1200),
            ("beag", 1200),
            ("shad", 1000),
#if NEX_BETA
            ("f22", 1800),
#endif
            ("orca_cv", 1600),
            ("beag_cv", 1600),
        };

        for (var i = 0; i < expectedVehicles.Length; i++)
        {
            t.Equal(expectedVehicles[i].Type, vehicles[i].ProductType, $"第 {i + 1} 个载具产品类型");
            t.Equal(expectedVehicles[i].Cost, vehicles[i].Cost, $"{expectedVehicles[i].Type} 造价取产品目录");
        }

#if NEX_BETA
        SovietCatalog(t);
#else
        // α 版没有苏军建造栏：传苏军阵营也只会拿到盟军条目
        t.Equal(structures.Length, BuildTabCatalog.Items(BuildTab.Structures, Faction.Soviet).Length,
            "α 版没有苏军建造栏，按盟军处理");
#endif
    }

#if NEX_BETA
    /// <summary>苏军阵营的独立建造栏：条目、顺序、造价，以及和盟军栏的互不混入。</summary>
    private static void SovietCatalog(TestRunner t)
    {
        var structures = BuildTabCatalog.Items(BuildTab.Structures, Faction.Soviet);
        t.Equal(13, structures.Length, "苏军主建造栏有 13 个建筑（含两阵营共用的机场）");
        t.Equal(BuildingCatalog.SovietPowerPlant, structures[0].StructureType, "第 1 项是磁能反应堆");
        t.Equal(BuildingCatalog.SovietBarracks, structures[1].StructureType, "第 2 项是苏军兵营");
        t.Equal(BuildingCatalog.SovietRefinery, structures[2].StructureType, "第 3 项是苏军矿厂");
        t.Equal(BuildingCatalog.SovietWarFactory, structures[3].StructureType, "第 4 项是苏军战车工厂");
        t.Equal(BuildingCatalog.Airfield, structures[4].StructureType, "第 5 项是两阵营共用的机场");
        t.Equal(BuildingCatalog.SovietRadar, structures[5].StructureType, "第 6 项是苏军雷达塔");
        t.Equal(BuildingCatalog.SovietNavalYard, structures[6].StructureType, "第 7 项是苏军船坞");
        t.Equal(BuildingCatalog.SovietServiceDepot, structures[7].StructureType, "第 8 项是苏军维修厂");
        t.Equal(BuildingCatalog.SovietBattleLab, structures[8].StructureType, "第 9 项是苏军作战实验室");
        t.Equal(BuildingCatalog.SovietNuclearReactor, structures[9].StructureType, "第 10 项是核反应堆");
        t.Equal(BuildingCatalog.SovietIndustrialPlant, structures[10].StructureType, "第 11 项是工业工厂");
        t.Equal(BuildingCatalog.SovietIronCurtain, structures[11].StructureType, "第 12 项是铁幕");
        t.Equal(BuildingCatalog.SovietMissileSilo, structures[12].StructureType, "第 13 项是核弹发射井");
        t.Check(structures.All(item => item.StructureType is not null), "苏军主建造栏全是建筑");

        var defenses = BuildTabCatalog.Items(BuildTab.Defenses, Faction.Soviet);
        t.Equal(5, defenses.Length, "苏军防御页签有 5 个建筑");
        t.Equal(BuildingCatalog.SovietSentryGun, defenses[0].StructureType, "第 1 项是苏军哨戒炮");
        t.Equal(BuildingCatalog.SovietFlakCannon, defenses[1].StructureType, "第 2 项是苏军防空炮");
        t.Equal(BuildingCatalog.SovietTeslaCoil, defenses[2].StructureType, "第 3 项是磁能线圈");
        t.Equal(BuildingCatalog.SovietBunker, defenses[3].StructureType, "第 4 项是苏军战斗碉堡");
        t.Equal(BuildingCatalog.SovietWall, defenses[4].StructureType, "第 5 项是苏军围墙");
        t.Equal(500, defenses[0].Cost, "哨戒炮造价 500");
        t.Equal(1000, defenses[1].Cost, "防空炮造价 1000");
        t.Equal(1500, defenses[2].Cost, "磁能线圈造价 1500");
        t.Equal(500, defenses[3].Cost, "战斗碉堡造价 500");
        t.Equal(100, defenses[4].Cost, "苏军围墙造价 100");

        var infantry = BuildTabCatalog.Items(BuildTab.Infantry, Faction.Soviet);
        string[] expectedSoviet={"cons","engineer","adog","flakt","shk","ivan","deso","terror","boris","ccomand","civan","lunr"};
        t.Equal(expectedSoviet.Length, infantry.Length,"苏军步兵页签含苏军军犬和两种渗透科技");
        for(int i=0;i<expectedSoviet.Length;i++)
            t.Equal(expectedSoviet[i],infantry[i].ProductType,$"苏军兵营第 {i+1} 项");
        t.Check(infantry.All(item => item.FactoryType == BuildingCatalog.SovietBarracks),
            "苏军步兵全部由苏军兵营生产");

        var vehicles = BuildTabCatalog.Items(BuildTab.Vehicles, Faction.Soviet);
        t.Equal(18, vehicles.Length, "苏军载具页签有 18 个产品");
        t.Equal(ProductCatalog.RhinoType, vehicles[0].ProductType, "第 1 个是犀牛坦克");
        t.Equal(ProductCatalog.HarvesterType, vehicles[1].ProductType, "第 2 个是苏军矿车");
        t.Equal(ProductCatalog.ApocalypseType, vehicles[2].ProductType, "第 3 个是天启坦克");
        t.Equal(ProductCatalog.SovietMcvType, vehicles[8].ProductType, "第 9 个是苏军基地车");
        t.Equal(ProductCatalog.KirovType, vehicles[9].ProductType, "第 10 个是基洛夫空艇");
        t.Equal(ProductCatalog.SovietTransportType, vehicles[13].ProductType, "第 14 个是苏军运输船");
        t.Equal(ProductCatalog.SubmarineType, vehicles[15].ProductType, "第 16 个是苏军潜艇");
        t.Equal(ProductCatalog.SquidType, vehicles[17].ProductType, "最后一个是巨型乌贼");
        t.Check(vehicles.Take(9).All(item => item.FactoryType == BuildingCatalog.SovietWarFactory),
            "前 9 个苏军载具由战车工厂生产");
        t.Check(vehicles.Skip(9).Take(3).All(item=>item.FactoryType==BuildingCatalog.SovietWarFactory),
            "飞艇和两型直升机由车厂生产");
        t.Check(vehicles[12].FactoryType==BuildingCatalog.Airfield,"固定翼侦察机保留机场生产");
        t.Check(vehicles.Skip(13).All(item => item.FactoryType == BuildingCatalog.SovietNavalYard),
            "五种苏军舰船由苏军船坞生产");

        // 阵营隔离：两套建造栏互不混入对方的条目
        t.Check(!BuildTabCatalog.Items(BuildTab.Structures)
                .Any(item => item.StructureType == BuildingCatalog.SovietPowerPlant),
            "盟军主建造栏里没有苏军建筑");
        t.Check(!structures.Any(item => item.StructureType == BuildingCatalog.PowerPlant),
            "苏军主建造栏里没有盟军建筑");
        t.Check(!BuildTabCatalog.Items(BuildTab.Infantry)
                .Any(item => item.ProductType == ProductCatalog.ConscriptType),
            "盟军步兵栏里没有动员兵");
        t.Check(!infantry.Any(item => item.ProductType == ProductCatalog.GiType),
            "苏军步兵栏里没有美国大兵");
        t.Check(!BuildTabCatalog.Items(BuildTab.Vehicles)
                .Any(item => item.ProductType == ProductCatalog.RhinoType),
            "盟军载具栏里没有犀牛坦克");
        t.Check(!vehicles.Any(item => item.ProductType == ProductCatalog.GrizzlyType),
            "苏军载具栏里没有灰熊坦克");
    }
#endif

    private static void HotkeyStateMachine(TestRunner t)
    {
        var state = new BuildTabState();
        t.Equal(BuildTab.Structures, state.Current, "初始页签停在主建造栏");

        t.Equal((BuildTab?)null, state.UpdateHotkeys(false, false, false, false), "没有按键按下时不切换");

        t.Equal<BuildTab?>(BuildTab.Infantry, state.UpdateHotkeys(false, false, true, false), "按下 E 切到步兵");
        t.Equal(BuildTab.Infantry, state.Current, "当前页签变为步兵");

        t.Equal((BuildTab?)null, state.UpdateHotkeys(false, false, true, false), "按住 E 不放只切一次");

        state.UpdateHotkeys(false, false, false, false);
        t.Equal<BuildTab?>(BuildTab.Infantry, state.UpdateHotkeys(false, false, true, false), "松开再按 E 可再次切换");

        // 同一帧内多个键都是「刚按下」时，按枚举顺序遍历，后一个生效
        t.Equal<BuildTab?>(BuildTab.Vehicles, state.UpdateHotkeys(false, true, false, true), "W 与 R 同时按下时以后者 R 为准");
        t.Equal(BuildTab.Vehicles, state.Current, "当前页签变为载具");

        // 切换页签必须退出建造模式，避免新页签下还挂着上一页的建筑
        state.PendingStructure = BuildingCatalog.Refinery;
        state.Select(BuildTab.Defenses);
        t.Equal(BuildTab.Defenses, state.Current, "Select 切到防御页签");
        t.Equal<string?>(null, state.PendingStructure, "Select 清空待放置的建筑");

        state.PendingStructure = BuildingCatalog.PowerPlant;
        state.UpdateHotkeys(true, false, false, false);
        t.Equal(BuildTab.Structures, state.Current, "按下 Q 切回主建造栏");
        t.Equal<string?>(null, state.PendingStructure, "快捷键切换页签时同样退出建造模式");

        // 只改待放置建筑、不动页签时状态要保持
        state.PendingStructure = BuildingCatalog.Barracks;
        t.Equal(BuildTab.Structures, state.Current, "设置待放置建筑不改变当前页签");
        t.Equal(BuildingCatalog.Barracks, state.PendingStructure, "待放置建筑可读写");
    }

    private static void TabBarGeometry(TestRunner t)
    {
        t.EqualFloat(42f, BuildTabBar.SlotWidth(SidebarWidthProbe), "168 宽的侧边栏每个页签槽 42 像素");
        t.EqualFloat(28f, BuildTabBar.IconWidth, "页签图标宽 28 像素");
        t.EqualFloat(27f, BuildTabBar.IconHeight, "页签图标高 27 像素");

        var iconTop = BuildTabBar.IconTop(BarTopProbe, BarHeightProbe);
        t.EqualFloat(BarTopProbe - 5.5f, iconTop, "27 高的图标在 16 高的标签条里上下各探出一截");

        for (var i = 0; i < BuildTabCatalog.TabCount; i++)
        {
            var left = BuildTabBar.ButtonLeft(SidebarLeftProbe, SidebarWidthProbe, i);
            t.EqualFloat(SidebarLeftProbe + i * 42f + 7f, left, $"第 {i} 个页签图标左边界");

            var centerX = left + BuildTabBar.IconWidth / 2f;
            var centerY = iconTop + BuildTabBar.IconHeight / 2f;
            t.Equal(i, BuildTabBar.HitTest(centerX, centerY, SidebarLeftProbe, SidebarWidthProbe,
                BarTopProbe, BarHeightProbe), $"点第 {i} 个页签中心命中下标 {i}");
        }

        // 图标四边都算命中，方便点击
        var first = BuildTabBar.ButtonLeft(SidebarLeftProbe, SidebarWidthProbe, 0);
        t.Equal(0, BuildTabBar.HitTest(first, iconTop, SidebarLeftProbe, SidebarWidthProbe,
            BarTopProbe, BarHeightProbe), "图标左上角算命中");
        t.Equal(0, BuildTabBar.HitTest(first + BuildTabBar.IconWidth, iconTop + BuildTabBar.IconHeight,
            SidebarLeftProbe, SidebarWidthProbe, BarTopProbe, BarHeightProbe), "图标右下角算命中");

        t.Equal(-1, BuildTabBar.HitTest(SidebarLeftProbe - 10f, iconTop + 13f, SidebarLeftProbe, SidebarWidthProbe,
            BarTopProbe, BarHeightProbe), "标签条左侧之外不命中");
        t.Equal(-1, BuildTabBar.HitTest(SidebarLeftProbe + SidebarWidthProbe + 10f, iconTop + 13f,
            SidebarLeftProbe, SidebarWidthProbe, BarTopProbe, BarHeightProbe), "标签条右侧之外不命中");
        t.Equal(-1, BuildTabBar.HitTest(first + 14f, iconTop - 10f, SidebarLeftProbe, SidebarWidthProbe,
            BarTopProbe, BarHeightProbe), "标签条上方不命中");
        t.Equal(-1, BuildTabBar.HitTest(first + 14f, iconTop + BuildTabBar.IconHeight + 10f,
            SidebarLeftProbe, SidebarWidthProbe, BarTopProbe, BarHeightProbe), "标签条下方不命中");
        t.Equal(-1, BuildTabBar.HitTest(SidebarLeftProbe + 2f, iconTop + 13f, SidebarLeftProbe, SidebarWidthProbe,
            BarTopProbe, BarHeightProbe), "槽内图标左侧留白不命中");
    }
}
