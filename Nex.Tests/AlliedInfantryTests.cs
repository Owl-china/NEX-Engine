using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 盟军步兵（β）：十种兵种的规则 / 生产 / 特殊技能。
/// 数值与技能均取自 MOD 的 rulesmd.ini，复杂技能用可玩的简化实现。
/// </summary>
internal static class AlliedInfantryTests
{
    private static readonly string[] AlliedInfantryTypes =
    {
        "adog", "ggi", "jumpjet", "spy", "ghost", "tany", "cleg", "ccomand", "ptroop", "snipe",
    };

    public static void Run(TestRunner t)
    {
        AllTypesAreRegistered(t);
        RuleFlagsMatchSkills(t);
        ArtImagesAreMapped(t);
        DogOnlyTargetsInfantry(t);
        SniperOneShotsInfantry(t);
        GuardianGiDeploysMissile(t);
        TanyaDestroysBuildingWithC4(t);
        SpyStealsCreditsFromBuilding(t);
        ChronoLegionnaireTeleports(t);
        PsiTrooperMindControlsEnemy(t);
        RocketeerHovers(t);
    }

    private static void AllTypesAreRegistered(TestRunner t)
    {
        var barracks = ProductCatalog.ForFactory(BuildingCatalog.Barracks);

        foreach (var type in AlliedInfantryTypes)
        {
            t.Check(InfantryRules.Get(type) is not null, $"{type} 有步兵数值");
            t.Check(ProductCatalog.Get(type) is not null, $"{type} 可生产");
            t.Check(UnitCatalog.IsInfantry(type), $"{type} 按步兵处理");
            t.Check(barracks.Any(product => product.UnitType == type), $"{type} 出现在兵营建造栏");
            t.Equal(BuildingCatalog.Barracks, ProductCatalog.Get(type)!.FactoryType, $"{type} 由兵营生产");
        }
    }

    private static void RuleFlagsMatchSkills(TestRunner t)
    {
        t.Check(InfantryRules.Get("adog") is { TargetsInfantryOnly: true }, "警犬只攻击步兵");
        t.Check(InfantryRules.Get("snipe") is { TargetsInfantryOnly: true }, "狙击手只攻击步兵");
        t.Check(InfantryRules.Get("ggi") is { CanDeploy: true }, "守护大兵可以展开");
        t.Check(InfantryRules.Get("spy") is { Infiltrator: true }, "间谍可以渗透");
        t.Check(InfantryRules.Get("ghost") is { C4: true }, "海豹突击队带 C4");
        t.Check(InfantryRules.Get("tany") is { C4: true }, "谭雅带 C4");
        t.Check(InfantryRules.Get("ptroop") is { C4: true, MindController: true }, "心灵突击队带 C4 与心灵控制");
        t.Check(InfantryRules.Get("cleg") is { Teleporter: true }, "超时空军团兵可以传送");
        t.Check(InfantryRules.Get("ccomand") is { Teleporter: true }, "超时空突击队可以传送");
        t.Check(InfantryRules.Get("jumpjet") is { Hover: true }, "火箭飞行兵悬浮飞行");
    }

    private static void ArtImagesAreMapped(TestRunner t)
    {
        t.Equal("adog", InfantryArtRules.ImageFor("adog"), "警犬 SHP 是 adog.shp");
        t.Equal("ggi", InfantryArtRules.ImageFor("ggi"), "守护大兵 SHP 是 ggi.shp");
        t.Equal("rock", InfantryArtRules.ImageFor("jumpjet"), "火箭飞行兵借用 rock.shp");
        t.Equal("spy", InfantryArtRules.ImageFor("spy"), "间谍 SHP 是 spy.shp");
        t.Equal("seal", InfantryArtRules.ImageFor("ghost"), "海豹突击队借用 seal.shp");
        t.Equal("tany", InfantryArtRules.ImageFor("tany"), "谭雅 SHP 是 tany.shp");
        t.Equal("cleg", InfantryArtRules.ImageFor("cleg"), "超时空军团兵 SHP 是 cleg.shp");
        t.Equal("ccomand", InfantryArtRules.ImageFor("ccomand"), "超时空突击队 SHP 是 ccomand.shp");
        t.Equal("ptroop", InfantryArtRules.ImageFor("ptroop"), "心灵突击队 SHP 是 ptroop.shp");
        t.Equal("snipe", InfantryArtRules.ImageFor("snipe"), "狙击手 SHP 是 snipe.shp");
    }

    private static void DogOnlyTargetsInfantry(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var dog = world.Spawn("adog", Scenario.PlayerOwner, 5.5f, 5.5f, 3f);
        var tank = world.Spawn("gtnk", Scenario.EnemyOwner, 8.5f, 5.5f, 1.8f);

        world.OrderAttack(new[] { dog }, tank);
        t.Check(dog.Target is null, "警犬拒绝攻击载具");

        var infantry = world.Spawn("cons", Scenario.EnemyOwner, 8.5f, 8.5f, 2f);
        world.OrderAttack(new[] { dog }, infantry);
        t.Check(dog.Target == infantry, "警犬可以攻击敌方步兵");
    }

    private static void SniperOneShotsInfantry(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var sniper = world.Spawn("snipe", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);
        var target = world.Spawn("cons", Scenario.EnemyOwner, 13.5f, 5.5f, 2f);

        world.OrderAttack(new[] { sniper }, target);
        for (var i = 0; i < 260 && !target.IsDead; i++)
            world.Update(0.05f);

        t.Check(target.IsDead, "狙击手一枪打死动员兵");
        t.Check(sniper.AttackDamage >= 500f, "狙击手伤害足以秒杀步兵");
    }

    private static void GuardianGiDeploysMissile(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var ggi = world.Spawn("ggi", Scenario.PlayerOwner, 5.5f, 5.5f, 1.5f);

        ggi.ToggleDeploy();
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(ggi.IsDeployed, "守护大兵完成展开");
        t.EqualFloat(40f, ggi.AttackDamage, "展开后换成导弹发射器的 40 点伤害");
        t.EqualFloat(8f, ggi.AttackRange, "导弹发射器射程 8 格");
    }

    private static void TanyaDestroysBuildingWithC4(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.EnemyOwner, 8, 8);
        var tanya = world.Spawn("tany", Scenario.PlayerOwner, 7.5f, 9f, 3f);

        world.OrderAttack(new[] { tanya }, barracks);
        world.Update(0.1f);

        t.Check(barracks.IsDead, "谭雅贴楼引爆炸毁敌方建筑");
        t.Check(!tanya.IsDead, "施放 C4 的谭雅不会被消耗");
    }

    private static void SpyStealsCreditsFromBuilding(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var barracks = Place(world, BuildingCatalog.Barracks, Scenario.EnemyOwner, 8, 8);
        var spy = world.Spawn("spy", Scenario.PlayerOwner, 7.5f, 9f, 2f);

        var before = world.Credits;
        world.OrderAttack(new[] { spy }, barracks);
        world.Update(0.1f);

        t.Equal(before + 1000, world.Credits, "间谍渗透后窃取 1000 资金");
        t.Check(!barracks.IsDead, "间谍不会炸毁建筑");
    }

    private static void ChronoLegionnaireTeleports(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var cleg = world.Spawn("cleg", Scenario.PlayerOwner, 5.5f, 5.5f, 2.5f);

        world.OrderMove(cleg, 20.6f, 20.6f);

        var moved = MathF.Abs(cleg.X - 5.5f) + MathF.Abs(cleg.Y - 5.5f);
        t.Check(moved > 10f, "超时空军团兵收到移动指令后直接传送到目标小格");
        t.Check(MathF.Abs(cleg.X - 20.75f) < 0.3f && MathF.Abs(cleg.Y - 20.75f) < 0.3f,
            "传送落点是吸附后的空小格");
    }

    private static void PsiTrooperMindControlsEnemy(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var trooper = world.Spawn("ptroop", Scenario.PlayerOwner, 8.5f, 8.5f, 2.5f);
        var enemy = world.Spawn("cons", Scenario.EnemyOwner, 12.5f, 8.5f, 2f);

        world.OrderAttack(new[] { trooper }, enemy);
        world.Update(0.1f);

        t.Equal(Scenario.PlayerOwner, enemy.Owner, "心灵突击队把敌方步兵转为己方");
        t.Check(trooper.Target is null, "控制成功后控制者结束攻击指令");
    }

    private static void RocketeerHovers(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var rocketeer = world.Spawn("jumpjet", Scenario.PlayerOwner, 5.5f, 5.5f, 4.5f);

        t.Check(rocketeer.IsHovering, "火箭飞行兵悬浮在地面上方");
    }

    private static Structure Place(GameWorld world, string type, int owner, int x, int y)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, owner, x, y, definition.Width, definition.Height,
            definition.Cost, true)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }
}
