#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    // One optional phase shared by the momentum and conventional rotor drivers.
    // Use actual incoming travel, not the yaw of an already rotating fuselage.
    private sealed class Reversal
    {
        internal Vector2 Incoming, Exit;
        internal float Elapsed;
        internal bool Busy, Handled;
    }
    private Reversal? _reversal;

    private void SampleRotorTravel(Vector3 from, float dt)
    {
        // A tactical route dispatches the next leg at the start of the next
        // tick. Keep its incoming direction across that waypoint handoff.
        if (IsLanding || IsDead || !IsAirborne ||
            !(State == UnitState.Moving || IsChasing || State == UnitState.Idle && _drive is { Speed: > 0 }))
        {
            _reversal = null;
            return;
        }
        if (_reversal is { Handled: true } phase)
        {
            phase.Handled = false;
            return;
        }
        if (!_hoverTranslating || dt <= 0)
        {
            _reversal = null;
            return;
        }
        var v = _drive?.Velocity ?? new Vector2(X - from.X, Y - from.Y) / dt;
        var r = _reversal ??= new();
        r.Incoming = MotionKinematics.Limit(v, Speed);
        r.Busy = false;
    }

    // Consume only the part of this tick spent braking or waiting. The ordinary
    // flight driver receives any time left over and still owns arrival and combat.
    private bool ReverseRotor(float x, float y, ref float dt)
    {
        if (_reversal is not {} r || !_flight.TuneReversal || dt <= 0 || Speed <= 0) return false;
        var offset = new Vector2(x - X, y - Y);
        float speed = r.Incoming.Length();
        if (speed == 0 || offset == default) return false;
        var incoming = r.Incoming / speed;
        var axis = Vector2.Normalize(offset);
        float dot = Vector2.Dot(incoming, axis);
        // A conventional rotor may still point away when a short pause ends.
        // Do not count the same U-turn again while it finishes slewing.
        if (r.Exit != default)
        {
            if (Vector2.Dot(r.Exit, axis) > 0 && dot < 0) return false;
            r.Exit = default;
        }
        if (!_flight.IsReversal(dot))
        {
            r.Busy = false;
            return false;
        }
        if (!r.Busy)
        {
            r.Elapsed = 0;
            r.Busy = true;
        }
        float brake = (_flight.ReverseBrake < 0 ? _drive?.Profile.Braking ?? 0 : _flight.ReverseBrake)
            * MathF.Min(speed / Speed, 1);
        float duration = brake + _flight.ReversePause;
        float used = Math.Clamp(duration - r.Elapsed, 0, dt);
        float braking = Math.Clamp(brake - r.Elapsed, 0, used);
        float start = brake > 0 ? speed * MathF.Max(0, 1 - r.Elapsed / brake) : 0;
        r.Elapsed += used;
        float end = brake > 0 ? speed * MathF.Max(0, 1 - r.Elapsed / brake) : 0;
        float bearing = MathF.Atan2(offset.Y, offset.X);
        if (_drive is {} d)
        {
            if (used > 0) SteerFlight(bearing, used);
            d.Propelled = true;
            d.Sliding = false;
            d.Velocity = incoming * end;
            d.Remainder = default;
            d.Speed = end;
        }
        else _bodyAngle = RotateTowards(_bodyAngle, bearing, BodyStepRate * used);
        if (braking > 0)
        {
            Translate(incoming * ((start + end) * .5f * braking));
            _hoverTranslating = true;
        }
        AnimTime += used;
        dt -= used;
        r.Handled = true;
        if (r.Elapsed >= duration)
        {
            r.Exit = _drive==null ? axis : default;
            r.Incoming = default;
            r.Busy = false;
        }
        return dt <= 0;
    }
}
#endif
