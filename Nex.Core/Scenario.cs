using System;

namespace Nex.Core;

/// <summary>
/// 阵营：决定玩家的建造栏内容、科技树链与开局阵容。
/// α 版只有盟军可用，苏军内容随 <c>NEX_BETA</c> 一起编译进来。
/// </summary>
public enum Faction
{
    /// <summary>盟军。</summary>
    Allied,

    /// <summary>苏军（β 版可选）。</summary>
    Soviet,
}

/// <summary>
/// 默认遭遇战布景：基地、矿田、湖与岩地、双方部队。
/// 只依赖世界逻辑，渲染层与无头模拟共用同一份布景，
/// 保证模拟验证的就是游戏里实际运行的规则。
/// </summary>
public static class Scenario
{
    public const int PlayerOwner = 0;
    public const int EnemyOwner = 1;

    /// <summary>在地图上布置出生点、资源与障碍；faction 是玩家阵营，敌方自动取对面。</summary>
    public static void Build(GameWorld world, Faction faction = Faction.Allied)
    {
#if !NEX_BETA
        // α 版没有苏军建造栏与苏军单位，布景统一按盟军生成
        faction = Faction.Allied;
#endif

        var sovietPlayer = faction == Faction.Soviet;
        world.PlayerFaction = faction;

        // 玩家方的载具类型：苏军玩家用犀牛/天启/防空履带车，盟军玩家沿用灰熊/要塞/IFV
        var mcvType = sovietPlayer ? "smcv" : "amcv";
        var tankType = sovietPlayer ? "htnk" : "gtnk";
        var apcType = sovietPlayer ? "htk" : "fv";
        var assaultType = sovietPlayer ? "mtnk" : "bfort";

        // 测试布景统一关闭残血脱离后撤：引擎里的撤退逻辑仍然保留，
        // 只是这些测试单位不启用，让双方血战到底。
        // 坐标一律按格心写（与移动路径的落点一致），否则单位会卡在四格的交界上。
        Unit Spawn(string type, int owner, float x, float y, float speed, float? maxHp = null)
        {
            var unit = world.Spawn(type, owner, x + 0.5f, y + 0.5f, speed, maxHp);
            unit.CanRetreat = false;
            return unit;
        }

#if NEX_BETA
        // β 调试期：场景里只留载具，方便单独调 VXL 模型；α 版本仍保留步兵
#else
        // 玩家步兵：美国大兵（gi）；敌方步兵：动员兵（cons）
        Spawn("gi", PlayerOwner, 30f, 30f, 2.4f);
        Spawn("gi", PlayerOwner, 33f, 32f, 2.4f);
        Spawn("gi", PlayerOwner, 31f, 35f, 2.4f);

        // 敌方目标：位于玩家单位射程外，需要下达攻击指令后追击
        Spawn("cons", EnemyOwner, 36f, 36f, 2.0f);
        Spawn("cons", EnemyOwner, 38f, 34f, 2.0f);
        Spawn("cons", EnemyOwner, 35f, 39f, 2.0f);
#endif

        // 玩家基地：开局只有一辆基地车（盟军 AMCV / 苏军 SMCV）。
        // 基地车按 D 原地展开后会变成基地主建筑（GACNST），补上科技树的根节点。
        // 展开要求车体周围 4×4 格全空，所以开局位置要留在一小片空地上
        Spawn(mcvType, PlayerOwner, 18f, 24f, 2.0f);

        // 矿田照常在场；β 按需求不再开局送矿车，玩家造好精炼厂后由附送/自造的矿车开工
        world.AddOreField(31, 26, 4, GameWorld.OrePerCell);
#if !NEX_BETA
        Spawn("harv", PlayerOwner, 27f, 33f, 1.6f);
#endif

        // 开局不预置任何建筑：展开主建筑后，建造栏按科技树逐级解锁
        // （先电厂，再精炼厂/兵营，最后兵工厂）

        // 敌方基地：中路一座电厂，敌军被打光后玩家部队会转而攻城，验证建筑耐久与摧毁
        var enemyPowerPlant = BuildingCatalog.PowerPlantDef;
        world.PlaceStructure(enemyPowerPlant.Type, EnemyOwner, 36, 30,
            enemyPowerPlant.Width, enemyPowerPlant.Height, 0);

        // 双方载具：盟军玩家用灰熊坦克（gtnk）与多功能步兵车（fv），
        // 苏军玩家用犀牛坦克（htnk）、天启坦克（mtnk）与防空履带车（htk）。
        // 前两辆主力坦克预置军衔，方便直接在战场上看到老兵与精英的角标和强化数值：
        // 第一辆补满老兵所需的击杀数，第二辆补满精英所需的击杀数
        var veteran = Spawn(tankType, PlayerOwner, 28f, 28f, 1.8f);
        for (var i = 0; i < Unit.VeteranKillCount; i++)
            veteran.RegisterKill();

        var elite = Spawn(tankType, PlayerOwner, 29f, 31f, 1.8f);
        for (var i = 0; i < Unit.EliteKillCount; i++)
            elite.RegisterKill();

#if NEX_BETA
        // β 版军衔扩到五级，这里再摆一辆王牌和一辆英雄，方便直接看到后两级的角标
        var ace = Spawn(tankType, PlayerOwner, 30f, 33f, 1.8f);
        for (var i = 0; i < Unit.AceKillCount; i++)
            ace.RegisterKill();

        var hero = Spawn(tankType, PlayerOwner, 31f, 35f, 1.8f);
        for (var i = 0; i < Unit.HeroKillCount; i++)
            hero.RegisterKill();
#endif

        Spawn(tankType, PlayerOwner, 26f, 27f, 1.8f);
        Spawn(tankType, PlayerOwner, 27f, 26f, 1.8f);
        Spawn(tankType, PlayerOwner, 26f, 30f, 1.8f);
        Spawn(apcType, PlayerOwner, 31f, 28f, 2.2f);

        // 开局预置一辆重装单位（盟军战斗要塞 / 苏军天启坦克），摆在玩家部队与敌方之间，
        // 选中后直接下令攻击就能测试冲锋碾压与车身后仰
        Spawn(assaultType, PlayerOwner, 29f, 35f, 2f);

#if NEX_BETA
        if (sovietPlayer)
        {
            // 苏军开局：对手换成盟军小队。步兵的阵营色由 SHP 双套调色板处理，
            // 电脑后续造的灰熊、IFV 与矿车也各有敌方红色模型，不会顶着玩家的蓝色出场
            Spawn("gi", EnemyOwner, 36f, 36f, 2.4f);
            Spawn("gi", EnemyOwner, 38f, 34f, 2.4f);
            Spawn("gi", EnemyOwner, 35f, 39f, 2.4f);
            Spawn("gi", EnemyOwner, 37f, 37f, 2.4f);

            // 敌方基地再加一座碉堡，让苏军开局就有会还击的固定目标
            var enemyPillbox = BuildingCatalog.PillboxDef;
            world.PlaceStructure(enemyPillbox.Type, EnemyOwner, 35, 33,
                enemyPillbox.Width, enemyPillbox.Height, 0);
        }
        else
        {
            // 盟军开局的敌方是苏军：犀牛与天启坦克
            Spawn("htnk", EnemyOwner, 37f, 38f, 1.5f);
            Spawn("htnk", EnemyOwner, 40f, 36f, 1.5f);
            Spawn("mtnk", EnemyOwner, 34f, 38f, 1.6f);
        }
#else
        Spawn("htnk", EnemyOwner, 37f, 38f, 1.5f);
        Spawn("htnk", EnemyOwner, 40f, 36f, 1.5f);
        Spawn("mtnk", EnemyOwner, 34f, 38f, 1.6f);
#endif

        // 敌方基地车：遭遇战里由电脑自己展开成主建筑再按科技树发展。
        // 停在敌方基地右侧的空地上，车体周围 4×4 格留空，展开流程才走得通
        Spawn(sovietPlayer ? "amcv" : "smcv", EnemyOwner, 40f, 33f, 2f);

        // 地图下方悬停一架红方入侵者当测试靶：不带武器，所属色仍是敌方红色。
        // 耐久上限调厚，测试时不会几发就被打下来；原地航点让它起飞后在图下方盘旋。
        var dummyIntruder = Spawn(ProductCatalog.IntruderType, EnemyOwner, 30f, 58f, 3f, 1500f);
        dummyIntruder.ConfigureAircraft(dummyIntruder.FlightAltitude, 0, 0);
        dummyIntruder.ConfigureAircraftWeapons(
            0f, 0f, 0f, null, null,
            0f, 0f, 0f, null, null);
        world.OrderMove(dummyIntruder, 30.5f, 58.5f);

#if NEX_BETA
        // 用户确认常驻的调试布景：地图右上角空地（x 42~62、y 3~19）摆一排陆军与空军，
        // 基地车与矿车除外，方便逐个测试武器、模型与炮塔动画。
        // 5 列、间距 4 格：航母这类 4×4 大件也不会互相压住。
        // 展示的类型跟着玩家阵营走：苏军玩家摆苏军载具，盟军玩家摆盟军载具。
        var testTypes = sovietPlayer
            ? new[] { "htnk", "ttnk", "mtnk", "v3", "dron", "htk", "zep", "schp", "hind" }
            : new[]
            {
                "gtnk", "fv", "mirage",
                "prism", "robo", "bfort", "orca", "beag", "shad",
                "orca_cv", "beag_cv",
            };

        const float testStartX = 42f;
        const float testStartY = 3f;
        const float testStep = 4f;
        const int testColumns = 5;

        for (var i = 0; i < testTypes.Length; i++)
        {
            var column = i % testColumns;
            var row = i / testColumns;
            Spawn(testTypes[i], PlayerOwner,
                testStartX + column * testStep, testStartY + row * testStep, 2f);
        }

        // 海军测试湖：舰船必须在水里才走得动，单独挖一片水域并排摆放，
        // 让驱逐舰、潜艇这些海军单位能正常移动与交战
        world.FillTerrain(41, 19, 22, 12, TerrainType.Water);
        var navalTypes = sovietPlayer
            ? new[] { "sapc", "hyd", "dred", "sqd" }
            : new[] { "lcrf", "dest", "aegis", "carrier", "sub" };
        for (var i = 0; i < navalTypes.Length; i++)
            Spawn(navalTypes[i], PlayerOwner, 43f + i * 4f, 23f, 2f);
#endif
    }
}
