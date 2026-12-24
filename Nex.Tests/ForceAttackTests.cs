#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// Ctrl 强制攻击：友军目标照常掉血，点空地则挂一个只表示位置的落点目标，
/// 单位按普通攻击状态机开火，炮弹落点就是点中的那一格。
/// </summary>
internal static class ForceAttackTests
{
    public static void Run(TestRunner t)
    {
        GroundAttackFiresAtCell(t);
        GroundTargetNeverDies(t);
        FriendlyStructureCanBeAttacked(t);
    }

    private static void GroundAttackFiresAtCell(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("gtnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        attacker.CanRetreat = false;

        world.OrderAttackGround(new[] { attacker }, 7.5f, 5.5f);

        Shell? shell = null;
        for (var i = 0; i < 200 && shell is null; i++)
        {
            world.Update(0.05f);
            if (world.Shells.Count > 0)
                shell = world.Shells[0];
        }

        t.Check(shell is not null, "强制攻击地面时单位会开火");
        if (shell is null)
            return;

        t.EqualFloat(7.5f, shell.TargetX, "炮弹落点就是点中的那一格");
        t.Equal("ground", shell.Target?.Type, "炮弹挂在落点目标上");
    }

    private static void GroundTargetNeverDies(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("gtnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        attacker.CanRetreat = false;

        world.OrderAttackGround(new[] { attacker }, 5.5f, 5.5f);
        for (var i = 0; i < 400; i++)
            world.Update(0.05f);

        t.Check(attacker.Target is GroundTarget, "打完一轮仍然咬着落点目标");
        t.Check(!attacker.Target!.IsDead, "落点目标不会被打死");
        t.Equal(UnitState.Attacking, attacker.State, "持续对地面开火，不会自行收手");
    }

    private static void FriendlyStructureCanBeAttacked(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var attacker = world.Spawn("gtnk", Scenario.PlayerOwner, 3.5f, 5.5f, 3f);
        attacker.CanRetreat = false;

        var definition = BuildingCatalog.Get(BuildingCatalog.PowerPlant);
        var ownPowerPlant = world.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner,
            9, 5, definition.Width, definition.Height, 0)
            ?? throw new InvalidOperationException("无法放置电厂");

        var before = ownPowerPlant.Hp;
        world.OrderAttack(new[] { attacker }, ownPowerPlant);

        for (var i = 0; i < 200 && ownPowerPlant.Hp >= before; i++)
            world.Update(0.05f);

        t.Check(ownPowerPlant.Hp < before, "强制攻击可以打自己的建筑");
        t.Equal(0, attacker.Kills, "拆自己人不会记入击杀");
    }
}
#endif
