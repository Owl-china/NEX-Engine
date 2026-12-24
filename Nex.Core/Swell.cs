#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class SeaWaves
{
    public WakeField Wakes { get; } = new();

    // 以 1/16 格的世界坐标取相位。长涌浪、斜向短浪和两组波包均独立于原始动画的回环。
    private const int Cycle = 65536;
    private static readonly float[] Sine = BuildSine();
    private int _longPhase, _crossPhase, _finePhase, _groupA, _groupB;
    private float _layerScale;

    // 渲染与船体使用同一个相位时钟和正弦表。
    public static ReadOnlySpan<float> RenderSine => Sine;
    public Vector4 RenderPhases => new(_groupA, _groupB, _longPhase, _crossPhase);
    public float RenderFine => _finePhase;
    public float RenderScale => _layerScale;
    public float RenderStorm => _storm * _storm * (3f - 2f * _storm);

    private static float[] BuildSine()
    {
        var table = new float[Cycle];
        for (int i = 0; i < Cycle; i++) table[i] = MathF.Sin(i * MathF.Tau / Cycle);
        return table;
    }

    private void AdvanceLayers()
    {
        int Phase(double radians) => (int)((_elapsed * radians % Math.Tau) * (Cycle / Math.Tau));
        _longPhase = Phase(1.137);
        _crossPhase = Phase(2.319);
        _finePhase = Phase(4.753);
        _groupA = Phase(.397);
        _groupB = Phase(.681);
        _layerScale = Amplitude;
        _movingDirty = true;
    }

    // 基础模型循环时继续平移采样域，并混合不同相位的斜向波，避免泡沫反复在同处破碎。
    private float[]? _moving;
    private bool _movingDirty = true;
    public ReadOnlySpan<float> MovingSurface
    {
        get
        {
            var source = Surface;
            _moving ??= new float[Area];
            if (!_movingDirty) return _moving;
            double a = (_elapsed * 2.731) % Grid, b = (_elapsed * 1.393) % Grid;
            int i = (int)a, j = (int)b;
            float u = (float)(a - i), v = (float)(b - j);
            // 上一行的横向插值正好是下一行的下边。末尾补一个周期端点，跨格采样也能连续读取。
            Span<float> previous = stackalloc float[Grid];
            Span<float> shifted = stackalloc float[Grid + 1];
            var horizontal = new Vector<float>(u);
            var vertical = new Vector<float>(v);
            for (int y = -1; y < Grid; y++)
            {
                var row = source.Slice(Index(0, y - j), Grid);
                row[i..].CopyTo(shifted);
                row[..i].CopyTo(shifted[(Grid - i)..]);
                shifted[Grid] = shifted[0];
                if (y == -1)
                {
                    for (int x = 0; x < Grid; x++)
                        previous[x] = float.Lerp(shifted[x], shifted[x + 1], u);
                    continue;
                }
                var interpolated = _moving.AsSpan(y * Grid, Grid);
                int col = 0;
                if (Vector.IsHardwareAccelerated)
                {
                    for (; col <= Grid - Vector<float>.Count; col += Vector<float>.Count)
                    {
                        var top = Vector.Lerp(new Vector<float>(shifted[col..]),
                            new Vector<float>(shifted[(col + 1)..]), horizontal);
                        var below = new Vector<float>(previous[col..]);
                        Vector.Lerp(top, below, vertical).CopyTo(interpolated[col..]);
                        top.CopyTo(previous[col..]);
                    }
                }
                for (; col < Grid; col++)
                {
                    float top = float.Lerp(shifted[col], shifted[col + 1], u);
                    interpolated[col] = float.Lerp(top, previous[col], v);
                    previous[col] = top;
                }
            }
            // 斜向采样按列跨行。分块读取，同一缓存行中的邻点在下一行立刻复用。
            const int block = 16;
            for (int start = 0; start < Grid; start += block)
            for (int y = 0; y < Grid; y++)
            for (int x = start; x < start + block; x++)
            {
                int p = y * Grid + x;
                _moving[p] = .94f * _moving[p] + .11f * source[Index(y + 97, 35 - x)];
            }
            ApplyWind(_moving);
            _movingDirty = false;
            return _moving;
        }
    }

    public readonly record struct Wave(float Height, float Group, float Ripple);

    public Wave LayerAt(int x, int y, float baseHeight)
    {
        // 显示和船体共用每个顶点的高度。包络调制波高，避免同一片海域同时进入静浪。
        var a = Sine[(107 * x - 151 * y - _groupA) & 65535];
        var b = Sine[(57 * x + 93 * y - _groupB) & 65535];
        var group = .89f + .17f * a + .105f * b;
        var swell = Sine[(241 * x - 307 * y - _longPhase) & 65535];
        var cross = Sine[(817 * x + 463 * y - _crossPhase) & 65535];
        var fine = Sine[(1307 * x - 2509 * y - _finePhase + (int)(cross * 4500)) & 65535];
        var ripple = .066f * cross + .021f * fine;
        var level = group * (baseHeight + _layerScale * (.18f * swell + ripple));
        return new Wave(Math.Clamp(level, -1f, 1f), group, ripple);
    }

    // 仅用于检查原始网格的周期与插值，独立于世界坐标的长波和船迹。
    internal float CarrierHeightAt(float x, float y) => Interpolate(x, y, false);

    public float HeightAt(float x, float y, WaterDepthMap? water = null)
    {
        var disturbance = Wakes.At(x, y);
        float wave = Interpolate(x, y, true);
        if (!DepthSwellActive || water == null) return CombineHeight(wave, disturbance.Height, 1);
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        float gain = StormGain(water, i, j, x-i, y-j, water.DepthAt(x,y));
        return CombineHeight(wave, disturbance.Height, gain);
    }

    private float Interpolate(float x, float y, bool layered)
    {
        var h = layered ? MovingSurface : Surface;
        int ix = (int)MathF.Floor(x * Steps), iy = (int)MathF.Floor(y * Steps);
        float u = x * Steps - ix, v = y * Steps - iy;
        var a = h[Index(ix, iy)];
        var b = h[Index(ix + 1, iy)];
        var c = h[Index(ix, iy + 1)];
        var d = h[Index(ix + 1, iy + 1)];
        if (layered)
        {
            a = LayerAt(ix, iy, a).Height;
            b = LayerAt(ix + 1, iy, b).Height;
            c = LayerAt(ix, iy + 1, c).Height;
            d = LayerAt(ix + 1, iy + 1, d).Height;
        }
        return float.Lerp(float.Lerp(a, b, u), float.Lerp(c, d, u), v);
    }
}
#endif
