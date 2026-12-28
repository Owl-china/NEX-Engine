#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

// 数值也是 interface.json 的持久化编号，只能在末尾追加。Auto 仅用于偏好，不能作为素材等级。
public enum QualityLevel { Auto = 0, VeryLow = 1, Low = 2, Medium = 3, High = 4, Ultra = 5 }

/// <summary>进图时确定的视觉配置。禁止驱动模拟、碰撞、视野和随机数序列。</summary>
public sealed record GraphicsQuality
{
    private GraphicsQuality(QualityLevel level, int factor, int cacheMiB, int rings, int cover, int particles)
    {
        Level = level;
        TerrainFactor = factor;
        CacheMiB = cacheMiB;
        PrefetchRings = rings;
        CoverPercent = cover;
        ParticlePercent = particles;
    }

    public QualityLevel Level { get; }
    public int TerrainFactor { get; }
    public int CacheMiB { get; }
    public int PrefetchRings { get; }
    public int CoverPercent { get; }
    public int ParticlePercent { get; }
    public int BeamGlowLayers => (int)Level-1;
    public int PowerDetail => (int)Level-1;
    public bool PowerRefraction => Allows(QualityLevel.High);
    public int PowerBranches(int full) => Allows(QualityLevel.Low) ? Math.Max(1,ParticleCount(full)) : 0;
    public int ConsoleLightLayers => (int)Level-1;
    public bool DrawerGlass => Allows(QualityLevel.Medium);
    public int FootWaveSegments => 6 + 6 * (int)Level;
    public bool FieldDetail => Allows(QualityLevel.High);
    public bool CloudShadows => Allows(QualityLevel.Medium);
    public bool LightShafts => Allows(QualityLevel.High);
    public bool CloudRelief => Allows(QualityLevel.High);
    public bool CloudDetail => Allows(QualityLevel.Ultra);
    public bool SceneryShadows => Allows(QualityLevel.Low);
    public bool MountainShadows => Allows(QualityLevel.Medium);
    public bool VolcanicAshDetail => Allows(QualityLevel.Low);
    public bool VolcanicScatter => Allows(QualityLevel.Medium);
    public bool VolcanicRefraction => Allows(QualityLevel.High);
    public bool UseVolcanicSheet(long bytes) => VolcanicAshDetail && bytes == 768L * 768 * 4;
    public int VentSparks(int mouths) => 55 + ParticleCount(300 / Math.Max(1,mouths));
    public int VentSteamPercent => WeatherCount(100);
    public int AshArcBranches => !VolcanicAshDetail?0:VolcanicScatter?3:2;
    // 每舷的压水采样上限。只影响局部水纹，不改变舰体浮力的取样。
    public int HullWashSamples => (int)Level + 1;
    public int BreakupParticles => 16 + ParticleCount(80);
    public bool Allows(QualityLevel minimum) => minimum >= QualityLevel.VeryLow && Level >= minimum;
    public int ParticleCount(int full) => (int)((long)Math.Max(0, full) * ParticlePercent / 100);

    // 同一粒子终生使用同一取样结果，缩放或切镜时不会反复出现。保留基本烟迹。
    internal bool CrashParticleVisible(int seed,bool smoke) =>
        ((uint)seed*37u)%100 < (smoke ? WeatherCount(100) : ParticleCount(100));

    // 每档保留极光的带状结构和风柱的体积积分。
    public int AuroraSamples => Level switch
    {
        QualityLevel.VeryLow => 8, QualityLevel.Low => 11, QualityLevel.Medium => 14,
        QualityLevel.High => 18, _ => 24
    };
    // 镜头水珠只按视口计数，不乘地图面积。低档保留双高光，避免复制帧缓冲。
    public int LensDropLimit => Level switch
    {
        QualityLevel.VeryLow => 18, QualityLevel.Low => 38, QualityLevel.Medium => 92,
        QualityLevel.High => 156, _ => 206
    };
    public int WindShedCount => ParticleCount(14);
    public int WindTrailDetail => 2+ParticleCount(9);
    public int ColumnSamples => Level switch
    {
        QualityLevel.VeryLow => 9, QualityLevel.Low => 12, QualityLevel.Medium => 16,
        QualityLevel.High => 22, _ => 30
    };

    // 雨、雪是天气提示，即使关闭装饰粒子也要保留可见降水。
    public int WeatherCount(int full) => Math.Max((full+3)/4, ParticleCount(full));

    // 仅用于同一素材的可选增强版本。由调用者保留原图和原始锚点。
    public T? Variant<T>(Func<QualityLevel,T?> tryLoad, QualityLevel minimum = QualityLevel.Low)
    {
        if (minimum < QualityLevel.VeryLow) throw new ArgumentOutOfRangeException(nameof(minimum));
        for (var level = Level; level >= minimum; level--)
            if (tryLoad(level) is {} asset) return asset;
        return default;
    }

    private static readonly GraphicsQuality[] Profiles = [
        //                            地表倍率  缓存MiB  预取圈  草丛%  粒子%
        new(QualityLevel.VeryLow,       1,       48,     1,     0,    0),
        new(QualityLevel.Low,           1,       96,     1,    35,   25),
        new(QualityLevel.Medium,        2,      192,     1,    65,   55),
        new(QualityLevel.High,          2,      320,     2,   100,   80),
        new(QualityLevel.Ultra,         4,      640,     2,   100,  100)
    ];

    public static GraphicsQuality Active { get; private set; } = Profiles[2];

    public static GraphicsQuality Resolve(QualityLevel choice, long dedicatedMiB, int width, int height)
    {
        // 首次推荐的保守估计。共享显存不计作独显容量，用户可以手动指定。
        if (choice is < QualityLevel.VeryLow or > QualityLevel.Ultra)
        {
            long pixels = (long)width * height;
            long reserve = pixels > 5_000_000 ? 2048 : pixels > 2_500_000 ? 1024 : 0;
            choice = dedicatedMiB switch
            {
                < 1024 => QualityLevel.VeryLow,
                < 3072 => QualityLevel.Low,
                _ when dedicatedMiB >= 12288 + reserve => QualityLevel.Ultra,
                _ when dedicatedMiB >= 6144 + reserve => QualityLevel.High,
                _ => QualityLevel.Medium
            };
        }
        return Profiles[(int)choice - 1];
    }

    internal static QualityLevel? Override { get; } =
        Enum.TryParse<QualityLevel>(Environment.GetEnvironmentVariable("NEX_QUALITY"), true, out var value)
        && Enum.IsDefined(value) ? value : null;

    internal static GraphicsQuality Selected(int width, int height) =>
        Resolve(Override ?? CommandSettings.Quality, SpriteRenderer.DedicatedVideoMiB, width, height);

    internal static void BeginScene(int width, int height)
    {
        Active = Selected(width, height);
        Console.WriteLine($"Quality {Active.Level} | {width}x{height} | VRAM {SpriteRenderer.DedicatedVideoMiB} MiB | Ground {Active.TerrainFactor}x");
    }
}
#endif
