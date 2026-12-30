#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

// 和实战能力测试共用已载入的 Beta 规则。只查可观察的结果，以便原始全量扫描也能运行。
internal static class UnitActivityTests
{
    private const float Step = 1f / 60;

    internal static void Run(TestRunner t)
    {
        foreach (int slot in new[] { 63, 64, 127, 128 })
        {
            BoardingAfterReplacement(t, slot);
            WakeOnDamage(t, slot);
            GuardAfterAppend(t, slot);
        }
        AirAfterReplacement(t);
        LastBeam(t);
        GarrisonOrder(t);
        Occupancy(t);
        RevealAfterReplacement(t);
        FleetOrder(t);
        ServiceOrder(t);
        NeutralAndRespawn(t);
        CrowdedBucket(t);
        BatchBoundary(t);
        SightProjection(t);
    }

    private static GameWorld Prepare(int count)
    {
        var world = new GameWorld(80, 80) { TrackOutcome = false, EnemyAi = null };
        for (int i = 0; i < count; i++)
            world.Spawn("gtnk", i == 0 ? 2 : 0, 5.5f + (i % 16) * 3, 47.5f + (i / 16) * 3, 1);
        return world;
    }

    private static void ReplaceFront(GameWorld world)
    {
        var old = world.Units[0];
        world.ClearUnits(2);
        world.Spawn("gtnk", 0, 68.5f, 72.5f, 1);
        world.Update(Step);
        // 离场对象仍可能触发通知。不能因此取消同槽位新单位的工作。
        old.BoardDelay = 1;
        old.TakeDamage(old.MaxHp * 2);
    }

    private static void BoardingAfterReplacement(TestRunner t, int slot)
    {
        var w = Prepare(slot);
        var host = w.Spawn("fv", 0, 11.5f, 10.5f, 1);
        var rider = w.Spawn("gi", 0, 13.25f, 12.25f, 1);
        var other = w.Spawn("gtnk", 0, 16.5f, 16.5f, 1);
        w.Update(Step);
        List<Unit> retained = host.Cargo;
        w.Update(Step);
        ReplaceFront(w);
        t.Check(w.Units.Count == slot + 3 && w.Units[slot - 1] == host, $"等量换员重新对齐 {slot}");
        retained.Add(rider);
        rider.EnterTransport(host);
        host.SetPosition(22.5f, 24.5f);
        other.BoardDelay = 1;
        other.BeginUnload();
        w.Update(Step);
        t.Check(ReferenceEquals(host.Cargo, retained) && rider.IsLoaded && rider.X == host.X && rider.Y == host.Y,
            $"延迟写入原乘员列表仍跟随载具 {slot}");
        t.Check(!other.IsUnloading && other.BoardDelay == 1 - Step, $"空舱停止卸载并推进独立冷却 {slot}");
        host.TakeDamage(host.MaxHp * 2);
        w.Update(Step);
        t.Check(host.IsDead && rider.IsDead && retained.Count == 0, $"载具死亡继续结算乘员 {slot}");
        for (int i = 0; i < 110; i++) w.Update(Step);
        t.Equal(2, w.UnitsLost(0), $"死亡过渡期间不重复记损 {slot}");
    }

    private static void WakeOnDamage(TestRunner t, int slot)
    {
        var w = Prepare(slot);
        var a = w.Spawn("gtnk", 0, 10.5f, 12.5f, 1);
        var b = w.Spawn("htnk", 1, 14.5f, 12.5f, 1);
        b.IsInvulnerable = true;
        w.OrderAttack(new[] { a }, b);
        w.Update(Step);
        a.CanRetreat = false;
        a.TakeDamage(a.MaxHp * .7f);
        w.Update(Step);
        t.Check(!w.FallingBack(a) && a.State == UnitState.Attacking, $"受击但禁止撤退 {slot}");
        a.CanRetreat = true;
        w.Update(Step);
        t.Check(w.FallingBack(a), $"攻击中原地受击后恢复撤退资格 {slot}");
    }

    private static void GuardAfterAppend(TestRunner t, int slot)
    {
        var w = Prepare(slot);
        var guard = w.Spawn("gtnk", 0, 10.5f, 12.5f, 1);
        guard.CanRetreat = false;
        var enemy = w.Spawn("htnk", 1, 14.5f, 12.5f, 1);
        enemy.IsInvulnerable = true;
        w.OrderAttack(new[] { guard }, enemy);
        var old = w.Spawn("gtnk", 3, 67.5f, 18.5f, 1);
        w.Update(Step);
        w.ClearUnits(3);
        w.Update(Step);
        old.BoardDelay = 1;
        old.TakeDamage(old.MaxHp * 2);
        guard.Stop();
        var tail = w.Spawn("gtnk", 0, 70.5f, 19.5f, 1);
        tail.BoardDelay = 1;
        w.Update(Step);
        t.Check(w.Units[slot] == guard && !tail.IsDead && tail.BoardDelay == 1 - Step,
            $"缩减后补员，迟到通知不覆盖尾槽 {slot}");
        for (int i = 0; i < 60 && guard.Target == null; i++) w.Update(Step);
        t.Check(guard.Target == enemy, $"停止攻击后保留槽位按原频率恢复索敌 {slot}");
        guard.TakeDamage(guard.MaxHp * .7f);
        w.Update(Step);
        guard.CanRetreat = true;
        w.Spawn("gi", 0, 74.5f, 16.5f, 1);
        w.Update(Step);
        t.Check(w.FallingBack(guard), $"唤醒撤退与同一步末尾追加不冲突 {slot}");
    }

    private static void AirAfterReplacement(TestRunner t)
    {
        var w = Prepare(63);
        var planes = Enumerable.Range(0, 3)
            .Select(_ => w.Spawn("beag", 0, 18.5f, 18.5f, 4)).ToArray();
        foreach (var plane in planes) plane.TakeOff();
        for (int i = 0; i < 90; i++) w.Update(Step);
        foreach (var plane in planes) plane.SetOrbitSlot(9);
        ReplaceFront(w);
        t.Check(planes.All(p => p.IsAirborne) && planes[0].OrbitRadius < planes[1].OrbitRadius &&
            planes[1].OrbitRadius < planes[2].OrbitRadius, "同目标盘旋飞机换页后保持槽位顺序");
        planes[1].TakeDamage(planes[1].MaxHp * 2);
        for (int i = 0; i < 480; i++) w.Update(Step);
        t.Check(planes[1].IsDead && !planes[1].IsCrashing && !planes[1].ConsumeCrashImpact() &&
            planes[1].ConsumeCrashWingTears() == 0, "坠毁撞击与断翼事件均已消费");
    }

    private static void LastBeam(TestRunner t)
    {
        var w = Prepare(63);
        var first = w.Spawn("cleg", 0, 11.25f, 11.25f, 1);
        var second = w.Spawn("cleg", 0, 12.25f, 11.25f, 1);
        var target = w.Spawn("cons", 1, 14.25f, 11.25f, 1);
        w.OrderAttack(new[] { first, second }, target);
        w.Update(Step);
        t.Check(first.EraseTarget == target && second.EraseTarget == target && target.BeingErased, "跨页双束同时生效");
        first.Stop();
        ReplaceFront(w);
        t.Check(first.EraseTarget == null && second.EraseTarget == target && target.BeingErased, "换槽后剩余抹除束继续生效");
        second.Stop();
        first.TakeDamage(first.MaxHp * 2);
        w.Update(Step);
        t.Check(!target.BeingErased && second.EraseTarget == null, "最后一束离开后清除目标状态");
    }

    private static void GarrisonOrder(TestRunner t)
    {
        var w = Prepare(63);
        var def = BuildingCatalog.Get(BuildingCatalog.SovietBunker);
        var site = w.PlaceStructure(BuildingCatalog.SovietBunker, 0, 11, 10, def.Width, def.Height, 0)!;
        var team = Enumerable.Range(0, 16).Select(_ => w.Spawn("gi", 0, 10.25f, 10.25f, 1)).ToArray();
        w.Update(Step);
        foreach (var u in team) w.OrderAttack(new[] { u }, site);
        w.Update(Step);
        int n = w.GarrisonSize(site);
        t.Check(n > 0 && n < team.Length && team.Take(n).All(u => u.IsLoaded) &&
            team.Skip(n).All(u => !u.IsLoaded), "驻军名额竞争保持单位列表顺序");
        t.Check(w.Evacuate(site) && !team.Any(u => u.IsLoaded), "失去建筑目标后仍能撤离全部驻军");
    }

    private static void Occupancy(TestRunner t)
    {
        var w = Prepare(127);
        var a = w.Spawn("gtnk", 0, 12.5f, 10.5f, 1);
        var b = w.Spawn("gi", 0, 12.25f, 10.25f, 1);
        w.Update(Step);
        b.SetOwner(1);
        b.SetPosition(a.X, a.Y);
        w.Update(Step);
        t.Check(b.IsDead && b.CrushKilled && w.HasVehicleAt(12, 10) && !w.HasInfantryInBigCell(12, 10),
            "原地坦克碾压变更阵营的重叠步兵，载具占格保留");
    }


    private static void RevealAfterReplacement(TestRunner t)
    {
        var w = Prepare(63);
        var spy = w.Spawn("spy", 1, 12.25f, 10.25f, 1);
        spy.SpyDisguised = true;
        w.Update(Step);
        t.Check(!w.CanDesignate(0, spy), "未有探测者时不能指定伪装目标");
        var dog = w.Spawn("adog", 0, 13.75f, 10.25f, 1);
        t.Check(w.CanDesignate(0, spy), "新生军犬在第一次模拟前可揭露伪装");
        w.Update(Step);
        ReplaceFront(w);
        t.Check(!spy.IsDead && spy.SpyDisguised && w.CanDesignate(0, spy), "跨页换员后保留伪装探测");
        dog.SetOwner(1);
        t.Check(!w.CanDesignate(0, spy), "探测者变更阵营即时生效");
        dog.SetOwner(0);
        dog.TakeDamage(dog.MaxHp * 2);
        t.Check(!w.CanDesignate(0, spy), "探测者死亡即时生效");
    }

    private static void FleetOrder(TestRunner t)
    {
        var w = Prepare(62);
        w.FillTerrain(0, 0, 80, 40, TerrainType.Water);
        var sub = w.Spawn("sub", 1, 13.5f, 11.5f, 1);
        sub.IsInvulnerable = true;
        w.Update(Step);
        t.Check(sub.IsSubmerged && w.HiddenInWater(sub, 0), "未有声呐时潜艇隐蔽");
        var first = w.Spawn("dest", 0, 10.5f, 11.5f, 1);
        var second = w.Spawn("dest", 0, 42.5f, 11.5f, 1);
        Unit Child(Unit ship) => w.Units.Single(u => u.IsSpawned && u.HomeCarrierId == ship.Id && !u.IsDead);
        var a = Child(first);
        var b = Child(second);
        first.IsInvulnerable = second.IsInvulnerable = a.IsInvulnerable = b.IsInvulnerable = true;
        t.Check(!w.HiddenInWater(sub, 0), "新生声呐在本步命令中即生效");
        w.OrderAttack(new[] { first }, sub);
        t.Check(a.Target == sub && b.Target != sub, "手动指令只派遣指定母舰的子机");
        w.Update(Step);
        ReplaceFront(w);
        t.Check(!w.HiddenInWater(sub, 0) && a.Target == sub, "跨页移动后声呐、子机归属和目标保持");
        var other = w.Spawn("sub", 1, 45.5f, 11.5f, 1);
        other.IsInvulnerable = true;
        // 等待原规则规定的首次出动轮询，手动目标和自动目标不得串舰。
        for (int step = 0; step < 480 && b.Target != other; step++) w.Update(Step);
        t.Check(b.Target == other && a.Target != other && a.HomeCarrierId == first.Id && b.HomeCarrierId == second.Id,
            $"母舰自动派遣各自子机，存活 {!a.IsDead}/{!b.IsDead}，归属 {a.HomeCarrierId}/{b.HomeCarrierId}");
    }

    private static void ServiceOrder(TestRunner t)
    {
        var w = Prepare(62);
        var a = w.Spawn("gtnk", 0, 11f, 10.5f, 1);
        var b = w.Spawn("gtnk", 0, 14f, 10.5f, 1);
        var m = w.Spawn("fv", 0, 12.5f, 10.5f, 1);
        var engineer = w.Spawn("engineer", 0, 12.5f, 12.25f, 1);
        m.ConfigureIfv(false);
        w.Update(Step);
        ReplaceFront(w);
        m.ConfigureIfv(true);
        engineer.EnterTransport(m);
        m.Cargo.Add(engineer);
        m.RefreshIfvMode();
        a.TakeDamage(a.MaxHp * .6f);
        b.TakeDamage(b.MaxHp * .6f);
        float before = a.Hp;
        t.Check(m.CanRepair(a) && m.CanRepair(b) && before == b.Hp, "换页后工程师上车切换为维修臂");
        for (int step = 0; step < 6 && a.Hp == before && b.Hp == before; step++) w.Update(Step);
        t.Check(a.Hp == before && b.Hp > before, "等距自动维修按原列表顺序选后者");
        b.Heal(b.MaxHp);
        int wait = (int)MathF.Ceiling(m.AttackCooldown / Step) + 12;
        for (int step = 0; step < wait && a.Hp == before; step++) w.Update(Step);
        t.Check(a.Hp > before && b.Hp == b.MaxHp, "目标修满后其余受损车辆仍可自动维修");
    }


    private static void NeutralAndRespawn(TestRunner t)
    {
        var world = Prepare(63);
        world.FillTerrain(0, 0, 80, 40, TerrainType.Water);
        string type = OriginalUnits.Active!.FindCode("NXREDFOX")!.Type;
        var fox = world.SpawnProfile(type, GameWorld.NeutralOwner, 19.25f, 62.25f, 1);
        var ship = world.Spawn("dest", 0, 15.5f, 15.5f, 1);
        var child = world.Units.Single(u => u.HomeCarrierId == ship.Id);
        var backup = world.Spawn("dest", 0, 62.5f, 18.5f, 1);
        var sub = world.Spawn("sub", 1, 18.5f, 15.5f, 1);
        ship.IsInvulnerable = backup.IsInvulnerable = sub.IsInvulnerable = true;
        world.Update(Step);
        var roster = world.Units.ToArray();
        world.ClearUnits(GameWorld.NeutralOwner);
        t.Check(world.NeutralInfantry.Contains(fox) && !world.Units.Contains(fox),
            "中立动物在独立列表，清理作战单位不移动动物");
        world.RemoveNeutralInfantry(fox);
        var next = world.SpawnProfile(type, GameWorld.NeutralOwner, 20.25f, 62.25f, 1);
        t.Check(next.Id != fox.Id && next.IsWildlife && world.Units.SequenceEqual(roster),
            "中立动物换员不移动作战槽位");
        world.OrderAttack(new[] { ship }, sub);
        t.Check(!world.HiddenInWater(sub, 0) && child.Target == sub, "换动物后原声呐和步外反潜命令仍生效");
        world.ClearUnits(1);
        var rule = UnitRules.Get(ship.Type)!;
        float saved = rule.SpawnRegenSeconds;
        try
        {
            rule.SpawnRegenSeconds = 1;
            child.TakeDamage(child.MaxHp * 2);
            t.Check(child.IsDead, "子机受到致命伤害进入阵亡流程");
            for (int i = 0; i < 30; i++) world.Update(Step);
            int Active(Unit parent) => world.Units.Count(u => u.HomeCarrierId == parent.Id && u.IsSpawned && !u.IsDead);
            t.Check(Active(ship) == 0 && Active(backup) == 1, "补员冷却期间其他母舰的子机不被挪用");
            for (int i = 0; i < 60; i++) world.Update(Step);
            t.Check(Active(ship) == 1 && Active(backup) == 1 &&
                world.Units.Any(u => u.IsSpawned && u.HomeCarrierId == ship.Id && !u.IsDead && u != child),
                "跨页补员只为失去子机的母舰补一架");
        }
        finally { rule.SpawnRegenSeconds = saved; }
    }

    private static void CrowdedBucket(TestRunner t)
    {
        var w = Prepare(0);
        var tank = w.Spawn("gtnk", 0, 18.5f, 18.5f, 1);
        for (int i = 0; i < 70; i++) w.Spawn("gi", 0, 16.25f, 16.25f, 1);
        var victim = w.Spawn("gi", 1, tank.X, tank.Y, 1);
        w.Update(Step);
        t.Check(victim.IsDead && victim.CrushKilled && !tank.IsDead,
            "同一空间桶第 64 个位置以后的步兵仍参与碾压判定");
    }


    private static void BatchBoundary(TestRunner t)
    {
        var w = new GameWorld(255, 253) { TrackOutcome = false, EnemyAi = null };
        for (int i = 0; i < 8190; i++)
            w.Spawn("gtnk", i == 0 ? 2 : 0, 8.5f + (i % 110) * 2, 45.5f + (i / 110) * 2, 1);
        var host = w.Spawn("gtnk", 0, 16.5f, 10.5f, 1);
        w.Update(Step);
        t.Check(w.Units.Count == 8191 && w.HasVehicleAt(16, 10), "低于分段门槛时登记末端单位");
        var rider = w.Spawn("gi", 0, 14.25f, 10.25f, 1);
        host.SetBodyAngle(.57f);
        w.Update(Step);
        t.Check(w.Units.Count == 8192 && w.HasInfantryInBigCell(14, 10), "达到分段门槛时登记新加入的步兵");
        w.Spawn("gtnk", 0, 21.5f, 10.5f, 1);
        w.Update(Step);
        w.ClearUnits(2);
        var next = w.Spawn("gtnk", 0, 33.5f, 10.5f, 1);
        rider.SetOwner(1);
        rider.SetPosition(next.X, next.Y);
        w.Update(Step);
        t.Check(next.Id > host.Id && !next.IsDead && rider.IsDead && rider.CrushKilled &&
            w.HasVehicleAt(33, 10) && !w.HasInfantryInBigCell(33, 10),
            "8193 个槽位等量补员后最后一个分段仍参与跨段碾压");
    }

    private static void SightProjection(TestRunner t)
    {
        var w = Prepare(0);
        var units = new[] { w.Spawn("gtnk", 0, .5f, .5f, 1), w.Spawn("gtnk", 0, 79.5f, 79.5f, 1),
            w.Spawn("gtnk", 0, 40.5f, 31.5f, 1), w.Spawn("gtnk", 0, 20.25f, 17.625f, 1) };
        var rule = UnitRules.Get(units[0].ProfileType)!;
        float original = rule.Sight;
        try
        {
            // 同一帧改规则、切观察者，包含边界恰好在圆上的单元、连续半径和大半径回退。
            foreach (float sight in new[] { 0f, .5f, 1f, 1.4142135f, MathF.BitDecrement(5), 5f, 5.125f, 129f }
                .Concat(Enumerable.Range(0, 36).Select(i => 1 + i * .125f)))
            {
                rule.Sight = sight;
                units[1].CameraUntil = 1;
                units[1].CameraSight = 7;
                units[2].SetOwner(sight > 3 ? 0 : 1);
                w.Fog.ForgetExploration();
                w.Fog.Recompute(w, 0);
                bool same = true;
                var radii = units.Select(u => Math.Max(u.CameraUntil > w.MatchSeconds ? u.CameraSight : 0,
                    w.WeatherAt(u.X, u.Y).UnitSight(u.PromotedSight(FogOfWar.SightRadiusForUnit(u.ProfileType))))).ToArray();
                for (int y = 0; y < w.Height && same; y++)
                for (int x = 0; x < w.Width; x++)
                {
                    bool visible = false;
                    for (int i = 0; i < units.Length; i++)
                    {
                        var u = units[i];
                        float dx = x + .5f - u.X, dy = y + .5f - u.Y;
                        visible |= u.Owner == 0 && dx * dx + dy * dy <= radii[i] * radii[i];
                    }
                    if (w.Fog.IsVisible(x, y) != visible) { same = false; break; }
                }
                t.Check(same, $"视野逐格等于闭圆参考实现，半径 {sight}");
            }
        }
        finally { rule.Sight = original; }
    }
}
#endif