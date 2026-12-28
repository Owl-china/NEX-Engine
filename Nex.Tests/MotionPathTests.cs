#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class MotionPathTests
{
    internal static void Run(TestRunner t)
    {
        MotionPaths.Reset();
        try
        {
            CheckRules(t);
            CheckTiming(t);
            CheckGeometry(t);
            CheckSpeed(t);
        }
        finally { MotionPaths.Reset(); }
    }

    private static readonly MotionFrame Frame = new(new(8,0,0), new(-2,0,0), 0, MathF.PI/2);
    private static void Apply(string ini) => MotionPaths.Apply(UnitRules.ParseSections(ini));
    private static MotionPath Path(string id, float duration = 1, int index = 0, int count = 1) =>
        new(MotionPaths.Get(id)!, Vector3.Zero, Frame, duration, index, count);

    private static void CheckRules(TestRunner t)
    {
        Apply("""
            [Layer]
            Motion.Mode=MoveTo
            Motion.MoveTo=3,0,0
            Motion.Duration=.5
            Motion.Next=Later
            [LoopA]
            Motion.Mode=Circle
            Motion.Origin.UseVector=LoopB
            [LoopB]
            Motion.Mode=Freeze
            Motion.Next=loopa
            [Bad]
            Motion.Mode=Speed
            Motion.Speed=NaN
            [Other]
            Motion.Mode=ReachTarget
            Motion.ArcHeight=1
            """);
        t.Check(MotionPaths.Get("layer") == null && MotionPaths.Get("LoopA") == null &&
                MotionPaths.Get("LOOPB") == null && MotionPaths.Get("Bad") == null,
            "未定义引用、跨 Next 与圆心的环和非有限数值单独失效");
        var original = Path("Other");
        Apply("""
            [LAYER]
            motion.fraction=.25
            [Later]
            Motion.Mode=Freeze
            Motion.LandingSearch=4
            [Other]
            Motion.ArcHeight=3
            """);
        var changed = Path("other");
        original.Step(.5f, Frame);
        changed.Step(.5f, Frame);
        t.EqualFloat(1, original.Position.Z, "已生成的轨迹保留旧参数");
        t.EqualFloat(3, changed.Position.Z, "覆盖层只改一项也可更新新实例");
        var layer = Path("Layer");
        layer.Step(.6f, Frame);
        t.EqualFloat(.75f, layer.Position.X, "后置引用修复生效，比例覆盖绝对时长，冻结保持段首位置");
        t.Equal(4, MotionPaths.Get("Later")!.LandingSearch, "单位落地搜索半径来自同一段配置");
        string graph = "";
        for (int i = 0; i < 34; i++)
            graph += $"[Depth{i}]\nMotion.Mode=Freeze\n" + (i == 33 ? "" : $"Motion.Next=Depth{i+1}\n");
        Apply(graph);
        t.Check(MotionPaths.Get("Depth0") == null && MotionPaths.Get("Depth2") != null,
            "超长引用链只拒绝过长的根，保留可用子段");
    }

    private static void CheckTiming(TestRunner t)
    {
        Apply("""
            [Lift]
            Motion.Mode=MoveTo
            Motion.MoveTo=0,0,8
            Motion.Fraction=.25
            Motion.Next=Hold
            [Hold]
            Motion.Mode=Freeze
            Motion.Duration=.25
            Motion.Next=Dive
            [Dive]
            Motion.Mode=ReachTarget
            Motion.SyncFacing3D=no
            [Locked]
            Motion.Mode=ReachTarget
            Motion.OriginNoUpdate=yes
            Motion.SyncFacing=no
            [Push]
            Motion.Mode=MoveTo
            Motion.Basis=FromSource
            Motion.MoveTo=6,0,0
            [Pull]
            Motion.Mode=ReachTarget
            Motion.Origin=Source
            """);
        var lift = Path("Lift");
        t.Check(lift.Direction == Vector3.UnitZ && lift.SyncFacing3D, "垂直发射首帧有有效三维方向");
        lift.Step(.75f, Frame);
        t.Check(lift.Position == new Vector3(4,0,1) && !lift.SyncFacing3D && lift.SyncFacing,
            "单次大步跨过发射和悬停段，剩余时间用于俯冲");
        var moving = Frame with {Target = new(10,4,3)};
        lift.Step(.5f, moving);
        t.Check(lift.Finished && lift.ReachedTarget && lift.Position == moving.Target,
            "正时长追踪精确抵达最新三维目标");
        var locked = Path("Locked");
        locked.Step(1, moving);
        t.Check(locked.Position == Frame.Target && !locked.SyncFacing && !locked.SyncFacing3D,
            "锁定段首目标并关闭同步");
        var push = Path("Push", -1);
        push.Step(.25f, Frame);
        t.Check(push.Position == new Vector3(1.5f,0,0) && !push.Finished, "击退沿来源指向受击者，无限段可持续");
        var pull = Path("Pull");
        pull.Step(1, Frame);
        t.Check(pull.Position == Frame.Source, "拉回来源");
    }

    private static void CheckGeometry(TestRunner t)
    {
        Apply("""
            [Pair]
            Motion.Mode=ReachTarget
            Motion.Spread=.8
            Motion.ArcHeight=2
            Motion.ArcPeakPercent=25
            [Spline]
            Motion.Mode=Bezier
            Motion.Control1=0,0,4
            Motion.Control2=0,0,4
            [Helix]
            Motion.Mode=ReachTarget
            Motion.CircleRadius=.75
            Motion.CircleAngle=720
            Motion.NormalVector=1,0,0
            [Orbit]
            Motion.Mode=Circle
            Motion.Origin.UseVector=Guide
            Motion.CircleRadius=1
            Motion.CircleAngle=360
            Motion.Basis=World
            [Guide]
            Motion.Mode=MoveTo
            Motion.MoveTo=2,0,0
            Motion.Duration=.5
            [Aim]
            Motion.Mode=ReachTarget
            Motion.Basis=Turret
            Motion.TargetFLH=1,0,2
            """);
        var first = Path("Pair", 1, 0, 2);
        var second = Path("Pair", 1, 1, 2);
        first.Step(.25f, Frame);
        t.EqualFloat(2, first.Position.Z, "弧顶在指定百分比");
        first.Step(.25f, Frame);
        second.Step(.5f, Frame);
        t.EqualFloat(1.6f, second.Position.Y - first.Position.Y, "双发镜像展开");
        first.Step(.5f, Frame);
        second.Step(.5f, Frame);
        t.Check(first.Position == second.Position && first.Position == Frame.Target, "双发收束同一落点");
        var bezier = Path("Spline");
        bezier.Step(.5f, Frame);
        t.EqualFloat(3, bezier.Position.Z, "三次贝塞尔使用相对起终点的控制向量");
        t.Check(bezier.Direction.X > .999f, "贝塞尔中点沿曲线切线而非整步位移定向");
        var helix = Path("Helix");
        helix.Step(.5f, Frame);
        t.EqualFloat(.75f, helix.Position.Y, "螺旋绕前进轴旋转");
        helix.Step(.5f, Frame);
        t.Check(helix.Position == Frame.Target && helix.ReachedTarget, "螺旋末端半径收束");
        var orbit = Path("Orbit");
        orbit.Step(.75f, Frame);
        t.Check(Vector3.Distance(orbit.Position, new(1,-1,0)) < .0001f && !orbit.Finished,
            "虚拟圆心结束后停在终点，外圈继续独立运动");
        var aim = Path("Aim");
        aim.Step(1, Frame);
        t.Check(Vector3.Distance(aim.Position, new(8,1,2)) < .0001f, "目标偏移使用炮塔弧度及格坐标");
    }

    private static void CheckSpeed(TestRunner t)
    {
        Apply("""
            [Accelerate]
            Motion.Mode=Speed
            Motion.Speed=2
            Motion.Acceleration=4
            [Turn]
            Motion.Mode=Speed
            Motion.Speed=2
            Motion.MaxTurnRate=90
            [Fast]
            Motion.Mode=Speed
            Motion.Speed=16
            Motion.Next=Push
            """);
        var a = Path("Accelerate", 3);
        var b = Path("Accelerate", 3);
        a.Step(1, Frame);
        for (int i = 0; i < 10; i++) b.Step(.1f, Frame);
        t.EqualFloat(4, a.Position.X, "速度按秒积分加速度");
        t.EqualFloat(a.Position.X, b.Position.X, "静止目标的加速直线与步长无关");
        a.Step(1, Frame);
        t.Check(a.Finished && a.ReachedTarget && a.Position == Frame.Target, "速度到达不会穿过目标");
        var turn = Path("Turn");
        turn.Step(.5f, Frame with { Target = -Frame.Target });
        t.EqualFloat(MathF.Sqrt(.5f), turn.Direction.X, "反向追踪也遵守每秒最大转角");
        turn.Step(.5f, Frame);
        t.Check(turn.Finished && !turn.ReachedTarget, "限时到期与到达目标分开判断");
        var fast = Path("Fast");
        fast.Step(.75f, Frame);
        t.EqualFloat(9.5f, fast.Position.X, "提前命中只消耗实际飞行时间，余额转入后段");
    }
}
#endif
