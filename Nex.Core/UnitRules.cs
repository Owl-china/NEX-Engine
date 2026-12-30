using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

/// <summary>一辆载具的规则数值，全部对应原版 rules(md).ini 里的载具段与武器段。</summary>
public sealed class UnitRule
{
#if NEX_BETA
    public DoorLayout? Door;
    public float? DoorOffset, CushionWash;
#endif
    /// <summary>耐久，对应载具段的 Strength。</summary>
    public float MaxHp;

    /// <summary>载具硬碰撞长宽相对车身的比例，不改变模型、碾压范围和运输容量。</summary>
    public float CollisionScale = 0.7f;

    /// <summary>移动速度（格/秒），由原版 Speed 权重换算而来。</summary>
    public float Speed;

    // 0 保留共用表旧单位制。Beta 的完整运动表显式指定每秒运动帧数。
    internal float MotionHz { get; set; }
#if NEX_BETA
    public bool FireOnMove;
    public float RollingTurnDegrees;
    public float? FireWindup;
    public float FireRecovery;
#endif

    /// <summary>主武器的单发伤害。</summary>
    public float Damage;

    /// <summary>主武器射程（格）。</summary>
    public float Range;

    /// <summary>主武器开火间隔（秒），由原版 ROF 换算而来。</summary>
    public float Cooldown;

    /// <summary>车体 ROT。运动表以每帧 1/256 圈为单位。</summary>
    public float Rot;

    /// <summary>炮塔 ROT，与车体同单位；0 表示没有独立炮塔。</summary>
    public float TurretRot;

    /// <summary>
    /// 待机观察时炮塔 ROT；0 表示沿用默认节奏（炮塔转速的 45%）。
    /// 对应 rulesmd.ini 里的 IdleTurretRot。
    /// </summary>
    public float IdleTurretRot;

    /// <summary>
    /// 一次攻击打出的炮弹数。天启双管为 2：两根炮管各射一发，各结算一次伤害；
    /// 其余单位默认为 1。
    /// </summary>
    public int Salvo = 1;

    /// <summary>
    /// 展开后变成的建筑类型（原版 DeploysInto）。非 null 表示这是一辆基地车，
    /// 原地展开完成后会被世界层替换成对应建筑，而不是继续当单位用。
    /// </summary>
    public string? DeployInto;

    /// <summary>按单位覆盖受损烟雾时长，单位为秒。没有覆盖时使用全局值。</summary>
    internal float? SmokeTimeOverride;
    public float DamageSmokeTime
    {
        get => SmokeTimeOverride ?? UnitRules.DamageSmoke.DurationSeconds;
        set => SmokeTimeOverride = float.IsFinite(value) ? Math.Clamp(value,0,DamageSmokeRules.MaxSeconds) : null;
    }

    /// <summary>视野半径（格），对应 rules 里的 Sight；0 表示没写，由 FogOfWar 按类型给默认值。</summary>
    public float Sight;

    /// <summary>是否悬浮：悬浮单位贴着地面浮空，可以越过水面（机器人坦克）。</summary>
    public bool Hover;

    /// <summary>是否一边转弯一边前进（对应 rules 里的 TurnWhileMoving）。默认 false：先转身再起步。</summary>
    public bool TurnWhileMoving;

    /// <summary>开火时是否抛壳（对应 rules 里的 Casing=yes）。</summary>
    public bool EjectsCasing;

    /// <summary>
    /// 弹壳用的美术名（Casing= 写的是 vxl/shp 名字时）。为 null 表示用引擎程序化的黄铜弹壳。
    /// </summary>
    public string? CasingArt;

    /// <summary>开火抖动的幅度（像素，对应 rules 里的 FireShake）；0 表示不抖。</summary>
    public float FireShake = Unit.DefaultFireShake;

    /// <summary>开火抖动持续多久（秒，对应 rules 里的 FireShakeTime）。</summary>
    public float FireShakeTime = Unit.DefaultFireShakeTime;

    /// <summary>
    /// 幻影坦克（原版 Mirage Tank）：待机时伪装成树，移动或开火时显形。
    /// </summary>
    public bool DisguisesAsTree;

    /// <summary>
    /// 一次齐射可以同时瞄准的空中目标数（神盾巡洋舰的散射防空）。
    /// 1 表示所有炮弹都打同一个目标；大于 1 时优先分给射程内不同的敌机。
    /// </summary>
    public int ScatterTargets = 1;

    /// <summary>只打空中目标（神盾巡洋舰的防空炮）：地面与水面单位一律不锁定。</summary>
    public bool AirTargetsOnly;

    /// <summary>
    /// 冲锋碾压（战斗要塞）：交战时不停在射程边缘射击，而是继续冲向敌方步兵所在格把它压死。
    /// </summary>
    public bool RamsTargets;

    /// <summary>
    /// 运输占位（对应原版 Size=）：上运输船时按这个值消耗船的载员容量。
    /// </summary>
    public int Size = 3;

    /// <summary>
    /// 吨位（原版 Weight= 的工程化数值）：越重越稳，越难被大威力爆炸掀翻。
    /// </summary>
    public float Weight = 3.5f;

    /// <summary>船只（对应原版 Naval=yes）：只能在水中行驶。</summary>
    public bool Naval;

    /// <summary>载员容量（对应原版 Passengers=）：能被装载的载具按各自 Size 累加占用；
    /// 只收步兵的运输载具（<see cref="PassengersInfantryOnly"/>）按人头计数，一名步兵占 1 格。</summary>
    public int Passengers;

    /// <summary>载员只收步兵（战斗要塞 / 多功能步兵车）：坦克、船只一律上不去。</summary>
    public bool PassengersInfantryOnly;

    /// <summary>多功能步兵车（原版 IFV）：炮塔与武器随车内步兵类型切换。</summary>
    public bool Ifv;

    /// <summary>
    /// 航空母舰（原版 Spawns= 写了舰载机机型）：可以作为固定翼飞机的母港，甲板上能停 3 架。
    /// </summary>
    public bool Carrier;

    /// <summary>主武器段名（原版 Primary=），用来查这一门炮的弹头与抛射体。</summary>
    public string? PrimaryWeapon;

    /// <summary>副武器段名（原版 Secondary=）：飞机的对空武器走这一格。</summary>
    public string? SecondaryWeapon;

    /// <summary>
    /// 护甲档位 1~7（原版 Armor 折算成统一编号）；0 表示还没配，
    /// 弹头倍率按 1 处理，接入后数值才真正生效。
    /// </summary>
    public int ArmorTier;

    /// <summary>
    /// 固定翼飞机（对应原版 AirportBound=yes）：无视地面单位阻挡直线飞行，
    /// 弹药打完后返航到空军指挥部装填，不参与地面推挤与碾压。
    /// </summary>
    public bool Aircraft;

    /// <summary>
    /// 直升机（对应原版 JumpJet=yes）：悬停在空中，转弯时像固定翼一样边前进边划圆弧，
    /// 只是转弯半径很小；抵达目标后停在空中而不是盘旋。
    /// </summary>
    public bool Helicopter;

    /// <summary>巡航高度（格）：只影响绘制与是否腾出地面格子，逻辑位置仍钉在地格上。</summary>
    public float FlightAltitude = 3f;
    internal FlightTuning Flight = FlightTuning.Default;
#if NEX_BETA
    internal DriveProfile? Drive;
    internal Dictionary<string,string>? FlightSection;
#endif

    /// <summary>携带的对地弹药数（对应原版 Ammo=）：每投一枚扣一点。</summary>
    public int Ammo = 1;

    /// <summary>携带的对空弹药数（原版没有对应键，本地 rules 用 AirAmmo= 补齐）。</summary>
    public int AirAmmo;

    /// <summary>能不能靠作战积累军衔；矿车、基地车这类功能性单位写 CanPromote=no。</summary>
    public bool CanPromote = true;

    /// <summary>
    /// 自带的子机机型（原版 Spawns=ASW）：舰船背上停一架独立作战的小飞机，
    /// 与航母的舰载机不同，它不能由玩家生产和指挥，只跟着母舰自动起降。
    /// </summary>
    public string? Spawns;

    /// <summary>自带子机的数量（原版 SpawnsNumber=）；当前引擎按 1 架处理，多的忽略。</summary>
    public int SpawnsNumber = 1;

    /// <summary>子机被打掉后多久补一架（秒，原版 SpawnRegenRate= 按 15 帧/秒折算）。</summary>
    public float SpawnRegenSeconds = 400f / UnitRules.LogicFramesPerSecond;

    /// <summary>潜艇（原版 Underwater=yes）：潜航状态，普通武器锁不到，只有反潜武器能打。</summary>
    public bool Submarine;

    /// <summary>只打潜艇（本地键 AntiSubOnly=yes）：鱼鹰这类反潜机不会去咬水面舰艇与地面目标。</summary>
    public bool AntiSubOnly;

    /// <summary>反潜（本地键 AntiSub=yes）：武器段之外的兜底，确保单位本身锁得到潜航潜艇。</summary>
    public bool AntiSub;

    /// <summary>
    /// 开火前必须船头/车头对准目标（本地键 MustFaceTarget=yes）：
    /// 没有炮塔、炮口朝前的单位（驱逐舰主炮）要等船体转到攻击方向才开炮。
    /// </summary>
    public bool MustFaceTarget;

    // ── 飞机飞行参数（只对飞机生效，逐机型可调）──────────────────────────

    /// <summary>投弹后继续平飞的脱离距离（格，BombRunDistance=）：越大越难马上掉头。</summary>
    public float BombRunDistance = 3.2f;

    /// <summary>允许投弹的机头锥角（弧度，BombReleaseCone=）：越大越容易对准投弹。</summary>
    public float BombReleaseCone = 0.45f;

    /// <summary>飞机到达航点的判定半径（格，ArriveRadius=）：进圈就交给盘旋逻辑。</summary>
    public float AircraftArriveRadius = 1.2f;

    /// <summary>飞机没有目标/弹尽时在空中盘旋多久才返航（秒，LoiterSeconds=）。</summary>
    public float LoiterSeconds = 8f;

    /// <summary>
    /// 被击毁时原地自爆的伤害（本地键 DeathExplosionDamage=）；0 表示不自爆。
    /// 自爆卡车与恐怖分子共用这一套：死亡瞬间对周围单位结算一次溅射伤害。
    /// </summary>
    public float DeathExplosionDamage;

    /// <summary>死亡自爆的半径（格，DeathExplosionRadius=）。</summary>
    public float DeathExplosionRadius;

    /// <summary>死亡自爆用的弹头名（DeathExplosionWarhead=）；null 表示不做护甲修正。</summary>
    public string? DeathExplosionWarhead;

#if NEX_BETA
    /// <summary>
    /// 自愈（原版 SelfHealing=yes）：交战中不掉血时缓慢回血，但只补到半血为止。
    /// 速率取原版全局值 SelfHealUnitAmount=5 / SelfHealUnitFrames=75 帧，约 1 点/秒。
    /// </summary>
    public bool SelfHealing;

    /// <summary>
    /// 无限弹药（原版不写 Ammo= 的飞行单位，例如基洛夫飞艇）：
    /// 开火不自减，也不会因为弹尽而返航装填。
    /// </summary>
    public bool InfiniteAmmo;
    /// <summary>保留无限弹药的余量栏。关掉后，无消耗的机炮不占用舱容行。</summary>
    public bool ShowInfiniteAmmo = true;

    /// <summary>
    /// 副武器是专门的对空炮（本地键 AntiAirSecondary=yes）：打飞机时整套切到 Secondary 那一门。
    /// 原版只对防空履带车、海蝎、天启这类单位有效，其他单位的副武器另有用途
    /// （驱逐舰的 ASWLauncher 是放飞鱼鹰的发射器，乌贼的 SquidPunch 是缠船用的），不能一律当高炮。
    /// </summary>
    public bool AntiAirSecondary;
#endif
}

/// <summary>
/// 载具数值表。默认值取自原版 rules(md).ini 并保持本工程的现有手感，
/// 启动时由 Ra2Game 用 ra2.mix 里的 rules(md).ini 填充，再用工程目录下
/// 可编辑的 rules\rulesmd.ini 覆盖同名键。步兵数值另见 InfantryRules。
/// </summary>
public static class UnitRules
{
#if NEX_BETA
    public static void ResetTransportDoors()
    {
        TransportSettings.Reset();
        ModelLayout.Load(new());
        foreach(var rule in Rules.Values)
        {
            rule.Door=null;
            rule.DoorOffset=rule.CushionWash=null;
        }
    }
#endif
    public static DamageSmokeRules DamageSmoke { get; private set; } = new();

    public static void ResetDamageSmoke()
    {
        DamageSmoke = new();
        foreach (var rule in Rules.Values) rule.SmokeTimeOverride = null;
    }

    /// <summary>旧版 Speed 权重到「格/秒」的换算系数：1 = 0.5 格/秒。</summary>
    public const float SpeedCellsPerSecond = 0.5f;

    /// <summary>原版 ROF 以逻辑帧为单位，逻辑帧率为 15 帧/秒。</summary>
    public const float LogicFramesPerSecond = 15f;

    /// <summary>引擎类型名 → rules(md).ini 段名。</summary>
#if NEX_BETA
    internal static string? ActorSection(string type) => SectionNames.GetValueOrDefault(type);
#endif
    private static readonly Dictionary<string, string> SectionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gtnk"] = "GTNK",
        ["htnk"] = "HTNK",
        ["mtnk"] = "MTNK",
        ["ttnk"] = "TTNK",
        ["fv"] = "FV",
        ["harv"] = "HARV",
        ["amcv"] = "AMCV",
        ["mirage"] = "MGTK",
        ["prism"] = "SREF",
        ["robo"] = "ROBO",
        ["bfort"] = "BFRT",
        ["lcrf"] = "LCRF",
        ["dest"] = "DEST",
        ["aegis"] = "AEGIS",
        ["sub"] = "SUB",
        ["asw"] = "ASW",
        ["carrier"] = "CARRIER",
        ["orca"] = "ORCA",
        ["beag"] = "BEAG",
        ["shad"] = "SHAD",
        ["orca_cv"] = "ORCA_CV",
        ["beag_cv"] = "BEAG_CV",
    };

    /// <summary>
    /// 内置默认值，与 rules\rulesmd.ini 的初始内容一致。
    /// 素材包与本地 ini 都读不到（或某个键没写）时用这里的数，游戏不会因为找不到文件而跑偏。
    /// </summary>
    private static readonly Dictionary<string, UnitRule> Rules = new(StringComparer.OrdinalIgnoreCase)
    {
        // [GTNK] 灰熊：320 耐久、1.8 格/秒；GTNKWeapon（Damage=55、ROF=18、Range=5）
        ["gtnk"] = new UnitRule
        {
            MaxHp = 320f,
            Size = 3,
            Weight = 3.5f,
            Speed = 1.8f,
            Damage = 55f,
            Range = 5f,
            Cooldown = 18f / LogicFramesPerSecond,
            EjectsCasing = true,
            Rot = UnitCatalog.Rot,
            TurretRot = UnitCatalog.TurretRot,
        },

        // [HTNK] 犀牛：更重、伤害更高
        ["htnk"] = new UnitRule
        {
            MaxHp = 400f,
            Size = 3,
            Weight = 4.5f,
            Speed = 1.5f,
            Damage = 80f,
            Range = 5f,
            Cooldown = 27f / LogicFramesPerSecond,
            EjectsCasing = true,
            Rot = UnitCatalog.Rot,
            TurretRot = UnitCatalog.TurretRot,
        },

        // [MTNK] 天启：炮塔庞大，转得和车体一样慢；双管齐射，一次攻击打两发
        ["mtnk"] = new UnitRule
        {
            MaxHp = 300f,
            Size = 3,
            Weight = 6f,
            Speed = 1.6f,
            Damage = 60f,
            Range = 5.5f,
            Cooldown = 21f / LogicFramesPerSecond,
            EjectsCasing = true,
            Rot = UnitCatalog.Rot,
            TurretRot = UnitCatalog.Rot,
            Salvo = 2,
        },

        // [TTNK] 磁能：高伤害、间隔长
        ["ttnk"] = new UnitRule
        {
            MaxHp = 350f,
            Size = 3,
            Weight = 5f,
            Speed = 1.5f,
            Damage = 70f,
            Range = 5f,
            Cooldown = 22.5f / LogicFramesPerSecond,
            Rot = UnitCatalog.Rot,
            TurretRot = UnitCatalog.TurretRot,
        },

        // [FV] 多功能步兵车：轻装甲、高射速
        // [FV] 多功能步兵车（IFV）：只装 1 名步兵，炮塔与武器由乘客决定
        ["fv"] = new UnitRule
        {
            MaxHp = 200f,
            Size = 2,
            Weight = 2f,
            Speed = 2.2f,
            Damage = 28f,
            Range = 4f,
            Cooldown = 9f / LogicFramesPerSecond,
            EjectsCasing = true,
            Rot = UnitCatalog.Rot,
            TurretRot = UnitCatalog.TurretRot,
            Passengers = 1,
            PassengersInfantryOnly = true,
            Ifv = true,
        },

        // [HARV] 矿车：没有武器，也不接受攻击指令，只负责采矿
        ["harv"] = new UnitRule
        {
            MaxHp = 100f,
            Size = 3,
            Weight = 5f,
            Speed = 1.6f,
            Damage = 0f,
            Range = 0f,
            Cooldown = 0f,
            Rot = UnitCatalog.Rot,
            TurretRot = UnitCatalog.TurretRot,
            CanPromote = false,
        },

        // [AMCV] 盟军基地车：1000 耐久、Weight=3.5 的慢速支援车，没有武器；
        // DeploysInto=GACNST，展开后原地变成基地主建筑
        ["amcv"] = new UnitRule
        {
            MaxHp = 1000f,
            Size = 6,
            Weight = 10f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 0f,
            Range = 0f,
            Cooldown = 0f,
            Rot = UnitCatalog.Rot,
            TurretRot = 0f,
            DeployInto = BuildingCatalog.ConstructionYard,
            CanPromote = false,
        },

        // [MGTK] 幻影坦克：200 耐久、轻装甲；Turret=no，炮口跟车体走；
        // 主武器 MirageGun（Damage=100、ROF=70、Range=7）
        ["mirage"] = new UnitRule
        {
            MaxHp = 200f,
            Size = 3,
            Weight = 4f,
            Speed = 7f * SpeedCellsPerSecond,
            Damage = 100f,
            Range = 7f,
            Cooldown = 70f / LogicFramesPerSecond,
            EjectsCasing = true,
            DisguisesAsTree = true,
            Rot = UnitCatalog.Rot,
            TurretRot = 0f,
        },

        // [SREF] 光棱坦克：150 耐久、Turret=yes；
        // 主武器 Comet（Damage=100、ROF=100、Range=10）
        ["prism"] = new UnitRule
        {
            MaxHp = 150f,
            Size = 3,
            Weight = 4f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 100f,
            Range = 10f,
            Cooldown = 100f / LogicFramesPerSecond,
            Rot = UnitCatalog.Rot,
            TurretRot = UnitCatalog.TurretRot,
        },

        // [ROBO] 机器人坦克：180 耐久、Turret=yes、Speed=10、Hover=yes、
        // TurnWhileMoving=yes、ROT=20（车体 300 度/秒，普通坦克的四倍）、
        // TurretRot=24（炮塔 360 度/秒，比车体更快）；
        // 主武器 Robogun（Damage=65、ROF=60、Range=5）
        ["robo"] = new UnitRule
        {
            MaxHp = 180f,
            Size = 3,
            Weight = 2.5f,
            Speed = 10f * SpeedCellsPerSecond,
            Damage = 65f,
            Range = 5f,
            Cooldown = 60f / LogicFramesPerSecond,
            Hover = true,
            TurnWhileMoving = true,
            EjectsCasing = true,
            Rot = 20f,
            TurretRot = 24f,
        },

        // [BFRT] 战斗要塞：600 耐久、无炮塔、Speed=4；
        // 主武器 20mmRapid（Damage=30、ROF=20、Range=5.5）
        ["bfort"] = new UnitRule
        {
            MaxHp = 600f,
            Size = 6,
            Weight = 9f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 30f,
            Range = 5.5f,
            Cooldown = 20f / LogicFramesPerSecond,
            EjectsCasing = true,
            Rot = UnitCatalog.Rot,
            TurretRot = 0f,
            // 原版战斗要塞能装 5 名步兵：本项目步兵 Size=3，容量按 15 折算；
            // 只收步兵，坦克与船只不允许上车
            Passengers = 15,
            PassengersInfantryOnly = true,
            // 交战时直接冲上去压死敌方步兵，而不是停在射程边缘对射
            RamsTargets = true,
        },

        // [LCRF] 原版登陆艇（Landing Craft）：气垫运输船，悬浮着水面与陆地都能走，
        // 能装 12 点 Size 的载具
        ["lcrf"] = new UnitRule
        {
            MaxHp = 300f,
            Size = 16,
            Weight = 6f,
            Speed = 6f * SpeedCellsPerSecond,
            Damage = 0f,
            Range = 0f,
            Cooldown = 0f,
            Naval = true,
            Hover = true,
            Passengers = 12,
            Rot = UnitCatalog.Rot,
            TurretRot = 0f,
        },

        // 驱逐舰：船坞里的基础火力船，主炮 155mm；背上自带一架鱼鹰反潜机（见 [ASW]）。
        // 注意：驱逐舰不是航母，不能生产舰载机、也不参与航母的甲板机位统计
        ["dest"] = new UnitRule
        {
            MaxHp = 600f,
            Size = 6,
            Weight = 3f,
            Speed = 6f * SpeedCellsPerSecond,
            Damage = 60f,
            Range = 8f,
            Cooldown = 110f / LogicFramesPerSecond,
            Naval = true,
            Sight = 7f,
            PrimaryWeapon = "155mm",
            Spawns = "asw",
            MustFaceTarget = true,
            Rot = 5f,
            TurretRot = 0f,
        },

        // [ASW] 鱼鹰反潜机：驱逐舰背上的小型反潜机，只打潜艇；
        // 弹药打光后飞回母舰甲板补给，玩家不能选中它，也不占用机场/航母机位
        ["asw"] = new UnitRule
        {
            MaxHp = 100f,
            Size = 2,
            Weight = 2f,
            Damage = 50f,
            Range = 3f,
            Cooldown = 3f / LogicFramesPerSecond,
            Aircraft = true,
            FlightAltitude = 2.5f,
            Ammo = 1,
            AirAmmo = 0,
            Sight = 4f,
            PrimaryWeapon = "ASWBomb",
            AntiSubOnly = true,
            AntiSub = true,
            Rot = 12f,
            TurretRot = 0f,
            // 小机体不用重型攻击机的长脱离段与大盘旋圈：
            // 投完弹必须从目标头顶飞过去再转弯：脱离段要长到能越过目标，
            // 不能因为目标离母舰很近就投完立刻掉头返航
            Speed = 8f * SpeedCellsPerSecond,
            BombRunDistance = 3f,
            BombReleaseCone = 0.6f,
            AircraftArriveRadius = 0.8f,
            LoiterSeconds = 3f,
        },

        // [SUB] 台风攻击潜艇：潜航单位，普通武器无法锁定，只有反潜武器（鱼鹰）能打；
        // 下潜状态仍会攻击水面舰船，逼对手用反潜手段应对
        ["sub"] = new UnitRule
        {
            MaxHp = 600f,
            Size = 6,
            Weight = 4f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 100f,
            Range = 7f,
            Cooldown = 120f / LogicFramesPerSecond,
            Naval = true,
            Submarine = true,
            Sight = 4f,
            PrimaryWeapon = "SubTorpedo",
            Rot = 2f,
            TurretRot = 0f,
        },

        // [AEGIS] 神盾巡洋舰：800 耐久、轻装甲、ROT=1 船体庞大转向很慢；
        // 主武器 Medusa（Damage=100、ROF=15、Range=12）在原版只打空中目标
        ["aegis"] = new UnitRule
        {
            MaxHp = 800f,
            Size = 6,
            Weight = 4f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 100f,
            Range = 12f,
            Cooldown = 15f / LogicFramesPerSecond,
            Naval = true,
            Sight = 8f,
            PrimaryWeapon = "Medusa",
#if !NEX_BETA
            ScatterTargets = 3,
#endif
            AirTargetsOnly = true,
            Rot = 1f,
            TurretRot = 0f,
        },

        // [CARRIER] 航空母舰：800 耐久、重装甲、ROT=1；Primary=HornetLauncher 是舰载机发射器，
        // 不是直接开火的武器（Spawner=yes），因此本舰没有直射火力
        ["carrier"] = new UnitRule
        {
            MaxHp = 800f,
            Size = 6,
            Weight = 5f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 0f,
            Range = 0f,
            Cooldown = 0f,
            Naval = true,
            Sight = 7f,
            PrimaryWeapon = "HornetLauncher",
            Rot = 1f,
            TurretRot = 0f,
            Carrier = true,
        },

        // [ORCA] 入侵者战机（Intruder，模型 FALC）：150 耐久、Speed=14、ROT=3、Ammo=1，
        // 主武器 Maverick（Damage=150、ROF=10、Range=6，AirToGroundMissile / ORCAAP）
        ["orca"] = new UnitRule
        {
            MaxHp = 150f,
            Size = 4,
            Weight = 3f,
            Speed = 14f * SpeedCellsPerSecond,
            Damage = 150f,
            Range = 6f,
            Cooldown = 10f / LogicFramesPerSecond,
            Aircraft = true,
            FlightAltitude = 4.5f,
            Ammo = 1,
            AirAmmo = 2,
            PrimaryWeapon = "OrcaBomb",
            SecondaryWeapon = "OrcaMissile",
            Rot = 3f,
            TurretRot = 0f,
        },

        // [BEAG] 黑鹰战机（Black Eagle）：200 耐久，主武器 Maverick2（Damage=200、ROF=10、Range=6）
        ["beag"] = new UnitRule
        {
            MaxHp = 200f,
            Size = 4,
            Weight = 3f,
            Speed = 14f * SpeedCellsPerSecond,
            Damage = 200f,
            Range = 6f,
            Cooldown = 10f / LogicFramesPerSecond,
            Aircraft = true,
            FlightAltitude = 7f,
            Ammo = 1,
            AirAmmo = 2,
            PrimaryWeapon = "BlackEagleBomb",
            SecondaryWeapon = "BlackEagleMissile",
            Rot = 3f,
            TurretRot = 0f,
        },

        // [SHAD] 夜莺直升机（BlackHawk Transport）：175 耐久、Speed=14、ROT=5，
        // 原版是低空运输机，这里先做成 demo：低空巡航 + 机枪对地，后续再补载员与悬停
        ["shad"] = new UnitRule
        {
            MaxHp = 175f,
            Size = 5,
            Weight = 4f,
            Speed = 14f * SpeedCellsPerSecond,
            Damage = 40f,
            Range = 6f,
            Cooldown = 40f / LogicFramesPerSecond,
            Aircraft = true,
            Helicopter = true,
            FlightAltitude = 3.5f,
            Ammo = 20,
            AirAmmo = 0,
            Passengers = 5,
            PrimaryWeapon = "BlackHawkCannon",
            Rot = 5f,
            TurretRot = 0f,
        },

        // 舰载型入侵者：与 [ORCA] 同一种飞机（同外观、同武器），只是默认由航母甲板起降，
        // 造价在 ProductCatalog 里更贵；单独一条规则是为了让它有自己的造价与机位归属
        ["orca_cv"] = new UnitRule
        {
            MaxHp = 150f,
            Size = 4,
            Weight = 3f,
            Speed = 14f * SpeedCellsPerSecond,
            Damage = 150f,
            Range = 6f,
            Cooldown = 10f / LogicFramesPerSecond,
            Aircraft = true,
            FlightAltitude = 4.5f,
            Ammo = 1,
            AirAmmo = 2,
            PrimaryWeapon = "OrcaBomb",
            SecondaryWeapon = "OrcaMissile",
            Rot = 3f,
            TurretRot = 0f,
        },

        // 舰载型黑鹰：与 [BEAG] 同一种飞机，造价更高，靠航母甲板起降
        ["beag_cv"] = new UnitRule
        {
            MaxHp = 200f,
            Size = 4,
            Weight = 3f,
            Speed = 14f * SpeedCellsPerSecond,
            Damage = 200f,
            Range = 6f,
            Cooldown = 10f / LogicFramesPerSecond,
            Aircraft = true,
            FlightAltitude = 7f,
            Ammo = 1,
            AirAmmo = 2,
            PrimaryWeapon = "BlackEagleBomb",
            SecondaryWeapon = "BlackEagleMissile",
            Rot = 3f,
            TurretRot = 0f,
        },
    };

#if NEX_BETA
    internal static IEnumerable<string> RegisteredTypes => Rules.Keys;
#endif

    /// <summary>取某个类型的规则；未登记的类型返回 null，由调用方退回内置兜底值。</summary>
    public static UnitRule? Get(string type)
    {
        return Rules.TryGetValue(type, out var rule) ? rule : null;
    }

    public static IEnumerable<string> AircraftTypes
    {
        get
        {
            foreach (var entry in Rules)
                if (entry.Value.Aircraft) yield return entry.Key;
        }
    }

    /// <summary>所有已登记类型的主武器段名（去重），用来只预载实际用得到的抛射体素材。</summary>
    public static IEnumerable<string> PrimaryWeapons
    {
        get
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in Rules.Values)
                if (rule.PrimaryWeapon is { Length: > 0 } weapon)
                    names.Add(weapon);

            return names;
        }
    }

    /// <summary>所有载具用到的弹壳美术名（去重），渲染层据此只预载真正会用到的弹壳素材。</summary>
    public static IEnumerable<string> CasingArts
    {
        get
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in Rules.Values)
                if (rule.CasingArt is { Length: > 0 } art)
                    names.Add(art);

            return names;
        }
    }

    /// <summary>用 rules(md).ini 文本覆盖默认值。找不到的段与键保持原值。</summary>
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
        Rules[type] = new UnitRule();
    }

    public static void LoadFromSections(Dictionary<string, Dictionary<string, string>> sections)
    {
        TransportSettings.Load(sections);
        if(sections.ContainsKey(ModelLayout.Section)||sections.ContainsKey("NexUnitTypes"))ModelLayout.Load(sections);
#else
    {
        var sections = Parse(iniText);
#endif

        DamageSmoke = DamageSmoke.Apply(sections);
#if NEX_BETA
        bool loadDrives = sections.ContainsKey("NexDrive") || sections.ContainsKey("NexUnitTypes");
#endif
        foreach (var pair in SectionNames)
        {
            if (sections.TryGetValue(pair.Value, out var section))
                Apply(sections, section, pair.Key, Rules[pair.Key]);
#if NEX_BETA
            if (!loadDrives && section == null) continue;
            var rule = Rules[pair.Key];
            if (loadDrives) rule.Drive = DriveProfile.Read(sections, pair.Key, rule.Aircraft);
            if (rule.Aircraft)
            {
                // A drive-only toggle must not erase editor settings on aircraft
                // whose own section wasn't part of the incremental update.
                if (section != null) rule.FlightSection = section;
                rule.Flight = new FlightTuning(rule.FlightSection, rule.Drive?.Flight);
            }
#endif
        }
    }

    private static void Apply(Dictionary<string, Dictionary<string, string>> sections,
        Dictionary<string, string> section, string type, UnitRule rule)
    {
        if (TryFloat(section, "Strength", out var strength))
            rule.MaxHp = strength;

        if (TryFloat(section, "Speed", out var speed) && float.IsFinite(speed) && speed >= 0f)
        {
            rule.MotionHz = MotionRules.ReadHz(sections);
            rule.Speed = MotionRules.CellsPerSecond(speed, rule.MotionHz);
        }

        if (TryFloat(section, "ROT", out var rot) && float.IsFinite(rot) && rot >= 0f)
            rule.Rot = rot;

        // Beta 的运动表重新声明炮塔，避免从共用表继承独立转速。
        if (rule.MotionHz > 0f && TryParseFlag(section, "Turret", out var turret))
            rule.TurretRot = turret ? rule.Rot : 0f;
        if (TryFloat(section, "TurretRot", out var turretRot) && float.IsFinite(turretRot) && turretRot >= 0f)
            rule.TurretRot = turretRot;

        // 待机观察的炮塔转速；不写或写 0 就按炮塔转速的 45% 自动取值
        if (TryFloat(section, "IdleTurretRot", out var idleTurretRot) && float.IsFinite(idleTurretRot))
            rule.IdleTurretRot = Math.Max(0f, idleTurretRot);

#if NEX_BETA
        if (TryParseFlag(section, "FireOnMove", out var movingFire) ||
            TryParseFlag(section, "OpportunityFire", out movingFire))rule.FireOnMove=movingFire;
        else if(section.ContainsKey("NexType"))rule.FireOnMove=false;
        if (TryFloat(section, "RollingTurnDegrees", out var rolling) && float.IsFinite(rolling))
            rule.RollingTurnDegrees = Math.Clamp(rolling, 0f, 45f);
        if (TryFloat(section, "FireWindup", out var windup) && float.IsFinite(windup))
            rule.FireWindup = Math.Clamp(windup, 0f, 2f);
        if (TryFloat(section, "FireRecovery", out var recovery) && float.IsFinite(recovery))
            rule.FireRecovery = Math.Clamp(recovery, 0f, 2f);
#endif

        // 双管单位的齐射弹数；写成 1 或不写就是单发
        if (TryFloat(section, "Salvo", out var salvo))
            rule.Salvo = Math.Max(1, (int)salvo);

        if (TryFloat(section, "DamageSmokeTime", out var smokeTime) && float.IsFinite(smokeTime))
            rule.DamageSmokeTime = smokeTime;
#if NEX_BETA
        if(section.TryGetValue("CargoDoor",out var door) && Enum.TryParse<DoorLayout>(door,true,out var layout)
            && Enum.IsDefined(layout)) rule.Door=layout;
        if(TryFloat(section,"CargoDoorOffset",out float offset) && float.IsFinite(offset))
            rule.DoorOffset=Math.Clamp(offset,.1f,1.8f);
        if(TryFloat(section,"CushionWash",out float wash) && float.IsFinite(wash))
            rule.CushionWash=Math.Clamp(wash,0,1.5f);
#endif

        // 视野半径（格）：原版 Sight，可在此逐单位覆盖
        if (TryFloat(section, "Sight", out var sight))
            rule.Sight = Math.Max(0f, sight);

        // 悬浮（机器人坦克）：贴地浮空，可越过水面
        if (TryParseFlag(section, "Hover", out var hover))
            rule.Hover = hover;

        // 边转弯边移动（悬浮机器人）：不写就是先转身再起步
        if (TryParseFlag(section, "TurnWhileMoving", out var turnWhileMoving))
            rule.TurnWhileMoving = turnWhileMoving;

        // 抛壳：yes/true 用引擎程序化弹壳；写美术名（如 shellcasing）则交给渲染端找 vxl/shp
        if (section.TryGetValue("Casing", out var casing) && casing.Trim().Length > 0)
        {
            if (TryParseFlag(section, "Casing", out var ejectCasing))
            {
                rule.EjectsCasing = ejectCasing;
            }
            else
            {
                rule.EjectsCasing = true;
                rule.CasingArt = casing.Trim();
            }
        }

        // 开火抖动：幅度（像素）与时长（秒），0 幅度等于关掉
        if (TryFloat(section, "FireShake", out var fireShake))
            rule.FireShake = Math.Max(0f, fireShake);
        if (TryFloat(section, "FireShakeTime", out var fireShakeTime))
            rule.FireShakeTime = Math.Max(0f, fireShakeTime);

        // 运输占位与吨位：Size 决定上船消耗多少容量，Weight 决定多难被爆炸掀翻
        if (section.TryGetValue("Size", out var size) && int.TryParse(size.Trim(), out var sizeValue))
            rule.Size = Math.Max(1, sizeValue);
        if (TryFloat(section, "Weight", out var weight))
            rule.Weight = Math.Max(0.1f, weight);

        // 船只与载员容量：Naval=yes 只能在水面行驶，Passengers 是能装多少 Size
        if (TryParseFlag(section, "Naval", out var naval))
            rule.Naval = naval;
        if (section.TryGetValue("Passengers", out var passengers)
            && int.TryParse(passengers.Trim(), out var passengerValue))
            rule.Passengers = Math.Max(0, passengerValue);

        // 航母：只有本地键 Carrier=yes 才算航空母舰。
        // 原版的 Spawns= 只表示「自带子机」（驱逐舰的鱼鹰、航母的黄蜂都用它），
        // 不能直接当成航母，否则驱逐舰会跑去抢航母的甲板机位与舰载机解锁
        if (TryParseFlag(section, "Carrier", out var carrier))
            rule.Carrier = carrier;

        if (section.TryGetValue("Spawns", out var spawns) && spawns.Trim().Length > 0)
            rule.Spawns = spawns.Trim().ToLowerInvariant();

        if (section.TryGetValue("SpawnsNumber", out var spawnsNumber)
            && int.TryParse(spawnsNumber.Trim(), out var spawnsCount))
            rule.SpawnsNumber = Math.Clamp(spawnsCount, 0, 4);

        if (TryFloat(section, "SpawnRegenRate", out var spawnRegenRate) && spawnRegenRate > 0f)
            rule.SpawnRegenSeconds = spawnRegenRate / LogicFramesPerSecond;

        // 潜艇：Underwater=yes；反潜机只打潜艇用本地键 AntiSubOnly=yes
        if (TryParseFlag(section, "Underwater", out var underwater))
            rule.Submarine = underwater;
        if (TryParseFlag(section, "AntiSubOnly", out var antiSubOnly))
            rule.AntiSubOnly = antiSubOnly;
        if (TryParseFlag(section, "AntiSub", out var antiSub))
            rule.AntiSub = antiSub;
        if (TryParseFlag(section, "MustFaceTarget", out var mustFaceTarget))
            rule.MustFaceTarget = mustFaceTarget;

        // 飞机飞行参数：盘旋/投弹手感全部走 ini，逐机型微调
        if (TryParseFloat(section, "BombRunDistance", out var bombRunDistance) && bombRunDistance >= 0f)
            rule.BombRunDistance = bombRunDistance;
        if (TryParseFloat(section, "BombReleaseCone", out var bombReleaseCone) && bombReleaseCone > 0f)
            rule.BombReleaseCone = bombReleaseCone;
        if (TryParseFloat(section, "ArriveRadius", out var arriveRadius) && arriveRadius > 0f)
            rule.AircraftArriveRadius = arriveRadius;
        if (TryParseFloat(section, "LoiterSeconds", out var loiterSeconds) && loiterSeconds >= 0f)
            rule.LoiterSeconds = loiterSeconds;

        // 死亡自爆：自爆卡车 / 恐怖分子这类同归于尽的单位，被击毁时对周围结算一次溅射
        if (TryParseFloat(section, "DeathExplosionDamage", out var deathDamage) && deathDamage > 0f)
            rule.DeathExplosionDamage = deathDamage;
        if (TryParseFloat(section, "DeathExplosionRadius", out var deathRadius) && deathRadius > 0f)
            rule.DeathExplosionRadius = deathRadius;
        if (section.TryGetValue("DeathExplosionWarhead", out var deathWarhead) && deathWarhead.Trim().Length > 0)
            rule.DeathExplosionWarhead = deathWarhead.Trim();

        // 飞机：AirportBound=yes 视为固定翼飞机，Ammo 决定每架次能打几发
        if (TryParseFlag(section, "AirportBound", out var airportBound))
            rule.Aircraft = airportBound;

        // 直升机：原版 JumpJet=yes；使用悬停移动而不是固定翼的转弯半径
        if (TryParseFlag(section, "JumpJet", out var jumpJet))
            rule.Helicopter = jumpJet;
        if (section.TryGetValue("Ammo", out var ammo) && int.TryParse(ammo.Trim(), out var ammoValue))
        {
#if NEX_BETA
            // 原版 Ammo=-1 表示无限弹药（基洛夫飞艇这类不写 Ammo 的飞机也是无限）：
            // 记成「无限」而不是把弹仓清零，否则飞机进不了对地挂载状态
            rule.InfiniteAmmo = ammoValue < 0;
            if (!rule.InfiniteAmmo)
#endif
                rule.Ammo = Math.Max(0, ammoValue);
        }
#if NEX_BETA
        if (TryParseFlag(section, "ShowInfiniteAmmo", out var showAmmo))
            rule.ShowInfiniteAmmo = showAmmo;
        if (TryParseFlag(section, "Aircraft", out var aircraft)) rule.Aircraft = aircraft;
        if (TryParseFlag(section, "Helicopter", out var helicopter)) rule.Helicopter = helicopter;
        if (TryParseFlag(section, "InfiniteAmmo", out var infinite)) rule.InfiniteAmmo = infinite;
        if (TryParseFlag(section, "DisguisesAsTree", out var tree)) rule.DisguisesAsTree = tree;
        if (TryParseFlag(section, "AirTargetsOnly", out var airOnly)) rule.AirTargetsOnly = airOnly;
        if (TryParseFlag(section, "RamsTargets", out var rams)) rule.RamsTargets = rams;
        if (TryParseFlag(section, "PassengersInfantryOnly", out var infantry)) rule.PassengersInfantryOnly = infantry;
        if (TryParseFlag(section, "Ifv", out var ifv)) rule.Ifv = ifv;
        if (TryFloat(section, "ScatterTargets", out var scatter)) rule.ScatterTargets = Math.Max(1, (int)scatter);
        if (TryParseFlag(section, "SelfHealing", out var selfHealing))
            rule.SelfHealing = selfHealing;

        // 副武器是不是对空炮（本地键）：只有写了的单位才会在打飞机时切到 Secondary
        if (TryParseFlag(section, "AntiAirSecondary", out var antiAirSecondary))
            rule.AntiAirSecondary = antiAirSecondary;
#endif

        if (section.TryGetValue("AirAmmo", out var airAmmo) && int.TryParse(airAmmo.Trim(), out var airAmmoValue))
            rule.AirAmmo = Math.Max(0, airAmmoValue);
        if (section.TryGetValue("CanPromote", out var canPromote))
            rule.CanPromote = !canPromote.Trim().Equals("no", StringComparison.OrdinalIgnoreCase);
        if (TryFloat(section, "FlightAltitude", out var flightAltitude) && float.IsFinite(flightAltitude))
            rule.FlightAltitude = Math.Max(0.5f, flightAltitude);

        if (section.TryGetValue("Primary", out var primary))
        {
            rule.PrimaryWeapon = primary;
            ApplyWeapon(sections, primary, rule);
        }

        if (section.TryGetValue("Secondary", out var secondary) && secondary.Trim().Length > 0)
            rule.SecondaryWeapon = secondary;

        // 护甲：原版 Armor= 由适配表映射到 Verses 对应列，数字、字母、常见重量名都认
        if (section.TryGetValue("Armor", out var armor) && TryParseArmorTier(armor, out var armorTier))
            rule.ArmorTier = armorTier;

        // DeploysInto 写的是原版建筑段名（GACNST），换算成本工程的类型名
        if (section.TryGetValue("DeploysInto", out var deploysInto))
            rule.DeployInto = NormalizeDeployTarget(deploysInto);

        if (TryFloat(section, "CollisionScale", out var scale) && float.IsFinite(scale)
            && scale > 0f && scale <= 1f)
            rule.CollisionScale = scale;

        // 占地：两个键同时写了才生效，否则继续按 VXL 模型轮廓自动折算
        if (TryFloat(section, "FootprintWidth", out var footprintWidth)
            && TryFloat(section, "FootprintLength", out var footprintLength))
            UnitCatalog.SetFootprint(type, footprintWidth, footprintLength);
    }

#if NEX_BETA
    internal const int ArmorCount = 11;
#else
    internal const int ArmorCount = 7;
#endif
    /// <summary>
    /// 护甲支持数字、旧版 A~G、tierN。Beta 额外保留完整的原版 Verses 列。
    /// 字母和数字只是输入别名，内部只有一套顺序（1 最薄、7 最厚）。
    /// </summary>
    internal static bool TryParseArmorTier(string raw, out int tier)
    {
        tier = 0;
        var text = raw.Trim().ToLowerInvariant();
        if (text.Length == 0)
            return false;

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            if (number is < 1 or > ArmorCount)
                return false;

            tier = number;
            return true;
        }

        if (text.Length == 1 && text[0] >= 'a' && text[0] <= 'g')
        {
            tier = text[0] - 'a' + 1;
            return true;
        }

        if (text.StartsWith("tier", StringComparison.Ordinal)
            && int.TryParse(text[4..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var explicitTier)
            && explicitTier is >= 1 and <= ArmorCount)
        {
            tier = explicitTier;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 把原版建筑段名换成工程内部类型名。盟军主建筑 GACNST / 苏军主建筑 NACNST 各有自己的类型，
    /// 其余段名统一转小写，找不到对应建筑定义时按无前置的普通建筑处理。
    /// </summary>
    private static string? NormalizeDeployTarget(string raw)
    {
        var name = raw.Trim();
        if (name.Length == 0)
            return null;

        if (string.Equals(name, "GACNST", StringComparison.OrdinalIgnoreCase))
            return BuildingCatalog.ConstructionYard;

        if (string.Equals(name, "NACNST", StringComparison.OrdinalIgnoreCase))
            return BuildingCatalog.SovietConstructionYard;

        return name.ToLowerInvariant();
    }

    private static void ApplyWeapon(Dictionary<string, Dictionary<string, string>> sections,
        string weaponName, UnitRule rule)
    {
        if (!sections.TryGetValue(weaponName, out var weapon))
            return;

        // Spawner=yes 的是舰载机 / 子机的发射器（航母的 HornetLauncher），本身不直接开火：
        // 原版这几个段写的是 Damage=1、Range=25，照着当直射炮用会让航母隔着大半张图打空包弹
        if (TryParseFlag(weapon, "Spawner", out var spawner) && spawner)
        {
            rule.PrimaryWeapon = null;
            rule.Damage = 0f;
            rule.Range = 0f;
            rule.Cooldown = 0f;
            return;
        }

        if (TryFloat(weapon, "Damage", out var damage))
            rule.Damage = damage;

        if (TryFloat(weapon, "Range", out var range))
            rule.Range = range;

        if (TryFloat(weapon, "ROF", out var rof))
            rule.Cooldown = rof / LogicFramesPerSecond;
    }

    /// <summary>解析 ini 文本为「段名 → 键值」，值里的行内注释会被裁掉。</summary>
    private static Dictionary<string, Dictionary<string, string>> Parse(string text)
        => ParseSections(text);

    /// <summary>
    /// 通用的 ini 段解析：按 [段名] 分组，去掉行尾注释，供单位、弹头、抛射体、武器四张表共用。
    /// </summary>
    public static Dictionary<string, Dictionary<string, string>> ParseSections(string text)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(";"))
                continue;

#if NEX_BETA
            // [段名] 后可以跟注释。不完整的段也要截断上一节，避免串入前一个单位。
            if (line.StartsWith('['))
            {
                int close = line.IndexOf(']');
                int commentStart = line.IndexOf(';');
                string name = close > 1 && (commentStart < 0 || commentStart > close)
                    ? line[1..close].Trim() : string.Empty;
                current = null;
                if (name.Length > 0 && !sections.TryGetValue(name, out current))
                    sections[name] = current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }
#else
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections[line[1..^1].Trim()] = current;
                continue;
            }

#endif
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

    internal static bool TryFloat(Dictionary<string, string> section, string key, out float value)
        => TryParseFloat(section, key, out value);

    /// <summary>读取一个浮点数键。</summary>
    internal static bool TryParseFloat(Dictionary<string, string> section, string key, out float value)
    {
        value = 0f;
        return section.TryGetValue(key, out var raw)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>读取一个 yes/no/true/false/1/0 开关。</summary>
    internal static bool TryParseFlag(Dictionary<string, string> section, string key, out bool value)
    {
        value = false;
        if (!section.TryGetValue(key, out var raw))
            return false;

        var text = raw.Trim().ToLowerInvariant();
        value = text is "yes" or "true" or "1";
        return true;
    }

#if NEX_BETA
    /// <summary>
    /// β：苏军载具。类型名 → 原版 rules(md).ini 段名与内置兜底数值；
    /// 启动时若读到原版 rules(md).ini 与本地 rules\rulesmd.ini，同名段会覆盖这些值。
    /// 这批单位暂时直接进盟军建造栏，使用盟军阵营色与生产权限。
    /// </summary>
    static UnitRules()
    {
        void Map(string type, string section, UnitRule rule)
        {
            SectionNames[type] = section;
            Rules[type] = rule;
        }

        // [V3] V3 火箭车：超远射程、超长装填，一发定胜负
        Map("v3", "V3", new UnitRule
        {
            MaxHp = 150f, Size = 3, Weight = 4f,
            Speed = 3f * SpeedCellsPerSecond,
            Damage = 200f, Range = 12f, Cooldown = 180f / LogicFramesPerSecond,
            PrimaryWeapon = "V3Launcher",
            Rot = UnitCatalog.Rot, TurretRot = 0f, Sight = 8f,
        });

        // [DRON] 恐怖机器人：悬浮、极快、贴脸撕咬
        Map("dron", "DRON", new UnitRule
        {
            MaxHp = 200f, Size = 2, Weight = 2f,
            Speed = 9f * SpeedCellsPerSecond,
            Damage = 50f, Range = 1.2f, Cooldown = 60f / LogicFramesPerSecond,
            Hover = true, TurnWhileMoving = true,
            PrimaryWeapon = "DroneJaw",
            Rot = 25f, TurretRot = 0f, Sight = 5f,
        });

        // [HTK] 防空履带车：轻型防空车，炮塔转得快；能装 5 名步兵（原版 Passengers=5）
        Map("htk", "HTK", new UnitRule
        {
            MaxHp = 200f, Size = 3, Weight = 2f,
            Speed = 6f * SpeedCellsPerSecond,
            Damage = 20f, Range = 4f, Cooldown = 20f / LogicFramesPerSecond,
            EjectsCasing = true, PrimaryWeapon = "FlakTrackGun",
            // 副武器是对空高炮：打飞机时换成它（伤害 35、射程 10，比地面炮远一倍多）
            SecondaryWeapon = "FlakTrackAAGun", AntiAirSecondary = true,
            Passengers = 5,
            Rot = UnitCatalog.Rot, TurretRot = 8f, Sight = 7f,
        });

        // [ZEP] 基洛夫飞艇：极慢、极厚、炸弹很痛；
        // 原版不写 Ammo=，也就是弹药无限、不需要返航装填；飞艇还会缓慢自愈
        Map("zep", "ZEP", new UnitRule
        {
            MaxHp = 2000f, Size = 6, Weight = 8f,
            Speed = 1.5f * SpeedCellsPerSecond,
            Damage = 200f, Range = 3f, Cooldown = 30f / LogicFramesPerSecond,
            Aircraft = true, FlightAltitude = 8f, Ammo = 6, AirAmmo = 0,
            InfiniteAmmo = true, SelfHealing = true,
            PrimaryWeapon = "KirovBomb",
            Rot = 2f, TurretRot = 0f, Sight = 8f,
        });

        // [SCHP] 攻城直升机：悬停炮击，弹尽回机场
        Map("schp", "SCHP", new UnitRule
        {
            MaxHp = 200f, Size = 3, Weight = 3f,
            Speed = 7f * SpeedCellsPerSecond,
            Damage = 60f, Range = 6f, Cooldown = 40f / LogicFramesPerSecond,
            Aircraft = true, Helicopter = true, FlightAltitude = 4f, Ammo = 10, AirAmmo = 0,
            PrimaryWeapon = "SiegeCannon",
            Rot = 8f, TurretRot = 0f, Sight = 7f,
        });

        // [DTRUCK] 自爆卡车：血量薄、死亡时大范围自爆
        Map("dtruck", "DTRUCK", new UnitRule
        {
            MaxHp = 200f, Size = 3, Weight = 4f,
            Speed = 5f * SpeedCellsPerSecond,
            Damage = 0f, Range = 0f, Cooldown = 0f,
            DeathExplosionDamage = 500f, DeathExplosionRadius = 3f,
            DeathExplosionWarhead = "HE",
            Rot = 6f, TurretRot = 0f, CanPromote = false, Sight = 6f,
        });

        // [SMCV] 苏军基地车：展开成苏军自己的建造厂 NACNST
        Map("smcv", "SMCV", new UnitRule
        {
            MaxHp = 1000f, Size = 6, Weight = 10f,
            Speed = 2f * SpeedCellsPerSecond,
            Damage = 0f, Range = 0f, Cooldown = 0f,
            DeployInto = BuildingCatalog.SovietConstructionYard,
            Rot = UnitCatalog.Rot, TurretRot = 0f, CanPromote = false,
        });

        // [HIND] 雌鹿：运输直升机，机炮压制；原版 Passengers=10
        Map("hind", "HIND", new UnitRule
        {
            MaxHp = 300f, Size = 5, Weight = 4f,
            Speed = 10f * SpeedCellsPerSecond,
            Damage = 30f, Range = 5f, Cooldown = 20f / LogicFramesPerSecond,
            Aircraft = true, Helicopter = true, FlightAltitude = 3.5f,
            Ammo = 20, AirAmmo = 0, Passengers = 10,
            PrimaryWeapon = "HindGun",
            Rot = 6f, TurretRot = 0f, Sight = 7f,
        });

        // [SAPC] 装甲运输船：水陆两栖运输，能装 12 点 Size
        Map("sapc", "SAPC", new UnitRule
        {
            MaxHp = 400f, Size = 16, Weight = 6f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 0f, Range = 0f, Cooldown = 0f,
            Naval = true, Hover = true, Passengers = 12,
            Rot = UnitCatalog.Rot, TurretRot = 0f, Sight = 6f,
        });

        // [HYD] 海蝎：快速小艇，防空速射炮（副武器 FlakWeapon 负责对空）
        Map("hyd", "HYD", new UnitRule
        {
            MaxHp = 150f, Size = 4, Weight = 2f,
            Speed = 8f * SpeedCellsPerSecond,
            Damage = 30f, Range = 5f, Cooldown = 30f / LogicFramesPerSecond,
            Naval = true, PrimaryWeapon = "SeaScorpionGun",
            SecondaryWeapon = "FlakWeapon", AntiAirSecondary = true,
            Rot = 10f, TurretRot = UnitCatalog.TurretRot, Sight = 7f,
        });

        // [DRED] 无畏级战舰：超远射程的双发导弹，船体转向极慢
        Map("dred", "DRED", new UnitRule
        {
            MaxHp = 1000f, Size = 6, Weight = 7f,
            Speed = 3f * SpeedCellsPerSecond,
            Damage = 300f, Range = 12f, Cooldown = 180f / LogicFramesPerSecond,
            Naval = true, Salvo = 2, PrimaryWeapon = "DreadMissile",
            Rot = 1f, TurretRot = 0f, Sight = 8f,
        });

        // [SQD] 巨型乌贼：贴脸高伤，只能近身缠斗；原版 SelfHealing=yes
        Map("sqd", "SQD", new UnitRule
        {
            MaxHp = 200f, Size = 4, Weight = 3f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 100f, Range = 1.5f, Cooldown = 60f / LogicFramesPerSecond,
            Naval = true, PrimaryWeapon = "SquidGrab", SelfHealing = true,
            Rot = 6f, TurretRot = 0f, Sight = 5f,
        });

        // [SPYP] 侦察机：高速、无武装，只能用来开视野
        Map("spyp", "SPYP", new UnitRule
        {
            MaxHp = 100f, Size = 4, Weight = 2f,
            Speed = 16f * SpeedCellsPerSecond,
            Damage = 0f, Range = 0f, Cooldown = 0f,
            Aircraft = true, FlightAltitude = 9f, Ammo = 1, AirAmmo = 0,
            Rot = 3f, TurretRot = 0f, Sight = 10f,
        });

        // [APOC] 天启坦克：原版的逻辑段名是 APOC（mtnk 只是它的模型名），
        // 之前把类型 mtmk 直接映射到 [MTNK] 会读到真 ini 里灰熊（Grizzly）的数据。
        // 这里改回 APOC 并补齐原版能力：800 耐久、双管 120mmx、副武器 MammothTusk 对空导弹、
        // 半血以下缓慢自愈（SelfHealing=yes）
        Map("mtnk", "APOC", new UnitRule
        {
            MaxHp = 800f, Size = 6, Weight = 3.5f,
            Speed = 4f * SpeedCellsPerSecond,
            Damage = 100f, Range = 5.75f, Cooldown = 80f / LogicFramesPerSecond,
            PrimaryWeapon = "120mmx",
            SecondaryWeapon = "MammothTusk", AntiAirSecondary = true,
            Salvo = 2,
            SelfHealing = true,
            Rot = UnitCatalog.Rot, TurretRot = UnitCatalog.Rot, Sight = 6f,
        });

        // 矿车（原版 SelfHealing=yes）：β 版让它在半血以下缓慢回血
        Rules["harv"].SelfHealing = true;
    }
#endif
}

/// <summary>
/// 多功能步兵车的炮塔 / 武器档位。原版 IFV 有 4 个炮塔模型（fvtur、fvtur1、fvtur2、fvtur3）
/// 和 17 种武器，这里按步兵类型归并成 4 档：
/// 0 导弹（空车）/ 1 机枪（GI 等）/ 2 维修臂（工程师）/ 3 高科技（磁暴、尤里、超时空等）。
/// </summary>
public static class IfvModeRules
{
    /// <summary>一档炮塔对应的数值：炮塔序号、伤害、射程、射击间隔，以及弹道 / 弹头名。</summary>
    public readonly record struct ModeStats(int Turret, float Damage, float Range, float Cooldown,
        string? Projectile, string? Warhead);

    /// <summary>按车内步兵类型选档位；空车回到原版默认的导弹档。</summary>
    public static int ModeFor(string? infantryType) => infantryType switch
    {
        null => 0,
        "gi" => 1,
        "engineer" => 2,
        // 原版动员兵 IFVMode=0：坐进 IFV 仍是默认导弹，而不是 GI 的机枪
        "cons" => 0,
        // 磁暴步兵、尤里、超时空、辐射工兵等高科技步兵统一走 3 号高科炮塔
        _ => 3,
    };

    public static ModeStats StatsFor(string? infantryType) => ModeFor(infantryType) switch
    {
        // 机枪：高射速、低单发，打地面目标
        1 => new ModeStats(1, 20f, 4.2f, 0.2f, "Bullet", "SA"),
        // 维修臂：不参与战斗，由世界层给附近友军载具缓慢回血
        2 => new ModeStats(2, 0f, 0f, 1f, "Bullet", null),
        // 高科技：慢速高伤的能量弹
        3 => new ModeStats(3, 45f, 4.5f, 0.8f, "CannonShell", "Tesla"),
        // 默认导弹：比机枪更慢、更痛，空车状态沿用原版的导弹炮塔
        _ => new ModeStats(0, 30f, 4.5f, 0.9f, "Missile", "Rocket"),
    };
}
