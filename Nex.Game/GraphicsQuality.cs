#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

// 数值也是 interface.json 的持久化编号，只能在末尾追加。Auto 仅用于偏好，不能作为素材等级。
public enum QualityLevel { Auto = 0, VeryLow = 1, Low = 2, Medium = 3, High = 4, Ultra = 5 }

/// <summary>进图时确定的视觉配置。禁止驱动模拟、碰撞、视野和随机数序列。</summary>
public sealed partial record GraphicsQuality
{
    private GraphicsQuality(QualityLevel level, Table table)
    {
        Level = level;
        int i = (int)level - 1;
        TerrainFactor = table.Row(nameof(TerrainFactor), 1, 4, n => n is 1 or 2 or 4)[i];
        CacheMiB = table.Row(nameof(CacheMiB), 48, 1024)[i];
        PrefetchRings = table.Row(nameof(PrefetchRings), 0, 4)[i];
        RootSide = table.Row(nameof(RootSide), 32, 256, n => n is 32 or 64 or 128 or 256)[i];
        RootBudgetMultiplier = table.Row(nameof(RootBudgetMultiplier), 1, 4)[i];
        CoverPercent = table.Row(nameof(CoverPercent), 0, 100)[i];
        ParticlePercent = table.Row(nameof(ParticlePercent), 0, 100)[i];
        BeamGlowLayers = table.Row(nameof(BeamGlowLayers), 0, 4)[i];
        PowerDetail = table.Row(nameof(PowerDetail), 0, 4)[i];
        ConsoleLightLayers = table.Row(nameof(ConsoleLightLayers), 0, 4)[i];
        FootWaveSegments = table.Row(nameof(FootWaveSegments), 12, 36)[i];
        HullWashSamples = table.Row(nameof(HullWashSamples), 2, 6)[i];
        AuroraSamples = table.Row(nameof(AuroraSamples), 8, 24)[i];
        ColumnSamples = table.Row(nameof(ColumnSamples), 9, 30)[i];
        LensDropLimit = table.Row(nameof(LensDropLimit), 1, 256)[i];

        bool Enabled(string name) => (int)level >= table.Minimum(name);
        SceneryShadows = Enabled(nameof(SceneryShadows));
        MountainShadows = Enabled(nameof(MountainShadows));
        FieldDetail = Enabled(nameof(FieldDetail));
        CloudShadows = Enabled(nameof(CloudShadows));
        CloudRelief = CloudShadows && Enabled(nameof(CloudRelief));
        LightShafts = CloudShadows && Enabled(nameof(LightShafts));
        CloudDetail = CloudShadows && Enabled(nameof(CloudDetail));
        VolcanicAshDetail = Enabled(nameof(VolcanicAshDetail));
        VolcanicScatter = Enabled(nameof(VolcanicScatter));
        VolcanicRefraction = Enabled(nameof(VolcanicRefraction));
        PowerRefraction = Enabled(nameof(PowerRefraction));
        DrawerGlass = Enabled(nameof(DrawerGlass));
        LensRefraction = Enabled(nameof(LensRefraction));
        WeatherBlur = Enabled(nameof(WeatherBlur));
        HeatDistortion = Enabled(nameof(HeatDistortion));
    }

    public QualityLevel Level { get; }
    public int TerrainFactor { get; }
    public int CacheMiB { get; }
    public int PrefetchRings { get; }
    internal int RootSide { get; }
    internal int RootBudgetMultiplier { get; }
    public int CoverPercent { get; }
    public int ParticlePercent { get; }
    public int BeamGlowLayers { get; }
    public int PowerDetail { get; }
    public bool PowerRefraction { get; }
    public int PowerBranches(int full) => Allows(QualityLevel.Low) ? Math.Max(1,ParticleCount(full)) : 0;
    public int ConsoleLightLayers { get; }
    public bool DrawerGlass { get; }
    public int FootWaveSegments { get; }
    public bool FieldDetail { get; }
    internal bool SnowRims => Allows(QualityLevel.Low);
    internal bool SnowTread => FieldDetail;
    public bool CloudShadows { get; }
    public bool LightShafts { get; }
    public bool CloudRelief { get; }
    public bool CloudDetail { get; }
    public bool SceneryShadows { get; }
    public bool MountainShadows { get; }
    public bool VolcanicAshDetail { get; }
    public bool VolcanicScatter { get; }
    public bool VolcanicRefraction { get; }
    public bool LensRefraction { get; }
    public bool WeatherBlur { get; }
    public bool HeatDistortion { get; }
    public bool UseVolcanicSheet(long bytes) => VolcanicAshDetail && bytes == 768L * 768 * 4;
    public int VentSparks(int mouths) => 55 + ParticleCount(300 / Math.Max(1,mouths));
    public int VentSteamPercent => WeatherCount(100);
    public int AshArcBranches => !VolcanicAshDetail?0:VolcanicScatter?3:2;
    // 每舷的压水采样上限。只影响局部水纹，不改变舰体浮力的取样。
    public int HullWashSamples { get; }
    public int BreakupParticles => 16 + ParticleCount(80);
    public bool Allows(QualityLevel minimum) => minimum >= QualityLevel.VeryLow && Level >= minimum;
    public int ParticleCount(int full) => (int)((long)Math.Max(0, full) * ParticlePercent / 100);

    // 同一粒子终生使用同一取样结果，缩放或切镜时不会反复出现。保留基本烟迹。
    internal bool CrashParticleVisible(int seed,bool smoke) =>
        ((uint)seed*37u)%100 < (smoke ? WeatherCount(100) : ParticleCount(100));

    public int AuroraSamples { get; }
    public int LensDropLimit { get; }
    public int ColumnSamples { get; }
    public int WindShedCount => ParticleCount(14);
    public int WindTrailDetail => 2+ParticleCount(9);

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

    // 场景资源仅有基础、Detail、Ultra 三层。启用 Detail 的档位可下调，缺图仍按原顺序回落。
    internal T? FieldVariant<T>(Func<QualityLevel,T?> tryLoad) where T : struct =>
        !FieldDetail ? null : Level < QualityLevel.High ? tryLoad(QualityLevel.High)
        : Variant<T?>(tryLoad, QualityLevel.High);

    private static Settings presets = Settings.Default;
    public static GraphicsQuality Active { get; private set; } = presets.Resolve(QualityLevel.Medium, 0, 0, 0);

    // 仅更新下次入场使用的候选表。已进入的场景及其后台任务保留当前快照。
    internal static void Reload(string? path) => presets = Settings.Load(path);

    public static GraphicsQuality Resolve(QualityLevel choice, long dedicatedMiB, int width, int height) =>
        presets.Resolve(choice, dedicatedMiB, width, height);

    internal static QualityLevel? Override { get; } =
        Enum.TryParse<QualityLevel>(Environment.GetEnvironmentVariable("NEX_QUALITY"), true, out var value)
        && Enum.IsDefined(value) ? value : null;

    internal static GraphicsQuality Selected(int width, int height) =>
        Resolve(Override ?? CommandSettings.Quality, SpriteRenderer.DedicatedVideoMiB, width, height);

    internal static void BeginScene(int width, int height)
    {
        Active = Selected(width, height);
        Console.WriteLine($"Quality {Active.Level} | {width}x{height} | VRAM {SpriteRenderer.DedicatedVideoMiB} MiB | Ground {Active.TerrainFactor}x" +
            $" | Cache {Active.CacheMiB} MiB | WetGlass={Active.LensRefraction} Blur={Active.WeatherBlur} Heat={Active.HeatDistortion}");
    }
}
#endif
