using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 原版特殊单位：幻影坦克的树形伪装、神盾巡洋舰的散射防空，
/// 以及战斗要塞装载步兵并让车内步兵随车开火。
/// </summary>
internal static class SpecialUnitsTests
{
    public static void Run(TestRunner t)
    {
        MirageDisguisesWhileIdle(t);
        AegisOnlyTargetsAircraft(t);
        BattleFortressCarriesInfantry(t);
        BattleFortressPassengersFire(t);
        BattleFortressRamsInfantry(t);
        MirageDisguiseWheelSlots(t);
        IfvCarriesOneInfantry(t);
        IfvTurretFollowsPassenger(t);
        IfvRepairArmHealsNearbyVehicle(t);
#if NEX_BETA
        AntiAirSecondaryWeapon(t);
        KirovHasUnlimitedAmmo(t);
        ApocalypseUsesOriginalStats(t);
        SelfHealingStopsAtHalf(t);
#endif
    }

    /// <summary>幻影坦克：静止待机时周期性伪装成树，一移动就显形。</summary>
    private static void MirageDisguisesWhileIdle(TestRunner t)
    {
        var rule = UnitRules.Get("mirage");
        t.Check(rule is { DisguisesAsTree: true }, "幻影坦克规则开启树形伪装");

        var world = new GameWorld(32, 32);
        var mirage = world.Spawn("mirage", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);

        for (var i = 0; i < 80; i++)
            world.Update(0.05f);

        t.Check(mirage.IsDisguised, "幻影坦克待机一段后伪装成树");

        // 一下达移动指令立刻显形，车体重新出现在地面上
        world.OrderMove(mirage, 20.5f, 20.5f);
        world.Update(0.05f);
        t.Check(!mirage.IsDisguised, "幻影坦克移动时显形");
        t.Check(mirage.DisguiseBlend is > 0f and < 1f, "树与坦克之间是渐变过渡而不是瞬间切换");

        // 停下来之后过一段时间又能重新伪装
        mirage.Stop();
        for (var i = 0; i < 80; i++)
            world.Update(0.05f);
        t.Check(mirage.IsDisguised, "幻影坦克停下后重新伪装");
    }

    /// <summary>
    /// 幻影坦克的手动伪装：可以复制点到的单位/建筑，轮盘按 1/2/3 号保存最近三个，
    /// 第四个进来时挤掉最旧的 3 号，其余依次后移。
    /// </summary>
    private static void MirageDisguiseWheelSlots(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var mirage = world.Spawn("mirage", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);

        t.Check(mirage.DisguiseKind == DisguiseForm.Tree && mirage.DisguiseType is null,
            "幻影坦克默认伪装成树");

        // 手动选择单位：最新选择的进 1 号位
        world.DisguiseMirage(mirage, DisguiseForm.Unit, "gtnk");
        t.Check(mirage.DisguiseKind == DisguiseForm.Unit && mirage.DisguiseType == "gtnk",
            "Alt 点单位后伪装成该单位");

        world.DisguiseMirage(mirage, DisguiseForm.Unit, "fv");
        world.DisguiseMirage(mirage, DisguiseForm.Unit, "dest");
        t.Check(world.MirageDisguiseSlots.Count == 3
                && world.MirageDisguiseSlots[0].Type == "dest"
                && world.MirageDisguiseSlots[1].Type == "fv"
                && world.MirageDisguiseSlots[2].Type == "gtnk",
            "三个备选按最新到最旧排在 1/2/3 号位");

        // 第四个：挤掉 3 号，2→3、1→2，新选择进 1
        world.DisguiseMirage(mirage, DisguiseForm.Unit, "harv");
        t.Check(world.MirageDisguiseSlots.Count == 3
                && world.MirageDisguiseSlots[0].Type == "harv"
                && world.MirageDisguiseSlots[1].Type == "dest"
                && world.MirageDisguiseSlots[2].Type == "fv",
            "第四个伪装挤掉 3 号并让旧序列依次后移");

        // 重复选择已有的类型：不新增，只是把它提到 1 号
        world.DisguiseMirage(mirage, DisguiseForm.Unit, "fv");
        t.Check(world.MirageDisguiseSlots.Count == 3
                && world.MirageDisguiseSlots[0].Type == "fv"
                && world.MirageDisguiseSlots[1].Type == "harv"
                && world.MirageDisguiseSlots[2].Type == "dest",
            "重复选择已有伪装只提升排序，不会占满新槽位");

        // 建筑也能作为备选
        world.DisguiseMirage(mirage, DisguiseForm.Structure, BuildingCatalog.WarFactory);
        t.Check(world.MirageDisguiseSlots[0].Form == DisguiseForm.Structure
                && world.MirageDisguiseSlots[0].Type == BuildingCatalog.WarFactory,
            "建筑同样可以存进轮盘备选");

        // 从轮盘选 2 号位：应用后不改变排序
        var expected = world.MirageDisguiseSlots[1];
        world.ApplyMirageDisguiseSlot(mirage, 1);
        t.Check(mirage.DisguiseKind == expected.Form && mirage.DisguiseType == expected.Type,
            "从轮盘选择 2 号位会应用那个伪装");

        // 选择默认树木：不占用备选槽位
        var countBefore = world.MirageDisguiseSlots.Count;
        world.DisguiseMirage(mirage, DisguiseForm.Tree, null);
        t.Check(mirage.DisguiseKind == DisguiseForm.Tree
                && world.MirageDisguiseSlots.Count == countBefore,
            "选回默认树木不挤占轮盘备选");
    }

    /// <summary>神盾巡洋舰：只锁定空中目标，原版规则按轮次分配目标。</summary>
    private static void AegisOnlyTargetsAircraft(TestRunner t)
    {
        var rule = UnitRules.Get("aegis");
        t.Check(rule is { AirTargetsOnly: true }, "神盾巡洋舰只打空中目标");
#if NEX_BETA
        t.Check(rule is { ScatterTargets: 1 }, "神盾巡洋舰不复制每轮导弹，轮射由 DistributedFire 控制");
#else
        t.Check(rule is { ScatterTargets: > 1 }, "神盾巡洋舰可同时瞄准多个空中目标");
#endif

        var world = new GameWorld(32, 32);
        var aegis = world.Spawn("aegis", Scenario.PlayerOwner, 5.5f, 5.5f, 1f);
        world.Spawn("gtnk", Scenario.EnemyOwner, 8.5f, 5.5f, 1f);

        // 旁边只有地面单位时不应该被它锁定
        for (var i = 0; i < 60; i++)
            world.Update(0.05f);

        t.Check(aegis.Target is null, "神盾巡洋舰不锁定地面坦克");
    }

    /// <summary>战斗要塞：只收步兵，容量按 5 名步兵折算。</summary>
    private static void BattleFortressCarriesInfantry(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var fortress = world.Spawn("bfort", Scenario.PlayerOwner, 10.5f, 10.5f, 1f);

        var infantry = new Unit[5];
        for (var i = 0; i < infantry.Length; i++)
            infantry[i] = world.Spawn("gi", Scenario.PlayerOwner, 6.5f + i * 0.05f, 10.5f, 1.5f);

        world.OrderLoad(infantry, fortress);

        for (var i = 0; i < 1200 && fortress.Cargo.Count < infantry.Length; i++)
            world.Update(0.05f);

        t.Equal(infantry.Length, fortress.Cargo.Count, "战斗要塞装下 5 名步兵");

        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 12.5f, 10.5f, 1f);
        t.Check(!fortress.CanCarry(tank), "战斗要塞不装载具");
    }

    /// <summary>要塞开火时，车内步兵用自己的武器同时开火，同一帧多出一发弹道。</summary>
    private static void BattleFortressPassengersFire(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var fortress = world.Spawn("bfort", Scenario.PlayerOwner, 8.5f, 8.5f, 1f);
        var infantry = world.Spawn("gi", Scenario.PlayerOwner, 8.5f, 8.5f, 1f);

        fortress.Cargo.Add(infantry);
        infantry.EnterTransport(fortress);

        // 用敌方建筑当靶子：要塞不会对其冲锋，而是停在射程内正常开火，
        // 这样才能单独观察要塞与车内步兵是否同一帧各出一发
        var target = world.PlaceStructure(
            BuildingCatalog.PowerPlantDef.Type, Scenario.EnemyOwner, 11, 8, 2, 2, 0);
        t.Check(target is not null, "测试用敌方建筑放置成功");
        if (target is null)
            return;

        world.OrderAttack(new[] { fortress }, target);

        // 盯住单帧新增弹道的峰值：要塞自己一发 + 车内步兵一发，应该同时出现两条
        var peak = 0;
        var sawPassengerShot = false;
        for (var i = 0; i < 160; i++)
        {
            var before = world.Shells.Count;
            world.Update(0.05f);
            var delta = world.Shells.Count - before;
            if (delta > peak)
                peak = delta;

            foreach (var shell in world.Shells)
            {
                if (MathF.Abs(shell.Damage - infantry.AttackDamage) < 0.01f
                    && MathF.Abs(shell.Damage - fortress.AttackDamage) > 0.01f)
                    sawPassengerShot = true;
            }
        }

        t.Check(sawPassengerShot, "车内步兵确实打出了自己的弹道");

        t.Check(fortress.Cargo.Count == 1, $"战斗要塞车里仍有一名步兵（当前 {fortress.Cargo.Count} 名）");
        t.Check(infantry.AttackDamage > 0f, $"车内步兵有可用武器（伤害 {infantry.AttackDamage}）");
        t.Check(peak >= 2, $"战斗要塞开火时车内步兵同步开火（单帧最多 {peak} 条弹道）");
    }

    /// <summary>战斗要塞交战时不等在射程边缘，而是冲到敌方步兵脚下把它碾死，车身随之上抬。</summary>
    private static void BattleFortressRamsInfantry(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        var fortress = world.Spawn("bfort", Scenario.PlayerOwner, 10.5f, 10.5f, 1f);

        // 目标在射程（5.5 格）之外，普通载具会先追到射程内停下射击
        var infantry = world.Spawn("gi", Scenario.EnemyOwner, 18.5f, 10.5f, 1f);

        world.OrderAttack(new[] { fortress }, infantry);

        var liftSeen = false;
        var deathDistance = float.MaxValue;
        for (var i = 0; i < 600; i++)
        {
            world.Update(0.05f);

            if (fortress.CrushLift > 0.01f)
                liftSeen = true;

            if (!infantry.IsDead)
                continue;

            var dx = fortress.X - infantry.X;
            var dy = fortress.Y - infantry.Y;
            deathDistance = MathF.Sqrt(dx * dx + dy * dy);

            // 目标死亡后再跑几帧，让后仰曲线真正抬起来
            for (var k = 0; k < 4; k++)
            {
                world.Update(0.05f);
                if (fortress.CrushLift > 0.01f)
                    liftSeen = true;
            }

            break;
        }

        t.Check(infantry.IsDead, "战斗要塞冲上去把敌方步兵碾死");
        t.Check(deathDistance < 2f, "要塞是压到步兵脚下，而不是远距离射击");
        t.Check(liftSeen, "碾压瞬间车身后仰再回正");

        // 死亡动画播完后不留尸体：再跑几秒，被碾死的步兵应当已经从世界里移除
        for (var k = 0; k < 120; k++)
            world.Update(0.05f);
        t.Check(!world.Units.Contains(infantry), "被要塞碾死的步兵不留尸体");

        // 同一套冲锋碾压机制对敌方载具同样生效：换成一辆犀牛坦克当目标
        var vehicleWorld = new GameWorld(48, 48);
        var vehicleFortress = vehicleWorld.Spawn("bfort", Scenario.PlayerOwner, 10.5f, 10.5f, 1f);
        var enemyTank = vehicleWorld.Spawn("htnk", Scenario.EnemyOwner, 18.5f, 10.5f, 1f);

        vehicleWorld.OrderAttack(new[] { vehicleFortress }, enemyTank);

        for (var i = 0; i < 200 && !enemyTank.IsDead && !vehicleFortress.IsDead; i++)
            vehicleWorld.Update(0.05f);

        t.Check(enemyTank.IsDead, "战斗要塞可以碾死敌方载具");

        // 载具被碾死同样不留烧黑残骸：再跑几秒后应当已经消失
        for (var k = 0; k < 120; k++)
            vehicleWorld.Update(0.05f);
        t.Check(!vehicleWorld.Units.Contains(enemyTank), "被要塞碾死的载具不留残骸");
    }

    /// <summary>IFV：容量按人头算 1，只收步兵；装满后不能再装，卸下后重新空出。</summary>
    private static void IfvCarriesOneInfantry(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var ifv = world.Spawn("fv", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);
        var gi = world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 5.5f, 2f);
        var gi2 = world.Spawn("gi", Scenario.PlayerOwner, 7.5f, 5.5f, 2f);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 8.5f, 5.5f, 2f);

        t.Check(ifv.CargoCapacity == 1, $"IFV 容量为 1（当前 {ifv.CargoCapacity}）");
        t.Check(!ifv.CanCarry(tank), "IFV 不能装载载具");
        t.Check(ifv.CanCarry(gi), "IFV 可以装载一名步兵");

        ifv.Cargo.Add(gi);
        gi.EnterTransport(ifv);
        ifv.RefreshIfvMode();

        t.Check(!ifv.CanCarry(gi2), "IFV 装满一名步兵后不能再装第二个");

        ifv.Cargo.RemoveAt(0);
        gi.ExitTransport(6.5f, 5.5f);
        ifv.RefreshIfvMode();
        t.Check(ifv.CanCarry(gi2), "卸下步兵后 IFV 重新空出载员位");
    }

    /// <summary>IFV：炮塔与武器随车内步兵类型切换，原版四档（导弹/机枪/维修/高科技）都在。</summary>
    private static void IfvTurretFollowsPassenger(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var ifv = world.Spawn("fv", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);

        // 空车：原版默认导弹炮塔（0 号）
        t.Check(ifv.IfvMode == 0 && MathF.Abs(ifv.AttackDamage - 30f) < 0.01f,
            $"IFV 空车为默认导弹档（炮塔 {ifv.IfvMode}，伤害 {ifv.AttackDamage}）");

        var gi = world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 5.5f, 2f);
        ifv.Cargo.Add(gi);
        gi.EnterTransport(ifv);
        ifv.RefreshIfvMode();
        t.Check(ifv.IfvMode == 1 && MathF.Abs(ifv.AttackDamage - 20f) < 0.01f,
            $"装载 GI 后切到机枪炮塔（炮塔 {ifv.IfvMode}，伤害 {ifv.AttackDamage}）");

        var engineer = world.Spawn("engineer", Scenario.PlayerOwner, 7.5f, 5.5f, 2f);
        ifv.Cargo.Clear();
        engineer.EnterTransport(ifv);
        ifv.Cargo.Add(engineer);
        ifv.RefreshIfvMode();
        t.Check(ifv.IfvMode == 2 && ifv.AttackDamage <= 0f,
            $"装载工程师后切到维修臂档（炮塔 {ifv.IfvMode}，伤害 {ifv.AttackDamage}）");

        // 原版四档映射：导弹 / 机枪 / 维修臂 / 高科技
        t.Check(IfvModeRules.ModeFor("gi") == 1, "GI 对应 1 号机枪炮塔");
        t.Check(IfvModeRules.ModeFor("engineer") == 2, "工程师对应 2 号维修臂炮塔");
        t.Check(IfvModeRules.ModeFor("cons") == 0, "动员兵对应 0 号默认炮塔");
        t.Check(IfvModeRules.ModeFor("tesla") == 3, "高科技步兵对应 3 号高科技炮塔");
    }

    /// <summary>IFV 维修臂：装载工程师后给身边受伤的友军地面载具缓慢回血。</summary>
    private static void IfvRepairArmHealsNearbyVehicle(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var ifv = world.Spawn("fv", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);
        var engineer = world.Spawn("engineer", Scenario.PlayerOwner, 6.5f, 5.5f, 2f);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 8f, 5.5f, 2f);

        ifv.Cargo.Add(engineer);
        engineer.EnterTransport(ifv);
        ifv.RefreshIfvMode();

        tank.TakeDamage(tank.MaxHp * 0.5f);
        var before = tank.Hp;
        for (var i = 0; i < 20; i++)
            world.Update(0.1f);

        t.Check(tank.Hp > before, $"维修臂给附近友军载具回血（{before:F0} → {tank.Hp:F0}）");
    }

#if NEX_BETA
    /// <summary>
    /// 对空副武器：防空履带车打飞机时切到 Secondary 的高炮（伤害 35、射程 10），
    /// 打地面目标仍然用主炮的地面数据。
    /// </summary>
    private static void AntiAirSecondaryWeapon(TestRunner t)
    {
        // 测试世界不加载完整的 rulesmd.ini，这里只喂进高炮那一段
        WeaponRules.LoadFromIni(
            "[FlakTrackAAGun]\nDamage=35\nRange=10\nROF=25\nProjectile=FlakProj\nWarhead=FlakWH\n");

        var world = new GameWorld(32, 32);
        var flakTrack = world.Spawn("htk", Scenario.PlayerOwner, 5.5f, 5.5f, 0f);
        var gunship = world.Spawn(ProductCatalog.IntruderType, Scenario.EnemyOwner, 13.5f, 5.5f, 0f);
        var tank = world.Spawn("gtnk", Scenario.EnemyOwner, 8.5f, 5.5f, 0f);

        t.Check(flakTrack.HasAntiAirWeapon, "防空履带车配了对空副武器");
        t.EqualFloat(10f, flakTrack.RangeAgainst(gunship), "打飞机时用高炮射程 10");
        t.EqualFloat(35f, flakTrack.DamageAgainst(gunship), "打飞机时用高炮伤害 35");
        t.EqualFloat(flakTrack.AttackRange, flakTrack.RangeAgainst(tank), "打地面目标仍用主炮射程");
        t.EqualFloat(flakTrack.AttackDamage, flakTrack.DamageAgainst(tank), "打地面目标仍用主炮伤害");

        // 射程拉开到 8 格：主炮够不着，高炮够得着
        t.Check(!gunship.IsDead, "布景里的敌机还活着");
        t.Check(MathF.Abs(gunship.X - flakTrack.X) > flakTrack.AttackRange, "敌机在主炮射程之外");
        t.Check(flakTrack.RangeAgainst(gunship) > flakTrack.AttackRange, "高炮比主炮打得远");
    }

    /// <summary>基洛夫飞艇：原版不写 Ammo=，也就是弹药无限、不需要返航装填。</summary>
    private static void KirovHasUnlimitedAmmo(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var kirov = world.Spawn("zep", Scenario.PlayerOwner, 5.5f, 5.5f, 0f);

        t.Check(kirov.IsAircraft, "基洛夫按飞行单位处理");
        t.Check(kirov.InfiniteAmmo, "基洛夫弹药无限");
        t.Check(!kirov.NeedsRearmFor(AircraftWeaponKind.Ground), "基洛夫不会因为弹尽返航");
        t.Check(kirov.SelfHealing, "基洛夫带 SelfHealing");
    }

    /// <summary>天启坦克按原版 APOC 段取值：800 耐久、双管、带 MammothTusk 对空导弹。</summary>
    private static void ApocalypseUsesOriginalStats(TestRunner t)
    {
        var rule = UnitRules.Get("mtnk");
        t.Check(rule is not null, "天启有规则");
        if (rule is null)
            return;

        t.EqualFloat(800f, rule.MaxHp, "天启 800 耐久");
        t.Equal(2, rule.Salvo, "天启双管齐射");
        t.Equal("MammothTusk", rule.SecondaryWeapon, "天启副武器是对空导弹 MammothTusk");
        t.Check(rule.AntiAirSecondary, "天启副武器按对空炮处理");
        t.Check(rule.SelfHealing, "天启带 SelfHealing");
    }

    /// <summary>自愈：半血以下按每秒 1 点回血，补到半血就停。</summary>
    private static void SelfHealingStopsAtHalf(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var apocalypse = world.Spawn("mtnk", Scenario.PlayerOwner, 5.5f, 5.5f, 0f);
        apocalypse.TakeDamage(apocalypse.MaxHp * 0.6f);

        var before = apocalypse.Hp;
        t.Check(before < apocalypse.MaxHp * 0.5f, "天启已经掉到半血以下");

        for (var i = 0; i < 100; i++)
            world.Update(0.05f);

        t.Check(apocalypse.Hp > before, $"半血以下开始自愈（{before:F0} → {apocalypse.Hp:F0}）");

        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        t.Check(apocalypse.Hp <= apocalypse.MaxHp * 0.5f + 0.5f,
            $"自愈到半血就停（{apocalypse.Hp:F0} / {apocalypse.MaxHp:F0}）");
    }
#endif
}
