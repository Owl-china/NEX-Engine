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
