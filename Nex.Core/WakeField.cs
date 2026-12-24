#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

/// <summary>只在航迹经过的水格分配高度和泡沫。波包在世界空间独立推进，停车后仍有余波。</summary>
public sealed partial class WakeField
{
    public const float Lifetime = 5.2f;
    private const int MaxSteps = 8;
    private int _steps = MaxSteps;
    private View? _view;

    // 屏幕范围以等距投影后的格数表示。视野外只保留波包，不展开成逐顶点水面。
    public readonly record struct View(Vector2 Center, float HalfWidth, float HalfHeight, bool Distant)
    {
        public bool Contains(Vector2 p, float margin)
        {
            var q = p - Center;
            return MathF.Abs(q.X - q.Y) <= HalfWidth + margin &&
                   MathF.Abs(q.X + q.Y) * .5f <= HalfHeight + margin;
        }
    }
    private const int Stride = MaxSteps + 1;

    public struct Water
    {
        public float Height, Foam;
        // 水线短波只参与绘制，不能再喂给舰体浮力。
        public float Ripple, Rim;
        internal float Peak, Trough;
    }

    public sealed class Patch
    {
        internal int Steps;
        internal readonly Water[] Cells = new Water[Stride * Stride];
        public Water Sample(float u, float v)
        {
            int n = Steps;
            float x = u * n, y = v * n;
            int i = Math.Min((int)x, n - 1), j = Math.Min((int)y, n - 1);
            int p = j * Stride + i;
            var a = Cells[p];
            var b = Cells[p + 1];
            var c = Cells[p + Stride];
            var d = Cells[p + Stride + 1];
            x -= i;
            y -= j;
            return new Water
            {
                Height = float.Lerp(float.Lerp(a.Height, b.Height, x), float.Lerp(c.Height, d.Height, x), y),
                Foam = float.Lerp(float.Lerp(a.Foam, b.Foam, x), float.Lerp(c.Foam, d.Foam, x), y),
                Ripple = float.Lerp(float.Lerp(a.Ripple, b.Ripple, x), float.Lerp(c.Ripple, d.Ripple, x), y),
                Rim = float.Lerp(float.Lerp(a.Rim, b.Rim, x), float.Lerp(c.Rim, d.Rim, x), y)
            };
        }
    }

    private readonly Dictionary<(int, int), Patch> _tiles = new();
    private readonly Stack<Patch> _pool = new();
    private readonly List<Pulse> _pulses = new();
    private WaterDepthMap? _water;
    private struct Pulse
    {
        public Vector2 Origin, Forward;
        public float Beam, Power, Rate, Born, Turn;
        public bool PortBlocked, StarboardBlocked, Cushion;
    }

    public Patch? Tile(int x, int y) => _tiles.GetValueOrDefault((x, y));
    public int TileCount => _tiles.Count;
    public Water At(float x, float y)
    {
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        return Tile(i, j)?.Sample(x - i, y - j) ?? default;
    }

    public void Reset()
    {
        _pulses.Clear();
        _tiles.Clear();
        _pool.Clear();
        _water = null;
    }

    // 一帧只清理一次，再收集全部可见船只，最后统一给所有船取样。
    public void Begin(float time, WaterDepthMap? water = null, View? view = null)
    {
        _water = water;
        _view = view;
        _steps = view is { Distant: true } ? 4 : MaxSteps;
        foreach (var patch in _tiles.Values)
        {
            Array.Clear(patch.Cells);
            _pool.Push(patch);
        }
        _tiles.Clear();
        int count = 0;
        for (int i = 0; i < _pulses.Count; i++)
        {
            var pulse = _pulses[i];
            float age = time - pulse.Born;
            if (age < 0 || age >= Lifetime) continue;
            Spread(ref pulse, age);
            if (!pulse.PortBlocked || !pulse.StarboardBlocked) _pulses[count++] = pulse;
        }
        _pulses.RemoveRange(count, _pulses.Count - count);
    }

    public void Displace(Vector2 center, float heading, HullProfile hull, float speed, float turn,
        float time, bool emit)
    {
        if (speed < .08f) return;
        var (sin, cos) = MathF.SinCos(heading);
        var forward = new Vector2(cos, sin);
        var lateral = new Vector2(-sin, cos);
        float power = Math.Clamp((speed - .08f) / 1.65f, 0, 1) * Math.Clamp(.55f + .27f * hull.Mass, .65f, 1.18f);
        var bow = center + forward * hull.Length;
        var stern = center - forward * hull.Length * .91f;
        var beam = hull.Beam;
        // 艏前隆起，肩部向外分流，两舷中段水位回落。
        if (_view == null || _view.Value.Contains(center, 9))
        {
            Stamp(bow + .07f * forward, forward, .4f, beam * .76f + .12f, .235f * power, .79f * power);
            for (int s = -1; s <= 1; s += 2)
            {
                var outboard = lateral * s;
                var shoulder = Vector2.Normalize(forward - outboard * (.62f * beam / hull.Length));
                Stamp(bow - forward * (.32f * hull.Length) + outboard * (.82f * beam), shoulder,
                    hull.Length * .58f, .24f, .155f * power, .64f * power);
                Stamp(center + outboard * beam, forward, hull.Length * .78f, .35f, -.078f * power, .12f * power);
            }
            Stamp(stern, forward, .45f, beam * .74f, -.09f * power, .85f * power);
        }
        if (!emit) return;
        var pulse = new Pulse
        {
            Origin = stern, Forward = forward, Power = power, Beam = beam, Born = time,
            Rate = Math.Clamp(speed * .354f, .48f, 1.15f), Turn = Math.Clamp(turn, -1, 1)
        };
        Spread(ref pulse, 0);
        _pulses.Add(pulse);
    }

    public void IceImpact(IceDrift.Impact hit,float time)
    {
        if(hit.Strength<.10f)return;
        var pulse=new Pulse{
            Origin=hit.Point,Forward=hit.Forward,Beam=.27f,
            Power=hit.Strength*.91f,Rate=1.03f,Born=time,Turn=0};
        Spread(ref pulse,0);
        _pulses.Add(pulse);
    }

    // 气垫将水向裙边两侧排开，尾部留下两道扇形白沫。艇首没有排水舰的艏浪。
    public void Hover(Vector2 center, float heading, HullProfile hull, float speed, float time, bool emit)
    {
        if (_water == null || speed <= .06f) return;
        var (sin,cos) = MathF.SinCos(heading);
        var forward = new Vector2(cos,sin);
        var right = new Vector2(-sin,cos);
        float power = Math.Clamp((speed-.06f)/2.3f,0,1) * Math.Clamp(hull.Beam*1.9f+.1f,.64f,1);
        float beam = hull.Beam * 1.14f;
        var stern = center - forward*hull.Length*.82f;
        if (_view == null || _view.Value.Contains(center, 6))
        {
            for (int s=-1; s<=1; s+=2)
            {
                var skirt = center + right*(s*beam);
                float wash = power * _water.WaveFactor(skirt.X,skirt.Y);
                if (wash <= 0) continue;
                Stamp(skirt,forward,hull.Length*1.28f,.32f,.07f*wash,.69f*wash,true);
                Stamp(skirt-forward*hull.Length*.75f,forward,.48f,.34f,.12f*wash,.97f*wash,true);
            }
        }
        if (!emit) return;
        power *= _water.WaveFactor(stern.X,stern.Y);
        if (power <= 0) return;
        var pulse = new Pulse { Origin=stern, Forward=forward, Power=power, Beam=beam,
            Born=time, Rate=Math.Clamp(speed*.28f,.42f,.95f), Cushion=true };
        Spread(ref pulse,0);
        _pulses.Add(pulse);
    }

    private void Spread(ref Pulse w, float age)
    {
        var right = new Vector2(-w.Forward.Y, w.Forward.X);
        float life = w.Cushion ? 2.85f : Lifetime;
        if (age >= life) { w.PortBlocked = w.StarboardBlocked = true; return; }
        float fade = 1 - age / life;
        float amp = w.Power * fade * (.60f + .40f * fade);
        float width = w.Beam * .73f + w.Rate * age;
        bool visible = _view == null || _view.Value.Contains(w.Origin, 4 + 1.5f * width);
        // 波峰和后随波谷分开传播；连续释放时形成 V 字，转弯时旧波保持原切向。
        for (int s = -1; s <= 1; s += 2)
        {
            if (s < 0 ? w.PortBlocked : w.StarboardBlocked) continue;
            var outward = right * s;
            var pos = w.Origin + outward * width;
            if (_water != null && _water.WaveFactor(pos.X, pos.Y) <= 0)
            {
                if (s < 0) w.PortBlocked = true;
                else w.StarboardBlocked = true;
                continue;
            }
            if (!visible) continue;
            if (w.Cushion)
            {
                float intensityAtEdge = amp * (_water?.WaveFactor(pos.X,pos.Y) ?? 1);
                float radiusAtEdge = .36f + .09f * age;
                var axis = (w.Forward-.27f*outward)*.965f;
                Stamp(pos,axis,.51f,radiusAtEdge,.088f*intensityAtEdge,.84f*intensityAtEdge,true);
                // 细碎气泡沿尾裙内侧拉开，与两边传播的波峰逐渐分离。
                var trail = w.Origin + outward * (.58f*w.Beam + .08f*MathF.Sin(9*w.Born+s+3*age));
                float foam = intensityAtEdge * fade * (_water?.WaveFactor(trail.X,trail.Y) ?? 1);
                Stamp(trail,w.Forward,.52f,.34f+.14f*age,-.054f*foam,foam,true);
                continue;
            }
            float intensity = amp * (1 - s * .36f * w.Turn);
            float radius = .28f + .045f * age;
            var tangent = (w.Forward - .354f * outward) * .9427f;
            Stamp(pos, tangent, .43f, radius, .195f * intensity, .69f * intensity * fade);
            if (age > .33f)
                Stamp(pos - outward * radius, tangent, .44f, radius, -.114f * intensity, 0);
        }
        // 尾桨涡带随时间扩散，双股紊流逐渐混合。横波在两条尾浪之间交替起伏。
        if (w.Cushion || !visible || age > 3.9f) return;
        float spin = w.Born * 9.7f + age * 3.5f;
        float wake = amp * (1 - age / 3.9f);
        var jet = w.Origin - w.Forward * (.28f * age);
        if (age > 1.7f || _steps == 4)
        {
            Stamp(jet, w.Forward, .48f, .36f + .28f * w.Beam + age * .09f,
                .06f * wake * MathF.Sin(7.5f * age), .65f * wake);
            return;
        }
        float swirl = MathF.Sin(spin) * .075f;
        for (int s = -1; s <= 1; s += 2)
        {
            var p = jet + right * (s * (.24f * w.Beam + .044f * age) + swirl);
            Stamp(p, w.Forward, .4f, .13f + .22f * w.Beam + age * .085f,
                .067f * wake * MathF.Sin(7.5f * age + s), wake * (.75f + s * swirl * 2f));
        }
    }

    private Patch GetPatch(int x, int y)
    {
        if (_tiles.TryGetValue((x,y), out var tile)) return tile;
        tile = _pool.Count > 0 ? _pool.Pop() : new Patch();
        tile.Steps = _steps;
        _tiles[(x,y)] = tile;
        return tile;
    }

    // 椭圆核在边界一阶连续。相邻格按相同的绝对网格坐标计算公共顶点。
    private void Stamp(Vector2 center, Vector2 axis, float length, float width, float height, float foam,
        bool waterOnly = false)
    {
        int n = _steps;
        float rx = MathF.Abs(axis.X) * length + MathF.Abs(axis.Y) * width;
        float ry = MathF.Abs(axis.Y) * length + MathF.Abs(axis.X) * width;
        int x0 = (int)MathF.Floor(center.X - rx), x1 = (int)MathF.Floor(center.X + rx);
        int y0 = (int)MathF.Floor(center.Y - ry), y1 = (int)MathF.Floor(center.Y + ry);
        float il = 1 / length, iw = 1 / width;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            if (waterOnly && _water?.KindAt(x,y) == WaterKind.None) continue;
            int left = Math.Max(0, (int)MathF.Ceiling((center.X - rx - x) * n));
            int top = Math.Max(0, (int)MathF.Ceiling((center.Y - ry - y) * n));
            int endX = Math.Min(n, (int)((center.X + rx - x) * n));
            int endY = Math.Min(n, (int)((center.Y + ry - y) * n));
            Patch? tile = null;
            for (int j = top; j <= endY; j++)
            for (int i = left; i <= endX; i++)
            {
                float dx = x + i / (float)n - center.X, dy = y + j / (float)n - center.Y;
                float a = (dx * axis.X + dy * axis.Y) * il;
                float b = (dy * axis.X - dx * axis.Y) * iw;
                float f = 1 - a * a - b * b;
                if (f <= 0) continue;
                tile ??= GetPatch(x,y);
                ref var v = ref tile.Cells[j * Stride + i];
                f *= f;
                float delta = height * f;
                v.Peak = MathF.Max(delta, v.Peak);
                v.Trough = MathF.Min(delta, v.Trough);
                v.Height = v.Peak + v.Trough;
                v.Foam = MathF.Max(v.Foam, foam * f);
            }
        }
    }
}
#endif
