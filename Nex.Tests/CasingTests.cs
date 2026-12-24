using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 开火抛壳：炮弹类载具开火时从炮塔侧面弹出一颗弹壳，划一道小弧线落地后停住；
/// 磁能、光棱这类不带弹壳的武器不抛。
/// </summary>
internal static class CasingTests
{
    public static void Run(TestRunner t)
    {
        RuleFlagsCasing(t);
        FiringEjectsCasing(t);
    }

    private static void RuleFlagsCasing(TestRunner t)
    {
        var gtnk = UnitRules.Get("gtnk");
        t.Check(gtnk is not null && gtnk.EjectsCasing, "灰熊坦克开火抛壳");

        var robo = UnitRules.Get("robo");
        t.Check(robo is not null && robo.EjectsCasing, "机器人坦克开火抛壳");

        var ttnk = UnitRules.Get("ttnk");
        t.Check(ttnk is not null && !ttnk.EjectsCasing, "磁能坦克不抛壳");

        var prism = UnitRules.Get("prism");
        t.Check(prism is not null && !prism.EjectsCasing, "光棱坦克不抛壳");
    }

    /// <summary>炮弹出膛后场上出现弹壳，弹壳会离开炮塔并落回地面。</summary>
    private static void FiringEjectsCasing(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("gtnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        var enemy = world.Spawn("gtnk", 1, 8.5f, 5.5f, 3f);
        attacker.CanRetreat = false;
        enemy.CanRetreat = false;

        world.OrderAttack(new[] { attacker }, enemy);

        Effect? casing = null;
        for (var i = 0; i < 200 && casing is null; i++)
        {
            world.Update(0.05f);
            foreach (var effect in world.Effects)
                if (effect.Kind == EffectKind.Casing)
                    casing = effect;
        }

        t.Check(casing is not null, "开火后抛出弹壳");
        if (casing is null)
            return;

        var startX = casing.X;
        var startY = casing.Y;
        t.Check(casing.Altitude >= 0f, "弹壳从地面起步");

        for (var i = 0; i < 6; i++)
            world.Update(0.05f);

        t.Check(MathF.Abs(casing.X - startX) + MathF.Abs(casing.Y - startY) > 0.01f,
            "弹壳从炮塔侧面飞出去");

        // 弹壳寿命 1.1 秒：等它落地，之后不再升高、也不再翻滚
        for (var i = 0; i < 30; i++)
            world.Update(0.05f);

        t.EqualFloat(0f, casing.Altitude, "弹壳最终落回地面");
        t.EqualFloat(0f, casing.SpinRate, "落地后不再翻滚");
    }
}
