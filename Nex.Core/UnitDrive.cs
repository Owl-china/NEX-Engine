#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    // Only explicitly selected vehicles allocate state. The steering, velocity and
    // suspension are ordinary propulsion, independent of wind, slip and sea current.
    private DriveState? _drive;
    internal bool HasDrive => _drive != null;
    private bool RequiresPivot => _drive?.Profile.Pivot == true && !IsNaval;
    internal float DriveSpeed => _drive?.Speed ?? 0;
    public float DrivePitch => _drive is {} d ? d.Pitch + d.Compression * d.Profile.DriftPitch : 0;
    public float DriveDip => _drive is {} d ? d.Compression * d.Profile.DriftDip : 0;
    public Vector2 HoverVelocity => IsHovering && _drive is { Profile.Drift: > 0 } d ? d.Velocity : default;
    private bool Gliding => IsHovering && !_sidestepping && !RequiresPivot &&
        _drive is { Before: > 0, Profile.Drift: > 0, Velocity: var v } && v != Vector2.Zero;
    internal bool HoldsAltitude => _drive?.Profile.Float == true;
    public float DriveBob(float time) =>
        _drive?.Profile is { BobHeight: > 0 } p && IsAirborne && !IsLanding && !IsDead
            ? p.BobHeight * MathF.Sin(time * MathF.Tau / p.BobPeriod + Id * .7f) : 0;

    private sealed class DriveState(DriveProfile profile)
    {
        internal DriveProfile Profile = profile;
        internal float Compression, TurnLoad;
        internal float Speed, Yaw, Pitch, PitchRate, LastStep;
        internal Vector2 Velocity, Remainder;
        internal Vector2? LastAim;
        internal bool Propelled, Steered, Sliding, Extending;
        internal bool KeepSpeed;
        internal float LastTravelHeading;
        internal float Before;
        internal float RouteAhead;

        internal float Horizon(float cap, float dt) =>
            cap * (.5f * (Profile.Braking + Profile.Acceleration) + dt);

        internal void Reset()
        {
            Speed = Before = Yaw = LastStep = Pitch = PitchRate = Compression = TurnLoad = RouteAhead = 0;
            Extending = Sliding = Propelled = Steered = KeepSpeed = false;
            LastTravelHeading = 0;
            Velocity = Remainder = default;
            LastAim = null;
        }

        internal void Begin()
        {
            Before = Speed;
            TurnLoad = 0;
            Propelled = Steered = KeepSpeed = false;
        }

        internal float Step(float cap, float remaining, float dt)
        {
            Propelled = true;
            LastStep = MotionKinematics.Travel(ref Speed, cap, remaining,
                Profile.Acceleration, Profile.Braking, dt);
            return LastStep;
        }

        internal void End(float rated, float dt)
        {
            RouteAhead = 0;
            if (!Steered) Yaw = 0;
            if (TurnLoad > 0 || Compression > 0)
            {
                Compression = float.Lerp(Compression, TurnLoad, MotionKinematics.Response(dt, Profile.DriftResponse));
                if (TurnLoad == 0 && Compression < .00001f) Compression = 0;
            }
            if (!Propelled)
            {
                // A stationary pivot never contributes displacement. A small one
                // can retain propulsion without advancing the acceleration clock.
                LastStep = 0;
                if (!KeepSpeed) Speed = 0;
                Velocity = Remainder = default;
            }
            if (dt <= 0 || rated <= 0 ||
                (Profile.StartPitch == 0 && Profile.BrakePitch == 0 && Profile.CruisePitch == 0)) return;

            float delta = (Speed - Before) / (rated * dt);
            float target = Profile.CruisePitch * Speed / rated +
                (delta > 0 ? Profile.StartPitch * MathF.Min(1, delta * Profile.Acceleration)
                           : Profile.BrakePitch * MathF.Min(1, -delta * Profile.Braking));
            if (target == 0 && MathF.Abs(Pitch) + MathF.Abs(PitchRate) < .00001f)
            {
                Pitch = PitchRate = 0;
                return;
            }
            // Damped suspension, stable even when a simulation tick is long.
            float omega = MathF.Tau / Profile.Suspension;
            float error = Pitch - target;
            var (sin, cos) = MathF.SinCos(omega * dt);
            float decay = MathF.Exp(-omega * dt);
            Pitch = target + decay * (error * cos + (error + PitchRate / omega) * sin);
            PitchRate = decay * (PitchRate * cos - (PitchRate + 2 * omega * error) * sin);
        }
    }

    internal void ReleaseDrive()
    {
        _drive?.Reset();
        _reversal = null;
    }

    // A speed cap is not evidence of progress. A turn or a slow acceleration is
    // expected to cover little ground, a rejected displacement must still count.
    internal float ProgressThreshold(float fallback) =>
        _drive is { LastStep: > 0 } d ? MathF.Min(fallback, d.LastStep * .5f) : fallback;

    private bool StopAndFace(float bearing, float dt)
    {
        if (IsAligned(bearing)) return true;
        var d = _drive!;
        // Repeated orders during a pivot cannot split a large change into small
        // increments. The last driven leg stays the reference until we move.
        d.KeepSpeed = d.Speed > 0 &&
            d.Profile.KeepsSpeed(MathF.Abs(NormalizeAngle(bearing - d.LastTravelHeading)));
        _bodyAngle = RotateTowards(_bodyAngle, bearing, BodyStepRate * dt);
        _progressX = X;
        _progressY = Y;
        _noProgressTime = 0;
        return false; // also reserve the last fraction of a turning tick for the pivot
    }

    // Look ahead to the next actual stop, testing adjacent legs independently.
    // The current displacement is still clipped to the first waypoint.
    private float SurfaceRun(float distance, float bearing, float cap, float dt, bool pursuit)
    {
        var d = _drive!;
        if (RequiresPivot) d.LastTravelHeading = _bodyAngle;
        float run = distance;
        float horizon = d.Horizon(cap, dt);
        if (run <= horizon && _pathIndex < _path.Count)
        {
            var point = _path[_pathIndex];
            float incoming = RequiresPivot ? d.LastTravelHeading : bearing;
            for (int i = _pathIndex + 1; i < _path.Count && run <= horizon; i++)
            {
                var next = _path[i];
                float x = next.X - point.X, y = next.Y - point.Y;
                if (x == 0 && y == 0) continue;
                float outgoing = MathF.Atan2(y, x);
                float turn = MathF.Abs(NormalizeAngle(outgoing - incoming));
                if (RequiresPivot)
                {
                    if (turn > .0015f && !d.Profile.KeepsSpeed(turn)) break;
                    incoming = outgoing;
                }
                else if (turn > _rollingAngle && !(IsHovering && d.Profile.Drift > 0)) break;
                run += MathF.Sqrt(x * x + y * y);
                point = next;
            }
        }
        if (pursuit && Target != null && !RamsTargets)
        {
            run = MathF.Min(run, ChaseRun(cap, dt));
        }
        return MathF.Min(distance, d.Step(cap, run, dt));
    }

    // Do not plan for zero *world* speed on a retreating target's range boundary.
    // Add its braking distance and one tick of headroom. KeepRange still owns
    // the actual firing decision and never gains any extra reach.
    private float ChaseRun(float cap, float dt)
    {
        var target = Target!;
        var d = _drive!;
        Vector2 aim = new(target.CenterX, target.CenterY);
        Vector2 line = aim - new Vector2(X, Y);
        float range = line.Length();
        float extra = cap * dt;
        if (d.LastAim is {} previous && cap > 0 && dt > 0 && range > 0)
        {
            float retreat = Math.Clamp(Vector2.Dot(aim - previous, line) / (dt * range), 0, cap);
            extra += .5f * d.Profile.Braking * retreat * retreat / cap;
        }
        d.LastAim = aim;
        return MathF.Max(0, range - MathF.Max(0, RangeAgainst(target) - extra));
    }
}
#endif
