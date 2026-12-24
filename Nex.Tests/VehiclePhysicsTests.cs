using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 载具物理设定：Size 是运输占位，Weight 是吨位；大威力爆炸先让车体倾斜，
/// 冲击超过阈值直接把载具掀翻、当场死亡，重车更难翻。
/// </summary>
internal static class VehiclePhysicsTests
{
    public static void Run(TestRunner t)
    {
        RulesExposeSizeAndWeight(t);
        BlastTiltsVehicle(t);
        BlastFlipsLightVehicle(t);
        VolleyPreservesSplashAndOrder(t);
    }

    private static void VolleyPreservesSplashAndOrder(TestRunner t)
    {
        // Run the same impact with and without enough in-flight rounds for spatial indexing.
        static GameWorld Simulate(int extra)
        {
            var world = new GameWorld(64, 64);
            for (int i = 0; i < 144; i++)
                world.Spawn("gtnk", Scenario.PlayerOwner, 1.5f + i % 12 * 2, 1.5f + i / 12 * 2, 2f);

            var shells = (System.Collections.Generic.ICollection<Shell>)world.Shells;
            var rule = new WarheadRule { CellSpread = 4f };
            for (int i = 0; i < extra; i++)
                shells.Add(new Shell(30 + i, 32, 1f, 2f, null));
            shells.Add(new Shell(7.99f, 8f, 20f, .01f, null, warhead: rule));
            shells.Add(new Shell(42, 32, 1f, 2f, null));
            shells.Add(new Shell(.5f, .5f, 12f, .01f, null, warhead: rule));
            shells.Add(new Shell(43, 32, 1f, 2f, null));
            world.Update(.05f);
            return world;
        }

        var single = Simulate(0);
        var volley = Simulate(6);
        bool same = single.Units.Count == volley.Units.Count;
        for (int i = 0; same && i < single.Units.Count; i++)
            same = single.Units[i].Hp == volley.Units[i].Hp && single.Units[i].Tilt == volley.Units[i].Tilt;
        t.Check(same && volley.Units[0].Hp < volley.Units[0].MaxHp, "地图边缘与跨格溅射和逐个检查结果相同");
        t.Check(volley.Shells.Count == 8 && volley.Shells[6].StartX == 42 && volley.Shells[7].StartX == 43,
            "同帧命中后在途炮弹保持原顺序");
    }

    private static void RulesExposeSizeAndWeight(TestRunner t)
    {
        var gtnk = UnitRules.Get("gtnk");
        t.Check(gtnk is not null && gtnk.Size == 3, "灰熊的运输占位是 3");
        t.EqualFloat(3.5f, gtnk?.Weight ?? 0f, "灰熊吨位 3.5");
        t.EqualFloat(Unit.DefaultFireShake, gtnk?.FireShake ?? 0f, "开火抖动默认幅度");

        var robo = UnitRules.Get("robo");
        t.Check(robo is not null && robo.Weight < 3.5f, "机器人坦克比灰熊轻");
    }

    private static void BlastTiltsVehicle(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);

        // 55 点伤害 ÷ 3.5 吨 ≈ 15.7：不到掀翻阈值，只是歪一下
        tank.ApplyBlast(55f, 4.5f, 5.5f);
        t.Check(tank.Tilt > 0f && tank.Tilt < 1f, "大威力爆炸让车体歪一下");
        t.Check(!tank.IsDead, "没到阈值不会翻车");

        for (var i = 0; i < 60; i++)
            world.Update(0.05f);

        t.EqualFloat(0f, tank.Tilt, "倾斜随时间回正");
    }

    private static void BlastFlipsLightVehicle(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var fragile = world.Spawn("fv", Scenario.PlayerOwner, 5.5f, 5.5f, 2f);
        var heavy = world.Spawn("bfort", Scenario.PlayerOwner, 8.5f, 5.5f, 2f);

        // 2 吨的多功能车挨 200 点溅射（冲击 100）远超阈值；9 吨的堡垒同冲击扛得住
        fragile.ApplyBlast(200f, 4.5f, 5.5f);
        heavy.ApplyBlast(200f, 4.5f, 5.5f);

        t.Check(fragile.IsFlipped, "轻车被爆炸掀翻");
        t.Check(fragile.IsDead, "掀翻的载具当场死亡");
        t.Check(!heavy.IsFlipped, "重型载具扛得住同样的冲击");
    }
}
