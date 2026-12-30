using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

/// <summary>一个步兵兵种的规则数值，全部对应原版 rules.ini 里的兵种段。</summary>
public sealed class InfantryRule
{
    /// <summary>耐久，对应 [E1]/[E2]/[ENGINEER] 的 Strength。</summary>
    public float MaxHp;
#if NEX_BETA
    public bool Wildlife { get; internal set; }
    public bool Targetable { get; internal set; } = true;
#endif

    /// <summary>移动速度（格/秒），由原版 Speed 换算而来。</summary>
    public float Speed;

    // 0 保留共用表旧单位制。Beta 的完整运动表显式指定每秒运动帧数。
    internal float MotionHz { get; set; }

    /// <summary>主武器的单发伤害。</summary>
    public float Damage;

    /// <summary>主武器射程（格）。</summary>
    public float Range;

    /// <summary>主武器开火间隔（秒），由原版 ROF 换算而来。</summary>
    public float Cooldown;

    /// <summary>是否可以展开（原版 Deployer=yes，目前只有 GI）。</summary>
    public bool CanDeploy;

    /// <summary>展开形态的伤害，对应 DeployFire 使用的副武器。</summary>
    public float DeployedDamage;

    /// <summary>展开形态的射程。</summary>
    public float DeployedRange;

    /// <summary>展开形态的开火间隔。</summary>
    public float DeployedCooldown;

    /// <summary>主武器段名（原版 Primary=）：用来查这一枪的抛射体与弹头。</summary>
    public string? PrimaryWeapon;
#if NEX_BETA
    public string? SecondaryWeapon;
    public bool AntiAirSecondary;
#endif

    /// <summary>死亡自爆的伤害（DeathExplosionDamage=）；恐怖分子这类单位用。</summary>
    public float DeathExplosionDamage;

    /// <summary>死亡自爆的半径（格）。</summary>
    public float DeathExplosionRadius;

    /// <summary>死亡自爆的弹头名。</summary>
    public string? DeathExplosionWarhead;

    /// <summary>视野半径（格），对应原版 Sight。</summary>
    public float Sight = 6f;

    /// <summary>只把步兵当作攻击目标（警犬、狙击手）：不会主动攻击载具与建筑。</summary>
    public bool TargetsInfantryOnly;

    /// <summary>能对建筑安放 C4（原版 C4=yes）：贴到楼边直接炸毁。</summary>
    public bool C4;

    /// <summary>超时空传送（Teleporter=yes）：移动指令改为直接传送到目标小格。</summary>
    public bool Teleporter;

    /// <summary>间谍渗透（Infiltrate=yes）：贴到敌方建筑后窃取资金。</summary>
    public bool Infiltrator;

    /// <summary>心灵控制（主武器为 MindControl）：把命中的敌方单位转为己方。</summary>
    public bool MindController;

    /// <summary>悬浮/飞行（JumpJet=yes 或 SpeedType=Hover）：绘制时抬离地面、可越过水面。</summary>
    public bool Hover;
}

/// <summary>
/// 步兵数值表。默认值直接抄自原版 rules.ini 的 [E1]（GI）、[E2]（Conscript）、
/// [ENGINEER] 及其主/副武器段，游戏启动时用 ra2.mix 里的 rules.ini
/// 与工程目录下的 rules\rulesmd.ini 覆盖（后者优先），
/// 保证无头模拟（不读素材）与游戏内使用同一套数值。
/// </summary>
public static class InfantryRules
{
    /// <summary>
    /// 旧版内置值使用线性系数。Beta 运动表按每帧整数距离换算。
    /// </summary>
    private const float SpeedCellsPerSecond = 0.5f;

    /// <summary>原版 ROF 以逻辑帧为单位，逻辑帧率为 15 帧/秒。</summary>
    private const float LogicFramesPerSecond = 15f;

    /// <summary>引擎类型名 → rules.ini 段名。</summary>
#if NEX_BETA
    internal static string? ActorSection(string type) => SectionNames.GetValueOrDefault(type);
#endif
    private static readonly Dictionary<string, string> SectionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gi"] = "E1",
        ["cons"] = "E2",
        ["engineer"] = "ENGINEER",
    };

    private static readonly Dictionary<string, InfantryRule> Rules = new(StringComparer.OrdinalIgnoreCase)
    {
        // [E1] GI：Strength=125、Speed=4；Primary=M60（Damage=15、ROF=20、Range=4）
        // Deployer=yes、DeployFire=yes；Secondary=Para（Damage=15、ROF=15、Range=5）
        ["gi"] = new InfantryRule
        {
            MaxHp = 125f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 15f,
            Range = 4f,
            Cooldown = 20f / LogicFramesPerSecond,
            CanDeploy = true,
            DeployedDamage = 15f,
            DeployedRange = 5f,
            DeployedCooldown = 15f / LogicFramesPerSecond,
        },

        // [E2] Conscript：Strength=125、Speed=4；Primary=M1Carbine（Damage=15、ROF=25、Range=4）
        ["cons"] = new InfantryRule
        {
            MaxHp = 125f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 15f,
            Range = 4f,
            Cooldown = 25f / LogicFramesPerSecond,
        },

        // [ENGINEER]：Strength=75、Speed=4，没有实际战斗武器
        ["engineer"] = new InfantryRule
        {
            MaxHp = 75f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 1f,
            Range = 1.5f,
            Cooldown = 20f / LogicFramesPerSecond,
        },
    };

#if NEX_BETA
    internal static IEnumerable<string> RegisteredTypes => Rules.Keys;
#endif

    /// <summary>取某个引擎兵种类型的规则；载具等非步兵返回 null。</summary>
    public static InfantryRule? Get(string type)
    {
        return Rules.TryGetValue(type, out var rule) ? rule : null;
    }

    /// <summary>用 rules.ini 文本覆盖默认值。找不到的键保持默认。</summary>
    public static void LoadFromIni(string iniText)
#if NEX_BETA
        => LoadFromSections(UnitRules.ParseSections(iniText));

    internal static void DropImported(string type)
    {
        SectionNames.Remove(type);
        Rules.Remove(type);
    }

    internal static void RegisterImported(string type, string section)
    {
        SectionNames[type] = section;
        Rules[type] = new InfantryRule();
    }

    public static void LoadFromSections(Dictionary<string, Dictionary<string, string>> sections)
    {
#else
    {
        var sections = Parse(iniText);
#endif

        foreach (var pair in SectionNames)
            Apply(sections, pair.Key, pair.Value);
    }

    private static void Apply(Dictionary<string, Dictionary<string, string>> sections,
        string type, string sectionName)
    {
        if (!sections.TryGetValue(sectionName, out var section))
            return;

        var rule = Rules[type];

#if NEX_BETA
        if (UnitRules.TryParseFlag(section, "Wildlife", out var wildlife))
            rule.Wildlife = wildlife;
        if (UnitRules.TryParseFlag(section, "Targetable", out var targetable))
            rule.Targetable = targetable;
#endif
        if (TryFloat(section, "Strength", out var strength))
            rule.MaxHp = strength;

        if (TryFloat(section, "Speed", out var speed) && float.IsFinite(speed) && speed >= 0f)
        {
            rule.MotionHz = MotionRules.ReadHz(sections);
            rule.Speed = MotionRules.CellsPerSecond(speed, rule.MotionHz);
        }

        // 视野：步兵段写 Sight，覆盖内置默认值
        if (TryFloat(section, "Sight", out var sight) && sight > 0f)
            rule.Sight = sight;

        // 特殊技能开关：全部沿用原版键名
        if (UnitRules.TryParseFlag(section, "C4", out var c4))
            rule.C4 = c4;
        if (UnitRules.TryParseFlag(section, "Teleporter", out var teleporter))
            rule.Teleporter = teleporter;
        if (UnitRules.TryParseFlag(section, "Infiltrate", out var infiltrate))
            rule.Infiltrator = infiltrate;

        // 火箭飞行兵：JumpJet=yes 或 SpeedType=Hover 都按悬浮处理
        if (UnitRules.TryParseFlag(section, "JumpJet", out var jumpJet) && jumpJet)
            rule.Hover = true;
        if (section.TryGetValue("SpeedType", out var speedType)
            && speedType.Trim().Equals("Hover", StringComparison.OrdinalIgnoreCase))
            rule.Hover = true;

        // 死亡自爆：恐怖分子这类同归于尽的兵种，阵亡时对周围结算一次溅射
        if (TryFloat(section, "DeathExplosionDamage", out var deathDamage) && deathDamage > 0f)
            rule.DeathExplosionDamage = deathDamage;
        if (TryFloat(section, "DeathExplosionRadius", out var deathRadius) && deathRadius > 0f)
            rule.DeathExplosionRadius = deathRadius;
        if (section.TryGetValue("DeathExplosionWarhead", out var deathWarhead) && deathWarhead.Trim().Length > 0)
            rule.DeathExplosionWarhead = deathWarhead.Trim();

        if (section.TryGetValue("Primary", out var primary))
        {
            rule.PrimaryWeapon = primary;
            ApplyWeapon(sections, primary, rule, deployed: false);

            // 心灵突击队：主武器就是心灵控制
            if (primary.Trim().Equals("MindControl", StringComparison.OrdinalIgnoreCase))
                rule.MindController = true;
        }

#if NEX_BETA
        if (UnitRules.TryParseFlag(section, "Hover", out var hover)) rule.Hover = hover;
        if (UnitRules.TryParseFlag(section, "AntiAirSecondary", out var antiAir)) rule.AntiAirSecondary = antiAir;
        if (section.TryGetValue("Secondary", out var second)) rule.SecondaryWeapon = second;

        // 移动参数覆盖层不含部署相关键时，保留前一层的开关与副武器数值。
        if (UnitRules.TryParseFlag(section, "Deployer", out var enabled))
            rule.CanDeploy = enabled;
        else if (!section.ContainsKey("Secondary"))
            return;
#else
        rule.CanDeploy = section.TryGetValue("Deployer", out var deployer)
            && deployer.Equals("yes", StringComparison.OrdinalIgnoreCase);
#endif

        if (!rule.CanDeploy)
            return;

        // DeployFire 使用副武器（GI 是 Para），展开后射程与射速都按副武器算
        if (section.TryGetValue("Secondary", out var secondary))
            ApplyWeapon(sections, secondary, rule, deployed: true);
        else
        {
            rule.DeployedDamage = rule.Damage;
            rule.DeployedRange = rule.Range;
            rule.DeployedCooldown = rule.Cooldown;
        }
    }

    private static void ApplyWeapon(Dictionary<string, Dictionary<string, string>> sections,
        string weaponName, InfantryRule rule, bool deployed)
    {
        if (!sections.TryGetValue(weaponName, out var weapon))
            return;

        if (TryFloat(weapon, "Damage", out var damage))
        {
            if (deployed)
                rule.DeployedDamage = damage;
            else
                rule.Damage = damage;
        }

        if (TryFloat(weapon, "Range", out var range))
        {
            if (deployed)
                rule.DeployedRange = range;
            else
                rule.Range = range;
        }

        if (TryFloat(weapon, "ROF", out var rof))
        {
            var cooldown = rof / LogicFramesPerSecond;
            if (deployed)
                rule.DeployedCooldown = cooldown;
            else
                rule.Cooldown = cooldown;
        }
    }

    /// <summary>解析 ini 文本为「段名 → 键值」，值里的行内注释会被裁掉。</summary>
    private static Dictionary<string, Dictionary<string, string>> Parse(string text)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(";"))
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

    private static bool TryFloat(Dictionary<string, string> section, string key, out float value)
    {
        value = 0f;
        return section.TryGetValue(key, out var raw)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

#if NEX_BETA
    /// <summary>
    /// β：苏军步兵。类型名 → 原版 rules.ini 段名与内置兜底数值；
    /// 启动时若读到原版 rules.ini 与本地 rules\rulesmd.ini，同名段会覆盖这些值。
    /// </summary>
    static InfantryRules()
    {
        void Map(string type, string section, InfantryRule rule)
        {
            SectionNames[type] = section;
            Rules[type] = rule;
        }

        // [FLAKT] 防空步兵：轻武器速射，兼做对空
        Map("flakt", "FLAKT", new InfantryRule
        {
            MaxHp = 125f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 20f, Range = 4f, Cooldown = 20f / LogicFramesPerSecond,
            PrimaryWeapon = "FlakGun",
        });

        // [SHK] 磁暴步兵：电击武器，对装甲也有效
        Map("shk", "SHK", new InfantryRule
        {
            MaxHp = 200f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 75f, Range = 3f, Cooldown = 60f / LogicFramesPerSecond,
            PrimaryWeapon = "TeslaZap",
        });

        // [IVAN] 疯狂伊文：贴身布雷，短射程低直伤（爆炸由弹头溅射体现）
        Map("ivan", "IVAN", new InfantryRule
        {
            MaxHp = 100f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 10f, Range = 1.5f, Cooldown = 60f / LogicFramesPerSecond,
            PrimaryWeapon = "IvanBomb",
        });

        // [DESO] 辐射工兵：可展开，辐射弹头带范围伤害
        Map("deso", "DESO", new InfantryRule
        {
            MaxHp = 150f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 50f, Range = 5f, Cooldown = 40f / LogicFramesPerSecond,
            PrimaryWeapon = "RadBeam",
            CanDeploy = true,
            DeployedDamage = 50f, DeployedRange = 5f,
            DeployedCooldown = 40f / LogicFramesPerSecond,
        });

        // [TERROR] 恐怖分子：没有枪，靠死亡自爆
        Map("terror", "TERROR", new InfantryRule
        {
            MaxHp = 75f, Speed = 5f * SpeedCellsPerSecond,
            Damage = 0f, Range = 0f, Cooldown = 0f,
            DeathExplosionDamage = 400f, DeathExplosionRadius = 2f,
            DeathExplosionWarhead = "HE",
        });

        // [BORIS] 鲍里斯：米格空袭以一发高伤远程导弹近似
        Map("boris", "BORIS", new InfantryRule
        {
            MaxHp = 200f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 120f, Range = 6f, Cooldown = 90f / LogicFramesPerSecond,
            PrimaryWeapon = "BorisGun",
        });

        // [LUNR] 月球兵：模组单位，按高阶步兵处理
        Map("lunr", "LUNR", new InfantryRule
        {
            MaxHp = 150f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 30f, Range = 5f, Cooldown = 25f / LogicFramesPerSecond,
            PrimaryWeapon = "LunarGun",
        });

        // ── 盟军步兵 ────────────────────────────────────────────────────
        // [ADOG] 警犬：只咬步兵，贴身近战
        Map("adog", "ADOG", new InfantryRule
        {
            MaxHp = 100f, Speed = 8f * SpeedCellsPerSecond,
            Damage = 500f, Range = 1.5f, Cooldown = 30f / LogicFramesPerSecond,
            Sight = 9f, TargetsInfantryOnly = true,
            PrimaryWeapon = "GoodTeeth",
        });

        // [GGI] 守护大兵：常规步枪，可展开用导弹发射器
        Map("ggi", "GGI", new InfantryRule
        {
            MaxHp = 100f, Speed = 3f * SpeedCellsPerSecond,
            Damage = 15f, Range = 4f, Cooldown = 20f / LogicFramesPerSecond,
            Sight = 6f, CanDeploy = true,
            DeployedDamage = 40f, DeployedRange = 8f, DeployedCooldown = 40f / LogicFramesPerSecond,
            PrimaryWeapon = "M60",
        });

        // [JUMPJET] 火箭飞行兵：悬浮飞行，20mm 机枪
        Map("jumpjet", "JUMPJET", new InfantryRule
        {
            MaxHp = 125f, Speed = 9f * SpeedCellsPerSecond,
            Damage = 25f, Range = 5f, Cooldown = 30f / LogicFramesPerSecond,
            Sight = 8f, Hover = true,
            PrimaryWeapon = "20mm",
        });

        // [SPY] 间谍：没有战斗武器，渗透敌方建筑窃取资金
        Map("spy", "SPY", new InfantryRule
        {
            MaxHp = 100f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 0f, Range = 1.5f, Cooldown = 1f,
            Sight = 9f, Infiltrator = true,
            PrimaryWeapon = "MakeupKit",
        });

        // [GHOST] 海豹突击队：MP5 高伤近战，可安放 C4 拆楼
        Map("ghost", "GHOST", new InfantryRule
        {
            MaxHp = 125f, Speed = 5f * SpeedCellsPerSecond,
            Damage = 125f, Range = 6f, Cooldown = 10f / LogicFramesPerSecond,
            Sight = 8f, C4 = true,
            PrimaryWeapon = "MP5",
        });

        // [TANY] 谭雅：双枪速射，C4 拆楼
        Map("tany", "TANY", new InfantryRule
        {
            MaxHp = 200f, Speed = 6f * SpeedCellsPerSecond,
            Damage = 125f, Range = 6f, Cooldown = 5f / LogicFramesPerSecond,
            Sight = 8f, C4 = true,
            PrimaryWeapon = "DoublePistols",
        });

        // [CLEG] 超时空军团兵：远程中子枪，可传送
        Map("cleg", "CLEG", new InfantryRule
        {
            MaxHp = 125f, Speed = 5f * SpeedCellsPerSecond,
            Damage = 80f, Range = 5f, Cooldown = 60f / LogicFramesPerSecond,
            Sight = 8f, Teleporter = true,
            PrimaryWeapon = "NeutronRifle",
        });

        // [CCOMAND] 超时空突击队：传送 + 高伤步枪
        Map("ccomand", "CCOMAND", new InfantryRule
        {
            MaxHp = 100f, Speed = 5f * SpeedCellsPerSecond,
            Damage = 125f, Range = 6f, Cooldown = 10f / LogicFramesPerSecond,
            Sight = 8f, Teleporter = true,
            PrimaryWeapon = "ChronoMP5",
        });

        // [PTROOP] 心灵突击队：心灵控制 + C4
        Map("ptroop", "PTROOP", new InfantryRule
        {
            MaxHp = 100f, Speed = 5f * SpeedCellsPerSecond,
            Damage = 1f, Range = 7f, Cooldown = 200f / LogicFramesPerSecond,
            Sight = 8f, C4 = true, MindController = true,
            PrimaryWeapon = "MindControl",
        });

        // [SNIPE] 狙击手：超远程，只打步兵，一枪致命
        Map("snipe", "SNIPE", new InfantryRule
        {
            MaxHp = 125f, Speed = 4f * SpeedCellsPerSecond,
            Damage = 1000f, Range = 14f, Cooldown = 150f / LogicFramesPerSecond,
            Sight = 8f, TargetsInfantryOnly = true,
            PrimaryWeapon = "AWP",
        });
    }
#endif
}
