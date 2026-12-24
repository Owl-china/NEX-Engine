#if NEX_BETA
using System;
using System.Numerics;
namespace Nex.Core;

public sealed partial class Unit
{
    // 只记录最后一次入射方位，供表现层在中弹、沉没时使用。
    public float? ImpactBearing { get; private set; }
    internal void NoteImpact(float fromX, float fromY)
    {
        if (IsVehicle && !IsAircraft && (X != fromX || Y != fromY))
            ImpactBearing = MathF.Atan2(fromY - Y, fromX - X);
    }
}

/// <summary>半长、半宽来自实际水线，质量系数由规则重量与水线面积估算。</summary>
public readonly record struct HullProfile(float Length, float Beam, float Mass)
{
    public static HullProfile FromDimensions(float length, float width, float weight)
    {
        var l = Math.Clamp(length * .45f, .38f, 4f);
        var b = Math.Clamp(width * .41f, .16f, 1.3f);
        return new(l, b, Math.Clamp(MathF.Sqrt(l * b * 2f + MathF.Max(0, weight) * .045f), .65f, 2.25f));
    }
}

/// <summary>五个船体自由度各自有速度和阻尼，游戏逻辑坐标不参与积分。</summary>
public sealed class HullResponse
{
    private struct Spring
    {
        public float Value, Velocity;
        public void Follow(float target, float frequency, float dt)
        {
            Velocity += ((target - Value) * frequency * frequency - 1.48f * frequency * Velocity) * dt;
            Value += Velocity * dt;
        }
    }
    private Spring _heave, _pitch, _roll, _surge, _sway;
    private bool _ready;
    private float _heading, _damageFore, _damageSide;
    public ShipMotion Current { get; private set; }
    public float SinkingTime { get; private set; }
    public const float SinkDuration = 4.8f;
    public float Flooding => Math.Clamp(SinkingTime / SinkDuration, 0, 1);

    public ShipMotion Step(ShipMotion target, HullProfile shape, float dt, float hp, float damage,
        float bearing, bool sinking, float speed)
    {
        dt = Math.Clamp(dt, 0, .1f);
        var heading = MathF.Atan2(target.Sin, target.Cos);
        if (!_ready)
        {
            _heading = heading;
            _heave.Value = target.Heave;
            _pitch.Value = target.Pitch;
            _roll.Value = target.Roll;
            _ready = true;
        }
        float yawRate = Math.Clamp(MathF.IEEERemainder(heading - _heading, MathF.Tau) / MathF.Max(dt, .001f), -2, 2);
        _heading = heading;
        if (damage > 0)
        {
            (_damageSide, _damageFore) = MathF.SinCos(bearing - heading);
            var impulse = Math.Clamp(damage * 8f, 0f, 2.4f) / shape.Mass;
            _pitch.Velocity -= _damageFore * impulse;
            _roll.Velocity -= _damageSide * impulse;
            _heave.Velocity -= .32f * impulse;
        }
        if (sinking) SinkingTime += dt;
        var list = Math.Clamp((.6f - hp) / .6f, 0, 1);
        var w = 11f / MathF.Sqrt(shape.Mass);
        int steps = Math.Max(1, (int)MathF.Ceiling(dt * 120));
        for (int i = 0; i < steps; i++)
        {
            var h = dt / steps;
            _heave.Follow(target.Heave - .065f * list, w, h);
            _pitch.Follow(target.Pitch - .092f * list * _damageFore, w * .87f, h);
            _roll.Follow(target.Roll - .16f * list * _damageSide + .04f * yawRate * Math.Clamp(speed, 0, 2), w * .78f, h);
            _surge.Follow(target.Surge, w * .69f, h);
            _sway.Follow(target.Sway, w * .69f, h);
        }
        float t = Flooding, smooth = t * t * (3 - 2 * t);
        Current = new(_heave.Value - 3.6f * t * t, _surge.Value, _sway.Value,
            _pitch.Value - smooth * .88f * _damageFore, _roll.Value - smooth * 1.65f * _damageSide, target.Cos, target.Sin);
        return Current;
    }
}
#endif
