#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class NightHawkTests
{
    internal static void Run(TestRunner t)
    {
        // 与盟军实战套件使用相同的正式规则层，不注入临时武器或弹药配置。
        string? dir = Environment.GetEnvironmentVariable("RA2_DIR");
        using var assets = dir != null && File.Exists(Path.Combine(dir, "ra2.mix"))
            ? Ra2AssetLibrary.Open(dir) : null;
        string? ammo = null;
        Ra2Game.LoadRules(assets, layer => ammo = layer.GetValueOrDefault("SHAD")?.GetValueOrDefault("Ammo"));
        t.Equal("-1", ammo, "Beta 最后一层将夜莺机炮设为无限弹药");

        var world = new GameWorld(32, 32);
        var heli = world.Spawn(ProductCatalog.NightHawkType, 0, 10.5f, 10.5f, 2);
        var soldier = world.Spawn("gi", 0, 8.5f, 10.5f, 1);
        t.Check(!heli.HasAmmoReadout && !SkillCatalog.Supports(heli,SkillCommand.Loadout)
            && !SkillCatalog.Supports(heli,SkillCommand.Cycle) && SkillCatalog.Supports(heli,SkillCommand.Attack),
            "夜莺不显示弹量和换弹指令，保留机炮攻击");
        world.OrderLoad([soldier], heli);
        for (int i = 0; i < 90 && !soldier.IsLoaded; i++) world.Update(1f / 30);
        t.Check(heli.IsHelicopter && soldier.IsLoaded && heli.Cargo.Contains(soldier), "夜莺落地后仍能装载步兵");

        var target = world.Spawn("smcv", 1, 15.5f, 10.5f, 1, maxHpOverride: 50_000);
        int initial = heli.GroundAmmo;
        var rounds = new HashSet<Shell>();
        bool supplied = true;
        world.OrderAttack([heli], target);
        // 步长小于最短弹道时间，跨帧可见的同一发弹丸只统计一次。
        for (int i = 0; i < 9000 && rounds.Count < 24; i++)
        {
            world.Update(.01f);
            foreach (var shell in world.Shells)
                if (shell.Shooter == heli && shell.Target == target && shell.FiredWeapon == "BlackHawkCannon")
                    rounds.Add(shell);
            supplied &= heli.GroundAmmo == initial && !heli.NeedsRearm && !heli.AllAmmoSpent
                && !heli.NeedsRearmFor(AircraftWeaponKind.Ground) && !world.IsRearmSettling(heli)
                && world.RearmProgressOf(heli, AircraftWeaponKind.Ground) == 1f;
        }
        t.Check(rounds.Count >= 24 && target.Hp < target.MaxHp, "一次攻击指令持续发射至少 24 发夜莺机炮并命中");
        t.Check(heli.InfiniteAmmo && initial > 0 && supplied && heli.IsAirborne && soldier.IsLoaded,
            "载员飞行中机炮不减弹、不耗尽、无需补给");

        // 只覆盖本次新增的两项，并在下一组样本之前恢复原值。
        var rule = UnitRules.Get(ProductCatalog.NightHawkType)!;
        var saved = (rule.Ammo, rule.InfiniteAmmo, rule.ShowInfiniteAmmo);
        try
        {
            UnitRules.LoadFromIni("[SHAD]\nShowInfiniteAmmo=yes");
            t.Check(heli.HasAmmoReadout && heli.InfiniteAmmo, "开启读数不改变无限机炮");
            UnitRules.LoadFromIni("[SHAD]\nAmmo=6\nShowInfiniteAmmo=no");
            var changed = world.Spawn(ProductCatalog.NightHawkType, 0, 6.5f, 6.5f, 2);
            t.Check(!changed.InfiniteAmmo && changed.GroundAmmo==6 && changed.HasAmmoReadout,
                "非负 Ammo 恢复有限弹仓，有限余量始终可见");
        }
        finally { (rule.Ammo, rule.InfiniteAmmo, rule.ShowInfiniteAmmo) = saved; }

        var air = new GameWorld(48, 48);
        var fighter = air.Spawn("orca", 0, 10.5f, 10.5f, 1);
        var ground = air.Spawn("smcv", 1, 18.5f, 10.5f, 1);
        air.OrderAttack([fighter], ground);
        for (int i = 0; i < 150; i++) air.Update(1f / 30);
        t.Check(fighter.HasAmmoReadout && !fighter.InfiniteAmmo && fighter.GroundAmmo == 0 && fighter.AirAmmo == 2
            && ground.Hp < ground.MaxHp && fighter.NeedsRearmFor(AircraftWeaponKind.Ground),
            "入侵者仍消耗对地弹并需要补给，空空弹保持两枚");
    }
}
#endif
