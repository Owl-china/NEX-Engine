using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

/// <summary>
/// 弹头（原版 Warhead 段）。武器命中时按目标的护甲档位查 <see cref="Verses"/> 换算伤害倍率，
/// 同时决定弹道与命中表现走哪一套。
/// </summary>
public sealed class WarheadRule
{
#if NEX_BETA
    // Original Verses keep their double value for the fire/retaliation gates.
    internal double[]? Interactions { get; set; }
    internal double AgainstTier(int tier) => Interactions is {Length:>0} values
        ? values[Math.Clamp(tier-1,0,values.Length-1)] : ModifierFor(tier);
#endif
    public string Name = string.Empty;

    /// <summary>
    /// 对各列护甲的伤害倍率，对应原版 Verses；下标 0 是 1 级甲。
    /// 全 1 表示不修正。
    /// </summary>
    public float[] Verses = { 1f, 1f, 1f, 1f, 1f, 1f, 1f };

    /// <summary>轻武器弹头：弹道画成细曳光，而不是坦克炮弹的粗曳光。</summary>
    public bool SmallArms;

    /// <summary>命中动画的 SHP 名（如 piff.shp）；null 走引擎默认的命中火星。</summary>
    public string? Anim;

    /// <summary>溅射半径，单位为格。</summary>
    public float CellSpread;

    /// <summary>命中闪光强度倍率，1 为默认。</summary>
    public float Bright = 1f;

    /// <summary>取指定护甲对应的伤害倍率；越界按表长度夹取。</summary>
    public float ModifierFor(int armorTier)
    {
        if (armorTier <= 0)
            return 1f;

        var index = Math.Clamp(armorTier - 1, 0, Verses.Length - 1);
        return Verses[index];
    }
}

/// <summary>
/// 弹头表。内置一份按「轻武器 / 穿甲 / 高爆 / 破甲 / 火箭 / 电击 / 光棱」分好的默认值，
/// 启动时由 ra2.mix 的原版 rules(md).ini 与本地 rules\rulesmd.ini 覆盖。
/// Beta 步兵与载具共用护甲表。
/// </summary>
public static class WarheadRules
{
    private static readonly Dictionary<string, WarheadRule> Rules =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["SA"] = new WarheadRule
            {
                Name = "SA",
                SmallArms = true,
                Verses = new[] { 1.00f, 0.55f, 0.30f, 0.20f, 0.12f, 0.08f, 0.06f },
            },
            ["AP"] = new WarheadRule
            {
                Name = "AP",
                Verses = new[] { 1.20f, 1.00f, 1.00f, 0.90f, 0.75f, 0.58f, 0.40f },
            },
            ["HE"] = new WarheadRule
            {
                Name = "HE",
                Verses = new[] { 1.20f, 1.00f, 0.90f, 0.80f, 0.70f, 0.60f, 0.45f },
                CellSpread = 0.5f,
            },
            ["HEAT"] = new WarheadRule
            {
                Name = "HEAT",
                Verses = new[] { 1.40f, 1.25f, 1.20f, 1.05f, 0.95f, 0.80f, 0.60f },
            },
            ["Rocket"] = new WarheadRule
            {
                Name = "Rocket",
                Verses = new[] { 1.25f, 1.10f, 1.00f, 0.90f, 0.80f, 0.68f, 0.50f },
                CellSpread = 0.5f,
            },
            ["Tesla"] = new WarheadRule
            {
                Name = "Tesla",
                Verses = new[] { 1.10f, 1.05f, 1.00f, 0.95f, 0.90f, 0.85f, 0.80f },
            },
            ["Prism"] = new WarheadRule
            {
                Name = "Prism",
                Verses = new[] { 1.20f, 1.10f, 1.00f, 0.92f, 0.85f, 0.75f, 0.62f },
            },
        };

    /// <summary>按名字取弹头；没登记的名字返回 null，武器按「不修正」处理。</summary>
    public static WarheadRule? Get(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        return Rules.TryGetValue(name.Trim(), out var rule) ? rule : null;
    }

    /// <summary>已登记的弹头名，按名字排序，供 ini 文档与调试使用。</summary>
    public static IEnumerable<string> Names
    {
        get
        {
            var names = new List<string>(Rules.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
    }

    /// <summary>用 ini 文本覆盖/新增弹头；只解析武器段真正引用到的名字。</summary>
    public static void LoadFromIni(string iniText)
        => LoadFromSections(UnitRules.ParseSections(iniText), WeaponRules.ReferencedWarheads);

    /// <summary>
    /// 按「被武器引用到的名字」逐个解析弹头段。
    /// 只认引用名，不会把原版 ini 里其它带 Verses/Anim 的段误当成弹头。
    /// </summary>
    public static void LoadFromSections(Dictionary<string, Dictionary<string, string>> sections,
        IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (!sections.TryGetValue(name, out var section))
                continue;

            if (!Rules.TryGetValue(name, out var rule))
            {
                rule = new WarheadRule { Name = name };
                Rules[name] = rule;
            }

            if (section.TryGetValue("Verses", out var verses))
                ApplyVerses(rule, verses);

            if (UnitRules.TryParseFlag(section, "SmallArms", out var smallArms))
                rule.SmallArms = smallArms;

            if (section.TryGetValue("Anim", out var anim) && anim.Length > 0)
                rule.Anim = anim;

            if (UnitRules.TryParseFloat(section, "CellSpread", out var spread))
                rule.CellSpread = Math.Max(0f, spread);

            if (UnitRules.TryParseFloat(section, "Bright", out var bright))
                rule.Bright = Math.Max(0f, bright);
        }
    }

    /// <summary>
    /// 解析原版 Verses：既支持 1.0,0.9 这样的小数，也支持 100%,90% 的百分比写法。
    /// 缺项保持 1，多写的项忽略。
    /// </summary>
#if NEX_BETA
    public static WarheadRule MissionVerses(string name,string values)
    {
        var rule=new WarheadRule{Name=name};
        if(Get(name) is {} original)rule.Verses=(float[])original.Verses.Clone();
        ApplyVerses(rule,values);
        return rule;
    }
#endif
    private static void ApplyVerses(WarheadRule rule, string raw)
    {
        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
#if NEX_BETA
        // 保留原版建筑与特殊甲。仍使用 7 项的本地弹头保持原有越界处理。
        if (parts.Length >= UnitRules.ArmorCount && rule.Verses.Length < UnitRules.ArmorCount)
            Array.Resize(ref rule.Verses, UnitRules.ArmorCount);
        rule.Interactions=Array.ConvertAll(rule.Verses,x=>(double)x);
#endif
        for (var i = 0; i < Math.Min(parts.Length, rule.Verses.Length); i++)
        {
            var text = parts[i].TrimEnd('%').Trim();
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                continue;

            // 百分比写法统一换算成倍率，和原版一样以 100 为基准
            rule.Verses[i] = parts[i].Contains('%') ? value / 100f : value;
#if NEX_BETA
            if(double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double exact) && double.IsFinite(exact))
                rule.Interactions[i]=parts[i].Contains('%') ? exact/100d : exact;
#endif
        }
    }
}
