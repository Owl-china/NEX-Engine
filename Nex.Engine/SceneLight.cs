using System;
using System.Globalization;

namespace Nex.Engine;

/// <summary>
/// 原版体素光照参数。引擎的着色公式照搬原版：先算法线与光向的直射分量，
/// 再算法线与「光向 + 视向」半角向量的高光分量，两者相加后乘以档位系数
/// 得到体素调色板（.vpl）里的明暗档位。.vpl 自带 32 档，档位越高越亮，
/// 所以这里不再自己乘 RGB 亮度系数，也不做冷暖着色。
///
/// 光向取自原版渲染器的默认值（指向光源，模长 1）：
/// 屏幕上看是「右上方偏高的斜射光」，与 RA2 载具顶盖最亮、左前侧次之、
/// 右后侧最暗的观感一致。z 为负是因为模型坐标的 z 轴指向屏幕上方，
/// 光从上方打下来时指向光源的分量沿 -z。
///
/// 视向固定为模型坐标的 +z（等距视角从正上方看模型），
/// 高光用的半角向量由光向和视向相加得到。
///
/// 四个参数都可以用环境变量在启动时覆盖，方便反复试光而不必改代码：
///   RA2_LIGHT_DIR=x,y,z   指向光源的方向，例如 0.2,0.91,-0.36
///   RA2_LIGHT_ALPHA=n     高光分母常数，默认 3，越大高光越散
///   RA2_LIGHT_SCALE=n     档位系数，默认 16，越大整体越亮、越容易夹顶
/// 不设置时一律等于原版默认值，行为与改动前完全一致。
/// </summary>
public static class SceneLight
{
    /// <summary>原版默认的指向光源方向：x=0.2013, y=0.9101, z=-0.3622。</summary>
    private const float DefaultDirectionX = 0.2013022f;
    private const float DefaultDirectionY = 0.9101138f;
    private const float DefaultDirectionZ = -0.3621709f;

    /// <summary>原版默认的高光分母常数。</summary>
    private const float DefaultAlpha = 3f;

    /// <summary>原版默认的档位系数：直射 + 高光 乘这个数落到 32 档里。</summary>
    private const float DefaultLevelScale = 16f;

    /// <summary>指向光源的方向（默认值见上，运行时可由环境变量覆盖）。</summary>
    public static float DirectionX { get; private set; } = DefaultDirectionX;
    public static float DirectionY { get; private set; } = DefaultDirectionY;
    public static float DirectionZ { get; private set; } = DefaultDirectionZ;

    /// <summary>高光半角向量：光向与视向 (0,0,1) 相加后归一化。</summary>
    public static float HalfX { get; private set; }
    public static float HalfY { get; private set; }
    public static float HalfZ { get; private set; }

    /// <summary>原版高光分母常数：f2 = cos / (Alpha - (Alpha - 1) · cos)。</summary>
    public static float Alpha { get; private set; } = DefaultAlpha;

    /// <summary>「直射 + 高光」换算成明暗档位时的系数，默认 16。</summary>
    public static float LevelScale { get; private set; } = DefaultLevelScale;

    /// <summary>.vpl 的明暗档数，同时也是「直射 + 高光」换算出的档位上限。</summary>
    public const int Sections = 32;

    // 实时模型采用 Z 向上的场景坐标。保留手动试光参数及烘焙精灵原有约定。
    public static System.Numerics.Vector3 UnitSun => System.Numerics.Vector3.Normalize(
        DirectionX == DefaultDirectionX && DirectionY == DefaultDirectionY && DirectionZ == DefaultDirectionZ
        ? new System.Numerics.Vector3(-1f, .02f, 1.02f)
        : new System.Numerics.Vector3(DirectionX, DirectionY, MathF.Max(.2f, .78f - DirectionZ)));

    static SceneLight()
    {
        RecomputeHalfVector();
        ApplyEnvironment();
    }

    /// <summary>
    /// 手动设定光照参数，方便离线对比不同光向的效果。
    /// 传 null 的项保持当前值；改完会按新光向重算半角向量。
    /// </summary>
    public static void Configure(float? directionX = null, float? directionY = null,
        float? directionZ = null, float? alpha = null, float? levelScale = null)
    {
        if (directionX is not null) DirectionX = directionX.Value;
        if (directionY is not null) DirectionY = directionY.Value;
        if (directionZ is not null) DirectionZ = directionZ.Value;
        if (alpha is not null) Alpha = MathF.Max(1.01f, alpha.Value);
        if (levelScale is not null) LevelScale = MathF.Max(0f, levelScale.Value);

        RecomputeHalfVector();
    }

    /// <summary>恢复原版默认值。</summary>
    public static void Reset()
    {
        Configure(DefaultDirectionX, DefaultDirectionY, DefaultDirectionZ, DefaultAlpha, DefaultLevelScale);
    }

    /// <summary>读取 RA2_LIGHT_* 环境变量；没设置或写错时保持默认值。</summary>
    public static void ApplyEnvironment()
    {
#if NEX_ALPHA
        // α 稳定版固定使用原版光照参数，不读取任何调参环境变量，保证画面可复现
        return;
#else
        var direction = Environment.GetEnvironmentVariable("RA2_LIGHT_DIR");
        if (!string.IsNullOrWhiteSpace(direction))
        {
            var parts = direction.Split(',');
            if (parts.Length == 3
                && TryParse(parts[0], out var x) && TryParse(parts[1], out var y) && TryParse(parts[2], out var z))
            {
                Configure(x, y, z);
            }
        }

        if (TryParse(Environment.GetEnvironmentVariable("RA2_LIGHT_ALPHA"), out var alpha))
            Configure(alpha: alpha);

        if (TryParse(Environment.GetEnvironmentVariable("RA2_LIGHT_SCALE"), out var scale))
            Configure(levelScale: scale);
#endif
    }

    private static bool TryParse(string? text, out float value)
    {
        value = 0f;
        return !string.IsNullOrWhiteSpace(text)
            && float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static void RecomputeHalfVector()
    {
        var x = DirectionX;
        var y = DirectionY;
        var z = DirectionZ + 1f; // 视向 (0,0,1)

        var length = MathF.Sqrt(x * x + y * y + z * z);
        if (length <= 1e-6f)
        {
            HalfX = 0f;
            HalfY = 0f;
            HalfZ = 1f;
            return;
        }

        HalfX = x / length;
        HalfY = y / length;
        HalfZ = z / length;
    }
}
