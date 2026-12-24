using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 老兵晋升：炮弹击杀记到开火者头上，累计到门槛后提升军衔，
/// 伤害与射击间隔随军衔变强（老兵 3 杀、精英 8 杀）。
/// </summary>
internal static class VeteranTests
{
    public static void Run(TestRunner t)
    {
        VeteranAfterThreeKills(t);
        EliteAfterEightKills(t);
        ShellKillAwardsShooter(t);
        FriendlyKillDoesNotCount(t);
        StructureKillDoesNotCount(t);
        PromotionKeepsDeployedWeapon(t);
        ScenarioHasRankedTanks(t);
        SupportUnitsNeverPromote(t);
#if NEX_BETA
        AceAfterFifteenKills(t);
        HeroAfterTwentyFiveKills(t);
#endif
    }

#if NEX_BETA
    private static void AceAfterFifteenKills(TestRunner t)
    {
        var unit = NewGi();
        for (var i = 0; i < Unit.AceKillCount; i++)
            unit.RegisterKill();

        t.Equal(3, unit.Rank, "累计 15 杀晋升王牌");
        t.EqualFloat(59.5f, unit.AttackDamage, "王牌伤害提高 75%");
        t.EqualFloat(0.648f, unit.AttackCooldown, "王牌射击间隔缩短 28%");
    }

    private static void HeroAfterTwentyFiveKills(TestRunner t)
    {
        var unit = NewGi();
        for (var i = 0; i < Unit.HeroKillCount; i++)
            unit.RegisterKill();

        t.Equal(4, unit.Rank, "累计 25 杀晋升英雄");
        t.EqualFloat(68f, unit.AttackDamage, "英雄伤害提高 100%");
        t.EqualFloat(0.585f, unit.AttackCooldown, "英雄射击间隔缩短 35%");

        unit.RegisterKill();
        t.Equal(4, unit.Rank, "英雄已是满级，不再继续晋升");
    }
#endif

    private static void VeteranAfterThreeKills(TestRunner t)
    {
        var unit = NewGi();

        t.Equal(0, unit.Rank, "新单位是 0 级新兵");
        t.EqualFloat(34f, unit.AttackDamage, "新兵伤害为基础值");

        unit.RegisterKill();
        unit.RegisterKill();
        t.Equal(2, unit.Kills, "两次击杀已记入");
        t.Equal(0, unit.Rank, "两次击杀还不够晋升");

        unit.RegisterKill();
        t.Equal(1, unit.Rank, "第三次击杀晋升老兵");
        t.EqualFloat(42.5f, unit.AttackDamage, "老兵伤害提高 25%");
        t.EqualFloat(0.81f, unit.AttackCooldown, "老兵射击间隔缩短 10%");
    }

    private static void EliteAfterEightKills(TestRunner t)
    {
        var unit = NewGi();
        for (var i = 0; i < Unit.EliteKillCount; i++)
            unit.RegisterKill();

        t.Equal(2, unit.Rank, "累计 8 杀晋升精英");
        t.EqualFloat(51f, unit.AttackDamage, "精英伤害提高 50%");
        t.EqualFloat(0.72f, unit.AttackCooldown, "精英射击间隔缩短 20%");
    }

    private static void ShellKillAwardsShooter(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("htnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        var victim = world.Spawn("harv", Scenario.EnemyOwner, 8.5f, 5.5f, 2f);

        attacker.CanRetreat = false;
        victim.CanRetreat = false;

        // 只留一滴血，保证下一发炮弹直接打死，击杀归属能明确落到开火者身上
        victim.TakeDamage(victim.MaxHp - 1f);
        attacker.Attack(victim);

        for (var i = 0; i < 200 && !victim.IsDead; i++)
            world.Update(0.05f);

        t.Check(victim.IsDead, "炮弹把目标打死了");
        t.Equal(1, attacker.Kills, "击杀数记到开火者头上");
        t.Equal(0, attacker.Rank, "只击杀一次还没到老兵门槛");
    }

    private static void FriendlyKillDoesNotCount(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("htnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        var friendly = world.Spawn("harv", Scenario.PlayerOwner, 8.5f, 5.5f, 2f);

        attacker.CanRetreat = false;
        friendly.CanRetreat = false;

        friendly.TakeDamage(friendly.MaxHp - 1f);
        attacker.Attack(friendly);

        for (var i = 0; i < 200 && !friendly.IsDead; i++)
            world.Update(0.05f);

        t.Check(friendly.IsDead, "友军被误伤打死");
        t.Equal(0, attacker.Kills, "打死友军不计入击杀");
    }

    private static void StructureKillDoesNotCount(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("htnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        attacker.CanRetreat = false;

        var definition = BuildingCatalog.Get(BuildingCatalog.PowerPlant);
        var structure = world.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.EnemyOwner,
            7, 5, definition.Width, definition.Height, 0)
            ?? throw new InvalidOperationException("无法放置电厂");

        structure.TakeDamage(structure.MaxHp - 1f);
        attacker.Attack(structure);

        for (var i = 0; i < 200 && !structure.IsDead; i++)
            world.Update(0.05f);

        t.Check(structure.IsDead, "坦克把敌方电厂打掉");
        t.Equal(0, attacker.Kills, "拆建筑不计入老兵击杀");
    }

    private static void PromotionKeepsDeployedWeapon(TestRunner t)
    {
        var unit = NewGi();
        unit.ConfigureDeployment(6f, 40f, 1f);

        unit.Deploy();
        for (var i = 0; i < 30; i++)
            unit.Update(0.05f);

        t.Check(unit.IsDeployed, "GI 完成展开");
        t.EqualFloat(40f, unit.AttackDamage, "展开后使用副武器伤害");

        for (var i = 0; i < Unit.VeteranKillCount; i++)
            unit.RegisterKill();

        t.Equal(1, unit.Rank, "展开状态下同样会晋升");
        t.EqualFloat(50f, unit.AttackDamage, "老兵加成同样作用在展开武器上");
        t.EqualFloat(0.9f, unit.AttackCooldown, "展开武器的射击间隔也缩短");
    }

    private static void ScenarioHasRankedTanks(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        Scenario.Build(world);

        var veterans = 0;
        var elites = 0;
        foreach (var unit in world.Units)
        {
            if (unit.Type != "gtnk" || unit.Owner != Scenario.PlayerOwner)
                continue;

            if (unit.Rank == 1)
                veterans++;
            else if (unit.Rank == 2)
                elites++;
        }

        t.Equal(1, veterans, "布景里有一辆老兵灰熊");
        t.Equal(1, elites, "布景里有一辆精英灰熊");
    }

    /// <summary>
    /// 矿车、基地车这类功能性单位不参战：既不累计击杀，也不会晋升，
    /// 选兵界面因此不需要显示经验进度（UI 侧改为显示各自的功能条）。
    /// </summary>
    private static void SupportUnitsNeverPromote(TestRunner t)
    {
        var world = new GameWorld(20, 20);

        // 矿车在 rules 里配了自卫武器（Damage=34），但仍然不允许升级
        var harvester = world.Spawn(ProductCatalog.HarvesterType, Scenario.PlayerOwner, 5f, 5f, 1.6f);
        t.Check(!harvester.CanPromote, "矿车不参与军衔");

        for (var i = 0; i < Unit.VeteranKillCount * 3; i++)
            harvester.RegisterKill();

        t.Equal(0, harvester.Kills, "矿车不累计击杀");
        t.Equal(0, harvester.Rank, "矿车不会升级");

        var mcv = world.Spawn("amcv", Scenario.PlayerOwner, 8f, 8f, 2f);
        t.Check(!mcv.CanPromote, "基地车不参与军衔");
        t.Check(NewGi().CanPromote, "有武器的步兵照常参与军衔");
    }

    private static Unit NewGi()
        => new(1, "gi", Scenario.PlayerOwner, 5f, 5f, 2.4f, 125f, 4.5f, 34f, 0.9f);
}
