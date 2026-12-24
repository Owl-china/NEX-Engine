using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 载具残骸：被打死后直接变成烧黑的车体，按概率炸飞炮塔，停留一段时间后从世界抹除。
/// </summary>
internal static class VehicleWreckTests
{
    public static void Run(TestRunner t)
    {
        VehicleSkipsDyingAnimation(t);
        InfantryStillUsesDying(t);
        WreckStaysUntilLifetimeEnds(t);
        TurretDetachIsDeterministicAndSparse(t);
        TurretlessVehicleKeepsItsTurret(t);
        ExplosionOnVehicleKill(t);
    }

    private static void VehicleSkipsDyingAnimation(TestRunner t)
    {
        var tank = NewTank(3);
        tank.TakeDamage(tank.MaxHp);

        t.Check(tank.IsVehicle, "坦克属于地面载具");
        t.Check(tank.IsDead, "载具被打死后判定为死亡");
        t.Equal(UnitState.Dead, tank.State, "载具跳过倒地动画，直接进入残骸状态");
    }

    private static void InfantryStillUsesDying(TestRunner t)
    {
        var infantry = new Unit(9, "gi", 1, 5f, 5f, 1f, 100f, 4.5f, 34f, 0.9f);
        infantry.TakeDamage(infantry.MaxHp);

        t.Check(!infantry.IsVehicle, "步兵不是载具");
        t.Equal(UnitState.Dying, infantry.State, "步兵仍然先播放倒地动画");
    }

    private static void WreckStaysUntilLifetimeEnds(TestRunner t)
    {
        var world = new GameWorld(16, 16);

        // β 版只有一部分车留残骸：多杀几辆，挑一辆会留残骸的来验寿命
        Unit? wreck = null;
        for (var i = 0; i < 40 && wreck is null; i++)
        {
            var tank = world.Spawn("htnk", Scenario.PlayerOwner, 2.5f + i % 10, 2.5f + i / 10 * 2, 3f);
            tank.TakeDamage(tank.MaxHp);
#if NEX_BETA
            if (!tank.LeavesWreck)
                continue;
#endif
            wreck = tank;
        }

        t.Check(wreck is not null, "压测里至少有一辆车会留下残骸");

        // 残骸寿命 8 秒：7 秒时还在，过了 8 秒才被抹除
        for (var i = 0; i < 70; i++)
            world.Update(0.1f);
        t.Check(ContainsUnit(world, wreck!), "残骸在寿命结束前留在战场");

        for (var i = 0; i < 20; i++)
            world.Update(0.1f);
        t.Check(!ContainsUnit(world, wreck!), "残骸寿命结束后从世界抹除");
    }

    private static bool ContainsUnit(GameWorld world, Unit unit)
    {
        foreach (var current in world.Units)
            if (ReferenceEquals(current, unit))
                return true;

        return false;
    }

    private static void TurretDetachIsDeterministicAndSparse(TestRunner t)
    {
        const int SampleCount = 400;
        var detached = 0;
        var outOfRange = 0;

        for (var id = 0; id < SampleCount; id++)
        {
            var tank = NewTank(id);
            tank.TakeDamage(tank.MaxHp);
            if (!tank.TurretDetached)
                continue;

            detached++;

            var dx = tank.TurretLandX - tank.X;
            var dy = tank.TurretLandY - tank.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance < 1.19f || distance > 2.31f)
                outOfRange++;
        }

        var ratio = detached / (float)SampleCount;
        t.Check(detached > 0, "确有载具的炮塔被炸飞");
        t.Check(ratio > 0.28f && ratio < 0.42f, $"炮塔炸飞概率接近 35%（实测 {ratio:P0}）");
        t.Equal(0, outOfRange, "炸飞炮塔的落点都在 1.2~2.3 格之间");
    }

    private static void TurretlessVehicleKeepsItsTurret(TestRunner t)
    {
        var harvester = new Unit(21, "harv", 1, 5f, 5f, 2f, 200f, 4f, 20f, 1f, 0f, 0f);
        harvester.TakeDamage(harvester.MaxHp);

        t.Check(!harvester.TurretDetached, "没有独立炮塔的载具不会炸飞炮塔");
    }

    private static void ExplosionOnVehicleKill(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("htnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        var victim = world.Spawn("harv", 1, 8.5f, 5.5f, 2f);

        attacker.CanRetreat = false;
        victim.CanRetreat = false;

        // 只留一滴血，确保接下来这一发炮弹就把车打爆
        victim.TakeDamage(victim.MaxHp - 1f);
        attacker.Attack(victim);

        for (var i = 0; i < 200 && !victim.IsDead; i++)
            world.Update(0.05f);

        t.Check(victim.IsDead, "坦克击毁敌方载具");
        t.Check(victim.IsVehicle && victim.State == UnitState.Dead, "被击毁的载具立即成为残骸");
        t.Check(HasExplosion(world), "载具被击毁时在原地爆炸");
#if NEX_BETA
        // β 版按概率留残骸：抽中的留够寿命，没抽中的当帧就清掉
        if (victim.LeavesWreck)
            t.Equal(2, world.Units.Count, "抽中残骸的车不会当帧消失");
        else
            t.Equal(1, world.Units.Count, "没抽中残骸的车当帧就从战场抹除");
#else
        t.Equal(2, world.Units.Count, "爆炸后残骸仍留在战场上，不会当帧消失");
#endif
    }

    private static Unit NewTank(int id)
        => new(id, "htnk", 1, 5f, 5f, 3f, 300f, 5f, 60f, 1f, 75f, 90f);

    private static bool HasExplosion(GameWorld world)
    {
        foreach (var effect in world.Effects)
            if (effect.Kind == EffectKind.Explosion)
                return true;

        return false;
    }
}
