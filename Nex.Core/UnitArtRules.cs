using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

/// <summary>
/// 一辆载具的美术规则，对应原版 art(md).ini 里的同名段。
/// 原版并不直接用 rules.ini 的类型名去找模型：类型名只是逻辑名，
/// 真正决定用哪份 VXL/HVA 的是 art 段里的 Image=。
/// </summary>
public sealed class UnitArtRule
{
    /// <summary>模型基名（art 的 Image=，没写时等于类型名）。车体是 &lt;Image&gt;.vxl。</summary>
    public string Image = string.Empty;

    /// <summary>是否为体素模型（art 的 Voxel=yes）。</summary>
    public bool IsVoxel = true;

    /// <summary>是否有独立炮塔（art 的 Turret=yes），对应 &lt;Image&gt;tur.vxl。</summary>
    public bool HasTurret;

    /// <summary>是否有独立炮管，对应 &lt;Image&gt;barl.vxl。</summary>
    public bool HasBarrel;

    /// <summary>是否套用玩家阵营色（art 的 Remapable=yes）。</summary>
    public bool Remapable = true;

    /// <summary>
    /// 模型大小（世界体素缩放）：一格地形宽度 × 这个值就是模型的原生尺寸。
    /// 对应本地 art 扩展键 ModelScale=，默认 0.6，与引擎统一体素比例一致。
    /// </summary>
    public float ModelScale = UnitArtRules.DefaultModelScale;

    /// <summary>
    /// 航母甲板机位（舰体坐标）：每项为（前进, 横向, 高度），前两项单位格，高度是距水面的格数。
    /// 对应 art 段的 DeckPad0/1/2=前进,横向,高度；没写就是内置的三机位。
    /// </summary>
    public (float Forward, float Lateral, float Height)[]? DeckPads;

    /// <summary>
    /// 这艘船实际可用的甲板机位数（DeckPadCount=）：航母 3 个，
    /// 驱逐舰这种只带一架鱼鹰的船写 1。没写时按 3 个处理。
    /// </summary>
    public int DeckPadCount = 3;

    /// <summary>
    /// 飞机停靠时（航母甲板 / 机场停机坪）的绘制倍率（DockScale=）。
    /// 只对飞机生效；没写时沿用引擎默认：舰载 0.6、机场停机 1.0。
    /// </summary>
    public float? DockScale;

    /// <summary>
    /// 飞机爬到巡航高度后的绘制倍率（CruiseScale=）。只对固定翼飞机生效；
    /// 没写时沿用引擎默认的 1.25。
    /// </summary>
    public float? CruiseScale;

    /// <summary>
    /// 炮塔开火动画的帧数：大于 0 时按 &lt;炮塔基名&gt;1.vxl、2.vxl … 逐帧播放一组炮塔模型，
    /// 播放完自动回到静态炮塔，期间不能准备下一次攻击。光棱坦克为 3 帧（sreftur1~3.vxl）。
    /// </summary>
    public int TurretAnimFrames;
}

/// <summary>
/// 载具美术规则表：把引擎类型名映射到 art(md).ini 的段，并解析 Image / Voxel / Turret / Remapable。
/// 启动时由 Ra2Game 读 ra2.mix 里的 art(md).ini，再用工程目录下可编辑的 rules\artmd.ini 覆盖。
/// 读不到文件时用下面的内置值，与当前引擎硬编码的模型文件名保持一致。
/// </summary>
public static class UnitArtRules
{
    /// <summary>默认模型大小：一格地形宽度按 0.6 倍换算成体素模型的屏幕尺寸。</summary>
    public const float DefaultModelScale = 0.6f;

    /// <summary>引擎类型名 → art(md).ini 段名。</summary>
    private static readonly Dictionary<string, string> SectionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gtnk"] = "GTNK",
        ["htnk"] = "HTNK",
        ["mtnk"] = "MTNK",
        ["ttnk"] = "TTNK",
        ["fv"] = "FV",
#if NEX_BETA
        ["harv"] = "CMIN",
#else
        ["harv"] = "HARV",
#endif
        ["mirage"] = "RTNK",
        ["prism"] = "SREF",
        ["robo"] = "ROBO",
        ["lcrf"] = "LCRF",
        ["orca"] = "FALC",
        ["beag"] = "BEAG",
        ["shad"] = "SHAD",
        ["orca_cv"] = "ORCA_CV",
        ["beag_cv"] = "BEAG_CV",
        ["carrier"] = "CARRIER",
        ["dest"] = "DEST",
        ["asw"] = "ASW",
        ["sub"] = "SUB",
    };

    private static readonly Dictionary<string, UnitArtRule> Rules = CreateDefaults();

    private static Dictionary<string, UnitArtRule> CreateDefaults() => new(StringComparer.OrdinalIgnoreCase)
    {
        // 灰熊：车体 gtnk.vxl + 炮塔 gtnktur.vxl + 炮管 gtnkbarl.vxl
        ["gtnk"] = new UnitArtRule { Image = "gtnk", HasTurret = true, HasBarrel = true },

        // 犀牛
        ["htnk"] = new UnitArtRule { Image = "htnk", HasTurret = true, HasBarrel = true },

        // 天启
        ["mtnk"] = new UnitArtRule { Image = "mtnk", HasTurret = true, HasBarrel = true },

        // 磁能坦克：原版只有炮塔体素，没有单列炮管
        ["ttnk"] = new UnitArtRule { Image = "ttnk", HasTurret = true },

        // 多功能步兵车：炮塔是 fvtur.vxl，同样没有单列炮管
        ["fv"] = new UnitArtRule { Image = "fv", HasTurret = true },

        // 矿车：art 里 Image=cmin，实际模型是 cmin.vxl，没有炮塔
        ["harv"] = new UnitArtRule { Image = "cmin" },

        // 幻影坦克：rules 里 Image=RTNK，模型 rtnktur.vxl 存在，但原版 Turret=no 不挂炮塔
        ["mirage"] = new UnitArtRule { Image = "rtnk" },

        // 光棱坦克：sref.vxl + sreftur.vxl，有独立炮塔、没有单列炮管
        ["prism"] = new UnitArtRule { Image = "sref", HasTurret = true, TurretAnimFrames = 3 },

        // 机器人坦克：robo.vxl + robotur.vxl，有独立炮塔
        ["robo"] = new UnitArtRule { Image = "robo", HasTurret = true },

        // 战斗要塞：art 里写的是 Image=SREF，但素材包里有独立的 bfrt.vxl，直接用本体模型
        ["bfort"] = new UnitArtRule { Image = "bfrt" },

        // 登陆艇：lcrf.vxl，没有炮塔
        ["lcrf"] = new UnitArtRule { Image = "lcrf" },

        // 入侵者战机：art 里 Image=FALC，模型 falc.vxl + falc.hva，没有炮塔
        ["orca"] = new UnitArtRule { Image = "falc" },

        // 黑鹰战机：beag.vxl + beag.hva，没有炮塔
        ["beag"] = new UnitArtRule { Image = "beag" },

        // 夜莺直升机：shad.vxl + shad.hva，没有炮塔
        ["shad"] = new UnitArtRule { Image = "shad" },

        // 舰载型：与陆基型共用同一套模型（falc / beag），只是造价更高、默认停航母
        ["orca_cv"] = new UnitArtRule { Image = "falc" },
        ["beag_cv"] = new UnitArtRule { Image = "beag" },

        // 航空母舰：甲板三机位靠 art 段的 DeckPad0/1/2 手动调整
        ["carrier"] = new UnitArtRule { Image = "carrier" },

        // 驱逐舰：用不带鱼鹰的舰体 destwo.vxl，后甲板的空停机圈就是鱼鹰的机位；
        // 鱼鹰作为独立单位（asw）停在那里，起飞后甲板自然就是空的。
        // 机位坐标按 destwo.vxl 的包围盒换算：停机圈在舰尾约 -0.55 格，甲板高 0.6 格
        ["dest"] = new UnitArtRule
        {
            Image = "destwo",
            DeckPadCount = 1,
            DeckPads = new[] { (-0.55f, 0f, 0.6f) },
        },

        // 鱼鹰反潜机：原版 asw.vxl（黄色机身 + 双旋翼），由驱逐舰自带。
        // 停甲板时会再乘 0.6 的“甲板倍率”，这里用 1.0 抵消，落到甲板上才和 dest.vxl 里
        // 原本烘死的鱼鹰一样大；飞起来仍是统一的巡航倍率
        ["asw"] = new UnitArtRule { Image = "asw", ModelScale = 1.0f },

        // 台风潜艇：原版 sub.vxl
        ["sub"] = new UnitArtRule { Image = "sub" },
    };

    /// <summary>
    /// 航母甲板三机位的默认值（舰体坐标）：沿舰体纵轴一列，整体略偏右舷，高度 0.6 格。
    /// art 段里没写 DeckPad* 时用这组数。
    /// </summary>
    public static readonly (float Forward, float Lateral, float Height)[] DefaultCarrierDeckPads =
    {
        (0.84f, 0.12f, 0.6f),
        (0.22f, 0.12f, 0.6f),
        (-0.40f, 0.12f, 0.6f),
    };

    /// <summary>恢复内置默认值，主要给单元测试隔离静态状态用。</summary>
    public static void Reset()
    {
#if NEX_BETA
        ResetPresentationOverrides();
#endif
        Rules.Clear();
        foreach (var pair in CreateDefaults())
            Rules[pair.Key] = pair.Value;
    }

    /// <summary>取某个类型的美术规则；未登记的类型返回 null，由调用方按类型名兜底。</summary>
    public static UnitArtRule? Get(string type) => Rules.TryGetValue(type, out var rule) ? rule : null;

    /// <summary>模型基名：art 的 Image=，没有就退回类型名。</summary>
    public static string ImageFor(string type) => Get(type)?.Image ?? type;

    /// <summary>
    /// 航母甲板机位：优先用 art 段里写的 DeckPad*，没写就用内置的三机位。
    /// 数值是舰体坐标（前进, 横向, 高度）。
    /// </summary>
    public static (float Forward, float Lateral, float Height)[] DeckPadsFor(string type)
        => Get(type)?.DeckPads ?? DefaultCarrierDeckPads;

    /// <summary>这艘船实际可用的甲板机位数：航母 3 个，驱逐舰 1 个（art 的 DeckPadCount=）。</summary>
    public static int DeckPadCountFor(string type)
    {
        var rule = Get(type);
        if (rule is null)
            return 3;

        var pads = DeckPadsFor(type).Length;
        return Math.Clamp(rule.DeckPadCount, 1, Math.Max(1, pads));
    }

    public static bool HasTurret(string type) => Get(type)?.HasTurret ?? false;

    public static bool HasBarrel(string type) => Get(type)?.HasBarrel ?? false;

    public static bool Remapable(string type) => Get(type)?.Remapable ?? true;

    public static bool IsVoxel(string type) => Get(type)?.IsVoxel ?? true;

    /// <summary>某类型的模型大小（世界体素缩放），默认 0.6。</summary>
    public static float ModelScaleFor(string type) => Get(type)?.ModelScale ?? DefaultModelScale;

#if NEX_BETA
    // 名称指向实际文件，同一模型在不同阵营、配色和逻辑型号下共用一次标定。
    private static readonly Dictionary<string, float> TranslationUnits = new(StringComparer.OrdinalIgnoreCase);
    public static bool EmptyFireUsesReady { get; private set; } = true;
    public static void ResetPresentationOverrides()
    {
        TranslationUnits.Clear();
        EmptyFireUsesReady = true;
    }
    public static float? HvaUnitsFor(string name) =>
        TranslationUnits.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(name), out float units) ? units : null;
#endif

    /// <summary>车体的 VXL 文件名。</summary>
    public static string VoxelNameFor(string type) => ImageFor(type) + ".vxl";

    /// <summary>车体动画的 HVA 文件名（原版与 VXL 同名）。</summary>
    public static string HvaNameFor(string type) => ImageFor(type) + ".hva";

    /// <summary>炮塔 VXL 文件名：原版约定为 &lt;Image&gt;tur.vxl。</summary>
    public static string TurretVoxelNameFor(string type) => ImageFor(type) + "tur.vxl";

    /// <summary>炮管 VXL 文件名：原版约定为 &lt;Image&gt;barl.vxl。</summary>
    public static string BarrelVoxelNameFor(string type) => ImageFor(type) + "barl.vxl";

    /// <summary>
    /// 用 art(md).ini 文本覆盖默认值。段落先按引擎类型名映射（GTNK、HARV…），
    /// 映射不到时再按类型名原样查找；只有写出来的键才会改变现有值。
    /// </summary>
    public static void LoadFromIni(string iniText)
    {
        var sections = Parse(iniText);
#if NEX_BETA
        if (sections.TryGetValue("InfantryFrames", out var infantry) &&
            infantry.TryGetValue("EmptyFireUsesReady", out var fallback))
            EmptyFireUsesReady = ReadBool(fallback, EmptyFireUsesReady);
        if (sections.TryGetValue("HvaUnitsPerVoxel", out var translations))
            foreach (var (file, text) in translations)
                if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                    && value >= 1 && value <= 256) TranslationUnits[file] = value;
#endif

        foreach (var pair in SectionNames)
        {
            if (!sections.TryGetValue(pair.Value, out var section))
                continue;

            var rule = Rules.TryGetValue(pair.Key, out var existing)
                ? existing
                : (Rules[pair.Key] = new UnitArtRule { Image = pair.Key });
            Apply(section, rule);
        }
    }

    private static void Apply(Dictionary<string, string> section, UnitArtRule rule)
    {
        // art 里的 Image 大小写随作者喜好（Image=MYTANK），引擎内部的类型名与混编库查找
        // 都按小写处理，这里统一归一化，后面拼出的文件名才不会出现 MYTANK.vxl 这种不一致
        if (section.TryGetValue("Image", out var image) && !string.IsNullOrWhiteSpace(image))
            rule.Image = image.Trim().ToLowerInvariant();

        if (section.TryGetValue("Voxel", out var voxel))
            rule.IsVoxel = ReadBool(voxel, rule.IsVoxel);

        if (section.TryGetValue("Turret", out var turret))
            rule.HasTurret = ReadBool(turret, rule.HasTurret);

        // 原版 art 没有 Barrel= 这个键，炮管是按文件名约定去找的；
        // 这里额外支持它，方便 MOD 显式关掉某个坦克的单列炮管
        if (section.TryGetValue("Barrel", out var barrel))
            rule.HasBarrel = ReadBool(barrel, rule.HasBarrel);

        if (section.TryGetValue("Remapable", out var remapable))
            rule.Remapable = ReadBool(remapable, rule.Remapable);

        // 模型大小：本地扩展键，用来单独调整某个单位的体素缩放
        if (section.TryGetValue("ModelScale", out var modelScale)
            && float.TryParse(modelScale, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)
            && scale > 0f)
        {
            rule.ModelScale = scale;
        }

        // 航母甲板机位：DeckPad0=前进,横向,高度（单位：格，舰体中轴为 0，正值朝舰首；
        // 高度是距水面的格数，不写就沿用内置值）。只写其中一两个也行
        var pads = new (float Forward, float Lateral, float Height)[DefaultCarrierDeckPads.Length];
        var hasPads = false;
        for (var i = 0; i < pads.Length; i++)
        {
            pads[i] = DefaultCarrierDeckPads[i];
#if NEX_BETA
            // 实体甲板需要与模型的高度一致，停靠、返航和渲染共同使用校准后的机位。
            if (section.TryGetValue($"VoxelDeckPad{i}", out var solid) && TryReadDeckPad(solid, out var seat))
            {
                pads[i] = seat;
                hasPads = true;
                continue;
            }
#endif
            if (!section.TryGetValue($"DeckPad{i}", out var raw) || !TryReadDeckPad(raw, out var pad))
                continue;

            pads[i] = pad;
            hasPads = true;
        }

        if (hasPads)
            rule.DeckPads = pads;

        // 实际可用的机位数：航母不写按 3 个，驱逐舰这类只带一架子机的船写 1
        if (section.TryGetValue("DeckPadCount", out var padCount)
            && int.TryParse(padCount.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            rule.DeckPadCount = Math.Clamp(count, 1, DefaultCarrierDeckPads.Length);

        // 飞机专用：停靠倍率与巡航倍率（只对飞机生效，其它单位忽略）
        if (section.TryGetValue("DockScale", out var dockScale)
            && float.TryParse(dockScale, NumberStyles.Float, CultureInfo.InvariantCulture, out var dock)
            && dock > 0f)
        {
            rule.DockScale = dock;
        }

        if (section.TryGetValue("CruiseScale", out var cruiseScale)
            && float.TryParse(cruiseScale, NumberStyles.Float, CultureInfo.InvariantCulture, out var cruise)
            && cruise > 0f)
        {
            rule.CruiseScale = cruise;
        }
    }

    /// <summary>解析甲板机位：「前进,横向」或「前进,横向,高度」，例如 0.84,0.12,0.9。</summary>
    private static bool TryReadDeckPad(string raw, out (float Forward, float Lateral, float Height) pad)
    {
        pad = default;

        var parts = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3)
            return false;

        if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var forward)
            || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lateral))
            return false;

        // 高度可以省略：省掉时用默认甲板高度
        var height = DefaultCarrierDeckPads[0].Height;
        if (parts.Length == 3
            && !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out height))
            return false;

        pad = (forward, lateral, height);
        return true;
    }

    private static bool ReadBool(string raw, bool fallback)
    {
        var value = raw.Trim();
        if (value.Length == 0)
            return fallback;

        if (value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value == "1")
            return true;

        if (value.Equals("no", StringComparison.OrdinalIgnoreCase)
            || value.Equals("false", StringComparison.OrdinalIgnoreCase)
            || value == "0")
            return false;

        return fallback;
    }

    /// <summary>解析 ini 文本为「段名 → 键值」，值里的行内注释会被裁掉。</summary>
    private static Dictionary<string, Dictionary<string, string>> Parse(string text)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#"))
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections[line[1..^1].Trim()] = current;
                continue;
            }

            if (current is null)
                continue;

            var equals = line.IndexOf('=');
            if (equals <= 0)
                continue;

            var value = line[(equals + 1)..];
            var comment = value.IndexOf(';');
            if (comment >= 0)
                value = value[..comment];

            current[line[..equals].Trim()] = value.Trim();
        }

        return sections;
    }

#if NEX_BETA
    /// <summary>
    /// β：苏军载具的美术映射。类型名 → 原版 art(md).ini 段名与兜底模型名；
    /// 启动时若读到原版 art(md).ini / 本地 rules\artmd.ini，同名段会覆盖这些值。
    /// </summary>
    static UnitArtRules()
    {
        void Map(string type, string section, UnitArtRule rule)
        {
            SectionNames[type] = section;
            Rules[type] = rule;
        }

        Map("f22", "F22", new UnitArtRule { Image = "f22" });
        Map("v3", "V3", new UnitArtRule { Image = "v3" });
        Map("dron", "DRON", new UnitArtRule { Image = "dron" });
        Map("htk", "HTK", new UnitArtRule { Image = "htk", HasTurret = true });
        Map("zep", "ZEP", new UnitArtRule { Image = "zep" });
        Map("schp", "SCHP", new UnitArtRule { Image = "schp" });
        Map("dtruck", "DTRUCK", new UnitArtRule { Image = "dtruck" });
        Map("smcv", "SMCV", new UnitArtRule { Image = "smcv" });
        Map("hind", "HIND", new UnitArtRule { Image = "hind" });
        Map("sapc", "SAPC", new UnitArtRule { Image = "sapc" });
        Map("hyd", "HYD", new UnitArtRule { Image = "hyd", HasTurret = true });
        Map("dred", "DRED", new UnitArtRule { Image = "dred" });
        Map("sqd", "SQD", new UnitArtRule { Image = "sqd" });
        Map("spyp", "SPYP", new UnitArtRule { Image = "spyp" });
    }
#endif
}
