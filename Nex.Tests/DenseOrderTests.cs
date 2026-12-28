#if NEX_BETA
using Nex.Core;

namespace Nex.Tests;

internal static class DenseOrderTests
{
    internal static void Run(TestRunner t)
    {
        // 同格四个小格、混合占用、重建清空和边界不能串位。
        var cells = new GameWorld(250, 250);
        for (int i = 0; i < 4; i++)
        {
            int sx = i & 1, sy = i >> 1;
            cells.Spawn("gi", 0, 88.25f + sx * .5f, 89.25f + sy * .5f, 1);
            bool ok = cells.HasUnitAt(88, 89) && cells.HasInfantryInBigCell(88, 89)
                && !cells.HasVehicleAt(88, 89);
            for (int j = 0; j < 4; j++)
                ok &= cells.HasInfantryAtSubCell(176 + (j & 1), 178 + (j >> 1)) == (j <= i);
            t.Check(ok, $"步兵小格 {i} 独立登记");
        }
        var tank = cells.Spawn("gtnk", 1, 88.5f, 89.5f, 1);
        t.Check(cells.HasVehicleAt(88, 89) && cells.HasInfantryInBigCell(88, 89)
            && !cells.HasInfantryAtSubCell(-1, 178) && !cells.HasInfantryAtSubCell(500, 178),
            "混合同格和小格边界");
        cells.ClearUnits(0);
        cells.Update(Nex.Engine.BattleClock.Step);
        t.Check(cells.HasVehicleAt(88, 89) && !cells.HasInfantryInBigCell(88, 89)
            && cells.HasUnitAt(88, 89), "清除步兵后保留载具占地");
        cells.ClearUnits(1);
        cells.Update(Nex.Engine.BattleClock.Step);
        t.Check(!cells.HasUnitAt(88, 89) && !cells.HasVehicleAt(88, 89), "重建清除旧占地");

        var media = new AlliedPresentation();
        media.Apply(new() { ["AlliedPresentation"] = new() { ["Enabled"] = "yes", ["SwimTypes"] = "GTNK" } });
        t.Check(tank.HasSwimCue(media.SwimTypes), "游泳音效类型忽略大小写");
        media.Apply(new() { ["AlliedPresentation"] = new() { ["SwimTypes"] = "gi" } });
        t.Check(!tank.HasSwimCue(media.SwimTypes), "重载音效规则后取消旧类型");
        media.Apply(new() { ["AlliedPresentation"] = new() { ["Enabled"] = "no" } });
        t.Check(media.SwimTypes == null && !tank.HasSwimCue(media.SwimTypes), "关闭表现配置后清空类型缓存");

        var w = new GameWorld(250, 250);
        var p = new Pathfinder(w);
        w.FillTerrain(125, 0, 1, 250, TerrainType.Rock);
        t.Check(p.FindPath(120, 121, 130, 121) == null, "岩墙断开两片区域");
        t.Check(p.FindPath(120, 122, 130, 122) == null, "复用连通区域仍拒绝穿墙");
        t.Check(p.FindPath(125, 122, 130, 122) != null, "障碍中的起点仍能走出");
        w.FillTerrain(125, 122, 1, 1, TerrainType.Clear);
        t.Check(p.FindPath(120, 122, 130, 122) != null, "地形开口自动作废旧分区");
        var guard = w.Spawn("gi", 1, 125.25f, 122.25f, 2);
        t.Check(p.FindPath(120, 122, 130, 122) == null && p.FindPath(120, 121, 130, 121) == null,
            "步兵封路参与车辆连通性判断");
        guard.SetPosition(130.25f, 130.25f);
        w.Update(Nex.Engine.BattleClock.Step);
        t.Check(p.FindPath(120, 122, 130, 122) != null, "步兵离开后恢复可通行");

        var a = w.Spawn("gi", 0, 10.25f, 10.25f, 2);
        var b = w.Spawn("gi", 0, 11.25f, 10.25f, 2);
        w.OrderMove(a, 15.25f, 10.25f);
        w.OrderMove(b, 15.25f, 10.25f);
        t.Check((a.GoalX, a.GoalY) != (b.GoalX, b.GoalY), "连续下令不争抢同一小格");
        a.Stop();
        w.OrderMove(b, 15.25f, 10.25f);
        t.Check((b.GoalX, b.GoalY) == (15.25f, 10.25f), "停止后立刻释放目标格");
        w.ClearUnits(0);
        var c = w.Spawn("gi", 0, 9.25f, 10.25f, 2);
        w.OrderMove(c, 15.25f, 10.25f);
        b.Stop();
        var d = w.Spawn("gi", 0, 12.25f, 10.25f, 2);
        w.OrderMove(d, 15.25f, 10.25f);
        t.Check((c.GoalX, c.GoalY) != (d.GoalX, d.GoalY), "移除单位的通知不会污染新预约");

        var sky = new GameWorld(250, 250);
        var seeker = sky.Spawn(ProductCatalog.IntruderType, 0, 120, 120, 0);
        var first = sky.Spawn(ProductCatalog.IntruderType, 1, 126, 120, 0);
        var second = sky.Spawn(ProductCatalog.IntruderType, 1, 114, 120, 0);
        seeker.TakeOff();
        first.TakeOff();
        second.TakeOff();
        for (int i = 0; i < 5; i++) sky.Update(.05f);
        t.Check(seeker.Target == first, "跨格等距接敌保留最先生成的目标");
    }
}
#endif

