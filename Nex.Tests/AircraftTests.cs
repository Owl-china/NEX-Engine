using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 盟军战机：数值取自原版 rulesmd.ini，由空军指挥部生产，
/// 空中直飞、无视地面阻挡，弹药打光后返航装填。
/// </summary>
internal static class AircraftTests
{
    public static void Run(TestRunner t)
    {
        RuleFlagsAircraft(t);
        AirfieldProducesAircraft(t);
        SpawnCopiesAircraftFlag(t);
        AircraftParksUntilSelected(t);
        AirfieldHasFourPads(t);
        AircraftTurnsWithRadius(t);
        AircraftDoesNotCircleForever(t);
        AircraftAlwaysFliesNoseFirst(t);
        AircraftFliesOverWater(t);
        AircraftIgnoresGroundTraffic(t);
        AircraftOrbitsThenReturns(t);
        AircraftLoiterStaysStable(t);
        AircraftLoitersOnConcentricRings(t);
        AircraftBanksInTurn(t);
        AircraftPitchesOnTakeOffAndLanding(t);
        AircraftCrashesInTheAir(t);
        CrashModesCoverAllVariants(t);
#if NEX_BETA
        DeathTypeTests.Run(t);
#endif
        AircraftAltitudeTiersLimitAntiAir(t);
        AircraftRearmsAtAirfield(t);
        AircraftReturnsWhenOrderedHome(t);
        AircraftLandsOnCarrier(t);
        CarrierArrivesDuringLoiter(t);
        AircraftStrafesInsteadOfHovering(t);
        AircraftGroundBombAndAirMissilePools(t);
        KeepsLoiteringUntilAllAmmoSpent(t);
        ManualMoveOverridesAutoReturn(t);
        AircraftRefillsEmptyWeaponPoolOnly(t);
        CarrierVariantRequiresCarrier(t);
        CarrierBuildsOwnAircraft(t);
        AirfieldRearmsFasterThanCarrier(t);
        AircraftDoesNotRearmAirborne(t);
        AircraftAutoEngagesEnemyAircraft(t);
        AircraftCapacityCountsCarrierDeck(t);
        AircraftBerthsAreSeparated(t);
        AircraftReroutesWhenHomeIsFull(t);
        AircraftStaysAirborneWhenDeckIsFull(t);
        AircraftOrderingReservesBerths(t);
        AircraftCommandWhileLandingReleasesPad(t);
        AircraftStalePadDoesNotBlockLanding(t);
        AircraftStaysParkedWhenHomeIsFull(t);
        HelicopterHoversAtDestination(t);
        HelicopterManualLandingAndRotor(t);
        DestroyerCarriesDockedOsprey(t);
        DestroyerIsNotCarrier(t);
        OrdinaryWeaponsIgnoreSubmarines(t);
#if NEX_BETA
        SubmarineDepthAndTargeting(t);
#endif
        OspreyLaunchesAtSubmarines(t);
        OspreyOverfliesTargetBeforeReturning(t);
        OspreyReturnsToItsDestroyer(t);
        ForcedAttackLaunchesOspreyAtEnemySub(t);
        OspreyFriendlySubmarineBehavior(t);
        DestroyerMustFaceTargetToFire(t);
    }

    private static void RuleFlagsAircraft(TestRunner t)
    {
        var orca = UnitRules.Get(ProductCatalog.IntruderType);
        t.Check(orca is not null && orca.Aircraft, "入侵者战机的规则标记为飞机");
        t.Check(orca is not null && !orca.Hover, "入侵者战机不是悬浮单位");
        t.Check(orca is not null && orca.Ammo == 1, "入侵者战机携带 1 发弹药");
        t.Equal(150f, orca?.MaxHp ?? 0f, "入侵者战机 150 耐久");

        var beag = UnitRules.Get(ProductCatalog.BlackEagleType);
        t.Check(beag is not null && beag.Aircraft, "黑鹰战机的规则标记为飞机");
        t.Check(beag is not null && beag.Ammo == 1, "黑鹰战机携带 1 发弹药");
        t.Equal(200f, beag?.MaxHp ?? 0f, "黑鹰战机 200 耐久");
        t.EqualFloat(200f, beag?.Damage ?? 0f, "黑鹰战机 Maverick2 单发伤害 200");

        var shad = UnitRules.Get(ProductCatalog.NightHawkType);
        t.Check(shad is not null && shad.Aircraft, "夜莺直升机的规则标记为飞机");
        t.Check(shad is not null && shad.Helicopter, "夜莺直升机使用悬停逻辑");
        t.Equal(175f, shad?.MaxHp ?? 0f, "夜莺直升机 175 耐久");
        t.Equal("BlackHawkCannon", shad?.PrimaryWeapon, "夜莺直升机主武器是 BlackHawkCannon");
        t.Check(shad is not null && shad.AirAmmo == 0, "夜莺直升机只有对地机炮");
    }

    private static void AirfieldProducesAircraft(TestRunner t)
    {
        var products = ProductCatalog.ForFactory(BuildingCatalog.Airfield);
#if NEX_BETA
        t.Equal(10, products.Length, "空军指挥部登记 4 种常规机型 + 2 种舰载型 + 4 种苏军机型");
        t.Check(products.Contains(ProductCatalog.Raptor) && !ProductCatalog.Raptor.CarrierDeck, "F-22 使用陆基机位");
#else
        t.Equal(5, products.Length, "空军指挥部能生产 3 种常规机型 + 2 种舰载型");
#endif
        t.Equal(ProductCatalog.IntruderType, products[0].UnitType, "第一种是入侵者战机");
        t.Equal(ProductCatalog.BlackEagleType, products[1].UnitType, "第二种是黑鹰战机");
        t.Equal(ProductCatalog.NightHawkType, products[2].UnitType, "第三种是夜莺直升机");
        t.Equal(1200, products[0].Cost, "入侵者战机造价 1200");
        t.Equal(1200, products[1].Cost, "黑鹰战机造价 1200");
        t.Equal(1000, products[2].Cost, "夜莺直升机造价 1000");
        t.Equal(1600, products[3].Cost, "舰载型入侵者更贵，造价 1600");
        t.Check(products[3].CarrierDeck, "第四种是舰载型，出厂要落到甲板");

        var world = new GameWorld(24, 24);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        t.Check(world.EnqueueProduction(airfield, ProductCatalog.IntruderType), "空军指挥部可以下单入侵者战机");
    }

    private static void SpawnCopiesAircraftFlag(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 4.5f, 4.5f, 2f);
        var tank = world.Spawn(ProductCatalog.GrizzlyType, Scenario.PlayerOwner, 8.5f, 4.5f, 2f);

        t.Check(orca.IsAircraft, "入侵者战机生成后带飞机标记");
        t.Check(!orca.IsAirborne, "刚出厂的战机还停在地面");
        t.Check(!tank.IsAircraft, "普通坦克不是飞机");

        orca.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(orca.Altitude > 2.5f, "起飞后高度升到巡航高度");
        t.Check(orca.IsAirborne, "升空后标记为在空中");
    }

    /// <summary>刚出厂的战机停在机场上，不会自己飞起来；被选中后才升空。</summary>
    private static void AircraftParksUntilSelected(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 6, 1);
        t.Check(world.EnqueueProduction(airfield, ProductCatalog.IntruderType), "空军指挥部可以下单入侵者战机");

        // 12 秒生产时间再加出厂找位
        for (var i = 0; i < 320; i++)
            world.Update(0.05f);

        Unit? orca = null;
        foreach (var unit in world.Units)
            if (unit.Type == ProductCatalog.IntruderType)
                orca = unit;

        t.Check(orca is not null, "空军指挥部造出了入侵者战机");
        if (orca is null)
            return;

        t.Check(!orca.IsAirborne, "出厂后停在机场上，没有自动起飞");
        t.EqualFloat(0f, orca.Altitude, "停靠时高度为 0");
        t.Check(IsOnPad(orca, airfield), "战机停在四个停机位之一");
        t.Equal(0, orca.Facing, "出厂停靠时机头朝向统一");

        // 仅选中不会起飞，必须再下达移动指令
        world.Select(orca);
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);
        t.Check(!orca.IsAirborne, "只选中、不下指令时不会起飞");

        world.OrderMove(orca, 14.5f, 14.5f);
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(orca.Altitude > 2.5f, "选中并下达移动指令后起飞");
    }

    /// <summary>空军指挥部有四个停机位，最多停四架；第五架保持就绪，等机位空出来再出厂。</summary>
    private static void AirfieldHasFourPads(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 6, 1);

        var pads = AirfieldPads(airfield);
        t.Equal(4, pads.Length, "机场有四个停机位");

        // 连续下单四架，让生产队列真的把四个机位依次填满
        for (var i = 0; i < pads.Length; i++)
            t.Check(world.EnqueueProduction(airfield, ProductCatalog.IntruderType), "可以下单战机");

        for (var i = 0; i < 1150; i++)
            world.Update(0.05f);

        t.Equal(4, CountPlanes(world, airfield), "机场造满四架战机");
        t.Check(PadsOccupiedOnce(world, airfield), "四个方框每个停一架，互不共用");

        // 四个机位全被占了：机场没有空停机位，不再接单，第五架不会再排队干等
        t.Check(!world.EnqueueProduction(airfield, ProductCatalog.IntruderType), "机位不够时不允许再下单");
        t.Check(!world.HasFreeAircraftBerth(Scenario.PlayerOwner), "机场四个机位全满时没有可用机位");

        // 打掉一架腾出机位，才能继续造，新飞机停进空出来的方框
        foreach (var unit in world.Units)
        {
            if (!unit.IsDead && unit.HomeAirfieldId == airfield.Id)
            {
                unit.TakeDamage(99999f);
                break;
            }
        }

        t.Check(world.EnqueueProduction(airfield, ProductCatalog.IntruderType), "有机位空出后可以下单");

        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        t.Equal(4, CountPlanes(world, airfield), "新飞机补上空出来的机位");
        t.Equal(0, world.ProductionQueueCount(airfield), "队列清空");
        t.Check(PadsOccupiedOnce(world, airfield), "新飞机停进空出来的方框");
    }

    /// <summary>四个机位是否恰好各停一架飞机。</summary>
    private static bool PadsOccupiedOnce(GameWorld world, Structure airfield)
    {
        var pads = AirfieldPads(airfield);
        var occupied = new bool[pads.Length];

        foreach (var unit in world.Units)
        {
            if (unit.IsDead || unit.HomeAirfieldId != airfield.Id)
                continue;

            var matched = false;
            for (var i = 0; i < pads.Length; i++)
            {
                if (MathF.Abs(unit.X - pads[i].X) > 0.1f
                    || MathF.Abs(unit.Y - pads[i].Y) > 0.1f)
                    continue;

                if (occupied[i])
                    return false;

                occupied[i] = true;
                matched = true;
                break;
            }

            if (!matched)
                return false;
        }

        foreach (var used in occupied)
            if (!used)
                return false;

        return true;
    }

    private static (float X, float Y)[] AirfieldPads(Structure airfield) => new[]
    {
        ((float)(airfield.X + airfield.Width - 2), (float)airfield.Y),
        ((float)(airfield.X + airfield.Width - 1), (float)airfield.Y),
        ((float)(airfield.X + airfield.Width - 2), (float)(airfield.Y + 1)),
        ((float)(airfield.X + airfield.Width - 1), (float)(airfield.Y + 1)),
    };

    /// <summary>
    /// 机场机位与航母甲板分开计算：机场停满四架后陆基型不再接单，不会借航母甲板；
    /// 航母甲板只给舰载型用，三个机位排满后舰载型同样不再接单。
    /// </summary>
    private static void AircraftCapacityCountsCarrierDeck(TestRunner t)
    {
        var world = new GameWorld(30, 30);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 6, 1);
        var carrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 20.5f, 20.5f, 2f);

        for (var i = 0; i < 4; i++)
            t.Check(world.SpawnParkedAircraft(ProductCatalog.IntruderType, airfield) is not null, "机场停一架");

        // 机场满员：陆基型不再接单，航母甲板空着也不会被拿来顶替
        t.Check(!world.EnqueueProduction(airfield, ProductCatalog.IntruderType),
            "机场停满后陆基型不再接单");
        t.Equal(0, CountCarrierPlanes(world, carrier), "陆基型不会停到航母甲板上");

        // 舰载型走航母自己的生产线，三个甲板位依次下单
        for (var i = 0; i < 3; i++)
            t.Check(world.EnqueueProduction(carrier, ProductCatalog.CarrierIntruderType),
                $"航母甲板第 {i + 1} 个机位可以下单");

        t.Check(!world.EnqueueProduction(carrier, ProductCatalog.CarrierBlackEagleType),
            "甲板三个机位排满后舰载型不再接单");

        for (var i = 0; i < 1000; i++)
            world.Update(0.05f);

        t.Equal(3, CountCarrierPlanes(world, carrier), "航母甲板最多三架舰载机");
    }

    /// <summary>
    /// 母港机位满了（或被打掉）时，返航的飞机自动改去还有空位的机场/航母，
    /// 不会在原母港上空一直盘旋干等。
    /// </summary>
    private static void AircraftReroutesWhenHomeIsFull(TestRunner t)
    {
        var world = new GameWorld(56, 32);
        var full = Place(world, BuildingCatalog.Airfield, 2, 2);
        Place(world, BuildingCatalog.PowerPlant, 9, 2);
        var open = Place(world, BuildingCatalog.Airfield, 42, 2);

        for (var i = 0; i < 4; i++)
            t.Check(world.SpawnParkedAircraft(ProductCatalog.IntruderType, full) is not null, "近的机场停满四架");

        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 24.5f, 20.5f, 3f);
        plane.SetHomeAirfield(full.Id);
        plane.TakeOff();

        for (var i = 0; i < 30; i++)
            world.Update(0.05f);

        world.OrderAircraftReturn(new[] { plane }, full);

        for (var i = 0; i < 800; i++)
            world.Update(0.05f);

        t.Check(plane.HomeAirfieldId == open.Id, "返航时改停到还有空位的机场");
        t.Check(plane.ParkedPadIndex >= 0 && !plane.IsAirborne, "最终落在新机场的停机位");
    }

    /// <summary>
    /// 航母甲板停满时，返航的飞机不会被压到甲板高度贴着海面飞：
    /// 它保持巡航高度改道去找别的空机位，找到后正常降落。
    /// </summary>
    private static void AircraftStaysAirborneWhenDeckIsFull(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        world.FillTerrain(4, 4, 40, 40, TerrainType.Water);

        var carrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 24.5f, 24.5f, 2f);
        for (var pad = 0; pad < 3; pad++)
        {
            var parked = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, carrier.X, carrier.Y, 3f);
            parked.SetHomeCarrier(carrier.Id);
            parked.SetParkedPad(pad);
        }

        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 38.5f, 24.5f, 4f);
        plane.SetHomeCarrier(carrier.Id);
        plane.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        world.OrderAircraftReturn(new[] { plane }, carrier);
        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        t.Check(plane.IsAirborne, "甲板满员时飞机留在空中");
        t.Check(plane.Altitude > 2f, "没有贴着甲板/海面低空飞");
        t.Check(plane.ParkedPadIndex < 0, "没有强占别人已经停好的机位");
        t.Check(plane.HomeCarrierId == carrier.Id, "没有空机位时不会乱换母港到处找");

        // 再放一艘空航母：飞机应该改道降落到那艘船上
        var openCarrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 10.5f, 34.5f, 2f);
        for (var i = 0; i < 900; i++)
            world.Update(0.05f);

        t.Check(plane.HomeCarrierId == openCarrier.Id, "改道到有空机位的航母");
        t.Check(!plane.IsAirborne && plane.ParkedPadIndex >= 0, "最终降落在新航母的甲板上");
    }

    /// <summary>
    /// 下单时就先占住一个停机位：机场四架停满后不能再接着排飞机，
    /// 排队的飞机也算占用；有机位空出来才重新接单。
    /// </summary>
    private static void AircraftOrderingReservesBerths(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 6, 1);

        for (var i = 0; i < 3; i++)
            t.Check(world.SpawnParkedAircraft(ProductCatalog.IntruderType, airfield) is not null, "机场停一架");

        t.Equal(1, world.FreeAircraftBerths(Scenario.PlayerOwner), "四个机位停三架还剩一个");
        t.Check(world.EnqueueProduction(airfield, ProductCatalog.IntruderType), "最后一个机位还能下单");
        t.Equal(0, world.FreeAircraftBerths(Scenario.PlayerOwner), "排队的飞机也占掉一个机位");
        t.Check(!world.EnqueueProduction(airfield, ProductCatalog.IntruderType), "机位不够时不再接单");
    }

    /// <summary>
    /// 降落进近途中接到移动/攻击指令：必须中止进近并立刻把预占的机位让出来，
    /// 否则那个方框会变成“看着被占、实际没人”的幽灵空位。
    /// </summary>
    private static void AircraftCommandWhileLandingReleasesPad(TestRunner t)
    {
        var world = new GameWorld(30, 30);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 6, 1);

        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 24.5f, 24.5f, 4f);
        plane.SetHomeAirfield(airfield.Id);
        plane.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        world.OrderAircraftReturn(new[] { plane }, airfield);

        var landing = false;
        for (var i = 0; i < 400 && !landing; i++)
        {
            world.Update(0.05f);
            landing = plane.IsLanding && plane.ParkedPadIndex >= 0;
        }

        t.Check(landing, "飞机进入降落进近并预占了机位");

        // 降落途中下达移动指令：中止进近并让出机位
        world.OrderMove(plane, 26.5f, 12.5f);

        t.Check(!plane.IsLanding, "中途接到指令后不再继续进近");
        t.Equal(-1, plane.ParkedPadIndex, "预占的机位立刻让出来，不留幽灵空位");
    }

    /// <summary>
    /// 已经飞走的飞机残留的机位索引不能再算占用：
    /// 否则机场方框空着，别的飞机却被挡在外面一直找位置。
    /// </summary>
    private static void AircraftStalePadDoesNotBlockLanding(TestRunner t)
    {
        var world = new GameWorld(30, 30);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 6, 1);

        // 起飞后强行塞一个残留机位，模拟旧版本/异常中断留下的脏状态
        var airborne = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 24.5f, 24.5f, 4f);
        airborne.SetHomeAirfield(airfield.Id);
        airborne.TakeOff();
        airborne.SetParkedPad(0);

        for (var i = 0; i < 30; i++)
            world.Update(0.05f);

        t.Equal(-1, airborne.ParkedPadIndex, "飞到空中的飞机残留机位会被清掉");

        // 另一架飞机返航：0 号方框应该能正常停进去
        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 24.5f, 12.5f, 4f);
        plane.SetHomeAirfield(airfield.Id);
        plane.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        world.OrderAircraftReturn(new[] { plane }, airfield);
        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        t.Equal(0, plane.ParkedPadIndex, "残留机位不影响别的飞机停进 0 号方框");
        t.Check(IsOnPad(plane, airfield), "飞机顺利停好，没有一直找位置");
    }

    /// <summary>
    /// 飞机落进最后一个空机位后，机场正好满员：它必须留在机位上，
    /// 不能再被“就近改道”改到别的机场，更不能因此被拉回空中重新起飞。
    /// </summary>
    private static void AircraftStaysParkedWhenHomeIsFull(TestRunner t)
    {
        var world = new GameWorld(30, 30);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        Place(world, BuildingCatalog.PowerPlant, 6, 1);

        // 远处再放一座有空位的机场：旧逻辑会在落地那一帧把飞机“就近改道”到那里
        Place(world, BuildingCatalog.Airfield, 24, 24);

        for (var i = 0; i < 3; i++)
            t.Check(world.SpawnParkedAircraft(ProductCatalog.IntruderType, airfield) is not null, "机场先停三架");

        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 22.5f, 22.5f, 4f);
        plane.SetHomeAirfield(airfield.Id);
        plane.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        world.OrderAircraftReturn(new[] { plane }, airfield);
        for (var i = 0; i < 600; i++)
            world.Update(0.05f);

        t.Check(!plane.IsAirborne && plane.ParkedPadIndex >= 0, "第四架落进最后一个空机位");

        // 机场此刻已经满员：再跑一段时间，飞机必须还停在原地
        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        t.Check(plane.HomeAirfieldId == airfield.Id, "停好的飞机不会被改派到其他机场");
        t.Check(!plane.IsAirborne, "停好的飞机不会被迫重新起飞");
        t.Check(plane.ParkedPadIndex >= 0, "仍然占着自己的机位");
    }

    /// <summary>某个机场名下的飞机数量。</summary>
    /// <summary>
    /// 舰载型飞机：只有机场时不解锁；建成航母后解锁，下单后直接停到航母甲板上。
    /// </summary>
    private static void CarrierVariantRequiresCarrier(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        Place(world, BuildingCatalog.PowerPlant, 1, 1);
        var airfield = Place(world, BuildingCatalog.Airfield, 6, 1);

        t.Check(!world.IsProductUnlocked(Scenario.PlayerOwner, ProductCatalog.CarrierIntruderType),
            "只有机场时舰载型不解锁");
        t.Check(!world.EnqueueProduction(airfield, ProductCatalog.CarrierIntruderType),
            "没有航母时不能下单舰载型");
        t.Check(world.EnqueueProduction(airfield, ProductCatalog.IntruderType),
            "常规型号照常可以下单");

        for (var i = 0; i < 300; i++)
            world.Update(0.05f);

        var carrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 14.5f, 26.5f, 1f);

        t.Check(world.IsProductUnlocked(Scenario.PlayerOwner, ProductCatalog.CarrierIntruderType),
            "建了航母就解锁舰载型");
        t.Check(!world.EnqueueProduction(airfield, ProductCatalog.CarrierIntruderType),
            "机场不能造舰载型，哪怕航母甲板有空位");
        t.Check(world.EnqueueProduction(carrier, ProductCatalog.CarrierIntruderType),
            "航母有空甲板位时可以自己下单舰载型");

        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        Unit? carrierPlane = null;
        foreach (var unit in world.Units)
            if (!unit.IsDead && unit.Type == ProductCatalog.CarrierIntruderType)
                carrierPlane = unit;

        t.Check(carrierPlane is not null, "舰载型已经出厂");
        t.Check(carrierPlane?.HomeCarrierId == carrier.Id, "舰载型出厂直接停在航母甲板上");
    }

    /// <summary>
    /// 航母自身也是生产者：选中它就能造舰载型，出厂直接停回本舰甲板；
    /// 常规陆基型（入侵者 / 黑鹰）不接单。
    /// </summary>
    private static void CarrierBuildsOwnAircraft(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var carrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 12.5f, 12.5f, 1f);

        t.Check(!world.EnqueueProduction(carrier, ProductCatalog.IntruderType),
            "航母不接常规陆基型订单");
        t.Check(world.EnqueueProduction(carrier, ProductCatalog.CarrierIntruderType),
            "航母可以自己下单舰载型");
        t.Equal(1, world.ProductionQueueCount(carrier, ProductCatalog.CarrierIntruderType),
            "航母队列里记到本舰");

        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        Unit? plane = null;
        foreach (var unit in world.Units)
            if (!unit.IsDead && unit.Type == ProductCatalog.CarrierIntruderType)
                plane = unit;

        t.Check(plane is not null, "航母造出了舰载机");
        t.Check(plane?.HomeCarrierId == carrier.Id, "舰载机出厂停回本舰甲板");
    }

    /// <summary>
    /// 机场机位与航母甲板分开算：机场四个机位占满后陆基型锁死，哪怕航母甲板还有空位；
    /// 舰载型反过来只认航母甲板，两边不互相借位。
    /// </summary>
    private static void AircraftBerthsAreSeparated(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        var carrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 22.5f, 26.5f, 1f);

        // 先用四架陆基飞机占满机场的四个停机位
        for (var i = 0; i < 4; i++)
        {
            var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner,
                8.5f + i, 2.5f, 0f);
            plane.SetHomeAirfield(airfield.Id);
        }

        t.Check(!world.HasFreeAirfieldBerth(Scenario.PlayerOwner), "机场四个机位已经占满");
        t.Check(world.HasFreeCarrierBerth(Scenario.PlayerOwner), "航母甲板仍然空着");
        t.Check(!world.EnqueueProduction(airfield, ProductCatalog.IntruderType),
            "机场机位为 0 时陆基型锁死，航母有空位也不行");

        t.Check(world.EnqueueProduction(carrier, ProductCatalog.CarrierIntruderType),
            "舰载型只认航母甲板，甲板有空位就能下单");

        // 甲板也被三架舰载机占满后，舰载型同样锁死
        for (var i = 0; i < 3; i++)
        {
            var plane = world.Spawn(ProductCatalog.CarrierIntruderType, Scenario.PlayerOwner,
                20.5f + i, 24.5f, 0f);
            plane.SetHomeCarrier(carrier.Id);
        }

        t.Check(!world.HasFreeCarrierBerth(Scenario.PlayerOwner), "航母三个甲板位也已经占满");
        t.Check(!world.EnqueueProduction(carrier, ProductCatalog.CarrierBlackEagleType),
            "甲板占满后舰载型也不能再下单");
    }

    /// <summary>
    /// 装填基线 10 秒，机场按 1.25 倍速缩短为 8 秒；另外停稳后要先等 1 秒才开始补弹。
    /// 所以 0.9 秒时还没开始、8.5 秒时还没补完、9.2 秒时已经补完。
    /// </summary>
    private static void AirfieldRearmsFasterThanCarrier(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        Place(world, BuildingCatalog.Airfield, 1, 1);
        var target = Place(world, BuildingCatalog.PowerPlant, 16, 1);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 2.5f, 2f);
        orca.ConfigureAircraft(orca.FlightAltitude, 1, 0);
        orca.TakeOff();
        orca.Attack(target);

        for (var i = 0; i < 400; i++)
        {
            world.Update(0.05f);
            if (i > 20 && !orca.IsAirborne && !orca.IsLanding && orca.ParkedPadIndex >= 0)
                break;
        }

        t.Check(!orca.IsAirborne && orca.ParkedPadIndex >= 0, "打空弹药后已经停在机场上");

        // 停稳后的 0.9 秒只是等待：读条还没开始，弹药也没动
        for (var i = 0; i < 18; i++)
            world.Update(0.05f);

        t.Check(world.IsRearmSettling(orca), "停稳不到 1 秒还在等待，没开始装填");
        t.EqualFloat(0f, world.RearmProgressOf(orca, AircraftWeaponKind.Ground), "等待期间读条停在 0");
        t.Equal(0, orca.GroundAmmo, "等待期间不会补弹");

        // 1 秒等待 + 8 秒装填 = 9 秒；8.5 秒时应该还没补完
        for (var i = 0; i < 152; i++)
            world.Update(0.05f);

        t.Equal(0, orca.GroundAmmo, "8.5 秒时机场还没补完");

        for (var i = 0; i < 14; i++)
            world.Update(0.05f);

        t.Equal(1, orca.GroundAmmo, "9.2 秒内补完：10 秒基线在机场按 1.25 倍速缩短");
    }

    /// <summary>
    /// 装填只能在机场 / 航母上进行：停稳时才补，中途起飞装填立刻中断，
    /// 回到空中后不会继续把弹药补满。
    /// </summary>
    private static void AircraftDoesNotRearmAirborne(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        Place(world, BuildingCatalog.Airfield, 1, 1);
        var target = Place(world, BuildingCatalog.PowerPlant, 16, 1);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 2.5f, 2f);
        orca.ConfigureAircraft(orca.FlightAltitude, 1, 0);
        orca.TakeOff();
        orca.Attack(target);

        for (var i = 0; i < 400; i++)
        {
            world.Update(0.05f);
            if (i > 20 && !orca.IsAirborne && !orca.IsLanding && orca.ParkedPadIndex >= 0)
                break;
        }

        t.Check(!orca.IsAirborne && orca.ParkedPadIndex >= 0, "打空弹药后停稳开始装填");

        // 装填途中下令起飞：装填立刻中断
        orca.TakeOff();
        world.Update(0.05f);
        t.EqualFloat(1f, world.RearmProgressOf(orca, AircraftWeaponKind.Ground),
            "起飞后装填中断，不再有进行中的计时");

        for (var i = 0; i < 30; i++)
            world.Update(0.05f);

        t.Equal(0, orca.GroundAmmo, "空中不会自行补弹");
    }

    private static int CountPlanes(GameWorld world, Structure airfield)
    {
        var count = 0;
        foreach (var unit in world.Units)
            if (!unit.IsDead && unit.HomeAirfieldId == airfield.Id)
                count++;

        return count;
    }

    /// <summary>某艘航母甲板上的飞机数量。</summary>
    private static int CountCarrierPlanes(GameWorld world, Unit carrier)
    {
        var count = 0;
        foreach (var unit in world.Units)
            if (!unit.IsDead && unit.HomeCarrierId == carrier.Id)
                count++;

        return count;
    }

    private static bool IsOnPad(Unit unit, Structure airfield)
    {
        foreach (var pad in AirfieldPads(airfield))
            if (MathF.Abs(unit.X - pad.X) < 0.1f
                && MathF.Abs(unit.Y - pad.Y) < 0.1f)
                return true;

        return false;
    }

    /// <summary>
    /// 飞机只能沿机头方向飞：目标在正后方时不会横着平移过去，
    /// 必须先按转向速度划出一个转弯半径，再绕回目标格。
    /// </summary>
    private static void AircraftTurnsWithRadius(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 8.5f, 2f);
        orca.TakeOff();
        world.OrderMove(orca, 4.5f, 8.5f);

        // 0.4 秒内还没转过来：应该继续沿机头（东）向前，而不是直接向西横移
        for (var i = 0; i < 8; i++)
            world.Update(0.05f);

        t.Check(orca.X > 8.6f, "目标是正后方时仍先沿机头向前飞，不会横向漂移");

        // 转出转弯半径后绕回目标格
        for (var i = 0; i < 200; i++)
            world.Update(0.05f);

        var dx = orca.X - 4.5f;
        var dy = orca.Y - 8.5f;
        t.Check(orca.IsOrbiting && MathF.Sqrt(dx * dx + dy * dy) < 6f, "转出半径后绕回目标格");
    }

    /// <summary>
    /// 目标点离得很近、落在最小转弯圆里面时，飞机不能绕着目标无限打转，
    /// 应该直接转入盘旋并螺旋收敛到目标格。
    /// </summary>
    private static void AircraftDoesNotCircleForever(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 10.5f, 10.5f, 2f);
        orca.TakeOff();
        world.OrderMove(orca, 10.5f, 12.5f);

        // 2 秒足够判明它是不是在绕着目标转圈：应已进入盘旋
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(orca.IsOrbiting, "目标落在转弯圆内时直接转入盘旋，不会一直绕圈");
#if NEX_BETA
        // Keep the two-second entry deadline. At the wider cruise radius two
        // seconds is less than half an orbit. Check settling after one circuit.
        if (orca.HasDrive)
        {
            int period = (int)MathF.Ceiling(MathF.Tau * orca.OrbitRadius / orca.Speed / .05f);
            for (int i = 40; i < period; i++) world.Update(.05f);
            t.Check(orca.IsOrbiting, "首圈后仍围绕原目标盘旋");
        }
#endif
        var dx = orca.X - 10.5f;
        var dy = orca.Y - 12.5f;
        t.Check(MathF.Sqrt(dx * dx + dy * dy) < 6f, "盘旋逐圈收敛到目标格附近");
    }

    /// <summary>
    /// 飞行全程都要“机头指向哪就飞向哪”：逐帧比较位移方向与机身朝向，
    /// 不允许出现机身转了、位移方向没变的横飘/原地旋转。
    /// </summary>
    private static void AircraftAlwaysFliesNoseFirst(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 8.5f, 2f);
        orca.TakeOff();
        world.OrderMove(orca, 20.5f, 14.5f);

        var misaligned = false;
        var detail = string.Empty;
        for (var i = 0; i < 200; i++)
        {
            var previousX = orca.X;
            var previousY = orca.Y;

            world.Update(0.05f);

            var moveX = orca.X - previousX;
            var moveY = orca.Y - previousY;
            var moved = MathF.Sqrt(moveX * moveX + moveY * moveY);
            if (moved < 0.02f)
                continue;

            var moveAngle = MathF.Atan2(moveY, moveX);
            var facingAngle = orca.Facing * MathF.PI * 2f / Unit.Facings;
            var difference = MathF.Abs(MathF.IEEERemainder(moveAngle - facingAngle, MathF.PI * 2f));
            if (difference > 0.35f)
            {
                misaligned = true;
                detail = $"帧 {i} 位移方向 {moveAngle:F2} 机身朝向 {facingAngle:F2} 差值 {difference:F2} "
                    + $"移动 {moved:F2} 状态 {orca.State} 盘旋 {orca.IsOrbiting} 降落 {orca.IsLanding}";
                break;
            }
        }

        t.Check(!misaligned, "飞行中机身始终朝向实际前进方向，没有一边飞一边原地转" + detail);
    }

    /// <summary>横贯全图的水面：飞机直接飞过去，普通地面载具仍被挡住。</summary>
    private static void AircraftFliesOverWater(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        world.FillTerrain(0, 8, 16, 2, TerrainType.Water);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 4.5f, 4.5f, 2f);
        orca.TakeOff();
        world.OrderMove(orca, 4.5f, 12.5f);
        var maxY = orca.Y;
        for (var i = 0; i < 80; i++)
        {
            world.Update(0.05f);
            maxY = MathF.Max(maxY, orca.Y);
        }

        t.Check(maxY > 12f, "战机越过水面飞到对岸");
    }

    /// <summary>飞机从停在路上的坦克头顶飞过去，既不绕路也不把对方推走。</summary>
    private static void AircraftIgnoresGroundTraffic(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 4.5f, 4.5f, 2f);
        orca.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        var tank = world.Spawn(ProductCatalog.GrizzlyType, Scenario.PlayerOwner, 4.5f, 8.5f, 2f);
        world.OrderMove(orca, 4.5f, 12.5f);
        var maxY = orca.Y;
        for (var i = 0; i < 80; i++)
        {
            world.Update(0.05f);
            maxY = MathF.Max(maxY, orca.Y);
        }

        t.Check(maxY > 12f, "飞机从地面单位头顶飞过去");
        t.Check(MathF.Abs(tank.X - 4.5f) < 0.6f && MathF.Abs(tank.Y - 8.5f) < 0.6f,
            "地面单位没有被飞机推走");
    }

    /// <summary>飞到路径点后没有新指令：绕该格盘旋，一段时间后自动返航降落。</summary>
    private static void AircraftOrbitsThenReturns(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 2.5f, 2.5f, 2f);
        orca.TakeOff();
        world.OrderMove(orca, 12.5f, 12.5f);

        // 斜向约 14 格，7 格/秒大约 2 秒到达
        for (var i = 0; i < 100; i++)
            world.Update(0.05f);

        t.Check(orca.IsOrbiting, "到达路径点后围绕该格盘旋");
        var dx = orca.X - 12.5f;
        var dy = orca.Y - 12.5f;
        t.Check(MathF.Sqrt(dx * dx + dy * dy) < 6f, "盘旋时不会离开目标格");

        // 盘旋满 8 秒后自动返航、降落
        for (var i = 0; i < 280; i++)
            world.Update(0.05f);

        t.Check(!orca.IsAirborne, "盘旋一段时间后自动返航降落");

        // 落地后再给一点时间把机头调整到统一朝向
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(IsOnPad(orca, airfield), "降落后停在四个停机位之一");
        t.Equal(0, orca.Facing, "返航停靠后机头朝向与其他飞机一致");
    }

    /// <summary>进入盘旋后半径要收敛并保持稳定，不能一圈圈忽大忽小地来回摆。</summary>
    private static void AircraftLoiterStaysStable(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 8.5f, 2f);
        plane.TakeOff();
        world.OrderMove(plane, 24.5f, 20.5f);

        for (var i = 0; i < 200; i++)
            world.Update(0.05f);

        t.Check(plane.IsOrbiting, "已经进入盘旋");

        var minRadius = float.MaxValue;
        var maxRadius = 0f;
        for (var i = 0; i < 120; i++)
        {
            world.Update(0.05f);
            var dx = plane.X - 24.5f;
            var dy = plane.Y - 20.5f;
            var radius = MathF.Sqrt(dx * dx + dy * dy);
            minRadius = MathF.Min(minRadius, radius);
            maxRadius = MathF.Max(maxRadius, radius);
        }

        t.Check(maxRadius - minRadius < 0.5f, $"盘旋半径稳定（波动 {maxRadius - minRadius:F2} 格）");
    }

    /// <summary>
    /// 多架飞机绕同一个目标点盘旋时分成同心圆：序号不同，盘旋半径也就不同，
    /// 不会全部挤在同一个圆上排成一列。
    /// </summary>
    private static void AircraftLoitersOnConcentricRings(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        var first = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 14.5f, 14.5f, 2f);
        var second = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 15.5f, 16.5f, 2f);
        first.TakeOff();
        second.TakeOff();

        world.OrderMove(first, 16.5f, 16.5f);
        world.OrderMove(second, 16.5f, 16.5f);

        for (var i = 0; i < 120; i++)
            world.Update(0.05f);

        t.Check(first.IsOrbiting && second.IsOrbiting, "两架飞机都在目标点上空盘旋");

        var inner = MathF.Min(first.OrbitRadius, second.OrbitRadius);
        var outer = MathF.Max(first.OrbitRadius, second.OrbitRadius);
        t.Check(outer - inner > 0.5f, $"同一目标点的两架飞机使用不同半径（{inner:F2} / {outer:F2} 格）");
    }

    /// <summary>转弯时压坡度：机身朝转弯内侧倾斜，转向角速度越大坡度越明显。</summary>
    private static void AircraftBanksInTurn(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 8.5f, 2f);
        plane.TakeOff();

        // 机头朝东（0 度），目标在正南（+90 度）：只能左转，坡度应为正
        world.OrderMove(plane, 8.5f, 14.5f);
        for (var i = 0; i < 10; i++)
            world.Update(0.05f);

        t.Check(plane.BankAngle > 0.02f, $"左转时机身向左压坡度（{plane.BankAngle:F2} 弧度）");
    }

    /// <summary>
    /// 俯仰姿态：起飞/爬升时抬头，平飞回正，降落进近时略微压头。
    /// </summary>
    private static void AircraftPitchesOnTakeOffAndLanding(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 2.5f, 0f);
        plane.SetHomeAirfield(airfield.Id);

        plane.TakeOff();
        for (var i = 0; i < 8; i++)
            world.Update(0.05f);

        t.Check(plane.Altitude > 0.05f && plane.PitchAngle > 0.03f,
            $"起飞爬升时机头抬起（{plane.PitchAngle:F2} 弧度）");

        // 到巡航高度后俯仰回正
        for (var i = 0; i < 120; i++)
            world.Update(0.05f);

        t.Check(MathF.Abs(plane.PitchAngle) < 0.03f, $"平飞时俯仰回正（{plane.PitchAngle:F2} 弧度）");

        plane.BeginLanding(airfield.X, airfield.Y, 0);
        for (var i = 0; i < 6; i++)
            world.Update(0.05f);

        t.Check(plane.IsLanding && plane.PitchAngle < -0.02f,
            $"降落进近时机头略微下压（{plane.PitchAngle:F2} 弧度）");
    }

    /// <summary>
    /// 被击落的飞机不会立刻变成地面残骸：带着残余速度继续失控飞行，几秒后才坠地。
    /// </summary>
    private static void AircraftCrashesInTheAir(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 12.5f, 12.5f, 4f);
        plane.TakeOff();
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(plane.Altitude > 1f, $"飞机起飞后爬到巡航高度（{plane.Altitude:F1} 格）");

        var startX = plane.X;
        var startY = plane.Y;
        plane.TakeDamage(plane.MaxHp);

        t.Check(plane.IsDead, "被击落的飞机判定为死亡");
        t.Check(plane.IsCrashing, "被击落的飞机进入坠毁过程，而不是立刻变成残骸");
        t.Check(plane.Altitude > 0.5f, "刚被击落时飞机还在空中");
        t.Equal(UnitState.Dead, plane.State, "坠毁过程仍按死亡状态处理，不再参与战斗");

        var airborneFrames = 0;
        var maxTornWings = 0;
        for (var i = 0; i < 200 && plane.IsCrashing; i++)
        {
            world.Update(0.05f);
            if (plane.Altitude > 0.1f)
                airborneFrames++;
            maxTornWings = Math.Max(maxTornWings, plane.CrashTornWings);
        }

        t.Check(airborneFrames > 10, "坠机过程在空中持续了一段时间，不是一帧掉落");
        t.Check(!plane.IsCrashing, "飞机最终会坠地");
        t.Check(plane.Altitude <= 0.01f, "坠地后高度归零");
        t.Check(maxTornWings >= 1, "坠落过程中机翼会撕裂脱落");
        t.Check(plane.CrashImpactSpeed > 0.4f, "坠地时仍保留水平惯性速度，而不是垂直掉下来");

        var dx = plane.X - startX;
        var dy = plane.Y - startY;
        t.Check(MathF.Sqrt(dx * dx + dy * dy) > 1f, "坠机过程中飞机带着惯性往前飞，不会原地垂直掉落");
    }

    /// <summary>
    /// 固定翼坠机方式按编号稳定抽取且都会出现；
    /// 直升机没有机翼，固定按螺旋坠落。
    /// </summary>
    private static void CrashModesCoverAllVariants(TestRunner t)
    {
        var seen = new bool[System.Enum.GetValues<CrashKind>().Length];
        for (var id = 0; id < 90; id++)
        {
            var plane = NewFlyingAircraft(id);
            plane.TakeDamage(plane.MaxHp);
            if (!plane.IsCrashing)
                continue;

            seen[(int)plane.CrashMode] = true;
#if NEX_BETA
            float high=plane.Altitude;
            bool both=false, rebound=false;
            for (int step=0;step<200 && plane.IsCrashing;step++)
            {
                plane.Update(.025f);
                if (!plane.IsCrashing) break;
                high=MathF.Max(high,plane.Altitude);
                both |= plane.Detached(AirPart.Port) && plane.Detached(AirPart.Starboard) && plane.Fragments.Count==2;
                rebound |= plane.GroundBounces==1 && plane.Altitude>.15f;
            }
            if (plane.CrashMode==CrashKind.Skip)
                t.Check(rebound && plane.GroundBounces==2, "触地反弹两次后才结算撞击");
            if (plane.CrashMode==CrashKind.WingShear) t.Check(both, "空中双翼同时脱离");
            if (plane.CrashMode==CrashKind.TailSlide) t.Check(high>3.02f, "尾坠前先短暂爬升");
            t.Check(!plane.IsCrashing && plane.Fragments.Count==5 && plane.DetachedMask==31, "所有部件各分离一次");
            if (plane.CrashMode==CrashKind.Skid)
                t.Check(plane.SkidTrack is {Count: > 20} path && System.Numerics.Vector3.Distance(path[0],path[^1])>1f,
                    "机腹着地后保留惯性并留下连续擦痕");
            t.Check(plane.ConsumeCrashImpact() && !plane.ConsumeCrashImpact(), "撞击只结算一次");
            for (int step=0;step<120;step++) plane.Update(.05f);
            foreach (var f in plane.Fragments)
                t.Check(f.Settled && f.Position.Z==0 && float.IsFinite(f.Position.X), "碎片最终静止");
            t.Check(plane.CrashParticles.Count==0, "烟火回收");
#endif

            // 同一架飞机重新抽一次仍然是同一种：坠机方式只跟编号有关
            var repeat = NewFlyingAircraft(id);
            repeat.TakeDamage(repeat.MaxHp);
            t.Check(repeat.CrashMode == plane.CrashMode, "同一架飞机的坠机方式固定不变");
        }

#if NEX_BETA
        t.Check(seen.Length==10 && FlightCrashSystem.Codes=="ABCDFGHIJK", "固定翼仅保留十种模式");
        foreach(var invalid in new[]{"E","L","4","11","-1"})
            t.Check(!FlightCrashSystem.TryMode(invalid,out _),"不接受已移除的编号");
        foreach(var code in FlightCrashSystem.Codes)
            t.Check(FlightCrashSystem.TryMode(code.ToString(),out var kind) && FlightCrashSystem.Codes[(int)kind]==code,"有效编号可回放");
        t.Check(System.Array.TrueForAll(seen, v=>v), "十种坠机方式都会出现");
#else
        t.Check(seen[0] && seen[1] && seen[2], "滑翔、长轴滚转、原版螺旋三种坠机方式都会出现");
#endif

        var world = new GameWorld(24, 24);
        var helicopter = world.Spawn(ProductCatalog.NightHawkType, Scenario.PlayerOwner, 10.5f, 10.5f, 2f);
        helicopter.TakeOff();
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        helicopter.TakeDamage(helicopter.MaxHp);
        t.Check(helicopter.IsCrashing && helicopter.CrashMode == CrashKind.Spiral,
            "直升机没有机翼，只会螺旋坠落");
#if NEX_BETA
        for(int i=0;i<120 && helicopter.IsCrashing;i++) world.Update(.05f);
        t.Check(helicopter.HasAirframeFailure && helicopter.Fragments.Count==5 && helicopter.CrashTornWings==0,
            "旋翼机使用通用分体逻辑且不计固定翼");
        var fresh=new Unit(817,"future-aircraft",Scenario.PlayerOwner,8,8,4,200);
        fresh.ConfigureAircraft(4f,1,0);
        fresh.TakeOff();
        for(int i=0;i<40;i++) fresh.Update(.05f);
        fresh.TakeDamage(200);
        for(int i=0;i<150 && fresh.IsCrashing;i++) fresh.Update(.05f);
        t.Check(fresh.Fragments.Count==5 && fresh.ConsumeCrashImpact(), "新机型无配置也进入坠毁系统");
        var ground=world.Spawn(ProductCatalog.BattleFortressType,Scenario.PlayerOwner,9,9,2f);
        ground.TakeDamage(ground.MaxHp);
        t.Check(!ground.IsAircraft && !ground.HasAirframeFailure,"地面战斗要塞不进入飞行逻辑");
        foreach (string type in UnitRules.AircraftTypes)
        {
            var demoWorld=new GameWorld(64,64);
            var aircraft=demoWorld.Spawn(type,Scenario.PlayerOwner,32,32,4);
            aircraft.TakeOff();
            for(int j=0;j<80;j++) aircraft.Update(.05f);
            aircraft.TakeDamage(aircraft.MaxHp);
            for(int j=0;j<160 && aircraft.IsCrashing;j++) aircraft.Update(.05f);
            t.Check(aircraft.HasAirframeFailure && aircraft.DetachedMask==31 &&
                aircraft.ConsumeCrashImpact() && !aircraft.ConsumeCrashImpact(),
                $"已登记飞行器 {type} 完成一次分体和撞击");
        }
#endif
    }

    /// <summary>单独造一架已经爬到巡航高度的飞机，用来观察坠机过程。</summary>
    private static Unit NewFlyingAircraft(int id)
    {
        var plane = new Unit(id, ProductCatalog.IntruderType, Scenario.PlayerOwner, 6f, 6f, 4f, 150f);
        plane.ConfigureAircraft(3f, 1, 1);
        plane.TakeOff();
        for (var i = 0; i < 40; i++)
            plane.Update(0.05f);
        return plane;
    }

    /// <summary>
    /// 高度分档与射高：入侵者中空 4.5 格、黑鹰高空 7 格；
    /// 轻导弹射高 5 格够不着高空的黑鹰，黑鹰的重型导弹射高 8 格能覆盖全场。
    /// </summary>
    private static void AircraftAltitudeTiersLimitAntiAir(TestRunner t)
    {
        // 测试世界不加载完整的 rulesmd.ini，这里只喂进射高相关的武器段
        WeaponRules.LoadFromIni(
            "[OrcaMissile]\nBurst=1\nMaxAltitude=5\n" +
            "[BlackEagleMissile]\nBurst=1\nMaxAltitude=8\n");

        var world = new GameWorld(32, 32);
        var intruder = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 10.5f, 10.5f, 0f);
        var blackEagle = world.Spawn(ProductCatalog.BlackEagleType, Scenario.EnemyOwner, 14.5f, 10.5f, 0f);

        t.Check(MathF.Abs(intruder.FlightAltitude - 4.5f) < 0.01f,
            $"入侵者是中空机型（{intruder.FlightAltitude:F1} 格）");
        t.Check(MathF.Abs(blackEagle.FlightAltitude - 7f) < 0.01f,
            $"黑鹰是高空机型（{blackEagle.FlightAltitude:F1} 格）");

        intruder.TakeOff();
        blackEagle.TakeOff();
        for (var i = 0; i < 100; i++)
            world.Update(0.05f);

        t.Check(blackEagle.Altitude > 6f, $"黑鹰爬到高空（{blackEagle.Altitude:F1} 格）");
        t.Check(!intruder.CanReachAircraft(blackEagle), "轻导弹够不着高空的黑鹰");
        t.Check(blackEagle.CanReachAircraft(intruder), "重型导弹能打到中空的入侵者");
    }

    /// <summary>
    /// 飞机对地攻击是掠过投弹：不在目标上方悬停开火，投弹发生在飞行途中，
    /// 投完还会继续往前飞一段再拉回来。
    /// </summary>
    private static void AircraftStrafesInsteadOfHovering(TestRunner t)
    {
        var world = new GameWorld(40, 24);
        var target = Place(world, BuildingCatalog.PowerPlant, 20, 10);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 10.5f, 11.5f, 7f);
        orca.TakeOff();

        // 只带一枚对地炸弹：测的是掠袭投弹，不掺对空导弹
        orca.ConfigureAircraft(orca.FlightAltitude, 1, 0);

        var startX = orca.X;
        orca.Attack(target);

        var dropX = float.NaN;
        for (var i = 0; i < 60; i++)
        {
            world.Update(0.05f);
            if (orca.Ammo == 0 && float.IsNaN(dropX))
                dropX = orca.X;
        }

        t.Equal(0, orca.Ammo, "掠过一次就投掉唯一一枚炸弹");
        t.Check(!float.IsNaN(dropX), "投弹发生在飞行途中");
        t.Check(dropX > startX + 2f, "投弹点在飞过一段距离之后，不是原地开火");
        t.Check(orca.X > dropX + 0.5f, "投完弹继续往前飞，不会停在目标上方");
    }

    /// <summary>
    /// 飞机两套弹药分开计数：投完炸弹自动切到对空导弹，对空武器不能打地面目标；
    /// 任意一类打光就该返航补给（只补打空的那一类）。
    /// </summary>
    private static void AircraftGroundBombAndAirMissilePools(TestRunner t)
    {
        var world = new GameWorld(32, 24);
        var target = Place(world, BuildingCatalog.PowerPlant, 18, 8);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 9.5f, 7f);
        orca.TakeOff();

        t.Equal(1, orca.GroundAmmo, "入侵者带 1 枚对地炸弹");
        t.Equal(2, orca.AirAmmo, "入侵者带 2 枚对空导弹");
        t.Check(orca.WeaponKind == AircraftWeaponKind.Ground, "起飞默认挂对地武器");

        orca.Attack(target);
        for (var i = 0; i < 60; i++)
            world.Update(0.05f);

        t.Equal(0, orca.GroundAmmo, "对地炸弹已经投光");
        t.Equal(2, orca.AirAmmo, "投弹不会消耗对空导弹");
        t.Check(orca.WeaponKind == AircraftWeaponKind.Air, "对地弹打空后自动切到对空");
        t.Check(orca.NeedsRearm && !orca.AllAmmoSpent, "只打空一类只登记补给需求，不立刻返航");

        // C 键的顺序切换：对空 → 对地 → 对空，飞行中也能切
        orca.CycleWeapon();
        t.Check(orca.WeaponKind == AircraftWeaponKind.Ground, "顺序切换能切回对地武器");
        orca.CycleWeapon();
        t.Check(orca.WeaponKind == AircraftWeaponKind.Air, "再切一次回到对空武器");

        // 只剩对空弹时再点地面目标：攻击指令应被拒绝，飞机保持空闲
        orca.Attack(target);
        t.Check(orca.Target is null, "对空武器不能对地面目标发起攻击");
    }

    /// <summary>
    /// 只打空一类弹药（炸弹投完、导弹还在）：先留在原地盘旋，
    /// 超过常规的 8 秒待机时限也不走，攒够 12 秒才自动返航补给。
    /// </summary>
    private static void KeepsLoiteringUntilAllAmmoSpent(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        Place(world, BuildingCatalog.Airfield, 1, 1);
        var target = Place(world, BuildingCatalog.PowerPlant, 16, 16);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 22.5f, 22.5f, 4f);
        orca.TakeOff();
        orca.ConfigureAircraft(orca.FlightAltitude, 1, 2);
        orca.Attack(target);

        for (var i = 0; i < 60; i++)
            world.Update(0.05f);

        t.Equal(0, orca.GroundAmmo, "对地炸弹已经投光");
        t.Equal(2, orca.AirAmmo, "对空导弹还有存量");
        t.Check(orca.NeedsRearm && !orca.AllAmmoSpent, "只打空一类，尚未满足立即返航条件");

        // 等它回到盘旋状态，从这里开始计盘旋时间
        for (var i = 0; i < 200 && !orca.IsOrbiting; i++)
            world.Update(0.05f);
        t.Check(orca.IsOrbiting, "投弹后回到盘旋状态");

        for (var i = 0; i < 160; i++)   // 8 秒：超过常规待机返航时限
            world.Update(0.05f);
        t.Check(orca.IsAirborne, "只打空一类时，盘旋超过常规的 8 秒仍在空中");

        for (var i = 0; i < 400; i++)   // 再等 20 秒：12 秒一到就返航、降落
            world.Update(0.05f);
        t.Check(!orca.IsAirborne, "盘旋满 12 秒后自动返航降落");
    }

    /// <summary>
    /// 弹尽后玩家手动下达移动指令：先把玩家指定的航线飞完，抵达后再考虑返航，
    /// 不能因为 NeedsRearm 每帧都把指令改写成回机场。
    /// </summary>
    private static void ManualMoveOverridesAutoReturn(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        Place(world, BuildingCatalog.Airfield, 2, 2);
        var target = Place(world, BuildingCatalog.PowerPlant, 24, 24);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 14.5f, 14.5f, 5f);
        orca.TakeOff();
        orca.ConfigureAircraft(orca.FlightAltitude, 1, 0); // 只有对地弹：投完就是两类全空
        orca.Attack(target);

        // 先让它把唯一一枚对地炸弹投出去，进入“弹尽需要补给”的状态
        for (var i = 0; i < 60; i++)
            world.Update(0.05f);

        t.Equal(0, orca.GroundAmmo, "对地炸弹已经投光");
        t.Check(orca.NeedsRearm && orca.AllAmmoSpent, "两类弹药都打光，进入返航需求");

        // 弹尽后玩家手动指定一个远离机场的方向
        world.OrderMove(orca, 34.5f, 34.5f);
        var startX = orca.X;

        for (var i = 0; i < 60; i++)
            world.Update(0.05f);

        t.Check(orca.X > startX + 1f, "飞机听从手动移动指令，朝指定点飞而不是掉头回机场");
        t.Check(!orca.IsLanding, "手动移动期间不会直接转入降落");
    }

    /// <summary>
    /// 对空武器自动交战：飞行中待机的飞机自己锁定附近敌机，不用玩家手动点头，
    /// 锁定后挂上对空导弹并在掠过时发射。
    /// </summary>
    private static void AircraftAutoEngagesEnemyAircraft(TestRunner t)
    {
        var world = new GameWorld(32, 32);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 8.5f, 0f);
        orca.TakeOff();

        var enemy = world.Spawn(ProductCatalog.IntruderType, Scenario.EnemyOwner, 14.5f, 8.5f, 4f);
        enemy.TakeOff();
        enemy.ConfigureAircraft(enemy.FlightAltitude, 1, 0); // 敌机不还手，只看我方自动索敌

        for (var i = 0; i < 5; i++)
            world.Update(0.05f);

        t.Check(orca.Target == enemy, "巡航中的飞机自行锁定附近敌机");
        t.Check(orca.WeaponKind == AircraftWeaponKind.Air, "锁定敌机后自动挂上对空导弹");

        for (var i = 0; i < 100; i++)
            world.Update(0.05f);

        t.Check(orca.AirAmmo < 2 || enemy.IsDead, "自行交战会消耗对空导弹");
    }

    /// <summary>
    /// 只打空一类弹药不会自动返航；手动返航降落后只补打空的那一类，另一类存量保持不动。
    /// 装填由两类各自计时，所以两种弹药可以同时补。
    /// </summary>
    private static void AircraftRefillsEmptyWeaponPoolOnly(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        var target = Place(world, BuildingCatalog.PowerPlant, 16, 1);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 2.5f, 2f);
        orca.TakeOff();
        orca.ConfigureAircraft(orca.FlightAltitude, 1, 2);
        orca.Attack(target);

        for (var i = 0; i < 30; i++)
            world.Update(0.05f);

        t.Equal(0, orca.GroundAmmo, "炸弹打光");
        t.Equal(2, orca.AirAmmo, "对空导弹还有存量");
        t.Check(orca.NeedsRearm && !orca.AllAmmoSpent, "只打空一类只登记补给需求");
        t.Check(orca.IsAirborne, "对空弹还在，飞机留在空中而不是返航");

        // 飞行中手动下达返航指令：落地装填时只补打空的那一类
        world.OrderAircraftReturn(new[] { orca }, airfield);

        // 返航、降落、1 秒等待和 8 秒机场装填都要跑完
        for (var i = 0; i < 500; i++)
            world.Update(0.05f);

        t.Equal(1, orca.GroundAmmo, "打空的对地弹补满");
        t.Equal(2, orca.AirAmmo, "没打空的对空弹不会被重置");
        t.Check(!orca.NeedsRearm, "补给完成后可以再次出动");
    }

    /// <summary>打空弹药后返航，降落到空军指挥部装填，再重新起飞。</summary>
    private static void AircraftRearmsAtAirfield(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);
        var target = Place(world, BuildingCatalog.PowerPlant, 16, 1);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 8.5f, 2.5f, 2f);
        orca.TakeOff();

        // 只带一枚对地炸弹：返航装填的判定不掺对空导弹
        orca.ConfigureAircraft(orca.FlightAltitude, 1, 0);
        orca.Attack(target);

        for (var i = 0; i < 30; i++)
            world.Update(0.05f);

        t.Equal(0, orca.Ammo, "打出一发后弹药归零");
        t.Check(orca.NeedsRearm, "弹尽的战机需要返航补给");

        // 返航、降落、等 1 秒、再装填 8 秒（机场加速后的 10 秒基线）
        for (var i = 0; i < 420; i++)
            world.Update(0.05f);

        t.Equal(1, orca.Ammo, "在空军指挥部补满弹药");
        t.Check(!orca.NeedsRearm, "补给后不再需要返航");
        t.Check(!orca.IsAirborne, "补给完成后停在机场，等玩家下令才起飞");

        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(IsOnPad(orca, airfield), "补给时停靠在停机位内");
        t.Equal(0, orca.Facing, "补给停靠后机头朝向统一");

        world.Select(orca);
        world.OrderMove(orca, 16.5f, 14.5f);
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(orca.Altitude > 2.5f, "再次下令后重新起飞");
    }

    /// <summary>选中飞机后点自己的机场：立刻返航降落，不用等弹药打光。</summary>
    private static void AircraftReturnsWhenOrderedHome(TestRunner t)
    {
        var world = new GameWorld(28, 28);
        var airfield = Place(world, BuildingCatalog.Airfield, 1, 1);

        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 20.5f, 20.5f, 4f);
        orca.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(orca.IsAirborne, "下达返航指令前飞机在空中");

        world.OrderAircraftReturn(new[] { orca }, airfield);

        for (var i = 0; i < 300; i++)
            world.Update(0.05f);

        t.Check(!orca.IsAirborne, "接到返航指令后降落到机场");
        t.Check(IsOnPad(orca, airfield), "停在机场的机位内");
    }

    private static void CarrierArrivesDuringLoiter(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        world.FillTerrain(4, 4, 32, 32, TerrainType.Water);
        var planes = new Unit[2];
        for (int i = 0; i < planes.Length; i++)
        {
            var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 22.5f, 12.5f + i, 4f);
            plane.ConfigureAircraftFlight(1, 4, 1, 0);
            plane.TakeOff();
            planes[i] = plane;
        }
        for (int i = 0; i < 60; i++) world.Update(.05f);
        foreach (var plane in planes)
            t.Check(plane.IsAirborne && plane.HomeCarrierId == null, "无母港时保持空中等待");
        var carrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 20.5f, 12.5f, 2f);
        for (int i = 0; i < 400; i++) world.Update(.05f);
        foreach (var plane in planes)
            t.Check(plane.HomeCarrierId == carrier.Id && plane.ParkedPadIndex >= 0 && !plane.IsAirborne,
                "空中等待的飞机可以找到后来加入的航母");
        t.Check(planes[0].ParkedPadIndex != planes[1].ParkedPadIndex, "同批返航不重复占用甲板机位");
    }

    /// <summary>
    /// 航母当母港：飞机返航后落到甲板机位上，并且航母开动时飞机跟着一起走。
    /// </summary>
    private static void AircraftLandsOnCarrier(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        world.FillTerrain(4, 4, 32, 32, TerrainType.Water);

        var carrier = world.Spawn(ProductCatalog.CarrierType, Scenario.PlayerOwner, 20.5f, 12.5f, 2f);
        var orca = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 26.5f, 12.5f, 4f);
        orca.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(orca.IsAirborne, "返航前飞机在空中");

        world.OrderAircraftReturn(new[] { orca }, carrier);

        for (var i = 0; i < 240; i++)
            world.Update(0.05f);

        t.Check(!orca.IsAirborne, "飞机降落到航母甲板上");
        t.Check(orca.ParkedPadIndex >= 0, "飞机占用了甲板机位");

        var deckX = orca.X;
        var deckY = orca.Y;

        // 母舰开动：甲板上的飞机应该被一起带走（ROT=1 的舰体转向很慢，多等一会儿）
        world.OrderMove(carrier, 20.5f, 30.5f);
        for (var i = 0; i < 240; i++)
            world.Update(0.05f);

        t.Check(MathF.Abs(carrier.Y - 12.5f) > 1f, "航母离开了原位");
        t.Check(MathF.Abs(orca.X - deckX) + MathF.Abs(orca.Y - deckY) > 0.5f, "甲板上的飞机随航母移动");
    }

    /// <summary>
    /// 夜莺直升机不用固定翼的转弯半径：直接飞到目标点上方停住悬停，
    /// 不会像入侵者那样进入绕圈盘旋，也不会被自动返航打断。
    /// </summary>
    private static void HelicopterHoversAtDestination(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var shad = world.Spawn(ProductCatalog.NightHawkType, Scenario.PlayerOwner, 6.5f, 16.5f, 2f);
        t.Check(shad.IsAircraft && shad.IsHelicopter, "夜莺直升机配置为悬停飞机");

        shad.TakeOff();
        for (var i = 0; i < 80; i++)
            world.Update(0.05f);

        t.Check(shad.IsAirborne, "夜莺直升机升空");
        t.Check(shad.Altitude > 3f, "升空后保持巡航高度");

        world.OrderMove(shad, 18.5f, 8.5f);

        var turnedWhileMoving = false;
        var sawBank = false;
        var sawForwardPitch = false;
        for (var i = 0; i < 160; i++)
        {
            var angleBefore = shad.BodyAngle;
            var xBefore = shad.X;
            var yBefore = shad.Y;

            world.Update(0.05f);

            var moved = MathF.Abs(shad.X - xBefore) + MathF.Abs(shad.Y - yBefore) > 0.001f;
            var turned = MathF.Abs(shad.BodyAngle - angleBefore) > 0.001f;
            if (moved && turned)
                turnedWhileMoving = true;

            if (moved && MathF.Abs(shad.BankAngle) > 0.02f)
                sawBank = true;

            if (moved && shad.PitchAngle < -0.01f)
                sawForwardPitch = true;
        }

        t.Check(turnedWhileMoving, "直升机像飞机一样边前进边转弯，沿小半径圆弧切入航向");
        t.Check(sawBank, "转弯时机身有左右倾斜");
        t.Check(sawForwardPitch, "直升机前飞时机头向前倾斜");

        var dx = shad.X - 18.5f;
        var dy = shad.Y - 8.5f;
        t.Check(MathF.Sqrt(dx * dx + dy * dy) < 0.6f, "直接飞到目标点上方而不是绕圈");
        t.Check(!shad.IsOrbiting, "抵达后不进入固定翼的盘旋状态");
        t.Check(shad.Altitude > 3f, "悬停时仍停在巡航高度");

        var hoverX = shad.X;
        var hoverY = shad.Y;
        for (var i = 0; i < 80; i++)
            world.Update(0.05f);

        t.Check(MathF.Abs(shad.X - hoverX) + MathF.Abs(shad.Y - hoverY) < 0.2f,
            "悬停期间位置稳定，不会自己飞走或返回机场");
        t.Check(shad.IsAirborne, "悬停不会因为待机时间过长被强制返航");
    }

    /// <summary>
    /// 按 D 原地缓慢降落：落地时旋翼最慢，保持一秒后停转；
    /// 落地后才能装卸乘客，再按 D 会先在地面加速一秒再起飞，满高度时旋翼全速。
    /// </summary>
    private static void HelicopterManualLandingAndRotor(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var shad = world.Spawn(ProductCatalog.NightHawkType, Scenario.PlayerOwner, 6.5f, 16.5f, 2f);
        var gi = world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 18.5f, 0f);

        shad.TakeOff();
        for (var i = 0; i < 80; i++)
            world.Update(0.05f);

        t.Check(shad.IsAirborne && shad.Altitude > 3f, "夜莺先升空到巡航高度");
        t.Check(shad.RotorSpeed > 0.9f, "巡航高度时旋翼接近全速");

        world.OrderLoad(new[] { gi }, shad);
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);
        t.Check(shad.Cargo.Count == 0 && !gi.IsLoaded, "飞行中不能装载乘客");

        var headingBeforeLanding = shad.BodyAngle;
        t.Check(shad.ToggleHelicopterLanding(), "空中按 D 开始原地降落");
        for (var i = 0; i < 400 && !shad.IsManualLanded; i++)
            world.Update(0.05f);

        t.Check(shad.IsManualLanded, "直升机在野地落地");
        t.Check(shad.Altitude <= 0.01f, "落地后高度归零");
        t.Check(MathF.Abs(shad.BodyAngle - headingBeforeLanding) < 0.01f,
            "落地后保留空中的机头朝向，不会被拧到固定方向");
        t.Check(shad.RotorSpeed <= 0.3f, "触地瞬间旋翼已经降到慢速");

        for (var i = 0; i < 20; i++)
            world.Update(0.05f);
        t.Check(shad.RotorSpeed <= Unit.HelicopterRotorSlowSpeed + 0.01f,
            "落地后一秒内旋翼保持慢速");

        for (var i = 0; i < 80; i++)
            world.Update(0.05f);
        t.Check(shad.RotorSpeed < 0.03f, "保持一秒后旋翼慢慢停转");

        world.OrderLoad(new[] { gi }, shad);
        for (var i = 0; i < 120 && shad.Cargo.Count == 0; i++)
            world.Update(0.05f);
        t.Check(shad.Cargo.Count == 1 && gi.IsLoaded, "落地后允许装载乘客");

        world.OrderUnloadAll(shad);
        for (var i = 0; i < 80 && shad.Cargo.Count > 0; i++)
            world.Update(0.05f);
        t.Check(shad.Cargo.Count == 0 && !gi.IsLoaded, "落地后允许卸载乘客");

        // 再装回来，带着乘客起飞验证空中不能卸载
        world.OrderLoad(new[] { gi }, shad);
        for (var i = 0; i < 160 && shad.Cargo.Count == 0; i++)
            world.Update(0.05f);
        t.Check(shad.Cargo.Count == 1, "重新把乘客装回机舱");

        t.Check(shad.ToggleHelicopterLanding(), "落地后再按 D 开始起飞");
        for (var i = 0; i < 10; i++)
            world.Update(0.05f);
        t.Check(shad.Altitude <= 0.01f, "起飞前先停在地面加速旋翼");
        t.Check(shad.RotorSpeed > 0.02f && shad.RotorSpeed < Unit.HelicopterRotorSlowSpeed,
            "旋翼从静止逐渐加速到慢速");

        for (var i = 0; i < 100; i++)
            world.Update(0.05f);
        t.Check(shad.IsAirborne && shad.Altitude > 3f, "旋翼加速完成后正常起飞到巡航高度");
        t.Check(shad.RotorSpeed > 0.9f, "到达最大高度时旋翼全速");

        world.OrderUnloadAll(shad);
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);
        t.Check(shad.Cargo.Count == 1, "飞行中不能卸载乘客");
    }

    /// <summary>驱逐舰出厂自带一架停在背上的鱼鹰：不能选中，也不占航母/机场的机位。</summary>
    private static void DestroyerCarriesDockedOsprey(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        world.FillTerrain(2, 2, 28, 28, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 10.5f, 10.5f, 2f);

        Unit? osprey = null;
        foreach (var unit in world.Units)
            if (unit.Type == "asw" && !unit.IsDead)
                osprey = unit;

        t.Check(osprey is not null, "驱逐舰出厂自带一架鱼鹰");
        t.Check(osprey!.IsSpawned, "鱼鹰标记为母舰子机");
        t.Check(osprey.HomeCarrierId == destroyer.Id, "鱼鹰的母舰就是这艘驱逐舰");
        t.Check(osprey.ParkedPadIndex == 0, "鱼鹰停在背上的 0 号机位");
        t.Check(!osprey.IsAirborne, "出厂时鱼鹰停在甲板上");

        world.Select(osprey);
        t.Check(world.SelectedUnits.Count == 0, "玩家选不中鱼鹰");
    }

    /// <summary>驱逐舰不是航母：既不提供航母机位，也不解锁舰载型战机。</summary>
    private static void DestroyerIsNotCarrier(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        world.FillTerrain(2, 2, 28, 28, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 10.5f, 10.5f, 2f);

        t.Check(!GameWorld.IsCarrier(destroyer), "驱逐舰不按航母处理");
        t.Check(!world.HasCompletedCarrier(Scenario.PlayerOwner), "有驱逐舰也不解锁舰载型战机");
        t.Check(!world.HasFreeCarrierBerth(Scenario.PlayerOwner), "驱逐舰不提供航母甲板机位");
    }

#if NEX_BETA
    private static void SubmarineDepthAndTargeting(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        world.FillTerrain(1, 1, 38, 38, TerrainType.Water);
        var sub = world.Spawn(ProductCatalog.SubmarineType, Scenario.PlayerOwner, 9.5f, 12.5f, 2f);
        sub.SetBodyAngle(0);
        world.Select(sub);
        world.OrderMove(sub, 32.5f, 12.5f);
        void Advance(int frames)
        {
            for (int i = 0; i < frames; i++) world.Update(1f / 30);
        }
        Advance(30);
        t.Check(sub.IsSubmerged && sub.DiveDepth == 1 && sub.X > 10, "潜艇出生即能水下航行");
        var x = sub.X;
        sub.ToggleDive();
        Advance(30);
        var partial = sub.DiveDepth;
        t.Check(partial is > 0 and < 1 && sub.X > x && sub.HasPath, "上浮过程保留航线");
        sub.ToggleDive();
        t.Check(sub.DiveDepth == partial, "途中反向不跳深度");
        Advance(40);
        t.Check(sub.IsSubmerged && sub.DiveDepth == 1 && world.IsSelected(sub), "重新潜航仍选中");
        sub.ToggleDive();
        Advance(75);
        t.Check(sub.IsSubmarine && !sub.IsSubmerged && sub.DiveDepth == 0 && sub.HasPath, "半潜时仍可继续航行");

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.EnemyOwner, sub.X, 16.5f, 2f);
        var osprey = FindOsprey(world, destroyer);
        t.Check(!destroyer.ToggleDive(), "水面舰艇不可下潜");
        world.OrderAttack(new[] { destroyer }, sub);
        t.Check(destroyer.Target == sub, "普通舰炮能锁定上浮的潜艇");
        sub.ToggleDive();
        Advance(75);
        t.Check(destroyer.Target != sub && !destroyer.CanTargetUnit(sub), "潜艇没入水下后解除普通舰炮锁定");
        t.Check(osprey.CanTargetUnit(sub), "潜航后反潜武器仍能锁定");
        sub.TakeDamage(sub.MaxHp * 2);
        t.Check(!sub.ToggleDive(), "沉没后不能上浮");
    }
#endif

    /// <summary>潜航潜艇只有反潜武器锁得到：普通单位手动点名也打不到。</summary>
    private static void OrdinaryWeaponsIgnoreSubmarines(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        world.FillTerrain(2, 2, 28, 28, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 10.5f, 10.5f, 2f);
        var submarine = world.Spawn(ProductCatalog.SubmarineType, Scenario.EnemyOwner, 14.5f, 10.5f, 2f);
        t.Check(submarine.IsSubmarine, "台风潜艇带潜航标记");

        world.OrderAttack(new[] { destroyer }, submarine);
        t.Check(destroyer.Target is null, "驱逐舰主炮锁不到潜航潜艇");

        var osprey = FindOsprey(world, destroyer);
        world.OrderAttack(new[] { osprey }, submarine);
        t.Check(osprey.Target == submarine, "反潜的鱼鹰可以锁定潜艇");
    }

    /// <summary>驱逐舰视野里出现潜艇时自动放飞鱼鹰，鱼鹰自己扑向潜艇。</summary>
    private static void OspreyLaunchesAtSubmarines(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        world.FillTerrain(2, 2, 28, 28, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 10.5f, 10.5f, 2f);
        var osprey = FindOsprey(world, destroyer);
        t.Check(!osprey.IsAirborne, "没有潜艇时鱼鹰留在背上");

        var submarine = world.Spawn(ProductCatalog.SubmarineType, Scenario.EnemyOwner, 14.5f, 10.5f, 2f);
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(osprey.IsAirborne, "发现潜艇后鱼鹰起飞");
        // 距离够近时鱼鹰可能在 1 秒内就投完弹并丢掉目标，因此“正在打”或“已经打完”都算生效
        t.Check(osprey.Target == submarine || osprey.GroundAmmo < osprey.GroundAmmoMax,
            "鱼鹰自动扑向潜艇并投弹");
    }

    /// <summary>
    /// 近距离投弹也要先飞过潜艇头顶再返航：投弹点离母舰很近时，
    /// 旧逻辑会立刻进入进近掉头；脱离段约 3 格，越过目标即可掉头。
    /// </summary>
    private static void OspreyOverfliesTargetBeforeReturning(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        world.FillTerrain(2, 2, 28, 28, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 10.5f, 10.5f, 0f);
        var osprey = FindOsprey(world, destroyer);
        var submarine = world.Spawn(ProductCatalog.SubmarineType, Scenario.EnemyOwner, 13.5f, 10.5f, 0f);

        var fired = false;
        var xAtFire = 0f;
        var maxXAfterFire = 0f;
        for (var i = 0; i < 240; i++)
        {
            world.Update(0.05f);
            if (!fired && osprey.GroundAmmo < osprey.GroundAmmoMax)
            {
                fired = true;
                xAtFire = osprey.X;
            }

            if (fired)
                maxXAfterFire = MathF.Max(maxXAfterFire, osprey.X);
        }

        t.Check(fired, "近距离也会正常投弹");
        t.Check(maxXAfterFire > submarine.X + 0.2f,
            $"投弹后飞过潜艇头顶再转弯，而不是立刻返航（投弹点 {xAtFire:F1}，最远 {maxXAfterFire:F1}）");
        t.Check(maxXAfterFire < submarine.X + 0.8f,
            $"脱离段约 3 格，不会越过目标太远才掉头（最远 {maxXAfterFire:F1}）");
    }

    /// <summary>鱼鹰只回驱逐舰背上：弹药打光返航后落在母舰的机位上，不会被改派到别处。</summary>
    private static void OspreyReturnsToItsDestroyer(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        world.FillTerrain(2, 2, 36, 36, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 12.5f, 12.5f, 2f);
        var osprey = FindOsprey(world, destroyer);
        osprey.TakeOff();

        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        t.Check(!osprey.IsAirborne, "打完一轮后鱼鹰落回母舰");
        t.Check(osprey.ParkedPadIndex == 0, "落回驱逐舰背上的 0 号机位");
        t.Check(osprey.HomeCarrierId == destroyer.Id, "母舰归属始终是这艘驱逐舰");

        var dx = osprey.X - destroyer.X;
        var dy = osprey.Y - destroyer.Y;
        t.Check(MathF.Sqrt(dx * dx + dy * dy) < 3f, "降落点在驱逐舰甲板上");
    }

    /// <summary>玩家强制攻击远处的敌方潜艇：主炮打不到，驱逐舰改放鱼鹰出手。</summary>
    private static void ForcedAttackLaunchesOspreyAtEnemySub(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        world.FillTerrain(2, 2, 36, 36, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 8.5f, 20.5f, 2f);
        var osprey = FindOsprey(world, destroyer);
        var submarine = world.Spawn(ProductCatalog.SubmarineType, Scenario.EnemyOwner, 26.5f, 20.5f, 2f);
        t.Check(!osprey.IsAirborne, "目标在视野外时鱼鹰还没起飞");

        world.OrderAttack(new[] { destroyer }, submarine);

        t.Check(osprey.Target == submarine, "强制攻击潜艇后鱼鹰接手目标");
    }

    /// <summary>友方潜艇：不点名时鱼鹰不会自动去打；玩家强制攻击则允许放飞，方便测试反潜流程。</summary>
    private static void OspreyFriendlySubmarineBehavior(TestRunner t)
    {
        var world = new GameWorld(40, 40);
        world.FillTerrain(2, 2, 36, 36, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 8.5f, 20.5f, 2f);
        var osprey = FindOsprey(world, destroyer);
        var friendlySub = world.Spawn(ProductCatalog.SubmarineType, Scenario.PlayerOwner, 11.5f, 20.5f, 2f);

        for (var i = 0; i < 20; i++)
            world.Update(0.05f);
        t.Check(!osprey.IsAirborne, "不点名时鱼鹰不会自动攻击友方潜艇");

        world.OrderAttack(new[] { destroyer }, friendlySub);
        t.Check(osprey.Target == friendlySub, "强制攻击友方潜艇可以放飞鱼鹰测试");
    }

    /// <summary>驱逐舰主炮必须船头对准攻击方向才开炮：目标在侧面时先转向。</summary>
    private static void DestroyerMustFaceTargetToFire(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        world.FillTerrain(2, 2, 28, 28, TerrainType.Water);

        var destroyer = world.Spawn(ProductCatalog.DestroyerType, Scenario.PlayerOwner, 10.5f, 10.5f, 2f);
        // 船头默认朝东，目标放在正南（6 格，已在射程内）
        var target = world.Spawn("htnk", Scenario.EnemyOwner, 10.5f, 16.5f, 1.5f);

        world.OrderAttack(new[] { destroyer }, target);
        for (var i = 0; i < 4; i++)
            world.Update(0.05f);

        t.Check(destroyer.TimeSinceShot >= float.MaxValue / 2f, "船头没对准前不开炮");

        // 主炮冷却 7.3 秒 + 船体转向约 1.2 秒，等到 10 秒足够打出第一发
        for (var i = 0; i < 200; i++)
            world.Update(0.05f);

        t.Check(destroyer.TimeSinceShot < 100f, "船体转向目标后正常开炮");
    }

    private static Unit FindOsprey(GameWorld world, Unit destroyer)    {
        foreach (var unit in world.Units)
            if (!unit.IsDead && unit.Type == "asw" && unit.HomeCarrierId == destroyer.Id)
                return unit;

        throw new InvalidOperationException("驱逐舰没有带鱼鹰");
    }

    private static Structure Place(GameWorld world, string type, int x, int y)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, Scenario.PlayerOwner, x, y,
            definition.Width, definition.Height, 0, true)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }
}
