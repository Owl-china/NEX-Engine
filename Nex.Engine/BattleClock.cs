#if NEX_BETA
using System;

namespace Nex.Engine;

/// <summary>只驱动对局逻辑。交互与绘制仍按显示帧运行，长暂停最多补算六步。</summary>
public sealed class BattleClock
{
    public const float Step = 1f / 60f;
    private double _pending;
    public float Fraction => (float)_pending;

    public int Advance(float seconds)
    {
        if (!(seconds > 0) || !float.IsFinite(seconds)) return 0;
        _pending += Math.Min(0.1, seconds) * 60d;
        var count = Math.Min(6, (int)(_pending + 1e-7));
        _pending = Math.Max(0, _pending - count);
        return count;
    }

    public void Reset() => _pending = 0;
}
#endif
