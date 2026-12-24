using System;
using System.Collections.Generic;

namespace Nex.Engine;

/// <summary>
/// 昼夜环境光：整个场景共用一张全局调色，随时间缓慢循环。
///
/// 体素与非体素素材在烘焙/加载时已经带上了「正午太阳」的明暗，这里不再重算光照，
/// 而是把整帧统一做一次乘法调色：白天乘 1（原样），黄昏压暗并偏暖，午夜压到四成并偏冷蓝。
/// 乘法在绘制完世界、绘制界面之前执行，所以 HUD 永远不会被夜色吃掉。
/// </summary>
public static class DayNightCycle
{
    /// <summary>一个完整昼夜的秒数。开场是正午，因此开局不会突然变黑。</summary>
    public const float DayLengthSeconds = 240f;

    private static readonly (float R, float G, float B) Noon = (1.00f, 1.00f, 1.00f);
    private static readonly (float R, float G, float B) Dusk = (0.93f, 0.77f, 0.60f);
    private static readonly (float R, float G, float B) Night = (0.36f, 0.42f, 0.56f);

    /// <summary>由运行时间折算的昼夜相位：0 正午、0.25 日落、0.5 午夜、0.75 日出。</summary>
    public static float Phase(float elapsed) => (elapsed / DayLengthSeconds) % 1f;

    /// <summary>把时钟（0~24 小时）折成同一套相位，抓帧时用来锁定某个时段。</summary>
    public static float PhaseOfHour(float hour)
    {
        var phase = (hour / 24f + 0.5f) % 1f;
        return phase < 0f ? phase + 1f : phase;
    }

    /// <summary>按相位取全局乘法调色。亮度走余弦曲线：正午 1、午夜 0，黄昏与黎明正好一半。</summary>
    public static (float R, float G, float B) AmbientAt(float phase)
    {
        var brightness = 0.5f + 0.5f * MathF.Cos(phase * MathF.PI * 2f);

        // 亮度高于一半时从黄昏过渡到正午，低于一半时从午夜过渡到黄昏
        if (brightness >= 0.5f)
            return Blend(Dusk, Noon, (brightness - 0.5f) * 2f);

        return Blend(Night, Dusk, brightness * 2f);
    }

    private static (float R, float G, float B) Blend(
        (float R, float G, float B) from, (float R, float G, float B) to, float t)
        => (from.R + (to.R - from.R) * t,
            from.G + (to.G - from.G) * t,
            from.B + (to.B - from.B) * t);
}

/// <summary>临时点光源：位置用地图格坐标，半径以格为单位，强度按 0~1 量级取。</summary>
public readonly struct PointLight
{
    public PointLight(float x, float y, float radius, float intensity, float r, float g, float b)
    {
        X = x;
        Y = y;
        Radius = radius;
        Intensity = intensity;
        R = r;
        G = g;
        B = b;
    }

    public float X { get; }

    public float Y { get; }

    /// <summary>光照半径（格）。</summary>
    public float Radius { get; }

    /// <summary>中心强度，越大光池越亮。</summary>
    public float Intensity { get; }

    public float R { get; }

    public float G { get; }

    public float B { get; }
}

/// <summary>
/// 每帧重建的光源集合：先 Begin 设定环境光，再把当帧的炮口闪光、爆炸火球、
/// 燃烧残骸与受损建筑的火点加进来，渲染层按半径把它们画成加色光池。
///
/// 光源只描述「哪里有多亮」，不参与碰撞、寻路或伤害结算，
/// 因此整套系统是纯表现层，删掉也不会影响游戏逻辑。
/// </summary>
public sealed class LightField
{
    private readonly List<PointLight> _lights = new();

    /// <summary>当前环境光（乘法调色），白天为纯白。</summary>
    public (float R, float G, float B) Ambient { get; private set; } = (1f, 1f, 1f);

    public IReadOnlyList<PointLight> Lights => _lights;

    /// <summary>开始新的一帧：清掉上一帧的临时光源并写入环境光。</summary>
    public void Begin((float R, float G, float B) ambient)
    {
        Ambient = ambient;
        _lights.Clear();
    }

    /// <summary>加入一个临时点光源；强度或半径非正时直接忽略。</summary>
    public void Add(float x, float y, float radius, float intensity, float r, float g, float b)
    {
        if (radius <= 0f || intensity <= 0f)
            return;

        _lights.Add(new PointLight(x, y, radius, intensity, r, g, b));
    }
}
