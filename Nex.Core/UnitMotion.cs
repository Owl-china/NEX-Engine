#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

// 运动轨迹只负责给出期望位置。单位端保留地形、落点、占格与临时控制权。
internal sealed class UnitMotion(Unit host, MotionPath path, MotionFrame frame, Unit? source,
    bool airborne, int landingSearch, float duration, float cellPixels)
{
    // Only a non-exclusive, in-flight field needs to query the world during Unit.Update.
    internal GameWorld? FlightWorld { get; init; }
    internal bool SweepField { get; init; }
    internal readonly Unit Host = host;
    internal readonly MotionPath Path = path;
    internal readonly Vector2 Start = new(host.X, host.Y);
    internal readonly bool Airborne = airborne;
    internal readonly int LandingSearch = landingSearch;
    internal readonly float CellPixels = cellPixels;
    internal float Remaining = duration > 0 ? duration : float.PositiveInfinity;
    internal Unit? Source = source;
    internal MotionFrame Frame = frame;
    internal float PreviousHeight, Pitch, PreviousPitch;
}

public sealed partial class Unit
{
    internal UnitMotion? ActiveMotion;
    public bool InMotion => ActiveMotion is { FlightWorld: null } && !IsDead && !IsLoaded;
    public bool InFlightField => ActiveMotion?.FlightWorld != null && !IsDead && !IsLoaded;
    internal void ReleaseFlightField()
    {
        if (ActiveMotion?.FlightWorld != null) ActiveMotion = null;
    }
    internal bool MovementControlled => LiftedByVortex || InMotion;
    public bool ExternallyLifted => (LiftedByVortex && !IsAircraft) || (InMotion && ActiveMotion!.Airborne);

    /// <summary>相对地表的路径高度，单位为格。地面推拉始终返回零。</summary>
    public float MotionHeight => InMotion && ActiveMotion!.Airborne
        ? MathF.Max(0, ActiveMotion.Path.Position.Z) : 0;

    // 现有风柱渲染接口使用 1 倍视图投影像素，游戏逻辑始终使用格。
    private float RenderMotionHeight(float fraction) =>
        InMotion && ActiveMotion!.Airborne
            ? ActiveMotion.CellPixels * float.Lerp(ActiveMotion.PreviousHeight, MotionHeight, Math.Clamp(fraction, 0, 1)) : 0;

    private VortexPose RenderMotionPose(float fraction) =>
        InMotion && ActiveMotion!.Airborne
            ? new(float.Lerp(ActiveMotion.PreviousPitch, ActiveMotion.Pitch, Math.Clamp(fraction, 0, 1)),
                0, 0, 0, 0) : default;
}

public sealed partial class GameWorld
{
    private readonly List<UnitMotion> _unitMotions = new();

    internal Vector3 UnitMotionPosition(Unit unit) =>
        new(unit.X, unit.Y, unit.LiftedByVortex && !unit.IsAircraft ? unit.VortexHeight / Media.CellPixels :
            unit.InMotion ? unit.MotionHeight : unit.Altitude);

    private bool CanStartMotion(Unit unit, bool airborne) =>
        unit != null && !unit.IsDead && !unit.IsLoaded && !unit.Suspended && unit.AcceptsPath(airborne) &&
        !unit.IsSubmerged && !unit.IsDockedOnCarrier && !unit.IsSpawned &&
        !unit.IsDeployed && !unit.IsDeployTransactional && !unit.IsFlipped &&
        FindUnit(unit.Id) == unit;

    // A pilot can take a field offset without handing navigation over to a ground path.
    // This is deliberately separate from IsAirTarget (a stationary parked aircraft is targetable).
    private static bool AcceptsFlightField(Unit u) =>
        u.IsAirborne && !u.IsLoaded && !u.IsDead && !u.Suspended && !u.IsMissileBody &&
        !u.IsLanding && !u.IsManualLanded && !u.IsDockedOnCarrier && !u.IsCrashing &&
        !u.IsDeployTransactional && !u.IsDeployed && !u.IsWildlife;

    /// <summary>坐标与高度用格，duration 为整条路径的时间上限（秒）。飞行中只允许显式授权的力场。</summary>
    public bool TryStartMotion(Unit unit, string path, Vector3 target, Unit? source, float duration, bool airborne)
    {
        if (unit == null || unit.ActiveMotion != null ||
            !float.IsFinite(duration) || duration < 0 || !float.IsFinite(target.X) ||
            !float.IsFinite(target.Y) || !float.IsFinite(target.Z) || MotionPaths.Get(path) is not {} plan)
            return false;

        bool inFlight = unit.IsAircraft || unit.HasJetpack;
        if (inFlight ? !plan.SupportsFlight || !AcceptsFlightField(unit) || FindUnit(unit.Id) != unit
                     : !CanStartMotion(unit, airborne)) return false;

        if (duration == 0)
            for (MotionPlan? segment = plan; segment != null; segment = segment.Next)
                if (segment.Duration <= 0 && segment.Mode is MotionMode.ReachTarget or MotionMode.Bezier)
                    return false;

        var start = new Vector3(unit.X, unit.Y, inFlight ? unit.Altitude : 0);
        if (source != null && FindUnit(source.Id) != source) source = null;
        var frame = new MotionFrame(target, source == null ? start : UnitMotionPosition(source),
            unit.BodyAngle, unit.TurretAngle);
        var trajectory = new MotionPath(plan, start, frame, duration, weight: MotionBindings.WeightFor(unit));
        if (trajectory.Finished || !trajectory.InsideField) return false;
        var motion = new UnitMotion(unit, trajectory, frame, source, airborne, plan.LandingSearch, duration, Media.CellPixels)
        {
            FlightWorld = inFlight ? this : null,
            SweepField = !inFlight && !airborne && plan.ContainsField
        };
        if (inFlight)
        {
            unit.ActiveMotion = motion;
            return true;
        }

        // 使用正常停止流程清理寻路、攻击、复合命令、上车和采矿任务。
        unit.BoardingTransport?.ForgetBoarder(unit);
        OrderStop(unit);
        unit.Slip = default;
        unit.SettlingByWind = null;
        unit.VortexLean = 0;
        unit.ActiveMotion = motion;
        _unitMotions.Add(motion);
        return true;
    }

    /// <summary>提前结束或释放无限时路径，空中单位与正常结束时使用同一个落地流程。</summary>
    public bool CancelMotion(Unit unit)
    {
        if (unit.ActiveMotion is not {} motion || FindUnit(unit.Id) != unit) return false;
        EndUnitMotion(motion);
        return true;
    }

    private void EndUnitMotion(UnitMotion motion)
    {
        var unit = motion.Host;
        unit.ActiveMotion = null;
        if (motion.FlightWorld != null || unit.IsDead || unit.IsLoaded || FindUnit(unit.Id) != unit) return;
        var at = new Vector2(unit.X, unit.Y);
        if (motion.Airborne) at = FindFooting(unit, at, motion.Start, motion.LandingSearch);
        SettleUnit(unit, at);
        // 同一模拟步内，后落地的单位必须能发现先到者。
        if (motion.Airborne) AddUnitToBuckets(unit);
    }

    private void AdvancePath(UnitMotion motion, float dt)
    {
        var unit = motion.Host;
        if (motion.Source is {} source)
        {
            if (source.IsDead || source.IsLoaded || FindUnit(source.Id) != source)
                motion.Source = null; // 丢失来源时保留最后的参考位置。
            else motion.Frame = motion.Frame with { Source = UnitMotionPosition(source) };
        }
        motion.Frame = motion.Frame with { Facing = unit.BodyAngle, Turret = unit.TurretAngle };
        float slice = MathF.Min(dt, motion.Remaining);
        motion.Path.Step(slice, motion.Frame);
        motion.Remaining -= slice;
    }

    // Called after steering and before terrain avoidance / sampling for a potential crash.
    // No ground placement, turn-to-flow, extra waypoint advance or cancellation of the pilot.
    internal float StepFlightField(UnitMotion motion, float dt)
    {
        var u = motion.Host;
        if (!AcceptsFlightField(u) || FindUnit(u.Id) != u)
        {
            u.ReleaseFlightField();
            return 0;
        }
        motion.Path.RebaseField(new(u.X, u.Y, u.Altitude));
        AdvancePath(motion, dt);
        var q = motion.Path.Position;
        if (!float.IsFinite(q.Z) || !Vortex.OnMap(this, new(q.X, q.Y)))
        {
            u.ReleaseFlightField();
            return 0;
        }
        u.SetPosition(q.X, q.Y);
        if (motion.Path.Finished || motion.Remaining <= 1e-6f) u.ReleaseFlightField();
        // Jetpacks have a rule-defined fixed altitude. Negative lift never forces an aircraft to land.
        return !u.HasJetpack && q.Z > u.Altitude ? q.Z : 0;
    }

    private void StepUnitMotions(float dt)
    {
        if (_unitMotions.Count == 0 || !(dt > 0)) return;
        int keep = 0;
        for (int i = 0; i < _unitMotions.Count; i++)
        {
            var motion = _unitMotions[i];
            var unit = motion.Host;
            // 取消后同一帧可接新路径。旧记录不能清掉新状态。
            if (unit.ActiveMotion != motion) continue;
            if (!unit.InMotion || FindUnit(unit.Id) != unit)
            {
                unit.ActiveMotion = null;
                continue;
            }
            motion.PreviousHeight = unit.MotionHeight;
            motion.PreviousPitch = motion.Pitch;
            if (!AdvanceUnitMotion(motion, dt))
                EndUnitMotion(motion);
            else
                _unitMotions[keep++] = motion;
        }
        _unitMotions.RemoveRange(keep, _unitMotions.Count - keep);
    }

    // Validate the arc of a force field, not just the chord connecting the two frame endpoints.
    // The straight segments still go through the existing quarter-cell sweep and corner checks.
    private bool AdvanceUnitMotion(UnitMotion motion, float dt)
    {
        float elapsed = MathF.Min(motion.Remaining, dt);
        int steps = motion.SweepField ? MotionField.IntegrationSteps(elapsed) : 1;
        float slice = elapsed / steps;
        for (int i = 0; i < steps; i++)
        {
            AdvancePath(motion, slice);
            var next = motion.Path.Position;
            if (!float.IsFinite(next.Z) || !MoveAlongPath(motion, new(next.X, next.Y)) ||
                motion.Path.Finished || motion.Remaining <= 1e-6f) return false;
        }
        return true;
    }

    private bool MoveAlongPath(UnitMotion motion, Vector2 destination)
    {
        var unit = motion.Host;
        if (!Vortex.OnMap(this, destination)) return false;
        var path = motion.Path;
        var direction = path.Direction;
        float horizontal = new Vector2(direction.X, direction.Y).Length();
        if (path.SyncFacing && horizontal > 1e-6f)
            unit.SetBodyAngle(MathF.Atan2(direction.Y, direction.X));
        motion.Pitch = motion.Airborne && path.SyncFacing3D
            ? MathF.Atan2(direction.Z, horizontal) : 0;

        if (motion.Airborne)
        {
            unit.SetPosition(destination.X, destination.Y);
            return true;
        }

        // 按与 LineHitsUnit 相同的 1/4 格精度探测单位。地形逐格过边界，封住高速穿墙和斜角。
        var start = new Vector2(unit.X, unit.Y);
        if (start == destination) return true;
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(start, destination) / .25f));
        var finder = PathfinderFor(unit);
        for (int i = 1; i <= steps; i++)
        {
            var q = Vector2.Lerp(start, destination, (float)i / steps);
            if (!finder.ClearFrom(unit, unit.X, unit.Y, q.X, q.Y) ||
                !TryPlaceGroundStep(unit, new(unit.X, unit.Y), q)) return false;
        }
        return true;
    }
}
#endif
