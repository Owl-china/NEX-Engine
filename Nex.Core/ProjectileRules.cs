using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>抛射体的运动与表现类型，对应原版不同 Projectile 类的常用组合。</summary>
public enum ProjectileKind
{
    /// <summary>步枪/机枪的直射弹：飞行快、只画细曳光。</summary>
    Bullet,

    /// <summary>坦克炮的直射炮弹：可套 VXL 小模型或 SHP，画粗曳光。</summary>
    Shell,

    /// <summary>抛物线炮弹：按弧度抬升后落下，适合迫击炮/榴弹。</summary>
    Arcing,

    /// <summary>导弹：可追踪目标、拖尾，本体多用 SHP 或小 VXL。</summary>
    Missile,

    /// <summary>航空炸弹：从投弹时的高度往下落，越落越快，落地结算伤害。</summary>
    Bomb,
}

/// <summary>
/// 抛射体（原版 Projectile 段）。决定这一发飞行多快、走什么轨迹、游戏里长什么样。
/// 表现素材通过 Image 指定：给了 .vxl 就按体素模型烘焙，给了 .shp 就按帧动画播放，
/// 什么都不给则沿用引擎内置的曳光弹绘制。
/// </summary>
public sealed class ProjectileRule
{
    public string Name = string.Empty;

    /// <summary>表现素材名（可省略扩展名）。空表示用引擎内置曳光。</summary>
    public string? Image;

    public ProjectileKind Kind = ProjectileKind.Shell;

    /// <summary>飞行速度（格/秒）；0 表示沿用引擎按距离换算的默认飞行时间。</summary>
    public float Speed = 45f;

    /// <summary>VXL 本体是否随飞行方向旋转；SHP 素材忽略此项。</summary>
    public bool Rotates = true;

    /// <summary>是否拖一条烟尾（导弹常用）。</summary>
    public bool Trail;

    /// <summary>不画本体、只画拖尾（原版 Invisible=yes 的隐形弹道）。</summary>
    public bool Invisible;

    /// <summary>是否追踪目标：目标还活着时每帧更新落点，导弹才不会打空。</summary>
    public bool Homing;

    /// <summary>抛物线最高点（格），仅 <see cref="ProjectileKind.Arcing"/> 生效。</summary>
    public float ArcHeight = 1.2f;

    /// <summary>本体绘制缩放，1 为素材原大。</summary>
    public float Scale = 1f;
}

/// <summary>
/// 抛射体表。内置几种常用弹道（直射炮弹、子弹、抛物线炮、导弹），
/// 启动时由原版 rules(md).ini 与本地 rules\rulesmd.ini 覆盖或新增。
/// 武器段写 Projectile= 名字即可引用；想加新弹道，在 ini 里新建一段即可，无需改代码。
/// </summary>
public static class ProjectileRules
{
    private static readonly Dictionary<string, ProjectileRule> Rules =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["CannonShell"] = new ProjectileRule
            {
                Name = "CannonShell",
                Kind = ProjectileKind.Shell,
                Speed = 45f,
            },
            ["Bullet"] = new ProjectileRule
            {
                Name = "Bullet",
                Kind = ProjectileKind.Bullet,
                Speed = 90f,
            },
            ["ArcingShell"] = new ProjectileRule
            {
                Name = "ArcingShell",
                Kind = ProjectileKind.Arcing,
                Speed = 28f,
                ArcHeight = 1.4f,
            },
            ["Missile"] = new ProjectileRule
            {
                Name = "Missile",
                Kind = ProjectileKind.Missile,
                Speed = 22f,
                Homing = true,
                Trail = true,
            },
        };

    /// <summary>按名字取抛射体；没登记的名字返回 null，武器退回引擎内置曳光弹。</summary>
    public static ProjectileRule? Get(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        return Rules.TryGetValue(name.Trim(), out var rule) ? rule : null;
    }

    public static IEnumerable<string> Names
    {
        get
        {
            var names = new List<string>(Rules.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
    }

    /// <summary>用 ini 文本覆盖/新增抛射体；只解析武器段真正引用到的名字。</summary>
    public static void LoadFromIni(string iniText)
        => LoadFromSections(UnitRules.ParseSections(iniText), WeaponRules.ReferencedProjectiles);

    /// <summary>
    /// 按「被武器引用到的名字」逐个解析抛射体段。
    /// 原版 ini 里有上千个带 Image= 的美术/单位段，不能凭 Image 判断是不是抛射体。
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
                rule = new ProjectileRule { Name = name };
                Rules[name] = rule;
            }

            if (section.TryGetValue("Image", out var image) && image.Length > 0)
                rule.Image = image;

            if (section.TryGetValue("Kind", out var kind))
                rule.Kind = ParseKind(kind);

            if (UnitRules.TryParseFloat(section, "Speed", out var speed))
                rule.Speed = Math.Max(0f, speed);

            if (UnitRules.TryParseFlag(section, "Rotates", out var rotates))
                rule.Rotates = rotates;

            if (UnitRules.TryParseFlag(section, "Trail", out var trail))
                rule.Trail = trail;

            if (UnitRules.TryParseFlag(section, "Invisible", out var invisible))
                rule.Invisible = invisible;

            if (UnitRules.TryParseFlag(section, "Homing", out var homing))
                rule.Homing = homing;

            if (UnitRules.TryParseFloat(section, "ArcHeight", out var arc))
                rule.ArcHeight = Math.Max(0f, arc);

            if (UnitRules.TryParseFloat(section, "Scale", out var scale))
                rule.Scale = Math.Max(0.05f, scale);

            // 原版抛射体段的 Arcing=yes 就是抛物线弹，没有 Kind 时也能认出来
            if (UnitRules.TryParseFlag(section, "Arcing", out var arcing) && arcing)
                rule.Kind = ProjectileKind.Arcing;
        }
    }

    private static ProjectileKind ParseKind(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "bullet" or "invisiblebullet" or "smallarms" => ProjectileKind.Bullet,
        "arcing" or "arcingbullet" => ProjectileKind.Arcing,
        "missile" or "homing" or "rocket" => ProjectileKind.Missile,
        "bomb" => ProjectileKind.Bomb,
        _ => ProjectileKind.Shell,
    };
}
