#if NEX_BETA
using System;

namespace Nex.Core;

/// <summary>
/// 风对飞行单位的实际作用力。风向沿用表现层的 8 向罗盘
/// （0=上，1=右上，2=右 … 7=左上，顺时针一圈，屏幕坐标 Y 向下），
/// 因此画面里往哪边飘的雨丝、落叶，就是飞机吃到的同一股风。
///
/// 规则：飞行方向与风向垂直时完全不受影响（倍率 1）；不垂直时才分顺风与逆风，
/// 机头与风的夹角越小效果越强——顺风最多加速到 200%，逆风最多减速到 20%。
/// 倍率再按当前风力（天气强度）线性缩放，没风或风停时回到 1。
/// </summary>
public static class WindForces
{
    /// <summary>顺风满力的速度倍率：机头与风向完全一致。</summary>
    public const float TailwindSpeedFactor = 2f;

    /// <summary>逆风满力的速度倍率：机头与风向完全相反。</summary>
    public const float HeadwindSpeedFactor = 0.2f;

    /// <summary>风向的屏幕单位向量（X 向右、Y 向下）：0 朝上，顺时针每档 45 度。</summary>
    public static (float X, float Y) Direction(int windDirection)
    {
        var angle = Normalize(windDirection) * MathF.PI / 4f;
        return (MathF.Sin(angle), -MathF.Cos(angle));
    }

    /// <summary>
    /// 当前风力（0~1）：只有刮风类天气才有风，暴风雨 / 沙尘暴 / 暴风雪的风比普通刮风更大，
    /// 与表现层风纹用的是同一组系数，保证受力强度和画面对得上。
    /// </summary>
    public static float Strength(WeatherType type, float intensity)
    {
        var level = Math.Clamp(intensity, 0f, 1f);
        if (type is not (WeatherType.Wind or WeatherType.Storm
            or WeatherType.Sandstorm or WeatherType.Blizzard))
        {
            return 0f;
        }

        return type switch
        {
            WeatherType.Storm => MathF.Min(1f, level * 1.2f),
            WeatherType.Sandstorm => MathF.Min(1f, level * 1.35f),
            WeatherType.Blizzard => MathF.Min(1f, level * 1.25f),
            _ => level,
        };
    }

    /// <summary>
    /// 机头方向与风向的夹角（0~π）。heading 是按屏幕坐标算出的弧度，
    /// 与 <see cref="Direction"/> 同一套坐标系；0 表示完全顺风，π 表示完全逆风。
    /// </summary>
    public static float AngleBetween(float heading, int windDirection)
    {
        var (windX, windY) = Direction(windDirection);
        var dot = MathF.Cos(heading) * windX + MathF.Sin(heading) * windY;
        return MathF.Acos(Math.Clamp(dot, -1f, 1f));
    }

    /// <summary>
    /// 飞行速度倍率。夹角 θ：0° 顺风 → 200%，90° 垂直 → 100%（完全不受影响），
    /// 180° 逆风 → 20%；0~90° 与 90~180° 各按线性过渡，所以垂直风向两侧的斜率不同，
    /// 但 90° 处正好落在 1，垂直飞行不受顺逆风影响。最后按风力强度缩放。
    /// </summary>
    public static float SpeedFactor(float heading, int windDirection, float strength)
    {
        var degrees = AngleBetween(heading, windDirection) * (180f / MathF.PI);

        var factor = degrees <= 90f
            ? 1f + (TailwindSpeedFactor - 1f) * (1f - degrees / 90f)
            : 1f - (1f - HeadwindSpeedFactor) * ((degrees - 90f) / 90f);

        var level = Math.Clamp(strength, 0f, 1f);
        return 1f + (factor - 1f) * level;
    }

    /// <summary>把任意整数风向折回 0~7，方便外部随意加减。</summary>
    public static int Normalize(int windDirection) => (windDirection % 8 + 8) % 8;
}
#endif
