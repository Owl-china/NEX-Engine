using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>单位的运行状态：待机、移动、攻击、死亡过渡等。</summary>
public enum UnitState
{
    Idle,
    Moving,
    Attacking,
    Dying,
    Dead,
    Deploying,
    Undeploying
}

/// <summary>飞机当前挂载的武器：对地炸弹或对空导弹。两类弹药分开计数。</summary>
public enum AircraftWeaponKind
{
    Ground,
    Air,
}

/// <summary>飞机被击落时的坠毁方式：每架飞机按编号稳定抽一种。</summary>
public enum CrashKind
{
    /// <summary>失控滑翔：保持航向往前滑，末段才低头扎下去。</summary>
    Glide,

    /// <summary>绕机身长轴滚转：机头方向基本不变，机体连续翻滚着下坠。</summary>
    Roll,

    /// <summary>原版式螺旋：机头不停偏转，飞机绕着小圈一圈圈往下掉。</summary>
    Spiral,
    Breakup,
    FlatSpin,
    Tumble,
    Skid,
    WingShear,
    TailSlide,
    Skip,
}

/// <summary>幻影坦克伪装形态：默认的树、复制某个单位、复制某栋建筑。</summary>
public enum DisguiseForm
{
    Tree,
    Unit,
    Structure,
}

/// <summary>
/// 战场上的一个单位：步兵或载具。负责移动、转向、开火、受损与死亡动画，
/// 交战目标与寻路由 GameWorld 统一调度。
/// </summary>
public sealed partial class Unit : IDamageable
{
    /// <summary>
    /// 车体的朝向数：β 版加密到 64 向，车身转动时每格的角步长从 11.25° 缩到 5.6°，
    /// 车体旋转看起来才连贯而不是一格一格地跳；α 版仍是 32 向。
    /// </summary>
#if NEX_BETA
    public const int Facings = 64;
#else
    public const int Facings = 32;
#endif

    /// <summary>
    /// 炮塔的朝向数：β 版加密到 128 向，炮塔转动时的每一格从 11.25° 缩到 2.8°，
    /// 待机观察和瞄准看起来才连贯；α 版仍是 32 向。
    /// </summary>
#if NEX_BETA
    public const int TurretFacings = 128;
#else
    public const int TurretFacings = Facings;
#endif

    public const float DyingDuration = 1.2f;

    /// <summary>载具残骸留在战场上的时长（秒），比步兵尸体更久。</summary>
    public const float WreckDuration = 8f;

#if NEX_BETA
    /// <summary>
    /// 载具被击毁后留下烧黑残骸的概率（百分比）。大规模交火时满地残骸既挡视线、
    /// 又让渲染每帧多画上百个残骸精灵；没抽中的车炸成一团火就消失。
    /// </summary>
    public const int WreckChance = 40;

    /// <summary>这一辆车被击毁后是否留下残骸：阵亡时按编号定下来，之后不再变化。</summary>
    public bool LeavesWreck { get; private set; }

    /// <summary>
    /// 上一次体积分离结算后的站位。分离只让这一帧动过的单位发起推挤，
    /// 几千辆并排停驻的方阵谁也不动，整段分离就可以直接跳过。
    /// </summary>
    public float SeparationAnchorX { get; set { if (field != value) PositionChanged(); field = value; } }

    public float SeparationAnchorY { get; set { if (field != value) PositionChanged(); field = value; } }

    /// <summary>锚点是否写过；新建单位从 false 起步，第一帧一定参与分离。</summary>
    public bool SeparationAnchorValid { get; set { if (!value) PositionChanged(); field = value; } }
#endif

    /// <summary>载具被击毁时炮塔被炸飞的概率（百分比）。</summary>
    public const int TurretDetachChance = 35;

    /// <summary>被炸飞的炮塔从脱落到落地所用的时间（秒）。</summary>
    public const float TurretFlightDuration = 0.9f;

    public const float IdleFramesPerSecond = 7f;

    private const float IdleDelayMin = 3f;

    private const float IdleDelayMax = 8f;

    private float _attackTimer;
#if NEX_BETA
    public float ReloadLeft => Math.Max(0, _attackTimer);
    public float AbilityReadyAt { get; internal set; }
    internal float PulseUntil { get; set; }
    internal bool RapidUnload { get; set; }
    internal void PrepareStrike() => _attackTimer = 0;
#endif

    private float _idleStandTime;

    private float _idleDelay;

    private int _idleCycle;

    private float _bodyAngle;

    private float _turretAngle;

    // 待机观察：仿 RA3，炮塔走走停停地转头张望；视野里出现敌人时优先盯住威胁
    private const float IdleWatchArc = 1.05f;

    /// <summary>ini 没写 IdleTurretRot 时，待机转头速度取炮塔转速的这个比例。</summary>
    public const float IdleWatchTurnScale = 0.45f;

    private float _watchAngle;
    private float _watchHoldLeft;
    private int _watchCycle;
    private bool _hasThreat;
    private float _threatX;
    private float _threatY;

    private float _bodyStepRate;
    private FlightTuning _flight;
    private float BodyStepRate => IsAircraft ? _flight.AngularSpeed(Speed,_bodyStepRate) : _bodyStepRate;

    private float _turretStepRate;

    private float _idleTurretStepRate;

    private bool _hasTurret;
    private readonly bool _usesMotionRules;

    // 地面与海上单位在移动、换目标和待机时也继续装填。飞机仍用独立的飞行攻击流程。
    private bool ContinuousReload => _usesMotionRules && !IsAircraft;

    public const float DeployDuration = 1.2f;

    public const float UndeployDuration = 0.16f;

    /// <summary>
    /// 这一辆的展开耗时（秒）。步兵展开要播完整套动作；
    /// 基地车展开成建筑不做过渡动作，直接置 0，按下 D 就换成建筑的施工动画。
    /// </summary>
    private float _deploySeconds = DeployDuration;

    private const float InfantryShotReleaseTime = 0.24f;

    private bool _shotReleased = true;

    private float _shotReleaseTime;

    private float _baseRange;

    private float _baseDamage;

    private float _baseCooldown;

    // 飞机双武器的各自数值：切换武器时整套换过去，军衔加成统一在应用时乘上
    private float _groundWeaponRange;
    private float _groundWeaponDamage;
    private float _groundWeaponCooldown;
    private ProjectileRule? _groundWeaponProjectile;
    private WarheadRule? _groundWeaponWarhead;

    private float _airWeaponRange;
    private float _airWeaponDamage;
    private float _airWeaponCooldown;
    private ProjectileRule? _airWeaponProjectile;
    private WarheadRule? _airWeaponWarhead;

    /// <summary>军衔带来的伤害倍率：新兵 1、老兵 1.25、精英 1.5。</summary>
    private float _rankDamageBonus = 1f;

    /// <summary>军衔带来的射击间隔倍率：新兵 1、老兵 0.9、精英 0.8。</summary>
    private float _rankCooldownBonus = 1f;

    private float _deployedRange;

    private float _deployedDamage;

    private float _deployedCooldown;

    private bool _canDeploy;

    /// <summary>展开后要变成的建筑类型；null 表示展开只是换形态（如 GI 架枪），不会变成建筑。</summary>
    private string? _deployInto;

    private const float RangeHysteresis = 0.6f;

    private const float TurnAlignTolerance = 0.0015f;

    private bool _withinRange;

    /// <summary>投弹后还要平飞多远的剩余距离（格）：这段里不朝目标转向。</summary>
    private float _bombRunRemaining;

    /// <summary>这一帧直升机是否真的在往前飞（用来决定机头前倾，原地转向时保持水平）。</summary>
    private bool _hoverTranslating;

    /// <summary>直升机前飞时机头下压的比例（相对最大俯仰角）。</summary>
    private float HelicopterMovePitchFactor => _flight.HelicopterMovePitchFactor;

    /// <summary>
    /// 直升机转弯角速度：比固定翼快，对应较小的转弯半径（Speed / 角速度）。
    /// 转向时仍然要向前飞，从而像飞机一样划一个小圆弧切入新航向，而不是原地打转。
    /// </summary>
    private const float HelicopterTurnRate = 240f * MathF.PI / 180f;

    /// <summary>落地后螺旋桨保持的慢速（0~1，对应满速的比例）。</summary>
    public const float HelicopterRotorSlowSpeed = 0.22f;

    /// <summary>满速时旋翼每秒转多少圈；渲染层按 RotorPhase × 旋翼帧数取当前帧。</summary>
    private float HelicopterRotorFullRevolutionsPerSecond => _flight.HelicopterRotorFullRevolutionsPerSecond;

    /// <summary>起飞前在地面把旋翼从静止加速到慢速所用的时间。</summary>
    private float HelicopterTakeoffSpinSeconds => _flight.HelicopterTakeoffSpinSeconds;

    /// <summary>落地后保持慢速、再开始彻底停转的等待时间。</summary>
    private float HelicopterRotorStopDelaySeconds => _flight.HelicopterRotorStopDelaySeconds;

    /// <summary>等待结束后旋翼从慢速降到静止的速率（每秒）。</summary>
    private float HelicopterRotorStopDecay => _flight.HelicopterRotorStopDecay;

    /// <summary>固定翼飞机爬升/下降速度（格/秒）。</summary>
    private float AircraftClimbRate => _flight.AircraftClimbRate;

    /// <summary>直升机升降速度：比固定翼慢得多，起降更平稳。</summary>
    private float HelicopterClimbRate => _flight.HelicopterClimbRate;

    /// <summary>手动原地降落的垂直下降速度，比机场进近更慢。</summary>
    private float HelicopterManualLandingRate => _flight.HelicopterManualLandingRate;

    /// <summary>旋翼当前转速：0 = 静止，1 = 全速。</summary>
    public float RotorSpeed { get; private set; }

    /// <summary>旋翼累计转过的圈数小数部分（0~1），渲染层据此选旋翼帧。</summary>
    public float RotorPhase { get; private set; }

    /// <summary>直升机是否已经手动降落在野地（不是机场机位），此状态不会被自动巡航拉起。</summary>
    public bool IsManualLanded { get; private set; }

    /// <summary>手动降落标记：区分「按 D 原地落地」和「返航机场降落」。</summary>
    private bool _manualLanding;

    /// <summary>落地后旋翼保持慢速的剩余时间。</summary>
    private float _rotorStopDelay;

    /// <summary>起飞前地面旋翼加速的剩余时间；大于 0 时保持在地面。</summary>
    private float _takeoffSpinUpLeft;

    /// <summary>地面加速开始时旋翼的转速。</summary>
    private float _takeoffSpinStartSpeed;

    private IDamageable? _pendingShot;

    private readonly List<(float X, float Y)> _path = new List<(float, float)>();

    private int _pathIndex;

    private float _blockedTime;

    /// <summary>被更高优先级的同伴挡住后，先等待多久再侧移让路。</summary>
    private const float YieldDelay = 0.2f;

    /// <summary>连续被挡多久就请求世界层绕行重算。</summary>
    private const float DetourDelay = 0.6f;

    /// <summary>连续畅通前进多久才算卡顿解除（秒）。走走停停时不再每步清零，超时让路才能生效。</summary>
    private const float FreeRunResetDelay = 0.4f;

    private float _yieldTime;

    private float _freeTime;

    /// <summary>
    /// 最后一个航点被站着的单位顶住时，离目的地多近就直接算到位（格）。
    /// 点到自己人堆里时，那一格永远进不去，不认到位就会围着它一直打转。
    /// </summary>
    private const float ArriveNearGoalRadius = 1.5f;

    /// <summary>步兵按 2×2 小格行动，到位半径也要缩到小格尺度，否则还没走到小格就判到位了。</summary>
    private const float InfantryArriveRadius = 0.3f;

    /// <summary>离目标多近就算到位（格）：步兵小格更细。</summary>
    public float ArriveRadius => UnitCatalog.IsInfantry(Type) ? InfantryArriveRadius : ArriveNearGoalRadius;

    /// <summary>
    /// 连续多久没有实际位移就请求绕行（秒）。体积分离会把刚迈出去的步子又推回来，
    /// 这种原地打转不会被「有没有撞到人」的判定发现，只能看净位移。
    /// </summary>
    private const float NoProgressDetourDelay = 1f;

    /// <summary>上一次采样时的站位，用于判断这一帧到底有没有挪动。</summary>
    private float _progressX;

    private float _progressY;

    private float _noProgressTime;

    /// <summary>
    /// 是否已经站定（没有还没走完的移动指令）。站定的单位在体积分离里不再被路过的单位推走：
    /// 否则先到位的单位会被后续队友一路顶开，队形散了，落单的车还会停在离目标好几格的空地上。
    /// </summary>
    private bool _holdingPosition = true;

    private Unit? _blocker;
    partial void WakeTraffic();

    private bool _sidestepping;

    private float _resumeGoalX;

    private float _resumeGoalY;

    public int Id { get; }

    public string Type { get; }

    /// <summary>原始数据对应的规则类型。只有共用操作入口的单位才与 Type 不同。</summary>
    public string ProfileType { get; }

    public int Owner { get; private set; }

    /// <summary>
    /// 改变归属（心灵控制）：只改阵营标签，站位、血量与武器保持不变，
    /// 由世界层负责清理旧指令与重新计算视野。
    /// </summary>
    public void SetOwner(int owner) => Owner = owner;

#if NEX_BETA
    public float X { get; private set { if (field != value) { SlotChanged(); PositionChanged(); } field = value; } }
#else
    public float X { get; private set; }
#endif

#if NEX_BETA
    // 下令时按需订阅。多个字段连续变化只入队一次，下次读取预约表再重新订阅。
    internal List<Unit>? SlotChanges;
    internal (int X, int Y)? LastReservation;
    private void SlotChanged()
    {
        if (SlotChanges is not { } pending) return;
        SlotChanges = null;
        pending.Add(this);
    }
#endif

#if NEX_BETA
    public float Y { get; private set { if (field != value) { SlotChanged(); PositionChanged(); } field = value; } }
#else
    public float Y { get; private set; }
#endif

    /// <summary>基础速度：rules 里写的数值，实际速度见 <see cref="Speed"/>。</summary>
    private float _baseSpeed;

    /// <summary>
    /// 当前速度。地面 / 水面单位永远等于基础速度；飞行单位还要叠加风力——
    /// 顺风最多 200%、逆风最多 20%，飞行方向与风向垂直时完全不受影响。
    /// </summary>
#if NEX_BETA
    public float Speed => _baseSpeed * RankSpeed * (IsAircraft ? _windSpeedFactor : TerrainProbe?.SpeedHere(this) ?? 1f);
#else
    public float Speed => _baseSpeed;
#endif

#if NEX_BETA
    /// <summary>风对这一个单位的速度倍率，由世界层每帧按机头与风向的夹角写入，1 表示不受风影响。</summary>
    private float _windSpeedFactor = 1f;

    /// <summary>
    /// 世界层注入风力：倍率已经按机头方向与风向的夹角算好。
    /// 只有飞行中的飞机才会被写入，停放、装船的单位始终是 1。
    /// </summary>
    public void SetWindSpeedFactor(float factor)
        => _windSpeedFactor = float.IsFinite(factor) ? Math.Clamp(factor, 0.1f, 4f) : 1f;
#endif

    public float FootprintWidth { get; }

    public float FootprintLength { get; }

    public float BodyAngle => _bodyAngle;

    public float TurretAngle => _turretAngle;

    /// <summary>
    /// 世界层提供的体积阻挡查询：候选位置被别的单位挡住时返回 true，并用 blocker 给出挡路者。
    /// 查不到具体单位（例如占格表还没刷新）时 blocker 为 null，此时按「不会主动让开的障碍」处理。
    /// </summary>
    public delegate bool UnitBlockageProbe(float x, float y, out Unit? blocker);

    public UnitBlockageProbe? BlockedByUnit { get; set; }

    /// <summary>移动指令的先后序号：先下令的一方优先通行，后到的单位负责让路。</summary>
    public int MovePriority { get; private set; }

    /// <summary>最近一次迈步时挡在前面的单位；没被挡住时为 null。</summary>
    public Unit? Blocker => _blocker;

    /// <summary>连续被挡住的时长（秒），世界层据此判断「等别人让路」是否已经等太久。</summary>
    public float BlockedDuration => _blockedTime;

    /// <summary>请求世界层帮自己侧移一格让开通道。</summary>
    public bool NeedsSidestep { get; private set { if (value) WakeTraffic(); field = value; } }

    /// <summary>请求世界层绕开挡路的单位重新寻路。</summary>
    public bool NeedsDetour { get; private set { if (value) WakeTraffic(); field = value; } }

    /// <summary>侧移结束时置位：世界层据此从新位置重新寻路回到原目的地。</summary>
    public bool NeedsResume { get; private set { if (value) WakeTraffic(); field = value; } }

    public void SetMovePriority(int priority) => MovePriority = priority;

    /// <summary>是否已经站定：站定的单位不会被路过单位随随便便推离原位。</summary>
    public bool IsHoldingPosition => _holdingPosition;
#if NEX_BETA
    internal bool NeedsInfantrySlot { get; set; }
#endif

    /// <summary>
    /// 请求世界层绕开挡路单位重新寻路。给「一直在小幅挪动、却始终到不了目标」的打转情况用，
    /// 这类问题不会触发普通的阻挡请求，只能由净位移检测发现。
    /// </summary>
    public void RequestDetour() => NeedsDetour = true;

    public void ClearSidestepRequest() => NeedsSidestep = false;

    public void ClearDetourRequest() => NeedsDetour = false;

    public void ClearResumeRequest() => NeedsResume = false;

#if NEX_BETA
    public UnitState State { get; private set { if (field != value) { SlotChanged(); WakeTraffic(); } field = value; } } = UnitState.Idle;
#else
    public UnitState State { get; private set; } = UnitState.Idle;
#endif

    public float TargetX { get; private set; }

    public float TargetY { get; private set; }

#if NEX_BETA
    public float GoalX { get; private set { if (field != value) SlotChanged(); field = value; } }
#else
    public float GoalX { get; private set; }
#endif

#if NEX_BETA
    public float GoalY { get; private set { if (field != value) SlotChanged(); field = value; } }
#else
    public float GoalY { get; private set; }
#endif

    public bool HasPath => _path.Count > 0;

    /// <summary>整条移动路径的路点（地格坐标），下标 0 是出发后第一个要走的格子。</summary>
    public IReadOnlyList<(float X, float Y)> Waypoints => _path;

    /// <summary>当前正在前往的路点下标，之前的都已走过。</summary>
    public int WaypointIndex => _pathIndex;

    public int Facing => FacingOf(_bodyAngle);

    public bool HasTurret => _hasTurret;

    public int TurretFacing => FacingOf(_turretAngle, TurretFacings);

    public float AnimTime { get; private set; }

    public int IdleVariant { get; private set; }

    public float IdleAnimTime { get; private set; }

    public int IdleFrameCount => IdleVariant switch
    {
        1 => 15,
        2 => 15,
        _ => 0,
    };

    public int DeathVariant { get; private set; }

    public float DeadTime { get; private set; }

    /// <summary>是否为地面载具（非步兵）。载具阵亡后留下烧黑的残骸，而不是步兵尸体。</summary>
    public bool IsVehicle { get; }

    // 地面通过宽度按短边量化。宽度达到 1.5 格时，格心两侧需要空地。
    internal int PathClearance => IsVehicle ? (int)MathF.Floor((MathF.Min(FootprintWidth, FootprintLength) + 0.5f) / 2f) : 0;
    internal float CollisionWidth { get; }
    internal float CollisionLength { get; }
    internal float BodyRadius { get; }
    internal const float FootprintTolerance = .0001f;
    internal float CellCenterMargin { get; }

    /// <summary>阵亡时炮塔是否被炸飞；没有炮塔的载具恒为 false。</summary>
    public bool TurretDetached { get; private set; }

    /// <summary>炸飞的炮塔落点（地图格坐标）。</summary>
    public float TurretLandX { get; private set; }

    public float TurretLandY { get; private set; }

    /// <summary>炮塔脱手时的朝向（弧度），渲染层据此把飞行中的炮塔转过去。</summary>
    public float TurretLaunchAngle { get; private set; }

    /// <summary>炮塔落地后的朝向（弧度）。</summary>
    public float TurretLandAngle { get; private set; }

    public bool CanDeploy => _canDeploy;

    /// <summary>展开后变成的建筑类型；非 null 表示这是一辆基地车（原版 DeploysInto）。</summary>
    public string? DeployInto => _deployInto;

    /// <summary>重型单位可以压平树木/碎石：寻路时把这类格子当可走，走到上面就把障碍清掉。</summary>
    public bool CanCrushDecorations { get; private set; }

    public void ConfigureDecorationCrushing(bool canCrush) => CanCrushDecorations = canCrush;

    /// <summary>这门炮的抛射体（轨迹与表现）与弹头（命中修正），由世界层按 rules 解析后传入。</summary>
    public ProjectileRule? Projectile { get; private set; }

    public WarheadRule? Warhead { get; private set; }

    public void ConfigureWeapon(ProjectileRule? projectile, WarheadRule? warhead)
    {
        Projectile = projectile;
        Warhead = warhead;
    }

    /// <summary>
    /// 配置飞机的两套武器：对地（炸弹）与对空（导弹）各自的伤害、射程、间隔和弹道。
    /// 只保存数值，真正套用到 AttackDamage 等字段的是当前选中武器对应的那一套。
    /// </summary>
    public void ConfigureAircraftWeapons(
        float groundDamage, float groundRange, float groundCooldown,
        ProjectileRule? groundProjectile, WarheadRule? groundWarhead,
        float airDamage, float airRange, float airCooldown,
        ProjectileRule? airProjectile, WarheadRule? airWarhead)
    {
        _groundWeaponDamage = groundDamage;
        _groundWeaponRange = groundRange;
        _groundWeaponCooldown = groundCooldown;
        _groundWeaponProjectile = groundProjectile;
        _groundWeaponWarhead = groundWarhead;

        _airWeaponDamage = airDamage;
        _airWeaponRange = airRange;
        _airWeaponCooldown = airCooldown;
        _airWeaponProjectile = airProjectile;
        _airWeaponWarhead = airWarhead;

        ApplyAircraftWeapon();
    }

    /// <summary>把当前选中武器的数值套到通用开火字段上；军衔加成每次重算都乘一遍。</summary>
    private void ApplyAircraftWeapon()
    {
        var air = WeaponKind == AircraftWeaponKind.Air;
#if NEX_BETA
        if (!air && !IsStrikeCraft && Ability is { Siege: true } && ApplyAbilityWeapon()) return;
        if (ApplyRankedFlightWeapon(air)) return;
#endif
        AttackRange = air ? _airWeaponRange : _groundWeaponRange;
        AttackDamage = (air ? _airWeaponDamage : _groundWeaponDamage) * _rankDamageBonus;
        AttackCooldown = MathF.Max(0.05f, (air ? _airWeaponCooldown : _groundWeaponCooldown) * _rankCooldownBonus);
        Projectile = air ? _airWeaponProjectile : _groundWeaponProjectile;
        Warhead = air ? _airWeaponWarhead : _groundWeaponWarhead;
        _attackTimer = MathF.Min(_attackTimer, AttackCooldown);
    }

    /// <summary>护甲档位 1~7；0 表示还没配，弹头倍率一律按 1 处理。</summary>
    public int ArmorTier { get; private set; }

    public void ConfigureArmor(int tier) => ArmorTier = Math.Clamp(tier, 0, UnitRules.ArmorCount);

    /// <summary>悬浮单位（机器人坦克）：渲染时整体抬离地面，并且可以越过水面。</summary>
    public bool IsHovering { get; private set; }

    public void ConfigureHover(bool hover) => IsHovering = hover;

    /// <summary>只把步兵当作攻击目标（警犬、狙击手）：锁定与自动索敌都跳过载具和建筑。</summary>
    public bool TargetsInfantryOnly { get; private set; }

    public void ConfigureTargetsInfantryOnly(bool value) => TargetsInfantryOnly = value;

    /// <summary>能对建筑安放 C4（海豹、谭雅、心灵突击队）：贴到楼边直接炸毁。</summary>
    public bool HasC4 { get; private set; }

    public void ConfigureC4(bool c4) => HasC4 = c4;

    /// <summary>超时空传送（超时空军团兵 / 突击队）：移动指令改为直接传送到目标小格。</summary>
    public bool IsTeleporter { get; private set; }

    public void ConfigureTeleporter(bool value) => IsTeleporter = value;

    /// <summary>间谍：贴到敌方建筑后窃取资金，而不是开火。</summary>
    public bool IsInfiltrator { get; private set; }

    public void ConfigureInfiltrator(bool value) => IsInfiltrator = value;

    /// <summary>心灵控制（心灵突击队）：把命中的敌方单位转为己方。</summary>
    public bool IsMindController { get; private set; }

    public void ConfigureMindControl(bool value) => IsMindController = value;

    /// <summary>
    /// 一边转弯一边前进（悬浮机器人）：关闭时车体必须转到朝向才开始挪动，
    /// 打开后转向和移动同时进行，走起来是弧线而不是原地转身再直走。
    /// </summary>
    public bool TurnsWhileMoving { get; private set; }

    public void ConfigureTurnWhileMoving(bool turnWhileMoving) => TurnsWhileMoving = turnWhileMoving;

    /// <summary>固定翼飞机（原版 AirportBound=yes）：直线飞行、无视地面阻挡，弹药打光后返航空指装填。</summary>
    public bool IsAircraft { get; private set; }

    /// <summary>直升机（原版 JumpJet=yes）：悬停移动，用很小的转弯半径划圆弧切入航向。</summary>
    public bool IsHelicopter { get; private set; }

    /// <summary>把已经配置成飞机的单位切换成直升机悬停逻辑。</summary>
    public void ConfigureHelicopter(bool helicopter)
    {
        IsHelicopter = helicopter && IsAircraft;
        if (IsHelicopter && !_usesMotionRules)
            _bodyStepRate = HelicopterTurnRate;
    }

    /// <summary>当前离地高度（格）：只影响绘制与是否腾出地面格子，逻辑位置仍钉在地格上。</summary>
    public float Altitude { get; private set; }

    /// <summary>是否已经离地：腾空后不再占用地面格，也不参与地面推挤与碾压。</summary>
#if NEX_BETA
    public bool IsAirborne => IsAirTarget && Altitude > 0.5f;
#else
    public bool IsAirborne => IsAircraft && Altitude > 0.5f;
#endif

    /// <summary>对地弹药：每投一枚炸弹扣一点。</summary>
    public int GroundAmmo { get; private set; }

    /// <summary>对地弹药上限。</summary>
    public int GroundAmmoMax { get; private set; }

    /// <summary>对空弹药：每打一枚导弹扣一点。</summary>
    public int AirAmmo { get; private set; }

    /// <summary>对空弹药上限。</summary>
    public int AirAmmoMax { get; private set; }

    /// <summary>当前挂载的武器；对空只打飞机，对地只打地面目标。</summary>
    public AircraftWeaponKind WeaponKind { get; private set; }

    /// <summary>两类弹药总数（兼容旧接口：返航、面板统计只看总和）。</summary>
    public int Ammo => GroundAmmo + AirAmmo;

    /// <summary>两类弹药上限之和。</summary>
    public int MaxAmmo => GroundAmmoMax + AirAmmoMax;

    /// <summary>战场、选择区和乘员详情共用的显示条件。有限弹药即使打空仍保留读数。</summary>
    public bool HasAmmoReadout => MaxAmmo > 0
#if NEX_BETA
        && (!InfiniteAmmo || UnitRules.Get(Type)?.ShowInfiniteAmmo != false)
#endif
        ;

    /// <summary>当前武器还剩几发。</summary>
    public int SelectedAmmo => WeaponKind == AircraftWeaponKind.Air ? AirAmmo : GroundAmmo;

    /// <summary>当前武器的弹药上限。</summary>
    public int SelectedAmmoMax => WeaponKind == AircraftWeaponKind.Air ? AirAmmoMax : GroundAmmoMax;

    /// <summary>当前武器是否已经打空（另一类可能还有弹）。</summary>
    public bool SelectedWeaponEmpty => IsAircraft && SelectedAmmo <= 0;

    /// <summary>出厂时所在的空军指挥部编号，返航补给回到这里。</summary>
    public int? HomeAirfieldId { get; private set; }

    /// <summary>
    /// 母舰编号：以航母为基地的飞机返航时落到它的甲板上。
    /// 与 HomeAirfieldId 互斥——飞机只有一个母港，设在船上就不再属于机场。
    /// </summary>
    public int? HomeCarrierId { get; private set; }

    /// <summary>占用的停机位编号（0~3）；-1 表示不在机位上（已起飞或在外面）。</summary>
    public int ParkedPadIndex { get; private set; } = -1;

    /// <summary>
    /// 是否有弹仓需要补给：任意一类打光就算（回港后只补打空的那一类）。
    /// 注意这只表示“缺弹”，不代表要立刻返航——见 <see cref="AllAmmoSpent"/>。
    /// </summary>
    public bool NeedsRearm => IsAircraft
        && ((GroundAmmoMax > 0 && GroundAmmo <= 0) || (AirAmmoMax > 0 && AirAmmo <= 0));

    /// <summary>
    /// 两类弹药是否全部打光：只有到这一步才自动返航。
    /// 只打空一类（例如炸弹投完但导弹还在）时留在原地盘旋，继续听后续指令。
    /// </summary>
    public bool AllAmmoSpent => IsAircraft
        && (GroundAmmoMax > 0 || AirAmmoMax > 0)
        && GroundAmmo <= 0 && AirAmmo <= 0;

    private float _flightAltitude = 3f;

    private float _altitudeTarget;

    /// <summary>停靠在机场时所有飞机统一的机头朝向（弧度，0 = 朝东）。</summary>
    public const float ParkedFacing = 0f;

    /// <summary>
    /// 当前压坡度（弧度，正数表示向左侧（逆时针）圆心倾斜）。
    /// 由逐帧的转向角速度平滑得出，渲染层据此把机身朝转弯内侧歪过去。
    /// </summary>
    public float BankAngle { get; private set; }

    /// <summary>最大压坡度：太陡会像翻倒，30° 左右既明显又不失稳。渲染层按这个上限把坡度分档。</summary>
    public const float MaxBankAngle = 0.52f;

    /// <summary>
    /// 当前俯仰角（弧度，正数抬起机头、负数压低头）。
    /// 起飞爬升时抬头、降落进近时略微下压，盘旋时回正。
    /// </summary>
    public float PitchAngle { get; private set; }

    // ---- 坠机 ----

    /// <summary>坠毁过程是否还在空中进行：此时已经判定死亡，但还没摔到地上。</summary>
    public bool IsCrashing { get; private set; }

    /// <summary>这一架飞机抽中的坠毁方式（按编号稳定抽取，同一架飞机每次重放都一致）。</summary>
    public CrashKind CrashMode { get; private set; }

    /// <summary>坠机滚转角（弧度），正负表示相反方向。</summary>
    public float CrashRoll { get; private set; }

    /// <summary>坠毁进度 0~1：按已经掉下去的高度计算，1 就是坠地瞬间。</summary>
    public float CrashProgress => IsCrashing && _crashStartAltitude > 0.01f
        ? Math.Clamp(1f - Altitude / _crashStartAltitude, 0f, 1f)
        : 1f;

    /// <summary>已经撕裂的翼面数量（0~2）：世界层据此在撕裂瞬间抛出翼片碎片。</summary>
    public int CrashTornWings => _crashTornWings;

    /// <summary>接触瞬间的速度（格/秒），Beta 同时计入水平和法向速度。</summary>
    public float CrashImpactSpeed { get; private set; }

    /// <summary>取走待生成的机翼撕裂事件数：每撕掉一块翼面记一次。</summary>
    public int ConsumeCrashWingTears()
    {
        var tears = _crashWingTearPending;
        _crashWingTearPending = 0;
        return tears;
    }

    private float _crashTime;

    private float _crashStartAltitude;

    private float _crashVelocityX;

    private float _crashVelocityY;

    private float _crashLaunchSpeed;

    private float _crashSink;

    private float _crashLift;

    private float _crashWingLoss;

    private int _crashTornWings;

    private int _crashWingTearPending;

    private float _crashRollRate;

    private float _crashSpinRate;

    private float _crashSpin;

    private float _crashBankImpulse;

    private bool _crashImpactPending;

    /// <summary>默认固定翼的编号映射。直升机、演示和机型自定义规则由 StartFailure 处理。</summary>
    public static CrashKind CrashKindFor(int id) =>
#if NEX_BETA
        FlightCrashSystem.Select(Hash(id,41),FlightCrashSystem.Codes);
#else
        (CrashKind)(Hash(id, 41) % 3);
#endif

    /// <summary>坠地那一帧由世界层取走：在摔落点补一团爆炸，之后才按残骸寿命计时。</summary>
    public bool ConsumeCrashImpact()
    {
        if (!_crashImpactPending)
            return false;

        _crashImpactPending = false;
        return true;
    }

    /// <summary>这门武器能打到的最高目标高度（格）：飞机飞得比它高就打不到；不限高度时为正无穷。</summary>
    public float MaxAttackAltitude { get; private set; } = float.PositiveInfinity;

    /// <summary>设置对空射高上限；null 表示不限。</summary>
    public void ConfigureAttackAltitude(float? maxAltitude)
        => MaxAttackAltitude = maxAltitude is { } value && value > 0f ? value : float.PositiveInfinity;

    /// <summary>敌机是否在本单位的射高范围内。</summary>
    public bool CanReachAircraft(Unit target)
    {
#if NEX_BETA
        // 带对空副武器的地面/水面单位（防空履带车、海蝎、天启）按副武器的射高判定：
        // 高炮打不到飞得更高的目标，副武器没写 MaxAltitude 时视为不限高度
        if (HasAntiAirWeapon)
            return !target.IsAirTarget || target.Altitude <= _antiAirMaxAltitude;
#endif
#if NEX_BETA
        return !target.IsAirTarget || target.Altitude <= MaxAttackAltitude;
#else
        return !target.IsAircraft || target.Altitude <= MaxAttackAltitude;
#endif
    }

#if NEX_BETA
    /// <summary>
    /// 对空副武器（原版 Secondary= 的对空炮）：地面与水面单位对飞机时整套切到这一门，
    /// 用它的伤害、射程、射速与弹道结算，而不是拿主炮硬打。射程通常比主炮远得多。
    /// </summary>
    private float _antiAirRange;

    private float _antiAirDamage;

    private float _antiAirCooldown;

    private float _antiAirMaxAltitude = float.PositiveInfinity;

    private ProjectileRule? _antiAirProjectile;

    private WarheadRule? _antiAirWarhead;

    /// <summary>这个单位有没有配对空副武器。</summary>
    public bool HasAntiAirWeapon { get; private set; }

    public void ConfigureAntiAirWeapon(float range, float damage, float cooldown,
        ProjectileRule? projectile, WarheadRule? warhead, float? maxAltitude)
    {
        if (range <= 0f || damage <= 0f)
            return;

        HasAntiAirWeapon = true;
        _antiAirRange = range;
        _antiAirDamage = damage;
        _antiAirCooldown = MathF.Max(0.05f, cooldown);
        _antiAirProjectile = projectile;
        _antiAirWarhead = warhead;
        _antiAirMaxAltitude = maxAltitude is { } altitude && altitude > 0f
            ? altitude
            : float.PositiveInfinity;
    }

    /// <summary>这个目标要不要走对空副武器：只有真正的飞行目标才切换。</summary>
    public bool UsesAntiAirWeapon(IDamageable? target)
        => HasAntiAirWeapon && target is Unit { IsAirTarget: true };

    /// <summary>对某个目标的有效射程：打飞机时用对空副武器的射程。</summary>
    public float RangeAgainst(IDamageable? target)
        => HeadingForService(target) ? ServiceRange : Designator(target) is {} laser ? WeaponRules.Get(laser)?.Range??AttackRange
            : target is Structure tower && IsCharging(tower) ? WeaponRules.Get(AssaultWeapon(BattleRules.Active!))?.Range??0
            : target is Unit victim && Demolishes(victim)
            ? WeaponRules.Get(AbilityRules.General.Text("Sapper"))?.Range ?? AttackRange
            : Ability?.Craft!=null ? Ability.Number("StrikeRange")
            : UsesAntiAirWeapon(target) ? _antiAirRange
            : AttackRange + (target is Unit {IsAirTarget:true} ? Ability?.AirBonus ?? 0 : 0);

    /// <summary>对某个目标的有效单发伤害：军衔加成统一在这里乘上。</summary>
    public float DamageAgainst(IDamageable? target)
        => UsesAntiAirWeapon(target) ? _antiAirDamage * _rankDamageBonus : AttackDamage;

    /// <summary>对某个目标的有效射击间隔。</summary>
    public float CooldownAgainst(IDamageable? target)
        => UsesAntiAirWeapon(target)
            ? MathF.Max(0.05f, _antiAirCooldown * _rankCooldownBonus)
            : AttackCooldown;

    /// <summary>对某个目标的有效抛射体。</summary>
    public ProjectileRule? ProjectileAgainst(IDamageable? target)
        => UsesAntiAirWeapon(target) ? _antiAirProjectile : Projectile;

    /// <summary>对某个目标的有效弹头。</summary>
    public WarheadRule? WarheadAgainst(IDamageable? target)
        => UsesAntiAirWeapon(target) ? _antiAirWarhead : Warhead;
#endif

    /// <summary>潜艇类别（Underwater=yes），上浮时仍属于潜艇。锁定判定看 IsSubmerged。</summary>
    public bool IsSubmarine { get; private set; }

    public void ConfigureSubmarine(bool submarine)
    {
        IsSubmarine = submarine;
#if NEX_BETA
        DiveRequested = submarine;
        DiveProgress = submarine ? 1f : 0f;
#endif
    }

#if NEX_BETA
    // 单独推进潜深，保留原来的航线、速度和攻击命令。中途反向从当前深度接着走。
    public bool DiveRequested { get; private set; }
    public float DiveProgress { get; private set; }
    public float DiveDepth => DiveProgress * DiveProgress * (3f - 2f * DiveProgress);
    // 围壳没入水面后才需要反潜武器。
    public bool IsSubmerged => IsSubmarine && DiveDepth >= .5f;

    public bool ToggleDive()
    {
        if (!IsSubmarine || IsDead || IsLoaded) return false;
        DiveRequested = !DiveRequested;
        return true;
    }
#else
    public bool IsSubmerged => IsSubmarine;
#endif

    /// <summary>这门武器能不能打潜艇（武器段的 AntiSub=yes）。</summary>
    public bool CanHitSubmarines { get; private set; }

    /// <summary>只打潜艇：驱逐舰背上的鱼鹰只负责反潜，不去咬水面舰艇。</summary>
    public bool AntiSubOnly { get; private set; }

    public void ConfigureAntiSub(bool canHitSubmarines, bool antiSubOnly)
    {
        CanHitSubmarines = canHitSubmarines;
        AntiSubOnly = antiSubOnly;
    }

    /// <summary>
    /// 母舰自带的子机（驱逐舰的鱼鹰）：由母舰自动起降，玩家不能选中、也不能单独指挥。
    /// 它只认一个母舰，母舰沉了就跟着坠毁，不会被改派到别的机场/航母。
    /// </summary>
    public bool IsSpawned { get; private set; }

    public void ConfigureSpawned(bool spawned) => IsSpawned = spawned;

    /// <summary>玩家能不能选中这个单位：子机不可选中，避免被玩家拐走。</summary>
    public bool Selectable => !IsSpawned && !IsDead
#if NEX_BETA
        && !IsWildlife && Ability is not { Selectable: false }
#endif
        ;

    /// <summary>开火前必须船头对准目标：没有可转炮塔、炮口朝前的单位（驱逐舰主炮）用。</summary>
    public bool MustFaceTarget { get; private set; }

    public void ConfigureMustFaceTarget(bool mustFaceTarget) => MustFaceTarget = mustFaceTarget;

    /// <summary>船头对准目标的允许角度（约 7°）：在这个锥角内才算“头朝攻击方向”。</summary>
    private const float FaceTargetTolerance = 0.12f;

#if NEX_BETA
    public bool IsWildlife { get; internal set; }
    public bool Crushable => Ability?.Crushable ?? true;
    internal int NeutralIndex { get; set; } = -1;
#endif
    /// <summary>
    /// 能不能把 other 作为攻击目标：潜航潜艇只有反潜武器锁得到；
    /// 反潜机也只对潜艇出手，不会去抢水面目标。
    /// </summary>
    public bool CanTargetUnit(Unit other)
    {
#if NEX_BETA
        if (IsWildlife || other.IsWildlife) return false;
        if (other.AttachedBomb)
        {
            if (CanDisarm) return !other.IsDead && !other.IsLoaded;
            if (CanPlantBomb) return false;
        }
        if (other.Infested && ParasiteAttack) return false;
        if (!Allows(other)) return false;
#endif
        // 警犬/狙击手只认步兵：载具、舰船、飞机一律不锁
        if (TargetsInfantryOnly && !UnitCatalog.IsInfantry(other.Type))
            return false;

#if NEX_BETA
        if (AirTargetsOnly && !other.IsAirTarget)
#else
        if (AirTargetsOnly && !other.IsAircraft)
#endif
            return false;

        if (other.IsSubmerged && !CanHitSubmarines)
            return false;

        if (AntiSubOnly && !other.IsSubmarine)
            return false;

        return true;
    }

    /// <summary>炮塔开火动画总帧数（0 表示该单位没有炮塔动画）。由美术规则在生成时配置。</summary>
    public int TurretAnimationFrames { get; private set; }

    /// <summary>正在播放的炮塔动画帧；-1 表示没在播放（使用静态炮塔）。</summary>
    public int TurretAnimationFrame { get; private set; } = -1;

    /// <summary>炮塔动画还没播完时不允许准备下一次攻击。</summary>
    public bool IsPlayingTurretAnimation => TurretAnimationFrame >= 0;

    /// <summary>每帧炮塔动画时长（秒）：比常规动作稍慢，蓄能变形看得清。</summary>
    private const float TurretAnimFrameSeconds = 0.16f;

    private float _turretAnimTimer;

    /// <summary>配置炮塔动画帧数；0 表示这个单位没有炮塔动画。</summary>
    public void ConfigureTurretAnimation(int frames)
    {
        TurretAnimationFrames = Math.Max(0, frames);
        TurretAnimationFrame = -1;
        _turretAnimTimer = 0f;
    }

    /// <summary>开火后从头播放一轮炮塔动画，播完自动回到静态炮塔。</summary>
    public void BeginTurretAnimation()
    {
        if (TurretAnimationFrames <= 0)
            return;

        TurretAnimationFrame = 0;
        _turretAnimTimer = 0f;
    }

    /// <summary>
    /// 幻影坦克的树形伪装状态机：只有停在原地待机时才可能伪装；
    /// 移动、转向或刚开过炮都保持显形，伪装与显形按固定周期交替。
    /// </summary>
    private void UpdateDisguise(float dt)
    {
        if (!CanDisguiseAsTree || IsDead)
        {
            IsDisguised = false;
            DisguiseBlend = 0f;
            _disguiseTimer = 0f;
            return;
        }

        // 非待机状态（移动、攻击、展开）和开火后的余波期都算暴露：立刻显形并重新计时
        var exposed = State != UnitState.Idle || TimeSinceShot < DisguisePostFireSeconds;
        if (exposed)
        {
            _disguiseTimer = 0f;
            IsDisguised = false;
        }
        else
        {
            _disguiseTimer += dt;
            IsDisguised = _disguiseTimer % DisguiseCycleSeconds >= DisguiseRevealSeconds;
        }

        // 形态切换不是瞬间换模型，而是按固定时长淡入淡出：
        // 0 = 完全坦克，1 = 完全树，渲染端据此把树叠在车体上并逐帧提高不透明度
        var target = IsDisguised ? 1f : 0f;
        var step = dt / DisguiseBlendSeconds;
        DisguiseBlend = target > DisguiseBlend
            ? MathF.Min(target, DisguiseBlend + step)
            : MathF.Max(target, DisguiseBlend - step);
    }

    /// <summary>
    /// 碾压后仰的时间推进：计时归零后回到静止；计时期间按半正弦曲线先抬后落，
    /// 车体压过目标的一瞬间向上抬一下，看起来像被顶了一下车头。
    /// </summary>
    private void UpdateCrushImpact(float dt)
    {
        if (_crushImpactTimer <= 0f)
        {
            CrushLift = 0f;
            return;
        }

        _crushImpactTimer = MathF.Max(0f, _crushImpactTimer - dt);
        var progress = 1f - _crushImpactTimer / CrushImpactSeconds;
        CrushLift = MathF.Sin(progress * MathF.PI);
    }

    /// <summary>逐帧推进炮塔动画：总时长 = 帧数 × 每帧时长，播完回到静态炮塔。</summary>
    private void UpdateTurretAnimation(float dt)
    {
        if (TurretAnimationFrame < 0)
            return;

        _turretAnimTimer += dt;
        while (_turretAnimTimer >= TurretAnimFrameSeconds)
        {
            _turretAnimTimer -= TurretAnimFrameSeconds;
            TurretAnimationFrame++;
            if (TurretAnimationFrame >= TurretAnimationFrames)
            {
                TurretAnimationFrame = -1;
                _turretAnimTimer = 0f;
                return;
            }
        }
    }

    /// <summary>最大俯仰角：约 20°，爬升抬头/降落压头的姿态非常明显。</summary>
    public const float MaxPitchAngle = 0.35f;

    /// <summary>俯仰跟随目标姿态的速度（1/秒）。</summary>
    private float PitchResponse => _flight.PitchResponse;

    /// <summary>角速度换算成坡度角的增益：巡航/盘旋的转向角速度远大于真实飞机，需要压小。</summary>
    private float BankGain => _flight.BankGain;

    /// <summary>盘旋时坡度增益放大倍数：同样角速度下把机身压得更斜。</summary>
    private float OrbitBankBoost => _flight.OrbitBankBoost;

    /// <summary>坡度回正/跟随的速度（1/秒）。</summary>
    private float BankResponse => _flight.BankResponse;

    /// <summary>落地后调整机头到统一朝向的转速（度/秒）。</summary>
    private float ParkingTurnRate => _flight.ParkingTurnRate;

    /// <summary>配置成飞机：飞行高度与两类载弹量来自 rules；飞机只能沿机头方向飞，靠转向划出转弯半径。</summary>
    public void ConfigureAircraft(float flightAltitude, int groundAmmo, int airAmmo)
    {
        IsAircraft = true;
        _flightAltitude = MathF.Max(0.5f, flightAltitude);
        GroundAmmoMax = Math.Max(0, groundAmmo);
        GroundAmmo = GroundAmmoMax;
        AirAmmoMax = Math.Max(0, airAmmo);
        AirAmmo = AirAmmoMax;
        WeaponKind = GroundAmmoMax > 0 ? AircraftWeaponKind.Ground : AircraftWeaponKind.Air;
        Altitude = 0f;
        _altitudeTarget = 0f;
        TurnsWhileMoving = false;
        _bodyAngle = ParkedFacing;
    }

    /// <summary>选中对地 / 对空武器；对应弹药上限为 0（没有这类武器）时拒绝。</summary>
    public bool SelectWeapon(AircraftWeaponKind kind)
    {
        if (!IsAircraft)
            return false;

        var max = kind == AircraftWeaponKind.Air ? AirAmmoMax : GroundAmmoMax;
        if (max <= 0)
            return false;

        if (WeaponKind == kind)
            return true;

        WeaponKind = kind;
        ApplyAircraftWeapon();
        return true;
    }

    /// <summary>顺序切换武器（对地 ↔ 对空）；另一类没有弹仓时原地不动。</summary>
    public void CycleWeapon()
    {
        if (!IsAircraft)
            return;

        var next = WeaponKind == AircraftWeaponKind.Air
            ? AircraftWeaponKind.Ground
            : AircraftWeaponKind.Air;
        SelectWeapon(next);
    }

    /// <summary>当前武器打空时自动换到另一类；另一类也空了就保持原样，由世界层召回装填。</summary>
    public void AutoSwitchWeapon()
    {
        if (!IsAircraft || SelectedAmmo > 0)
            return;

        var other = WeaponKind == AircraftWeaponKind.Air ? AircraftWeaponKind.Ground : AircraftWeaponKind.Air;
        SelectWeapon(other);
    }

    /// <summary>扣掉一发当前武器的弹药（不会减成负数）。</summary>
    private void ConsumeSelectedAmmo()
    {
#if NEX_BETA
        // 无限弹药（基洛夫飞艇）：弹仓只用来显示，不随开火减少
        if (InfiniteAmmo)
            return;
#endif
        if (WeaponKind == AircraftWeaponKind.Air)
            AirAmmo = Math.Max(0, AirAmmo - 1);
        else
            GroundAmmo = Math.Max(0, GroundAmmo - 1);
    }

    /// <summary>一种武器能否攻击这个目标：对空武器只打飞机，对地武器不打飞机。</summary>
    public bool CanEngage(AircraftWeaponKind kind, IDamageable? target)
    {
#if NEX_BETA
        var targetIsAircraft = target is Unit {IsAirTarget:true};
#else
        var targetIsAircraft = target is Unit { IsAircraft: true };
#endif
        return kind == AircraftWeaponKind.Air ? targetIsAircraft : !targetIsAircraft;
    }

    /// <summary>起飞：高度目标设为巡航高度，之后逐帧爬升。</summary>
    /// <summary>起飞：开始爬升到巡航高度，把停靠的机位让出来，并中止还在进行的降落进近。</summary>
    public void TakeOff()
    {
#if NEX_BETA
        if (IsLandedArtillery) LeaveArtilleryStance();
#endif
        _altitudeTarget = _flightAltitude;
        ParkedPadIndex = -1;
        IsLanding = false;
        IsManualLanded = false;
        _manualLanding = false;
        _takeoffSpinUpLeft = 0f;
    }

    /// <summary>
    /// 直升机按 D 的落地/起飞开关：空中时原地缓慢降落；落地后启动地面旋翼加速再起飞。
    /// 正在降落或正在地面加速时重复按键会被忽略。
    /// </summary>
    public bool ToggleHelicopterLanding()
    {
        if (!IsHelicopter || IsDead || IsLoaded)
            return false;

        if (IsLanding || _takeoffSpinUpLeft > 0f)
            return false;

        if (IsAirborne)
        {
#if NEX_BETA
            if (FlightTerrain != null && !FlightTerrain.CanLand(X, Y)) return false;
#endif
            BeginManualLanding();
            return true;
        }

        BeginManualTakeoff();
        return true;
    }

    /// <summary>原地缓慢垂直降落：水平位置不变，只把高度降到 0。</summary>
    private void BeginManualLanding()
    {
        Stop();

        _manualLanding = true;
        IsManualLanded = false;
        _landingX = X;
        _landingY = Y;
        _landingStartDistance = 0.5f;
        _landingStartAltitude = Altitude;
        ParkedPadIndex = -1;
        IsLanding = true;
        _altitudeTarget = 0f;
        _rotorStopDelay = 0f;
    }

#if NEX_BETA
    private void LeaveArtilleryStance()
    {
        Stop();
        IsManualLanded = false;
        ApplyAircraftWeapon();
    }
#endif

    /// <summary>地面起飞：先在地面用一秒把旋翼从当前转速加速到慢速，再开始爬升。</summary>
    private void BeginManualTakeoff()
    {
#if NEX_BETA
        if (IsLandedArtillery) LeaveArtilleryStance();
#endif
        IsManualLanded = false;
        _manualLanding = false;
        _takeoffSpinStartSpeed = RotorSpeed;
        _takeoffSpinUpLeft = HelicopterTakeoffSpinSeconds;
    }

    /// <summary>
    /// 直升机旋翼转速：空中随高度在慢速↔全速之间变化；落地后保持慢速一秒，
    /// 再慢慢停转；地面起飞时先加速到慢速，之后交给高度控制。
    /// </summary>
    private void UpdateRotor(float dt)
    {
        if (!IsHelicopter || (IsDead && !IsCrashing) || IsLoaded)
            return;

        if (IsCrashing)
        {
            // 坠机时旋翼已经带不动升力：转速慢慢掉下去，画面里仍在惯性打转
            RotorSpeed = MoveTowards(RotorSpeed, 0f, HelicopterRotorStopDecay * 2f * dt);
        }
        else if (_takeoffSpinUpLeft > 0f)
        {
            _takeoffSpinUpLeft = MathF.Max(0f, _takeoffSpinUpLeft - dt);
            var t = 1f - _takeoffSpinUpLeft / HelicopterTakeoffSpinSeconds;
            RotorSpeed = _takeoffSpinStartSpeed
                + (_flight.HelicopterRotorSlowSpeed - _takeoffSpinStartSpeed) * t;

            if (_takeoffSpinUpLeft <= 0f)
            {
                RotorSpeed = _flight.HelicopterRotorSlowSpeed;
                TakeOff();
            }
        }
        else if (IsLanding || IsAirborne)
        {
            var ratio = Math.Clamp(Altitude / _flightAltitude, 0f, 1f);
            var target = _flight.HelicopterRotorSlowSpeed + (1f - _flight.HelicopterRotorSlowSpeed) * ratio;
            RotorSpeed = MoveTowards(RotorSpeed, target, 2.5f * dt);
        }
        else if (_rotorStopDelay > 0f)
        {
            _rotorStopDelay = MathF.Max(0f, _rotorStopDelay - dt);
            RotorSpeed = MoveTowards(RotorSpeed, _flight.HelicopterRotorSlowSpeed, 2f * dt);
        }
        else
        {
            RotorSpeed = MoveTowards(RotorSpeed, 0f, HelicopterRotorStopDecay * dt);
        }

        RotorPhase += RotorSpeed * HelicopterRotorFullRevolutionsPerSecond * dt;
        RotorPhase -= MathF.Floor(RotorPhase);
    }

    /// <summary>
    /// 开始降落进近：从当前位置沿机头方向对准机场中心飞过去，
    /// 高度随剩余距离线性降低。进近期间不参与盘旋，也不会横着飘。
    /// </summary>
    public void BeginLanding(float x, float y, int padIndex)
    {
        if (!IsAircraft)
            return;

        // 先结束当前指令（攻击/盘旋），再进入降落状态
        Stop();

        _manualLanding = false;
        IsManualLanded = false;
        _landingX = x;
        _landingY = y;
        ParkedPadIndex = padIndex;

        var dx = X - x;
        var dy = Y - y;
        _landingStartDistance = MathF.Max(MathF.Sqrt(dx * dx + dy * dy), 0.5f);
        _landingStartAltitude = Altitude;
        IsLanding = true;
        _altitudeTarget = 0f;
    }

    /// <summary>是否正在执行降落进近。</summary>
    public bool IsLanding { get; private set; }

    private float _landingX;

    private float _landingY;

    private float _landingStartDistance;

    private float _landingStartAltitude;

    /// <summary>进近阶段的转向速度（度/秒）：比巡航时快，才能对准跑道。</summary>
    private float LandingTurnRate => _flight.LandingTurnRate;

    /// <summary>进近阶段的减速系数。</summary>
    private float LandingSpeedFactor => _flight.LandingSpeedFactor;

    /// <summary>
    /// 中止降落进近：把占住的机位让出来，高度目标改回巡航高度，
    /// 让飞机重新爬回空中去找别的停靠位置，而不是顺着旧落点一路降到甲板/地面高度。
    /// </summary>
    public void AbortLanding()
    {
        if (!IsAircraft || !IsLanding)
            return;

        IsLanding = false;
        ParkedPadIndex = -1;
        LoiterTime = 0f;
        _altitudeTarget = _flightAltitude;
        _manualLanding = false;
        IsManualLanded = false;
    }

    /// <summary>
    /// 巡航高度保证：没在降落、也没停在机位上的飞机始终保持巡航高度。
    /// 进近被打断或指令被覆盖后高度目标可能残留成 0，这里统一拉回来，免得飞机贴着地面飞。
    /// </summary>
    public void MaintainCruiseAltitude()
    {
        if (!IsAircraft || IsDead || IsLanding || ParkedPadIndex >= 0 || IsManualLanded
            || _takeoffSpinUpLeft > 0f)
            return;

        if (_altitudeTarget < _flightAltitude)
            _altitudeTarget = _flightAltitude;
    }

    /// <summary>
    /// 已经在空中的飞机不该再占着机位：把残留的机位索引让出来。
    /// 否则飞机明明飞走了、机位还被记成“已占用”，别的飞机就会被幽灵空位挡住停不进来。
    /// </summary>
    public void ReleaseStalePad()
    {
        if (!IsAircraft || IsLanding || ParkedPadIndex < 0)
            return;

        if (Altitude > 0.5f)
            ParkedPadIndex = -1;
    }

    /// <summary>
    /// 返航改道的冷却（秒）：刚改过道就不允许马上再改，避免在两个机位之间来回找。
    /// </summary>
    public float LandingRerouteCooldown { get; private set; }

    /// <summary>是否允许再次改道找停机位：冷却没走完就当作没有停机位，留在空中盘旋。</summary>
    public bool CanRerouteLanding => LandingRerouteCooldown <= 0f;

    /// <summary>记一次改道并进入冷却：冷却期内不再换落脚点。</summary>
    public void NoteLandingReroute(float seconds) => LandingRerouteCooldown = seconds;

    /// <summary>降落完成或重新接到玩家指令时清掉改道冷却。</summary>
    public void ClearLandingReroute() => LandingRerouteCooldown = 0f;

    /// <summary>到达机场中心的判定半径（格）。</summary>
    private float LandingCompleteRadius => _flight.LandingCompleteRadius;

    /// <summary>记下自己的母机场（同时解除母舰归属）。机位索引属于旧母港，换归属时一并清掉。</summary>
    public void SetHomeAirfield(int structureId)
    {
        HomeAirfieldId = structureId;
        HomeCarrierId = null;
        ParkedPadIndex = -1;
    }

    /// <summary>记下自己的母舰（同时解除母机场归属）。机位索引属于旧母港，换归属时一并清掉。</summary>
    public void SetHomeCarrier(int unitId)
    {
        HomeCarrierId = unitId;
        HomeAirfieldId = null;
        ParkedPadIndex = -1;
    }

    /// <summary>
    /// 母舰被击沉：解除舰载归属。飞机回到普通飞机状态，重新可以被点选、可以起飞，
    /// 否则会一直带着「停在甲板上」的标记，永远点不到。
    /// </summary>
    public void ClearHomeCarrier() => HomeCarrierId = null;

    /// <summary>巡航高度（格）：绘制时按当前高度 / 巡航高度换算飞机的放大倍率。</summary>
    public float FlightAltitude => _flightAltitude;

    /// <summary>
    /// 停在航母甲板上：位置由母舰带着走。这类飞机和船上的乘客一样，
    /// 不再独立占用世界格子，否则会把自己母舰要走的格子堵住。
    /// </summary>
    public bool IsDockedOnCarrier =>
        HomeCarrierId is not null && ParkedPadIndex >= 0 && !IsLanding && Altitude <= 0.01f;

    /// <summary>
    /// 停靠时所在甲板机位的高度（格）：由 art 段的 DeckPad* 第三个值决定，
    /// 绘制时按这个高度把飞机抬到飞行甲板上。初始值是引擎默认甲板高度，
    /// 落舰后每帧由当前机位刷新。
    /// </summary>
    public float DeckHeight { get; private set; } = 0.6f;

    /// <summary>记录当前甲板机位的高度，停舰的飞机每帧跟着母舰重算。</summary>
    public void SetDeckHeight(float height) => DeckHeight = height;

    /// <summary>直接把机头摆到指定角度：停靠在移动的航母甲板上时跟着舰体一起转。</summary>
    public void SetBodyAngle(float angle) => _bodyAngle = angle;

    /// <summary>
    /// 更新降落进近的落点：航母会移动，进近中的飞机每帧重新对准甲板上的机位。
    /// 起始距离保持不变，这样高度仍然按剩余距离的比例平稳降到 0。
    /// </summary>
    public void UpdateLandingTarget(float x, float y)
    {
        if (!IsLanding)
            return;

        _landingX = x;
        _landingY = y;
    }

    /// <summary>登记停靠的机位编号；起飞/收到新指令时会自动清回 -1。</summary>
    public void SetParkedPad(int padIndex) => ParkedPadIndex = padIndex;

    /// <summary>装满弹药：对地与对空两套弹仓都补满。</summary>
    public void Rearm()
    {
        GroundAmmo = GroundAmmoMax;
        AirAmmo = AirAmmoMax;
    }

    /// <summary>只补满指定的一类弹仓：两类装填分开计时，谁先补完谁先恢复。</summary>
    public void Rearm(AircraftWeaponKind kind)
    {
        if (kind == AircraftWeaponKind.Air)
            AirAmmo = AirAmmoMax;
        else
            GroundAmmo = GroundAmmoMax;
    }

    /// <summary>指定的这一类弹仓是否需要补弹（配了这类武器但已经打光）。</summary>
    public bool NeedsRearmFor(AircraftWeaponKind kind)
        =>
#if NEX_BETA
        // 无限弹药的飞行单位（基洛夫飞艇）永远不需要返航装填
        !InfiniteAmmo && IsAircraft &&
#endif
        (kind == AircraftWeaponKind.Air
            ? AirAmmoMax > 0 && AirAmmo <= 0
            : GroundAmmoMax > 0 && GroundAmmo <= 0);

#if NEX_BETA
    /// <summary>自愈（原版 SelfHealing=yes）：每秒恢复的耐久，只补到半血。</summary>
    private const float SelfHealHpPerSecond = 1f;

    /// <summary>这个单位是否会在半血以下缓慢自愈。</summary>
    public bool SelfHealing { get; private set; }

    public void ConfigureSelfHealing(bool selfHealing) => SelfHealing = selfHealing;

    /// <summary>无限弹药（原版不写 Ammo= 的飞行单位）。</summary>
    public bool InfiniteAmmo { get; private set; }

    public void ConfigureInfiniteAmmo(bool infiniteAmmo) => InfiniteAmmo = infiniteAmmo;
#endif

    /// <summary>在目标格上空盘旋了多久（秒）：飞到路径点后开始计时，久了由世界层召回机场。</summary>
    public float LoiterTime { get; private set; }

    /// <summary>是否正在目标格上空盘旋。</summary>
    public bool IsOrbiting => _orbiting;

    /// <summary>
    /// 盘旋半径（格）：必须不小于飞机的最小转弯半径。
    /// 否则飞机等于在做一个它根本转不过来的小圆圈，看上去就像原地打转。
    /// 同一目标点上有多架飞机时按各自的序号往外扩，形成同心圆。
    /// </summary>
    public float OrbitRadius => (_flight.OrbitRadius>0 ? MathF.Max(TurnRadius,_flight.OrbitRadius) : MathF.Max(2f, TurnRadius * 1.1f)) + _orbitRing * OrbitRingSpacing;

    /// <summary>同心圆之间的半径差（格）：两圈之间留出一架飞机的宽度，不会贴在一起。</summary>
    private float OrbitRingSpacing => _flight.OrbitRingSpacing;

    private int _orbitRing;

    /// <summary>
    /// 给这架飞机分配盘旋序号：序号决定同心圆半径，奇偶决定顺时针/逆时针。
    /// 同一目标点上的飞机因此会分成内外两圈、方向相反，不会像蜈蚣一样首尾相接。
    /// </summary>
    public void SetOrbitSlot(int slot)
    {
        _orbitRing = Math.Max(0, slot);
        _orbitDirection = slot % 2 == 0 ? 1 : -1;
    }

    private bool _orbiting;

    /// <summary>盘旋方向：1 逆时针、-1 顺时针、0 还没确定。选定后锁定，避免每一帧左右摇摆。</summary>
    private int _orbitDirection;

    /// <summary>开火时是否抛出弹壳。</summary>
    public bool EjectsCasing { get; private set; }

    /// <summary>弹壳美术名；为 null 时由渲染层画程序化弹壳。</summary>
    public string? CasingArt { get; private set; }

    public void ConfigureCasing(bool ejectsCasing, string? casingArt)
    {
        EjectsCasing = ejectsCasing;
        CasingArt = casingArt;
    }

    /// <summary>默认的开火抖动幅度（像素）与时长（秒）。</summary>
    public const float DefaultFireShake = 1.1f;

    public const float DefaultFireShakeTime = 0.16f;

    /// <summary>开火抖动幅度（像素）：0 表示开火不抖。</summary>
    public float FireShake { get; private set; } = DefaultFireShake;

    /// <summary>开火抖动持续多久（秒）。</summary>
    public float FireShakeTime { get; private set; } = DefaultFireShakeTime;

    public void ConfigureFireShake(float amount, float time)
    {
        FireShake = Math.Max(0f, amount);
        FireShakeTime = Math.Max(0f, time);
    }

    /// <summary>运输占位：上运输船时消耗多少载员容量。</summary>
    public int CargoSize { get; private set; } = 3;

    /// <summary>吨位：越重越稳，越难被大威力爆炸掀翻。</summary>
    public float Weight { get; private set; } = 3.5f;

    public void ConfigureSizeAndWeight(int size, float weight)
    {
        CargoSize = Math.Max(1, size);
        Weight = Math.Max(0.1f, weight);
#if NEX_BETA
        if (IsNaval) Ship=NavalRules.Active.Classify(ProfileType,Weight);
#endif
    }

    /// <summary>
    /// 船只：从建筑的水面门口出厂（对应 rules 里的 Naval=yes）。
    /// 单独为船只时只能在水面行驶；再叠上悬浮（Hover=yes）就是两栖的悬浮船。
    /// </summary>
    public bool IsNaval { get; private set; }

    /// <summary>载员容量（0 表示不能载人）。</summary>
    public int CargoCapacity { get; private set; }

    /// <summary>船上载着的单位。</summary>
    public List<Unit> Cargo { get; } = new();

    /// <summary>已被装进运输船：不参与世界更新、绘制与世界拾取。</summary>
#if NEX_BETA
    public bool IsLoaded { get; private set { if (field != value) SlotChanged(); field = value; } }
#else
    public bool IsLoaded { get; private set; }
#endif

    /// <summary>正在走向的运输船（上船排队）；null 表示没有上船任务。</summary>
    public Unit? BoardingTransport { get; set; }

    public void ConfigureTransport(bool naval, int cargoCapacity)
    {
        IsNaval = naval;
#if NEX_BETA
        Ship = naval ? NavalRules.Active.Classify(ProfileType, Weight) : default;
#endif
        CargoCapacity = Math.Max(0, cargoCapacity);
    }

    /// <summary>载员只收步兵（战斗要塞）：坦克、船只一律上不去。</summary>
    public bool PassengersInfantryOnly { get; private set; }

    public void ConfigurePassengerFilter(bool infantryOnly) => PassengersInfantryOnly = infantryOnly;

    /// <summary>多功能步兵车（原版 IFV）：炮塔与武器随车内步兵类型切换。</summary>
    public bool IsIfv { get; private set; }

    /// <summary>IFV 当前档位：0 导弹 / 1 机枪 / 2 维修臂 / 3 高科技。非 IFV 恒为 0。</summary>
    public int IfvMode { get; private set; }

    public void ConfigureIfv(bool ifv) => IsIfv = ifv;

    /// <summary>
    /// 按车里第一名步兵刷新 IFV 的炮塔档位与武器数值。
    /// 空车回到原版默认的导弹档（0 号炮塔）；换人/卸人后由世界层调用。
    /// </summary>
    public void RefreshIfvMode()
    {
        if (!IsIfv)
            return;

#if NEX_BETA
        if (ApplyAbilityWeapon()) return;
#endif
        var passengerType = Cargo.Count > 0 ? Cargo[0].Type : null;
        var stats = IfvModeRules.StatsFor(passengerType);

        IfvMode = stats.Turret;
        AttackRange = stats.Range;
        AttackDamage = stats.Damage * _rankDamageBonus;
        AttackCooldown = MathF.Max(0.05f, stats.Cooldown * _rankCooldownBonus);
        Projectile = ProjectileRules.Get(stats.Projectile);
        Warhead = WarheadRules.Get(stats.Warhead);
        _attackTimer = MathF.Min(_attackTimer, AttackCooldown);

        // 维修臂档没有实战武器：切过来时立刻停火，避免继续朝原目标开炮
        if (AttackDamage <= 0f)
            CancelAttack();
    }

    /// <summary>船上已经占用的载员容量（按每个乘客的 Size 累加；多功能步兵车按人头计数）。</summary>
    public int CargoUsed
    {
        get
        {
            var used = 0;
            foreach (var passenger in Cargo)
                used += PassengerCargoCost(passenger);

            return used;
        }
    }

    /// <summary>一个乘客占多少载员容量：普通运输按 Size，多功能步兵车（fv）按人头 1 格。</summary>
#if NEX_BETA
    public int PassengerCargoCost(Unit passenger) =>
        Ability==null ? (Type=="fv" ? 1 : passenger.CargoSize) :
        IsIfv || !passenger.IsVehicle ? 1 : passenger.CargoSize;
#else
    private int PassengerCargoCost(Unit passenger) => Type == "fv" ? 1 : passenger.CargoSize;
#endif

    /// <summary>这艘船还能不能再收下某个单位。</summary>
    public bool CanCarry(Unit other)
        => CargoCapacity > 0 && other != this && !other.IsLoaded
#if NEX_BETA
            && !MovementControlled && !other.MovementControlled
            && (Ability==null || !other.IsAirTarget && !other.IsNaval && PassengerCargoCost(other)<=Ability.Limit && !other.IsDeployed && !other.IsDeployTransactional)
#endif
            && (!PassengersInfantryOnly || InfantryRules.Get(other.Type) is not null)
            && CargoUsed + PassengerCargoCost(other) <= CargoCapacity;

    /// <summary>
    /// 正在逐个卸货：世界层每隔一小段时间从船上放出一个乘客，
    /// 最后上船的先下来，放完自动结束。
    /// </summary>
    public bool IsUnloading { get; private set; }

    /// <summary>距离下一个乘客下车还有多久（秒）。</summary>
    public float UnloadDelay { get; set; }

    /// <summary>
    /// 上船间隔计时（秒）：同一艘船一次只装一个载具，
    /// 前一个进舱后要等这个计时走完才轮到下一个。
    /// </summary>
    public float BoardDelay { get; set; }

#if NEX_BETA
    internal Unit? OnlyPassenger { get; set; }
#endif
    public void BeginUnload() => IsUnloading = true;

    public void StopUnload()
    {
        IsUnloading = false;
        UnloadDelay = 0f;
#if NEX_BETA
        OnlyPassenger = null;
#endif
    }

    /// <summary>上船：钉在船的位置上，退出世界更新、绘制与拾取。</summary>
#if NEX_BETA
    public void EnterTransport(Unit transport) => EnterCargo(transport.X,transport.Y);
    internal void EnterCargo(float x,float y)
    {
        ActiveMotion = null;
#else
    public void EnterTransport(Unit transport)
    {
#endif
        IsLoaded = true;
        BoardingTransport = null;
#if NEX_BETA
        X=x;
        Y=y;
#else
        X = transport.X;
        Y = transport.Y;
#endif
        TargetX = X;
        TargetY = Y;
        GoalX = X;
        GoalY = Y;
        _path.Clear();
        _pathIndex = 0;
        Target = null;
        IsChasing = false;
        _withinRange = false;
        _holdingPosition = true;
        State = UnitState.Idle;
    }

    /// <summary>下船：落到指定的地面格，恢复成正常单位。</summary>
    public void ExitTransport(float x, float y)
    {
        IsLoaded = false;
        SetPosition(x, y);
        TargetX = x;
        TargetY = y;
        GoalX = x;
        GoalY = y;
        State = UnitState.Idle;
    }

    /// <summary>悬浮时的离地高度（格）：只影响绘制，逻辑位置仍钉在格子上。</summary>
    public const float HoverHeight = 0.3f;

    /// <summary>倾斜每秒恢复多少（0~1 的倾斜量）：越小歪得越久。</summary>
    public const float TiltRecoverPerSecond = 2.2f;

    /// <summary>单发爆炸的冲击（伤害 ÷ 吨位）达到这个值就掀翻载具。</summary>
    public const float FlipImpulse = 45f;

    /// <summary>当前倾斜量（0~1）：被大威力爆炸震得歪了一下，随后自动回正。</summary>
    public float Tilt { get; private set; }

    /// <summary>倾斜倒向：爆炸来向（世界坐标弧度），渲染端据此决定往哪边歪。</summary>
    public float TiltAngle { get; private set; }

    /// <summary>是否已被掀翻：翻车即刻阵亡，残骸倒扣在地上。</summary>
    public bool IsFlipped { get; private set; }

    /// <summary>
    /// 爆炸冲击：按「伤害 ÷ 吨位」得到冲击强度，先让车体略微倾斜；
    /// 强度达到 FlipImpulse 就直接掀翻，当场死亡。只有载具吃这一套。
    /// </summary>
    public void ApplyBlast(float damage, float fromX, float fromY, IDamageable? source = null)
        => ApplyBlast(damage,fromX,fromY,source,new DamageOrigin(DeathCause.Splash, (fromX,fromY)));

    internal void ApplyBlast(float damage, float fromX, float fromY, IDamageable? source, DamageOrigin hit)
    {
        if (IsDead || IsFlipped || !IsVehicle || damage <= 0f || Weight <= 0f)
            return;

        var impulse = damage / Weight;
        TiltAngle = MathF.Atan2(Y - fromY, X - fromX);
        Tilt = MathF.Min(1f, MathF.Max(Tilt, impulse / FlipImpulse));

        if (impulse >= FlipImpulse)
            FlipOver(source,hit with { Cause=DeathCause.Flip, Applied=damage });
    }

    private void FlipOver(IDamageable? source, DamageOrigin hit)
    {
        IsFlipped = true;
        Tilt = 1f;
        TakeDamage(MaxHp * 2f, source, hit);
    }

    /// <summary>按弹头查这辆单位该吃的伤害倍率；没配护甲或没有弹头时返回 1。</summary>
    public float DamageMultiplierFor(WarheadRule? warhead)
    {
#if NEX_BETA
        if (warhead!=null && BattleRules.Active is {} rules && rules.Row(warhead.Name).Has("Radiation") &&
            rules.Actor(ProfileType).Has("ImmuneToRadiation")) return 0;
#endif
        var factor = warhead?.ModifierFor(ArmorTier) ?? 1f;
#if NEX_BETA
        factor /= RankArmor;
#endif
        return factor;
    }

    /// <summary>累计击杀数（由世界层在目标阵亡时记入）。</summary>
    public int Kills { get; private set; }

    /// <summary>
    /// 能不能靠击杀积累军衔：规则里 CanPromote=no 的功能性单位（矿车、基地车等）不参战；
    /// 没有武器的单位（工程师、运输船等）同样不显示经验进度、也不会升级。
    /// </summary>
    public bool CanPromote => _canPromote && (AttackDamage > 0f
#if NEX_BETA
        || OriginalTraining && (HasStrikeGroup || IsIfv)
#endif
        );

    private bool _canPromote = true;

    /// <summary>规则层的升级许可（CanPromote=no 时为 false）。</summary>
    public void ConfigurePromotion(bool canPromote) => _canPromote = canPromote;

    /// <summary>军衔从零开始，Beta 按 RankSteps 的顺序晋升。</summary>
    public int Rank { get; private set; }

#if NEX_BETA
    public static int MaxRank => RankSteps.Active.Last;
    // 旧场景和测试使用的名称，仅查询规则表。
    public static int VeteranKillCount => RankSteps.Active[1].Count;
    public static int EliteKillCount => RankSteps.Active[2].Count;
    public static int AceKillCount => RankSteps.Active[3].Count;
    public static int HeroKillCount => RankSteps.Active[4].Count;
#else
    public const int MaxRank = 2;
    /// <summary>升到老兵所需的总击杀数。</summary>
    public const int VeteranKillCount = 3;

    /// <summary>升到精英所需的总击杀数。</summary>
    public const int EliteKillCount = 8;

    /// <summary>升到王牌所需的总击杀数。</summary>
    public const int AceKillCount = 15;

    /// <summary>升到英雄所需的总击杀数。</summary>
    public const int HeroKillCount = 25;

    /// <summary>各军衔的累计击杀门槛，下标即军衔编号。</summary>
    private static readonly int[] RankKillThresholds =
        { 0, VeteranKillCount, EliteKillCount, AceKillCount, HeroKillCount };

    /// <summary>各军衔的伤害倍率，下标即军衔编号。</summary>
    private static readonly float[] RankDamageBonus = { 1f, 1.25f, 1.5f, 1.75f, 2f };

    /// <summary>各军衔的射击间隔倍率，下标即军衔编号。军衔越高开火越快。</summary>
    private static readonly float[] RankCooldownBonus = { 1f, 0.9f, 0.8f, 0.72f, 0.65f };

#endif

    public bool IsDeployed { get; private set; }

    public float DeployAnimTime { get; private set; }

    public bool IsDeployTransactional
    {
        get
        {
            UnitState state = State;
            if ((uint)(state - 5) <= 1u)
            {
                return true;
            }
            return false;
        }
    }

    public float MaxHp { get; private set; }

    public float Hp { get; private set; }

    public float AttackRange { get; private set; }

    public float AttackDamage { get; private set; }

    public float AttackCooldown { get; private set; }

    public IDamageable? Target { get; private set; }

    public float AttackAnimTime { get; private set; }

    /// <summary>一次攻击打出的炮弹数：天启双管为 2，其余为 1。</summary>
    public int SalvoCount { get; private set; } = 1;

    /// <summary>
    /// 双管齐射时哪根炮管先开火（0 / 1）。每次攻击开始时重新随机，
    /// 所以这次可能是左先右后，下次就可能反过来。
    /// </summary>
    public int SalvoFirst { get; private set; }

    public float TimeSinceShot { get; private set; } = float.MaxValue;

    public float DyingTime { get; private set; }

#if NEX_BETA
    public bool IsChasing { get; private set { if (field != value) ChaseChanged(); field = value; } }
#else
    public bool IsChasing { get; private set; }
#endif

    /// <summary>当前路线还有没走到的航点：追击重算路线时靠它判断旧路线是否还够用。</summary>
    public bool HasRemainingPath => _pathIndex < _path.Count;

    // ---- 幻影坦克的树形伪装 ----

    /// <summary>这一型单位会不会伪装成树（原版幻影坦克）。</summary>
    public bool CanDisguiseAsTree { get; private set; }

    /// <summary>当前是否以树的形态示人：待机一段时间后伪装，移动或开火时显形。</summary>
    public bool IsDisguised { get; private set; }

    /// <summary>伪装过渡进度：0 = 完全坦克，1 = 完全树。渲染端按它做树与车体的交叉淡化。</summary>
    public float DisguiseBlend { get; private set; }

    /// <summary>伪装与显形互相过渡的时长（秒）：用固定时长淡入淡出，而不是瞬间换模型。</summary>
    private const float DisguiseBlendSeconds = 0.45f;

    /// <summary>一个完整伪装周期的长度（秒）：先显形一小段，再伪装成树。</summary>
    private const float DisguiseCycleSeconds = 9f;

    /// <summary>每个周期开头显形的时长（秒），让伪装是「间歇性」的而不是永久隐身。</summary>
    private const float DisguiseRevealSeconds = 1.2f;

    /// <summary>开火后保持显形的时长（秒）：刚打完炮不可能马上变成树。</summary>
    private const float DisguisePostFireSeconds = 1.2f;

    /// <summary>伪装计时（秒）：从最近一次停下或显形结束开始累加。</summary>
    private float _disguiseTimer;

    /// <summary>当前伪装成的形态：树 / 单位 / 建筑。</summary>
    public DisguiseForm DisguiseKind { get; private set; } = DisguiseForm.Tree;

    /// <summary>伪装成单位或建筑时的类型名；树形态下为 null。</summary>
    public string? DisguiseType { get; private set; }

    /// <summary>
    /// 指定伪装形态（Alt+左键点目标或从轮盘选择时调用）。
    /// 只会影响待机时“变成什么”，显形/伪装的节奏仍由原有的状态机决定。
    /// </summary>
    public void SetDisguise(DisguiseForm form, string? type)
    {
        if (!CanDisguiseAsTree || IsDead)
            return;

        DisguiseKind = form;
        DisguiseType = form == DisguiseForm.Tree ? null : type;

        // 刚选完形态时，如果正好处在显形那一小段，尽快进入伪装，让玩家马上看到变化
        _disguiseTimer = MathF.Max(_disguiseTimer, DisguiseRevealSeconds);
    }

    public void ConfigureDisguise(bool canDisguise) => CanDisguiseAsTree = canDisguise;

    /// <summary>一次齐射可同时瞄准的空中目标数：神盾巡洋舰散射防空时大于 1。</summary>
    public int ScatterTargets { get; private set; } = 1;

    public void ConfigureScatter(int targets) => ScatterTargets = Math.Max(1, targets);

    /// <summary>只打空中目标：地面与水面单位一律不锁定（神盾巡洋舰的防空炮）。</summary>
    public bool AirTargetsOnly { get; private set; }

    public void ConfigureAirTargetsOnly(bool airOnly) => AirTargetsOnly = airOnly;

    /// <summary>冲锋碾压：交战时直接冲向敌方步兵所在格，把它压死（战斗要塞）。</summary>
    public bool RamsTargets { get; private set; }

    public void ConfigureRamming(bool rams) => RamsTargets = rams;

    /// <summary>碾压瞬间的车身起伏：0 = 静止，1 = 抬到最高；渲染端据此让车身后仰再落回。</summary>
    public float CrushLift { get; private set; }

    /// <summary>一次碾压起伏的时长（秒）。</summary>
    private const float CrushImpactSeconds = 0.3f;

    private float _crushImpactTimer;

    /// <summary>刚压到目标时调用：从头播一轮车身后仰，播完自动回正。</summary>
    public void BeginCrushImpact() => _crushImpactTimer = CrushImpactSeconds;

    public bool CanRetreat { get; set; } = true;

    /// <summary>铁幕护盾生效期间免疫一切伤害。</summary>
    public bool IsInvulnerable { get; set; }

    public bool IsDead
    {
        get
        {
            UnitState state = State;
            if ((uint)(state - 3) <= 1u)
            {
                return true;
            }
            return false;
        }
    }

    public float CenterX => X;

    public float CenterY => Y;

    private void ConfigureMotionRates(UnitRule? rule,float turnRateDegPerSecond,float turretTurnRateDegPerSecond,float idleTurretTurnRateDegPerSecond)
    {
        _bodyStepRate = ((turnRateDegPerSecond > 0f) ? (turnRateDegPerSecond * (float)Math.PI / 180f) : float.MaxValue);
        _hasTurret = _usesMotionRules ? turretTurnRateDegPerSecond > 0f : turnRateDegPerSecond > 0f;
        _turretStepRate = ((turretTurnRateDegPerSecond > 0f) ? (turretTurnRateDegPerSecond * (float)Math.PI / 180f) : _bodyStepRate);

        // 待机转头速度优先用 ini 里的 IdleTurretRot，没配就取炮塔转速的 45%；
        // 没有独立炮塔转速的类型（如炮塔跟着车体转）就按车体转速折算
        var baseTurretRate = turretTurnRateDegPerSecond > 0f ? turretTurnRateDegPerSecond : turnRateDegPerSecond;
        var idleTurretRate = idleTurretTurnRateDegPerSecond > 0f
            ? idleTurretTurnRateDegPerSecond
            : baseTurretRate * IdleWatchTurnScale;
        _idleTurretStepRate = idleTurretRate * (float)Math.PI / 180f;
        _shotReleaseTime = (_usesMotionRules ? IsVehicle : _hasTurret) ? 0f : InfantryShotReleaseTime;
#if NEX_BETA
        if (rule is { MotionHz: > 0f, Aircraft: false })
        {
            _rollingAngle = rule.RollingTurnDegrees * MathF.PI / 180f;
            FireOnMove = rule.FireOnMove && (_hasTurret && !rule.MustFaceTarget ||
                rule.Naval && BattleRules.Active?.Field.Has("NavalOpportunityFire",true)==true);
            _shotReleaseTime = rule.FireWindup ?? _shotReleaseTime;
            _recovery = rule.FireRecovery;
        }
#endif
    }

    public Unit(int id, string type, int owner, float x, float y, float speed, float maxHp = 100f, float attackRange = 4.5f, float attackDamage = 34f, float attackCooldown = 0.9f, float turnRateDegPerSecond = 0f, float turretTurnRateDegPerSecond = 0f, float idleTurretTurnRateDegPerSecond = 0f)
    {
        Id = id;
        ProfileType = type;
#if NEX_BETA
        Type = OriginalUnits.Active?.Role(type) ?? type;
#else
        Type = type;
#endif
        IsVehicle = !UnitCatalog.IsInfantry(type);
        Owner = owner;
        X = x;
        Y = y;
        _baseSpeed = speed;
        Footprint footprint = UnitCatalog.FootprintFor(Type);
        FootprintWidth = footprint.Width;
        FootprintLength = footprint.Length;
        // 长宽默认按车体七成碰撞，步兵固定半格。
        var rule = UnitRules.Get(type);
        _flight = rule?.Flight ?? FlightTuning.Default;
        ConfigureDamageSmoke(rule?.DamageSmokeTime ?? _smokeRules.DurationSeconds);
        _usesMotionRules = IsVehicle ? rule?.MotionHz > 0f : InfantryRules.Get(type)?.MotionHz > 0f;
        var scale = rule?.CollisionScale ?? 0.7f;
        CollisionWidth = IsVehicle ? MathF.Max(0.3f, FootprintWidth * scale) : 0.5f;
        CollisionLength = IsVehicle ? MathF.Max(0.3f, FootprintLength * scale) : 0.5f;
        var width = MathF.Max(FootprintWidth, CollisionWidth);
        var length = MathF.Max(FootprintLength, CollisionLength);
        BodyRadius = 0.5f * MathF.Sqrt(width * width + length * length);
        // 占格按碰撞框，碾压仍按真实车体。两个方向都放宽 Contains 容差后仍需包住四角。
        CellCenterMargin = 1f - (0.5f * MathF.Sqrt(
            CollisionWidth * CollisionWidth + CollisionLength * CollisionLength) + 2f * FootprintTolerance);
        ConfigureMotionRates(rule,turnRateDegPerSecond,turretTurnRateDegPerSecond,idleTurretTurnRateDegPerSecond);
        _baseRange = attackRange;
        _baseDamage = attackDamage;
        _baseCooldown = attackCooldown;
        TargetX = x;
        TargetY = y;
        GoalX = x;
        GoalY = y;
        MaxHp = maxHp;
        Hp = maxHp;
        AttackRange = attackRange;
        AttackDamage = attackDamage;
        AttackCooldown = attackCooldown;
        _attackTimer = _usesMotionRules ? 0f : attackCooldown;
        _idleDelay = IdleDelayOf(id, 0);
    }

    /// <summary>取出这一帧刚扣下扳机的那次射击（世界层据此生成炮弹），取完即清空。</summary>
    public IDamageable? TakePendingShot()
    {
        IDamageable? pendingShot = _pendingShot;
        _pendingShot = null;
        return pendingShot;
    }

    /// <summary>配置一次攻击的齐射弹数：天启双管一次打两发，每发各结算一次伤害。</summary>
    public void ConfigureSalvo(int salvoCount) => SalvoCount = Math.Max(1, salvoCount);

#if NEX_BETA
    /// <summary>主武器段名（rules 的 Primary=）：音效层据此挑这一门炮的开火音效。</summary>
    public string? WeaponName { get; private set; }

    private WeaponRule? _currentWeapon;
    public void ConfigureWeaponName(string? weaponName)
    {
        WeaponName = weaponName;
        _currentWeapon = WeaponRules.Get(weaponName);
    }

    internal float MinimumAgainst(IDamageable target)
        => UsesAntiAirWeapon(target) ? 0f : _currentWeapon?.MinimumRange ?? 0f;

    // 自爆由发射者当前位置结算。对建筑按占地区域最近的边计算距离。
    internal float ContactDistance(IDamageable target)
    {
        if (target is Structure structure) return GameWorld.DistanceToStructure(X, Y, structure);
        float dx = X - target.CenterX, dy = Y - target.CenterY;
        return MathF.Sqrt(dx*dx + dy*dy);
    }
#endif

    // ---- 死亡自爆（自爆卡车 / 恐怖分子） ----

    /// <summary>阵亡时自爆的伤害；0 表示不自爆。</summary>
    public float DeathExplosionDamage { get; private set; }

    /// <summary>阵亡自爆的半径（格）。</summary>
    public float DeathExplosionRadius { get; private set; }

    /// <summary>阵亡自爆使用的弹头。</summary>
    public WarheadRule? DeathExplosionWarhead { get; private set; }

    private bool _deathExplosionConsumed;

    public void ConfigureDeathExplosion(float damage, float radius, WarheadRule? warhead)
    {
        DeathExplosionDamage = MathF.Max(0f, damage);
        DeathExplosionRadius = MathF.Max(0f, radius);
        DeathExplosionWarhead = warhead;
    }

    /// <summary>
    /// 世界层在单位刚阵亡时调用：取走一次自爆参数，同一个单位只会爆一次。
    /// </summary>
    public bool TryConsumeDeathExplosion(out float damage, out float radius, out WarheadRule? warhead)
    {
        if (_deathExplosionConsumed || DeathExplosionDamage <= 0f || DeathExplosionRadius <= 0f)
        {
            damage = 0f;
            radius = 0f;
            warhead = null;
            return false;
        }

        _deathExplosionConsumed = true;
        damage = DeathExplosionDamage;
        radius = DeathExplosionRadius;
        warhead = DeathExplosionWarhead;
        return true;
    }

    public void SetPosition(float x, float y)
    {
        X = x;
        Y = y;
    }

    public void MoveTo(float x, float y)
    {
        if (!IsDead && !IsDeployTransactional && !IsDeployed)
        {
#if NEX_BETA
            if (InMotion) return;
            BeginDrive();
#endif
            Target = null;
            IsChasing = false;
            _withinRange = false;
#if NEX_BETA
            if (!FireOnMove || _shotReleased)
#endif
            AttackAnimTime = 0f;
            ResetTrafficState();
            _holdingPosition = false;
            _path.Clear();
            _pathIndex = 0;
            GoalX = x;
            GoalY = y;
            TargetX = x;
            TargetY = y;
            State = UnitState.Moving;
            StopIdleAnimation();
        }
    }

    /// <summary>下达移动指令：清掉攻击目标，沿寻路结果逐格前进。</summary>
    public void MoveAlong(IReadOnlyList<(float X, float Y)> waypoints)
    {
        if (IsDead || IsDeployTransactional || IsDeployed || waypoints.Count == 0)
        {
            return;
        }

        // 新路径覆盖旧的侧移/绕行状态：让路动作作废，按新指令重新开始
#if NEX_BETA
        if (InMotion) return;
        BeginDrive();
#endif
        Target = null;
        IsChasing = false;
        _withinRange = false;
#if NEX_BETA
        if (!FireOnMove || _shotReleased)
#endif
        AttackAnimTime = 0f;
        ResetTrafficState();
        _holdingPosition = false;
        _path.Clear();
        foreach (var waypoint in waypoints)
        {
            _path.Add(waypoint);
        }
        _pathIndex = 0;
        List<(float X, float Y)> path = _path;
        GoalX = path[path.Count - 1].X;
        List<(float X, float Y)> path2 = _path;
        GoalY = path2[path2.Count - 1].Y;
        TargetX = _path[0].X;
        TargetY = _path[0].Y;
        State = UnitState.Moving;
        StopIdleAnimation();
    }

    public void Attack(IDamageable target)
    {
#if NEX_BETA
        if (InMotion || !Allows(target)) return;
#endif
        if (!IsDead && !IsDeployTransactional && target != this && !target.IsDead)
        {
#if NEX_BETA
            _movingTarget = null;
            _stayOnGuard=false;
            CashRaid=false;
            ScanDelay = 0f;
#endif
            // 重复点击同一目标保留追击路径和正在播放的射击动作。
            if (ContinuousReload && State == UnitState.Attacking && ReferenceEquals(Target, target))
                return;

            // 飞机按目标类型自动挂对应武器：打飞机用对空弹，打地面用炸弹。
            // 对应弹仓打空时不再接受这种目标的攻击指令（对空武器也永远不打地面）
            if (IsAircraft)
            {
#if NEX_BETA
                var wantAir = target is Unit {IsAirTarget:true};
#else
                var wantAir = target is Unit { IsAircraft: true };
#endif
                var kind = wantAir ? AircraftWeaponKind.Air : AircraftWeaponKind.Ground;
                if (kind == AircraftWeaponKind.Air ? AirAmmo <= 0 : GroundAmmo <= 0)
                    return;

                SelectWeapon(kind);
            }

            ResetTrafficState();
            _holdingPosition = false;
            _path.Clear();
            _pathIndex = 0;
            Target = target;
#if NEX_BETA
            _firePoseAge=float.PositiveInfinity;
            _outsideRange=0;
#endif
            State = UnitState.Attacking;
            AnimTime = 0f;
            AttackAnimTime = 0f;
            _withinRange = false;
            _bombRunRemaining = 0f;
            if (!ContinuousReload)
            {
                _attackTimer = IsAircraft ? 0f : AttackCooldown;
                TimeSinceShot = float.MaxValue;
            }
            _shotReleased = true;
            StopIdleAnimation();
        }
    }

    /// <summary>取消当前的攻击或移动指令，原地转入待机。</summary>
    public void Stop()
    {
        if (IsDead)
            return;

        ClearOrders();
        State = UnitState.Idle;
#if NEX_BETA
        NeedsInfantrySlot = !IsVehicle;
#endif
        _holdingPosition = true;
        TargetX = X;
        TargetY = Y;
        GoalX = X;
        GoalY = Y;
    }

    /// <summary>
    /// 超时空传送：直接把单位放到目标坐标，并清空没走完的航点，
    /// 免得瞬移前残留的路径又把车拽回去。传送本身不改血量与采矿任务。
    /// </summary>
    public void TeleportTo(float x, float y)
    {
        if (IsDead)
            return;

        X = x;
        Y = y;
        Stop();
        _holdingPosition = false;
    }

    /// <summary>
    /// 侧移到旁边的空格让开通道：先走向侧移点，到达后由世界层重新寻路回到原目的地。
    /// 原目的地在侧移期间保持在 GoalX / GoalY 上，外部指令不会把它当成新目标。
    /// </summary>
    public void SidestepTo(float x, float y)
    {
        if (IsDead || State != UnitState.Moving)
            return;

        if (!_sidestepping)
        {
            _sidestepping = true;
            _resumeGoalX = GoalX;
            _resumeGoalY = GoalY;
        }

        _path.Clear();
        _path.Add((x, y));
        _pathIndex = 0;
        TargetX = x;
        TargetY = y;
        GoalX = _resumeGoalX;
        GoalY = _resumeGoalY;
        State = UnitState.Moving;
        NeedsSidestep = false;
        NeedsDetour = false;
        _blockedTime = 0f;
        _yieldTime = 0f;
        _freeTime = 0f;
        _progressX = X;
        _progressY = Y;
        _noProgressTime = 0f;
        _holdingPosition = false;
        _blocker = null;
        StopIdleAnimation();
    }

    /// <summary>清掉让路相关的临时状态；换新指令或停止时调用，避免旧状态继续影响下一段路。</summary>
    private void ResetTrafficState()
    {
#if NEX_BETA
        // 新命令接管车辆，旧的临时让路任务不能再把它调回原地。
        Yielding = null;
        PlayerStopped = false;
#endif
        _blocker = null;
        _blockedTime = 0f;
        _yieldTime = 0f;
        _freeTime = 0f;
        _sidestepping = false;
        _resumeGoalX = 0f;
        _resumeGoalY = 0f;
        _progressX = X;
        _progressY = Y;
        _noProgressTime = 0f;
        NeedsSidestep = false;
        NeedsDetour = false;
        NeedsResume = false;

        // 新指令打断盘旋/降落进近：清掉相关状态与计时
        _orbiting = false;
        _orbitDirection = 0;
        _orbitRing = 0;
        LoiterTime = 0f;
        IsLanding = false;
        ParkedPadIndex = -1;
    }

    public void ConfigureDeployment(float range, float damage, float cooldown)
    {
        _canDeploy = true;
        _deployedRange = range;
        _deployedDamage = damage;
        _deployedCooldown = cooldown;
    }

    /// <summary>
    /// 基地车展开：不需要副武器，展开完成后由世界层把它替换成 structureType 对应的建筑。
    /// 不做车体压缩之类的过渡动作，按下 D 就立刻交接给建筑的施工动画。
    /// </summary>
    public void ConfigureStructureDeployment(string structureType)
    {
        _canDeploy = true;
        _deployInto = structureType;
        _deploySeconds = 0f;
    }

    /// <summary>展开落点被挡住时收回动作：单位回到待机，之后还能再试或先挪开。</summary>
    public void AbortDeploy()
    {
        if (IsDead)
            return;

        IsDeployed = false;
        DeployAnimTime = 0f;
        State = UnitState.Idle;
        _holdingPosition = true;
        RestoreStandingWeapon();
    }

    public void ToggleDeploy()
    {
        if (IsDeployed)
        {
            Undeploy();
        }
        else
        {
            Deploy();
        }
    }

    public void Deploy()
    {
#if NEX_BETA
        if (MovementControlled) return;
#endif
        if (_canDeploy && !IsDead && !IsDeployed && !IsDeployTransactional)
        {
            ClearOrders();
            DeployAnimTime = 0f;
            State = UnitState.Deploying;
        }
    }

    public void Undeploy()
    {
        if (IsDeployed && !IsDead && !IsDeployTransactional)
        {
            ClearOrders();
            DeployAnimTime = 0f;
            State = UnitState.Undeploying;
        }
    }

    private void ClearOrders()
    {
#if NEX_BETA
        RepairDestination=null;
        _movingTarget = null;
        _pivoting = false;
#endif
        Target = null;
        IsChasing = false;
        _withinRange = false;
        ResetTrafficState();
        _path.Clear();
        _pathIndex = 0;
        AnimTime = 0f;
        AttackAnimTime = 0f;
        _shotReleased = true;
        StopIdleAnimation();
    }

    /// <summary>累计一次有效击毁，计数与当前军衔分开保存。</summary>
    public void RegisterKill()
    {
        // 没有武器的功能性单位不参战，也不该有军衔：直接不记击杀
        if (IsDead || !CanPromote)
            return;

#if NEX_BETA
        if(Kills<int.MaxValue)Kills++;
        if(RankCounter<int.MaxValue)RankCounter++;
        var steps=RankSteps.Active;
        int rank=Rank;
        while(rank<CombatRankLimit && rank<steps.Last && RankCounter>=steps[rank+1].Count)rank++;
        if(UsesExperience)Experience=Math.Max(Experience,rank);
        ApplyTraining(rank,BattleRules.Active);
#else
        Kills++;

        var rank = Rank;
        for (var level = MaxRank; level > rank; level--)
        {
            if (Kills < RankKillThresholds[level])
                continue;

            rank = level;
            break;
        }

        if (rank == Rank)
            return;

        Rank = rank;
        _rankDamageBonus = RankDamageBonus[rank];
        _rankCooldownBonus = RankCooldownBonus[rank];
        ApplyWeaponForStance();
#endif
    }

    /// <summary>按当前姿态（站立 / 展开）重新套用武器数值，军衔加成也在这一步生效。</summary>
    private void ApplyWeaponForStance()
    {
        if (IsDeployed)
            ApplyDeployedWeapon();
        else
            RestoreStandingWeapon();
    }

    private void ApplyDeployedWeapon()
    {
#if NEX_BETA
        if (ApplyAbilityWeapon()) return;
#endif
        if (!(_deployedRange <= 0f))
        {
            AttackRange = _deployedRange;
            AttackDamage = _deployedDamage * _rankDamageBonus;
            AttackCooldown = MathF.Max(0.05f, _deployedCooldown * _rankCooldownBonus);
            _attackTimer = MathF.Min(_attackTimer, AttackCooldown);
        }
    }

    private void RestoreStandingWeapon()
    {
        // 飞机有两套武器：按当前挂载的那一套重算，军衔加成在 ApplyAircraftWeapon 里统一乘
        if (IsAircraft)
        {
            ApplyAircraftWeapon();
            return;
        }

        // 多功能步兵车：武器随车内步兵变化，升级时也要按当前乘客重算，不能退回车身默认值
        if (IsIfv)
        {
            RefreshIfvMode();
            return;
        }

#if NEX_BETA
        if (ApplyAbilityWeapon()) return;
#endif
        AttackRange = _baseRange;
        AttackDamage = _baseDamage * _rankDamageBonus;
        AttackCooldown = MathF.Max(0.05f, _baseCooldown * _rankCooldownBonus);
        _attackTimer = MathF.Min(_attackTimer, AttackCooldown);
    }

    /// <summary>追击时只替换路径，不重置攻击目标与状态。</summary>
    public void ChaseAlong(IReadOnlyList<(float X, float Y)> waypoints)
    {
        if (IsDead || IsDeployed || IsDeployTransactional)
        {
            return;
        }
        // 追击路线整体替换后，基于旧路线的让路/侧移状态不再有意义
        ResetTrafficState();
        _holdingPosition = false;
        _path.Clear();
        foreach (var waypoint in waypoints)
        {
            _path.Add(waypoint);
        }
        _pathIndex = 0;
    }

    /// <summary>被战斗要塞碾死：死亡动画照常播，但不留尸体或烧黑残骸。</summary>
    public bool CrushKilled { get; private set; }

    /// <summary>碾压致死入口：先记下「不留残骸」，再走正常死亡流程。</summary>
    public void CrushToDeath(IDamageable? source = null)
    {
        CrushKilled = true;
        TakeDamage(Hp,source,new DamageOrigin(DeathCause.Crush));
    }

    public void TakeDamage(float amount) => TakeDamage(amount, null);

    internal void TakeDamage(float amount, IDamageable? killer, DamageOrigin hit = default)
    {
        bool protectedFromHit = IsInvulnerable;
#if NEX_BETA
        // 已卷走的步兵和致命甩出的飞机不可恢复。接触灼伤、常规打击仍遵守无敌。
        if (ForcedWindLoss(hit.Cause))
            protectedFromHit = false;
#endif
        if (!IsDead && !protectedFromHit)
        {
            float before = Hp;
#if NEX_BETA
            if (amount > 0)
            {
                HpBeforeLastHit = Hp;
                SecondsSinceHit = 0;
            }
#endif
            Hp -= amount;
            UpdateDamageSmoke(before);

            if (!(Hp > 0f))
            {
#if NEX_BETA
                if(IsMissileBody){EndFlight();return;}
                SankOnDeck=IsDockedOnCarrier && hit.Cause==DeathCause.TransportLoss;
                RecordFatalHit(hit,killer,amount,Hp);
#endif
                Hp = 0f;
#if NEX_BETA
                CaptureDeath(killer);
#endif
                DeathVariant = (int)((Hash(Id, 7) >> 20) & 1);
                Target = null;
                IsChasing = false;
                _withinRange = false;

                if (IsAircraft)
                {
                    // 飞机先在空中失控坠毁，摔到地上才变成残骸（见 BeginCrash）
                    BeginCrash();
                }
                else if (IsVehicle)
                {
                    // 载具没有步兵那套倒地动画：直接进入残骸状态，车身保持烧黑的外观，
                    // 由世界层按残骸寿命计时后移除
#if NEX_BETA
                    // 只有一部分车留残骸：抽不中的连残骸都不留，由世界层当帧清掉
                    LeavesWreck = Hash(Id, 29) % 100 < WreckChance;
#endif
                    State = UnitState.Dead;
                    DeadTime = 0f;
                    _path.Clear();
                    _pathIndex = 0;
                    RollTurretDetach();
                }
                else
                {
#if NEX_BETA
                    State = SkipGroundBody ? UnitState.Dead : UnitState.Dying;
#else
                    State = UnitState.Dying;
#endif
                    DyingTime = 0f;
                }
#if NEX_BETA
                if (!IsCrashing && ActiveDeath != null && !LostInVortex) CompleteGroundDeath();
#endif
            }
        }
    }

    /// <summary>
    /// 飞机被击落：不会立刻变成地上的残骸，而是带着残余速度继续往前飞，
    /// 按死亡类型描述的方式失控下坠，高度归零的那一刻才真正坠地。
    /// 停在地面上的飞机没有可坠的高度，直接按普通残骸处理。
    /// </summary>
    private void BeginCrash()
    {
        State = UnitState.Dead;
        DeadTime = 0f;
        Target = null;
        IsChasing = false;
        _withinRange = false;
        IsLanding = false;
        IsManualLanded = false;
        _manualLanding = false;
        ParkedPadIndex = -1;
        _altitudeTarget = 0f;
        _path.Clear();
        _pathIndex = 0;
        IsCrashing = false;
        _crashImpactPending = false;

        // 停机坪/甲板上被打爆的飞机没有高度可掉：直接停在原地当残骸
        if (Altitude <= 0.05f)
        {
#if NEX_BETA
            // 和地面载具同一套残骸概率：停机坪上被击毁的飞机不该必定留下残骸
            LeavesWreck = Hash(Id, 29) % 100 < WreckChance;
#endif
            RollTurretDetach();
            return;
        }

        IsCrashing = true;
        _crashTime = 0f;
        _crashStartAltitude = Altitude;

        // 直升机没有机翼，滑翔不起来：只会打着转往下掉
        CrashMode = IsHelicopter
            ? CrashKind.Spiral
            : CrashKindFor(Id);

#if !NEX_BETA
        // 惯性：带着死前的速度沿机头方向冲出去，之后靠这股残余动能继续飞
        _crashLaunchSpeed = MathF.Max(Speed * 0.95f, 2.2f);
        _crashVelocityX = MathF.Cos(_bodyAngle) * _crashLaunchSpeed;
        _crashVelocityY = MathF.Sin(_bodyAngle) * _crashLaunchSpeed;

        // 各坠机方式的初始升力：滑翔还能撑一会儿，翻滚、螺旋掉得更快
        _crashLift = CrashMode switch
        {
            CrashKind.Glide => 1.05f,
            CrashKind.Roll => 0.7f,
            _ => 0.85f,
        };
        _crashSink = CrashMode switch
        {
            CrashKind.Glide => 0.55f,
            CrashKind.Roll => 1.5f,
            _ => 0.7f,
        };
#endif
        _crashWingLoss = 0f;
        _crashTornWings = 0;
        _crashWingTearPending = 0;
        _crashBankImpulse = 0f;
        CrashImpactSpeed = 0f;

        // 往哪边翻滚 / 往哪边盘旋也由编号决定，同一架飞机的坠机轨迹才能稳定复现
        _crashSpin = (Hash(Id, 43) & 1) == 0 ? 1f : -1f;
        _crashRollRate = _crashSpin * MathF.PI * 2f * 0.85f;
        _crashSpinRate = _crashSpin * (1.7f + (Hash(Id, 47) & 0xFF) / 255f * 0.7f);
#if NEX_BETA
        StartFailure();
        // 坠机一定在地上留下一具残骸：飞机数量不多，不会像载具那样把地面铺满
        LeavesWreck = true;
#endif
    }

    /// <summary>恢复耐久，不会超过上限。</summary>
    public void Heal(float amount)
    {
        if (IsDead)
            return;

        float before = Hp;
        Hp = MathF.Min(MaxHp, Hp + amount);
        UpdateDamageSmoke(before);
    }

    /// <summary>
    /// 决定这具残骸的炮塔是否被炸飞、飞向哪、落地朝哪。
    /// 全部取自编号的伪随机，同一辆车每次重跑都得到同一具残骸，无头模拟与抓帧可复现。
    /// </summary>
    private void RollTurretDetach()
    {
        TurretLaunchAngle = _turretAngle;
        TurretLandAngle = _turretAngle;

        if (!_hasTurret)
            return;

        var roll = Hash(Id, 23);
        if (roll % 100 >= TurretDetachChance)
            return;

        TurretDetached = true;

        // 抛飞方向均匀落在 32 个朝向上，落点距离在 1.2~2.3 格之间散开，
        // 炮塔不会每次都掉在同一个位置
        var direction = (int)((roll >> 8) & 0x1F);
        var angle = MathF.PI * 2f * direction / Facings;
        var spread = (float)((roll >> 16) & 0xFFFF) / 65535f;
        var distance = 1.2f + spread * 1.1f;

        TurretLandX = X + MathF.Cos(angle) * distance;
        TurretLandY = Y + MathF.Sin(angle) * distance;
        TurretLandAngle = angle;
    }

    /// <summary>逐帧推进单位状态机：死亡过渡、展开/收起、攻击、移动与待机。</summary>
    public void Update(float dt)
    {
        // 飞机的坡度由这一帧机头实际转过的角度推出来，所以要在状态机前后各取一次机头角
        var headingBefore = _bodyAngle;
#if NEX_BETA
        if(!IsVehicle)_firePoseAge+=dt;
        float altitudeBefore = Altitude;
        var flightBefore = SampleLivePose();
#endif
#if NEX_BETA
        if (IsSubmarine && !IsDead && !IsLoaded)
        {
            DiveProgress = MoveTowards(DiveProgress, DiveRequested ? 1f : 0f, dt / 2.4f);
            TickCloak(dt);
        }
        if (ScanDelay > 0f) ScanDelay = MathF.Max(0f, ScanDelay - dt);
#endif
        if (ContinuousReload)
        {
            _attackTimer = MathF.Max(0f, _attackTimer - dt);
#if NEX_BETA
            _recoveryLeft = MathF.Max(0f, _recoveryLeft - dt);
#endif
            TimeSinceShot += dt;
        }
        _hoverTranslating = false;

        // 飞机的高度按真实时间爬升/下降，和状态机无关：返航降落时即使已经转入待机也会继续降低。
        // 降落进近期间由降落逻辑单独控制高度，这里不再插手，避免两处同时降高把速度加倍。
        // 坠机过程的高度由坠机逻辑自己往下压，也不能在这里被拉回巡航高度
        if (IsAircraft && !IsLanding && !IsCrashing)
        {
            var climbRate = IsHelicopter ? HelicopterClimbRate : AircraftClimbRate;
            Altitude = MoveTowards(Altitude, _altitudeTarget, climbRate * dt);
        }

        AdvanceDamageSmoke(dt);

#if NEX_BETA
        // 保留未安装原版数据时的旧自愈；避免与世界的统一回复节拍叠加。
        if (!OriginalRecovery && SelfHealing && !IsDead && Hp > 0f && Hp < MaxHp * 0.5f)
            HealContinuously(SelfHealHpPerSecond, dt, toHalf: true);
#endif

        // 返航改道冷却按真实时间走：冷却期内飞机不再换落脚点
        if (LandingRerouteCooldown > 0f)
            LandingRerouteCooldown = MathF.Max(0f, LandingRerouteCooldown - dt);

        // 炮塔开火动画按真实时间推进：即使这一帧已经转入待机也要继续播完
        UpdateTurretAnimation(dt);

        // 幻影坦克的树形伪装：只跟随待机状态，移动 / 交战时始终保持显形
        UpdateDisguise(dt);

        // 碾压时的车身后仰：半正弦曲线只在压到目标后播一小段
        UpdateCrushImpact(dt);

        // 爆炸震出来的倾斜随时间回正；翻车的那一辆保持倒扣姿态，不再回正
        if (!IsFlipped && Tilt > 0f)
            Tilt = MathF.Max(0f, Tilt - TiltRecoverPerSecond * dt);

        switch (State)
        {
        case UnitState.Dead:
            DeadTime += dt;

            // 被击落的飞机还在空中：按抽中的坠毁方式继续失控下坠，
            // 摔到地上才算死亡流程结束（届时 DeadTime 归零，残骸从坠地开始计时）
            if (HasAirframeFailure) AdvanceFailure(dt);
            else if (IsCrashing)
                UpdateCrash(dt);
            break;
        case UnitState.Dying:
            DyingTime += dt;
            if (DyingTime >= 1.2f)
            {
                State = UnitState.Dead;
            }
            break;
        case UnitState.Deploying:
            DeployAnimTime += dt;
            if (!(DeployAnimTime < _deploySeconds))
            {
                DeployAnimTime = _deploySeconds;
                State = UnitState.Idle;
                _holdingPosition = true;
                IsDeployed = true;
#if NEX_BETA
                WakeWeapons();
#endif
                ApplyDeployedWeapon();
            }
            break;
        case UnitState.Undeploying:
            DeployAnimTime += dt;
            if (!(DeployAnimTime < 0.16f))
            {
                DeployAnimTime = 0.16f;
                State = UnitState.Idle;
                _holdingPosition = true;
                IsDeployed = false;
                RestoreStandingWeapon();
            }
            break;
        case UnitState.Attacking:
            UpdateAttacking(dt);
            break;
        case UnitState.Moving:
            UpdateMoving(dt);
            break;
        default:
            UpdateIdle(dt);
            break;
        }

        // 旋翼转速跟着降落/起飞流程走，落地后还要保持慢速再慢慢停转
        UpdateRotor(dt);
#if NEX_BETA
        float terrainPitch = IsAircraft && FlightTerrain != null ? FollowTerrain(altitudeBefore, dt) : 0;
#endif

        // 坠机时机身姿态由坠机逻辑直接给出，这里不再按转向角速度回正
        if (IsAircraft && !IsCrashing)
        {
            if (IsHelicopter)
            {
                // 直升机转弯同样压坡度：转向越快坡度越大，往哪边转就往哪边倾；
                // 原地悬停、垂直降落时不倾斜
                var hoverTurnRate = dt > 0f ? NormalizeAngle(_bodyAngle - headingBefore) / dt : 0f;
                var hoverBank = IsAirborne && _hoverTranslating
                    ? Math.Clamp(hoverTurnRate * BankGain, -_flight.BankLimit, _flight.BankLimit)
                    : 0f;

                // 真正往前飞时整机向前倾，悬停时保持水平
                var hoverPitch = _hoverTranslating ? -_flight.PitchLimit * HelicopterMovePitchFactor : 0f;

#if NEX_BETA
                hoverPitch = Math.Clamp(hoverPitch + terrainPitch * .6f, -_flight.PitchLimit, _flight.PitchLimit);
#endif
                BankAngle += (hoverBank - BankAngle) * MathF.Min(1f, BankResponse * dt);
                PitchAngle += (hoverPitch - PitchAngle) * MathF.Min(1f, PitchResponse * dt);
            }
            else
            {
                // 这一帧机头转过的角度就是转向角速度；只有真正在空中才压坡度，
                // 停在地面调整机头时保持机身水平
                var turnRate = dt > 0f ? NormalizeAngle(_bodyAngle - headingBefore) / dt : 0f;

                // 盘旋时把坡度压得更斜：同样的转向角速度下机身明显往圆心一侧倒
                var bankGain = IsOrbiting ? BankGain * OrbitBankBoost : BankGain;
                var targetBank = IsAirborne
                    ? Math.Clamp(turnRate * bankGain, -_flight.BankLimit, _flight.BankLimit)
                    : 0f;

                // 平滑跟随，避免转向刚起步/刚结束时坡度一跳
                BankAngle += (targetBank - BankAngle) * MathF.Min(1f, BankResponse * dt);

                // 俯仰：起飞/爬升抬头，降落进近压头，其它时候回正
                var climbing = Altitude < _altitudeTarget - 0.001f;
                var targetPitch = IsLanding
                    ? -_flight.PitchLimit * _flight.LandingPitch
                    : climbing
                        ? _flight.PitchLimit
                        : 0f;

#if NEX_BETA
                if (terrainPitch != 0) targetPitch = terrainPitch;
#endif
                PitchAngle += (targetPitch - PitchAngle) * MathF.Min(1f, PitchResponse * dt);
            }
        }
#if NEX_BETA
        if (IsAircraft && !IsDead && dt>0) TrackLiveMotion(flightBefore,dt);
#endif
    }

    private void UpdateIdle(float dt)
    {
        // 飞机没有步兵/载具那套待机动作：降落进近、空中盘旋、地面停靠三种情况
        if (IsAircraft)
        {
            if (IsLanding)
            {
                UpdateLanding(dt);
            }
            else if (IsAirborne)
            {
                // 直升机悬停：停在原地等指令；固定翼飞机才绕目标盘旋
                if (!IsHelicopter)
                    UpdateOrbit(dt);
            }
            else if (!IsHelicopter)
            {
                // 固定翼停在机场要统一朝停放方向；直升机保留空中的机头朝向落地
                _bodyAngle = RotateTowards(_bodyAngle, ParkedFacing,
                    ParkingTurnRate * (float)Math.PI / 180f * dt);
            }
            return;
        }

        if (IsDeployed)
        {
            return;
        }
        UpdateIdleTurret(dt);
        if (IdleVariant != 0)
        {
            IdleAnimTime += dt;
            if (IdleAnimTime >= (float)IdleFrameCount / 7f)
            {
                IdleVariant = 0;
                IdleAnimTime = 0f;
                _idleStandTime = 0f;
                _idleCycle++;
                _idleDelay = IdleDelayOf(Id, _idleCycle);
            }
        }
        else
        {
            _idleStandTime += dt;
            if (!(_idleStandTime < _idleDelay))
            {
                IdleVariant = (int)(1 + ((Hash(Id, _idleCycle) >> 16) & 1));
                IdleAnimTime = 0f;
            }
        }
    }

    /// <summary>
    /// 盘旋：用“切向 + 径向修正”的引导场飞在目标格周围的圆上。
    /// 在圆内时稍微朝外拉、在圆外时稍微朝内收，到了圆上就只剩切向，
    /// 因此从任意方向切入都不会瞬移、急转，也不会一圈圈来回摆。
    /// </summary>
    private void UpdateOrbit(float dt)
    {
        _orbiting = true;

        var radius = OrbitRadius;
        var dx = X - GoalX;
        var dy = Y - GoalY;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        float normalX;
        float normalY;
        if (distance > 0.001f)
        {
            normalX = dx / distance;
            normalY = dy / distance;
        }
        else
        {
            normalX = MathF.Cos(_bodyAngle);
            normalY = MathF.Sin(_bodyAngle);
        }

        // 选离当前机头更近的那个切线方向；一旦选定就锁定，避免正对圆心时左右反复切换
        var headingX = MathF.Cos(_bodyAngle);
        var headingY = MathF.Sin(_bodyAngle);
        var tangentX = -normalY;
        var tangentY = normalX;
        if (_orbitDirection == 0)
            _orbitDirection = headingX * tangentX + headingY * tangentY >= 0f ? 1 : -1;
        var direction = _orbitDirection;

        // 径向修正：离圆越远修正越强，贴上圆后归零
        var radialError = (radius - distance) / radius;
        var radialGain = Math.Clamp(radialError * _flight.OrbitCorrection, -1.5f, 1.5f);

        var desiredX = direction * tangentX + normalX * radialGain;
        var desiredY = direction * tangentY + normalY * radialGain;
        if (MathF.Abs(desiredX) + MathF.Abs(desiredY) > 0.0001f)
            _bodyAngle = RotateTowards(_bodyAngle, MathF.Atan2(desiredY, desiredX), BodyStepRate * dt);

        var step = Speed * dt;
        X += MathF.Cos(_bodyAngle) * step;
        Y += MathF.Sin(_bodyAngle) * step;

        AnimTime += dt;
        LoiterTime += dt;
    }

    /// <summary>
    /// 降落进近：机头对准机场中心，减速直飞；高度按剩余距离线性下降，
    /// 贴到中心时正好落地。全程沿机头方向移动，不会出现原地旋转或横移。
    /// </summary>
    private void UpdateLanding(float dt)
    {
        if (IsHelicopter)
        {
            UpdateHelicopterLanding(dt);
            return;
        }

        var dx = _landingX - X;
        var dy = _landingY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        if (distance <= LandingCompleteRadius)
        {
            X = _landingX;
            Y = _landingY;
            Altitude = 0f;
            IsLanding = false;
            LoiterTime = 0f;
            return;
        }

        var desired = MathF.Atan2(dy, dx);
        _bodyAngle = RotateTowards(_bodyAngle, desired, LandingTurnRate * (float)Math.PI / 180f * dt);

        var step = MathF.Min(Speed * LandingSpeedFactor * dt, distance);
        X += MathF.Cos(_bodyAngle) * step;
        Y += MathF.Sin(_bodyAngle) * step;

        // 高度只在进近过程中按比例下降，避免还没对准机场就先贴地
        float remaining=Math.Clamp(distance/_landingStartDistance,0f,1f);
        Altitude=_landingStartAltitude*remaining;
#if NEX_BETA
        if(IsStrikeCraft&&HomeCarrierId!=null&&BayHeight>0)Altitude+=BayHeight*(1-remaining);
#endif
        AnimTime += dt;
    }

    /// <summary>
    /// 直升机降落：可以悬停垂直下降，不必像固定翼那样沿机头方向滑行。
    /// 先在当前高度平移到机位正上方，再垂直降低高度，落地后把机头转到停放朝向。
    /// </summary>
    private void UpdateHelicopterLanding(float dt)
    {
        var dx = _landingX - X;
        var dy = _landingY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        // 水平段：朝机位慢慢平移，机头指向目标；没对准前不下降，避免擦着地面飞
        if (distance > LandingCompleteRadius)
        {
            var desired = MathF.Atan2(dy, dx);
            _bodyAngle = RotateTowards(_bodyAngle, desired, LandingTurnRate * (float)Math.PI / 180f * dt);

            var step = MathF.Min(Speed * LandingSpeedFactor * dt, distance);
            X += dx / MathF.Max(distance, 0.0001f) * step;
            Y += dy / MathF.Max(distance, 0.0001f) * step;

            Altitude = MoveTowards(Altitude, _landingStartAltitude, HelicopterClimbRate * dt);
            AnimTime += dt;
            return;
        }

        // 垂直段：已经对准机位，原地降高；手动降落用更慢的速度，落地时旋翼正好降到慢速
        X = _landingX;
        Y = _landingY;
        var descentRate = _manualLanding ? HelicopterManualLandingRate : HelicopterClimbRate;
        Altitude = MoveTowards(Altitude, 0f, descentRate * dt);

        if (Altitude <= 0.01f)
        {
            Altitude = 0f;
            IsLanding = false;
            LoiterTime = 0f;
            IsManualLanded = _manualLanding;
            _manualLanding = false;
#if NEX_BETA
            if (IsLandedArtillery) ApplyAircraftWeapon();
#endif

            // 落地后旋翼保持慢速一秒，再慢慢停转
            _rotorStopDelay = HelicopterRotorStopDelaySeconds;
            RotorSpeed = MathF.Min(RotorSpeed, _flight.HelicopterRotorSlowSpeed);
        }

        AnimTime += dt;
    }

    /// <summary>
    /// 逐帧推进坠机：保持残余速度沿机头方向往前飞，同时按坠毁方式压机头、绕长轴翻滚或螺旋盘旋，
    /// 高度沿下坠曲线掉到 0 的那一刻由 <see cref="ImpactCrash"/> 收尾。
    /// </summary>
    private void UpdateCrash(float dt)
    {
        _crashTime += dt;
        var progress = CrashProgress;

        // 机翼不是一下全没：先掉一块翼尖，再撕掉剩下的翼面。滑翔还能多撑一会儿，
        // 翻滚、螺旋掉升力快，翼面也撕得更早。每撕一块都会突然少一截升力，并让机身猛偏。
        var firstTearTime = CrashMode switch
        {
            CrashKind.Glide => 1.4f,
            CrashKind.Roll => 0.5f,
            _ => 0.8f,
        };
        var secondTearProgress = CrashMode == CrashKind.Glide ? 0.72f : 0.5f;
        if (_crashTornWings == 0 && _crashTime >= firstTearTime)
            TearWing();
        else if (_crashTornWings == 1 && progress >= secondTearProgress)
            TearWing();

        switch (CrashMode)
        {
        case CrashKind.Glide:
            // 惯性滑翔：航向基本不变，只被撕裂的机翼带得轻轻摆
            _bodyAngle += MathF.Sin(_crashTime * 1.9f) * 0.45f * dt;
            BankAngle = _crashBankImpulse
                + MathF.Sin(_crashTime * 1.4f) * MaxBankAngle * 0.2f;
            break;

        case CrashKind.Roll:
            // 机体绕长轴翻滚，航向几乎不动：水平速度靠惯性继续往前冲
            CrashRoll += _crashRollRate * (0.55f + 1.1f * _crashWingLoss + 0.5f * progress) * dt;
            BankAngle = 0f;
            _bodyAngle += _crashSpin * (0.08f + 0.12f * _crashWingLoss) * dt;
            break;

        default:
            // 螺旋：机头越转越快，速度矢量被残余升力慢慢带成圆弧
            _bodyAngle += _crashSpinRate * (0.55f + 0.8f * progress) * dt;
            BankAngle = -_crashSpin * MaxBankAngle * (0.7f + 0.3f * (1f - _crashWingLoss));
            break;
        }

        // 单侧机翼撕裂后机身会一直往坏掉的那边歪，升力越少越扶不回来
        if (CrashMode != CrashKind.Spiral && _crashTornWings > 0)
            _crashBankImpulse = MoveTowards(_crashBankImpulse,
                -_crashSpin * MaxBankAngle * 0.55f * _crashWingLoss, 0.8f * dt);

        // 速度矢量：还有升力时能跟着机头慢慢转弯，翼面撕光后就只剩惯性走直线
        var speed = MathF.Sqrt(_crashVelocityX * _crashVelocityX + _crashVelocityY * _crashVelocityY);
        var velocityAngle = MathF.Atan2(_crashVelocityY, _crashVelocityX);
        var turnGain = CrashMode switch
        {
            CrashKind.Spiral => 1.05f,
            CrashKind.Glide => 0.18f,
            _ => 0.06f,
        };
        var maxTurn = turnGain * (1f - _crashWingLoss) * 1.2f * dt;
        velocityAngle = RotateTowards(velocityAngle, _bodyAngle, maxTurn);

        // 升力同时受速度与机翼损坏影响：速度掉下去、翼面撕掉，抬不住就沉得更快
        var speedFactor = Math.Clamp(speed / MathF.Max(1.5f, _crashLaunchSpeed), 0f, 1f);
        var wingPenalty = CrashMode == CrashKind.Glide ? 0.4f : 0.6f;
        var wingFactor = 1f - wingPenalty * _crashWingLoss;
        var lift = _crashLift * wingFactor * (0.3f + 0.7f * speedFactor);
        var stall = 1f - Math.Clamp(lift, 0f, 1f);
        _crashSink = MoveTowards(_crashSink, 0.45f + stall * stall * 7f,
            (1.4f + 3.2f * stall) * dt);

        // 空气阻力：滑翔保速最久；打滚、螺旋和翼面破损都会让速度掉得更快
        var drag = CrashMode switch
        {
            CrashKind.Glide => 0.1f,
            CrashKind.Roll => 0.42f,
            _ => 0.28f,
        } + _crashWingLoss * 0.65f;
        speed = MathF.Max(0.6f, speed * (1f - Math.Clamp(drag * dt, 0f, 1f)));
        _crashVelocityX = MathF.Cos(velocityAngle) * speed;
        _crashVelocityY = MathF.Sin(velocityAngle) * speed;

        // 惯性位移：水平方向按残余速度自己滑，垂直方向按下沉率掉高
        X += _crashVelocityX * dt;
        Y += _crashVelocityY * dt;
        Altitude -= _crashSink * dt;

        // 机头俯角由实际飞行轨迹决定：水平速度越慢、下沉越快，机头压得越狠
        PitchAngle = -Math.Clamp(MathF.Atan2(_crashSink, MathF.Max(0.8f, speed)), 0f, MaxPitchAngle);

        if (Altitude <= 0f)
        {
            CrashImpactSpeed = speed;
            ImpactCrash();
        }
    }

    /// <summary>撕掉一块翼面：损失升力、机身往撕裂一侧偏，并给世界层记一次抛碎片事件。</summary>
    private void TearWing()
    {
        _crashTornWings++;
        _crashWingLoss = Math.Clamp(_crashTornWings / 2f, 0f, 1f);
        _crashWingTearPending++;
        _crashLift *= 0.8f;

        // 单侧翼面没了会突然掉高度，并向失去升力的一侧滚转，机头也被拽偏
        _bodyAngle += -_crashSpin * (0.08f + 0.1f * _crashTornWings);
        _crashBankImpulse += -_crashSpin * MaxBankAngle * 0.22f;
    }

    /// <summary>
    /// 坠地：高度归零、结束坠机过程，残骸从这一刻开始计时。
    /// 爆炸由世界层在摔落点补上——命中时飞机还在天上，不能在命中点提前炸开。
    /// </summary>
    private void ImpactCrash()
    {
        IsCrashing = false;
        Altitude = 0f;
        BankAngle = 0f;
        PitchAngle = 0f;
        CrashRoll = 0f;
        _crashBankImpulse = 0f;
        DeadTime = 0f;
        _crashImpactPending = true;
    }

    /// <summary>
    /// 待机观察（仿 RA3）：炮塔走走停停地转头张望——转到一个方向后停两三秒，
    /// 再换一个方向，偶尔回正；视野里出现敌人时优先盯住威胁方向。
    /// </summary>
    private void UpdateIdleTurret(float dt)
    {
        if (!_hasTurret || TurretDetached)
            return;

        var target = _hasThreat
            ? MathF.Atan2(_threatY - Y, _threatX - X)
            : NextWatchAngle(dt);

        // 观察时按 ini 配置的待机转速慢慢转，不会像战斗中那样急着指向目标
        _turretAngle = RotateTowards(_turretAngle, target, _idleTurretStepRate * dt);
    }

    /// <summary>观察节奏：停 2~3.5 秒，然后挑下一个方向；三分之一概率回正。</summary>
    private float NextWatchAngle(float dt)
    {
        if (_watchHoldLeft > 0f)
        {
            _watchHoldLeft -= dt;
            return _watchAngle;
        }

        _watchCycle++;
        if (Hash(Id, _watchCycle) % 3 == 0)
        {
            _watchAngle = _bodyAngle;
        }
        else
        {
            var roll = (Hash(Id, _watchCycle + 7919) & 0xFFFF) / 65535f;
            _watchAngle = _bodyAngle + (roll - 0.5f) * 2f * IdleWatchArc;
        }

        _watchHoldLeft = 2f + (Hash(Id, _watchCycle + 104729) & 0xFFFF) / 65535f * 1.5f;
        return _watchAngle;
    }

    /// <summary>世界层每帧喂入待机时该盯住的威胁位置。</summary>
    public void SetIdleThreat(float x, float y)
    {
        _hasThreat = true;
        _threatX = x;
        _threatY = y;
    }

    /// <summary>威胁消失后回到自主观察。</summary>
    public void ClearIdleThreat() => _hasThreat = false;

    private void StopIdleAnimation()
    {
        IdleVariant = 0;
        IdleAnimTime = 0f;
        _idleStandTime = 0f;
        _watchHoldLeft = 0f;
        _watchAngle = _bodyAngle;
    }

    private static float IdleDelayOf(int id, int cycle)
    {
        float num = (float)(Hash(id, cycle) & 0xFFFF) / 65535f;
        return 3f + num * 5f;
    }

    private static uint Hash(int id, int cycle)
    {
        uint num = (uint)((int)(id * 2654435761u) ^ (int)(cycle * 2246822507u));
        num ^= num >> 13;
        num *= 668265263;
        return num ^ (num >> 15);
    }

    /// <summary>
    /// 攻击状态：炮塔先转向目标；进入射程后原地开火（射程带 0.6 格迟滞，
    /// 避免在边界上反复进出），未进入射程且会移动的单位则追击。
    /// </summary>
    private void UpdateAttacking(float dt)
    {
        IDamageable? target = Target;
        if (target == null || target.IsDead || target is Unit { IsSubmerged: true } && !CanHitSubmarines)
        {
            CancelAttack();
            _path.Clear();
            _pathIndex = 0;
            _holdingPosition = true;
            return;
        }
        float num = target.CenterX - X;
        float num2 = target.CenterY - Y;
        float num3 = MathF.Sqrt(num * num + num2 * num2);
        float num4 = MathF.Atan2(num2, num);
        _turretAngle = RotateTowards(_turretAngle, num4, _turretStepRate * dt);

        // C4 单位攻击建筑要贴到楼边，而不是站在武器的常规射程外开枪；
        // 打飞机时改用对空副武器的射程（高炮比主炮打得远）
#if NEX_BETA
        var attackRange = HasC4 && target is Structure ? AbilityRules.General.Number("ContactRange",1.2f) : RangeAgainst(target);
        if (Ability!=null && target is Structure building && (IsInfiltrator || CanRepairBuilding ||
            building.Owner==Owner && Ability.Text("OccupyWeapon")!=null)) attackRange=0;
#else
        var attackRange = HasC4 && target is Structure ? 1.2f : AttackRange;
#endif
#if NEX_BETA
        // 非建筑的接触距离就是上面的中心距离。只有建筑需要检查是否改用占地边缘。
        var engagementDistance = target is Structure &&
            (_currentWeapon?.Suicide == true || HeadingForService(target) || UsesContactRange(target))
            ? ContactDistance(target) : num3;
        // 固定火力点和原地警戒不能追，越界时释放锁定，让下一轮索敌可选择其他目标。
        if((IsDeployed || _stayOnGuard) && (engagementDistance>attackRange ||
            MinimumAgainst(target)>0 && ContactDistance(target)<MinimumAgainst(target)))
        {
            CancelAttack();
            return;
        }
        if (ContinuousReload)
            _withinRange = KeepRange(engagementDistance, attackRange, dt);
        else
#endif
        if (_withinRange)
        {
            if (num3 > attackRange + 0.6f)
            {
                _withinRange = false;
            }
        }
        else if (num3 <= attackRange)
        {
            _withinRange = true;
        }

        // 冲锋碾压（战斗要塞）：对敌方地面单位（步兵与载具）也不停在射程边缘，
        // 目标还活着就一直贴上去，压到它脚下由世界层结算碾压
#if NEX_BETA
        if (RamsTargets && target is Unit ramTarget && CanCrush(ramTarget))
#else
        if (RamsTargets && target is Unit { IsAircraft: false, IsNaval: false })
#endif
        {
            _withinRange = false;
        }
        if (!_withinRange)
        {
#if NEX_BETA
            // 原地架炮不能以飞行速度贴地追击。移动/起飞指令会恢复飞行武器。
            if (IsLandedArtillery || _stayOnGuard) { CancelAttack(); return; }
#endif
            if (IsDeployed)
            {
                IsChasing = false;
                return;
            }
#if NEX_BETA
            if(!IsVehicle)
            {
                _firePoseAge=float.PositiveInfinity;
                _shotReleased=true;
            }
#endif
            IsChasing = true;

            // 直升机追击：像固定翼一样边前进边用很小的转弯半径修机头，
            // 轨迹是一段贴得很紧的小圆弧；不受地面单位阻挡
            if (IsHelicopter)
            {
                _bodyAngle = RotateTowards(_bodyAngle, num4, BodyStepRate * dt);

                var hoverStep = Speed * dt;
                X += MathF.Cos(_bodyAngle) * hoverStep;
                Y += MathF.Sin(_bodyAngle) * hoverStep;
                _hoverTranslating = true;
                AnimTime += dt;
                return;
            }

            // 飞机追击同样只能沿机头方向飞：先转出弧线，再飞向目标
            if (IsAircraft)
            {
                // 刚投完弹的脱离段：就算已经飞出射程也不许立刻掉头，先直着飞出去
                if (UpdateBombRunEscape(dt))
                    return;

                _bodyAngle = RotateTowards(_bodyAngle, num4, BodyStepRate * dt);
                var flightStep = Speed * dt;
                X += MathF.Cos(_bodyAngle) * flightStep;
                Y += MathF.Sin(_bodyAngle) * flightStep;
                AnimTime += dt;
                return;
            }

            float num5 = Speed * dt * (_usesMotionRules ? 1f : 1.2f);
#if NEX_BETA
            if (!IsVehicle)
            {
                var (goalX, goalY) = HasRemainingPath ? _path[_pathIndex] : (target.CenterX, target.CenterY);
                if (WalkInfantry(goalX, goalY, num5, dt) && HasRemainingPath)
                    _pathIndex++;
                return;
            }
#endif
            if (_pathIndex < _path.Count)
            {
                float item = _path[_pathIndex].X;
                float item2 = _path[_pathIndex].Y;
                float num6 = item - X;
                float num7 = item2 - Y;
                float num8 = MathF.Sqrt(num6 * num6 + num7 * num7);
                float num9 = MathF.Atan2(num7, num6);
                _bodyAngle = RotateTowards(_bodyAngle, num9, BodyStepRate * dt);
                if (!TurnsWhileMoving && !IsAligned(num9))
                {
                    return;
                }
                float num10 = MathF.Min(num5, num8);
                if (!(num10 > 0f))
                {
                    return;
                }

                // 追击同样要记账：被友军顶住时不能原地不动，否则一群追兵会永久卡成一列
                if (ProbeBlocked(num6 / num8 * num10, num7 / num8 * num10, out var pathBlocker))
                {
                    RecordBlocked(pathBlocker, dt);
                    return;
                }

                RecordFree(dt);
                AnimTime += dt;
                if (num8 <= num5)
                {
                    X = item;
                    Y = item2;
                    _pathIndex++;
                }
                else
                {
                    X += num6 / num8 * num5;
                    Y += num7 / num8 * num5;
                }
                return;
            }
            _bodyAngle = RotateTowards(_bodyAngle, num4, BodyStepRate * dt);
            if (!TurnsWhileMoving && !IsAligned(num4))
            {
                return;
            }
            float num11 = MathF.Min(num5, num3);
            if (!(num11 > 0f))
            {
                return;
            }

            if (ProbeBlocked(num / num3 * num11, num2 / num3 * num11, out var chaseBlocker))
            {
                RecordBlocked(chaseBlocker, dt);
                return;
            }

            RecordFree(dt);
            AnimTime += dt;
            if (num5 < num3)
            {
                X += num / num3 * num5;
                Y += num2 / num3 * num5;
            }
        }
        else
        {
            IsChasing = false;
            _path.Clear();
            _pathIndex = 0;

            // 直升机悬停开火：机头转向目标，但位置钉在空中不动
            if (IsHelicopter)
            {
                _bodyAngle = RotateTowards(_bodyAngle, num4, BodyStepRate * dt);
            }
            else if (IsAircraft)
            {
                // 固定翼飞机不在目标上方悬停：保持平飞掠过目标投弹，投完继续往前飞一段再拉回来
                if (!UpdateAircraftBombingPass(dt, num4))
                    return;
            }
            else if (!_hasTurret || MustFaceTarget)
            {
                // 没有可转炮塔、或必须船头瞄准的单位（驱逐舰）：原地把船体/车体转向目标
                _bodyAngle = RotateTowards(_bodyAngle, num4, BodyStepRate * dt);
            }

            // 当前武器打空：先自动换另一类弹药；两类都空了才停火，等世界层召回机场装填
            if (IsAircraft && SelectedAmmo <= 0)
            {
                AutoSwitchWeapon();
                if (SelectedAmmo <= 0)
                    return;

                // 换上的武器打不了眼前这个目标（例如炸弹投完只能用对空导弹打地面目标）：
                // 结束这次攻击，飞机转入待机 / 自动索敌
                if (!CanEngage(WeaponKind, target))
                {
                    CancelAttack();
                    return;
                }
            }

            // 没有炮塔、但必须船头对准才能开火的单位（驱逐舰主炮）：
            // 船体还没转到攻击方向就先不开炮，避免侧着船身凭空射出炮弹
            if (MustFaceTarget && !IsAircraft
                && MathF.Abs(NormalizeAngle(num4 - _bodyAngle)) > FaceTargetTolerance)
            {
                AttackAnimTime = 0f;
                return;
            }

#if NEX_BETA
            // 离开射程后先保持目标和朝向，迟滞区内不额外延长武器射程。
            if (ContinuousReload && engagementDistance > attackRange) return;
#endif
#if NEX_BETA
            if (HeadingForService(target) || IsRadiationSource || CanDisarm || target is Structure coil && IsCharging(coil)) return;
            if (Ability!=null && (RepairsVehicles || HasStrikeGroup || Erases || IsMindController || IsInfiltrator ||
                HasC4 && target is Structure || target is Unit victim && Demolishes(victim) ||
                target is Structure home && home.Owner==Owner && Ability.Text("OccupyWeapon")!=null)) return;
#endif
            UpdateWeaponCycle(target, num4, dt);
        }
    }

    private void UpdateWeaponCycle(IDamageable target, float bearing, float dt)
    {
#if NEX_BETA
        if (MinimumAgainst(target) is > 0f and var min && ContactDistance(target) < min) return;
#endif
        if (!ContinuousReload)
            _attackTimer -= dt;
#if NEX_BETA
        else if (_hasTurret)
        {
            // 炮塔进入射界才允许开火，制导弹药的允许误差较大。
            var tolerance = ProjectileAgainst(target)?.Homing == true ? MathF.PI / 8f : MathF.PI / 16f;
            if (MathF.Abs(NormalizeAngle(bearing - _turretAngle)) > tolerance)
                return;
        }
        if (_recoveryLeft > 0f || SpawnPool is {Missile:true} rack && !rack.CanOrder(this)) return;
#endif
        // 炮塔动画没播完就不能准备下一次攻击：必须等回到静态炮塔（第一帧）才放行
        if (_attackTimer <= 0f && !IsPlayingTurretAnimation && (!ContinuousReload || _shotReleased))
        {
#if NEX_BETA
            // 打飞机时按对空副武器的射击间隔装填，落地目标仍用主炮节奏
            if (!ContinuousReload || _shotReleaseTime == 0f)
                _attackTimer = CooldownAgainst(target);
#else
            _attackTimer = AttackCooldown;
#endif
            AttackAnimTime = 0f;
#if NEX_BETA
            if(!IsVehicle)_firePoseAge=0;
#endif
            _shotReleased = false;

            // 固定翼飞机投弹后进入脱离段：这一发之后先直飞出去，不马上掉头。
            // 总脱离距离约 3 格：至少要覆盖「投弹点到目标的距离 + 0.3 格」，
            // 保证刚好从目标头顶擦过去就转弯，而不是飞得太远
            if (IsAircraft && !IsHelicopter)
            {
                var releaseDx = target.CenterX - X;
                var releaseDy = target.CenterY - Y;
                var releaseDistance = MathF.Sqrt(releaseDx * releaseDx + releaseDy * releaseDy);
                // 投弹航路本帧已前进了一步。剩余距离仍要足以越过目标。
                var flown = _usesMotionRules ? Speed * dt : 0f;
                _bombRunRemaining = MathF.Max(_aircraftBombRunDistance - flown, releaseDistance + 0.3f);
            }

            // 双管齐射：每次攻击重新抽一次先后顺序，炮管后坐动画据此错开
            if (SalvoCount > 1)
                SalvoFirst = Random.Shared.Next(SalvoCount);
        }
        AttackAnimTime += dt;
        if (!ContinuousReload)
            TimeSinceShot += dt;
        if (!_shotReleased && AttackAnimTime >= _shotReleaseTime)
        {
            _shotReleased = true;
            TimeSinceShot = 0f;
            _pendingShot = target;
#if NEX_BETA
            WakeWeapons();
            PendingWeapon = UsesAntiAirWeapon(target) ? AntiAirName : null;
            if (IsAircraft && Ability!=null)
                PendingWeapon = IsStrikeCraft || IsLandedArtillery ? WeaponName :
                    WeaponKind==AircraftWeaponKind.Air ? RankedWeapon("Secondary","EliteSecondary") ?? UnitRules.Get(Type)?.SecondaryWeapon :
                    target is Unit {IsVehicle:true} && Ability.Strike!=null
                        ? (Elite ? Ability.Text("EliteStrike") : null) ?? Ability.Strike :
                    (Elite ? Ability.Text("ElitePrimary") : null) ?? UnitRules.Get(Type)?.PrimaryWeapon;
            if (ContinuousReload && _shotReleaseTime > 0f)
                _attackTimer = MathF.Max(0f, CooldownAgainst(target) - _shotReleaseTime);
            _recoveryLeft = _recovery;
#endif

            // 开火后播放炮塔动画（光棱坦克的蓄能变形），播完前不能再次开火
            BeginTurretAnimation();

            // 飞机每打一发只扣当前武器的弹药；扣空后立刻自动挂上另一类
            if (IsAircraft && SelectedAmmo > 0)
            {
                ConsumeSelectedAmmo();
                AutoSwitchWeapon();

                // 换上的武器打不了当前目标就结束这次攻击（例如炸弹投完转成对空）
                if (SelectedAmmo > 0 && !CanEngage(WeaponKind, target))
                    CancelAttack();
            }
        }
    }

    /// <summary>飞机到达路径点的判定半径（格）：进圈就交给盘旋逻辑。</summary>
    private const float DefaultAircraftArriveRadius = 1.2f;

    /// <summary>投弹后继续平飞的脱离距离（格）：飞够这段才允许拉回来转向。</summary>
    private const float DefaultAircraftBombRunDistance = 3.2f;

    /// <summary>允许投弹的机头对准锥角（弧度，约 26°）：目标要大致在机头正前方。</summary>
    private const float DefaultAircraftBombReleaseCone = 0.45f;

    // 逐机型的飞行参数：默认值等于上面三个常量，ini 里写了就按 ini 走
    private float _aircraftArriveRadius = DefaultAircraftArriveRadius;
    private float _aircraftBombRunDistance = DefaultAircraftBombRunDistance;
    private float _aircraftBombReleaseCone = DefaultAircraftBombReleaseCone;

    /// <summary>没目标/弹尽时在空中盘旋多久才返航（秒）。</summary>
    public float LoiterSeconds { get; private set; } = 8f;

    /// <summary>按机型配置飞机的盘旋、投弹与返航手感（来自 rulesmd / artmd 的本地键）。</summary>
    public void ConfigureAircraftFlight(
        float arriveRadius, float bombRunDistance, float bombReleaseCone, float loiterSeconds)
    {
        _aircraftArriveRadius = arriveRadius > 0f ? arriveRadius : DefaultAircraftArriveRadius;
        _aircraftBombRunDistance = bombRunDistance >= 0f ? bombRunDistance : DefaultAircraftBombRunDistance;
        _aircraftBombReleaseCone = bombReleaseCone > 0f ? bombReleaseCone : DefaultAircraftBombReleaseCone;
        LoiterSeconds = loiterSeconds >= 0f ? loiterSeconds : 8f;
    }

    /// <summary>
    /// 飞机的投弹航路：一直沿机头方向平飞，不悬停。机头对准目标锥角内才投弹，
    /// 返回 true 表示这一帧可以走通用开火流程。
    /// </summary>
    private bool UpdateAircraftBombingPass(float dt, float targetBearing)
    {
        // 脱离段还没飞完：不转向，直着飞
        if (UpdateBombRunEscape(dt))
            return false;

        _bodyAngle = RotateTowards(_bodyAngle, targetBearing, BodyStepRate * dt);

        var step = Speed * dt;
        X += MathF.Cos(_bodyAngle) * step;
        Y += MathF.Sin(_bodyAngle) * step;
        AnimTime += dt;

        // 只有目标落在机头前方的锥角里才投弹：读作「掠过目标上方投弹」，
        // 而不是原地停住、机头随便一歪就把炸弹扔下去
        return MathF.Abs(NormalizeAngle(targetBearing - _bodyAngle)) <= _aircraftBombReleaseCone;
    }

    /// <summary>投弹后的脱离段还没飞完：这段里保持直线，不转向、不掉头。</summary>
    public bool IsBombingEscape => _bombRunRemaining > 0f;

    /// <summary>
    /// 放弃当前攻击目标（弹尽返航时用）：不再追击、不再开火，交给返航逻辑接管。
    /// 只清战斗状态，不动移动状态，避免把正在执行的返航航线一起清掉。
    /// </summary>
    public void CancelAttack()
    {
        if (State != UnitState.Attacking)
            return;

        Target = null;
        IsChasing = false;
        _withinRange = false;
        _bombRunRemaining = 0f;
        AttackAnimTime = 0f;
#if NEX_BETA
        _firePoseAge=float.PositiveInfinity;
        _stayOnGuard=false;
        _outsideRange=0;
        _shotReleased=true;
#endif
        State = UnitState.Idle;
    }

    /// <summary>
    /// 投弹后的脱离平飞：保持机头方向直飞，把剩余脱离距离走完。
    /// 返回 true 表示这一帧由脱离段接管，调用方不要再转向。
    /// </summary>
    private bool UpdateBombRunEscape(float dt)
    {
        if (_bombRunRemaining <= 0f)
            return false;

        var step = _usesMotionRules ? MathF.Min(Speed * dt, _bombRunRemaining) : Speed * dt;
        X += MathF.Cos(_bodyAngle) * step;
        Y += MathF.Sin(_bodyAngle) * step;
        AnimTime += dt;
        _bombRunRemaining -= step;
        return true;
    }

    /// <summary>飞机当前速度下的最小转弯半径（格）。</summary>
    public float TurnRadius =>
        BodyStepRate > 0f && BodyStepRate < float.MaxValue ? Speed / BodyStepRate : 0f;

    /// <summary>
    /// 固定翼飞机的飞行：机身始终沿当前机头方向前进，只能按转向速度慢慢调整机头，
    /// 因此想掉头就必须先划出一个转弯半径，不会原地旋转或横着平移。
    /// </summary>
    private void UpdateFlight(float dt)
    {
        var dx = TargetX - X;
        var dy = TargetY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        // 到达判定要明显大于最小转弯半径：飞机提前开始拐弯切入盘旋，
        // 否则目标点太近时只能在最后一刻急转，会向外甩出很大一圈
        var arriveRadius = MathF.Max(_aircraftArriveRadius, TurnRadius * _flight.ArrivalFactor);

        // 到达目标格附近就转入盘旋；同一帧直接接着盘旋，避免停顿一帧
        if (distance <= arriveRadius)
        {
            AdvanceWaypoint();
            if (State == UnitState.Idle)
                UpdateOrbit(dt);
            return;
        }

        var desired = MathF.Atan2(dy, dx);
        _bodyAngle = RotateTowards(_bodyAngle, desired, BodyStepRate * dt);

        var step = Speed * dt;
        X += MathF.Cos(_bodyAngle) * step;
        Y += MathF.Sin(_bodyAngle) * step;
        AnimTime += dt;
    }

    /// <summary>
    /// 直升机悬停移动：像固定翼一样始终沿机头方向前进，但转弯半径很小，
    /// 因此会绕着一个小圆把机头切到目标方向，再直线飞过去；抵达后停在原地悬停。
    /// </summary>
    private void UpdateHoverFlight(float dt)
    {
        var dx = TargetX - X;
        var dy = TargetY - Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);

        if (distance <= HelicopterArriveRadius)
        {
            X = TargetX;
            Y = TargetY;
            AdvanceWaypoint();
            return;
        }

        var desired = MathF.Atan2(dy, dx);

        // 进入末段收敛圈：不再绕圆弧，直接对准落点缓慢平移，避免绕着目标点打转
        var captureRadius = MathF.Max(HelicopterArriveRadius, TurnRadius * _flight.CaptureFactor);
        if (distance <= captureRadius)
        {
            _bodyAngle = RotateTowards(_bodyAngle, desired, BodyStepRate * dt);

            var finalStep = MathF.Min(Speed * _flight.ApproachFactor * dt, distance);
            X += dx / distance * finalStep;
            Y += dy / distance * finalStep;
            _hoverTranslating = finalStep > 0.001f;
            AnimTime += dt;

            if (distance - finalStep <= HelicopterArriveRadius)
            {
                X = TargetX;
                Y = TargetY;
                AdvanceWaypoint();
            }

            return;
        }

        // 远处：一边前进一边按小转弯半径修正机头，轨迹会自然形成一段小圆弧
        _bodyAngle = RotateTowards(_bodyAngle, desired, BodyStepRate * dt);

        var step = Speed * dt;
        X += MathF.Cos(_bodyAngle) * step;
        Y += MathF.Sin(_bodyAngle) * step;
        _hoverTranslating = true;
        AnimTime += dt;
    }

    /// <summary>直升机到达目标点的判定半径（格）：进圈就直接停在原地。</summary>
    private float HelicopterArriveRadius => _flight.HelicopterArriveRadius;

    private void CheckMoveProgress(float dt)
    {
        // 净位移检查：体积分离可能把刚迈出去的步子又推回原处，单看「有没有撞到人」
        // 发现不了这种原地打转，只能比较这一帧之前实际挪了多远
        var progressed = MathF.Abs(X - _progressX) + MathF.Abs(Y - _progressY);
        _progressX = X;
        _progressY = Y;
        // 高刷新率下单帧位移可能小于 0.02 格，按预期步长缩小阈值。
        if (progressed < (_usesMotionRules ? MathF.Min(0.02f, Speed * dt * 0.5f) : 0.02f))
        {
            _noProgressTime += dt;
            if (_noProgressTime >= NoProgressDetourDelay)
            {
                NeedsDetour = true;

                // 侧移的目标格被后来的单位占住了，侧移永远走不到：先退出侧移状态停住，
                // 让世界层按当前站位重新规划绕行路线，否则会一直顶着对方原地踏步
                _sidestepping = false;
            }
        }
        else
        {
            _noProgressTime = 0f;
        }
    }

#if NEX_BETA
    // 地图 +X 投影到右下（SHP 第 5 面），世界角每增加 45°，SHP 面号减一。
    public int InfantryWalkFacing => (5 - FacingOf(_bodyAngle, 8)) & 7;

    // 中途改令、让路和追击可能从非格心出发。先沿对角线消去较短轴，
    // 再沿剩余轴走到精确落点。每次更新最多走一段，拐角不插值成斜切。
    internal static (float X, float Y) InfantryLegEnd(float x, float y, float goalX, float goalY)
    {
        float dx = goalX - x, dy = goalY - y;
        float ax = MathF.Abs(dx), ay = MathF.Abs(dy);
        if (dx == 0 || dy == 0 || ax == ay) return (goalX, goalY);
        return ax < ay ? (goalX, y + MathF.CopySign(ax, dy))
                       : (x + MathF.CopySign(ay, dx), goalY);
    }

    private bool WalkInfantry(float goalX, float goalY, float budget, float dt)
    {
        if (X == goalX && Y == goalY) return true;
        if (budget <= 0f) return false;

        var end = InfantryLegEnd(X, Y, goalX, goalY);
        float dx = end.X - X, dy = end.Y - Y;
        int sx = Math.Sign(dx), sy = Math.Sign(dy);
        _bodyAngle = MathF.Atan2(sy, sx);
        if (!IsChasing) AimOnMove(dt);

        // 斜走每轴分摊步长，保持横、竖、斜向的实际速度相同。
        float step = sx != 0 && sy != 0 ? budget / MathF.Sqrt(2f) : budget;
        float nextX = MathF.Abs(dx) <= step ? end.X : X + sx * step;
        float nextY = MathF.Abs(dy) <= step ? end.Y : Y + sy * step;
        if (TerrainProbe != null && !TerrainProbe.ClearFrom(this, X, Y, nextX, nextY))
        {
            RecordBlocked(null, dt);
            return false;
        }
        if (ProbeBlocked(nextX - X, nextY - Y, out var blocker))
        {
            if (!IsChasing && blocker is { IsTrafficMoving: false } && _pathIndex + 1 >= _path.Count)
            {
                float gx = GoalX - X, gy = GoalY - Y;
                if (gx * gx + gy * gy <= ArriveRadius * ArriveRadius) return true;
            }
            RecordBlocked(blocker, dt);
            return false;
        }
        RecordFree(dt);
        AnimTime += dt;
        X = nextX;
        Y = nextY;
        return X == goalX && Y == goalY;
    }
#endif

    /// <summary>
    /// 沿当前航点移动。被同伴挡住时就停下：对方优先级更高则先让路（停、侧移、再绕行），
    /// 否则持续被挡后请求世界层绕开障碍重新寻路；绝不硬挤对方。
    /// </summary>
    private void UpdateMoving(float dt)
    {
        // 飞机按机头方向飞行：转向和位移绑定在一起，不能一边平移一边转；
        // 直升机悬停移动，可以任意方向平移，机头单独转向目标方向
        if (IsAircraft)
        {
            if (IsHelicopter)
                UpdateHoverFlight(dt);
            else
                UpdateFlight(dt);

            return;
        }

#if NEX_BETA
        if (!IsVehicle)
        {
            CheckMoveProgress(dt);
            if (WalkInfantry(TargetX, TargetY, MathF.Min(Speed, ColumnSpeed) * dt, dt))
                AdvanceWaypoint();
            return;
        }
#endif
        float num = TargetX - X;
        float num2 = TargetY - Y;
        float num3 = MathF.Sqrt(num * num + num2 * num2);
        if (num3 <= 0.01f)
        {
            X = TargetX;
            Y = TargetY;
            AdvanceWaypoint();
            return;
        }
#if NEX_BETA
        float num4 = MathF.Atan2(num2, num);
        var heading = DriveHeading(num4, num3, dt);
        AimOnMove(dt);
        if (float.IsNaN(heading)) return;
#else
        float num4 = MathF.Atan2(num2, num);
        _bodyAngle = RotateTowards(_bodyAngle, num4, BodyStepRate * dt);
        _turretAngle = RotateTowards(_turretAngle, _bodyAngle, _turretStepRate * dt);

        // 被同伴挡住时也是先转身再起步：让路的侧移同样要车头对准目标格之后才开始挪，
        // 不允许一边平移一边旋转，看上去才不会像横着滑出去；
        // 悬浮机器人开了 TurnWhileMoving，转向和移动同时进行，走弧线
        if (!TurnsWhileMoving && !IsAligned(num4))
        {
            return;
        }

#endif
        CheckMoveProgress(dt);

#if NEX_BETA
        float num5 = MathF.Min(MathF.Min(Speed, ColumnSpeed) * dt, num3);
#else
        float num5 = MathF.Min(Speed * dt, num3);
#endif
        if (num5 <= 0f)
            return;

        var stepX = num / num3 * num5;
        var stepY = num2 / num3 * num5;
#if NEX_BETA
        // 弧线不能切过地形或使余下直线穿墙。最后一步始终落到精确的航点。
        if (heading != num4 && num3 > MathF.Max(0.25f, num5 * 2))
        {
            var arcX = MathF.Cos(heading) * num5;
            var arcY = MathF.Sin(heading) * num5;
            if (SafeArc(X + arcX, Y + arcY))
                (stepX, stepY) = (arcX, arcY);
        }
#endif

        // 侧移（让路）同样要按体积判定：已经贴着挡路者时，朝「把重叠变浅」的方向仍然允许走，
        // 但侧移落点若被后来的单位占住就不能再压过去，否则又会绕回「顶开别人」的老路
        Unit? blocker = null;
        var blocked = ProbeBlocked(stepX, stepY, out blocker);

        if (!blocked)
        {
            RecordFree(dt);
            AnimTime += dt;
            if (num5 >= num3)
            {
                X = TargetX;
                Y = TargetY;
                AdvanceWaypoint();
            }
            else
            {
                X += stepX;
                Y += stepY;
            }
            return;
        }

        // 已经走到最后一个航点、却被一个不会让路的单位顶住：目的地那一格被人占着，
        // 停在它旁边就算到位，否则会一直围着这个进不去的格子打转
        if (blocker is not null && !blocker.IsTrafficMoving && _pathIndex + 1 >= _path.Count)
        {
            var goalDx = GoalX - X;
            var goalDy = GoalY - Y;
            if (goalDx * goalDx + goalDy * goalDy <= ArriveRadius * ArriveRadius
#if NEX_BETA
                && Yielding == null
#endif
                )
            {
                AdvanceWaypoint();
                return;
            }
        }

        RecordBlocked(blocker, dt);
    }

    /// <summary>
    /// 记录一次被同伴挡住：累计被挡时间，按交通优先级请求侧移让路或绕行重算。
    /// 移动与追击共用同一套计数，保证挤在一起的单位不会因为状态不同而永久僵住。
    /// </summary>
    private void RecordBlocked(Unit? blocker, float dt)
    {
        _blocker = blocker;
        if (blocker != null) WakeTraffic();
        _freeTime = 0f;
        _blockedTime += dt;

        // 对方也在赶路且资历更老：把通道让出来，自己先停一下再侧移
        if (blocker is not null && ShouldYieldTo(blocker))
        {
            _yieldTime += dt;
            if (_yieldTime >= YieldDelay && !_sidestepping)
                NeedsSidestep = true;
            if (_blockedTime >= DetourDelay * 2f)
                NeedsDetour = true;
            return;
        }

        // 有优先权或对方根本不动：继续挤，但持续被挡就请世界层重算一条绕行路线
        if (_blockedTime >= DetourDelay)
            NeedsDetour = true;
    }

    /// <summary>
    /// 记录一次畅通前进。只有持续畅通够久才清零被挡计时：
    /// 两车反复「走一小步又被挡」时，超时让路/绕行才有机会真正触发。
    /// </summary>
    private void RecordFree(float dt)
    {
        _blocker = null;
        _freeTime += dt;
        if (_freeTime < FreeRunResetDelay)
            return;

        _blockedTime = 0f;
        _yieldTime = 0f;
        NeedsSidestep = false;

        // 原地打转时每一帧都算「畅通」，这里不能把停滞检测刚提出的绕行请求清掉，
        // 否则请求永远走不到世界层，单位会一直顶着对方原地踏步
        if (_noProgressTime < NoProgressDetourDelay)
            NeedsDetour = false;
    }

    /// <summary>是否正在赶路：普通移动，或被追击目标驱动的攻击状态。让路判定只看这类单位。</summary>
    public bool IsTrafficMoving =>
        State == UnitState.Moving || (State == UnitState.Attacking && IsChasing);

    /// <summary>
    /// 是否该给挡路的同伴让路：对方必须也在赶路（站着不动只能绕开），
    /// 且对方的移动指令更早——同一次群体指令内按单位编号定先后，避免两边互相让来让去。
    /// </summary>
    public bool ShouldYieldTo(Unit other)
    {
        if (!other.IsTrafficMoving)
            return false;

        if (other.MovePriority != MovePriority)
            return MovePriority > other.MovePriority;

        return Id > other.Id;
    }

    /// <summary>沿这一步采样体积阻挡，输出最先挡路的单位；被挡住但查不到具体单位时 blocker 为 null。</summary>
    private bool ProbeBlocked(float stepX, float stepY, out Unit? blocker)
    {
        blocker = null;

        // 飞机在空中飞，地面单位不挡路
        if (IsAircraft)
            return false;

        if (BlockedByUnit == null)
            return false;

        var length = MathF.Sqrt(stepX * stepX + stepY * stepY);
        var samples = Math.Max(1, (int)MathF.Ceiling(length / 0.25f));
        for (var i = 1; i <= samples; i++)
        {
            if (BlockedByUnit(X + stepX * i / samples, Y + stepY * i / samples, out blocker))
                return true;
        }

        blocker = null;
        return false;
    }

    private void AdvanceWaypoint()
    {
        if (_path.Count > 0 && _pathIndex + 1 < _path.Count)
        {
            _pathIndex++;
            TargetX = _path[_pathIndex].X;
            TargetY = _path[_pathIndex].Y;
            return;
        }

        // 侧移点走到了：保持移动状态，交给世界层从新位置重新寻路回原目的地
        if (_sidestepping)
        {
            _sidestepping = false;
            _path.Clear();
            _pathIndex = 0;
            NeedsResume = true;
            NeedsSidestep = false;
            NeedsDetour = false;
            _blockedTime = 0f;
            _yieldTime = 0f;
            _blocker = null;
            AnimTime = 0f;
            return;
        }

        // 飞机允许在转弯半径之外就转入盘旋：剩下这段距离交给盘旋螺旋收敛，
        // 不能按地面单位那套“离目的地太远就重新寻路”处理，否则会反复重发指令
        if (IsAircraft)
        {
            _path.Clear();
            _pathIndex = 0;
            State = UnitState.Idle;
            _holdingPosition = true;
            AnimTime = 0f;
            return;
        }

        // 路径走完了，离目的地却还有好几格：这条路线只到中途（侧移点、被截断的绕行路线，
        // 或者重规划还没来得及执行）。这时不能判定到位并转入待机——否则单位会在离目标
        // 很远的地方安静地永远停住，看上去就是「卡死」。把它交回世界层重新规划
        var goalDx = GoalX - X;
        var goalDy = GoalY - Y;
        if (goalDx * goalDx + goalDy * goalDy > ArriveRadius * ArriveRadius)
        {
            _path.Clear();
            _pathIndex = 0;
            TargetX = X;
            TargetY = Y;
            NeedsResume = true;
            AnimTime = 0f;
            return;
        }

        _path.Clear();
        _pathIndex = 0;
        State = UnitState.Idle;
        _holdingPosition = true;
        AnimTime = 0f;
    }

    private static int FacingOf(float angle) => FacingOf(angle, Facings);

    private static int FacingOf(float angle, int directions)
    {
        var num = (int)MathF.Round(angle / ((float)Math.PI * 2f) * directions);
        return (num % directions + directions) % directions;
    }

    private bool IsAligned(float targetAngle)
    {
        return MathF.Abs(NormalizeAngle(targetAngle - _bodyAngle)) <= 0.0015f;
    }

    private static float NormalizeAngle(float angle)
    {
        while (angle > (float)Math.PI)
        {
            angle -= (float)Math.PI * 2f;
        }
        while (angle < -(float)Math.PI)
        {
            angle += (float)Math.PI * 2f;
        }
        return angle;
    }

    private static float RotateTowards(float current, float target, float maxStep)
    {
        float num = NormalizeAngle(target - current);
        if (MathF.Abs(num) <= maxStep)
        {
            return NormalizeAngle(target);
        }
        return NormalizeAngle(current + ((num > 0f) ? maxStep : (0f - maxStep)));
    }

    /// <summary>朝目标值靠近，每帧最多移动 maxStep。</summary>
    private static float MoveTowards(float current, float target, float maxStep)
    {
        if (MathF.Abs(target - current) <= maxStep)
            return target;

        return current + MathF.Sign(target - current) * maxStep;
    }
}
