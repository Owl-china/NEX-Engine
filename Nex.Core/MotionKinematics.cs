using System;
using System.Numerics;

namespace Nex.Core;

/// <summary>Pure motion primitives. Angles in radians, distances in the caller's length unit.
/// The caller owns time slicing, collision, access rights and application to a unit.</summary>
internal static class MotionKinematics
{
    internal static Vector2 Forward(float heading, float distance) =>
        new(MathF.Cos(heading) * distance, MathF.Sin(heading) * distance);

    // Keep division before multiplication. Changing the order affects waypoint arrival ties.
    internal static Vector2 Along(float dx, float dy, float distance, float step) =>
        distance > 0 ? new(dx / distance * step, dy / distance * step) : default;

    internal static Vector2 Tangent(Vector2 axis) => new(-axis.Y, axis.X);

    // A positive radial coefficient points away from the axis. Axis need not be normalized.
    internal static Vector2 Polar(Vector2 axis, float radial, float tangential) =>
        tangential * Tangent(axis) + radial * axis;

    internal static float Approach(float current, float target, float maxStep) =>
        MathF.Abs(target - current) <= maxStep ? target : current + MathF.Sign(target - current) * maxStep;

    internal static float Wrap(float angle)
    {
        while (angle > MathF.PI) angle -= MathF.Tau;
        while (angle < -MathF.PI) angle += MathF.Tau;
        return angle;
    }

    internal static float Turn(float current, float target, float maxStep)
    {
        float delta = Wrap(target - current);
        return MathF.Abs(delta) <= maxStep ? Wrap(target) : Wrap(current + (delta > 0 ? maxStep : -maxStep));
    }

#if NEX_BETA
    internal static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    internal static float RadialGain(float distance, float orbit, float core) =>
        Math.Clamp((distance - orbit) / core, -1, 1);

    internal static float SwirlGain(float distance, float core) => MathF.Min(1, distance / core);

    // The integrator may track a scalar in a rotating reference frame (water), or
    // a velocity in the world frame (ground slip, lift). Never mix the two histories.
    internal static float Response(float elapsed, float seconds) => seconds > 0 ? DecayBlend(elapsed / seconds) : 1;
    internal static float DecayBlend(float elapsedRates) => 1 - MathF.Exp(-elapsedRates);

    // Rotate a velocity toward a unit direction without scaling its length.
    // Close to a waypoint, turn at least fast enough to fit a half-turn in
    // the remaining path. The speed and arrival budget are handled by Travel.
    internal static Vector2 TurnCourse(Vector2 velocity, Vector2 axis, float along,
        float step, float distance, float dt, float response)
    {
        if (response <= 0 || step >= distance) return axis;
        float lateral = Vector2.Dot(velocity, Tangent(axis));
        if (lateral == 0) return axis;
        float angle = MathF.Atan2(lateral, along);
        float turn = MathF.Max(MathF.Abs(angle) * Response(dt, response), MathF.PI * step / distance);
        if (turn >= MathF.Abs(angle)) return axis;
        var (sin, cos) = MathF.SinCos(Approach(angle, 0, turn));
        return Polar(axis, cos, sin);
    }

    // Integrate one accelerate / cruise / brake interval. The end speed and the
    // distance are separate: the last step can land exactly at zero speed.
    internal static float Travel(ref float speed, float ceiling, float remaining,
        float accelerate, float brake, float dt)
    {
        if (ceiling <= 0 || remaining <= 0) { speed = 0; return 0; }
        if (dt <= 0) return 0;
        if (accelerate > 0) speed = MathF.Min(speed, ceiling);
        else speed = brake > 0 ? MathF.Min(ceiling, MathF.Sqrt(2 * remaining * ceiling / brake)) : ceiling;
        float peak = ceiling, cruise = remaining - ceiling * brake * .5f;
        float ramp = accelerate * (ceiling - speed) / ceiling;
        cruise -= (speed + ceiling) * .5f * ramp;
        if (cruise < 0)
        {
            // No room for full speed. Solve for the triangular speed profile.
            peak = MathF.Sqrt((2 * remaining * ceiling + accelerate * speed * speed) / (accelerate + brake));
            ramp = MathF.Max(0, accelerate * (peak - speed) / ceiling);
            cruise = 0;
        }

        float rising = MathF.Min(dt, ramp);
        float next = ramp > 0 ? float.Lerp(speed, peak, rising / ramp) : speed;
        float distance = (speed + next) * .5f * rising;
        speed = next;
        dt -= rising;
        if (dt > 0 && speed > 0)
        {
            float run = MathF.Min(dt, cruise / speed);
            distance += speed * run;
            dt -= run;
            if (dt > 0 && brake > 0)
            {
                float stop = speed * brake / ceiling;
                if (dt >= stop) { speed = 0; return remaining; }
                next = Approach(speed, 0, ceiling * dt / brake);
                distance += (speed + next) * .5f * dt;
                speed = next;
            }
        }
        if (distance >= remaining) { speed = 0; return remaining; }
        return distance;
    }

    // Slew rate is signed. A reversal first removes the previous turn, then builds
    // the opposite one. Begin rolling out while there is still room to level off.
    internal static float Slew(float heading, float goal, float rate, float ramp, float dt, ref float yaw)
    {
        if (ramp <= 0 || rate <= 0 || dt <= 0) return Turn(heading, goal, rate * dt);
        float error = Wrap(goal - heading);
        float accel = rate / ramp;
        float target = MathF.CopySign(MathF.Min(rate, MathF.Sqrt(2 * accel * MathF.Abs(error))), error);
        float next = Approach(yaw, target, accel * dt);
        float turn = (yaw + next) * .5f * dt;
        yaw = next;
        if (turn * error >= 0 && MathF.Abs(turn) >= MathF.Abs(error) && MathF.Abs(next) <= accel * dt * 2)
        {
            yaw = 0;
            return Wrap(goal);
        }
        return Wrap(heading + turn);
    }

    internal static float Inertia(float mass, float bias) => MathF.Sqrt((MathF.Max(0, mass) + bias) / (1 + bias));
    internal static float Mobility(float reference, float mass, float power) => MathF.Pow(reference / mass, power);

    internal static Vector2 Limit(Vector2 velocity, float maximum)
    {
        float square = velocity.LengthSquared();
        return square > maximum * maximum ? velocity * (maximum / MathF.Sqrt(square)) : velocity;
    }

    internal static float LiftFactor(float distance, float radius, float shear) =>
        1 - shear * Smooth(distance / MathF.Max(.001f, radius));

    internal static float LiftVelocity(float current, float target, float coupling) =>
        float.Lerp(current, target, coupling);
#endif
}
