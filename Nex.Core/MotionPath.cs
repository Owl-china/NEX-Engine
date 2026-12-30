#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

/// <summary>World cells, with Z up. Platform headings are in radians.</summary>
public readonly record struct MotionFrame(Vector3 Target, Vector3 Source, float Facing, float Turret);

/// <summary>State of one moving point. Does not change the world or resolve collisions.</summary>
public sealed class MotionPath
{
    public Vector3 Position { get; private set; }
    public Vector3 Direction { get; private set; }
    public bool Finished { get; private set; }
    public bool ReachedTarget { get; private set; }
    public bool SyncFacing => _plan.SyncFacing;
    public bool SyncFacing3D => SyncFacing && _plan.SyncFacing3D;

    private readonly Vector3 _launcher;
    private readonly float _budget, _lane;
    private readonly int _index, _count;
    private MotionPlan _plan;
    private readonly float _weight;
    private float _mobility;
    private Vector3 _fieldVelocity;
    internal bool InsideField => _plan.Field == null || _plan.Field.Contains(Position, Goal(_snapshot, Forward(_snapshot)));

    // Only the aircraft adapter uses this. Navigation supplies the new base each tick.
    internal void RebaseField(Vector3 position) => Position = position;
    private MotionPath? _center;
    private MotionFrame _snapshot;
    private Vector3 _start, _guide, _heading;
    private float _elapsed, _spent, _duration, _traveled;

    public MotionPath(MotionPlan plan, Vector3 start, MotionFrame frame, float duration, int index = 0, int count = 1, float weight = 1)
    {
        _plan = plan;
        _weight = float.IsFinite(weight) ? Math.Clamp(weight, .01f, 10000f) : 1;
        _launcher = Position = start;
        _budget = float.IsFinite(duration) && duration > 0 ? duration : float.PositiveInfinity;
        _count = Math.Max(1, count);
        _index = Math.Clamp(index, 0, _count - 1);
        _lane = _count == 1 ? 0 : 2f * _index / (_count - 1) - 1;
        Direction = Horizontal(frame.Facing);
        Begin(frame);
    }

    private void Begin(MotionFrame frame)
    {
        _snapshot = frame;
        _start = _guide = Position;
        _elapsed = _traveled = 0;
        _duration = _plan.Duration > 0 ? _plan.Duration :
            _plan.Fraction > 0 ? _budget * _plan.Fraction : _budget - _spent;
        if (_duration <= 0 || (!float.IsFinite(_duration) &&
            (_plan.Mode is MotionMode.ReachTarget or MotionMode.Bezier || _plan.Fraction > 0)))
        {
            Finished = true;
            return;
        }
        _center = _plan.Center is { } center ? new(center, Position, frame, _duration, _index, _count, _weight) : null;
        var forward = Forward(frame);
        Vector3 goal = Goal(frame, forward);
        switch (_plan.Mode)
        {
            case MotionMode.Field:
                _mobility = _plan.Field!.Mobility(_weight);
                _fieldVelocity = default;
                break;
            case MotionMode.MoveTo:
                Direction = Unit(Local(_plan.MoveTo, forward), Direction);
                break;
            case MotionMode.Speed:
                _heading = _plan.MaxTurnRate > 0 ? Direction : Unit(goal - Position, forward);
                Direction = _heading;
                break;
            case MotionMode.ReachTarget:
            case MotionMode.Bezier:
                Direction = Tangent(0, goal, forward);
                break;
        }
    }

    public void Step(float dt, MotionFrame frame)
    {
        if (!float.IsFinite(dt)) return;
        // Next and center references have already passed the combined graph limit in MotionPaths.
        while (!Finished && dt > 0)
        {
            float left = _duration - _elapsed;
            float slice = left <= dt + 1e-6f ? left : dt;
            var current = _plan.LockFrame ? _snapshot : frame;
            var forward = Forward(current);
            _center?.Step(slice, current);
            Vector3 goal = Goal(current, forward);
            bool arrived = false;
            if (_plan.Mode == MotionMode.Speed)
                arrived = AdvanceSpeed(ref slice, goal, forward);
            else
                AdvanceTimed(slice, goal, forward);
            _elapsed += slice;
            _spent += slice;
            dt -= slice;
            bool timedOut = slice >= left || _elapsed >= _duration;
            if (!arrived && !timedOut) break;
            if (_plan.Next is not { } next)
            {
                ReachedTarget = arrived || _plan.Mode is MotionMode.ReachTarget or MotionMode.Bezier;
                Finished = true;
                break;
            }
            _plan = next;
            Begin(frame);
        }
    }

    private void AdvanceTimed(float dt, Vector3 goal, Vector3 forward)
    {
        float time = _elapsed + dt;
        float t = Math.Min(1, time / _duration);
        switch (_plan.Mode)
        {
            case MotionMode.Field:
                var previous = Position;
                Position = _plan.Field!.Advance(Position, goal, _mobility, ref _fieldVelocity, dt);
                Direction = Unit(Position - previous, Direction);
                return;
            case MotionMode.Freeze:
                return;
            case MotionMode.MoveTo:
                var velocity = Local(_plan.MoveTo, forward);
                Position += velocity * dt;
                Direction = Unit(velocity, Direction);
                return;
            case MotionMode.Circle:
                var next = goal + Orbit(forward, time, t);
                Direction = Unit(next - Position, Direction);
                Position = next;
                return;
            default:
                Position = Curve(t, goal, forward);
                Direction = Tangent(t, goal, forward);
                return;
        }
    }

    // Keep the unwarped guide independent of arc and lateral offsets. A tall arc must not
    // consume the speed budget twice or introduce a discontinuity when reaching the goal.
    private bool AdvanceSpeed(ref float dt, Vector3 goal, Vector3 forward)
    {
        Vector3 delta = goal - _guide;
        float distance = delta.Length();
        float a = _plan.Acceleration;
        float v = Math.Max(0, _plan.Speed + a * _elapsed);
        float moving = a < 0 ? Math.Min(dt, -v / a) : dt;
        float travel = moving * (v + .5f * a * moving);
        var desired = Unit(delta, _heading);
        _heading = _plan.MaxTurnRate > 0 ? Turn(_heading, desired, _plan.MaxTurnRate * dt) : desired;
        bool hit = distance < 1e-6f || (travel >= distance && Vector3.Dot(_heading, desired) > .999999f);
        if (hit)
        {
            // Invert s = v*t + a*t²/2 without subtracting nearly equal numbers.
            float sum = v + MathF.Sqrt(Math.Max(0, v * v + 2 * a * distance));
            dt = distance < 1e-6f ? 0 : Math.Min(dt, 2 * distance / sum);
            Direction = Unit(goal - Position, _heading);
            Position = goal;
            return true;
        }
        _guide += _heading * travel;
        _traveled += travel;
        float span = _traveled + Vector3.Distance(_guide, goal);
        float progress = span > 0 ? _traveled / span : 0;
        var next = _guide + Offset(progress, forward, _elapsed + dt);
        Direction = Unit(next - Position, _heading);
        Position = next;
        return false;
    }

    private static Vector3 Turn(Vector3 heading, Vector3 goal, float limit)
    {
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(heading, goal), -1f, 1f));
        if (angle <= limit) return goal;
        // Opposite directions have no unique cross product. Choose a stable perpendicular.
        var axis = Unit(Vector3.Cross(heading, goal), Perpendicular(heading));
        return Unit(Vector3.Transform(heading, Quaternion.CreateFromAxisAngle(axis, limit)), goal);
    }

    private Vector3 Tangent(float t, Vector3 goal, Vector3 forward)
    {
        // Sample only this segment, without advancing a virtual center or consuming another tick.
        float h = Math.Min(.001f, .025f / Math.Max(1, Math.Abs(_plan.AngularSpeed) * _duration));
        var delta = Curve(Math.Min(1, t + h), goal, forward) - Curve(Math.Max(0, t - h), goal, forward);
        return Unit(delta, Unit(goal - _start, Direction));
    }

    private Vector3 Curve(float t, Vector3 goal, Vector3 forward)
    {
        if (t >= 1) return goal;
        if (t <= 0) return _start;
        Vector3 point;
        if (_plan.Mode == MotionMode.Bezier || _plan.Control1.HasValue || _plan.Control2.HasValue)
        {
            var third = (goal - _start) / 3;
            var p1 = _start + (_plan.Control1 is { } c1 ? Local(c1, forward) : third);
            var p2 = goal + (_plan.Control2 is { } c2 ? Local(c2, forward) : -third);
            float u = 1 - t;
            point = _start * (u*u*u) + p1 * (3*u*u*t) + p2 * (3*u*t*t) + goal * (t*t*t);
        }
        else point = Vector3.Lerp(_start, goal, t);
        return point + Offset(t, forward, t * _duration);
    }

    private Vector3 Offset(float t, Vector3 forward, float time)
    {
        Vector3 value = default;
        if (_plan.ArcHeight != 0)
        {
            float u = t < _plan.Peak ? t / _plan.Peak : (1-t) / (1-_plan.Peak);
            var (sin,cos) = MathF.SinCos(_plan.Rotation);
            value += (Vector3.UnitZ * cos - Lateral(forward) * sin) * (_plan.ArcHeight * u * (2-u));
        }
        if (_plan.Spread != 0 && _lane != 0)
            value += Lateral(forward) * (_lane * _plan.Spread * 4*t*(1-t));
        if (_plan.Radius > 0 || _plan.RadiusGrow != 0)
            value += Orbit(forward, time, t);
        return value;
    }

    private Vector3 Orbit(Vector3 forward, float time, float t)
    {
        float radius = Math.Max(0, _plan.Radius + time * _plan.RadiusGrow);
        if (_plan.Envelope) radius *= 4*t*(1-t);
        var normal = Vector3.Normalize(Local(_plan.Normal, forward));
        var x = Unit(Vector3.Cross(Vector3.UnitZ, normal), forward);
        var y = Vector3.Cross(normal, x);
        var (sin, cos) = MathF.SinCos(_plan.Phase + time * _plan.AngularSpeed + MathF.Tau * _index / _count);
        return (x * cos + y * sin) * radius;
    }

    private Vector3 Goal(MotionFrame frame, Vector3 forward)
    {
        var anchor = _center?.Position ?? (_plan.Origin switch
        {
            MotionOrigin.Target => frame.Target,
            MotionOrigin.Source => frame.Source,
            MotionOrigin.Launcher => _launcher,
            _ => _start
        });
        return anchor + Local(_plan.TargetFLH, forward);
    }

    private Vector3 Forward(MotionFrame frame)
    {
        switch (_plan.Basis)
        {
            case MotionBasis.World: return Vector3.UnitX;
            case MotionBasis.Facing: return Horizontal(frame.Facing);
            case MotionBasis.Turret: return Horizontal(frame.Turret);
        }
        Vector3 axis = _plan.Basis == MotionBasis.FromSource ? _start - frame.Source : frame.Target - _start;
        axis.Z = 0;
        return Unit(axis, Horizontal(frame.Facing));
    }

    private static Vector3 Unit(Vector3 v, Vector3 fallback) =>
        v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : fallback;
    private static Vector3 Perpendicular(Vector3 v) =>
        Vector3.Normalize(Vector3.Cross(v, Math.Abs(v.Z) < .9f ? Vector3.UnitZ : Vector3.UnitX));
    private static Vector3 Horizontal(float angle) => new(MathF.Cos(angle), MathF.Sin(angle), 0);
    private static Vector3 Lateral(Vector3 f) => new(-f.Y, f.X, 0);
    private static Vector3 Local(Vector3 flh, Vector3 f) =>
        f * flh.X + Lateral(f) * flh.Y + Vector3.UnitZ * flh.Z;
}
#endif
