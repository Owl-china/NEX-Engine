using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    // Accept the glide only if both terrain and occupancy allow it. Fall back
    // to the planned step, reporting only a blocker on the final candidate.
    private bool ProbeSurface(ref Vector2 delta, float bearing, float distance, float step,
        float goalX, float goalY, float dt, out Unit? blocker)
    {
#if NEX_BETA
        // A span may have changed after straight waypoints were queued.
        // Infantry and curved steering already validate each crossed edge.
        if (TerrainProbe is { } route && route.World.BridgeVersion != 0 &&
            ((int)X != (int)(X + delta.X) || (int)Y != (int)(Y + delta.Y)) &&
            !route.ClearFrom(this, X, Y, X + delta.X, Y + delta.Y))
        {
            blocker = null;
            return true;
        }
        if (Gliding && step < distance && dt > 0)
        {
            var arc = SurfaceGlide(delta, bearing, distance, step, goalX, goalY, dt);
            if (arc != delta)
            {
                if (!ProbeBlocked(arc.X, arc.Y, out blocker))
                {
                    delta = arc;
                    return false;
                }
                _drive!.TurnLoad = 0;
            }
        }
#endif
        return ProbeBlocked(delta.X, delta.Y, out blocker);
    }

#if NEX_BETA
    // Turn the velocity independently of the hull, retaining the distance budget.
    // A half-turn takes DriftSeconds. Near a waypoint limit the arc so the
    // remaining turn can fit, and only commit a path with a clear exit.
    private Vector2 SurfaceGlide(Vector2 direct, float bearing, float distance,
        float step, float goalX, float goalY, float dt)
    {
        var d = _drive!;
        float prev = MathF.Atan2(d.Velocity.Y, d.Velocity.X);
        float error = NormalizeAngle(bearing - prev);
        float turn = MathF.PI * MathF.Max(dt / d.Profile.Drift, step / distance);
        if (MathF.Abs(error) <= turn) return direct;
        var heading = RotateTowards(prev, bearing, turn);
        var arc = MotionKinematics.Forward(heading, step);
        if (TerrainProbe is {} finder &&
            (!finder.CanSlide(this, X + arc.X, Y + arc.Y, terrainOnly: true) ||
             !finder.ClearFrom(this, X + arc.X, Y + arc.Y, goalX, goalY)))
            return direct;
        d.TurnLoad = MathF.Abs(MathF.Sin(error * .5f)) * MathF.Min(1, d.Before / Speed);
        return arc;
    }

    private void RememberGlide(Vector2 delta, float dt)
    {
        if (!IsHovering || _drive is not { Profile.Drift: > 0 } d) return;
        if (State == UnitState.Idle) d.Speed = 0;
        d.Velocity = !_sidestepping && d.Speed > 0 && dt > 0 ? delta / dt : default;
    }
#endif
}
