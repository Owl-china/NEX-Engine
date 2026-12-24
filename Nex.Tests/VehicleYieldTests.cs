#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;

internal static class VehicleYieldTests
{
    public static void Run(TestRunner t)
    {
        CheckExit(t, "gtnk", 1, 12, 0);
        CheckExit(t, "gtnk", 2, 12, 0);
        CheckExit(t, "htnk", 2, -10, 10);
        CheckExit(t, "htnk", 3, 0, -12);
        CheckProtected(t);
        CheckOverride(t);
        CheckAlternative(t);
        CheckCancelled(t);
    }

    private static (GameWorld World, Unit Mover, List<(Unit U, float X, float Y)> Others)
        Square(string type, int r)
    {
        var world = new GameWorld(40, 40);
        var mover = world.Spawn(type, Scenario.PlayerOwner, 16.5f, 16.5f, 3f);
        var others = new List<(Unit, float, float)>();
        for (int x = -r; x <= r; x++)
        for (int y = -r; y <= r; y++)
        {
            if (x == 0 && y == 0) continue;
            var u = world.Spawn(type, mover.Owner, mover.X + x, mover.Y + y, 3f);
            others.Add((u, u.X, u.Y));
        }
        return (world, mover, others);
    }

    private static bool At(Unit u, float x, float y) =>
        MathF.Abs(u.X - x) + MathF.Abs(u.Y - y) < 0.02f;

    private static void CheckExit(TestRunner t, string type, int r, int dx, int dy)
    {
        var (world, mover, others) = Square(type, r);
        var label = $"{type} {2*r+1}×{2*r+1} 出阵 ({dx},{dy})";
        world.OrderMove(mover, mover.X + dx, mover.Y + dy);
        bool movedAside = false, continuous = true;
        var previous = others.ConvertAll(p => (p.X, p.Y));
        for (int i = 0; i < 400; i++)
        {
            world.Update(0.05f);
            for (int j = 0; j < others.Count; j++)
            {
                var (u, x, y) = others[j];
                movedAside |= !At(u, x, y);
                var old = previous[j];
                previous[j] = (u.X, u.Y);
                float a = u.X - old.X, b = u.Y - old.Y;
                continuous &= a*a + b*b <= u.Speed * u.Speed * 0.0025f + 0.0001f;
            }
        }
        t.Check(mover.State == UnitState.Idle && At(mover, 16.5f + dx, 16.5f + dy), label + " 到达原目标");
        t.Check(movedAside && continuous, label + " 友车正常行驶让路");
        t.Check(others.TrueForAll(p => p.U.State == UnitState.Idle && p.U.Yielding == null &&
            At(p.U, p.X, p.Y)), label + " 所有友车归位");
    }

    private static void CheckProtected(TestRunner t)
    {
        var (world, mover, others) = Square("gtnk", 1);
        var front = others.Find(p => p.X == 17.5f && p.Y == 16.5f).U;
        world.OrderStop(front);
        world.OrderMove(mover, 28.5f, 16.5f);
        bool held = true;
        for (int i = 0; i < 100; i++)
        {
            world.Update(0.05f);
            held &= At(front, 17.5f, 16.5f) && front.Yielding == null;
        }
        t.Check(held, "玩家停止的车辆不被调走");
        front.ConfigureDeployment(5, 10, 1);
        front.Deploy();
        for (int i = 0; i < 100; i++) world.Update(0.05f);
        t.Check(front.IsDeployed && At(front, 17.5f, 16.5f), "已部署车辆不参与让路");
    }

    private static void CheckOverride(TestRunner t)
    {
        var (world, mover, others) = Square("gtnk", 1);
        world.OrderMove(mover, 28.5f, 16.5f);
        for (int i = 0; i < 100; i++)
        {
            world.Update(0.05f);
            foreach (var (u, x, y) in others)
            {
                if (u.Yielding == null || MathF.Abs(u.Y - 16.5f) < 1.2f) continue;
                float target = u.Y > y ? 25.5f : 7.5f;
                world.OrderMove(u, x, target);
                for (int j = 0; j < 220; j++) world.Update(0.05f);
                t.Check(u.Yielding == null && At(u, x, target), "让路中改令后不被拉回");
                return;
            }
        }
        t.Fail("未能触发让路中改令");
    }

    private static void CheckAlternative(TestRunner t)
    {
        var (world, mover, others) = Square("gtnk", 1);
        world.FillTerrain(17, 18, 1, 1, TerrainType.Rock);
        world.OrderMove(mover, 28.5f, 16.5f);
        bool otherSide = false;
        for (int i = 0; i < 240; i++)
        {
            world.Update(0.05f);
            otherSide |= others.Exists(p => p.U.Y < 15.4f);
        }
        t.Check(otherSide && At(mover, 28.5f, 16.5f), "一侧被岩石挡住时从另一侧让路");
    }

    private static void CheckCancelled(TestRunner t)
    {
        var (world, mover, others) = Square("gtnk", 2);
        world.OrderMove(mover, 28.5f, 16.5f);
        for (int i = 0; i < 100; i++)
        {
            world.Update(0.05f);
            if (!others.Exists(p => p.U.Yielding != null)) continue;
            mover.TakeDamage(1000000f);
            for (int j = 0; j < 260; j++) world.Update(0.05f);
            t.Check(mover.IsDead && others.TrueForAll(p => p.U.Yielding == null &&
                At(p.U, p.X, p.Y)), "请求车辆被摧毁后，友车结束等待并归位");
            return;
        }
        t.Fail("未能触发出阵途中摧毁测试");
    }
}
#endif
