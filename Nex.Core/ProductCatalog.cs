using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 一种可生产的单位：由哪类工厂生产、造价与生产时长。
/// 一座工厂可以登记多种产品（兵营造 GI 与工程师、兵工厂造盟军各型载具），
/// 建筑定义本身不再绑定单一产品。
/// Requires 是科技树前置建筑：不写表示只要有工厂就能造，写了就要那栋楼已完工。
/// </summary>
public sealed record ProductDefinition(
    string UnitType, string FactoryType, int Cost, float Time, string? Requires = null,
    bool CarrierDeck = false)
#if NEX_BETA && !NEX_STUDIO_CATALOG
{
    // 目录在规则加载前就可能建立。每次查询只取已解析的价格，不缓存上一局的覆盖值。
    private readonly string fallbackFactory=FactoryType;
    internal string DefaultFactory => fallbackFactory;
    public string FactoryType
    {
        get => BattleRules.Active?.Factory(UnitType) ?? fallbackFactory;
        init => fallbackFactory=value;
    }
    private readonly string? fallbackRequires=Requires;
    public string? Requires
    {
        get => BattleRules.Active is {CheckTech:true} rules && rules.Catalog.FindType(UnitType) is {Variant:false}
            ? rules.Actor(UnitType)["Prerequisite"] : fallbackRequires;
        init => fallbackRequires=value;
    }
    private readonly int fallbackCost = Cost;
    private readonly float baseSeconds = Time;
    public float Time
    {
        get => SecondsFor(OriginalUnits.Active?.FindType(UnitType));
        init => baseSeconds = value;
    }
    // Use the faction profile for shared buttons (miner, engineer, dog). A paid variant
    // can use the original clock without guessing a vanilla duration or changing its cost.
    internal float SecondsFor(OriginalUnit? actor,float power=1,int factories=1)
    {
        int cost=actor?.Cost ?? fallbackCost;
        float multiplier=actor?.BuildTimeMultiplier ?? 1f;
        float seconds=actor?.SecondsOverride ?? 0;
        if(BattleRules.Active is {Timing:true} rules && cost>0 &&
            (actor is {Cost:>0,Variant:false} || rules.CatalogCostTiming))
            return rules.Seconds(cost,multiplier,false,power,factories,
                rules.BaseSeconds(actor?.Id??UnitType,seconds),infantry:actor?.Family=="InfantryTypes");
        return seconds>0 ? seconds : baseSeconds*multiplier;
    }
    public int Cost
    {
        get => OriginalUnits.Active?.FindType(UnitType)?.Cost ?? fallbackCost;
        init => fallbackCost = value;
    }
}
#else
    ;
#endif

/// <summary>玩家可生产的单位清单，按工厂类型分组。</summary>
public static class ProductCatalog
{
    public const string GiType = "gi";
    public const string EngineerType = "engineer";
    public const string GrizzlyType = "gtnk";
    public const string HarvesterType = "harv";
    public const string IfvType = "fv";
    public const string MirageType = "mirage";
    public const string PrismType = "prism";
    public const string RobotType = "robo";
    public const string BattleFortressType = "bfort";
    public const string AlliedMcvType = "amcv";
    public const string LandingCraftType = "lcrf";
    public const string DestroyerType = "dest";
    public const string AegisType = "aegis";
    public const string CarrierType = "carrier";
    public const string SubmarineType = "sub";
    public const string IntruderType = "orca";
    public const string BlackEagleType = "beag";
    public const string NightHawkType = "shad";
    public const string CarrierIntruderType = "orca_cv";
    public const string CarrierBlackEagleType = "beag_cv";

#if NEX_BETA
    public const string RaptorType = "f22";

    // ── 苏军单位类型名（β：苏军建造栏的条目，前置见各产品定义）──────────────
    public const string ConscriptType = "cons";
    public const string FlakTrooperType = "flakt";
    public const string TeslaTrooperType = "shk";
    public const string CrazyIvanType = "ivan";
    public const string DesolatorType = "deso";
    public const string TerroristType = "terror";
    public const string BorisType = "boris";
    public const string LunarType = "lunr";
    public const string RhinoType = "htnk";
    public const string ApocalypseType = "mtnk";
    public const string TeslaTankType = "ttnk";
    public const string V3Type = "v3";
    public const string TerrorDroneType = "dron";
    public const string FlakTrackType = "htk";
    public const string KirovType = "zep";
    public const string SiegeChopperType = "schp";
    public const string DemoTruckType = "dtruck";
    public const string SovietMcvType = "smcv";
    public const string HindType = "hind";
    public const string SovietTransportType = "sapc";
    public const string SeaScorpionType = "hyd";
    public const string DreadnoughtType = "dred";
    public const string SquidType = "sqd";
    public const string SpyPlaneType = "spyp";

    // ── 盟军步兵类型名 ──────────────────────────────────────────────────
    public const string TankDestroyerType = "tnkd";
    public const string DolphinType = "dlph";
    public const string ChronoIvanType = "civan";
    public const string AttackDogType = "adog";
    public const string GuardianGiType = "ggi";
    public const string RocketeerType = "jumpjet";
    public const string SpyType = "spy";
    public const string SealType = "ghost";
    public const string TanyaType = "tany";
    public const string ChronoLegionType = "cleg";
    public const string ChronoCommandoType = "ccomand";
    public const string PsiTrooperType = "ptroop";
    public const string SniperType = "snipe";
#endif

    /// <summary>兵营产品：GI 与原版一样 200 元 8 秒；工程师 500 元，和原版造价一致。</summary>
    public static readonly ProductDefinition Gi =
        new(GiType, BuildingCatalog.Barracks, 200, 8f);

    public static readonly ProductDefinition Engineer =
        new(EngineerType, BuildingCatalog.Barracks, 500, 8f);

    /// <summary>兵工厂产品：造价与建造时长对应原版盟军科技树上的各型载具。</summary>
    public static readonly ProductDefinition Grizzly =
        new(GrizzlyType, BuildingCatalog.WarFactory, 700, 10f);

    public static readonly ProductDefinition Harvester =
        new(HarvesterType, BuildingCatalog.WarFactory, 1400, 14f);

    public static readonly ProductDefinition Ifv =
        new(IfvType, BuildingCatalog.WarFactory, 600, 10f);

    /// <summary>高级载具：幻影、光棱、战斗要塞都要作战实验室建成后才解锁。</summary>
    public static readonly ProductDefinition Mirage =
        new(MirageType, BuildingCatalog.WarFactory, 1000, 12f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition Prism =
        new(PrismType, BuildingCatalog.WarFactory, 1200, 12f, BuildingCatalog.BattleLab);

    /// <summary>机器人坦克：原版必须有一座完工的机器人控制中心才能生产。</summary>
    public static readonly ProductDefinition Robot =
        new(RobotType, BuildingCatalog.WarFactory, 600, 8f, BuildingCatalog.RobotControlCenter);

    public static readonly ProductDefinition BattleFortress =
        new(BattleFortressType, BuildingCatalog.WarFactory, 2000, 20f, BuildingCatalog.BattleLab);

    /// <summary>
    /// 盟军基地车：兵工厂在基地被打光后再造一辆，展开即可重开一套基地，
    /// 也是玩家在基地被拆后翻盘的手段。造价与苏军基地车对齐。
    /// </summary>
    public static readonly ProductDefinition AlliedMcv =
        new(AlliedMcvType, BuildingCatalog.WarFactory, 2000, 20f);

    /// <summary>登陆艇（原版 LCRF Landing Craft）：海军船坞生产，造价 900。</summary>
    public static readonly ProductDefinition LandingCraft =
        new(LandingCraftType, BuildingCatalog.NavalYard, 900, 12f);

    /// <summary>驱逐舰（DEST）：船坞基础战舰，造价 1000；主炮 155mm，射程远但射速慢。</summary>
    public static readonly ProductDefinition Destroyer =
        new(DestroyerType, BuildingCatalog.NavalYard, 1000, 12f);

    /// <summary>神盾巡洋舰（AEGIS）：造价 1200，需要作战实验室；主武器 Medusa 射程 12。</summary>
    public static readonly ProductDefinition Aegis =
        new(AegisType, BuildingCatalog.NavalYard, 1200, 14f, BuildingCatalog.BattleLab);

    /// <summary>航空母舰（CARRIER）：造价 200，需要作战实验室（原版前置 GAYARD+TECH）。</summary>
    public static readonly ProductDefinition Carrier =
        new(CarrierType, BuildingCatalog.NavalYard, 200, 20f, BuildingCatalog.BattleLab);

    /// <summary>
    /// 台风潜艇（SUB）：船坞生产，造价 1000。潜航状态普通武器锁不到，
    /// 只能靠驱逐舰放出的鱼鹰反潜；用来验证驱逐舰的双模式。
    /// </summary>
    public static readonly ProductDefinition Submarine =
        new(SubmarineType, BuildingCatalog.NavalYard, 1000, 12f);

    /// <summary>盟军战机：由空军指挥部生产，造价与建造时长与陆军载具同一档。</summary>
    public static readonly ProductDefinition Intruder =
        new(IntruderType, BuildingCatalog.Airfield, 1200, 12f);

    public static readonly ProductDefinition BlackEagle =
        new(BlackEagleType, BuildingCatalog.Airfield, 1200, 12f);
#if NEX_BETA
    public static readonly ProductDefinition Raptor =
        new(RaptorType, BuildingCatalog.Airfield, 1800, 18f);
#endif

    /// <summary>夜莺直升机（原版 SHAD）：由空军指挥部生产，造价 1000，低空机枪支援。</summary>
    public static readonly ProductDefinition NightHawk =
        new(NightHawkType, BuildingCatalog.Airfield, 1000, 12f);

    /// <summary>
    /// 舰载型：和陆基型是同一种飞机（同样的外观与武器），但要靠航母甲板起降。
    /// 造价 1600 比陆基型的 1200 贵一档，体现「航母可以边移动边补机」的代价；
    /// 场上有完工航母时才解锁，出厂直接停到航母甲板上。
    /// </summary>
    public static readonly ProductDefinition CarrierIntruder =
        new(CarrierIntruderType, BuildingCatalog.Airfield, 1600, 12f, CarrierDeck: true);

    public static readonly ProductDefinition CarrierBlackEagle =
        new(CarrierBlackEagleType, BuildingCatalog.Airfield, 1600, 12f, CarrierDeck: true);

#if NEX_BETA
    // ── 苏军步兵（前置按原版 Prerequisite= 写）──────────────────────────
    public static readonly ProductDefinition Conscript =
        new(ConscriptType, BuildingCatalog.Barracks, 200, 8f);

    /// <summary>防空步兵：原版 FLAKT 要兵营 + 雷达塔，解锁后就一直能造。</summary>
    public static readonly ProductDefinition FlakTrooper =
        new(FlakTrooperType, BuildingCatalog.Barracks, 300, 8f, BuildingCatalog.SovietRadar);

    /// <summary>磁暴步兵：原版 SHK 只要兵营，雷达和作战实验室都不必先建。</summary>
    public static readonly ProductDefinition TeslaTrooper =
        new(TeslaTrooperType, BuildingCatalog.Barracks, 500, 10f);

    public static readonly ProductDefinition CrazyIvan =
        new(CrazyIvanType, BuildingCatalog.Barracks, 500, 10f, BuildingCatalog.SovietRadar);

    public static readonly ProductDefinition Desolator =
        new(DesolatorType, BuildingCatalog.Barracks, 600, 10f, BuildingCatalog.SovietRadar);

    public static readonly ProductDefinition Terrorist =
        new(TerroristType, BuildingCatalog.Barracks, 400, 8f, BuildingCatalog.SovietRadar);

    public static readonly ProductDefinition Boris =
        new(BorisType, BuildingCatalog.Barracks, 1200, 12f, BuildingCatalog.SovietBattleLab);

    public static readonly ProductDefinition Lunar =
        new(LunarType, BuildingCatalog.Barracks, 800, 10f, BuildingCatalog.SovietBattleLab);

    // ── 盟军步兵 ────────────────────────────────────────────────────────
    public static readonly ProductDefinition TankDestroyer =
        new(TankDestroyerType, BuildingCatalog.WarFactory, 900, 12f, BuildingCatalog.Airfield);
    public static readonly ProductDefinition Dolphin =
        new(DolphinType, BuildingCatalog.NavalYard, 500, 8f, BuildingCatalog.BattleLab);
    public static readonly ProductDefinition ChronoIvan =
        new(ChronoIvanType, BuildingCatalog.Barracks, 1750, 12f, BuildingCatalog.SovietBattleLab);
    public static readonly ProductDefinition AttackDog =
        new(AttackDogType, BuildingCatalog.Barracks, 200, 8f);

    public static readonly ProductDefinition GuardianGi =
        new(GuardianGiType, BuildingCatalog.Barracks, 400, 8f);

    public static readonly ProductDefinition Rocketeer =
        new(RocketeerType, BuildingCatalog.Barracks, 600, 10f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition Spy =
        new(SpyType, BuildingCatalog.Barracks, 1000, 12f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition Seal =
        new(SealType, BuildingCatalog.Barracks, 1000, 12f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition Tanya =
        new(TanyaType, BuildingCatalog.Barracks, 1500, 14f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition ChronoLegion =
        new(ChronoLegionType, BuildingCatalog.Barracks, 1500, 14f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition ChronoCommando =
        new(ChronoCommandoType, BuildingCatalog.Barracks, 2000, 18f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition PsiTrooper =
        new(PsiTrooperType, BuildingCatalog.Barracks, 1000, 12f, BuildingCatalog.BattleLab);

    public static readonly ProductDefinition Sniper =
        new(SniperType, BuildingCatalog.Barracks, 600, 10f, BuildingCatalog.BattleLab);

    // ── 苏军载具（前置按原版 Prerequisite= 写）─────────────────────────
    public static readonly ProductDefinition Rhino =
        new(RhinoType, BuildingCatalog.WarFactory, 700, 10f);

    public static readonly ProductDefinition Apocalypse =
        new(ApocalypseType, BuildingCatalog.WarFactory, 1750, 20f, BuildingCatalog.SovietBattleLab);

    /// <summary>磁能坦克：原版 TTNK 要战车工厂 + 雷达塔。</summary>
    public static readonly ProductDefinition TeslaTank =
        new(TeslaTankType, BuildingCatalog.WarFactory, 1200, 14f, BuildingCatalog.SovietRadar);

    /// <summary>V3 火箭车：原版 V3 要战车工厂 + 雷达塔。</summary>
    public static readonly ProductDefinition V3Launcher =
        new(V3Type, BuildingCatalog.WarFactory, 800, 12f, BuildingCatalog.SovietRadar);

    public static readonly ProductDefinition TerrorDrone =
        new(TerrorDroneType, BuildingCatalog.WarFactory, 500, 8f);

    public static readonly ProductDefinition FlakTrack =
        new(FlakTrackType, BuildingCatalog.WarFactory, 500, 10f);

    /// <summary>自爆卡车：原版 DTRUCK 要战车工厂 + 雷达塔。</summary>
    public static readonly ProductDefinition DemoTruck =
        new(DemoTruckType, BuildingCatalog.WarFactory, 1500, 15f, BuildingCatalog.SovietRadar);

    /// <summary>苏军基地车：原版 SMCV 要战车工厂 + 维修厂。</summary>
    public static readonly ProductDefinition SovietMcv =
        new(SovietMcvType, BuildingCatalog.WarFactory, 2000, 20f, BuildingCatalog.SovietServiceDepot);

    // ── 苏联空军（本工程统一由机场生产）────────────────────────────────
    public static readonly ProductDefinition Kirov =
        new(KirovType, BuildingCatalog.Airfield, 2000, 25f, BuildingCatalog.SovietBattleLab);

    public static readonly ProductDefinition SiegeChopper =
        new(SiegeChopperType, BuildingCatalog.Airfield, 1200, 14f, BuildingCatalog.SovietBattleLab);

    /// <summary>雌鹿：原版 HIND 只写 NAWEAP，没有雷达或作战实验室的前置。</summary>
    public static readonly ProductDefinition Hind =
        new(HindType, BuildingCatalog.Airfield, 1000, 12f);

    public static readonly ProductDefinition SpyPlane =
        new(SpyPlaneType, BuildingCatalog.Airfield, 800, 10f);

    // ── 苏军海军 ────────────────────────────────────────────────────────
    public static readonly ProductDefinition SovietTransport =
        new(SovietTransportType, BuildingCatalog.NavalYard, 900, 12f);

    /// <summary>海蝎：原版 HYD 要船坞 + 雷达塔。</summary>
    public static readonly ProductDefinition SeaScorpion =
        new(SeaScorpionType, BuildingCatalog.NavalYard, 600, 8f, BuildingCatalog.SovietRadar);

    public static readonly ProductDefinition Dreadnought =
        new(DreadnoughtType, BuildingCatalog.NavalYard, 2000, 20f, BuildingCatalog.SovietBattleLab);

    public static readonly ProductDefinition Squid =
        new(SquidType, BuildingCatalog.NavalYard, 1000, 12f, BuildingCatalog.SovietBattleLab);
#endif

    private static readonly ProductDefinition[] AllProducts =
    {
        Gi, Engineer, Grizzly, Harvester, Ifv, Mirage, Prism, Robot, BattleFortress, AlliedMcv,
        LandingCraft,
        Destroyer, Aegis, Carrier, Submarine, Intruder, BlackEagle, NightHawk, CarrierIntruder, CarrierBlackEagle,
#if NEX_BETA
        Raptor,
        Conscript, FlakTrooper, TeslaTrooper, CrazyIvan, Desolator, Terrorist, Boris, Lunar,
        AttackDog, GuardianGi, Rocketeer, Spy, Seal, Tanya, ChronoLegion, ChronoCommando,
        PsiTrooper, Sniper, ChronoIvan,
        Rhino, Apocalypse, TeslaTank, V3Launcher, TerrorDrone, FlakTrack, DemoTruck, SovietMcv, TankDestroyer,
        Kirov, SiegeChopper, Hind, SpyPlane, SovietTransport, SeaScorpion, Dreadnought, Squid, Dolphin,
#endif
    };

    private static readonly ProductDefinition[] BarracksProducts = { Gi, Engineer,
#if NEX_BETA
        Conscript, FlakTrooper, TeslaTrooper, CrazyIvan, Desolator, Terrorist, Boris, Lunar,
        AttackDog, GuardianGi, Rocketeer, Spy, Seal, Tanya, ChronoLegion, ChronoCommando,
        PsiTrooper, Sniper, ChronoIvan,
#endif
    };

    private static readonly ProductDefinition[] WarFactoryProducts =
    {
        Grizzly, Harvester, Ifv, Mirage, Prism, Robot, BattleFortress, AlliedMcv,
#if NEX_BETA
        Rhino, Apocalypse, TeslaTank, V3Launcher, TerrorDrone, FlakTrack, DemoTruck, SovietMcv, TankDestroyer,
#endif
    };

    private static readonly ProductDefinition[] NavalYardProducts =
    {
        LandingCraft, Destroyer, Aegis, Carrier, Submarine,
#if NEX_BETA
        SovietTransport, SeaScorpion, Dreadnought, Squid, Dolphin,
#endif
    };

    private static readonly ProductDefinition[] AirfieldProducts =
    {
        Intruder, BlackEagle, NightHawk, CarrierIntruder, CarrierBlackEagle,
#if NEX_BETA
        Raptor,
        Kirov, SiegeChopper, Hind, SpyPlane,
#endif
    };

    /// <summary>航母自身的生产线：只造能在甲板上起降的舰载型。</summary>
    private static readonly ProductDefinition[] CarrierProducts =
    {
        CarrierIntruder, CarrierBlackEagle,
    };

    /// <summary>舰载型产品：要有完工航母才解锁，出厂直接停到甲板上。</summary>
    public static bool IsCarrierDeckVariant(string unitType)
        => Get(unitType)?.CarrierDeck == true;

    /// <summary>某类工厂能生产的产品，按建造栏里的顺序排列；不生产的建筑返回空数组。</summary>
    /// <summary>
    /// 这个产品是不是固定翼飞机：飞机出厂就要占一个停机位（机场 4 个、航母 3 个），
    /// 机位不够时不再接单，建造栏里的图标也会压暗。
    /// </summary>
#if !NEX_STUDIO_CATALOG
    public static bool IsAircraft(string unitType) => UnitRules.Get(unitType)?.Aircraft == true;

    public static bool NeedsBerth(string unitType) => IsAircraft(unitType) &&
#if NEX_BETA
        (BattleRules.Active is not {Docks:true} db || db.Factory(unitType) is null or BuildingCatalog.Airfield);
#else
        true;
#endif

    public static ProductDefinition[] ForFactory(string factoryType) =>
#if NEX_BETA
        BattleRules.Active is {} rules ? rules.Products(BuildingCatalog.FactoryKind(factoryType)) :
#endif
        factoryType switch
    {
        BuildingCatalog.Barracks => BarracksProducts,
        BuildingCatalog.WarFactory => WarFactoryProducts,
        BuildingCatalog.NavalYard => NavalYardProducts,
        BuildingCatalog.Airfield => AirfieldProducts,
        _ => Array.Empty<ProductDefinition>(),
    };

#endif
    /// <summary>航母能生产的产品：舰载型飞机，出厂直接停在自己的甲板上。</summary>
    public static ProductDefinition[] ForCarrier() => CarrierProducts;

    /// <summary>按单位类型查产品定义；不是可生产单位时返回 null。</summary>
    public static ProductDefinition? Get(string unitType)
    {
        foreach (var product in AllProducts)
            if (product.UnitType == unitType)
                return product;

        return null;
    }

    /// <summary>该工厂能否生产这种单位；苏军兵营/战车工厂/船坞按工厂类别比对。</summary>
    public static bool CanProduce(string factoryType, string unitType)
        => Get(unitType)?.FactoryType == BuildingCatalog.FactoryKind(factoryType);

    /// <summary>全部可生产单位，测试与诊断用。</summary>
    public static IReadOnlyList<ProductDefinition> All => AllProducts;
}
