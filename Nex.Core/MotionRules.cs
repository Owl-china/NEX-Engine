using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>移动和朝向的时间基准独立于渲染帧率、建造时间和武器冷却。</summary>
internal static class MotionRules
{
    public static float ReadHz(Dictionary<string, Dictionary<string, string>> sections)
    {
#if NEX_BETA
        if (sections.TryGetValue("NexMotion", out var options))
        {
            if (UnitRules.TryFloat(options, "FramesPerSecond", out var hz) && hz is >= 1f and <= 120f)
                return hz;
            return 45f;
        }
#endif
        return 0f;
    }

    public static float CellsPerSecond(float speed, float hz)
    {
        if (hz == 0f)
            return speed * UnitRules.SpeedCellsPerSecond;

        // 先截断每帧移动的距离，再换回格/秒，不能直接按百分比做浮点乘法。
        var distance = Math.Min(255, (int)Math.Clamp(speed, 0f, 100f) * 256 / 100);
        return distance * hz / 256f;
    }

    public static float DegreesPerSecond(float rot, float hz) =>
        hz > 0f ? Math.Clamp(rot, 0f, 127f) * (360f / 256f) * hz : rot * UnitCatalog.LogicFramesPerSecond;
}
