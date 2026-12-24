using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 敌方 AI：电脑阵营自己展开基地、按科技树补建筑、生产部队并发动进攻。
/// 全部时间步长固定，同一套布景每次跑出来的结果完全一致。
/// </summary>
internal static class EnemyAiTests
{
    public static void Run(TestRunner t)
    {
        AlliedAiExpandsAndBuilds(t);
        AiRebuildsBaseAfterYardDestroyed(t);
        AiPacksUpAndRetreats(t);
        DefaultDifficultyIsNormal(t);
        AiDifficultyChangesTempo(t);
        AiDifficultyChangesEconomy(t);
        ScenarioSpawnsEnemyMcv(t);
#if NEX_BETA
        SovietAiDevelopsTechChain(t);
        SovietAiProducesArmyAndAttacks(t);
        AlliedAiProducesTanks(t);
        SovietAiTechsIntoTesla(t);
        AlliedAiFliesAircraftOnHard(t);
        AiEngineerCapturesStructure(t);
#endif
    }

    /// <summary>只给电脑一辆基地车：它应该在半分钟内展开出主建筑，再按科技链把建筑补齐。</summary>
    private static void AlliedAiExpandsAndBuilds(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        world.Spawn("amcv", Scenario.EnemyOwner, 24.5f, 24.5f, 2f);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Allied);

        // 30 秒：基地车展开成主建筑
        Step(world, 600);

        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.ConstructionYard),
            "电脑在 30 秒内展开出基地主建筑");

        // 再给 90 秒：电厂 → 矿场 → 兵营 → 兵工厂依次建成
        Step(world, 1800);

        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.PowerPlant),
            "电脑补上了电厂");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.Refinery),
            "电脑补上了矿场");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.Barracks),
            "电脑补上了兵营");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.WarFactory),
            "电脑补上了兵工厂");

        t.Equal(GameWorld.AiStartingCredits, world.Credits, "电脑花钱不会掏空玩家的资金");
        t.Check(world.CreditsFor(Scenario.EnemyOwner) < GameWorld.AiStartingCredits,
            "电脑的发展从自己的资金池里扣钱");
    }

    /// <summary>
    /// 主建筑被拆掉后，只要战车工厂还在，电脑就要补一辆基地车重新展开基地。
    /// 盟军基地车以前只能靠布景发，现在兵工厂也能造，玩家砸了电脑主基地不等于赢了。
    /// </summary>
    private static void AiRebuildsBaseAfterYardDestroyed(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        world.Spawn("amcv", Scenario.EnemyOwner, 24.5f, 24.5f, 2f);
        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Allied);

        t.Check(ProductCatalog.Get(ProductCatalog.AlliedMcvType) is not null, "盟军基地车进了产品目录");

        // 先把基地铺满：主建筑、电厂、矿场、兵营、兵工厂
        Step(world, 2400);

        Structure? yard = null;
        foreach (var structure in world.Structures)
            if (structure.Owner == Scenario.EnemyOwner
                && structure.Type == BuildingCatalog.ConstructionYard)
                yard = structure;

        t.Check(yard is not null, "电脑先建好了主建筑");
        if (yard is null)
            return;

        world.AddCredits(Scenario.EnemyOwner, 5000);
        yard.TakeDamage(yard.MaxHp * 2f);
        world.Update(0.05f);
        t.Check(!world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.ConstructionYard),
            "主建筑被击毁");

        var sawMcv = false;
        for (var i = 0; i < 1200; i++)
        {
            world.Update(0.05f);

            foreach (var unit in world.Units)
                if (!unit.IsDead && unit.Owner == Scenario.EnemyOwner
                    && unit.Type == ProductCatalog.AlliedMcvType)
                    sawMcv = true;
        }

        t.Check(sawMcv, "电脑补造了一辆基地车");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.ConstructionYard),
            "电脑把基地重新展开了");
    }

    /// <summary>
    /// 基地被打成光杆主建筑、敌人又已经压上来时，电脑要把主建筑打包成基地车撤走，
    /// 再在远处重新展开，而不是留在原地被拆完出局。
    /// </summary>
    private static void AiPacksUpAndRetreats(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        var yardDefinition = BuildingCatalog.ConstructionYardDef;
        var yard = world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.EnemyOwner,
            10, 10, yardDefinition.Width, yardDefinition.Height, 0);
        t.Check(yard is not null, "放下敌方主建筑");
        if (yard is null)
            return;

        // 玩家的一辆坦克压到基地边上：既在主建筑射程里，也落在威胁半径内
        world.Spawn("gtnk", Scenario.PlayerOwner, 16.5f, 12.5f, 1.5f);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Allied);

        // 把主建筑打到半血以下，触发打包撤离
        yard.TakeDamage(yard.MaxHp * 0.6f);

        // 打包动画 1.45 秒，给 4 秒足够走完；建筑被拆掉的话不会产出基地车
        var sawMcv = false;
        for (var i = 0; i < 80; i++)
        {
            world.Update(0.05f);

            foreach (var unit in world.Units)
                if (!unit.IsDead && unit.Owner == Scenario.EnemyOwner
                    && unit.Type == ProductCatalog.AlliedMcvType)
                    sawMcv = true;
        }

        t.Check(sawMcv, "电脑把被打残的主建筑打包成基地车");

        // 再给一分钟：基地车要开到远处重新展开成主建筑
        var redeployed = false;
        for (var i = 0; i < 1200 && !redeployed; i++)
        {
            world.Update(0.05f);
            redeployed = world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.ConstructionYard);
        }

        t.Check(redeployed, "电脑在远处重新展开基地");
    }

    /// <summary>不传难度时按普通处理，避免旧调用点行为变化。</summary>
    private static void DefaultDifficultyIsNormal(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var ai = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Soviet);
        t.Equal(AiDifficulty.Normal, ai.Difficulty, "默认难度是普通");
    }

    /// <summary>难度只调节奏：困难比普通更早出手，简单比普通更晚。</summary>
    private static void AiDifficultyChangesTempo(TestRunner t)
    {
#if NEX_BETA
        var hard = FirstAttackTick(AiDifficulty.Hard);
        var normal = FirstAttackTick(AiDifficulty.Normal);
        var easy = FirstAttackTick(AiDifficulty.Easy);

        t.Check(hard < normal, "困难难度比普通更早发动进攻");
        t.Check(normal < easy, "简单难度比普通更晚发动进攻");
#else
        _ = t;
#endif
    }

#if NEX_BETA
    /// <summary>跑一局无干扰的苏军电脑，返回它第一次把部队派出去的帧号。</summary>
    private static int FirstAttackTick(AiDifficulty difficulty)
    {
        var world = new GameWorld(64, 64);
        world.Spawn("smcv", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);

        // 玩家那一侧只放一座远处的建筑当目标：电脑不靠待机索敌也能拿到目标
        var yard = BuildingCatalog.ConstructionYardDef;
        world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner,
            50, 50, yard.Width, yard.Height, 0);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Soviet, difficulty);

        for (var i = 0; i < 5000; i++)
        {
            world.Update(0.05f);

            var engaged = 0;
            foreach (var unit in world.Units)
                if (!unit.IsDead && unit.Owner == Scenario.EnemyOwner
                    && unit.AttackDamage > 0f && unit.Target is not null)
                    engaged++;

            if (engaged >= 2)
                return i;
        }

        return int.MaxValue;
    }
#endif

    /// <summary>
    /// 难度也影响经济：同样一车矿，困难电脑收得比普通多、简单收得比普通少，
    /// 但玩家自己的卸矿收益永远是标准价，不会被电脑难度连累。
    /// </summary>
    private static void AiDifficultyChangesEconomy(TestRunner t)
    {
        var easy = OreIncome(AiDifficulty.Easy);
        var normal = OreIncome(AiDifficulty.Normal);
        var hard = OreIncome(AiDifficulty.Hard);

        t.Check(easy < normal, "简单难度下电脑的采矿收益更低");
        t.Check(normal < hard, "困难难度下电脑的采矿收益更高");
        t.Equal(GameWorld.CreditsPerOre, normal, "普通难度按标准矿价结算");

        t.Equal(GameWorld.CreditsPerOre, PlayerOreIncome(AiDifficulty.Hard),
            "困难难度不改动玩家自己的采矿收益");
    }

    /// <summary>让电脑以某个难度接管一个空世界，返回它每卸一份矿的收益。</summary>
    private static int OreIncome(AiDifficulty difficulty)
    {
        var world = new GameWorld(16, 16);
        _ = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Allied, difficulty);
        return world.OreValuePerUnit(Scenario.EnemyOwner);
    }

    /// <summary>同上，但取的是玩家归属的收益，用来确认难度只作用在电脑身上。</summary>
    private static int PlayerOreIncome(AiDifficulty difficulty)
    {
        var world = new GameWorld(16, 16);
        _ = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Allied, difficulty);
        return world.OreValuePerUnit(Scenario.PlayerOwner);
    }

    /// <summary>布景里要给敌方留一辆基地车，电脑才有东西可展开。</summary>
    private static void ScenarioSpawnsEnemyMcv(TestRunner t)
    {
        var alliedPlayerWorld = new GameWorld(64, 64);
        Scenario.Build(alliedPlayerWorld);

        t.Check(alliedPlayerWorld.Units.Any(u => u.Owner == Scenario.EnemyOwner && u.Type == "smcv"),
            "盟军玩家局的敌方有一辆苏军基地车");

#if NEX_BETA
        var sovietPlayerWorld = new GameWorld(64, 64);
        Scenario.Build(sovietPlayerWorld, Faction.Soviet);

        t.Check(sovietPlayerWorld.Units.Any(u => u.Owner == Scenario.EnemyOwner && u.Type == "amcv"),
            "苏军玩家局的敌方有一辆盟军基地车");
#endif
    }

#if NEX_BETA
    /// <summary>电脑是苏军时，应该铺出一条完整的苏军科技链。</summary>
    private static void SovietAiDevelopsTechChain(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        world.Spawn("smcv", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Soviet);

        Step(world, 2600);

        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.ConstructionYard),
            "苏军电脑展开出基地主建筑");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.SovietPowerPlant),
            "苏军电脑建起磁能反应堆");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.SovietRefinery),
            "苏军电脑建起矿场");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.SovietBarracks),
            "苏军电脑建起兵营");
        t.Check(world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.SovietWarFactory),
            "苏军电脑建起战车工厂");
    }

    /// <summary>拉到三分钟：电脑要造出矿车与坦克，并把攒起来的部队派出去进攻。</summary>
    private static void SovietAiProducesArmyAndAttacks(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        world.Spawn("smcv", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);

        // 玩家那一侧只放一座孤零零的主建筑当进攻目标：场上没有玩家部队，
        // 电脑的部队只能靠 AI 自己下令出击，不会靠待机索敌蒙混过关
        var yard = BuildingCatalog.ConstructionYardDef;
        world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner,
            50, 50, yard.Width, yard.Height, 0);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Soviet);

        var sawHarvester = false;
        var sawTank = false;
        var sawAttackOrder = false;

        for (var i = 0; i < 3600; i++)
        {
            world.Update(0.05f);

            var engaged = 0;
            foreach (var unit in world.Units)
            {
                if (unit.IsDead || unit.Owner != Scenario.EnemyOwner)
                    continue;

                if (unit.Type == ProductCatalog.HarvesterType)
                    sawHarvester = true;

                if (unit.Type == ProductCatalog.RhinoType || unit.Type == ProductCatalog.ApocalypseType)
                    sawTank = true;

                if (unit.AttackDamage > 0f && unit.Target is not null)
                    engaged++;
            }

            if (engaged >= 3)
                sawAttackOrder = true;
        }

        t.Check(sawHarvester, "电脑造出了矿车");
        t.Check(sawTank, "电脑造出了坦克");
        t.Check(sawAttackOrder, "电脑把部队编成一股发动了进攻");
    }

    /// <summary>
    /// 困难电脑会派工程师去占领玩家的建筑：工程师走到楼边之后建筑改旗易帜，
    /// 不再只是靠坦克硬拆。
    /// </summary>
    private static void AiEngineerCapturesStructure(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        world.Spawn("smcv", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);

        var yardDefinition = BuildingCatalog.ConstructionYardDef;
        var playerYard = world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner,
            30, 30, yardDefinition.Width, yardDefinition.Height, 0);
        t.Check(playerYard is not null, "放下玩家的主建筑");
        if (playerYard is null)
            return;

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Soviet, AiDifficulty.Hard);
        world.AddCredits(Scenario.EnemyOwner, 6000);

        var sawEngineer = false;
        var captured = false;

        // 240 秒：铺基地、造工程师、再走半个地图去摸楼
        for (var i = 0; i < 4800 && !captured; i++)
        {
            world.Update(0.05f);

            foreach (var unit in world.Units)
                if (!unit.IsDead && unit.Owner == Scenario.EnemyOwner
                    && unit.Type == ProductCatalog.EngineerType)
                    sawEngineer = true;

            captured = !playerYard.IsDead && playerYard.Owner == Scenario.EnemyOwner;
        }

        t.Check(sawEngineer, "困难电脑造出了工程师");
        t.Check(captured, "工程师把玩家的主建筑占了");
    }

    /// <summary>
    /// 困难电脑要造空军：机场建成后出入侵者，而不是把机场晾在那里。
    /// </summary>
    private static void AlliedAiFliesAircraftOnHard(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        world.Spawn("amcv", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);

        var yardDefinition = BuildingCatalog.ConstructionYardDef;
        world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner,
            52, 52, yardDefinition.Width, yardDefinition.Height, 0);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Allied, AiDifficulty.Hard);

        // 给一笔启动资金：测试关心的是空军路线，不必先看它慢慢攒矿
        world.AddCredits(Scenario.EnemyOwner, 8000);

        var sawAirfield = false;
        var sawAircraft = false;

        for (var i = 0; i < 6000 && !(sawAirfield && sawAircraft); i++)
        {
            world.Update(0.05f);

            sawAirfield |= world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.Airfield);

            foreach (var unit in world.Units)
                if (!unit.IsDead && unit.Owner == Scenario.EnemyOwner
                    && unit.Type == ProductCatalog.IntruderType)
                    sawAircraft = true;
        }

        t.Check(sawAirfield, "困难电脑建起了机场");
        t.Check(sawAircraft, "困难电脑出入侵者战机");
    }

    /// <summary>
    /// 困难电脑要攀科技：雷达建成后兵营混编磁暴步兵、防御换成磁暴线圈，
    /// 不再只会堆动员兵和哨戒炮。
    /// </summary>
    private static void SovietAiTechsIntoTesla(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        world.Spawn("smcv", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);

        var yardDefinition = BuildingCatalog.ConstructionYardDef;
        world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner,
            52, 52, yardDefinition.Width, yardDefinition.Height, 0);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Soviet, AiDifficulty.Hard);

        // 给一笔启动资金：测试关心的是科技路线，不必先看它慢慢攒矿
        world.AddCredits(Scenario.EnemyOwner, 6000);

        var sawRadar = false;
        var sawAdvanced = false;

        // 5 分钟：四个基础建筑立起来之后再攒钱把雷达与作战实验室点出来
        for (var i = 0; i < 6000; i++)
        {
            world.Update(0.05f);

            sawRadar |= world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.SovietRadar);

            if (sawAdvanced)
                continue;

            if (world.HasCompletedStructure(Scenario.EnemyOwner, BuildingCatalog.SovietTeslaCoil))
                sawAdvanced = true;

            foreach (var unit in world.Units)
                if (!unit.IsDead && unit.Owner == Scenario.EnemyOwner
                    && unit.Type == ProductCatalog.TeslaTrooperType)
                    sawAdvanced = true;
        }

        t.Check(sawRadar, "困难电脑攀到了雷达");
        t.Check(sawAdvanced, "困难电脑用上了磁暴科技");
    }

    /// <summary>
    /// 盟军电脑的战车工厂不能再只造矿车：矿车补齐后要出灰熊，
    /// 苏军玩家局的敌方才有坦克压上来，而不是永远只有步兵。
    /// </summary>
    private static void AlliedAiProducesTanks(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        world.Spawn("amcv", Scenario.EnemyOwner, 12.5f, 12.5f, 2f);

        // 玩家那一侧只放一座远处的建筑，电脑有目标但没人干扰它发展
        var yard = BuildingCatalog.ConstructionYardDef;
        world.PlaceStructure(BuildingCatalog.ConstructionYard, Scenario.PlayerOwner,
            50, 50, yard.Width, yard.Height, 0);

        world.EnemyAi = new SkirmishAi(world, Scenario.EnemyOwner, Faction.Allied);

        var sawHarvester = false;
        var sawTank = false;

        // 200 秒：铺基地、补两辆矿车，再攒出几辆灰熊
        for (var i = 0; i < 4000; i++)
        {
            world.Update(0.05f);

            foreach (var unit in world.Units)
            {
                if (unit.IsDead || unit.Owner != Scenario.EnemyOwner)
                    continue;

                if (unit.Type == ProductCatalog.HarvesterType)
                    sawHarvester = true;

                if (unit.Type == ProductCatalog.GrizzlyType || unit.Type == ProductCatalog.IfvType)
                    sawTank = true;
            }
        }

        t.Check(sawHarvester, "盟军电脑造出了矿车");
        t.Check(sawTank, "盟军电脑造出了灰熊坦克");
    }
#endif

    private static void Step(GameWorld world, int frames)
    {
        for (var i = 0; i < frames; i++)
            world.Update(0.05f);
    }
}
