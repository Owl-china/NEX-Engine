#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    private float TurnRamp => _flight.ExplicitTurn ? 0 : _drive!.Profile.RollIn;

    private void SteerFlight(float bearing, float dt)
    {
        var d = _drive!;
        d.Steered = true;
        if (TurnRamp == 0) d.Yaw = 0;
        _bodyAngle = MotionKinematics.Slew(_bodyAngle, bearing, BodyStepRate, TurnRamp, dt, ref d.Yaw);
    }

    private float InterceptHeading(float bearing, float range)
    {
        var d = _drive!;
        float radius = TurnRadius;
        float side = MathF.Abs(MathF.Sin(bearing - _bodyAngle));
        // Distance from the aim point to the center of the turn, squared:
        // r*r + range*range - 2*r*range*abs(sin(error)).
        if (range < 2 * radius * side) d.Extending = true;
        if (range >= 2 * radius + Speed * TurnRamp) d.Extending = false;
        return d.Extending ? _bodyAngle : bearing;
    }

    // Borrow only this tick's braking distance. The order system still owns
    // dispatch, cancellation and the current goal, even for very short legs.
    internal void PreviewRotorRoute(IReadOnlyList<(float X, float Y)> nodes, int index, float dt)
    {
        var d = _drive!;
        float horizon = d.Horizon(Speed, dt), ahead = 0;
        var point = nodes[index];
        for (int i = index + 1; i < nodes.Count && ahead < horizon; i++)
        {
            var next = nodes[i];
            ahead += new Vector2(next.X - point.X, next.Y - point.Y).Length();
            point = next;
        }
        d.RouteAhead = ahead;
    }

    // Flight toward a point with zero terminal speed. Keep the yaw of the
    // fuselage independent of travel and the terminal braking profile.
    // A combat pass still uses the forward flight and bomb-release logic.
    private void MoveToHover(float x, float y, float dt, bool chase)
    {
        if (dt <= 0 || _takeoffSpinUpLeft > 0) return;
        var d = _drive!;
        var p = d.Profile;
        Vector2 offset = new(x - X, y - Y);
        float distance = offset.Length();
        if (distance == 0)
        {
            if (!chase) { SetPosition(x, y); AdvanceWaypoint(); }
            return;
        }
        bool through = !chase && d.RouteAhead > 0;
        if (chase || through || distance > p.SlideDistance) d.Sliding = false;
        else if (d.Before == 0 && p.SlideDistance > 0) d.Sliding = true;
        if (!d.Sliding) SteerFlight(MathF.Atan2(offset.Y, offset.X), dt);

        Vector2 axis = offset / distance;
        float cap = Speed * (d.Sliding ? p.SlideFactor : 1);
        float travel = chase && Target != null ? ChaseRun(cap, dt) : distance + d.RouteAhead;
        Vector2 delta = HoverStep(d, axis, cap, travel, distance, dt);
        _hoverTranslating = delta.LengthSquared() > 0;
        AnimTime += dt;
        if (!chase && ((through || d.Speed == 0) && (offset - delta).LengthSquared() <= .0001f * .0001f ||
            new Vector2(X + delta.X, Y + delta.Y) == new Vector2(x, y)))
        {
            SetPosition(x, y);
            d.Remainder = default;
            if (!through)
            {
                d.Velocity = default;
                d.Speed = 0;
            }
            d.Sliding = false;
            AdvanceWaypoint();
        }
        else
        {
            // Preserve sub-ULP travel for a slow start or stop far from the origin.
            var requested = delta + d.Remainder;
            Vector2 before = new(X, Y);
            Translate(requested);
            d.Remainder = requested - (new Vector2(X, Y) - before);
        }
    }

    private Vector2 HoverStep(DriveState d, Vector2 axis, float cap, float travel, float distance, float dt)
    {
        var p = d.Profile;
        float along = Vector2.Dot(d.Velocity, axis);
        float step;
        // At a right angle lateral drift can put the new waypoint slightly
        // behind the velocity each tick. Steer without discarding cruise speed.
        if (IsHelicopter && !d.Sliding && d.Speed > 0 && !_flight.IsReversal(along / d.Speed))
        {
            step = MathF.Min(distance, d.Step(cap, travel, dt));
            var course = MotionKinematics.TurnCourse(d.Velocity, axis, along, step, MathF.Min(distance, travel), dt, p.Drift);
            d.Velocity = course * d.Speed;
            return course * step;
        }

        Vector2 drift = d.Velocity - axis * along;
        float change = MotionKinematics.Response(dt, p.Drift);
        Vector2 lateral = drift * (1 - change);
        if (along < 0 && p.Braking > 0)
        {
            // Reverse order: remove the old momentum before driving back.
            d.Propelled = true;
            d.Speed = MotionKinematics.Approach(along, 0, Speed * dt / p.Braking);
            step = (along + d.Speed) * .5f * dt;
        }
        else
        {
            d.Speed = MathF.Max(0, along);
            step = MathF.Min(distance, d.Step(cap, travel, dt));
        }
        Vector2 delta = axis * step + drift * (change * p.Drift);
        d.Velocity = MotionKinematics.Limit(axis * d.Speed + lateral, Speed);
        d.Speed = d.Velocity.Length();
        return MotionKinematics.Limit(delta, Speed * dt);
    }

    private void ApplyHoverAttitude(DriveState d, float dt, ref float pitch, ref float bank)
    {
        float cap = Speed;
        if (cap <= 0 || dt <= 0) return;
        var nose = MotionKinematics.Forward(_bodyAngle, 1);
        float forward = Vector2.Dot(nose, d.Velocity) / cap;
        float lateral = Vector2.Dot(MotionKinematics.Tangent(nose), d.Velocity) / cap;
        float braking = Math.Clamp((d.Before - d.Speed) * d.Profile.Braking / (dt * cap), 0, 1);
        pitch *= forward - MathF.Sign(forward) * braking;
        if (IsAirborne)
            bank = Math.Clamp(bank + lateral * d.Profile.SlideBank, -_flight.BankLimit, _flight.BankLimit);
    }
}
#endif
