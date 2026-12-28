#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class UnitMotionTests
{
    private static void Advance(GameWorld w, int frames)
    {
        for (int i = 0; i < frames; i++) w.Update(1f / 60);
    }

    public static void Run(TestRunner t)
    {
        MotionPaths.Reset();
        try
        {
            MotionPaths.Apply(UnitRules.ParseSections("""
                [Jump]
                Motion.Mode=ReachTarget
                Motion.ArcHeight=2
                Motion.LandingSearch=2
                [Push]
                Motion.Mode=MoveTo
                Motion.Basis=FromSource
                Motion.MoveTo=8,0,0
                [Pull]
                Motion.Mode=MoveTo
                Motion.Basis=FromSource
                Motion.MoveTo=-4,0,0
                [Hold]
                Motion.Mode=Freeze
                Motion.Duration=2
                """));

            var w = new GameWorld(32, 32);
            var u = w.Spawn("gtnk", 0, 4.5f, 8.5f, 2, 400);
            var carrier = w.Spawn("gtnk", 0, 4.5f, 18.5f, 2, 400);
            carrier.ConfigureTransport(false, 10);
            u.ConfigureDeployment(8, 10, 1);
            Vector3 goal = new(12.5f, 8.5f, 0);
            w.FillTerrain(8, 8, 1, 1, TerrainType.Rock);
            t.Check(!w.TryStartMotion(u, "missing", goal, null, 1, true) &&
                w.TryStartMotion(u, "Jump", goal, null, 1, true) &&
                !w.TryStartMotion(u, "Hold", default, null, 1, false),
                "缺失轨迹和重入不会修改当前动作");
            u.Deploy();
            w.OrderMove(u, 20, 20);
            Advance(w, 15);
            t.Check(u.InMotion && u.Suspended && u.ExternallyLifted && !u.LiftedByVortex &&
                !u.IsDeployTransactional && !carrier.CanCarry(u) && u.RenderVortexPose(1).Pitch > 0,
                "跳跃独占移动与姿态，禁止部署和装载");
            Advance(w, 15);
            t.Check(Math.Abs(u.X - 8.5f) < .01f && Math.Abs(u.MotionHeight - 2) < .01f &&
                Math.Abs(u.RenderWindHeight(1) - 60) < .1f && !w.HasVehicleAt(8, 8),
                "跳过岩墙时释放占格，逻辑高度两格对应投影 60 像素");
            Advance(w, 31);
            t.Check(!u.InMotion && !u.Suspended && !u.ExternallyLifted && w.HasVehicleAt(12, 8) &&
                u.RenderWindHeight(1) == 0 && u.RenderVortexPose(1) == default && carrier.CanCarry(u),
                "抵达后回正，恢复占格和正常控制");

            var source = w.Spawn("gtnk", 0, 5.5f, 15.5f, 2, 400);
            var victim = w.Spawn("gtnk", 0, 9.5f, 15.5f, 2, 400);
            w.TryStartMotion(victim, "Push", default, source, .5f, false);
            Advance(w, 15);
            t.Check(victim.InMotion && !victim.ExternallyLifted && w.HasVehicleAt(11, 15),
                "地面击退始终保留车辆占格");
            Advance(w, 16);
            float x = victim.X;
            w.TryStartMotion(victim, "Pull", default, source, .5f, false);
            Advance(w, 31);
            t.Check(Math.Abs(x - 13.5f) < .01f && Math.Abs(victim.X - 11.5f) < .01f,
                "来源坐标系支持反向牵引");
            w.FillTerrain(13, 15, 1, 1, TerrainType.Rock);
            w.TryStartMotion(victim, "Jump", new(19.5f, 15.5f, 0), null, .01f, false);
            Advance(w, 1);
            t.Check(!victim.InMotion && victim.X < 13 && victim.X > 11.5f,
                "单帧跨多格在墙前停下");
            w.TryStartMotion(victim, "Jump", new(13.5f, 15.5f, 0), null, .2f, true);
            Advance(w, 13);
            t.Check(!victim.InMotion && w.IsPassable((int)victim.X, (int)victim.Y) &&
                w.HasVehicleAt((int)victim.X, (int)victim.Y), "空中抛落点被挡时改落合法地面");

            w.TryStartMotion(u, "Jump", goal, null, 1, true);
            Advance(w, 5);
            t.Check(w.CancelMotion(u) && w.TryStartMotion(u, "Hold", default, null, .25f, false),
                "中止后同帧可启动另一条路径");
            Advance(w, 16);
            t.Check(!u.InMotion && !u.Suspended, "总时限可截断较长的冻结段");
            w.TryStartMotion(u, "Jump", goal, null, 1, true);
            Advance(w, 5);
            u.TakeDamage(1000);
            Advance(w, 2);
            t.Check(u.IsDead && !u.InMotion && !u.ExternallyLifted && !u.Suspended,
                "离地死亡释放控制且不会重新占格");
        }
        finally { MotionPaths.Reset(); }
    }
}
#endif
