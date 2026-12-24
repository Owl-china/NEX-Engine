using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 载具碾压：压过敌方步兵直接压死并留下扬尘，己方步兵仍然挡车，步兵之间不会互碾。
/// </summary>
internal static class CrushTests
{
    public static void Run(TestRunner t)
    {
        CrushesEnemyInfantry(t);
        SparesFriendlyInfantry(t);
        InfantryCannotCrush(t);
    }

    private static void CrushesEnemyInfantry(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, 5.5f, 3f);
        var enemy = world.Spawn("gi", 1, 6.5f, 5.5f, 1f);

        tank.MoveTo(12.5f, 5.5f);
        for (var i = 0; i < 100 && !enemy.IsDead; i++)
            world.Update(0.05f);

        t.Check(enemy.IsDead, "坦克沿路压过敌方步兵");
        t.Check(HasCrushEffect(world), "碾压留下扬尘效果");
        t.Check(!tank.IsDead, "碾压不会伤到载具自身");
    }

    private static void SparesFriendlyInfantry(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 2.5f, 5.5f, 3f);
        var friend = world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 5.5f, 1f);

        tank.MoveTo(12.5f, 5.5f);
        for (var i = 0; i < 200; i++)
            world.Update(0.05f);

        t.Check(!friend.IsDead, "己方步兵挡车但不会被碾死");
        t.Check(tank.X > 8f, "载具绕开己方步兵而不是穿过去");
    }

    private static void InfantryCannotCrush(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("gi", Scenario.PlayerOwner, 2.5f, 5.5f, 1f);
        var enemy = world.Spawn("gi", 1, 6.5f, 5.5f, 1f);

        attacker.MoveTo(12.5f, 5.5f);
        for (var i = 0; i < 40; i++)
            world.Update(0.05f);

        t.Check(!enemy.IsDead, "步兵不能碾压步兵");
    }

    private static bool HasCrushEffect(GameWorld world)
    {
        foreach (var effect in world.Effects)
            if (effect.Kind == EffectKind.Crush)
                return true;

        return false;
    }
}
