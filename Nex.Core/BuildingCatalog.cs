using System;

namespace Nex.Core;

/// <summary>
/// 建筑定义：占地尺寸、造价、电力收支、耐久、施工时长，
/// 以及科技树前置建筑（Requires，为 null 表示没有前置）。
/// 原版科技树有的建筑要同时满足两三条前置（战车工厂要矿厂 + 兵营、作战实验室要
/// 战车工厂 + 雷达），因此 Requires 支持逗号分隔，写几条就要全部完工。
/// 能生产哪些单位统一由 <see cref="ProductCatalog"/> 登记，一座工厂可以产多种单位。
/// </summary>
public sealed record BuildingDefinition(
    string Type,
    int Width,
    int Height,
    int Cost,
    int Power,
    float MaxHp,
    float BuildSeconds,
    string? Requires = null,
    bool NeedsWater = false)
#if NEX_BETA && !NEX_STUDIO_CATALOG
{
    // These records can be created before LoadRules. Keep the original fallback for Alpha
    // and for unconfigured scenarios, but never retain a row from a previous match.
    private readonly int legacyWidth = Width;
    public int Width
    {
        get => BattleRules.For(Type)?.Width ?? legacyWidth;
        init => legacyWidth = value;
    }
    private readonly int legacyHeight = Height;
    public int Height
    {
        get => BattleRules.For(Type)?.Height ?? legacyHeight;
        init => legacyHeight = value;
    }
    private readonly int legacyCost = Cost;
    public int Cost
    {
        get => BattleRules.For(Type)?.Cost ?? legacyCost;
        init => legacyCost = value;
    }
    private readonly int legacyPower = Power;
    public int Power
    {
        get => BattleRules.For(Type)?.Power ?? legacyPower;
        init => legacyPower = value;
    }
    private readonly float legacyMaxHp = MaxHp;
    public float MaxHp
    {
        get => BattleRules.For(Type)?.Strength ?? legacyMaxHp;
        init => legacyMaxHp = value;
    }
    private readonly float legacyBuildSeconds = BuildSeconds;
    public float BuildSeconds
    {
        get => SecondsFor();
        init => legacyBuildSeconds = value;
    }
    internal float SecondsFor(float power=1,int factories=1)
    {
        if(BattleRules.Active is not {} rules)return legacyBuildSeconds;
        if(rules.Site(Type) is not {} site)
            return rules.FallbackSeconds(Type,legacyCost,legacyBuildSeconds,power,factories);
        if(rules.Timing)return rules.SiteSeconds(site,power,factories);
        return site.SecondsOverride>0 ? site.SecondsOverride : legacyBuildSeconds;
    }
    private readonly string? legacyRequires = Requires;
    public string? Requires
    {
        get => BattleRules.Active is {CheckTech:true} rules && rules.Site(Type) is {} site
            ? site.Prerequisite : legacyRequires;
        init => legacyRequires = value;
    }
    private readonly bool legacyNeedsWater = NeedsWater;
    public bool NeedsWater
    {
        get => BattleRules.For(Type)?.Naval ?? legacyNeedsWater;
        init => legacyNeedsWater = value;
    }
}
#else
    ;
#endif

/// <summary>建筑清单。构造参数仅为基础版与未加载规则时的后备值。</summary>
public static class BuildingCatalog
{
    public const string ConstructionYard = "gacnst";
    public const string Refinery = "refinery";
    public const string PowerPlant = "power";
    public const string Barracks = "barracks";
    public const string WarFactory = "warfactory";
    public const string BattleLab = "gatech";
    public const string WeatherControl = "gaweat";
    public const string Airfield = "gaairc";
    public const string NavalYard = "gayard";
    public const string Pillbox = "gapill";
    public const string GunTurret = "gagun";

    // ── 苏军建筑（β）────────────────────────────────────────────────────
    public const string SovietConstructionYard = "nacnst";
    public const string SovietPowerPlant = "napowr";
    public const string SovietBarracks = "nahand";
    public const string SovietRefinery = "narefn";
    public const string SovietWarFactory = "naweap";
    public const string SovietRadar = "naradr";
    public const string SovietNavalYard = "nayard";
    public const string SovietServiceDepot = "nadept";
    public const string SovietBattleLab = "natech";
    public const string SovietNuclearReactor = "nanrct";
    public const string SovietIndustrialPlant = "naindp";
    public const string SovietWall = "nawall";
    public const string SovietSentryGun = "nalasr";
    public const string SovietFlakCannon = "naflak";
    public const string SovietTeslaCoil = "tesla";
    public const string SovietBunker = "nabnkr";
    public const string SovietIronCurtain = "nairon";
    public const string SovietMissileSilo = "namisl";

    // ── 盟军科技建筑 ────────────────────────────────────────────────────
    public const string ServiceDepot = "gadept";
    public const string OrePurifier = "gaorep";
    public const string RobotControlCenter = "garobo";
    public const string SpySat = "gaspysat";
    public const string GapGenerator = "gagap";
    public const string Chronosphere = "gacsph";

    public const string ConcreteWall = "gawall";

#if NEX_BETA
    public const string PrismTower = "atesla";
    public const string GrandCannon = "gtgcan";
    public const string Patriot = "nasam";

    public static readonly BuildingDefinition PrismTowerDef =
        new(PrismTower,1,1,1500,-75,600f,15f,PowerPlant+","+Airfield+","+ConstructionYard);
    public static readonly BuildingDefinition GrandCannonDef =
        new(GrandCannon,2,2,2000,-100,900f,20f,Airfield+","+ConstructionYard);
    public static readonly BuildingDefinition PatriotDef =
        new(Patriot,1,1,1000,-50,900f,10f,Barracks+","+ConstructionYard);
#endif

    /// <summary>
    /// 基地主建筑（原版 GACNST）：由基地车 AMCV 原地展开而来，不能在建造栏里直接花钱造，
    /// 因此不进 <see cref="All"/> 的建造清单，只作为科技树的根节点存在。
    /// 自带 50 电力且自身不耗电：开局只有基地时电力也是正的，
    /// 第一座电厂盖好之前施工与生产都不会吃到低电力降速。
    /// </summary>
    public static readonly BuildingDefinition ConstructionYardDef =
        new(ConstructionYard, 4, 4, 3000, 50, 1000f, 30f);

    /// <summary>
    /// 建筑清单。Requires 是科技树前置：基地车展开出主建筑后只能先造电厂，
    /// 电厂建好后同时解锁精炼厂与兵营，有了兵营才能造兵工厂，机枪塔则要兵工厂才能造。
    /// </summary>
    public static readonly BuildingDefinition RefineryDef =
        new(Refinery, 4, 3, 1000, -30, 1500f, 18f, PowerPlant);

    /// <summary>电厂：原版 art.ini 的 GAPOWR 是 Foundation=2x2。前置基地主建筑，是第一座可造建筑。</summary>
    public static readonly BuildingDefinition PowerPlantDef =
        new(PowerPlant, 2, 2, 600, 150, 900f, 10f, ConstructionYard);

    /// <summary>兵营：GAPILE，原版造价 500、耗电 10；生产 GI 与工程师（见 ProductCatalog）。前置电厂。</summary>
    public static readonly BuildingDefinition BarracksDef =
        new(Barracks, 3, 2, 500, -10, 800f, 12f, PowerPlant);

    /// <summary>兵工厂：原版 art.ini 的 GAWEAP 是 Foundation=5x3，造价 1200、耗电 25；生产盟军各型载具。前置兵营。</summary>
    public static readonly BuildingDefinition WarFactoryDef =
        new(WarFactory, 5, 3, 1200, -25, 1300f, 15f, Barracks);

    /// <summary>碉堡（GAPILL）：占地一格、不耗电的轻防御工事。前置兵营。</summary>
    public static readonly BuildingDefinition PillboxDef =
        new(Pillbox, 1, 1, 400, 0, 600f, 8f, Barracks);

    /// <summary>
    /// 空军指挥部（原版 GAAIRC，art.ini Foundation=3x2、Cameo=HELIICON）：
    /// 造价 1000、耗电 50、耐久 600，与兵工厂并列——兵营建好后两条线都解锁。
    /// </summary>
    public static readonly BuildingDefinition AirfieldDef =
        new(Airfield, 3, 2, 1000, -50, 600f, 16f, Barracks);

    /// <summary>机枪塔（GAGUN）：占地一格、造价与耐久都略高的防御工事。前置兵工厂。</summary>
    public static readonly BuildingDefinition GunTurretDef =
        new(GunTurret, 1, 1, 600, 0, 700f, 10f, WarFactory);

    /// <summary>
    /// 作战实验室（原版 GATECH）：造价 2000、耗电 100、耐久 500，占地 3×2。
    /// 原版前置是兵工厂 + 雷达 + 主建筑，本作没有雷达建筑，按兵工厂一条线接下去。
    /// 幻影坦克、光棱坦克、战斗要塞这些高级载具要等它建成才能生产。
    /// </summary>
    public static readonly BuildingDefinition BattleLabDef =
        new(BattleLab, 3, 2, 2000, -100, 500f, 20f, WarFactory);

    /// <summary>
    /// 天气控制机（原版 GAWEAT，Image=GAWETH）：造价 5000、耗电 200、耐久 1000，占地 3×3。
    /// 原版前置是作战实验室，这里同样接在作战实验室之后，建成后自动充能天气风暴。
    /// </summary>
    // TEMP：测试用，建造时间临时改为 5 秒，测试后恢复 30 秒
    public static readonly BuildingDefinition WeatherControlDef =
        new(WeatherControl, 3, 3, 5000, -200, 1000f, 5f, BattleLab);

    /// <summary>
    /// 海军船坞（原版 GAYARD）：1500 耐久、造价 1000、耗电 25，只能建在水面上；
    /// 生产登陆艇一类的船只。原版 art.ini 的 Foundation 是 4x4，这里照抄。
    /// </summary>
    public static readonly BuildingDefinition NavalYardDef =
        new(NavalYard, 4, 4, 1000, -25, 1500f, 20f, WarFactory, NeedsWater: true);

    /// <summary>混凝土围墙（GAWALL）：占地一格、原版 Strength=300、Cost=100，前置兵营。</summary>
    public static readonly BuildingDefinition ConcreteWallDef =
        new(ConcreteWall, 1, 1, 100, 0, 300f, 6f, Barracks);

    // ── 盟军科技建筑（数值取自 MOD 的 rulesmd.ini）──────────────────────

    /// <summary>维修厂（GADEPT）：3×3、造价 800、耗电 25，自动修复半径内的友军地面载具。前置兵工厂。</summary>
    public static readonly BuildingDefinition ServiceDepotDef =
        new(ServiceDepot, 3, 3, 800, -25, 1200f, 16f, WarFactory);

    /// <summary>矿石精炼器（GAOREP）：3×3、造价 2500、耗电 200，矿车卸货收益 +25%。前置作战实验室。</summary>
    public static readonly BuildingDefinition OrePurifierDef =
        new(OrePurifier, 3, 3, 2500, -200, 900f, 22f, BattleLab);

    /// <summary>机器人控制中心（GAROBO）：2×2、造价 600、耗电 100，是机器人坦克的生产前置。前置兵工厂。</summary>
    public static readonly BuildingDefinition RobotControlCenterDef =
        new(RobotControlCenter, 2, 2, 600, -100, 600f, 12f, WarFactory);

    /// <summary>间谍卫星（GASPYSAT，Image=GASPST）：2×2、造价 1500、耗电 100，建成后揭开全图地形。前置作战实验室。</summary>
    public static readonly BuildingDefinition SpySatDef =
        new(SpySat, 2, 2, 1500, -100, 1000f, 20f, BattleLab);

    /// <summary>裂缝发生器（GAGAP）：1×1、造价 1000、耗电 100，掩盖半径 10 格内的友军单位。前置作战实验室。</summary>
    public static readonly BuildingDefinition GapGeneratorDef =
        new(GapGenerator, 1, 1, 1000, -100, 600f, 16f, BattleLab);

    /// <summary>超时空传送仪（GACSPH）：4×3、造价 2500、耗电 200，目前作为科技建筑接入。前置作战实验室。</summary>
    public static readonly BuildingDefinition ChronosphereDef =
        new(Chronosphere, 4, 3, 2500, -200, 750f, 24f, BattleLab);

#if NEX_BETA
    // ── 苏军建筑（数值取自 MOD 的 rulesmd.ini）────────────────────────

    /// <summary>
    /// 苏军基地主建筑（原版 NACNST）：和盟军 GACNST 一样由基地车展开而来，数值完全对齐，
    /// 只是换用苏军自己的美术，进建造栏的方式也一致（不进 <see cref="All"/>）。
    /// </summary>
    public static readonly BuildingDefinition SovietConstructionYardDef =
        new(SovietConstructionYard, 4, 4, 3000, 50, 1000f, 30f);

    public static readonly BuildingDefinition SovietPowerPlantDef =
        new(SovietPowerPlant, 3, 2, 600, 150, 750f, 12f, ConstructionYard);

    public static readonly BuildingDefinition SovietBarracksDef =
        new(SovietBarracks, 2, 2, 500, -10, 500f, 8f, SovietPowerPlant);

    public static readonly BuildingDefinition SovietRefineryDef =
        new(SovietRefinery, 4, 3, 2000, -50, 1000f, 20f, SovietPowerPlant);

    public static readonly BuildingDefinition SovietWarFactoryDef =
        new(SovietWarFactory, 5, 3, 2000, -25, 1000f, 20f, $"{SovietRefinery},{SovietBarracks}");

    public static readonly BuildingDefinition SovietRadarDef =
        new(SovietRadar, 2, 2, 1000, -50, 1000f, 14f, SovietRefinery);

    public static readonly BuildingDefinition SovietNavalYardDef =
        new(SovietNavalYard, 4, 4, 1000, -20, 1500f, 16f, SovietRefinery);

    public static readonly BuildingDefinition SovietServiceDepotDef =
        new(SovietServiceDepot, 4, 3, 800, -20, 1200f, 16f, SovietWarFactory);

    public static readonly BuildingDefinition SovietBattleLabDef =
        new(SovietBattleLab, 3, 3, 2000, -100, 500f, 20f, $"{SovietWarFactory},{SovietRadar}");

    public static readonly BuildingDefinition SovietNuclearReactorDef =
        new(SovietNuclearReactor, 4, 4, 1000, 2000, 1000f, 18f, SovietBattleLab);

    public static readonly BuildingDefinition SovietIndustrialPlantDef =
        new(SovietIndustrialPlant, 3, 3, 2500, -200, 1000f, 22f, $"{SovietBattleLab},{SovietRefinery}");

    public static readonly BuildingDefinition SovietWallDef =
        new(SovietWall, 1, 1, 100, 0, 300f, 6f, SovietBarracks);

    public static readonly BuildingDefinition SovietSentryGunDef =
        new(SovietSentryGun, 1, 1, 500, 0, 400f, 8f, SovietBarracks);

    public static readonly BuildingDefinition SovietFlakCannonDef =
        new(SovietFlakCannon, 1, 1, 1000, -50, 900f, 10f, SovietBarracks);

    public static readonly BuildingDefinition SovietTeslaCoilDef =
        new(SovietTeslaCoil, 1, 1, 1500, -75, 600f, 14f, SovietRadar);

    public static readonly BuildingDefinition SovietBunkerDef =
        new(SovietBunker, 2, 2, 500, 0, 600f, 8f, ConstructionYard);

    public static readonly BuildingDefinition SovietIronCurtainDef =
        new(SovietIronCurtain, 3, 3, 2500, -200, 750f, 24f, SovietBattleLab);

    public static readonly BuildingDefinition SovietMissileSiloDef =
        new(SovietMissileSilo, 3, 3, 5000, -200, 1000f, 30f, SovietBattleLab);
#endif

    /// <summary>全部可建造建筑，按侧边栏各页签里的顺序排列。</summary>
    public static readonly BuildingDefinition[] All =
    {
        RefineryDef, PowerPlantDef, BarracksDef, WarFactoryDef, AirfieldDef, BattleLabDef, WeatherControlDef,
        ServiceDepotDef, RobotControlCenterDef, SpySatDef, OrePurifierDef, ChronosphereDef,
        NavalYardDef, PillboxDef, GunTurretDef, GapGeneratorDef, ConcreteWallDef,
#if NEX_BETA
        PrismTowerDef, GrandCannonDef, PatriotDef,
        SovietPowerPlantDef, SovietBarracksDef, SovietRefineryDef, SovietWarFactoryDef,
        SovietRadarDef, SovietNavalYardDef, SovietServiceDepotDef, SovietBattleLabDef,
        SovietNuclearReactorDef, SovietIndustrialPlantDef, SovietIronCurtainDef, SovietMissileSiloDef,
        SovietSentryGunDef, SovietFlakCannonDef, SovietTeslaCoilDef, SovietBunkerDef, SovietWallDef,
#endif
    };

    /// <summary>
    /// 把建筑类型折算成生产页签使用的工厂类别。
    /// 苏军兵营/战车工厂/船坞/矿厂与盟军对应建筑共用同一套产品表，
    /// 这样玩家造哪一方的生产建筑都能正常开工。
    /// </summary>
    public static string FactoryKind(string type) => type switch
    {
        SovietBarracks => Barracks,
        SovietWarFactory => WarFactory,
        SovietNavalYard => NavalYard,
        SovietRefinery => Refinery,
        _ => type,
    };

    /// <summary>该建筑是否算作矿厂（盟军精炼厂或苏军矿厂），共用卸矿逻辑。</summary>
    public static bool IsRefinery(string type) => type is Refinery or SovietRefinery;

    /// <summary>是否围墙类建筑（混凝土墙）：占地一格、只能起阻挡作用。</summary>
    public static bool IsWall(string type) =>
#if NEX_BETA && !NEX_STUDIO_CATALOG
        BattleRules.For(type)?.Wall ??
#endif
        type == ConcreteWall;

    /// <summary>是否基地主建筑（盟军 GACNST 与苏军 NACNST 在逻辑上完全等价）。</summary>
    public static bool IsConstructionYard(string type) => type is ConstructionYard or SovietConstructionYard;

    public static BuildingDefinition Get(string type)
    {
        if (type == ConstructionYard)
            return ConstructionYardDef;
#if NEX_BETA
        if (type == SovietConstructionYard)
            return SovietConstructionYardDef;
#endif

        foreach (var definition in All)
            if (definition.Type == type)
                return definition;

        return RefineryDef;
    }

    /// <summary>
    /// 把 Requires 拆成一条条前置建筑。原版科技树里有的建筑要同时满足多条前置
    /// （苏军战车工厂是 PROC + NAHAND + NACNST、作战实验室是 NAWEAP + RADAR + NACNST），
    /// 因此 Requires 允许写逗号分隔的列表，空值表示没有前置。
    /// </summary>
    public static string[] RequiresList(string? requires)
    {
        if (string.IsNullOrEmpty(requires))
            return Array.Empty<string>();

        return requires.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>清单里是否登记了该建筑；基地主建筑不可直接建造，但同样算登记在案。</summary>
    public static bool Contains(string type)
    {
        if (IsConstructionYard(type))
            return true;

        foreach (var definition in All)
            if (definition.Type == type)
                return true;

        return false;
    }
}
