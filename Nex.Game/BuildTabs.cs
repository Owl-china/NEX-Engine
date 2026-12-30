using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>侧边栏的四个建造页签，对应原版的主建造栏、防御、步兵、载具。</summary>
public enum BuildTab
{
    Structures,
    Defenses,
    Infantry,
    Vehicles,
}

/// <summary>
/// 建造面板里的一项。StructureType 非空表示建筑，新建时选择施工方式，成品进入选址。
/// ProductType 非空表示向 FactoryType 对应的工厂下单生产。
/// </summary>
public readonly record struct BuildItem(string? StructureType, string? FactoryType, string? ProductType)
{
    public int Cost => StructureType is not null
        ? BuildingCatalog.Get(StructureType).Cost
        : ProductCatalog.Get(ProductType!)?.Cost ?? 0;
}

/// <summary>各页签的建造条目，以及页签与快捷键的一一对应关系。</summary>
public static class BuildTabCatalog
{
    /// <summary>页签数量：快捷键与页签按同一下标一一对应。</summary>
    public const int TabCount = 4;

    /// <summary>四个页签快捷键，顺序与 <see cref="BuildTab"/> 一致：Q 主建造栏、W 防御、E 步兵、R 载具。</summary>
    public static readonly int[] Hotkeys = { Key.Q, Key.W, Key.E, Key.R };

    // ── 盟军：主建造栏 / 防御 / 步兵 / 载具 ──────────────────────────────
    private static readonly BuildItem[] AlliedStructures =
    {
        new(BuildingCatalog.Refinery, null, null),
        new(BuildingCatalog.PowerPlant, null, null),
        new(BuildingCatalog.Barracks, null, null),
        new(BuildingCatalog.WarFactory, null, null),
        new(BuildingCatalog.Airfield, null, null),
        new(BuildingCatalog.BattleLab, null, null),
        new(BuildingCatalog.WeatherControl, null, null),
        new(BuildingCatalog.ServiceDepot, null, null),
        new(BuildingCatalog.RobotControlCenter, null, null),
        new(BuildingCatalog.SpySat, null, null),
        new(BuildingCatalog.OrePurifier, null, null),
        new(BuildingCatalog.Chronosphere, null, null),
        new(BuildingCatalog.NavalYard, null, null),
    };

    private static readonly BuildItem[] AlliedDefenses =
    {
        new(BuildingCatalog.Pillbox, null, null),
        new(BuildingCatalog.GunTurret, null, null),
        new(BuildingCatalog.GapGenerator, null, null),
        new(BuildingCatalog.ConcreteWall, null, null),
#if NEX_BETA
        new(BuildingCatalog.PrismTower, null, null),
        new(BuildingCatalog.GrandCannon, null, null),
        new(BuildingCatalog.Patriot, null, null),
#endif
    };

    private static readonly BuildItem[] AlliedInfantry =
    {
        new(null, BuildingCatalog.Barracks, ProductCatalog.GiType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.EngineerType),
#if NEX_BETA
        new(null, BuildingCatalog.Barracks, ProductCatalog.AttackDogType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.GuardianGiType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.RocketeerType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.SpyType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.SealType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.TanyaType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.ChronoLegionType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.ChronoCommandoType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.ChronoIvanType),
        new(null, BuildingCatalog.Barracks, ProductCatalog.SniperType),
#endif
    };

    private static readonly BuildItem[] AlliedVehicles =
    {
        new(null, BuildingCatalog.WarFactory, ProductCatalog.GrizzlyType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.HarvesterType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.IfvType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.MirageType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.PrismType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.RobotType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.BattleFortressType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.AlliedMcvType),
        new(null, BuildingCatalog.NavalYard, ProductCatalog.LandingCraftType),
        new(null, BuildingCatalog.NavalYard, ProductCatalog.DestroyerType),
        new(null, BuildingCatalog.NavalYard, ProductCatalog.AegisType),
        new(null, BuildingCatalog.NavalYard, ProductCatalog.CarrierType),
#if NEX_BETA
        new(null, BuildingCatalog.NavalYard, ProductCatalog.DolphinType),
        new(null, BuildingCatalog.WarFactory, ProductCatalog.TankDestroyerType),
#else
        new(null, BuildingCatalog.NavalYard, ProductCatalog.SubmarineType),
#endif
        new(null, BuildingCatalog.Airfield, ProductCatalog.IntruderType),
        new(null, BuildingCatalog.Airfield, ProductCatalog.BlackEagleType),
#if NEX_BETA
        new(null, BuildingCatalog.WarFactory, ProductCatalog.NightHawkType),
        new(null, BuildingCatalog.Airfield, ProductCatalog.RaptorType),
#else
        new(null, BuildingCatalog.Airfield, ProductCatalog.NightHawkType),
#endif
        new(null, BuildingCatalog.Airfield, ProductCatalog.CarrierIntruderType),
        new(null, BuildingCatalog.Airfield, ProductCatalog.CarrierBlackEagleType),
    };

#if NEX_BETA
    // ── 苏军：独立的一条建造栏，不再和盟军条目混排 ──────────────────────
    private static readonly BuildItem[] SovietStructures =
    {
        new(BuildingCatalog.SovietPowerPlant, null, null),
        new(BuildingCatalog.SovietBarracks, null, null),
        new(BuildingCatalog.SovietRefinery, null, null),
        new(BuildingCatalog.SovietWarFactory, null, null),
        // 两阵营共用同一座机场（本工程没有单独的苏军机场建筑），
        // 前置由 GameWorld 按苏军矿厂放行
        new(BuildingCatalog.Airfield, null, null),
        new(BuildingCatalog.SovietRadar, null, null),
        new(BuildingCatalog.SovietNavalYard, null, null),
        new(BuildingCatalog.SovietServiceDepot, null, null),
        new(BuildingCatalog.SovietBattleLab, null, null),
        new(BuildingCatalog.SovietNuclearReactor, null, null),
        new(BuildingCatalog.SovietIndustrialPlant, null, null),
        new(BuildingCatalog.SovietIronCurtain, null, null),
        new(BuildingCatalog.SovietMissileSilo, null, null),
    };

    private static readonly BuildItem[] SovietDefenses =
    {
        new(BuildingCatalog.SovietSentryGun, null, null),
        new(BuildingCatalog.SovietFlakCannon, null, null),
        new(BuildingCatalog.SovietTeslaCoil, null, null),
        new(BuildingCatalog.SovietBunker, null, null),
        new(BuildingCatalog.SovietWall, null, null),
    };

    /// <summary>苏军步兵统一由苏军兵营生产，产品表按兵营类别与盟军共用。</summary>
    private static readonly BuildItem[] SovietInfantry =
    {
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.ConscriptType),
        // 原版 ENGINEER 两阵营共用（前置 Barracks），苏军兵营同样能造工程师
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.EngineerType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.AttackDogType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.FlakTrooperType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.TeslaTrooperType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.CrazyIvanType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.DesolatorType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.TerroristType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.BorisType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.ChronoCommandoType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.ChronoIvanType),
        new(null, BuildingCatalog.SovietBarracks, ProductCatalog.LunarType),
    };

    private static readonly BuildItem[] SovietVehicles =
    {
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.RhinoType),
        // 原版 HARV 由战车工厂生产（前置 NAWEAP + PROC），矿场只附送一辆，后续靠这里补
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.HarvesterType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.ApocalypseType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.TeslaTankType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.V3Type),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.TerrorDroneType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.FlakTrackType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.DemoTruckType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.SovietMcvType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.KirovType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.SiegeChopperType),
        new(null, BuildingCatalog.SovietWarFactory, ProductCatalog.HindType),
        new(null, BuildingCatalog.Airfield, ProductCatalog.SpyPlaneType),
        new(null, BuildingCatalog.SovietNavalYard, ProductCatalog.SovietTransportType),
        new(null, BuildingCatalog.SovietNavalYard, ProductCatalog.SeaScorpionType),
        // 原版 SUB 是苏军台风潜艇（前置 NAYARD），与盟军共用同一套单位实现
        new(null, BuildingCatalog.SovietNavalYard, ProductCatalog.SubmarineType),
        new(null, BuildingCatalog.SovietNavalYard, ProductCatalog.DreadnoughtType),
        new(null, BuildingCatalog.SovietNavalYard, ProductCatalog.SquidType),
    };
#endif

    /// <summary>某个阵营在某个页签下的建造条目；α 版没有苏军建造栏，一律按盟军返回。</summary>
    public static BuildItem[] Items(BuildTab tab) => Items(tab, Faction.Allied);

    public static BuildItem[] Items(BuildTab tab, Faction faction)
    {
#if NEX_BETA
        if (faction == Faction.Soviet)
        {
            return tab switch
            {
                BuildTab.Defenses => SovietDefenses,
                BuildTab.Infantry => SovietInfantry,
                BuildTab.Vehicles => SovietVehicles,
                _ => SovietStructures,
            };
        }
#else
        _ = faction;
#endif

        return tab switch
        {
            BuildTab.Defenses => AlliedDefenses,
            BuildTab.Infantry => AlliedInfantry,
            BuildTab.Vehicles => AlliedVehicles,
            _ => AlliedStructures,
        };
    }
}

/// <summary>标签条上四个页签按钮的几何与命中判定，绘制与点击共用同一套坐标。</summary>
public static class BuildTabBar
{
    /// <summary>原版 tab00~tab03.shp 的画布尺寸：28×27，图标会探出 16 像素高的标签条。</summary>
    public const float IconWidth = 28f;

    /// <summary>页签图标高度。</summary>
    public const float IconHeight = 27f;

    /// <summary>四个页签在标签条里等宽排布。</summary>
    public static float SlotWidth(float sidebarWidth) => sidebarWidth / BuildTabCatalog.TabCount;

    /// <summary>第 index 个页签图标的左上角 x。</summary>
    public static float ButtonLeft(float sidebarLeft, float sidebarWidth, int index) =>
        sidebarLeft + index * SlotWidth(sidebarWidth) + (SlotWidth(sidebarWidth) - IconWidth) / 2f;

    /// <summary>页签图标在标签条里垂直居中，上下各探出一截。</summary>
    public static float IconTop(float barTop, float barHeight) => barTop + (barHeight - IconHeight) / 2f;

    /// <summary>点在哪个页签按钮上，返回页签下标；点在标签条之外返回 -1。</summary>
    public static int HitTest(float x, float y, float sidebarLeft, float sidebarWidth, float barTop, float barHeight)
    {
        var top = IconTop(barTop, barHeight);
        for (var i = 0; i < BuildTabCatalog.TabCount; i++)
        {
            var left = ButtonLeft(sidebarLeft, sidebarWidth, i);
            if (x < left || x > left + IconWidth)
                continue;

            if (y < top || y > top + IconHeight)
                continue;

            return i;
        }

        return -1;
    }
}

/// <summary>
/// 页签状态：当前页签 + 建造模式下待放置的建筑。
/// 快捷键按「按下瞬间」生效，按住不放只切一次。
/// </summary>
public sealed class BuildTabState
{
    private readonly bool[] _held = new bool[BuildTabCatalog.TabCount];

    public BuildTab Current { get; private set; } = BuildTab.Structures;

    /// <summary>建造模式下待放置的建筑类型；null 表示不在建造模式。</summary>
    public string? PendingStructure { get; set; }

    /// <summary>切换页签，同时退出建造模式，避免新页签下还挂着上一页的建筑。</summary>
    public void Select(BuildTab tab)
    {
        Current = tab;
        PendingStructure = null;
    }

    /// <summary>
    /// 按当前帧四个快捷键的按下状态推进状态机。
    /// 返回本帧刚切换到的页签，本帧没切换则返回 null。
    /// </summary>
    public BuildTab? UpdateHotkeys(bool q, bool w, bool e, bool r)
    {
        var switched = -1;
        if (Track(0, q))
            switched = 0;
        if (Track(1, w))
            switched = 1;
        if (Track(2, e))
            switched = 2;
        if (Track(3, r))
            switched = 3;

        if (switched < 0)
            return null;

        var tab = (BuildTab)switched;
        Select(tab);
        return tab;
    }

    private bool Track(int index, bool down)
    {
        var pressed = down && !_held[index];
        _held[index] = down;
        return pressed;
    }
}
