using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 基地车（AMCV）：展开后原地变成基地主建筑（GACNST），
/// 主建筑在场才解锁后续建筑的建造权限；落点被挡住时展开失败并留在场上。
/// </summary>
internal static class ConstructionYardTests
{
    public static void Run(TestRunner t)
    {
        CatalogDefinesBase(t);
        DeployReplacesVehicle(t);
        DeployUnlocksBuildings(t);
        BlockedDeployKeepsVehicle(t);
        DeployOnlyHappensOnce(t);
        ConstructionVehicleHasNoWeapon(t);
        PackRestoresBaseVehicle(t);
        PackRejectedWhenUnitStandsInside(t);
#if NEX_BETA
        SovietYardDeploysSovietArt(t);
#endif
    }

    /// <summary>展开动作 + 建造厂施工动画都要走完（约 4.2 秒），测试里直接推进到完工。</summary>
    private static void FinishDeploy(GameWorld world)
    {
        for (var i = 0; i < 200; i++)
        {
            if (world.Structures.Count > 0 && !world.Structures[0].IsUnderConstruction)
                return;

            world.Update(0.05f);
        }
    }

    private static void CatalogDefinesBase(TestRunner t)
    {
        var yard = BuildingCatalog.ConstructionYardDef;
        t.Equal(BuildingCatalog.ConstructionYard, yard.Type, "基地主建筑的内部类型名");
        t.Equal(4, yard.Width, "基地主建筑占地 4 格宽");
        t.Equal(4, yard.Height, "基地主建筑占地 4 格高");
        t.Equal(3000, yard.Cost, "基地主建筑造价与原版 MCV 一致");
        t.Equal(1000f, yard.MaxHp, "基地主建筑耐久 1000");
        t.Equal(50, yard.Power, "基地主建筑自带 50 电力且自身不耗电");
        t.Check(ProductCatalog.ForFactory(BuildingCatalog.ConstructionYard).Length == 0,
            "基地主建筑本身不生产单位");
        t.Equal<string?>(null, yard.Requires, "基地主建筑是科技树的根");

        var mcv = UnitRules.Get("amcv");
        t.Check(mcv is not null, "载具规则表登记了基地车");
        if (mcv is null)
            return;

        t.Equal(1000f, mcv.MaxHp, "基地车耐久 1000");
        t.EqualFloat(2.0f, mcv.Speed, "原版 Speed=4 换算成 2 格每秒");
        t.Equal(BuildingCatalog.ConstructionYard, mcv.DeployInto, "基地车展开后变成基地主建筑");
        t.EqualFloat(0f, mcv.TurretRot, "基地车没有独立炮塔");
    }

    private static void DeployReplacesVehicle(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var mcv = world.Spawn("amcv", 0, 8f, 8f, 2f);

        t.Check(mcv.CanDeploy, "基地车可以展开");
        t.Equal(BuildingCatalog.ConstructionYard, mcv.DeployInto, "基座车的展开目标是主建筑");

        mcv.Deploy();

        // 展开没有压扁过渡：按下 D 后立刻换成施工中的主建筑
        world.Update(0.05f);

        t.Check(!world.Units.Contains(mcv), "按下 D 后基地车立刻从场上移除");
        t.Equal(1, world.Structures.Count, "立刻出现一栋主建筑");

        var yard = world.Structures[0];
        t.Equal(BuildingCatalog.ConstructionYard, yard.Type, "展开出来的建筑是基地主建筑");
        t.Equal(0, yard.Owner, "主建筑归属与基地车一致");
        t.Equal(4, yard.Width, "主建筑占 4 格宽");
        t.Equal(4, yard.Height, "主建筑占 4 格高");

        // 车体消失的那一刻先接建造厂的施工动画：楼还没完工，耐久也只有一成
        t.Check(yard.IsUnderConstruction, "主建筑先播施工动画，落地时还在施工");
        t.Check(yard.BuildProgress < 0.5f, "刚落地时施工进度还很短");
        t.Check(yard.Hp < yard.MaxHp, "施工期间耐久还没回满");

        // 展开跳过建造动画开头那段静止等待：工期只剩 0.9 秒，动画速度不变
        t.EqualFloat(0.9f, yard.BuildSeconds, "展开工期跳过动画开头的 0.55 秒");
        t.EqualFloat(0.55f, yard.BuildupSkipSeconds, "施工动画从 0.55 秒处起步");

        // 施工动画的工期只有 0.9 秒，播完就完工
        var deployUpdates = 0;
        for (var i = 0; i < 100 && yard.IsUnderConstruction; i++)
        {
            world.Update(0.05f);
            deployUpdates++;
        }
        t.Check(!yard.IsUnderConstruction, "施工动画播完后主建筑完工");
        t.Check(deployUpdates <= 19, "展开在 1 秒内完成，不用等满整段动画");
        t.EqualFloat(1000f, yard.MaxHp, "主建筑完工后耐久上限仍是 1000");
        t.EqualFloat(yard.MaxHp, yard.Hp, "完工时耐久补满");

        // 基地自带少量电力：开局没有电厂也能全速施工、生产
        t.Equal(50, world.PowerFor(0), "基地主建筑提供 50 电力");
        t.Check(world.HasPower(0), "只有基地时电力为正");
        t.EqualFloat(1f, world.SpeedFactorFor(0), "开局施工不吃低电力降速");
    }

    private static void DeployUnlocksBuildings(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        t.Check(!world.IsUnlocked(0, BuildingCatalog.PowerPlant), "没有基地主建筑时电厂锁着");

        var mcv = world.Spawn("amcv", 0, 8f, 8f, 2f);
        mcv.Deploy();
        FinishDeploy(world);

        t.Check(world.IsUnlocked(0, BuildingCatalog.PowerPlant), "主建筑落地后解锁电厂");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Refinery), "电厂未造，精炼厂仍锁着");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.Barracks), "兵营也仍然锁着");
    }

#if NEX_BETA
    /// <summary>
    /// 苏军基地车展开成苏军自己的建造厂（NACNST），并且两阵营的建造厂在科技树里完全等价：
    /// 苏军电厂的前置写的是盟军建造厂，换成苏军建造厂照样解锁。
    /// </summary>
    private static void SovietYardDeploysSovietArt(TestRunner t)
    {
        var yard = BuildingCatalog.Get(BuildingCatalog.SovietConstructionYard);
        t.Equal(BuildingCatalog.SovietConstructionYard, yard.Type, "苏军建造厂的内部类型名");
        t.Equal(4, yard.Width, "苏军建造厂占地 4 格宽");
        t.Equal(4, yard.Height, "苏军建造厂占地 4 格高");
        t.Check(BuildingCatalog.Contains(BuildingCatalog.SovietConstructionYard), "苏军建造厂算已登记建筑");
        t.Check(BuildingCatalog.IsConstructionYard(BuildingCatalog.ConstructionYard)
                && BuildingCatalog.IsConstructionYard(BuildingCatalog.SovietConstructionYard),
            "两阵营的建造厂在逻辑上等价");

        var smcv = UnitRules.Get("smcv");
        t.Check(smcv is not null, "载具规则表登记了苏军基地车");
        if (smcv is null)
            return;

        t.Equal(BuildingCatalog.SovietConstructionYard, smcv.DeployInto, "苏军基地车展开成苏军建造厂");

        var world = new GameWorld(16, 16);
        var mcv = world.Spawn("smcv", 0, 8f, 8f, 2f);
        mcv.Deploy();
        FinishDeploy(world);

        t.Check(world.Structures.Count == 1
                && world.Structures[0].Type == BuildingCatalog.SovietConstructionYard,
            "展开出来的是苏军建造厂");
        t.Check(world.IsUnlocked(0, BuildingCatalog.SovietPowerPlant), "苏军建造厂落地后解锁苏军电厂");
    }
#endif

    private static void BlockedDeployKeepsVehicle(TestRunner t)
    {
        var world = new GameWorld(16, 16);

        // 整张地图都铺成水面：任何一格都放不下 4×4 的主建筑
        world.FillTerrain(0, 0, 16, 16, TerrainType.Water);

        var mcv = world.Spawn("amcv", 0, 8f, 8f, 2f);
        mcv.Deploy();
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(world.Units.Contains(mcv), "放不下主建筑时基地车留在场上");
        t.Equal(0, world.Structures.Count, "放不下时不会凭空出现建筑");
        t.Check(!mcv.IsDeployed, "展开被取消，基地车回到未展开状态");
        t.Equal(UnitState.Idle, mcv.State, "取消展开后回到待机");
        t.Check(mcv.CanDeploy, "之后仍然可以再试一次");
    }

    private static void DeployOnlyHappensOnce(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var mcv = world.Spawn("amcv", 0, 8f, 8f, 2f);
        mcv.Deploy();
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Equal(1, world.Structures.Count, "展开后继续推进世界不会重复生成主建筑");
        t.Equal(0, world.Units.Count, "场上不再残留基地车");
    }

    private static void PackRestoresBaseVehicle(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var mcv = world.Spawn("amcv", 0, 8f, 8f, 2f);
        mcv.Deploy();
        FinishDeploy(world);

        var yard = world.Structures[0];
        t.Check(world.IsUnlocked(0, BuildingCatalog.PowerPlant), "打包前主建筑解锁电厂");
        world.SelectStructure(yard);

        t.Check(world.BeginPackStructure(yard, 12.5f, 12.5f), "选中主建筑后能开始打包");
        t.Check(yard.IsPacking, "打包时先倒放建造动画");

        // 打包仍倒放完整一段动画，不能带着展开时跳过的开头
        t.EqualFloat(1.45f, yard.BuildSeconds, "打包倒放整段建造动画");
        t.EqualFloat(0f, yard.BuildupSkipSeconds, "打包不使用展开时的起步偏移");

        // 倒放期间建筑还在场上，施工进度往回退，而不是被当成施工往上推
        world.Update(0.05f);
        t.Check(world.Structures.Contains(yard), "动画播完之前主建筑还在场上");
        t.Equal(0, world.Units.Count, "动画播完之前还没有基地车");
        t.Check(yard.BuildProgress < 1f && yard.BuildProgress > 0f, "施工进度正在回退");

        for (var i = 0; i < 200 && world.Units.Count == 0; i++)
            world.Update(0.05f);

        t.Equal(0, world.Structures.Count, "打包动画播完后主建筑从场上移除");
        t.Check(world.WasDismantled(yard.Id), "打包收起按有序拆除处理，地面不留焦痕");
        t.Check(!world.IsUnlocked(0, BuildingCatalog.PowerPlant), "主建筑没了，电厂重新上锁");
        t.Equal<Structure?>(null, world.SelectedStructure, "建筑选择被取消");

        var restored = world.Units[0];
        t.Equal("amcv", restored.Type, "打包出来的是基地车");
        t.Check(world.Selected == restored, "基地车自动成为当前选中单位");
        t.EqualFloat(yard.X + yard.Width / 2f - 0.5f, restored.X, "基地车落在占地中心格");
        t.EqualFloat(yard.Y + yard.Height / 2f - 0.5f, restored.Y, "基地车落在占地中心格");

        // 打包时点的那一格就是基地车要开去的地方
        t.Check(restored.HasPath, "打包完成后基地车开向点击的位置");
        t.EqualFloat(12.5f, restored.GoalX, "目的地横坐标就是点击位置");
        t.EqualFloat(12.5f, restored.GoalY, "目的地纵坐标就是点击位置");
    }

    private static void PackRejectedWhenUnitStandsInside(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var mcv = world.Spawn("amcv", 0, 8f, 8f, 2f);
        mcv.Deploy();
        FinishDeploy(world);

        var yard = world.Structures[0];
        world.Spawn("gi", 0, yard.X + 1.5f, yard.Y + 1.5f, 1f);

        t.Check(!world.BeginPackStructure(yard, 4f, 4f), "占地里站着单位时不能打包");
        t.Check(!yard.IsPacking, "打包被拒绝时不会进入倒放状态");
        t.Equal(1, world.Structures.Count, "打包失败时主建筑留在场上");
    }

    private static void ConstructionVehicleHasNoWeapon(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var mcv = world.Spawn("amcv", 0, 3f, 3f, 2f);
        var enemy = world.Spawn("cons", 1, 6f, 3f, 1f);

        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.EqualFloat(0f, mcv.AttackDamage, "基地车没有武器伤害");
        t.Equal(UnitState.Idle, mcv.State, "基地车不会自动进入攻击状态");
        t.Check(!enemy.IsDead, "基地车也不会误伤附近敌军");
    }
}
