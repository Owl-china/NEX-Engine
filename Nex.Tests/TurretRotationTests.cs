using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 炮塔与车体转速分开：数据表的取值、两种转速是否各自生效、炮塔缺省时退回车体转速、
/// 以及世界层出生时是否把两个转速都接到单位上。
/// </summary>
internal static class TurretRotationTests
{
    private const float Dt = 1f / 60f;

    /// <summary>朝向误差容差（弧度）：约 1.15 度，足够吃掉逐帧步进的浮点误差。</summary>
    private const float AngleTolerance = 0.02f;

    public static void Run(TestRunner t)
    {
        Rates(t);
        TurretAimsWhileHullStaysStill(t);
        HullTurnsAtItsOwnRate(t);
        TurretFallsBackToHullRate(t);
        InfantryHasNoTurret(t);
        IdleTurretSweeps(t);
        IdleTurretRateIsConfigurable(t);
        SpawnWiring(t);
    }

    /// <summary>数据表：车体 75 度/秒，炮塔默认 90 度/秒，天启炮塔按车体同速，步兵两者皆无。</summary>
    private static void Rates(TestRunner t)
    {
        t.EqualFloat(75f, UnitCatalog.BodyTurnRateFor("gtnk"), "灰熊车体转速 = ROT 5 × 15 = 75 度/秒");
        t.EqualFloat(90f, UnitCatalog.TurretTurnRateFor("gtnk"), "灰熊炮塔转速 = TurretRot 6 × 15 = 90 度/秒");
        t.EqualFloat(90f, UnitCatalog.TurretTurnRateFor("htnk"), "犀牛炮塔同样比车体快");
        t.EqualFloat(75f, UnitCatalog.TurretTurnRateFor("mtnk"), "天启炮塔按车体同速 75 度/秒");
        t.EqualFloat(75f, UnitCatalog.BodyTurnRateFor("mtnk"), "天启车体转速 75 度/秒");
        t.Check(UnitCatalog.TurretTurnRateFor("gtnk") > UnitCatalog.BodyTurnRateFor("gtnk"),
            "普通载具的炮塔转速高于车体转速");
        t.EqualFloat(0f, UnitCatalog.BodyTurnRateFor("gi"), "步兵车体是瞬时转向");
        t.EqualFloat(0f, UnitCatalog.TurretTurnRateFor("gi"), "步兵没有独立炮塔");
        t.EqualFloat(0f, UnitCatalog.TurretTurnRateFor("unknown"), "未登记类型没有独立炮塔");
    }

    /// <summary>目标在射程内：车体原地不动，炮塔 1 秒转 90 度、2 秒转满 180 度。</summary>
    private static void TurretAimsWhileHullStaysStill(TestRunner t)
    {
        var tank = NewTank(turretRate: 90f);
        var target = new Unit(2, "cons", 1, 16.5f, 20.5f, 0f); // 正后方 4 格，射程内
        tank.Attack(target);

        Advance(tank, 60);
        t.Check(MathF.Abs(Normalize(tank.TurretAngle) - MathF.PI / 2f) < AngleTolerance,
            "1 秒后炮塔转了 90 度（90 度/秒）");
        t.Check(MathF.Abs(Normalize(tank.BodyAngle)) < AngleTolerance,
            "射程内瞄准时车体保持原朝向，不跟着炮塔转");

        Advance(tank, 60);
        t.Check(MathF.Abs(MathF.Abs(Normalize(tank.TurretAngle)) - MathF.PI) < AngleTolerance,
            "2 秒后炮塔转到正后方 180 度");
    }

    /// <summary>目标在射程外：车体按 75 度/秒掉头，比炮塔的 90 度/秒慢。</summary>
    private static void HullTurnsAtItsOwnRate(TestRunner t)
    {
        var tank = NewTank(turretRate: 90f, speed: 0f);
        var target = new Unit(2, "cons", 1, 20.5f, 28.5f, 0f); // 正下方 8 格，射程外
        tank.Attack(target);

        Advance(tank, 60);
        t.Check(MathF.Abs(Normalize(tank.TurretAngle) - MathF.PI / 2f) < AngleTolerance,
            "追击时炮塔 1 秒已转满 90 度");
        t.Check(MathF.Abs(Normalize(tank.BodyAngle) - 75f * MathF.PI / 180f) < AngleTolerance,
            "同一时刻车体只转了 75 度，明显落在炮塔后面");

        Advance(tank, 60);
        t.Check(MathF.Abs(Normalize(tank.BodyAngle) - MathF.PI / 2f) < AngleTolerance,
            "再过 1 秒车体才转满 90 度（75 度/秒需要 1.2 秒）");
    }

    /// <summary>没给炮塔转速时退回车体转速：两个朝向同步推进。</summary>
    private static void TurretFallsBackToHullRate(TestRunner t)
    {
        var tank = NewTank(turretRate: 0f, speed: 0f);
        var target = new Unit(2, "cons", 1, 20.5f, 28.5f, 0f);
        tank.Attack(target);

        Advance(tank, 60);
        var hullAngle = Normalize(tank.BodyAngle);
        t.Check(MathF.Abs(Normalize(tank.TurretAngle) - hullAngle) < AngleTolerance,
            "炮塔朝向与车体朝向保持一致");
        t.Check(MathF.Abs(hullAngle - 75f * MathF.PI / 180f) < AngleTolerance,
            "退回车体转速后 1 秒只转 75 度，而不是 90 度");
    }

    /// <summary>步兵没有炮塔：身体在一帧内瞬时转向目标，炮塔朝向跟着身体走。</summary>
    private static void InfantryHasNoTurret(TestRunner t)
    {
        var infantry = new Unit(1, "gi", 0, 20.5f, 20.5f, 0f);
        var target = new Unit(2, "cons", 1, 16.5f, 20.5f, 0f); // 正后方
        infantry.Attack(target);

        Advance(infantry, 1);
        t.Check(MathF.Abs(MathF.Abs(Normalize(infantry.BodyAngle)) - MathF.PI) < 0.05f,
            "步兵一帧内把身体转向正后方（瞬时转向）");
        t.Check(MathF.Abs(Normalize(infantry.TurretAngle) - Normalize(infantry.BodyAngle)) < AngleTolerance,
            "步兵没有独立炮塔，炮塔朝向与身体同步");
    }

    /// <summary>世界层出生时两个转速都接上：射程内 1 秒炮塔转 90 度、车体不动。</summary>
    private static void SpawnWiring(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var tank = world.Spawn("gtnk", 0, 8.5f, 8.5f, 0f);
        var target = world.Spawn("cons", 1, 8.5f, 12.5f, 0f); // 正下方 4 格，射程内
        world.OrderAttack(new[] { tank }, target);

        for (var frame = 0; frame < 60; frame++)
            world.Update(Dt);

        t.Check(MathF.Abs(Normalize(tank.TurretAngle) - MathF.PI / 2f) < AngleTolerance,
            "出生后的灰熊炮塔 1 秒转了 90 度（转速已由世界层传入）");
        t.Check(MathF.Abs(Normalize(tank.BodyAngle)) < AngleTolerance,
            "出生后的灰熊在射程内保持车体朝向");
    }

    /// <summary>静止待机：炮塔走走停停地转头观察，看到敌人就先盯住威胁方向。</summary>
    private static void IdleTurretSweeps(TestRunner t)
    {
        var tank = NewTank(turretRate: 90f);
        var startX = tank.X;
        var startY = tank.Y;

        // 跑 20 秒，统计炮塔相对车体朝向的偏移范围与停顿帧数
        var min = 0f;
        var max = 0f;
        var heldFrames = 0;
        var previous = Normalize(tank.TurretAngle);
        for (var i = 0; i < 1200; i++)
        {
            tank.Update(Dt);
            var offset = Normalize(tank.TurretAngle);
            min = MathF.Min(min, offset);
            max = MathF.Max(max, offset);
            if (MathF.Abs(offset - previous) < 0.0005f)
                heldFrames++;
            previous = offset;
        }

        t.Check(min < -0.2f && max > 0.2f, "待机观察会看向左右两侧");
        t.Check(heldFrames > 200, "观察时会在某个方向停住，而不是一直匀速摆动");
        t.Check(MathF.Abs(Normalize(tank.BodyAngle)) < AngleTolerance,
            "观察期间车体朝向保持不变");
        t.Check(tank.X == startX && tank.Y == startY, "观察不会让单位挪动位置");

        // 视野里出现敌人：炮塔应主动转过去盯住威胁方向
        var expected = Normalize(MathF.Atan2(0f, 5f) - Normalize(tank.BodyAngle));
        tank.SetIdleThreat(tank.X + 5f, tank.Y);
        Advance(tank, 180);
        t.Check(MathF.Abs(Normalize(tank.TurretAngle) - expected) < 0.15f,
            "看到威胁时炮塔转向威胁方向");

        tank.ClearIdleThreat();
    }

    /// <summary>待机转头速度可配置：ini 里的 IdleTurretRot 越大，同样时间转得越多。</summary>
    private static void IdleTurretRateIsConfigurable(TestRunner t)
    {
        Unit Build(float idleRate) => new(1, "gtnk", 0, 20.5f, 20.5f, 0f,
            maxHp: 300f, attackRange: 4.5f, attackDamage: 0f, attackCooldown: 1f,
            turnRateDegPerSecond: 90f, turretTurnRateDegPerSecond: 90f,
            idleTurretTurnRateDegPerSecond: idleRate);

        var defaultRate = Build(0f);
        var fastRate = Build(360f);

        // 威胁在右前 45°：默认转速（炮塔转速的 45% = 40.5°/秒）0.25 秒只转一小段，
        // 自定义 360°/秒 则直接转到位
        defaultRate.SetIdleThreat(25.5f, 25.5f);
        fastRate.SetIdleThreat(25.5f, 25.5f);
        Advance(defaultRate, 15);
        Advance(fastRate, 15);

        t.Check(MathF.Abs(Normalize(defaultRate.TurretAngle)) < 0.3f,
            "没配 IdleTurretRot 时按炮塔转速的 45% 慢慢转");
        t.Check(MathF.Abs(Normalize(fastRate.TurretAngle) - MathF.PI / 4f) < 0.05f,
            "配置的待机转速生效，0.25 秒就转到威胁方向");
    }

    /// <summary>造一辆固定站位的地灰熊：转速取自数据表，攻击伤害设为 0 以免打坏测试目标。</summary>
    private static Unit NewTank(float turretRate, float speed = 0f)
    {
        return new Unit(1, "gtnk", 0, 20.5f, 20.5f, speed,
            maxHp: 300f, attackRange: 4.5f, attackDamage: 0f, attackCooldown: 1f,
            turnRateDegPerSecond: UnitCatalog.BodyTurnRateFor("gtnk"),
            turretTurnRateDegPerSecond: turretRate);
    }

    /// <summary>按固定步长推进若干帧，保证测试与逻辑帧无关、结果可复现。</summary>
    private static void Advance(Unit unit, int frames)
    {
        for (var i = 0; i < frames; i++)
            unit.Update(Dt);
    }

    /// <summary>把角度归一到 (-π, π]。</summary>
    private static float Normalize(float angle)
    {
        while (angle > MathF.PI)
            angle -= MathF.PI * 2f;
        while (angle < -MathF.PI)
            angle += MathF.PI * 2f;
        return angle;
    }
}
