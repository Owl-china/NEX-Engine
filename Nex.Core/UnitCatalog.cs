using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 单位占地尺寸（格）：宽是垂直于车体的横向尺寸，长是沿车体朝向的纵向尺寸。
/// 两个单位的占地矩形只要相交就算压在一起，因此 1×2 的长条车会真的占两格，
/// 而不是用一个圆来近似。
/// </summary>
public readonly struct Footprint
{
    public Footprint(float width, float length)
    {
        Width = width;
        Length = length;
    }

    public float Width { get; }

    public float Length { get; }

    public static Footprint Square(float side) => new(side, side);
}

/// <summary>
/// 单位转向由 MotionRules 按规则表的单位制换算。未加载运动表时保留旧版默认值。
/// </summary>
public static class UnitCatalog
{
    public const float Rot = 5f;
    public const float TurretRot = 6f;

    /// <summary>原版逻辑帧率。</summary>
    public const float LogicFramesPerSecond = 15f;

    /// <summary>模型折算出来的占地单边上下限（格）：太小会叠在一起，太大说明包围盒异常。</summary>
    private const float MinAutoFootprint = 0.35f;
    private const float MaxAutoFootprint = 3f;

    /// <summary>
    /// 手动指派的占地尺寸（格），宽 × 长，优先于 VXL 自动折算。
    /// 给长条车之类的单位指定方块占地就写在这里，例如矿车按横 1 格、长 2 格：
    /// { "harv", new Footprint(1f, 2f) }
    /// 反过来，想让它只占 1 格写成 new Footprint(1f, 1f) 即可。
    /// </summary>
    private static readonly Dictionary<string, Footprint> ManualFootprints = new();
#if NEX_BETA
    private static readonly HashSet<string> MediaInfantry = new(System.StringComparer.OrdinalIgnoreCase);
    public static void RegisterMediaInfantry(string type) => MediaInfantry.Add(type);
#endif

    /// <summary>游戏层按体素模型的俯视轮廓登记过的占地尺寸。</summary>
    private static readonly Dictionary<string, Footprint> ModelFootprints = new();

    /// <summary>炮口到单位中心的距离（格），由游戏层按炮管/炮塔体素登记；未登记为 0。</summary>
    private static readonly Dictionary<string, float> MuzzleLengths = new();

    /// <summary>
    /// 是否为步兵。单位和载具一样只按缩小后的体积碰撞体判定，步兵可以挤在同一格里；
    /// 格子占位表只用于寻路与出厂找空位，不再作为「一格一个兵」的硬阻挡。
    /// </summary>
    public static bool IsInfantry(string type)
    {
#if NEX_BETA
        if (InfantryRules.Get(type) != null || MediaInfantry.Contains(type)) return true;
#endif
#if NEX_BETA
        // β：苏军步兵与盟军步兵一样，按小体积碰撞体处理
        if (type is "flakt" or "shk" or "ivan" or "deso" or "terror" or "boris" or "lunr"
            or "adog" or "ggi" or "jumpjet" or "spy" or "ghost" or "tany" or "cleg"
            or "ccomand" or "ptroop" or "snipe" or "civan" or "dog")
            return true;
#endif
        return type is "gi" or "cons" or "engineer";
    }

    /// <summary>
    /// 能否压平树木、碎石这类地形障碍：重型载具推得动，轻型车辆与步兵会被挡住。
    /// 想多给几个类型「碾压」的权限，改这里的类型表即可。
    /// </summary>
    public static bool CrushesDecorations(string type) => type is "bfort" or "mtnk" or "harv";

    /// <summary>
    /// 旧版飞机的最低转向速度（度/秒）：原版 ROT=3 换算只有 45 度/秒，
    /// 配合 7 格/秒的巡航速度会拐出近 9 格的半径，机头半天转不过来；
    /// 给一个下限后仍然必须转出可见的弧线，不会原地掉头。
    /// </summary>
    public const float MinAircraftTurnRate = 120f;

    /// <summary>
    /// 该类型车体的转向速度（度/秒）。返回 0 表示瞬时转向：
    /// 步兵是 8 向 SHP 行走帧，原版换向本身是即时的，不参与体素那套平滑转头。
    /// </summary>
    public static float BodyTurnRateFor(string type)
    {
        var rule = UnitRules.Get(type);
        if (rule is null)
            return 0f;
        var rate = MotionRules.DegreesPerSecond(rule.Rot, rule.MotionHz);

        // 飞机必须沿机头方向飞行，转向速度决定转弯半径；给一个可玩的下限
        if (rule.Aircraft && rule.MotionHz == 0f)
            rate = MathF.Max(rate, MinAircraftTurnRate);

        return rate;
    }

    /// <summary>
    /// 该类型炮塔的转向速度（度/秒）。返回 0 表示没有独立炮塔：
    /// 步兵只能整个身体转向目标，载具的炮塔则独立于车体转向。
    /// Beta 中需要独立转速时，在 rules\rulesmd.beta.ini 对应段设置 TurretROT。
    /// </summary>
    public static float TurretTurnRateFor(string type) =>
        UnitRules.Get(type) is { } rule ? MotionRules.DegreesPerSecond(rule.TurretRot, rule.MotionHz) : 0f;

    /// <summary>
    /// 待机观察时炮塔的转向速度（度/秒）。ini 里写了 IdleTurretRot 就用它，
    /// 没写则取炮塔转速的 45%，转得比战斗瞄准慢，看起来才像在悠闲张望。
    /// </summary>
    public static float IdleTurretTurnRateFor(string type)
    {
        var rule = UnitRules.Get(type);
        if (rule is null)
            return 0f;

        return rule.IdleTurretRot > 0f
            ? MotionRules.DegreesPerSecond(rule.IdleTurretRot, rule.MotionHz)
            : MotionRules.DegreesPerSecond(rule.TurretRot, rule.MotionHz) * Unit.IdleWatchTurnScale;
    }

    /// <summary>
    /// 登记某类型的占地尺寸（格），由游戏层从 VXL 包围盒折算后调用。
    /// 手动表里已有的类型以手动值为准，模型尺寸只作后备。
    /// </summary>
    public static void RegisterFootprint(string type, float width, float length)
    {
        if (!float.IsFinite(width) || !float.IsFinite(length) || width <= 0f || length <= 0f)
            return;

        ModelFootprints[type] = new Footprint(
            Math.Clamp(width, MinAutoFootprint, MaxAutoFootprint),
            Math.Clamp(length, MinAutoFootprint, MaxAutoFootprint));
    }

    /// <summary>运行时手动指定某类型的占地（格），效果等同直接写进上方手动表。</summary>
    public static void SetFootprint(string type, float width, float length)
    {
        if (float.IsFinite(width) && float.IsFinite(length) && width > 0f && length > 0f)
            ManualFootprints[type] = new Footprint(Math.Min(width, 16f), Math.Min(length, 16f));
    }

    /// <summary>
    /// 登记某类型的炮口长度（格）：从单位中心沿炮管朝向到炮管末端的距离。
    /// 由游戏层读取炮管/炮塔体素的包围盒后调用，炮口闪光就能落在真正的枪口位置，
    /// 而不是所有载具都统一按半格偏出去。
    /// </summary>
    public static void RegisterMuzzleLength(string type, float cells)
    {
        if (cells <= 0f)
            return;

        MuzzleLengths[type] = cells;
    }

    /// <summary>
    /// 该类型的炮口长度（格）。返回 0 表示没有登记（该单位没有炮管体素），
    /// 调用方可以退回按是否有炮塔估算的默认值。
    /// </summary>
    public static float MuzzleLengthFor(string type)
        => MuzzleLengths.TryGetValue(type, out var cells) ? cells : 0f;

    /// <summary>
    /// 该类型的占地尺寸（格）。优先级：手动指派 &gt; VXL 模型折算 &gt; 内置默认值。
    /// 没有模型数据的类型（步兵、MOD 未提供 VXL 的单位）按内置的方块尺寸处理。
    /// </summary>
    public static Footprint FootprintFor(string type)
    {
        if (ManualFootprints.TryGetValue(type, out var manual))
            return manual;

        if (ModelFootprints.TryGetValue(type, out var model))
            return model;

#if NEX_BETA
        // β：苏军单位在没有 VXL 轮廓数据时的兜底占地
        if (IsInfantry(type))
            return Footprint.Square(0.6f);
        if (type is "bfort" or "smcv" or "dred" or "zep")
            return Footprint.Square(1.6f);
        if (type is "v3" or "dtruck" or "htk" or "hind" or "sapc" or "sqd")
            return Footprint.Square(1.0f);
#endif

        return type switch
        {
            "gi" or "cons" or "engineer" => Footprint.Square(0.6f),
            "fv" => Footprint.Square(0.88f),
            "harv" => Footprint.Square(0.9f),
            "gtnk" => Footprint.Square(0.86f),
            "htnk" => Footprint.Square(0.96f),
            "mtnk" or "ttnk" => Footprint.Square(1.1f),
            "mirage" => Footprint.Square(0.9f),
            "prism" => Footprint.Square(1f),
            "robo" => Footprint.Square(0.7f),
            "bfort" => Footprint.Square(1.6f),
            _ => Footprint.Square(0.8f),
        };
    }
}
