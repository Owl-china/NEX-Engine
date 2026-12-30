#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

/// <summary>One compiled field segment. No target search, map writes or damage in this layer.</summary>
internal sealed record MotionField(
    float Pull, float Swirl, float Lift, float Radius, float FullRadius, float Core, float Orbit,
    float ResponseSeconds, float WeightPower, float ReferenceWeight, float Bias, float MaxSpeed,
    float LiftShear, float HeightLimit, bool AffectAir)
{
    internal bool Valid => (Pull != 0 || Swirl != 0 || Lift != 0) &&
        (Radius > 0 ? FullRadius < Radius && Orbit < Radius : FullRadius == 0);

    internal bool Contains(Vector3 point, Vector3 center)
    {
        float dx = point.X - center.X, dy = point.Y - center.Y;
        return Radius <= 0 || dx * dx + dy * dy < Radius * Radius;
    }

    internal float Mobility(float weight) =>
        MotionKinematics.Mobility(ReferenceWeight + Bias, weight + Bias, WeightPower);

    private Vector3 TargetVelocity(Vector3 point, Vector3 center, float mobility)
    {
        var offset = new Vector2(point.X - center.X, point.Y - center.Y);
        float distance = offset.Length();
        if (Radius > 0 && distance >= Radius) return default;
        float strength = Radius <= 0 ? 1 : MotionKinematics.Smooth((Radius - distance) / (Radius - FullRadius));
        var normal = distance > 0 ? offset / distance : default;
        var flow = MotionKinematics.Polar(normal,
            -Pull * MotionKinematics.RadialGain(distance, Orbit, Core),
            Swirl * MotionKinematics.SwirlGain(distance, Core));
        float lift = Lift * MotionKinematics.LiftFactor(distance, Radius > 0 ? Radius : Core, LiftShear);
        Vector3 desired = new Vector3(flow, lift) * (strength * mobility);
        float square = desired.LengthSquared();
        return square > MaxSpeed * MaxSpeed ? desired * (MaxSpeed / MathF.Sqrt(square)) : desired;
    }

    internal static int IntegrationSteps(float dt) => (int)Math.Clamp(MathF.Ceiling(dt * 60), 1, 256);

    // Exponential velocity response, integrated over the entire interval. Substeps follow
    // the curved flow near the core. A zero time constant means instantaneous coupling.
    internal Vector3 Advance(Vector3 position, Vector3 center, float mobility,
        ref Vector3 velocity, float dt)
    {
        if (!(dt > 0)) return position;
        int steps = IntegrationSteps(dt);
        float slice = dt / steps;
        float lag = ResponseSeconds / mobility;
        float blend = MotionKinematics.Response(slice, lag);
        // Fraction of a step travelled at the old velocity. Avoid cancellation for a long lag.
        float ratio = lag > 0 ? slice / lag : float.PositiveInfinity;
        float carry = ratio < .001f ? 1 - ratio * (.5f - ratio / 6) : blend / ratio;
        for (int i = 0; i < steps; i++)
        {
            Vector3 desired = TargetVelocity(position, center, mobility);
            var mean = Vector3.Lerp(desired, velocity, carry);
            float ceiling = Math.Max(HeightLimit, position.Z);
            position += mean * slice;
            velocity = Vector3.Lerp(velocity, desired, blend);
            if (position.Z < 0)
            {
                position.Z = 0;
                velocity.Z = Math.Max(0, velocity.Z);
            }
            else if (position.Z > ceiling)
            {
                // Never teleport a target already flying above the configured ceiling.
                position.Z = ceiling;
                velocity.Z = Math.Min(0, velocity.Z);
            }
        }
        return position;
    }
}
#endif
