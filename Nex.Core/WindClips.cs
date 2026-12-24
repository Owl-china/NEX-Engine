#if NEX_BETA
using System;
using System.IO;
using System.Numerics;

namespace Nex.Core;

public sealed partial class SeaWaves
{
    private const int Side = 144;
    private const int Pixels = Side * Side;
    private const int ClipCount = 5;

    // NXW1 保存有符号高度。整局共享压缩数据，每个海面只展开正在用的两帧。
    private static Lazy<byte[]> Source(string name, int frames) => new(() =>
    {
        using var stream = typeof(SeaWaves).Assembly.GetManifestResourceStream($"Nex.Wind.{name}.nxw")
            ?? throw new InvalidDataException($"缺少风浪网格 {name}");
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x3157584E || reader.ReadInt32() != Side ||
            reader.ReadInt32() != frames || reader.ReadInt32() != Fps ||
            stream.Length != 16 + frames * Pixels)
            throw new InvalidDataException($"风浪网格格式有误 {name}");
        var data = new byte[frames * Pixels];
        stream.ReadExactly(data);
        return data;
    });

    private static readonly Lazy<byte[]>[] Sources =
    {
        Source("Breeze", 137), Source("Cross", 163), Source("Whitecaps", 181),
        Source("Squall", 199), Source("Groundswell", 227)
    };

    private sealed class Clip
    {
        private int _frame = -1;
        private float[] _a = new float[Pixels], _b = new float[Pixels];

        private static void Decode(float[] dest, byte[] data, int frame)
        {
            int offset = frame * Pixels;
            for (int i = 0; i < Pixels; i++)
                dest[i] = unchecked((sbyte)data[offset + i]) * (1f / 127f);
        }

        public void Add(float[] mix, byte[] data, double time, float weight)
        {
            int count = data.Length / Pixels;
            double at = time * Fps % count;
            int frame = (int)at;
            if (frame != _frame)
            {
                if (_frame >= 0 && frame == (_frame + 1) % count) (_a, _b) = (_b, _a);
                else Decode(_a, data, frame);
                Decode(_b, data, (frame + 1) % count);
                _frame = frame;
            }
            float b = (float)(at - frame) * weight;
            var wa = new Vector<float>(weight - b);
            var wb = new Vector<float>(b);
            for (int i = 0; i < Pixels; i += Vector<float>.Count)
                (new Vector<float>(mix, i) + new Vector<float>(_a, i) * wa +
                    new Vector<float>(_b, i) * wb).CopyTo(mix, i);
        }
    }

    // 各类浪群独立涨落，持续同一风向也会有前后两股不同的浪。
    // 细碎风纹的坡度很大，限制其高度以免投影后看起来像细密的亮点。
    internal static void WindMix(double seconds, float strength, Span<float> weights)
    {
        float Pulse(double frequency, double phase) =>
            .5f + .5f * (float)Math.Sin(seconds * frequency + phase);
        float storm = Math.Clamp((strength - .4f) / .6f, 0f, 1f);
        weights[0] = (.09f + .24f * Pulse(.41, .3)) * (1f - .80f * storm);
        weights[1] = .12f + .66f * Pulse(.31, -2.1);
        weights[2] = (.18f + .72f * Pulse(.37, .1)) * (1f - .47f * storm);
        weights[3] = (.16f + .94f * storm) * (.36f + .64f * Pulse(.47, 2.6));
        weights[4] = .15f + (.52f + .34f * storm) * Pulse(.24, 3.8);
        float power = 0;
        foreach (var w in weights) power += w * w;
        float scale = 1f / MathF.Sqrt(power);
        for (int i = 0; i < weights.Length; i++) weights[i] *= scale;
    }

    private sealed class WindBank
    {
        private readonly Clip[] _clips = { new(), new(), new(), new(), new() };
        private readonly float[] _mix = new float[Pixels];

        public void Sample(double time, float strength)
        {
            Span<float> weights = stackalloc float[ClipCount];
            WindMix(time, strength, weights);
            Array.Clear(_mix);
            for (int i = 0; i < ClipCount; i++)
                _clips[i].Add(_mix, Sources[i].Value, time, weights[i]);
        }

        // 对角风会把同一片浪头复制到半个周期外。两股慢速横流沿不同轴线
        // 改变波前的弯曲程度，再从小网格直接双线性取样，避免额外模糊一次。
        public void Accumulate(float[] surface, int dx, int dy, float scale, double time)
        {
            Span<float> along = stackalloc float[Grid];
            Span<float> across = stackalloc float[Grid];
            int phase = (int)(time * 1777 % Cycle);
            int drift = (int)(time * 1271 % Cycle);
            const float rate = Side / (float)Grid;
            for (int k = 0; k < Grid; k++)
            {
                along[k] = 6.7f * Sine[(256 * k - phase) & 65535] + 1.9f * Sine[(512 * k + drift) & 65535];
                across[k] = 8.1f * Sine[(256 * k + drift) & 65535] + 1.5f * Sine[(768 * k - phase) & 65535];
            }
            for (int y = 0; y < Grid; y++)
            {
                float startU = 3 * Side - dy * y * rate + along[y];
                float startV = 3 * Side - dx * y * rate + .48f * across[y];
                for (int x = 0; x < Grid; x++)
                {
                    float u = startU - dx * x * rate + .72f * across[x];
                    float v = startV + dy * x * rate - along[x];
                    int col = (int)u % Side, next = col == Side - 1 ? 0 : col + 1;
                    int a = (int)v % Side * Side, b = a == Pixels - Side ? 0 : a + Side;
                    float top = float.Lerp(_mix[a + col], _mix[a + next], u - (int)u);
                    float bottom = float.Lerp(_mix[b + col], _mix[b + next], u - (int)u);
                    surface[y * Grid + x] += scale * float.Lerp(top, bottom, v - (int)v);
                }
            }
        }
    }

    private WindBank? _bank;
    // Blender 主浪沿 -X 行进。整数旋转让八个来向在网格边界连续。
    private static readonly (int X, int Y)[] WindAxes =
    {
        (-1, -1), (0, -1), (1, -1), (1, 0),
        (1, 1), (0, 1), (-1, 1), (-1, 0)
    };

    public float WindActivity
    {
        get
        {
            float total = 0;
            foreach (float w in _windWeights) total += w;
            return Math.Min(1f, total * 2.8f);
        }
    }

    private void ApplyWind(float[] surface)
    {
        float activity = WindActivity;
        if (activity == 0) return;
        (_bank ??= new WindBank()).Sample(_elapsed, Strength);
        float baseWeight = 1f - .58f * activity * activity * (3f - 2f * activity);
        float power = 0;
        foreach (float w in _windWeights) power += w * w;
        float gain = Amplitude * MathF.Sqrt((1f - baseWeight * baseWeight) / power);
        for (int i = 0; i < Area; i++) surface[i] *= baseWeight;
        for (int i = 0; i < _windWeights.Length; i++)
        {
            if (_windWeights[i] == 0) continue;
            var (dx, dy) = WindAxes[i];
            _bank.Accumulate(surface, dx, dy, gain * _windWeights[i], _elapsed);
        }
    }
}
#endif
