using System;
using System.Linq;
using Nex.Core;

#if NEX_BETA
namespace Nex.Tests;

/// <summary>
/// 防御建筑开火与四类超级武器（β）：哨戒炮/机枪塔自动索敌，
/// 铁幕无敌、超时空传送、核弹范围伤害，以及各类型的充能时长。
/// </summary>
internal static class DefenseAndSuperWeaponTests
{
    public static void Run(TestRunner t)
    {
        DefensesEngageEnemies(t);
        IronCurtainBlocksDamage(t);
        ChronosphereTeleportsUnits(t);
        NuclearMissileDamagesArea(t);
        SuperWeaponsChargeByType(t);
    }

    private static GameWorld NewWorld() => new(32, 32);

    private static Structure Place(GameWorld world, string type, int owner, int x, int y)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, owner, x, y, definition.Width, definition.Height, 0, true)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }

    private static void DefensesEngageEnemies(TestRunner t)
    {
        var world = NewWorld();
        var pillbox = Place(world, BuildingCatalog.Pillbox, Scenario.PlayerOwner, 10, 10);
        var enemy = world.Spawn("gi", 1, 13f, 10f, 0f);
        var farAway = world.Spawn("gi", 1, 25f, 25f, 0f);

        var enemyHp = enemy.Hp;
        var farHp = farAway.Hp;

        world.Update(0.1f);
        t.Check(world.Effects.Any(effect => effect.Kind == EffectKind.Muzzle), "开火产生炮口闪光特效");

        for (var i = 0; i < 14; i++)
            world.Update(0.1f);

        t.Check(enemy.IsDead || enemy.Hp < enemyHp, "碉堡自动向射程内的敌军开火");
        t.EqualFloat(farHp, farAway.Hp, "射程外的敌军不会挨打");
        t.Check(pillbox.DefenseCooldown >= 0f, "碉堡的射击冷却始终非负");

        // 友军站在火力范围内也不会挨打
        var friendlyWorld = NewWorld();
        Place(friendlyWorld, BuildingCatalog.Pillbox, Scenario.PlayerOwner, 10, 10);
        var friendly = friendlyWorld.Spawn("gi", Scenario.PlayerOwner, 13f, 10f, 0f);
        var friendlyHp = friendly.Hp;

        for (var i = 0; i < 15; i++)
            friendlyWorld.Update(0.1f);

        t.EqualFloat(friendlyHp, friendly.Hp, "碉堡不会误伤同范围内的友军");

        // 苏军哨戒炮同样会开火，且冷却比碉堡更短
        var sentry = Place(world, BuildingCatalog.SovietSentryGun, 1, 20, 20);
        var target = world.Spawn("gi", Scenario.PlayerOwner, 21f, 20f, 0f);
        var targetHp = target.Hp;

        for (var i = 0; i < 10; i++)
            world.Update(0.1f);

        t.Check(target.IsDead || target.Hp < targetHp, "哨戒炮自动向射程内的敌军开火");
        t.Check(sentry.DefenseCooldown >= 0f, "哨戒炮的射击冷却始终非负");
    }

    private static void IronCurtainBlocksDamage(TestRunner t)
    {
        var world = NewWorld();
        var curtain = Place(world, BuildingCatalog.SovietIronCurtain, Scenario.PlayerOwner, 4, 4);
        var guard = world.Spawn("gi", Scenario.PlayerOwner, 10f, 10f, 0f);
        var hp = guard.Hp;

        curtain.AdvanceSuperWeapon(100f);
        t.Check(curtain.IsSuperWeaponReady, "铁幕充能完毕后进入就绪");

        // 圈内没有友军时不该白白消耗一次充能
        t.Check(!world.FireSuperWeapon(curtain, 25f, 25f), "圈内没有友军时铁幕不释放");
        t.Check(curtain.IsSuperWeaponReady, "释放失败不消耗充能");

        t.Check(world.FireSuperWeapon(curtain, 10f, 10f), "就绪后可以释放铁幕");
        t.EqualFloat(0f, curtain.SuperWeaponCharge, "铁幕释放后充能清零");
        t.Check(guard.IsInvulnerable, "铁幕范围内的友军进入无敌");

        guard.TakeDamage(9999f);
        t.EqualFloat(hp, guard.Hp, "无敌期间受到任何伤害都不掉血");

        for (var i = 0; i < 105; i++)
            world.Update(0.1f);

        t.Check(!guard.IsInvulnerable, "铁幕持续时间结束后自动解除");
        guard.TakeDamage(10f);
        t.Check(guard.Hp < hp, "解除无敌后恢复正常受伤");
    }

    private static void ChronosphereTeleportsUnits(TestRunner t)
    {
        var world = NewWorld();
        var chrono = Place(world, BuildingCatalog.Chronosphere, Scenario.PlayerOwner, 2, 2);
        var selected = world.Spawn("gi", Scenario.PlayerOwner, 10f, 10f, 0f);
        var bystander = world.Spawn("gi", Scenario.PlayerOwner, 6f, 6f, 0f);

        var bystanderX = bystander.X;
        var bystanderY = bystander.Y;

        chrono.AdvanceSuperWeapon(100f);
        t.Check(chrono.IsSuperWeaponReady, "超时空传送仪充能完毕后进入就绪");

        world.Select(selected);
        t.Check(world.FireSuperWeapon(chrono, 20f, 20f), "就绪后可以释放超时空传送");
        t.EqualFloat(0f, chrono.SuperWeaponCharge, "传送后充能清零");

        t.Check(selected.X > 15f && selected.Y > 15f, "选中的单位被传送到目标点附近");
        t.EqualFloat(bystanderX, bystander.X, "没选中的友军留在原地");
        t.EqualFloat(bystanderY, bystander.Y, "没选中的友军留在原地（纵坐标）");
        t.Check(world.Effects.Any(effect => effect.Kind == EffectKind.ChronoOut),
            "传送生成出发闪光");
        t.Check(world.Effects.Any(effect => effect.Kind == EffectKind.ChronoIn),
            "传送生成到达闪光");

        // 没有选中单位时，传送仪自动带走自己周围的友军
        world.ClearSelection();
        var nearby = world.Spawn("gi", Scenario.PlayerOwner, 5f, 7f, 0f);
        chrono.AdvanceSuperWeapon(100f);
        t.Check(world.FireSuperWeapon(chrono, 25f, 25f), "没有选中单位时仍能释放");
        t.Check(nearby.X > 20f && nearby.Y > 20f, "传送仪自动把周围的友军带走");
    }

    private static void NuclearMissileDamagesArea(TestRunner t)
    {
        var world = NewWorld();
        var silo = Place(world, BuildingCatalog.SovietMissileSilo, Scenario.PlayerOwner, 4, 4);
        var enemyBuilding = Place(world, BuildingCatalog.PowerPlant, 1, 18, 18);
        var enemyUnit = world.Spawn("gi", 1, 16f, 16f, 0f);
        var friendly = world.Spawn("gi", Scenario.PlayerOwner, 23f, 23f, 0f);

        var buildingHp = enemyBuilding.Hp;
        var unitHp = enemyUnit.Hp;
        var friendlyHp = friendly.Hp;

        silo.AdvanceSuperWeapon(100f);
        t.Check(silo.IsSuperWeaponReady, "核弹发射井充能完毕后进入就绪");
        t.Check(world.FireSuperWeapon(silo, 19f, 19f), "就绪后可以发射核弹");
        t.EqualFloat(0f, silo.SuperWeaponCharge, "发射后充能清零");

        // 预警阶段只倒计时，不结算伤害
        for (var i = 0; i < 10; i++)
            world.Update(0.1f);
        t.EqualFloat(buildingHp, enemyBuilding.Hp, "预警阶段核弹还没落地");
        t.EqualFloat(unitHp, enemyUnit.Hp, "预警阶段敌军单位还没受伤");

        for (var i = 0; i < 20; i++)
            world.Update(0.1f);

        t.Check(enemyBuilding.IsDead || enemyBuilding.Hp < buildingHp, "核弹对范围内的敌方建筑结算伤害");
        t.Check(enemyUnit.IsDead || enemyUnit.Hp < unitHp, "核弹对范围内的敌方单位结算伤害");
        t.EqualFloat(friendlyHp, friendly.Hp, "核弹不会伤到同范围内的友军");
        t.Check(world.Effects.Any(effect => effect.Kind == EffectKind.Explosion), "核弹落地生成爆炸特效");
    }

    private static void SuperWeaponsChargeByType(TestRunner t)
    {
        t.Check(GameWorld.IsSuperWeaponStructure(BuildingCatalog.WeatherControl), "天气控制机算超级武器");
        t.Check(GameWorld.IsSuperWeaponStructure(BuildingCatalog.SovietIronCurtain), "铁幕装置算超级武器");
        t.Check(GameWorld.IsSuperWeaponStructure(BuildingCatalog.Chronosphere), "超时空传送仪算超级武器");
        t.Check(GameWorld.IsSuperWeaponStructure(BuildingCatalog.SovietMissileSilo), "核弹发射井算超级武器");
        t.Check(!GameWorld.IsSuperWeaponStructure(BuildingCatalog.PowerPlant), "普通建筑不算超级武器");

        t.EqualFloat(GameWorld.IronCurtainChargeSeconds,
            GameWorld.SuperWeaponChargeSecondsFor(BuildingCatalog.SovietIronCurtain), "铁幕按 20 秒充能");
        t.EqualFloat(GameWorld.ChronosphereChargeSeconds,
            GameWorld.SuperWeaponChargeSecondsFor(BuildingCatalog.Chronosphere), "超时空传送仪按 20 秒充能");
        t.EqualFloat(GameWorld.NuclearMissileChargeSeconds,
            GameWorld.SuperWeaponChargeSecondsFor(BuildingCatalog.SovietMissileSilo), "核弹发射井按 30 秒充能");

        var world = NewWorld();
        Place(world, BuildingCatalog.SovietNuclearReactor, Scenario.PlayerOwner, 2, 2);
        var weather = Place(world, BuildingCatalog.WeatherControl, Scenario.PlayerOwner, 8, 2);
        var curtain = Place(world, BuildingCatalog.SovietIronCurtain, Scenario.PlayerOwner, 14, 2);
        var chrono = Place(world, BuildingCatalog.Chronosphere, Scenario.PlayerOwner, 2, 10);
        var silo = Place(world, BuildingCatalog.SovietMissileSilo, Scenario.PlayerOwner, 10, 10);

        t.Check(world.HasPower(Scenario.PlayerOwner), "核反应堆让四座超级武器都有电可用");

        // 21 秒：天气、铁幕、超时空都已充满，核弹还差一截
        for (var i = 0; i < 210; i++)
            world.Update(0.1f);

        t.Check(weather.IsSuperWeaponReady, "天气控制机 5 秒充满");
        t.Check(curtain.IsSuperWeaponReady, "铁幕装置 20 秒充满");
        t.Check(chrono.IsSuperWeaponReady, "超时空传送仪 20 秒充满");
        t.Check(!silo.IsSuperWeaponReady && silo.SuperWeaponCharge > 0.6f,
            "核弹发射井 21 秒时还在充能");

        for (var i = 0; i < 110; i++)
            world.Update(0.1f);

        t.Check(silo.IsSuperWeaponReady, "核弹发射井 30 秒后充满");
    }
}
#endif
