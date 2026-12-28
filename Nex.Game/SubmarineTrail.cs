#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 粒子留在世界坐标中。每艘艇独立计时和采样，避免帧率或绘制次数改变排气量。
    private sealed partial class SubmarineTrail(int id)
    {
        private readonly Random _plume = new(349 ^ id);
        private readonly List<(Vector2 Point, float Alpha)> _glints = new();
        private float _gasAt, _sprayAt, _born = -10;
        private Vector2 _pulse, _bearing;
        private float _strength;
        private readonly record struct Bubble(Vector2 Pos, Vector2 Drift, float Depth, float Size, float Born, float Lift, float Alpha, float Phase);
        private readonly record struct Spray(Vector2 Pos, Vector2 Drift, float Speed, float Size, float Born, float Alpha);
        private readonly record struct Foam(Vector2 Pos, Vector2 Drift, float Size, float Born, float Life, float Alpha);
        private readonly List<Bubble> _gas = new();
        private readonly List<Spray> _drops = new();
        private readonly List<Foam> _froth = new();
        private float U() => _plume.NextSingle();
        private float Signed() => 2 * U() - 1;

        private static void Discard<T>(List<T> items, int i)
        {
            items[i] = items[^1];
            items.RemoveAt(items.Count - 1);
        }

        public void Advance(Ra2Game game, Unit ship, Voyage track, bool crossed)
        {
            float now = game._sea.Time;
            var m = track.Motion.Current;
            var f = new Vector2(m.Cos, m.Sin);
            var r = new Vector2(-f.Y, f.X);
            var center = track.Position + new Vector2(.5f);
            if (crossed)
            {
                _born = now;
                _pulse = center + f * (ship.DiveRequested ? .09f : .62f);
                _bearing = f;
                _strength = ship.DiveRequested ? .62f : 1;
            }
            game._oceanMesh.RegisterSubmarine(center, _pulse, _bearing, now - _born, _strength);
            // 处于遮挡边界时上层绘制可能被跳过，限制积压量。
            if (_gas.Count > 950) _gas.RemoveRange(0, _gas.Count - 950);
            if (_drops.Count > 1400) _drops.RemoveRange(0, _drops.Count - 1400);
            if (_froth.Count > 2100) _froth.RemoveRange(0, _froth.Count - 2100);
            float detail = Math.Clamp(game.Zoom * .45f, .18f, 1);
            if (_gasAt < now - .1f) _gasAt = now;
            while (_gasAt <= now)
            {
                if (track.Speed > .15f || ship.DiveProgress is > 0 and < 1)
                {
                    var stern = center + f * (m.Surge - track.Shape.Length * .91f) + r * m.Sway;
                    VentGas(ship, track, f, r, stern, Math.Clamp(track.Speed / 1.6f, 0, 1), _gasAt, detail);
                }
                _gasAt += 1f / 15;
            }
            if (_sprayAt < now - .1f) _sprayAt = now;
            while (_sprayAt <= now)
            {
                EmitSpray(game, ship, track, _sprayAt, detail);
                _sprayAt += 1f / 30;
            }
        }


        private void VentGas(Unit ship, Voyage track, Vector2 f, Vector2 r, Vector2 stern, float power, float now, float detail)
        {
            var m = track.Motion.Current;
            float ballast = MathF.Sin(MathF.PI * ship.DiveDepth);
            float z = -m.Heave;
            float bell = ship.DiveRequested ? .68f : 1;
            if (z < .14f) return;
            float size = .08f + .14f * ballast;
            var center = track.Position + new Vector2(.5f) + f * m.Surge + r * m.Sway;
            for (int i = 0; i < MathF.Floor(38 * ballast * bell * detail); i++)
            {
                int side = i % 2 == 0 ? -1 : 1;
                float length = .31f * (i % 4 < 2 ? -1 : 1) + Signed() * .085f;
                Vector2 pos = center + f * length + r * side * (.178f + Signed() * .022f);
                var dir = side * r * (.08f + .2f * U()) + f * (.25f + .18f * Signed());
                var depth = z - length * MathF.Sin(m.Pitch) - .11f;
                if (depth > .04f)
                    _gas.Add(new(pos, dir, depth, .08f + size * U(), now - U() * .063f, .78f + .63f * U(), .47f + .48f * U(), U() * 6));
            }
            for (int i = 0; i < 6 * power * detail; i++)
            {
                var pos = stern + f * (-.12f - .14f * U()) + r * Signed() * .044f;
                _gas.Add(new(pos, -f * (.22f + .46f * U()) + r * .11f * Signed(), z - .06f, .075f + .116f * U(), now - .062f * U(),
                    .26f + .5f * U(), .36f * power, U() * 6));
            }
        }

        public void DrawBubbles(Ra2Game game)
        {
            float now = game._sea.Time, k = TileHeight * game.Zoom;
            for (int i = _gas.Count - 1; i >= 0; i--)
            {
                var b = _gas[i];
                float age = now - b.Born;
                float z = b.Depth - age * b.Lift;
                var p = b.Pos + b.Drift * age + new Vector2(MathF.Sin(8 * age + b.Phase), MathF.Cos(11 * age - b.Phase)) * .021f;
                float lifetime=_flooding ? MathF.Min(3.5f,b.Depth/b.Lift+.42f) : 1.48f;
                if (age >= lifetime || !game.WaterPoint(p, out var q, out float wave))
                {
                    Discard(_gas, i);
                    continue;
                }
                if (z + wave <= 0)
                {
                    if (b.Alpha > .4f)
                        _froth.Add(new(p, b.Drift * .5f, .018f + U() * .032f, now, .32f + .22f * U(), .55f));
                    Discard(_gas, i); continue;
                }
                q.Y += k * (z + wave);
                float a = .7f * b.Alpha * Math.Clamp(age * 7, 0, 1) * Math.Clamp((lifetime - age) * 2, 0, 1) * MathF.Exp(-(_flooding?.55f:.91f) * z);
                float radius = game.Zoom * b.Size * (1.12f + .61f * age) * 1.62f;
                game.Renderer.FillGlow(q.X, q.Y, radius * 2.1f, radius * 2.1f, .41f, .71f, .83f, a * .17f, 8);
                game.Renderer.AddCircle(q.X, q.Y, radius, radius * .91f, .47f, .68f, .76f, .38f * a, 7);
                game.Renderer.AddCircle(q.X - .27f * radius, q.Y - .35f * radius, radius * .58f, radius * .41f, .87f, .98f, 1, a * .96f, 6);
            }
        }

        private void EmitSpray(Ra2Game game, Unit ship, Voyage track, float now, float detail)
        {
            _glints.Clear();
            int samples = (int)(44 * detail);
            var m = track.Motion.Current;
            var f = new Vector2(m.Cos, m.Sin); var r = new Vector2(-f.Y, f.X);
            var center = track.Position + new Vector2(.5f) + f * m.Surge + r * m.Sway;
            float rising = ship.DiveRequested ? 0 : MathF.Sin(MathF.PI * ship.DiveProgress);
            float transit = MathF.Sin(MathF.PI * ship.DiveProgress);
            float wake = Math.Clamp(track.Speed / 1.4f, 0, 1);
            if (m.Heave <= -.77f || (wake < .01f && transit <= 0)) return;
            for (int side = -1; side <= 1; side += 2)
                for (int j = 0; j < samples; j++)
                {
                    float h = (j + U()) / samples;
                    float x = 1.04f - h * 2.04f;
                    float y = (.035f + .182f * MathF.Sqrt(MathF.Max(0, 1 - x * x))) * side;
                    var p = center + f * x + r * y;
                    if (!game.WaterPoint(p, out _, out float wave)) continue;
                    float z = m.Heave + 1.225f * x * MathF.Sin(m.Pitch) - wave;
                    float rail = z + .208f;
                    float edge = Math.Clamp(1 - MathF.Abs(rail - .055f) / .24f, 0, 1);
                    float bow = Math.Clamp((x - .63f) * 3.1f, 0, 1);
                    float open = Math.Clamp((rail + .12f) * 5, 0, 1);
                    float breakage = Math.Clamp(edge * (1.08f * rising + .39f * transit + .115f * wake) + open * bow * .73f * wake, 0, 1);
                    if (breakage <= 0) continue;
                    if (side < 0 && x < .59f && z > -.12f) breakage *= .12f;
                    if (U() < .65f * breakage)
                    {
                        var drift = r * side * (.22f + .31f * U() + .39f * breakage) + f * (.12f + Signed() * .29f);
                        _froth.Add(new(p + r * Signed() * .04f, drift, .018f + U() * .049f, now, .43f + .58f * U(), (.36f + U() * .48f) * MathF.Sqrt(breakage)));
                    }
                    if (U() < breakage * .8f)
                    {
                        var drift = r * side * (.45f + .87f * U()) + f * (.31f + Signed() * .64f);
                        _drops.Add(new(p, drift, (.54f + U() * 1.67f) * (.47f + breakage * .69f), .1f + .23f * U(), now, .36f + .47f * U()));
                    }
                    if (rail > 0)
                    {
                        float a = (.016f + .17f * bow * wake + .063f * rising) * open;
                        _glints.Add((p, a));
                    }
                }
        }

        public void DrawSpray(Ra2Game game)
        {
            float now = game._sea.Time, k = TileHeight * game.Zoom;
            foreach (var (point, alpha) in _glints)
                if (game.WaterPoint(point, out var screen, out _))
                    game.Renderer.FillGlow(screen.X, screen.Y, k * .09f, k * .048f, .76f, .93f, 1, alpha, 12);
            for (int i = _froth.Count - 1; i >= 0; i--)
            {
                var b = _froth[i];
                float age = now - b.Born, t = age / b.Life;
                if (t >= 1) { Discard(_froth, i); continue; }
                var p = b.Pos + b.Drift * (age / (1 + age * 1.5f));
                if (!game.WaterPoint(p, out var q, out _)) continue;
                float rad = k * b.Size * (.49f + .7f * t), a = .79f * b.Alpha * (1 - t) * (1 - t);
                game.Renderer.FillGlow(q.X, q.Y, rad * 2.5f, rad * 1.6f, .49f, .65f, .76f, a * .14f, 10);
                game.Renderer.FillGlow(q.X, q.Y, rad * 1.24f, rad * .87f, .68f, .82f, .89f, a * .6f, 8);
                game.Renderer.AddCircle(q.X, q.Y, rad * .39f, rad * .25f, .86f, .93f, .97f, a * .5f, 6);
            }
            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                var b = _drops[i];
                float age = now - b.Born, t = age * 4.1f / b.Speed;
                var p = b.Pos + b.Drift * age;
                if (t >= 1) { Discard(_drops, i); _froth.Add(new(p, b.Drift * .22f, .029f, now, .3f, .32f)); continue; }
                if (!game.WaterPoint(p, out var q, out _)) continue;
                q.Y -= k * age * (b.Speed - 4.1f * age);
                var velocity = new Vector2(b.Drift.X - b.Drift.Y, (b.Drift.X + b.Drift.Y) * .5f - b.Speed + 8.2f * age);
                var tail = q - velocity * (.013f * k);
                float radius = game.Zoom * b.Size;
                game.Renderer.AddLine(q.X, q.Y, tail.X, tail.Y, radius, .88f, .97f, 1, b.Alpha * (1 - .65f * t));
                game.Renderer.FillGlow(q.X, q.Y, radius * 2.25f, radius * 2.25f, .94f, 1, 1, b.Alpha * .58f, 7);
            }
        }
    }
}
#endif
