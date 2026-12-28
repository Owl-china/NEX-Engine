using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// art(md).ini 里的一条步兵帧序列，写法与原版一致：Start, FramesPerDirection, StepPerDirection。
/// StepPerDirection=0 表示整段只有一套画面（不按朝向切分），画面朝向由素材本身决定；
/// 原版还会在末尾再写一个方向字母（如 Idle1=56,15,0,S），那个字段只说明素材画朝哪边，解析时忽略。
/// </summary>
public readonly record struct InfantrySequence(int Start, int FramesPerDirection, int StepPerDirection)
{
    public int Index(int facing, int frame)
    {
        // 原版允许 FramesPerDirection=0（如 DeployedIdle=0,0,0），这种段只占位、不播放
        var local = FramesPerDirection > 0 ? Math.Clamp(frame, 0, FramesPerDirection - 1) : 0;
        return Start + facing * StepPerDirection + local;
    }
}

/// <summary>直立动作组：站立、行走、开火、两段倒地、两段待机。</summary>
public sealed record InfantrySequences(
    InfantrySequence Ready,
    InfantrySequence Walk,
    InfantrySequence FireUp,
    InfantrySequence Die1,
    InfantrySequence Die2,
    InfantrySequence Idle1,
    InfantrySequence Idle2);

/// <summary>展开动作组，只有能架设的兵种（GI）在 art 的动作段里登记了这几条。</summary>
public sealed record DeploySequences(
    InfantrySequence Deploy,
    InfantrySequence Deployed,
    InfantrySequence DeployedFire,
    InfantrySequence Undeploy);

/// <summary>
/// 步兵美术规则：把引擎类型名映射到 art(md).ini 的段，读 Image=（SHP 基名）与 Sequence=（动作段名），
/// 再按原版格式解析动作段里的每条帧序列。
/// 启动时先读 ra2.mix 里的 art(md).ini，再用工程目录下可编辑的 rules\artmd.ini 覆盖同名键；
/// 两者都没有时用下面的内置值（数值抄自原版 artmd.ini）。
/// </summary>
public static class InfantryArtRules
{
    private sealed class InfantryArtRule
    {
        public InfantryArtRule(string image, string sequence)
        {
            Image = image;
            Sequence = sequence;
        }

        /// <summary>SHP 基名（art 的 Image=，没写时等于段名的小写）。</summary>
        public string Image;

        /// <summary>动作段段名（art 的 Sequence=），如 GISequence。</summary>
        public string Sequence;
    }

    /// <summary>引擎类型名 → art(md).ini 段名。</summary>
    private static readonly Dictionary<string, string> SectionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gi"] = "GI",
        ["cons"] = "CONS",
        ["engineer"] = "ENGINEER",
    };

    private static readonly Dictionary<string, InfantryArtRule> Rules = CreateDefaultRules();

    /// <summary>类型 → 动作名 → 帧序列。解析出的键会覆盖同名默认值，缺的键保持默认。</summary>
    private static readonly Dictionary<string, Dictionary<string, InfantrySequence>> Sequences = CreateDefaultSequences();

    private static Dictionary<string, InfantryArtRule> CreateDefaultRules() => new(StringComparer.OrdinalIgnoreCase)
    {
        // [GI] 原版没有写 Image=，SHP 就是 gi.shp；[CONS] 同理是 cons.shp
        ["gi"] = new InfantryArtRule("gi", "GISequence"),
        ["cons"] = new InfantryArtRule("cons", "ConSequence"),
        ["engineer"] = new InfantryArtRule("engineer", "EngineerSequence"),
    };

    private static Dictionary<string, Dictionary<string, InfantrySequence>> CreateDefaultSequences()
    {
        // GI 与 Conscript 的直立动作一致，GI 多一组展开动作
        var gi = new Dictionary<string, InfantrySequence>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ready"] = new(0, 1, 1),
            ["Walk"] = new(8, 6, 6),
            ["FireUp"] = new(164, 6, 6),
            ["Die1"] = new(134, 15, 0),
            ["Die2"] = new(149, 15, 0),
            ["Idle1"] = new(56, 15, 0),
            ["Idle2"] = new(71, 15, 0),
            ["Deploy"] = new(300, 15, 0),
            ["Deployed"] = new(292, 1, 1),
            ["DeployedFire"] = new(315, 6, 6),
            ["Undeploy"] = new(276, 2, 2),
        };

        var cons = new Dictionary<string, InfantrySequence>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ready"] = new(0, 1, 1),
            ["Walk"] = new(8, 6, 6),
            ["FireUp"] = new(164, 6, 6),
            ["Die1"] = new(134, 15, 0),
            ["Die2"] = new(149, 15, 0),
            ["Idle1"] = new(56, 15, 0),
            ["Idle2"] = new(71, 15, 0),
        };

        var engineer = new Dictionary<string, InfantrySequence>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ready"] = new(0, 1, 1),
            ["Walk"] = new(8, 6, 6),
            ["FireUp"] = new(164, 6, 6),
            ["Die1"] = new(134, 15, 0),
            ["Die2"] = new(149, 15, 0),
            ["Idle1"] = new(56, 15, 0),
            ["Idle2"] = new(71, 15, 0),
        };

        return new Dictionary<string, Dictionary<string, InfantrySequence>>(StringComparer.OrdinalIgnoreCase)
        {
            ["gi"] = gi,
            ["cons"] = cons,
            ["engineer"] = engineer,
        };
    }

    /// <summary>恢复内置默认值，主要给单元测试隔离静态状态用。</summary>
    public static void Reset()
    {
        Rules.Clear();
        foreach (var pair in CreateDefaultRules())
            Rules[pair.Key] = pair.Value;

        Sequences.Clear();
        foreach (var pair in CreateDefaultSequences())
            Sequences[pair.Key] = pair.Value;
    }

    /// <summary>该类型的 SHP 基名（art 的 Image=），拼文件名时再加 .shp。</summary>
    public static string ImageFor(string type)
        => Rules.TryGetValue(type, out var rule) ? rule.Image : type;

    /// <summary>该类型对应的动作段名（art 的 Sequence=），供诊断与测试核对。</summary>
    public static string SequenceNameFor(string type)
        => Rules.TryGetValue(type, out var rule) ? rule.Sequence : type;

#if NEX_BETA
    public static InfantrySequence? CheerFor(string type) =>
        TableFor(type).TryGetValue("Cheer",out var cheer) ? cheer : null;
#endif
    /// <summary>取直立动作组；未登记的类型退回 GI 的那一套。</summary>
    public static InfantrySequences SequencesFor(string type)
    {
        var table = TableFor(type);
        return new InfantrySequences(
            Get(table, "Ready"),
            Get(table, "Walk"),
            Get(table, "FireUp"),
            Get(table, "Die1"),
            Get(table, "Die2"),
            Get(table, "Idle1"),
            Get(table, "Idle2"));
    }

    /// <summary>取展开动作组；动作段里没有 Deploy= 的类型返回 null，表示不能架设。</summary>
    public static DeploySequences? DeployFor(string type)
    {
        var table = TableFor(type);
        if (!table.TryGetValue("Deploy", out var deploy))
            return null;

        return new DeploySequences(
            deploy,
            Get(table, "Deployed"),
            Get(table, "DeployedFire"),
            Get(table, "Undeploy"));
    }

    /// <summary>
    /// 用 art(md).ini 文本覆盖默认值：先按段名找到单位的 art 段（[GI] / [CONS] / [ENGINEER]），
    /// 读其中的 Image= 与 Sequence=，再把 Sequence= 指向的动作段逐条解析。
    /// </summary>
    public static void LoadFromIni(string iniText)
    {
        var sections = Parse(iniText);
#if NEX_BETA
        // NXA infantry have their own tracks. Never inherit unrelated GI frames on a reload.
        if (OriginalUnits.Active is {} roster)
        foreach (var actor in roster.Entries)
        {
            if (InfantryRules.Get(actor.Type)?.Wildlife != true) continue;
            Rules.Remove(actor.Type);
            Sequences.Remove(actor.Type);
            if (!actor.Effective.TryGetValue("Image", out var key) ||
                !sections.TryGetValue(key, out var art) ||
                !art.TryGetValue("Image", out var atlas) ||
                !art.TryGetValue("Sequence", out var sequence) ||
                !sections.TryGetValue(sequence, out var actions)) continue;
            Sequences[actor.Type] = new(StringComparer.OrdinalIgnoreCase);
            RegisterMedia(actor.Type, atlas, sequence, actions);
            if (sections.TryGetValue("WildlifeSequenceAliases", out var aliases))
            {
                var tracks = Sequences[actor.Type];
                foreach (var (alias, source) in aliases)
                    if (tracks.TryGetValue(source, out var track)) tracks.TryAdd(alias, track);
            }
        }
#endif

        foreach (var pair in SectionNames)
        {
            if (!sections.TryGetValue(pair.Value, out var artSection))
                continue;

            var rule = Rules.TryGetValue(pair.Key, out var existing)
                ? existing
                : (Rules[pair.Key] = new InfantryArtRule(pair.Key, pair.Key + "Sequence"));

            if (artSection.TryGetValue("Image", out var image) && !string.IsNullOrWhiteSpace(image))
                rule.Image = image.Trim().ToLowerInvariant();

            if (artSection.TryGetValue("Sequence", out var sequence) && !string.IsNullOrWhiteSpace(sequence))
                rule.Sequence = sequence.Trim();

            if (sections.TryGetValue(rule.Sequence, out var sequenceSection))
                ApplySequences(pair.Key, sequenceSection);
        }
    }

#if NEX_BETA
    public static bool TryAction(string type,string name,out InfantrySequence action)
    {
        action=default;
        return Sequences.TryGetValue(type,out var actions)&&actions.TryGetValue(name,out action)&&action.FramesPerDirection>0;
    }
    public static void RegisterMedia(string type,string image,string sequence,Dictionary<string,string> actions)
    {
        Rules[type]=new InfantryArtRule(image,sequence);
        ApplySequences(type,actions);
    }
#endif
    private static void ApplySequences(string type, Dictionary<string, string> section)
    {
        // 新类型还没有自己的动作表：先复制一份 GI 的直立动作当兜底，
        // 再套用本段解析出的序列。不能直接写进 GI 的表，否则会污染大兵的帧号
        if (!Sequences.TryGetValue(type, out var table))
        {
            table = new Dictionary<string, InfantrySequence>(
                Sequences["gi"], StringComparer.OrdinalIgnoreCase);
            Sequences[type] = table;
        }

        foreach (var pair in section)
            if (TryParse(pair.Value, out var sequence))
                table[pair.Key] = sequence;
    }

    private static Dictionary<string, InfantrySequence> TableFor(string type)
        => Sequences.TryGetValue(type, out var table) ? table : Sequences["gi"];

    private static InfantrySequence Get(Dictionary<string, InfantrySequence> table, string key)
        => table.TryGetValue(key, out var sequence) ? sequence : new InfantrySequence(0, 1, 1);

    /// <summary>解析 "Start,FramesPerDirection,StepPerDirection[,方向]"；格式不对的行忽略。</summary>
    private static bool TryParse(string raw, out InfantrySequence sequence)
    {
        sequence = default;
        var parts = raw.Split(',');
        if (parts.Length < 3)
            return false;

        if (!int.TryParse(parts[0].Trim(), out var start)
            || !int.TryParse(parts[1].Trim(), out var frames)
            || !int.TryParse(parts[2].Trim(), out var step))
            return false;

        sequence = new InfantrySequence(start, frames, step);
        return true;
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
    /// β：苏军步兵的美术映射。类型名 → 原版 art(md).ini 段名与兜底 SHP / 动作段；
    /// 启动时若读到原版 art(md).ini / 本地 rules\artmd.ini，同名段会覆盖这些值。
    /// </summary>
    static InfantryArtRules()
    {
        void Map(string type, string section, string image, string sequence)
        {
            SectionNames[type] = section;
            Rules[type] = new InfantryArtRule(image, sequence);
        }

        Map("flakt", "FLAKT", "flakt", "FlakSequence");
        Map("shk", "SHK", "shk", "ConSequence");
        Map("ivan", "IVAN", "ivan", "IvanSequence");
        Map("deso", "DESO", "deso", "DesoSequence");
        // 恐怖分子的美术段在原版 art(md).ini 里叫 [TRST]，序列是 TerroristSequence
        Map("terror", "TRST", "trst", "TerroristSequence");
        Map("boris", "BORIS", "boris", "BorisSequence");
        // 月球兵是 YR 新增单位，美术段 Image=LUNR，序列沿用火箭飞行兵的 RocketeerSequence
        Map("lunr", "LUNR", "lunr", "RocketeerSequence");

        // ── 盟军步兵 ────────────────────────────────────────────────────
        // 美术段名与 SHP 基名均取自原版 art(md).ini；序列缺失时由 TableFor 回落 GI
        Map("adog", "ADOG", "adog", "DogSequence");
        Map("dog", "DOG", "dog", "DogSequence");
        Map("civan", "CIVAN", "civan", "CIvanSequence");
        Map("ggi", "GGI", "ggi", "GuardianGISequence");
        // 火箭飞行兵的规则段是 JUMPJET，美术段是 [ROCK]（Image=ROCK）
        Map("jumpjet", "ROCK", "rock", "RocketeerSequence");
        Map("spy", "SPY", "spy", "SpySequence");
        // 海豹突击队的规则段是 GHOST，美术段是 [SEAL]（Image=SEAL）
        Map("ghost", "SEAL", "seal", "SealSequence");
        Map("tany", "TANY", "tany", "TanyaSequence");
        Map("cleg", "CLEG", "cleg", "ClegSequence");
        Map("ccomand", "CCOMAND", "ccomand", "ComandoSequence");
        Map("ptroop", "PTROOP", "ptroop", "PsiTroopSequence");
        Map("snipe", "SNIPE", "snipe", "ConSequence");
    }
#endif
}
