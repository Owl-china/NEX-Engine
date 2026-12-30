#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

/// <summary>船只只记录水线各段的压水行程。离开船舷的短波归水面所有。</summary>
public sealed class HullWash
{
    private struct Source
    {
        public Vector2 Offset, Normal;
        public float Span, Threshold, Travel, NextTime;
    }

    private readonly Source[] _sources;
    private Vector3 _previous;
    private bool _ready;

    public HullWash(HullProfile hull, int id, int samplesPerSide)
    {
        float length = hull.Length * 1.09f, beam = hull.Beam * 1.19f + .045f;
        int count = Math.Clamp((int)MathF.Ceiling(length * 2.7f), 2, Math.Clamp(samplesPerSide, 2, 6));
        _sources = new Source[2 * count + 2];
        int k = 0;
        void Add(Vector2 offset, Vector2 normal, float span)
        {
            // 不同船壳部位的排水行程略有差异，不用游戏随机数或全局振荡相位。
            float threshold = .0065f + .0035f * MathF.Sin(id * 2.39f + k * 4.14f);
            _sources[k++] = new Source { Offset = offset, Normal = Vector2.Normalize(normal),
                Span = span, Threshold = threshold };
        }

        float spacing = 2f * length / count;
        for (int side = -1; side <= 1; side += 2)
        for (int i = 0; i < count; i++)
        {
            float t = (2f * i + 1) / count - 1;
            float taper = t > 0 ? .48f : .22f;
            Add(new(t * length, side * beam * (1 - taper * t * t)),
                new(2 * taper * t * beam / length, side), spacing * 1.1f);
        }
        Add(new(length, 0), Vector2.UnitX, beam * 1.1f);
        Add(new(-length, 0), -Vector2.UnitX, beam * 1.35f);
    }

    public void Reset()
    {
        if (!_ready) return;
        foreach (ref var source in _sources.AsSpan()) source.Travel = source.NextTime = 0;
        _ready = false;
    }

    public void Advance(WakeField water, Vector2 center, ShipMotion pose, float speed,
        float surface, float time, float dt, float contactFoam=0)
    {
        if (speed >= .78f || surface <= 0 || dt > .25f)
        {
            Reset();
            return;
        }
        // 航向变化本身不产生垂向行程。局部高度与 ShipMotion.Orientation 的 Z 分量一致。
        Vector3 level = new(pose.Heave, MathF.Sin(pose.Pitch) * MathF.Cos(pose.Roll), MathF.Sin(pose.Roll));
        var drop = _previous - level;
        _previous = level;
        if (!_ready || dt <= 0)
        {
            _ready = true;
            return;
        }

        float travel = Math.Clamp((speed - .08f) / .70f, 0, 1);
        float strength = surface * (1 - travel * travel * (3 - 2 * travel));
        var forward = new Vector2(pose.Cos, pose.Sin);
        var right = new Vector2(-pose.Sin, pose.Cos);
        center += forward * pose.Surge + right * pose.Sway;
        foreach (ref var source in _sources.AsSpan())
        {
            var p = source.Offset;
            float dy = drop.X + p.X * drop.Y + p.Y * drop.Z;
            if (dy * source.Travel < 0) source.Travel = 0;
            source.Travel += dy;
            if (time < source.NextTime || MathF.Abs(source.Travel) < source.Threshold || dy == 0) continue;

            // 下压先隆起，抬升时水回填，先出现较轻的波谷。缓动时不会周期性刷出白圈。
            float push = MathF.Abs(dy) / dt;
            float power = strength * push / (.029f + push) * (dy > 0 ? 1f : -.68f);
            var normal = forward * source.Normal.X + right * source.Normal.Y;
            water.EmitShortWave(center + forward * p.X + right * p.Y, normal, source.Span, power, time, contactFoam);
            source.Travel = 0;
            source.NextTime = time + .32f + 18f * source.Threshold;
        }
    }
}

public sealed partial class WakeField
{
    // 不持有舰船或姿态引用。波峰的起点、法线及波速在产生时即固定在世界坐标中。
    private readonly record struct ShortWave(Vector2 Origin, Vector2 Normal, float Span,
        float Power, float Born, float Speed, float Foam = 0);
    private readonly List<ShortWave> _shortWaves = new();
    private const float ShortLifetime = 1.75f;

    // 船舷入水时沿外法线推开短浪。离开船体后仅保存释放点和方向。
    public void FloodRipple(Vector2 origin,Vector2 normal,float span,float power,float time)
    {
        if(power<=.015f || _water==null || _water.Ice?.Blocked((int)origin.X,(int)origin.Y)==true)return;
        float wet=power*_water.WaveFactor(origin.X,origin.Y);
        if(wet<=.01f)return;
        _shortWaves.Add(new(origin,normal,span,.60f*wet,time,.83f,.89f*wet));
    }

    internal void EmitShortWave(Vector2 origin, Vector2 normal, float span, float power, float time, float contactFoam=0)
    {
        if (MathF.Abs(power) < .025f || _water?.WaveFactor(origin.X, origin.Y) <= 0) return;
        _shortWaves.Add(new(origin, normal, MathF.Max(.38f, span), power, time,
            .73f + .22f * MathF.Abs(power), contactFoam*MathF.Max(0,power)));
    }

    private void AdvanceShortWaves(float time)
    {
        int keep = 0;
        for (int i = 0; i < _shortWaves.Count; i++)
        {
            var wave = _shortWaves[i];
            float age = time - wave.Born;
            if (age < 0 || age >= ShortLifetime) continue;
            float distance = age * wave.Speed;
            Vector2 front = wave.Origin + wave.Normal * distance;
            if (_water?.WaveFactor(front.X, front.Y) <= 0) continue;
            if (keep != i) _shortWaves[keep] = wave;
            keep++;
            if (_view is {} view && !view.Contains(front, 2 * wave.Span + 2)) continue;
            float fade = 1 - age / ShortLifetime;
            float power = wave.Power * MathF.Min(1, age * 8) * fade * (.6f + .4f * fade);
            if (MathF.Abs(power) > .004f)
                StampArc(front, wave.Normal, wave.Span + .29f * distance, .43f + .11f * distance, power,
                    wave.Foam * fade * fade);
        }
        _shortWaves.RemoveRange(keep, _shortWaves.Count - keep);
    }

    // 单个弧形波峰与相邻波谷。两端自然收窄，沿传播方向的高度积分为零。
    private void StampArc(Vector2 front, Vector2 normal, float span, float width, float power, float foam = 0,
        int firstRow = int.MinValue, int lastRow = int.MaxValue)
    {
        int n = _steps;
        float bend = .20f * span;
        float rx = MathF.Abs(normal.X) * (width + bend) + MathF.Abs(normal.Y) * span;
        float ry = MathF.Abs(normal.Y) * (width + bend) + MathF.Abs(normal.X) * span;
        int x0 = (int)MathF.Floor(front.X - rx), x1 = (int)MathF.Floor(front.X + rx);
        int y0 = (int)MathF.Floor(front.Y - ry), y1 = (int)MathF.Floor(front.Y + ry);
        if (_batching)
        {
            Queue(front, normal, span, width, power, foam, true, 0, true, y0, y1);
            return;
        }
        y0 = Math.Max(y0, firstRow);
        y1 = Math.Min(y1, lastRow);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            if (_water?.KindAt(x,y) == WaterKind.None) continue;
            int left = Math.Max(0, (int)MathF.Ceiling((front.X - rx - x) * n));
            int top = Math.Max(0, (int)MathF.Ceiling((front.Y - ry - y) * n));
            int endX = Math.Min(n, (int)((front.X + rx - x) * n));
            int endY = Math.Min(n, (int)((front.Y + ry - y) * n));
            Patch? patch = null;
            for (int j = top; j <= endY; j++)
            for (int i = left; i <= endX; i++)
            {
                float dx = x + i / (float)n - front.X, dy = y + j / (float)n - front.Y;
                float t = (dy * normal.X - dx * normal.Y) / span;
                float u = (dx * normal.X + dy * normal.Y + bend * t * t) / width;
                float edge = 1 - t*t, profile = 1 - u*u;
                if (edge <= 0 || profile <= 0) continue;
                patch ??= GetPatch(x,y);
                ref var v = ref patch.Cells[j * Stride + i];
                float shape = edge * edge * profile * profile;
                v.Ripple += power * shape * (1 - 7*u*u);
                if (foam > 0)
                {
                    v.Foam = MathF.Max(v.Foam, foam * shape * profile * profile);
                    v.Bubbles = MathF.Max(v.Bubbles, .72f * foam * shape);
                }
            }
        }
    }
}
#endif
