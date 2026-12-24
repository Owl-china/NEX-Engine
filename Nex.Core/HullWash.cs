#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

/// <summary>按固定时间间隔保存舰体的升沉与倾角速度，使外侧水纹能读到较早的压水动作。</summary>
public sealed class HullWash
{
    private const int Rate = 20;
    private readonly Vector3[] _history = new Vector3[32];
    private Vector3 _previous, _speed;
    private int _head;
    private float _fraction;
    private bool _ready;

    public void Reset()
    {
        if (!_ready) return;
        Array.Clear(_history);
        _speed = default;
        _fraction = 0;
        _ready = false;
    }

    public void Advance(ShipMotion pose, float dt)
    {
        Vector3 next = new(pose.Heave, MathF.Sin(pose.Pitch), MathF.Sin(pose.Roll));
        if (!_ready || dt > .25f)
        {
            Reset();
            _previous = next;
            _ready = true;
            return;
        }
        if (dt <= 0) return;
        var speed = Vector3.Lerp(_speed, (_previous-next)/dt, 1-MathF.Exp(-11*dt));
        _fraction += dt * Rate;
        while (_fraction >= 1)
        {
            _fraction -= 1;
            _head = (_head+1) & 31;
            _history[_head] = Vector3.Lerp(_speed, speed, 1-_fraction/(dt*Rate));
        }
        _speed = speed;
        _previous = next;
    }

    internal float Pressure(float age, float along, float across)
    {
        float sample = age * Rate - _fraction;
        int i = Math.Max(0,(int)sample);
        var velocity = sample < 0 ? Vector3.Lerp(_history[_head], _speed, -sample / _fraction)
            : Vector3.Lerp(_history[(_head-i)&31], _history[(_head-i-1)&31], sample-i);
        return velocity.X + along * velocity.Y + across * velocity.Z;
    }
}

public sealed partial class WakeField
{
    // 以水线长宽和船艏方向计算距离，外移时弧线在艏艉自然收拢。
    public void Waterline(Vector2 center, ShipMotion pose, HullProfile hull, HullWash wash,
        float speed, float surface, float time, int id)
    {
        float travel = Math.Clamp((speed-.08f)/.70f,0,1);
        float strength = surface * (1-travel*travel*(3-2*travel));
        if (strength <= 0 || (_view is {} view && !view.Contains(center, 2*hull.Length+4))) return;
        var forward = new Vector2(pose.Cos, pose.Sin);
        var right = new Vector2(-pose.Sin, pose.Cos);
        center += forward * pose.Surge + right * pose.Sway;
        float beam = hull.Beam * 1.19f + .045f, length = hull.Length * 1.09f;
        float reach = 1.04f + .18f*hull.Mass;
        float half = MathF.Max(0, length-beam);
        float rx = MathF.Abs(forward.X)*half + beam + reach;
        float ry = MathF.Abs(forward.Y)*half + beam + reach;
        float phase = time * (5.3f-.45f*hull.Mass) + id * 2.39f;
        int n = _steps;
        for (int y=(int)MathF.Floor(center.Y-ry); y<=center.Y+ry; y++)
        for (int x=(int)MathF.Floor(center.X-rx); x<=center.X+rx; x++)
        {
            if (_water?.KindAt(x,y) == WaterKind.None) continue;
            Patch? patch = null;
            for (int j=0; j<=n; j++)
            for (int i=0; i<=n; i++)
            {
                var delta = new Vector2(x+i/(float)n,y+j/(float)n) - center;
                float along = Vector2.Dot(delta, forward);
                float across = Vector2.Dot(delta, right);
                float end = MathF.Max(0, MathF.Abs(along)-half);
                float taper = Math.Clamp((along/length-.28f)*1.65f,0,1);
                float distance = MathF.Sqrt(end*end+across*across) - beam*(1-.28f*taper*taper);
                if (distance >= reach || distance <= -.21f) continue;
                float outward = MathF.Max(0,distance);
                float side = Math.Clamp(across,-beam,beam);
                float pressure = wash.Pressure(outward/1.12f,Math.Clamp(along,-length,length),side);
                float push = Math.Clamp(MathF.Abs(pressure)*3.8f,0,1);
                float falloff = 1-outward/reach;
                float arc = along*3.9f+side*5.7f+id*1.29f;
                float grain = MathF.Sin(arc+phase*.38f) + .48f*MathF.Sin(arc*2.7f-phase*.23f);
                float wave = MathF.Sin(outward*12.6f - phase + .46f*grain);
                float envelope = strength * falloff * Math.Clamp((distance+.19f)*6f,0,1);
                float ripple = envelope * (.84f+.28f*grain) *
                    (wave*(.65f+.58f*push) + Math.Clamp(pressure*1.6f,-.45f,.45f));
                float contact = MathF.Max(0,1-MathF.Abs(distance-.105f)/.155f);
                float rim = envelope * (contact*(.81f+.38f*grain+.4f*push)
                    - 1.08f*MathF.Max(0,1-MathF.Abs(distance+.082f)/.16f));
                patch ??= GetPatch(x,y);
                ref var cell = ref patch.Cells[j*Stride+i];
                if (MathF.Abs(rim)>MathF.Abs(cell.Rim)) cell.Rim = rim;
                if (MathF.Abs(ripple)>MathF.Abs(cell.Ripple)) cell.Ripple = ripple;
            }
        }
    }
}
#endif
