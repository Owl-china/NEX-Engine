#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public static class BattleSound
{
    // 单位投影相对战术视口中心的偏移。边缘和最大听距取较近者，超宽屏也不会听到全图。
    public static float Gain(float dx, float dy, float width, float height, float zoom, float minimum = .5f)
    {
        if (width <= 0 || height <= 0 || zoom <= minimum) return 0;
        float x = dx / Math.Min(width * .5f, 780f * zoom);
        float y = dy / Math.Min(height * .5f, 480f * zoom);
        float radius = MathF.Sqrt(x * x + y * y);
        return Smooth((zoom - minimum) / .75f) * Smooth((1f - radius) / .78f);
    }

    private static float Smooth(float value)
    {
        float t = Math.Clamp(value, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static bool EngineRunning(Unit u) =>
        u.IsAircraft && !u.IsDead && !u.IsLoaded && !u.IsDockedOnCarrier &&
        (u.Altitude > .01f || u.IsHelicopter && u.RotorSpeed > .01f);
}

/// <summary>起步判定独立于相机和播放结果。转向、换路、切回画面都不能重新触发。</summary>
public sealed class DriveStarts
{
    private readonly HashSet<Unit> _rolling = new();

    public void BeginFrame() => _rolling.RemoveWhere(static u =>
        u.IsDead || u.IsLoaded || !u.IsTrafficMoving);

    public bool Started(Unit unit) => !unit.IsAircraft && unit.IsTrafficMoving &&
        unit.MovedThisStep && !unit.IsLoaded && !unit.IsDead && _rolling.Add(unit);

    public void Clear() => _rolling.Clear();
}
#endif
