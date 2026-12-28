using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 武器段里与弹道相关的部分：这一门炮打什么抛射体、用哪种弹头、一次扣扳机打几发。
/// 伤害、射程、射速仍由 <see cref="UnitRules"/> 读取，避免同一份数值维护两处。
/// </summary>
public sealed class WeaponRule
{
    public string Name = string.Empty;

    /// <summary>抛射体名字（见 <see cref="ProjectileRules"/>）；null 表示用引擎内置曳光弹。</summary>
    public string? Projectile;

    /// <summary>弹头名字（见 <see cref="WarheadRules"/>）；null 表示不做护甲修正。</summary>
    public string? Warhead;

    /// <summary>一次扣扳机的连发数（原版 Burst），最少 1。</summary>
    public int Burst = 1;

    /// <summary>武器段的伤害（原版武器段也有 Damage=）：飞机双武器按各自数值开火。</summary>
    public float? Damage;

    /// <summary>武器段的射程（原版 Range=）。</summary>
    public float? Range;

    /// <summary>武器段的射击间隔（秒，由原版 ROF= 按 15 帧/秒折算）。</summary>
    public float? Cooldown;

    /// <summary>
    /// 携带这门武器的飞机在母港补给这门弹药需要多久（秒，RearmTime=）。
    /// 对地、对空各按自己的武器段取值；没写时由引擎按 10 秒默认值兜底。
    /// </summary>
    public float? RearmSeconds;

    /// <summary>
    /// 这门武器能打到的最高目标高度（格，MaxAltitude=）。只对飞行目标有意义：
    /// 飞机的当前高度超过它就打不到，用来区分低空/中空/高空防空能力；没写表示不限高度。
    /// </summary>
    public float? MaxAltitude;

    /// <summary>反潜武器（AntiSub=yes）：只有它锁得到潜航状态的潜艇，普通武器一律打不到。</summary>
    public bool AntiSub;
#if NEX_BETA
    public bool Suicide;
    public float? EliteDamage;
    public string? EliteWarhead;
    public float MinimumRange;
#endif
}

/// <summary>
/// 武器表：只解析「弹道相关」的键，数值部分留给单位表。
/// 启动时由原版 rules(md).ini 与本地 rules\rulesmd.ini 覆盖；想加新武器，在 ini 里新建一段即可。
/// </summary>
public static class WeaponRules
{
    private static readonly Dictionary<string, WeaponRule> Rules =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>武器段引用到的抛射体名：只有这些名字的段才会被当成抛射体解析。</summary>
    private static readonly HashSet<string> ProjectileReferences =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>武器段引用到的弹头名：只有这些名字的段才会被当成弹头解析。</summary>
    private static readonly HashSet<string> WarheadReferences =
        new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> ReferencedProjectiles => ProjectileReferences;

    public static IReadOnlyCollection<string> ReferencedWarheads => WarheadReferences;

    /// <summary>按名字取武器；段不存在时返回 null。</summary>
    public static WeaponRule? Get(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        return Rules.TryGetValue(name.Trim(), out var rule) ? rule : null;
    }

    /// <summary>用 ini 文本覆盖/新增武器段。只有写了 Projectile / Warhead / Burst 的段才会登记。</summary>
    public static void LoadFromIni(string iniText)
        => LoadFromSections(UnitRules.ParseSections(iniText));

    /// <summary>
    /// 解析已经拆好的 ini 段：登记武器，同时记下被引用到的抛射体与弹头名字。
    /// 抛射体/弹头只按引用解析，避免把原版 ini 里上千个带 Image= 的美术段都当成抛射体。
    /// </summary>
    public static void LoadFromSections(Dictionary<string, Dictionary<string, string>> sections)
    {
#if NEX_BETA
        AbilityRules.Load(sections);
        // Area effects use warheads directly without a weapon's Projectile= reference.
        foreach(var (section,key) in new[]{("General","LightningWarhead"),("CombatDamage","IvanWarhead"),
            ("CombatDamage","C4Warhead"),("Radiation","RadSiteWarhead")})
            if(sections.TryGetValue(section,out var table) && table.TryGetValue(key,out var id) && sections.ContainsKey(id))
                WarheadReferences.Add(id);
#endif
        foreach (var pair in sections)
        {
            if (!pair.Value.ContainsKey("Projectile")
                && !pair.Value.ContainsKey("Warhead")
                && !pair.Value.ContainsKey("Burst")
                && !pair.Value.ContainsKey("RearmTime"))
            {
                continue;
            }

            if (!Rules.TryGetValue(pair.Key, out var rule))
            {
                rule = new WeaponRule { Name = pair.Key };
                Rules[pair.Key] = rule;
            }

            if (pair.Value.TryGetValue("Projectile", out var projectile) && projectile.Length > 0)
            {
                rule.Projectile = projectile;
                ProjectileReferences.Add(projectile.Trim());
            }

            if (pair.Value.TryGetValue("Warhead", out var warhead) && warhead.Length > 0)
            {
                rule.Warhead = warhead;
                WarheadReferences.Add(warhead.Trim());
            }

#if NEX_BETA
            if (UnitRules.TryParseFlag(pair.Value, "Suicide", out var suicide)) rule.Suicide = suicide;
            if (UnitRules.TryParseFloat(pair.Value, "EliteDamage", out var eliteDamage)) rule.EliteDamage = eliteDamage;
            if (UnitRules.TryParseFloat(pair.Value, "MinimumRange", out var minimum)) rule.MinimumRange = Math.Max(0, minimum);
            if (pair.Value.TryGetValue("EliteWarhead", out var eliteHead) && eliteHead.Length > 0)
            {
                rule.EliteWarhead = eliteHead;
                WarheadReferences.Add(eliteHead);
            }
#endif

            // 武器段自己的伤害 / 射程 / 射速：飞机对地与对空的双武器靠这三项区分手感；
            // 普通单位仍以单位段的数值为准（单位段没写时才用这里的值）
            if (UnitRules.TryParseFloat(pair.Value, "Damage", out var weaponDamage))
                rule.Damage = weaponDamage;

            if (UnitRules.TryParseFloat(pair.Value, "Range", out var weaponRange))
                rule.Range = weaponRange;

            if (UnitRules.TryParseFloat(pair.Value, "ROF", out var weaponRof))
                rule.Cooldown = weaponRof / UnitRules.LogicFramesPerSecond;

            if (UnitRules.TryParseFloat(pair.Value, "Burst", out var burst))
                rule.Burst = Math.Max(1, (int)burst);

            // 飞机补给这门武器弹药的时间：按秒写，机场的加速 buff 会在此基础上折算
            if (UnitRules.TryParseFloat(pair.Value, "RearmTime", out var rearmTime) && rearmTime > 0f)
                rule.RearmSeconds = rearmTime;

            // 高炮/导弹的射高：目标飞机高于这个高度就打不到
            if (UnitRules.TryParseFloat(pair.Value, "MaxAltitude", out var maxAltitude) && maxAltitude > 0f)
                rule.MaxAltitude = maxAltitude;

            // 反潜武器：只有它能锁定潜航中的潜艇
            if (UnitRules.TryParseFlag(pair.Value, "AntiSub", out var antiSub))
                rule.AntiSub = antiSub;
        }
    }
}
