using System;
using System.Collections.Generic;
using System.Linq;
#if NEX_BETA
using System.Diagnostics;
#endif

namespace Nex.Core;

public enum BuildSiteStatus { Ready, Terrain, Occupied }

#if NEX_BETA
/// <summary>格内实际坡形，与行走用的最低高度分开记录。</summary>
public enum FoundationKind : byte { Flat, Slope, Dune }
#endif

/// <summary>
/// 地形类型。平地可通行；水域与岩地不可通行；
/// 树木/碎石这类装饰障碍也单独占格，轻型单位绕行，重型单位可以压平。
/// </summary>
public enum TerrainType
{
    Clear,
    Water,
    Rock,
    Decoration,
}

/// <summary>
/// 正在进行的天气风暴。前 <see cref="GameWorld.WeatherStormWarningSeconds"/> 秒只做前奏，
/// 之后按间隔落雷；时间走完后由世界层移除。
/// </summary>
public sealed class WeatherStormState
{
    public int Owner { get; init; }
    public float X { get; init; }
    public float Y { get; init; }
    public float Duration { get; init; }
    public float Elapsed { get; internal set; }
    public float NextStrike { get; internal set; }
    internal int StrikeIndex { get; set; }
#if NEX_BETA
    internal float Previous,ScatterAt;
    internal readonly List<(float X,float Y,float At)> Clouds=new();
    internal Random Scatter {get;init;}=new(0);
#endif
}

/// <summary>遭遇战的胜负状态。</summary>
public enum SkirmishOutcome
{
    /// <summary>对局还在进行。</summary>
    Ongoing,

    /// <summary>敌方基地被拔掉，玩家获胜。</summary>
    Victory,

    /// <summary>玩家基地被拔掉，玩家失败。</summary>
    Defeat,
}

/// <summary>
/// 游戏世界：地图尺寸、单位与建筑集合、矿石资源、资金与选择状态。
/// 只做逻辑，不涉及渲染。
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>
    /// 矿车一趟能装的矿石数量。满载 100 单位按每单位 5 资金卖出，
    /// 刚好是一趟 500 资金；采矿条也按这个数填满。
    /// </summary>
    public const int HarvesterCargo = 100;

    /// <summary>每格矿石的初始储量。</summary>
    public const int OrePerCell = 40;

    /// <summary>每单位矿石出售所得资金。</summary>
    public const int CreditsPerOre = 5;

    /// <summary>矿场建成时附送的矿车价值；四周放不下矿车时按这个数退还资金。</summary>
    public const int HarvesterCost = 800;

    /// <summary>超时空传送特效的持续时间（秒），出发与到达两段各播这么久。</summary>
    private const float ChronoEffectSeconds = 1f;

    /// <summary>电力净值为负时，生产与施工的速度倍率。</summary>
    public const float LowPowerSpeedFactor = 0.35f;

    /// <summary>天气控制机从建成到可以释放天气风暴所需的秒数。</summary>
    // TEMP：测试用，充能临时改为 5 秒，测试后恢复 90 秒
    public const float WeatherStormChargeSeconds = 5f;

    /// <summary>
    /// 天气风暴的覆盖半径（格）。原版 LightningCellSpread=10 表示 10×10 格，
    /// 换算成半径就是 5 格。
    /// </summary>
    public const float WeatherStormRadius = 5f;

    /// <summary>
    /// 释放后先压暗天空、让散开的乌云向目标中心聚拢的前奏时间，这段时间不落雷。
    /// 乌云收拢的插值也以这个值为终点，保证「先聚云、后打雷」。
    /// </summary>
    public const float WeatherStormWarningSeconds = 3f;

    /// <summary>整场天气风暴的持续时间。原版 LightningStormDuration=180 帧，按 15 帧/秒即 12 秒。</summary>
    public const float WeatherStormDurationSeconds = 12f;

    /// <summary>
    /// 风暴期间随机落雷的间隔。原版 LightningScatterDelay=5 帧（约 0.33 秒），
    /// 注释明确写了不能再调小，否则会明显掉帧。
    /// </summary>
    public const float WeatherStormStrikeInterval = 5f / 15f;

    /// <summary>单道闪电对单位的伤害，取原版 LightningDamage=250。</summary>
    public const float WeatherStormStrikeDamage = 250f;

    /// <summary>铁幕装置从建成到可以释放所需的秒数。</summary>
    public const float IronCurtainChargeSeconds = 20f;

    /// <summary>铁幕的作用半径（格）：圈内的友军单位与建筑一起进入无敌。</summary>
    public const float IronCurtainRadius = 3.5f;

    /// <summary>铁幕护盾的持续时间（秒），到点自动解除。</summary>
    public const float IronCurtainDurationSeconds = 10f;

    /// <summary>超时空传送仪从建成到可以释放所需的秒数。</summary>
    public const float ChronosphereChargeSeconds = 20f;

    /// <summary>没有选中单位时，超时空传送仪自动搜罗传送目标的作用半径（格）。</summary>
    public const float ChronosphereRadius = 4f;

    /// <summary>核弹发射井从建成到可以释放所需的秒数。</summary>
    public const float NuclearMissileChargeSeconds = 30f;

    /// <summary>核弹的杀伤半径（格）。</summary>
    public const float NuclearMissileRadius = 6f;

    /// <summary>核弹从释放到落地的预警时间（秒）。</summary>
    public const float NuclearMissileWarningSeconds = 2f;

    /// <summary>核弹对范围内单位与建筑的伤害。</summary>
    public const float NuclearMissileDamage = 1000f;

    /// <summary>每个工厂同一种产品的排队上限，与原版一致（角标最多显示 5）。</summary>
    public const int MaxProductionQueue = 5;

    /// <summary>同一归属同时施工的建筑上限：排在后面的要先等前面某座完工。</summary>
    public const int MaxSimultaneousConstruction = 3;

    /// <summary>飞机对空自动索敌半径（格）：巡航中看到这个范围内的敌机就自行交战。</summary>
    private const float AircraftAutoEngageRange = 10f;

    /// <summary>单位出厂后图标闪现提示的时长（秒）。</summary>
    private const float ReadyFlashDuration = 2f;

    /// <summary>把一栋空血建筑修满所需的秒数。</summary>
    private const float RepairSeconds = 8f;

    /// <summary>修满一栋建筑的总价占其原造价的比例，与原版维修费量级一致。</summary>
    private const float RepairCostRatio = 0.25f;

    /// <summary>IFV 维修臂的作用半径（格）。</summary>
    private const float IfvRepairRange = 3f;

    /// <summary>IFV 维修臂每秒恢复的最大耐久比例。</summary>
    private const float IfvRepairPerSecond = 0.015f;

    /// <summary>维修厂的作用半径（格）与每秒恢复的最大耐久比例。</summary>
    private const float DepotRepairRange = 4f;
    private const float DepotRepairPerSecond = 0.02f;

    /// <summary>裂缝发生器掩盖友军单位的半径（格）。</summary>
    private const float GapGeneratorRadius = 10f;

    /// <summary>
    /// 建造厂 Buildup 动画（GACNSTMK，29 帧 × 0.05 秒 = 1.45 秒）的完整长度。
    /// 打包回基地车时倒放整段动画，用这个时长。
    /// </summary>
#if NEX_BETA
    private const float DeployBuildupSeconds = ProductionClock.DeployAnimation;
#else
    private const float DeployBuildupSeconds = 1.45f;
#endif

    /// <summary>
    /// 展开时跳过 Buildup 动画开头那段还看不出变化的等待（11 帧 = 0.55 秒）：
    /// 工期只剩 0.9 秒，动画仍按每帧 0.05 秒播放，只是从更靠后的帧起步，
    /// 播放速度不变，落地后立刻就能看到楼体成形。
    /// </summary>
#if NEX_BETA
    private const float DeployBuildupSkipSeconds = ProductionClock.DeploySkip;
#else
    private const float DeployBuildupSkipSeconds = 0.55f;
#endif

    private readonly List<Unit> _units = new();
    private readonly List<Structure> _structures = new();
    // 建造通过检查后，每格只有一座存活建筑。空地图不分配，首次占用时才开这一行。
    private Structure?[]?[]? _structureRows;
    private readonly Dictionary<int, int> _ore = new();
    private readonly Dictionary<int, HarvestJob> _jobs = new();

    /// <summary>车厂最近一次出厂单位的时刻（秒），渲染层用来播放开门-出车-关门的门动画。</summary>
    private readonly Dictionary<int, float> _doorAnimStart = new();
    private readonly List<ProductionJob> _production = new();

    /// <summary>
    /// 正在维修的建筑：编号 → 已修复但还没结算的修理费零头。
    /// 逐帧扣费会产生小数，攒够 1 元再扣，资金表上才不会出现看不见的碎钱。
    /// </summary>
    private readonly Dictionary<int, float> _repairs = new();

    /// <summary>
    /// 被有序拆除（出售 / 打包收起）而离开场地的建筑编号。
    /// 表现层靠它区分「拆除」和「被打掉」：战损要留废墟焦痕，拆除不该弄脏地面。
    /// 表现层每处理完一条就调用 <see cref="ForgetDismantled"/> 清掉，集合不会随对局变长。
    /// </summary>
    private readonly HashSet<int> _dismantled = new();

    /// <summary>刚出厂单位的提示：按归属与单位类型记录，图标短暂高亮后自动消失。</summary>
    private readonly List<ReadyNotice> _readyNotices = new();

    /// <summary>玩家手动指定攻击目标后，目标身上闪烁提示的时长（秒）。</summary>
    private const float AttackOrderFlashDuration = 0.45f;

    /// <summary>
    /// 正在闪烁的目标（玩家刚下达攻击指令）。按引用相等的键记录：
    /// 单位与建筑的编号各自从 0 起，用编号会撞号。
    /// </summary>
    private readonly Dictionary<IDamageable, (float Left, float Duration)> _attackFlashes = new();

    /// <summary>遍历闪烁表时先收集已到期的目标，避免边遍历边删字典。</summary>
    private readonly List<IDamageable> _expiredFlashes = new();
    private readonly List<Shell> _shells = new();

    /// <summary>散射防空复用的目标列表：每次开火先清空再填，避免逐帧分配。</summary>
    private readonly List<IDamageable> _scatterAims = new();
    private readonly List<Effect> _effects = new();
    private readonly List<WeatherStormState> _weatherStorms = new();

#if NEX_BETA
    /// <summary>环境天气（雨 / 雪 / 暴风雨）。只驱动表现层，不参与战斗结算。</summary>
    private readonly WeatherState _weather = new();
#endif

    /// <summary>已释放但还没落地的核弹。</summary>
    private readonly List<PendingNuke> _pendingNukes = new();

    /// <summary>铁幕护盾的到期计时：每项对应一个正在无敌的目标。</summary>
    private readonly List<InvulnerabilityState> _invulnerabilities = new();

#if NEX_BETA
    private readonly UnitRoster _selection = new();
    private readonly Dictionary<int, UnitRoster> _controlGroups = new();
#else
    private readonly List<Unit> _selection = new();
    private readonly Dictionary<int, List<Unit>> _controlGroups = new();
#endif
    private readonly Dictionary<int, float> _chaseTimers = new();
    private readonly Dictionary<int, float> _retreatTimers = new();

    /// <summary>
    /// 飞机在母港上装填的剩余时间（秒），键是单位编号。
    /// 对地与对空两套弹仓分开计时，可以同时补；某一类补满就立刻可用。
    /// </summary>
    private readonly Dictionary<int, RearmTimers> _rearmTimers = new();

    /// <summary>两类弹仓各自的装填剩余时间；0 表示这一类不需要补或者已经补完。</summary>
    private struct RearmTimers
    {
        /// <summary>停稳后的等待时间：落地超过 1 秒才开始走装填计时。</summary>
        public float Settle;
        public float Ground;
        public float Air;
    }

    /// <summary>正在返航的飞机：盘旋够久或弹尽后飞回机场，玩家重新下令时取消返航。</summary>
    private readonly HashSet<int> _returningAircraft = new();

    /// <summary>母舰自带子机被打掉后的补员倒计时（秒），键是母舰编号。</summary>
    private readonly Dictionary<int, float> _spawnRegenTimers = new();

    private readonly HashSet<int> _retreated = new();
    private readonly TerrainType[] _terrain;
    private int _decorationCount;

    // 大格占用、载具占用与四个步兵小格共用一个字节。步兵占地和中心小格独立登记。
    private const byte Occupied = 1, VehicleCell = 2, InfantryMask = 0x3c;
    private readonly byte[] _unitCells;
    private static byte InfantryBit(int x, int y) => (byte)(4 << ((x & 1) | ((y & 1) << 1)));

    /// <summary>碰撞候选查询的桶边长（格）。载具占地最多 1×2，4×4 的桶既能圈住它，又不会一次捞出太多候选。</summary>
    private const int CollisionBucketSize = 4;

    private readonly int _bucketColumns;
    private readonly int _bucketRows;

#if NEX_BETA
    /// <summary>分离每跑这么多帧做一次全场复查：把「双方都停着却仍重叠」的残留收掉。</summary>
    private const int SeparationFullSweepFrames = 8;

    private int _separationTick;
#endif

    /// <summary>
    /// 单位碰撞粗格表：每个桶登记占地包围盒覆盖到它的所有单位。
    /// 载具不再遍历全场，而是只和同一批桶里的邻居比较，避免每帧 O(n²) 的矩形相交。
    /// </summary>
    private readonly List<Unit>[] _unitBuckets;
    private readonly List<int> _occupiedBuckets = new();
#if NEX_BETA
    private readonly List<Unit>?[] _footBuckets;
    private readonly ulong[] _stationaryBuckets;
    private readonly int?[] _bucketOwners;
    private bool _multipleOwners;

    // 在索敌前重算单一阵营的桶。心灵控制可能在两次索敌间改变归属。
    private void RefreshBucketOwners()
    {
        _multipleOwners = false;
        int? firstOwner = null;
        foreach (var i in _occupiedBuckets)
        {
            var units = _unitBuckets[i];
            int? owner = units.Count > 0 ? units[0].Owner : null;
            for (var j = 1; j < units.Count; j++)
                if (units[j].Owner != owner)
                {
                    owner = null;
                    break;
                }
            _bucketOwners[i] = owner;
            if (units.Count != 0)
            {
                firstOwner ??= units[0].Owner;
                if (firstOwner != owner) _multipleOwners = true;
            }
        }
    }
#endif

    private int _nextStructureId;
    private int _nextUnitId;
    private readonly Pathfinder _pathfinder;

    /// <summary>步兵专用的小格寻路器：每个大格拆成 2×2 小格。</summary>
    private readonly Pathfinder _infantryPathfinder;

    /// <summary>
    /// 移动指令的发放序号。先下令的单位拿到更小的序号、优先通行，
    /// 后下令的单位负责侧移或绕行让出通道。
    /// </summary>
    private int _moveOrderSequence;

    /// <summary>
    /// 连续存储交通记录。编号单调递增，移除保序，新增总在末尾。
    /// </summary>
    private struct TrafficState
    {
        public int Id, Failures;
        public float Cooldown;
        public bool HasTracker;
        public (float X,float Y,float Angle,float Time) Tracker;
    }
    private TrafficState[] _traffic = [];
    private int _trafficCount, _trafficSequence;

    // 作战单位只按递增 ID 追加，删除不改变剩余顺序。中立动物保存在独立列表。
    private bool UnitRowsCurrent => _trafficCount == _units.Count && _trafficSequence == _nextUnitId;

    private void AlignUnitRows()
    {
        if (UnitRowsCurrent) return;
        if (_traffic.Length < _units.Count)
            Array.Resize(ref _traffic, Math.Max(_units.Count, _traffic.Length * 2));
#if NEX_BETA
        // ID 递增，删除保序，只在末尾追加。首个错位以前的状态和唤醒位都有效。
        int first = 0, end = Math.Min(_trafficCount, _units.Count);
        if (end != 0 && _traffic[end - 1].Id == _units[end - 1].Id)
            first = end;
        else
            while (first < end)
            {
                int mid = first + (end - first) / 2;
                if (_traffic[mid].Id == _units[mid].Id) first = mid + 1;
                else end = mid;
            }
        ResetActivity(first);
#else
        const int first = 0;
#endif
        int old = first;
        for (int i = first; i < _units.Count; i++)
        {
            int id = _units[i].Id;
            while (old < _trafficCount && _traffic[old].Id < id) old++;
            _traffic[i] = old < _trafficCount && _traffic[old].Id == id
                ? _traffic[old++] : new TrafficState { Id = id };
#if NEX_BETA
            ref var row = ref _traffic[i];
            _units[i].BindActivity(_activity[i >> 6], i,
                row.HasTracker || row.Failures != 0 || row.Cooldown != 0);
#endif
        }
        _trafficCount = _units.Count;
        _trafficSequence = _nextUnitId;
    }

    /// <summary>连续绕行失败多少次后放弃移动指令（配合重试间隔约等于 4 秒）。</summary>
    private const int MaxDetourFailures = 8;

    /// <summary>绕行失败后隔多久再试一次（秒）。</summary>
    private const float DetourRetryInterval = 0.5f;



    /// <summary>
    /// 单位连续多久没有任何实际位移就重新规划路线（秒）。
    /// 侧移 → 重新寻路 → 又撞回原处 的循环在每一步上都算「成功」，
    /// 永远攒不满绕行失败次数；只有看净位移才能发现它其实一直没动。
    /// </summary>
    private const float StallDetourDelay = 2.5f;

    /// <summary>判定「这一帧确实挪动了」的最小位移（格）。</summary>
    private const float StallMoveEpsilon = 0.02f;

    private int _trafficFirst;
    // 原地转向也算前进准备，避免航母尚未对准方向就触发侧移。






    /// <summary>侧移时向外找空位的最大半径（格）。</summary>
    private const int MaxSidestepRadius = 2;

    /// <summary>
    /// 有通行权的一方等对方让路的最长时间（秒），超过就自己侧移破局。
    /// 让路方要先停下、再挪到旁边（可能还要绕路），时间给足，否则优先方会在对方
    /// 刚让开时也侧移过去，两边反复换道谁也过不去。
    /// </summary>
    private const float WaitForTrafficTimeout = 8f;

    /// <summary>追击重算寻路的间隔（秒），避免每帧都跑一次 A*。</summary>
    private const float ChaseRepathInterval = 0.35f;

    /// <summary>
    /// 同一目标的追击单位达到这个数量才共享距离场。共享要先对整张地图跑一次 Dijkstra
    /// 小队直接硬避让，和寻路器统一批量阈值。
    /// </summary>
    private const int SharedChaseFieldMinUnits = Pathfinder.SharedFieldUnitThreshold;

    /// <summary>本帧需要重算追击路线的单位，按追击目标分组（同一目标只建一次距离场）。</summary>
    private readonly Dictionary<IDamageable, List<Unit>> _chaseGroups = new();

#if NEX_BETA
    /// <summary>上一次为追兵规划路线时目标的站位（键是追击单位编号）。</summary>
    private readonly Dictionary<int, (float X, float Y)> _chasePlanTargets = new();

    /// <summary>目标挪动超过这个距离（格）才值得为追兵重算一次路线。</summary>
    private const float ChaseRepathMoveEpsilon = 1.5f;
#endif

    /// <summary>死亡动画播完后尸体在地上的停留时长（秒），之后才从世界移除。</summary>
    private const float CorpseDuration = 6f;

    /// <summary>待机单位自动索敌的半径（格）。</summary>
    private const float AutoAcquireRadius = 9f;

#if NEX_BETA
    /// <summary>
    /// 每帧刷新一次「场上是否存在活着的裂缝发生器」。没有时索敌可以直接跳过整轮建筑扫描，
    /// 大规模对局里这一层是平方级开销之外最大的常数项。
    /// </summary>
    private bool _anyGapGenerator;

    /// <summary>
    /// 场上建筑集合变化过的标记：缓存可能过期时按需重算，
    /// 保证不在世界循环里调用索敌（例如单元测试直接点名攻击）也能拿到正确结果。
    /// </summary>
    private bool _gapPresenceDirty = true;

    private void RefreshGapGeneratorPresence()
    {
        _gapPresenceDirty = false;
        _anyGapGenerator = false;
        foreach (var structure in _structures)
        {
            if (structure.IsDead || structure.IsUnderConstruction
                || structure.Type != BuildingCatalog.GapGenerator)
                continue;

            _anyGapGenerator = true;
            return;
        }
    }

    /// <summary>
    /// 阶段耗时采样：设 NEX_PERF=1 时每 60 帧打印一次各阶段平均毫秒数。
    /// 只做测量，不改变任何逻辑；不设环境变量时整个采样是空操作。
    /// </summary>
    private static readonly bool PerfLogEnabled =
        Environment.GetEnvironmentVariable("NEX_PERF") == "1";

    private static readonly string[] PerfPhaseNames =
    {
        "buckets", "threats", "aiUnits", "transport", "crush", "separate", "stuck",
        "capture", "combat", "chase", "rest", "shells", "cleanup",
    };

    private readonly long[] _perfTicks = new long[PerfPhaseNames.Length];
    private long _perfMark;
    private int _perfFrames;

    /// <summary>追击路径统计：候选、走直线、沿用旧路线、真正重算的数量（累计）。</summary>
    private int _perfChaseCandidates;
    private int _perfChaseStraight;
    private int _perfChaseKept;
    private int _perfChasePlanned;
    private int _perfChaseFar;
    private int _perfChaseLineBlocked;

    private void PerfStamp(int phase)
    {
        if (!PerfLogEnabled)
            return;

        var now = Stopwatch.GetTimestamp();
        _perfTicks[phase] += now - _perfMark;
        _perfMark = now;
    }

    private void PerfReport()
    {
        if (!PerfLogEnabled)
            return;

        _perfFrames++;
        if (_perfFrames % 60 != 0)
            return;

        var text = "perf frame=" + _perfFrames + " units=" + _units.Count + " shells=" + _shells.Count;
        var total = 0.0;
        for (var i = 0; i < PerfPhaseNames.Length; i++)
        {
            var ms = _perfTicks[i] * 1000.0 / (Stopwatch.Frequency * (double)_perfFrames);
            total += ms;
            text += " " + PerfPhaseNames[i] + "=" + ms.ToString("F1");
        }

        Console.WriteLine(text + " sum=" + total.ToString("F1"));

        var attacking = 0;
        var idleUnits = 0;
        var chasing = 0;
        var moving = 0;
        var dead = 0;
        foreach (var unit in _units)
        {
            if (unit.State == UnitState.Attacking)
                attacking++;
            else if (unit.State == UnitState.Idle)
                idleUnits++;
            else if (unit.State == UnitState.Moving)
                moving++;
            else if (unit.State == UnitState.Dead)
                dead++;

            if (unit.IsChasing)
                chasing++;
        }

        Console.WriteLine("perf-state attack=" + attacking + " idle=" + idleUnits
            + " moving=" + moving + " chasing=" + chasing + " dead=" + dead);
        Console.WriteLine("perf-chase candidates=" + _perfChaseCandidates
            + " straight=" + _perfChaseStraight
            + " kept=" + _perfChaseKept
            + " planned=" + _perfChasePlanned
            + " far=" + _perfChaseFar
            + " blocked=" + _perfChaseLineBlocked);
    }

    /// <summary>
    /// 一帧内允许处理的交通调度请求（侧移 / 绕行 / 重新寻路）上限。
    /// 大规模拥堵时每辆被挡的车都要扫一遍候选点甚至跑一次 A*，不封顶会直接把帧时间吃光；
    /// 平时卡住的单位只有个位数，预算用不满，表现与不设上限一致。
    /// </summary>
    private const int TrafficBudgetPerFrame = 128;

    private int _trafficBudget;

    private bool TakeTrafficBudget()
    {
        if (_trafficBudget <= 0)
            return false;

        _trafficBudget--;
        return true;
    }
#else
    /// <summary>α 版不设交通调度预算，行为与原实现完全一致。</summary>
    private static bool TakeTrafficBudget() => true;
#endif

    /// <summary>工程师占领敌方建筑的接触距离（格），从建筑矩形最近点算起。</summary>
    private const float CaptureDistance = 1f;

    /// <summary>间谍渗透建筑、C4 贴楼引爆的接触距离（格），从建筑矩形最近点算起。</summary>
    private const float InfiltrationDistance = 1.5f;
    private const float C4Distance = 1.5f;

    /// <summary>心灵控制的射程与同一控制者的施放间隔。</summary>
    private const float MindControlRange = 7f;
    private const float MindControlInterval = 5f;

    /// <summary>心灵控制冷却：控制者单位 Id → 剩余秒数。</summary>
    private readonly Dictionary<int, float> _mindControlCooldowns = new();

    /// <summary>
    /// 双管齐射时两根炮管的半间距（格）。两发炮弹的起点各往炮管轴线两侧偏这么多格，
    /// 看起来才是从左右两根管子同时射出，而不是同一个点打了两次。
    /// </summary>
    private const float SalvoSpread = 0.18f;

    /// <summary>血量低于该比例时脱离战斗。</summary>
    private const float RetreatHpRatio = 0.35f;

    /// <summary>脱离战斗后不再索敌的时长（秒）。</summary>
    private const float RetreatDuration = 4f;

    /// <summary>撤退时朝背离敌人的方向移动的距离（格）。</summary>
    private const float RetreatDistance = 5f;

    public GameWorld(int width, int height)
    {
        Width = width;
        Height = height;
        _terrain = new TerrainType[width * height];
        _unitCells = new byte[width * height];
        _bucketColumns = (width + CollisionBucketSize - 1) / CollisionBucketSize;
        _bucketRows = (height + CollisionBucketSize - 1) / CollisionBucketSize;
        _unitBuckets = new List<Unit>[_bucketColumns * _bucketRows];
#if NEX_BETA
        _footBuckets = new List<Unit>?[_unitBuckets.Length];
        _stationaryBuckets = new ulong[_unitBuckets.Length];
        _bucketOwners = new int?[_unitBuckets.Length];
#endif
        for (var i = 0; i < _unitBuckets.Length; i++)
            _unitBuckets[i] = new List<Unit>();

        _pathfinder = new Pathfinder(this);
        _infantryPathfinder = new Pathfinder(this, 2);
        Fog = new FogOfWar(width, height);
    }

    public int Width { get; }

    public int Height { get; }

#if NEX_BETA
    private int _balance = 10000;
    public long ConsoleIncome { get; private set; }
    public long ConsoleExpenses { get; private set; }
    public int Credits
    {
        get => _balance;
        private set
        {
            long change = (long)value - _balance;
            if (change >= 0) ConsoleIncome += change;
            else ConsoleExpenses -= change;
            RecordLedger(change);
            _balance = value;
        }
    }
#else
    public int Credits { get; private set; } = 10000;
#endif

    /// <summary>电脑对手的开局资金，与玩家一致。</summary>
    public const int AiStartingCredits = 10000;

    /// <summary>非玩家归属各自的资金池；玩家自己仍然用 <see cref="Credits"/>。</summary>
    private readonly Dictionary<int, int> _ownerCredits = new();

    /// <summary>非玩家归属的采矿收益倍率（百分比），由电脑难度注入；没有登记时按 100% 结算。</summary>
    private readonly Dictionary<int, int> _oreIncomePercent = new();

    /// <summary>
    /// 某个归属的资金：玩家（0 号归属）用自己那份 <see cref="Credits"/>，
    /// 电脑对手（1 号归属起）各用一份独立资金，否则电脑发展会直接掏空玩家的钱包。
    /// </summary>
    public int CreditsFor(int owner)
    {
        if (owner == Scenario.PlayerOwner)
            return Credits;

        return _ownerCredits.TryGetValue(owner, out var amount) ? amount : AiStartingCredits;
    }

    /// <summary>给某个归属加钱：矿车交货、出售退款、矿场退款都走这里。</summary>
    public void AddCredits(int owner, int amount)
    {
        if (amount == 0)
            return;

        if (owner == Scenario.PlayerOwner)
            Credits += amount;
        else
            _ownerCredits[owner] = CreditsFor(owner) + amount;
    }

    /// <summary>
    /// 设置某个非玩家归属的采矿收益倍率（百分比）。电脑难度靠它调节经济：
    /// 简单少收、困难多收。玩家自己的收益永远是标准价，这里传入玩家归属会被忽略。
    /// </summary>
    public void SetOreIncomePercent(int owner, int percent)
    {
        if (owner == Scenario.PlayerOwner)
            return;

        _oreIncomePercent[owner] = Math.Clamp(percent, 25, 400);
    }

    /// <summary>扣钱；余额不足时不扣并返回 false。</summary>
    private bool TrySpendCredits(int owner, int amount)
    {
        if (amount <= 0)
            return true;

        var available = CreditsFor(owner);
        if (available < amount)
            return false;

        if (owner == Scenario.PlayerOwner)
            Credits = available - amount;
        else
            _ownerCredits[owner] = available - amount;

        return true;
    }

    /// <summary>敌方 AI：由对局入口注入后，世界每帧驱动它做发展、生产与进攻决策。</summary>
    public SkirmishAi? EnemyAi { get; set; }

    /// <summary>是否统计遭遇战胜负：默认关闭（无头模拟与局部测试不关心），由对局入口打开。</summary>
    public bool TrackOutcome { get; set; }

    /// <summary>当前胜负状态，只在 <see cref="TrackOutcome"/> 打开时于每帧末尾重算。</summary>
    public SkirmishOutcome Outcome { get; private set; } = SkirmishOutcome.Ongoing;

    /// <summary>对局已经进行的秒数，结算横幅用它显示用时。</summary>
    public float MatchSeconds { get; private set; }

    // 结算统计：各归属损失的单位与建筑，以及已经记过损失的阵亡单位编号
    private readonly Dictionary<int, int> _unitsLost = new();
    private readonly Dictionary<int, int> _structuresLost = new();
    private readonly HashSet<int> _countedDeaths = new();

    /// <summary>某个归属在对局里损失的单位数（含被碾压、被超级武器打掉的）。</summary>
    public int UnitsLost(int owner) => _unitsLost.TryGetValue(owner, out var count) ? count : 0;

    /// <summary>某个归属在对局里被摧毁的建筑数（出售与打包不算战损）。</summary>
    public int StructuresLost(int owner) => _structuresLost.TryGetValue(owner, out var count) ? count : 0;

    /// <summary>
    /// 玩家阵营：由布景（<see cref="Scenario.Build"/>）写入，决定基地车打包后还原成哪一方的 MCV。
    /// 建造栏的阵营过滤在渲染层完成，这里只保存与阵营绑定的世界行为。
    /// </summary>
    public Faction PlayerFaction { get; set; } = Faction.Allied;

    public IReadOnlyList<Unit> Units => _units;

#if NEX_BETA
    // Keep neutral infantry out of the army census, path reservations and enemy scans.
    // They share the world damage pass, including its spatial index for large battles.
    public const int NeutralOwner = -1;
    private readonly List<Unit> _neutralInfantry = new();
    // -1 is reserved for UI selections without a target. Swap removal keeps the list dense.
    private readonly Dictionary<int,Unit> _neutralById = new();
    private int _nextNeutralId = -2;
    public IReadOnlyList<Unit> NeutralInfantry => _neutralInfantry;
    public IEnumerable<Unit> AllUnits => _units.Concat(_neutralInfantry);
    private int BlastTargetCount => _units.Count + _neutralInfantry.Count;
    private Unit BlastTargetAt(int index) => index < _units.Count ? _units[index] : _neutralInfantry[index - _units.Count];

    public void RemoveNeutralInfantry(Unit unit)
    {
        int index = unit.NeutralIndex;
        if ((uint)index >= (uint)_neutralInfantry.Count || _neutralInfantry[index] != unit) return;
        var tail = _neutralInfantry[^1];
        _neutralInfantry[index] = tail;
        tail.NeutralIndex = index;
        _neutralInfantry.RemoveAt(_neutralInfantry.Count - 1);
        _neutralById.Remove(unit.Id);
        _selection.Remove(unit);
        unit.NeutralIndex = -1;
    }
#else
    public IReadOnlyList<Unit> AllUnits => _units;
    private int BlastTargetCount => _units.Count;
    private Unit BlastTargetAt(int index) => _units[index];
#endif

#if NEX_BETA
    /// <summary>
    /// 撤掉某一方的全部单位。天气实验室这类只看天气的场景用：敌方单位留在场上一开始就会互射，
    /// 残骸与弹道还会挡住观察。
    /// </summary>
    public void ClearUnits(int owner) => _units.RemoveAll(unit =>
    {
        if (unit.Owner != owner) return false;
        // Removal never looks for a landing cell. The ordinary motion queue discards stale records.
        unit.ActiveMotion = null;
        return true;
    });

    /// <summary>
    /// 撤掉某一方的全部建筑。与 <see cref="ClearUnits"/> 一起给天气实验室用：
    /// 敌方布景整片撤走，观察天气时画面里只剩我方的单位与建筑。
    /// </summary>
    public void ClearStructures(int owner)
    {
#if NEX_BETA
        ObstacleRevision++;
#endif
        _structures.RemoveAll(structure =>
        {
            if (structure.Owner != owner)
                return false;

            if (SelectedStructure == structure)
                SelectedStructure = null;

            UnindexStructure(structure);
            _repairs.Remove(structure.Id);
#if NEX_BETA
            _refineries.Remove(structure.Id);
#endif
            return true;
        });

        _gapPresenceDirty = true;
    }
#endif

    public IReadOnlyList<Structure> Structures => _structures;

#if NEX_BETA
    /// <summary>世界层产生的音效事件（阵亡、建筑损毁等）。渲染层每帧取走播放，核心层不碰音频。</summary>
    public readonly record struct SoundCue(string Name, (float X, float Y)? Position);
    private readonly List<SoundCue> _soundCues = new();

    public IReadOnlyList<SoundCue> SoundCues => _soundCues;

    /// <summary>取走并清空队列。无头模拟不取，所以队列本身也有上限。</summary>
    public void ClearSoundCues() => _soundCues.Clear();

    public string VoiceTypeOf(Unit unit) => OriginalUnits.Active?.FindType(unit.ProfileType) != null ?
        unit.ProfileType : unit.Type switch
    {
        "harv" when FactionOf(unit.Owner) == Faction.Soviet => "harv_soviet",
        "engineer" when FactionOf(unit.Owner) == Faction.Soviet => "sengineer",
        _ => unit.Type
    };

    private void PushSound(string? name, (float X, float Y)? position = null)
    {
        if (string.IsNullOrWhiteSpace(name) || _soundCues.Count >= 32)
            return;

        _soundCues.Add(new(name, position));
    }
#endif

    /// <summary>玩家视角的战争迷雾：每帧在世界更新末尾按玩家部队站位重算。</summary>
    public FogOfWar Fog { get; }

    /// <summary>飞行中的炮弹，渲染层据此画出曳光弹。</summary>
    public IReadOnlyList<Shell> Shells => _shells;

    /// <summary>炮口闪光、命中爆炸等一次性特效，由世界统一计时后移除。</summary>
    public IReadOnlyList<Effect> Effects => _effects;

    /// <summary>当前正在进行的天气风暴，渲染层据此压暗天空、绘制乌云。</summary>
    public IReadOnlyList<WeatherStormState> WeatherStorms => _weatherStorms;

    /// <summary>每落下一道闪电就加一，渲染层用变化来触发一次屏幕闪光。</summary>
    public int WeatherStrikeVersion { get; private set; }

#if NEX_BETA
    /// <summary>当前环境天气：类型与强度由渲染层读取，用来画雨丝、雪花与整体压暗。</summary>
    public WeatherState Weather => _weather;

    /// <summary>切换环境天气。强度 0~1 控制降水量，切换类型时从零平滑淡入。</summary>
    public void SetWeather(WeatherType type, float intensity = 1f) => SetWeather(new WeatherRequest(type,intensity));

    /// <summary>
    /// 当前风向（8 向罗盘，0=上，顺时针一圈）。天气实验室点按钮时写入这里，
    /// 表现层的风纹与飞行单位的受力都从这一个值出发，两边不会各吹各的。
    /// </summary>
    public int WindDirection
    {
        get => _weather.WindDirection;
        set => _weather.WindDirection = value;
    }
#endif

    /// <summary>选择里的第一个单位，兼容单选的旧逻辑（右键指令、单位面板都以它为准）。</summary>
    public Unit? Selected => _selection.Count > 0 ? _selection[0] : null;

    /// <summary>当前选中的全部单位：单选、框选、编队共用同一份列表。</summary>
    public IReadOnlyList<Unit> SelectedUnits => _selection;

    public bool IsSelected(Unit unit) => _selection.Contains(unit);

    /// <summary>幻影坦克轮盘里的一个备选伪装：手动点过的单位或建筑。</summary>
    public readonly record struct MirageDisguiseChoice(DisguiseForm Form, string Type);

    private readonly List<MirageDisguiseChoice> _mirageDisguiseSlots = new();

    /// <summary>轮盘 1/2/3 号位置的备选伪装：0 号最新，最多三个。</summary>
    public IReadOnlyList<MirageDisguiseChoice> MirageDisguiseSlots => _mirageDisguiseSlots;

    /// <summary>
    /// 把幻影坦克伪装成指定形态，并把这个“手动选择的单位/建筑”记进轮盘备选：
    /// 最新的进 1 号位，超过三个时挤掉最旧的 3 号位，2 号补上 3 号、1 号补上 2 号。
    /// </summary>
    public void DisguiseMirage(Unit unit, DisguiseForm form, string? type)
    {
        unit.SetDisguise(form, type);

        if (!unit.CanDisguiseAsTree || unit.IsDead || form == DisguiseForm.Tree || type is null)
            return;

        _mirageDisguiseSlots.RemoveAll(choice => choice.Form == form && choice.Type == type);
        _mirageDisguiseSlots.Insert(0, new MirageDisguiseChoice(form, type));
        if (_mirageDisguiseSlots.Count > 3)
            _mirageDisguiseSlots.RemoveAt(3);
    }

    /// <summary>从轮盘 0/1/2 号位置取一个备选伪装应用到幻影坦克（不重新排序）。</summary>
    public void ApplyMirageDisguiseSlot(Unit unit, int slot)
    {
        if (slot < 0 || slot >= _mirageDisguiseSlots.Count)
            return;

        var choice = _mirageDisguiseSlots[slot];
        unit.SetDisguise(choice.Form, choice.Type);
    }

    public Structure? SelectedStructure { get; private set; }

    /// <summary>玩家侧电力总和：正数为盈余，负数为短缺。</summary>
    public int PowerFor(int owner)
    {
        var total = 0;
        foreach (var structure in _structures)
            if (structure.Owner == owner && !structure.IsDead && !structure.IsUnderConstruction)
#if NEX_BETA
                if (!structure.Disconnected)
#endif
                total += BuildingCatalog.Get(structure.Type).Power;

        return total;
    }

    /// <summary>发电类建筑提供的电力总量（正数部分）。</summary>
    public int PowerOutputFor(int owner)
    {
        var total = 0;
        foreach (var structure in _structures)
        {
            if (structure.Owner != owner || structure.IsDead || structure.IsUnderConstruction)
                continue;

#if NEX_BETA
            if (structure.Disconnected) continue;
#endif
            var power = BuildingCatalog.Get(structure.Type).Power;
            if (power > 0)
                total += power;
        }

        return total;
    }

    /// <summary>用电建筑消耗的电力总量（负数部分取绝对值）。</summary>
    public int PowerUsageFor(int owner)
    {
        var total = 0;
        foreach (var structure in _structures)
        {
            if (structure.Owner != owner || structure.IsDead || structure.IsUnderConstruction)
                continue;

#if NEX_BETA
            if (structure.Disconnected) continue;
#endif
            var power = BuildingCatalog.Get(structure.Type).Power;
            if (power < 0)
                total -= power;
        }

        return total;
    }

    /// <summary>电力是否充足：净值为负说明发电量跟不上用电量。</summary>
#if NEX_BETA
    public bool HasPower(int owner) => !(owner==Scenario.PlayerOwner && BlackoutDrill) && !InBlackout(owner) && PowerFor(owner)>=0;
#else
    public bool HasPower(int owner) => PowerFor(owner) >= 0;
#endif

    /// <summary>电力不足时生产和施工都降速，这是本作唯一的电力惩罚。</summary>
    public float SpeedFactorFor(int owner) =>
#if NEX_BETA
        BuildSpeedFactor * PowerSpeedFactorFor(owner);

    private float PowerSpeedFactorFor(int owner) =>
        BattleRules.Active is {Timing:true} rules ? ProductionPower(owner,rules) :
#endif
        HasPower(owner) ? 1f : LowPowerSpeedFactor;

    /// <summary>把某个建筑的生产队列里最新一项的进度（0~1），没有任务时返回 -1。</summary>
    public float ProductionProgress(Structure structure)
    {
        foreach (var job in _production)
            if (job.StructureId == structure.Id)
                return 1f - job.Remaining / job.Total;

        return -1f;
    }

    /// <summary>航母自己的生产队列进度（0~1），没有任务时返回 -1。</summary>
    public float ProductionProgress(Unit carrier)
    {
        foreach (var job in _production)
            if (job.CarrierUnitId == carrier.Id)
                return 1f - job.Remaining / job.Total;

        return -1f;
    }

    /// <summary>某座工厂里某一种产品的生产进度（0~1），没在造它时返回 -1。</summary>
    public float ProductionProgress(Structure structure, string unitType)
        => ProductProgress(structure.Id, -1, unitType);

    /// <summary>某艘航母里某一种产品的生产进度（0~1），没在造它时返回 -1。</summary>
    public float ProductionProgress(Unit carrier, string unitType)
        => ProductProgress(-1, carrier.Id, unitType);

    private float ProductProgress(int structureId, int carrierUnitId, string unitType)
    {
        foreach (var job in _production)
            if (job.StructureId == structureId && job.CarrierUnitId == carrierUnitId
                && job.UnitType == unitType)
                return 1f - job.Remaining / job.Total;

        return -1f;
    }

    /// <summary>某个建筑排队中的生产数量（含正在生产的那个），用于图标上的数量角标。</summary>
    public int ProductionQueueCount(Structure structure)
    {
        var count = 0;
        foreach (var job in _production)
            if (job.StructureId == structure.Id)
                count++;

        return count;
    }

    /// <summary>某座工厂里某一种产品的排队数量：多产品面板上每种产品各自显示角标。</summary>
    public int ProductionQueueCount(Structure structure, string unitType)
    {
        var count = 0;
        foreach (var job in _production)
            if (job.StructureId == structure.Id && job.UnitType == unitType)
                count++;

        return count;
    }

    /// <summary>航母自己排队的生产数量（含正在生产的那个）。</summary>
    public int ProductionQueueCount(Unit carrier)
    {
        var count = 0;
        foreach (var job in _production)
            if (job.CarrierUnitId == carrier.Id)
                count++;

        return count;
    }

    /// <summary>航母上某一种产品的排队数量，用于图标角标。</summary>
    public int ProductionQueueCount(Unit carrier, string unitType)
    {
        var count = 0;
        foreach (var job in _production)
            if (job.CarrierUnitId == carrier.Id && job.UnitType == unitType)
                count++;

        return count;
    }

    /// <summary>
    /// 下达生产指令：扣钱并排队，建筑仍在施工、资金不足或队列已满时返回 false。
    /// unitType 为空时生产该工厂的第一种产品（兵营默认 GI、兵工厂默认灰熊）。
    /// </summary>
    public bool EnqueueProduction(Structure structure) => EnqueueProduction(structure, null);

    public bool EnqueueProduction(Structure structure, string? unitType)
        => QueueProduct(structure, unitType, false);

#if NEX_BETA
    public bool QueueSidebarUnit(Structure structure, string unitType)
        => QueueProduct(structure, unitType, true);
#endif

    private bool QueueProduct(Structure structure, string? unitType, bool payOverTime)
    {
        if (structure.IsUnderConstruction)
            return false;

        var product = unitType is null ? FirstProductFor(structure.Type) : ProductCatalog.Get(unitType);
        if (product is null || product.FactoryType != BuildingCatalog.FactoryKind(structure.Type))
            return false;

        // 科技树前置没建成时不能下单（例如没有作战实验室就造不了光棱坦克）
        if (!IsProductUnlocked(structure.Owner, product.UnitType))
            return false;

        var cost = ProductionCostFor(structure.Owner, product);
        if ((!payOverTime && CreditsFor(structure.Owner) < cost)
            || ProductionQueueCount(structure, product.UnitType) >= MaxProductionQueue)
            return false;

        // 机场只造陆基飞机：舰载型归航母自己的生产线，两边不互相代造
        if (ProductCatalog.NeedsBerth(product.UnitType))
        {
            if (product.CarrierDeck)
                return false;

            if (!HasFreeAirfieldBerth(structure.Owner))
                return false;
        }

        if (!payOverTime) TrySpendCredits(structure.Owner, cost);
        _production.Add(new ProductionJob
        {
            StructureId = structure.Id,
            UnitType = product.UnitType,
            Remaining = product.Time,
            Total = product.Time,
            Paid = payOverTime ? 0 : cost,
#if NEX_BETA
            Bill = payOverTime ? new ProductionBill(cost, product.Time) : null,
#endif
        });
        return true;
    }

    /// <summary>
    /// 航母自己造舰载机：只接舰载型订单，出厂后优先停回本舰甲板。
    /// 资金、科技与机位限制和机场下单一致。
    /// </summary>
    public bool EnqueueProduction(Unit carrier, string? unitType = null)
        => QueueProduct(carrier, unitType, false);

#if NEX_BETA
    public bool QueueSidebarUnit(Unit carrier, string unitType)
        => QueueProduct(carrier, unitType, true);
#endif

    private bool QueueProduct(Unit carrier, string? unitType, bool payOverTime)
    {
        if (carrier.IsDead || !IsCarrier(carrier))
            return false;

        var products = ProductCatalog.ForCarrier();
        var product = unitType is null ? (products.Length > 0 ? products[0] : null) : ProductCatalog.Get(unitType);
        if (product is null || !product.CarrierDeck)
            return false;

        if (!IsProductUnlocked(carrier.Owner, product.UnitType))
            return false;

        if ((!payOverTime && CreditsFor(carrier.Owner) < product.Cost)
            || ProductionQueueCount(carrier, product.UnitType) >= MaxProductionQueue)
            return false;

        if (!HasFreeCarrierBerth(carrier.Owner))
            return false;

        if (!payOverTime) TrySpendCredits(carrier.Owner, product.Cost);
        _production.Add(new ProductionJob
        {
            StructureId = -1,
            CarrierUnitId = carrier.Id,
            UnitType = product.UnitType,
            Remaining = product.Time,
            Total = product.Time,
            Paid = payOverTime ? 0 : product.Cost,
#if NEX_BETA
            Bill = payOverTime ? new ProductionBill(product.Cost, product.Time) : null,
#endif
        });
        return true;
    }

    /// <summary>某类工厂的默认产品：建造栏以外的入口（如建筑面板只点一下）用它下单。</summary>
    private static ProductDefinition? FirstProductFor(string factoryType)
    {
        // 苏军兵营/战车工厂/船坞与盟军同类建筑共用一张产品表
        var products = ProductCatalog.ForFactory(BuildingCatalog.FactoryKind(factoryType));
        return products.Length > 0 ? products[0] : null;
    }

    /// <summary>某个归属下所有工厂与航母排队中的某种产品总数，用于建造按钮上的队列角标。</summary>
    public int QueuedCountFor(int owner, string unitType)
    {
        var count = 0;
        foreach (var job in _production)
            if (JobOwner(job) == owner && job.UnitType == unitType)
                count++;

        return count;
    }

    /// <summary>
    /// 某个归属正在生产的那种产品的进度（0~1），没有工厂在造它时返回 -1。
    /// 同一产品有多座工厂时取最靠前的那一项，与队列里的执行顺序一致。
    /// </summary>
    public float ProductionProgressFor(int owner, string unitType)
    {
        foreach (var job in _production)
        {
            if (JobOwner(job) != owner || job.UnitType != unitType)
                continue;

            return 1f - job.Remaining / job.Total;
        }

        return -1f;
    }

    /// <summary>取消最新排队的一个单位并退还造价；没有可取消的任务时返回 false。</summary>
    public bool CancelProduction(int owner, string unitType)
    {
        for (var i = _production.Count - 1; i >= 0; i--)
        {
            var job = _production[i];
            if (JobOwner(job) != owner || job.UnitType != unitType)
                continue;

            return CancelJobAt(i);
        }

        return false;
    }

    /// <summary>取消某座工厂里最新排队的一种产品并退款。</summary>
    public bool CancelProduction(Structure structure, string unitType)
        => CancelJob(structure.Id, -1, unitType);

    /// <summary>取消某艘航母上最新排队的一种产品并退款。</summary>
    public bool CancelProduction(Unit carrier, string unitType)
        => CancelJob(-1, carrier.Id, unitType);

    private bool CancelJob(int structureId, int carrierUnitId, string unitType)
    {
        for (var i = _production.Count - 1; i >= 0; i--)
        {
            var job = _production[i];
            if (job.StructureId != structureId || job.CarrierUnitId != carrierUnitId
                || job.UnitType != unitType)
                continue;

            return CancelJobAt(i);
        }

        return false;
    }

    private bool CancelJobAt(int index)
    {
        var job = _production[index];
        var product = ProductCatalog.Get(job.UnitType);
        if (product is null)
            return false;

        // 退款退给下单的那个归属；生产者已经不在时退回玩家钱包（与旧行为一致）
        var owner = JobOwner(job);
        if (owner < 0)
            owner = Scenario.PlayerOwner;

        _production.RemoveAt(index);
        // 按实际支付金额退款，避免工业工厂折扣被取消订单刷钱
#if NEX_BETA
        AddCredits(owner, job.Paid, LedgerEntry.Refund);
#else
        AddCredits(owner, job.Paid);
#endif
        return true;
    }

    /// <summary>生产任务归属：工厂看建筑、航母看单位；生产者已经不在时返回 -1。</summary>
    private int JobOwner(ProductionJob job)
    {
        if (job.CarrierUnitId >= 0)
        {
            var carrier = FindCarrier(job.CarrierUnitId);
            return carrier is not null && !carrier.IsDead ? carrier.Owner : -1;
        }

        return FindStructure(job.StructureId)?.Owner ?? -1;
    }

    /// <summary>刚出厂的单位图标还能高亮多久（秒）；0 表示没有提示。</summary>
    public float ReadyFlashLeft(int owner, string unitType)
    {
        foreach (var notice in _readyNotices)
            if (notice.Owner == owner && notice.UnitType == unitType)
                return notice.Remaining;

        return 0f;
    }

    /// <summary>给生产建筑设置集结点：之后出厂的单位会自动寻路走过去。</summary>
    public void SetRallyPoint(Structure structure, float x, float y)
    {
        if (!structure.IsDead)
            structure.SetRally(x, y);
    }

    public Unit Spawn(string type, int owner, float x, float y, float speed, float? maxHpOverride = null)
    {
#if NEX_BETA
        return SpawnProfile(OriginalUnits.Active?.Profile(type, FactionOf(owner)) ?? type, owner, x, y, speed, maxHpOverride);
    }

    /// <summary>地图已有精确单位编号时，直接按该编号对应的资料生成，避免按当前所有者二次换型。</summary>
    public Unit SpawnProfile(string type, int owner, float x, float y, float speed, float? maxHpOverride = null)
    {
#endif
        var (maxHp, range, damage, cooldown) = GetCombatStats(type);

        // 调试布景可以指定更厚的耐久上限，测试靶不会几发就被打下来
        if (maxHpOverride is { } overrideHp)
            maxHp = MathF.Max(1f, overrideHp);

        // 步兵与载具的移动速度都优先取各自的规则表，规则里没有该类型时才用布景传入的速度
        var infantryRule = InfantryRules.Get(type);
        var vehicleRule = UnitRules.Get(type);
        var actualSpeed = infantryRule?.Speed ?? vehicleRule?.Speed ?? speed;

        // UnitCatalog 根据当前单位的运动参数将旋转速度换算为度/秒。
#if NEX_BETA
        bool wildlife = infantryRule?.Wildlife == true;
        if (wildlife) owner = NeutralOwner;
        int id = wildlife ? _nextNeutralId-- : _nextUnitId++;
#else
        int id = _nextUnitId++;
#endif
        var unit = new Unit(id, type, owner, x, y, actualSpeed, maxHp, range, damage, cooldown,
            UnitCatalog.BodyTurnRateFor(type), UnitCatalog.TurretTurnRateFor(type),
            UnitCatalog.IdleTurretTurnRateFor(type));

        // 武器段决定这一门炮打什么抛射体、带什么弹头；单位段决定它吃哪一级护甲。
        // 步兵也可以配置主武器段（磁暴步兵的电击、辐射工兵的辐射弹头）。
        var weaponRule = WeaponRules.Get(vehicleRule?.PrimaryWeapon ?? infantryRule?.PrimaryWeapon);

#if NEX_BETA
        // 音效层按武器段名挑开火声；步兵与载具的主武器名字来源不同，这里统一记账
        unit.ConfigureWeaponName(vehicleRule?.PrimaryWeapon ?? infantryRule?.PrimaryWeapon);
        unit.Targetable = infantryRule?.Targetable ?? true;
        if (wildlife)
        {
            unit.IsWildlife = true;
            unit.InitializeAbilities();
            unit.NeutralIndex = _neutralInfantry.Count;
            _neutralInfantry.Add(unit);
            _neutralById.Add(unit.Id,unit);
            return unit;
        }
#endif

        // 射高上限：普通单位取主武器；飞机对空看副武器（对空导弹），对地炸弹不限制

        // 双管单位（天启）一次攻击打两发，弹数取自 rules 的 Salvo，武器段的 Burst 也认
        unit.ConfigureSalvo(Math.Max(vehicleRule?.Salvo ?? 1, weaponRule?.Burst ?? 1));

        // 重型载具能把树木/碎石压平，轻型车辆与步兵会被这类障碍挡住
        unit.ConfigureDecorationCrushing(UnitCatalog.CrushesDecorations(type));

        // 悬浮单位（机器人坦克 / 火箭飞行兵）：绘制时抬离地面，并允许越过水面
        unit.ConfigureHover(vehicleRule?.Hover ?? infantryRule?.Hover ?? false);

        // 原有的行进转向开关。载具启用 StopToTurn 时优先执行停车转向。
        unit.ConfigureTurnWhileMoving(vehicleRule?.TurnWhileMoving ?? false);

        // 抛壳：Casing=yes 用程序化弹壳，写了美术名则交给渲染层找素材
        unit.ConfigureCasing(vehicleRule?.EjectsCasing ?? false, vehicleRule?.CasingArt);

        // 开火抖动：幅度与时长都来自 rules，0 幅度等于不抖
        unit.ConfigureFireShake(vehicleRule?.FireShake ?? Unit.DefaultFireShake,
            vehicleRule?.FireShakeTime ?? Unit.DefaultFireShakeTime);

        // 运输占位与吨位：Size 决定上船占多少容量，Weight 决定多难被爆炸掀翻
        unit.ConfigureSizeAndWeight(vehicleRule?.Size ?? 3, vehicleRule?.Weight ?? 3.5f);

        // 幻影坦克：待机时伪装成树，移动或开火时显形
        unit.ConfigureDisguise(vehicleRule?.DisguisesAsTree ?? false);

        // 散射防空：神盾巡洋舰一次齐射可以分打多个空中目标；并且只认空中目标
        unit.ConfigureScatter(vehicleRule?.ScatterTargets ?? 1);
        unit.ConfigureAirTargetsOnly(vehicleRule?.AirTargetsOnly ?? false);

        // 冲锋碾压：战斗要塞交战时直接压上敌方步兵所在格
        unit.ConfigureRamming(vehicleRule?.RamsTargets ?? false);

        // 船只（Naval=yes）只能走水面；Passengers 是它的载员容量
        unit.ConfigureTransport(vehicleRule?.Naval ?? false, vehicleRule?.Passengers ?? 0);

        // 战斗要塞这类载员位只收步兵，载具与船只不能上车
        unit.ConfigurePassengerFilter(vehicleRule?.PassengersInfantryOnly ?? false);

        // 多功能步兵车：炮塔与武器随车内步兵切换
        unit.ConfigureIfv(vehicleRule?.Ifv ?? false);

        // 军衔许可：矿车、基地车这类功能性单位（CanPromote=no）不积累经验、也不会升级
        unit.ConfigurePromotion(vehicleRule?.CanPromote ?? true);

        // 固定翼飞机：直线飞行、无视地面阻挡，弹药打光后返航装填
        if (vehicleRule is { Aircraft: true })
        {
            unit.ConfigureAircraft(vehicleRule.FlightAltitude, vehicleRule.Ammo, vehicleRule.AirAmmo);

#if NEX_BETA
            // 基洛夫飞艇这类原版没有 Ammo= 的飞行单位：弹药无限，不返航装填
            unit.ConfigureInfiniteAmmo(vehicleRule.InfiniteAmmo);
#endif

            // 直升机：改用悬停移动，抵达后停在空中而不是绕圈
            if (vehicleRule.Helicopter)
                unit.ConfigureHelicopter(true);
        }

        ConfigureLoadout(unit,type,weaponRule);

#if NEX_BETA
        // 原版资料中的 SelfHealing 在 SetupTraining 中与晋升能力合并。
        unit.ConfigureSelfHealing(vehicleRule?.SelfHealing ?? false);
#endif

        // 潜艇与反潜：潜航潜艇只有 AntiSub 武器锁得到；鱼鹰这类反潜机只对潜艇出手
        var secondaryWeaponRule = WeaponRules.Get(vehicleRule?.SecondaryWeapon);
        unit.ConfigureSubmarine(vehicleRule?.Submarine ?? false);
        unit.ConfigureAntiSub(
            weaponRule?.AntiSub == true || secondaryWeaponRule?.AntiSub == true
                || (vehicleRule?.AntiSub ?? false),
            vehicleRule?.AntiSubOnly ?? false);

        // 体积碰撞：单位每次迈步前问世界层「前面有没有别的车挡着」，自己不必认识地图与同伴
#if NEX_BETA
        unit.CrashWorld=this;
        if (!unit.IsAircraft) unit.TerrainProbe = PathfinderFor(unit);
        else unit.FlightTerrain = _flightTerrain;
#endif
        unit.BlockedByUnit = (float candidateX, float candidateY, out Unit? blocker) =>
            IsBlockedByOtherUnit(unit, candidateX, candidateY, out blocker);

        if (infantryRule is { CanDeploy: true })
            unit.ConfigureDeployment(infantryRule.DeployedRange, infantryRule.DeployedDamage,
                infantryRule.DeployedCooldown);

        // 步兵特殊技能：只打步兵、C4、渗透、超时空传送、心灵控制
        if (infantryRule is { } infantrySkills)
        {
            unit.ConfigureTargetsInfantryOnly(infantrySkills.TargetsInfantryOnly);
            unit.ConfigureC4(infantrySkills.C4);
            unit.ConfigureTeleporter(infantrySkills.Teleporter);
            unit.ConfigureInfiltrator(infantrySkills.Infiltrator);
            unit.ConfigureMindControl(infantrySkills.MindController);
        }

        // 死亡自爆：自爆卡车（载具）与恐怖分子（步兵）共用一套配置
        var deathDamage = vehicleRule?.DeathExplosionDamage ?? infantryRule?.DeathExplosionDamage ?? 0f;
        var deathRadius = vehicleRule?.DeathExplosionRadius ?? infantryRule?.DeathExplosionRadius ?? 0f;
        var deathWarhead = vehicleRule?.DeathExplosionWarhead ?? infantryRule?.DeathExplosionWarhead;
        if (deathDamage > 0f)
            unit.ConfigureDeathExplosion(deathDamage, deathRadius, WarheadRules.Get(deathWarhead));

        // 基地车（原版 DeploysInto）：展开完成后会替换成基地主建筑，而不是只换个开火姿态
        if (vehicleRule?.DeployInto is { } deployInto)
            unit.ConfigureStructureDeployment(deployInto);

#if NEX_BETA
        unit.InitializeAbilities();
        unit.SetupTraining();
        unit.PrepareSpawns(SpawnFrame);
        if (IsCarrier(unit) && unit.Ability is {Craft:not null} hangar) AddHangar(unit,hangar);
#endif
        _units.Add(unit);
#if !NEX_BETA
        NoteAbilities(unit);
#else
        _spawnedTypes.Add(unit.Type);
        TrackWater(unit);
#endif

        // 新单位马上记入占格表与碰撞粗格，同一次生产里连续出厂的单位就不会抢同一格
        MarkUnitCell(unit);
        AddUnitToBuckets(unit);

        if (unit.Type == "harv")
            OrderHarvest(unit);

        // 自带子机（驱逐舰背上的鱼鹰）：出厂时直接停到母舰甲板机位上，
        // 之后由母舰自动放飞/回收，玩家不能选中也造不出来
        if (vehicleRule is { Spawns: { Length: > 0 } spawnedType } && !vehicleRule.Carrier)
            SpawnDockedChild(unit, spawnedType);

        return unit;
    }

    /// <summary>
    /// 给自带子机的母舰补一架停在 0 号甲板机位上的子机。
    /// 子机只认这艘母舰：不占机场/航母机位，不参与生产队列，也不会被改派到别处。
    /// </summary>
    private Unit SpawnDockedChild(Unit mother, string type)
        => SpawnOnDeck(mother, type, 0, spawned: true);

#if NEX_BETA
    /// <summary>沙盘布景用，按实际空位生成可操纵的舰载机。</summary>
    public Unit? SpawnParkedAircraft(string type, Unit carrier)
    {
        if (carrier.IsDead || !IsCarrier(carrier) || UnitRules.Get(type) is not { Aircraft: true }
            || FindFreeCarrierPad(carrier) is not { } pad)
            return null;
        return SpawnOnDeck(carrier, type, pad.Index, spawned: false);
    }
#endif

    private Unit SpawnOnDeck(Unit mother, string type, int index, bool spawned)
    {
        var slot = CarrierPadPosition(mother, index);
        var child = Spawn(type, mother.Owner, slot.X, slot.Y, DefaultSpeed(type));

        child.ConfigureSpawned(spawned);
        child.SetHomeCarrier(mother.Id);
        child.SetParkedPad(slot.Index);
        child.SetDeckHeight(slot.Height);
        child.SetBodyAngle(mother.BodyAngle);

        return child;
    }

    /// <summary>
    /// 在机场的空机位上直接停好一架飞机：沙盘开局布景用，玩家一进游戏就能选中试飞。
    /// 没有空机位时返回 null。
    /// </summary>
    public Unit? SpawnParkedAircraft(string type, Structure airfield)
    {
        var pad = FindFreeAirfieldPad(airfield);
        if (pad is null)
            return null;

        var unit = Spawn(type, airfield.Owner, pad.Value.X, pad.Value.Y, DefaultSpeed(type));
        unit.SetHomeAirfield(airfield.Id);
        unit.SetParkedPad(pad.Value.Index);
        return unit;
    }

    /// <summary>
    /// 手动召回：让选中的飞机立刻改以指定机场为母机场并返航降落。
    /// 已经在机场里停着的飞机不处理。
    /// </summary>
    public void OrderAircraftReturn(IEnumerable<Unit> aircraft, Structure airfield)
    {
        foreach (var unit in aircraft)
        {
            if (!unit.IsAircraft || unit.IsDead || unit.IsLoaded || !unit.IsAirborne)
                continue;

            if (unit.Owner != airfield.Owner)
                continue;

            unit.SetHomeAirfield(airfield.Id);
            _returningAircraft.Add(unit.Id);

            // 内部返航不走 OrderMove，避免把返航标记清掉；靠近机场后由返航逻辑分配机位降落
            unit.SetMovePriority(++_moveOrderSequence);
            unit.MoveAlong(new[] { (airfield.CenterX, airfield.CenterY) });
        }
    }

    /// <summary>
    /// 手动召回：让选中的飞机改以指定航母为母舰并返航，落到甲板机位上。
    /// 航母会移动，因此返航目标每帧按它当前的位置重算；落舰后飞机跟着航母一起走。
    /// </summary>
    public void OrderAircraftReturn(IEnumerable<Unit> aircraft, Unit carrier)
    {
        if (!IsCarrier(carrier))
            return;

        foreach (var unit in aircraft)
        {
            if (!unit.IsAircraft || unit.IsDead || unit.IsLoaded || !unit.IsAirborne)
                continue;

            if (unit.Owner != carrier.Owner)
                continue;

            unit.SetHomeCarrier(carrier.Id);
            _returningAircraft.Add(unit.Id);

            // 同机场返航：不走 OrderMove，靠近后由返航逻辑分配甲板机位降落
            unit.SetMovePriority(++_moveOrderSequence);
            unit.MoveAlong(new[] { (carrier.X, carrier.Y) });
        }
    }

    /// <summary>
    /// 按单位类型给出耐久、射程、伤害与开火间隔：载具优先取 UnitRules（rules(md).ini），
    /// 步兵取 InfantryRules（rules.ini），都没有的类型用通用兜底值。
    /// </summary>
    private static void ConfigureLoadout(Unit unit,string type,WeaponRule? weaponRule)
    {
        var vehicleRule=UnitRules.Get(type);
        var infantryRule=InfantryRules.Get(type);
        var attackCeiling=weaponRule?.MaxAltitude;
        unit.ConfigureWeapon(ProjectileRules.Get(weaponRule?.Projectile),
            WarheadRules.Get(weaponRule?.Warhead));

#if NEX_BETA
        // 对空副武器（原版 Secondary=FlakTrackAAGun / FlakWeapon / MammothTusk）：
        // 地面与水面单位打飞机时改用这一门炮。飞机自带的对空导弹走上面的双挂载逻辑，不在这里处理
        if (vehicleRule is { Aircraft: false, AntiAirSecondary: true })
            unit.BindAntiAir(vehicleRule.SecondaryWeapon);
        else if (infantryRule is { AntiAirSecondary: true })
            unit.BindAntiAir(infantryRule.SecondaryWeapon);
#endif

        // IFV 空车出厂：套上默认导弹档（0 号炮塔）；后续上下客再刷新
        unit.RefreshIfvMode();

        // 飞机两套武器：主武器对地、副武器对空，各自有伤害/射程/间隔与弹道
        if (vehicleRule is { Aircraft: true })
        {
            var groundWeapon = WeaponRules.Get(vehicleRule.PrimaryWeapon);
            var airWeapon = WeaponRules.Get(vehicleRule.SecondaryWeapon);

            unit.ConfigureAircraftWeapons(
                groundWeapon?.Damage ?? vehicleRule.Damage,
                groundWeapon?.Range ?? vehicleRule.Range,
                groundWeapon?.Cooldown ?? vehicleRule.Cooldown,
                ProjectileRules.Get(groundWeapon?.Projectile),
                WarheadRules.Get(groundWeapon?.Warhead),
                airWeapon?.Damage ?? vehicleRule.Damage,
                airWeapon?.Range ?? vehicleRule.Range,
                airWeapon?.Cooldown ?? vehicleRule.Cooldown,
                ProjectileRules.Get(airWeapon?.Projectile),
                WarheadRules.Get(airWeapon?.Warhead));

            attackCeiling = airWeapon?.MaxAltitude;
        }

        unit.ConfigureAttackAltitude(attackCeiling);

        // 炮塔开火动画（光棱坦克的 sreftur1~3）：帧数来自美术规则，0 表示没有动画
        unit.ConfigureTurretAnimation(UnitArtRules.Get(type)?.TurretAnimFrames ?? 0);

        // 无炮塔、炮口朝前的单位（驱逐舰）：必须船头对准目标才能开炮
        unit.ConfigureMustFaceTarget(vehicleRule?.MustFaceTarget ?? false);

        // 飞机的盘旋 / 投弹 / 返航手感逐机型可调（鱼鹰这类小机体需要更小的盘旋圈）
        unit.ConfigureAircraftFlight(
            vehicleRule?.AircraftArriveRadius ?? 1.2f,
            vehicleRule?.BombRunDistance ?? 3.2f,
            vehicleRule?.BombReleaseCone ?? 0.45f,
            vehicleRule?.LoiterSeconds ?? 8f);

        unit.ConfigureArmor(vehicleRule?.ArmorTier ?? 0);
    }

    private static (float MaxHp, float Range, float Damage, float Cooldown) GetCombatStats(string type)
    {
        if (UnitRules.Get(type) is { } vehicle)
            return (vehicle.MaxHp, vehicle.Range, vehicle.Damage, vehicle.Cooldown);

        if (InfantryRules.Get(type) is { } infantry)
            return (infantry.MaxHp, infantry.Range, infantry.Damage, infantry.Cooldown);

        return (100f, 4.5f, 34f, 0.9f);
    }

    /// <summary>
    /// 基地车展开完成：把它从单位表里摘掉，在原地换成对应的主建筑。
    /// 落点被挡住时收回展开动作，基地车留在场上，之后还能再试或先挪开。
    /// </summary>
    private void ConvertDeployedVehicles()
    {
        List<Unit>? converted = null;
        List<Unit>? blocked = null;

#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Deploy))
#else
        foreach (var unit in _units)
#endif
        {
            var type = unit.DeployInto;
            if (type is null || unit.IsDead || !unit.IsDeployed)
                continue;

            if (TryPlaceDeployedStructure(type, unit))
                (converted ??= new List<Unit>()).Add(unit);
            else
                (blocked ??= new List<Unit>()).Add(unit);
        }

        if (converted is null && blocked is null)
            return;

        if (blocked is not null)
            foreach (var unit in blocked)
                unit.AbortDeploy();

        if (converted is not null)
        {
            foreach (var unit in converted)
            {
                _units.Remove(unit);
                _selection.Remove(unit);
                foreach (var group in _controlGroups.Values)
                    group.Remove(unit);

                _chaseTimers.Remove(unit.Id);
                _retreatTimers.Remove(unit.Id);
            }

            RebuildUnitCells();
        }
    }

    /// <summary>
    /// 把基地主建筑打包回基地车：先倒放建造动画（施工进度往回走），动画走完才换成车。
    /// targetX / targetY 是打包完成后基地车要开去的格子。
    /// 建筑未完工、正在打包，或占地里站着别的单位时不能打包，避免把同伴压进车里。
    /// </summary>
    public bool BeginPackStructure(Structure structure, float targetX, float targetY)
    {
#if NEX_BETA
        if (!AllowMcvRedeploy) return false;
#endif
        if (structure.IsDead || structure.IsUnderConstruction || structure.IsPacking
            || !BuildingCatalog.IsConstructionYard(structure.Type))
            return false;

        for (var ty = structure.Y; ty < structure.Y + structure.Height; ty++)
            for (var tx = structure.X; tx < structure.X + structure.Width; tx++)
                if (HasUnitAt(tx, ty))
                    return false;

        // 打包动画和展开时用同一套动画：倒放一遍正好走完完整长度
        structure.BeginPacking(DeployBuildupSeconds, targetX, targetY);
        return true;
    }

    /// <summary>倒放建造动画；进度走到 0 时把建筑换成基地车，需要的话直接开往目标点。</summary>
    private void UpdatePacking(float dt)
    {
        List<Structure>? packed = null;
        foreach (var structure in _structures)
        {
            if (!structure.IsPacking || structure.IsDead)
                continue;

            if (structure.AdvancePacking(dt))
                (packed ??= new List<Structure>()).Add(structure);
        }

        if (packed is null)
            return;

        foreach (var structure in packed)
            CompletePack(structure);
    }

    /// <summary>打包动画播完：建筑从场上移除，基地车在占地中心出生并成为当前选中单位。</summary>
    private void CompletePack(Structure structure)
    {
        // 打包收起是有序撤离，不是战损：记下编号，表现层不会在原地留废墟焦痕
        _dismantled.Add(structure.Id);
#if NEX_BETA
        RemoveBomb(structure);
#endif
#if NEX_BETA
        ObstacleRevision++;
#endif
        _structures.Remove(structure);
        UnindexStructure(structure);
#if NEX_BETA
        _gapPresenceDirty = true;
#endif
        bool follow = SelectedStructure == structure;
        if (follow)
            SelectedStructure = null;

        _repairs.Remove(structure.Id);

        // 4×4 占地没有正中的单格：取靠中心的这一格，让车体落在格心；
        // 还原出来的基地车跟着建筑的归属走：苏军玩家与苏军电脑都还原成苏军基地车，
        // 否则电脑打包一次就会混进一辆盟军基地车，展开后连苏军科技树都接不上
#if NEX_BETA
        var mcvType = FactionOf(structure.Owner) == Faction.Soviet ? "smcv" : "amcv";
#else
        const string mcvType = "amcv";
#endif
        var mcv = Spawn(mcvType, structure.Owner, structure.X + structure.Width / 2f - 0.5f,
            structure.Y + structure.Height / 2f - 0.5f, 0f);
#if NEX_BETA
        if (Experience.KeepMcvHealth) mcv.InheritStructureHealth(structure);
        follow |= !Experience.RespectSelection;
#else
        follow = true;
#endif
        OrderMove(mcv, structure.PackTargetX, structure.PackTargetY);

        // 只有玩家自己的建筑才接管选中：电脑打包换出来的基地车不该抢走玩家的选择
        if (structure.Owner == Scenario.PlayerOwner && follow)
            Select(mcv);

        RebuildUnitCells();
    }

    /// <summary>
    /// 某个归属的阵营：玩家看主菜单选择的 <see cref="PlayerFaction"/>，
    /// 电脑以注入的 AI 为准（遭遇战里它就是对家），没有 AI 时按对面阵营算。
    /// </summary>
    private Faction FactionOf(int owner)
    {
        if (owner == Scenario.PlayerOwner)
            return PlayerFaction;

        if (EnemyAi is { } ai && ai.Owner == owner)
            return ai.Faction;

#if NEX_BETA
        return PlayerFaction == Faction.Soviet ? Faction.Allied : Faction.Soviet;
#else
        return Faction.Allied;
#endif
    }

    /// <summary>
    /// 在基地车当前位置放下主建筑：以车体中心为 4×4 占地的中心，位置必须一次对上，
    /// 不再向四周找空位——展开要求车体周围那一圈 4×4 格子本来就全空，
    /// 站得不够宽敞时展开会被收回，玩家得先把车挪到开阔地。
    /// 落下的主建筑从施工状态开始，工期缩到建造动画的长度，车体消失后正好接上 Buildup。
    /// </summary>
    private bool TryPlaceDeployedStructure(string type, Unit unit)
    {
        var definition = BuildingCatalog.Get(type);
        var baseX = (int)MathF.Floor(unit.X - definition.Width / 2f + 0.5f);
        var baseY = (int)MathF.Floor(unit.Y - definition.Height / 2f + 0.5f);

#if NEX_BETA
        // 先验证完整地基，避免失败的展开清掉坡面上的树木和碎石。
        if (CheckBuildSite(baseX, baseY, definition.Width, definition.Height,
                allowDecorations: true) != BuildSiteStatus.Ready)
            return false;
#endif
        // 占地里的树/碎石先清掉：车体就地展开，不能因为脚边有一棵树就展不开
        if (HasOtherUnitInside(unit, baseX, baseY, definition.Width, definition.Height))
            return false;

        for (var ty = baseY; ty < baseY + definition.Height; ty++)
            for (var tx = baseX; tx < baseX + definition.Width; tx++)
                ClearDecoration(tx, ty);

        if (!CanPlace(baseX, baseY, definition.Width, definition.Height))
            return false;

        var structure = PlaceStructure(type, unit.Owner, baseX, baseY, definition.Width, definition.Height, 0,
            complete: false);
        if (structure is null)
            return false;

        // 展开不按建筑目录里的正常工期走：跳过动画开头那段静止等待，
        // 剩下的帧按原速播完的那一刻正好完工
        structure.SetBuildupSkipSeconds(DeployBuildupSkipSeconds);
        float duration=DeployBuildupSeconds - DeployBuildupSkipSeconds;
#if NEX_BETA
        if (Experience.KeepMcvHealth && BuildingCatalog.IsConstructionYard(type))
            structure.InheritDeploymentHealth(unit.Hp/unit.MaxHp);
        float configured=ProductionClock.Read(BattleRules.For(type)?.Data[ProductionClock.DeployKey]);
        if(configured>0)duration=configured;
#endif
        structure.SetBuildSeconds(duration);
        return true;
    }

    /// <summary>落点上是否站着别的单位（展开中的基地车自己除外），避免把同伴压进楼里。</summary>
    private bool HasOtherUnitInside(Unit? self, int x, int y, int width, int height)
    {
        foreach (var other in _units)
        {
            if (other == self || other.IsDead)
                continue;

            if (other.X >= x && other.X < x + width && other.Y >= y && other.Y < y + height)
                return true;
        }

        return false;
    }

    public void Select(Unit? unit)
    {
        _selection.Clear();
        if (unit is not null && unit.Selectable)
            _selection.Add(unit);
        if (unit is not null)
            SelectedStructure = null;
    }

    /// <summary>整组替换选择：框选结束和呼出编队时使用。</summary>
    public void SelectMany(IEnumerable<Unit> units)
    {
        _selection.Clear();
        foreach (var unit in units)
            if (unit.Selectable)
                _selection.Add(unit);

        if (_selection.Count > 0)
            SelectedStructure = null;
    }

    /// <summary>加选一个单位：Shift / Ctrl 点选与加框选时使用，已在选择里则不重复添加。</summary>
    public void AddToSelection(Unit unit)
    {
        if (!unit.Selectable || _selection.Contains(unit))
            return;

        _selection.Add(unit);
        SelectedStructure = null;
    }

    /// <summary>切换选中状态：Ctrl 点选可把单位从当前选择里摘掉。</summary>
    public void ToggleSelection(Unit unit)
    {
        if (!unit.Selectable)
            return;

        if (!_selection.Remove(unit))
            _selection.Add(unit);

        if (_selection.Count > 0)
            SelectedStructure = null;
    }

#if NEX_BETA
    /// <summary>一次手势中的每个有效单位仅切换一次。保留原队列顺序，再按拾取顺序加入新成员。</summary>
    public Unit? ModifySelection(IEnumerable<Unit> hits, bool toggle)
    {
        var before = new HashSet<Unit>(_selection);
        var seen = new HashSet<Unit>();
        var added = new List<Unit>();
        foreach (var unit in hits)
        {
            if (!unit.Selectable || unit.IsLoaded || !seen.Add(unit)) continue;
            if (!before.Contains(unit)) added.Add(unit);
        }

        if (toggle && seen.Count != 0) _selection.RemoveAll(seen.Contains);
        if (added.Count == 0) return null;
        SelectedStructure = null;
        _selection.AddRange(added);
        return added[0];
    }
#endif

    /// <summary>清空全部选择：点空地、框选落空时使用，建筑与单位一起取消。</summary>
    public void ClearSelection()
    {
        _selection.Clear();
        SelectedStructure = null;
    }

    /// <summary>把当前选择存成编队（Ctrl+数字）。选择为空时清掉该编队。</summary>
    public void AssignControlGroup(int number)
    {
        if (_selection.Count == 0)
        {
            _controlGroups.Remove(number);
#if NEX_BETA
            RememberTeam(number);
#endif
            return;
        }

        _controlGroups[number] = new(_selection);
#if NEX_BETA
        RememberTeam(number);
#endif
    }

    /// <summary>取编队里仍存活的单位，阵亡的成员在此自动剔除。</summary>
    public IReadOnlyList<Unit> ControlGroup(int number)
    {
        if (!_controlGroups.TryGetValue(number, out var group))
            return Array.Empty<Unit>();

        group.RemoveAll(unit => unit.IsDead);
        return group;
    }

    public bool HasControlGroup(int number) =>
        _controlGroups.TryGetValue(number, out var group) && group.Count > 0;

    /// <summary>
    /// 该单位所在编队的编号；不属于任何编队时返回 0。
    /// 给选中单位标编队号用，同一单位同时存进多个编队时以编号小的为准。
    /// </summary>
    public int ControlGroupIndexOf(Unit unit)
    {
#if NEX_BETA
        const int lastGroup=10;
#else
        const int lastGroup=9;
#endif
        for (var number = 1; number <= lastGroup; number++)
        {
            if (!_controlGroups.TryGetValue(number, out var group))
                continue;

            if (group.Contains(unit))
                return number;
        }

        return 0;
    }

    /// <summary>选中建筑（用于打开生产面板）；选中建筑时同时取消单位选择。</summary>
    public void SelectStructure(Structure? structure)
    {
        SelectedStructure = structure;
        if (structure is not null)
            _selection.Clear();
    }

    /// <summary>返回鼠标格坐标所在的建筑（占地矩形判定）。</summary>
    public Structure? PickStructure(float x, float y)
    {
        var cellX = (int)MathF.Floor(x);
        var cellY = (int)MathF.Floor(y);

        return LiveStructureAt(cellX, cellY);
    }

    /// <summary>返回距离指定格坐标最近的存活单位，超出半径则返回 null。</summary>
    public Unit? Pick(float x, float y, float radius)
    {
        Unit? best = null;
        var bestDistance = radius;

        foreach (var unit in _units)
        {
            if (unit.IsDead)
                continue;

            var dx = unit.X - x;
            var dy = unit.Y - y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance <= bestDistance)
            {
                best = unit;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>
    /// 玩家手动下达攻击指令：受令单位攻击目标，同时让目标闪一下。
    /// 自动索敌走的是 Unit.Attack，不经过这里，所以只有手动点目标才会出现闪烁提示。
    /// </summary>
    public void OrderAttack(IEnumerable<Unit> units, IDamageable target)
    {
        _ = TryOrderAttack(units,target);
    }

    public Unit? TryOrderAttack(IEnumerable<Unit> units, IDamageable target)
    {
        Unit? accepted = null;
        foreach (var unit in units)
        {
#if NEX_BETA
            if (unit.InMotion) continue;
#endif
            // 无武装采矿车忽略攻击。武装矿车中断采矿，攻击结束后恢复原任务。
            if (unit.Type == ProductCatalog.HarvesterType
#if NEX_BETA
                && unit.AttackDamage <= 0
#endif
                )
                continue;

            // 只打空的单位（神盾巡洋舰）不接受对地面/建筑/水面的攻击指令
#if NEX_BETA
            if (unit.IsLoaded || unit.IsDead || unit.RejectWeaponOrder(target,target.CenterX,target.CenterY)) continue;
            unit.RepairDestination=null;
            if (target is Structure building && !unit.CanTargetStructure(building)) continue;
            if (target is GroundTarget cell && !CanTargetCell(unit,cell.CenterX,cell.CenterY)) continue;
            if (target is Structure site && site.Owner!=unit.Owner &&
                ((unit.Type==ProductCatalog.EngineerType && !CanCapture(site) && !BombCommand(unit,site)) ||
                 (unit.IsInfiltrator && !CanOrderInfiltration(site)))) continue;
            if (target is Unit foe && Concealed(foe,unit.Owner)) continue;
            if (unit.AirTargetsOnly && target is not Unit { IsAirTarget: true })
#else
            if (unit.AirTargetsOnly && target is not Unit { IsAircraft: true })
#endif
                continue;

            // 警犬/狙击手只接受对步兵的强制攻击
            if (unit.TargetsInfantryOnly)
            {
                if (target is not Unit targetInfantry || targetInfantry.IsVehicle)
                    continue;
            }

            if (target is Unit targetUnit)
            {
                // 驱逐舰被点名攻击潜艇：主炮锁不到潜航目标，改为放飞背上的鱼鹰迎战。
                // 友方潜艇也允许打（和普通强制攻击一样，方便直接测试鱼鹰的反潜流程）；
                // 不点名时鱼鹰仍会自动索敌，但只挑敌方潜艇
                if (!unit.CanTargetUnit(targetUnit))
                {
                    if (targetUnit.IsSubmarine && LaunchSpawnedAircraftAt(unit, targetUnit))
                        accepted ??= unit;

                    continue;
                }

                // 被裂缝发生器掩盖的敌方单位不能被点名攻击
                if (targetUnit.Owner != unit.Owner && IsHiddenByGap(targetUnit))
                    continue;
            }

            accepted ??= unit;
#if NEX_BETA
            _plans.Remove(unit);
            if (unit.BoardingTransport != null) ClearBoarding(unit);
            if (unit.Type == ProductCatalog.HarvesterType) CancelHarvest(unit);
#endif
            // 玩家重新下令即取消返航
            _returningAircraft.Remove(unit.Id);

            // 停在地面/甲板上、或还在降落进近中的飞机，接到攻击指令都先中断停靠起飞，
            // 否则残留的机位会一直被占着，变成别人停不进来的幽灵空位
            if (unit.IsAircraft && !unit.IsDead
#if NEX_BETA
                && !unit.IsLandedArtillery
#endif
                )
                unit.TakeOff();

            unit.Attack(target);
        }

        if (accepted != null)
            _attackFlashes[target] = (AttackOrderFlashDuration, AttackOrderFlashDuration);
        return accepted;
    }

    /// <summary>
    /// 母舰被点名攻击敌方潜艇时，让它背上停着的反潜机起飞迎战。
    /// 只有母舰自带子机、子机停稳且弹药已补满时才成功。
    /// </summary>
    private bool LaunchSpawnedAircraftAt(Unit mother, Unit target)
    {
#if NEX_BETA
        if (!mother.CanLaunchAsw || mother.IsDead)
#else
        var rule = UnitRules.Get(mother.Type);
        if (rule is not { Spawns: { Length: > 0 } } || rule.Carrier || mother.IsDead)
#endif
            return false;

#if NEX_BETA
        foreach (var unit in ReadCandidates(UnitWork.Spawned))
#else
        foreach (var unit in _units)
#endif
        {
            if (unit.IsDead || !unit.IsSpawned || unit.HomeCarrierId != mother.Id)
                continue;

            if (unit.NeedsRearm || _rearmTimers.ContainsKey(unit.Id))
                return false;

            unit.TakeOff();
            _returningAircraft.Remove(unit.Id);
            unit.Attack(target);
            return true;
        }

        return false;
    }

    #if NEX_BETA
    /// <summary>
    /// 强制攻击地面：给受令单位挂一个只表示位置的落点目标，炮火会打在这一格上。
    /// 落点不吃伤害也不会阵亡，单位会按普通攻击状态机走到射程内持续开火。
    /// </summary>
    public void OrderAttackGround(IEnumerable<Unit> units, float x, float y)
    {
        _ = TryOrderAttackGround(units,x,y);
    }

    public Unit? TryOrderAttackGround(IEnumerable<Unit> units, float x, float y)
    {
        Unit? accepted = null;
        var target = new GroundTarget(x, y);
        foreach (var unit in units)
        {
            if (!CanTargetCell(unit,x,y) || unit.RejectWeaponOrder(null,x,y)) continue;
            if (unit.Type == ProductCatalog.HarvesterType)
            {
                if (unit.AttackDamage <= 0) continue;
                CancelHarvest(unit);
            }
            if (unit.BoardingTransport != null) ClearBoarding(unit);
            _plans.Remove(unit);
            unit.Attack(target);
            accepted ??= unit;
        }
        return accepted;
    }

    internal bool IsWaterTargetCell(float x,float y) =>
        TerrainAt((int)x,(int)y)==TerrainType.Water && !IsBeach((int)x,(int)y);

    public bool CanTargetCell(Unit unit,float x,float y) => IsInside(x,y) &&
        !unit.AirTargetsOnly && !unit.TargetsInfantryOnly && !unit.AntiSubOnly &&
        !unit.ParasiteAttack && unit.PermitsSurface(BridgeAt((int)x,(int)y) is not {Intact:true} && IsWaterTargetCell(x,y));
#endif

    /// <summary>目标当前的闪烁强度（0~1）：1 表示刚被指定为攻击目标，0 表示没在闪。</summary>
    public float AttackFlashOf(IDamageable target) =>
        _attackFlashes.TryGetValue(target, out var remaining)
            ? remaining.Left / remaining.Duration
            : 0f;

    /// <summary>推进闪烁计时；到点或目标已经阵亡就把条目清掉。</summary>
    private void UpdateAttackFlashes(float dt)
    {
        if (_attackFlashes.Count == 0)
            return;

        _expiredFlashes.Clear();
        foreach (var pair in _attackFlashes)
        {
            var remaining = pair.Value.Left - dt;
            if (remaining <= 0f || pair.Key.IsDead)
            {
                _expiredFlashes.Add(pair.Key);
                continue;
            }

            _attackFlashes[pair.Key] = (remaining, pair.Value.Duration);
        }

        foreach (var target in _expiredFlashes)
            _attackFlashes.Remove(target);
    }

    // ---------- 矿石 ----------

    /// <summary>在指定位置生成一片菱形矿田。</summary>
    public void AddOreField(int centerX, int centerY, int radius, int amount)
#if NEX_BETA
        => SetOreField(centerX, centerY, radius, amount, false);

    private void SetOreField(int centerX, int centerY, int radius, int amount, bool gem)
#endif
    {
        for (var y = centerY - radius; y <= centerY + radius; y++)
        {
            for (var x = centerX - radius; x <= centerX + radius; x++)
            {
                if (!IsInside(x, y))
                    continue;

                if (Math.Abs(x - centerX) + Math.Abs(y - centerY) > radius)
                    continue;

                var key = CellKey(x, y);
#if NEX_BETA
                PlaceMineral(key, gem, amount, true);
#else
                _ore[key] = amount;
#endif
            }
        }
    }

    public int OreAt(int x, int y) => IsInside(x, y) && _ore.TryGetValue(CellKey(x, y), out var amount) ? amount : 0;

    public IEnumerable<(int X, int Y, int Amount)> OreCells()
    {
        foreach (var pair in _ore)
            yield return (pair.Key % Width, pair.Key / Width, pair.Value);
    }

    /// <summary>从矿格中取出矿石，返回实际取出量；矿格耗尽时自动移除。</summary>
    public int ExtractOre(int x, int y, int amount)
    {
        if (amount <= 0 || !IsInside(x,y)) return 0;
        var key = CellKey(x, y);
        if (!_ore.TryGetValue(key, out var available))
            return 0;

        var taken = Math.Min(available, amount);
        available -= taken;

        if (available <= 0)
        {
            _ore.Remove(key);
#if NEX_BETA
            _gemOreCells.Remove(key);
            if (_veins.ContainsKey(key)) _exhausted[key] = _mineralTime;
#endif
        }
        else
            _ore[key] = available;

        return taken;
    }

    private int CellKey(int x, int y) => y * Width + x;

    // ---------- 建筑 ----------

    /// <summary>检查一块矩形区域是否可以放置建筑（不检查资金）。needsWater 时只认水面。</summary>
    public bool CanPlace(int x, int y, int width, int height, bool needsWater = false) =>
        CheckBuildSite(x, y, width, height, needsWater) == BuildSiteStatus.Ready;

#if NEX_BETA
    /// <summary>只在整块地基被拒后诊断各格，不改变施工判定和首个失败原因。</summary>
    public void MarkBlockedFoundation(int x, int y, int width, int height, bool needsWater, Span<bool> blocked)
    {
        // 单格复用施工的海岸、冰层、占位、地形和坡形规则。
        int min = int.MaxValue, max = int.MinValue;
        bool hasPlatform = false;
        for (int i = 0; i < width * height; i++)
        {
            int tx = x + i % width, ty = y + i / width;
            blocked[i] = CheckBuildSite(tx, ty, 1, 1, needsWater) != BuildSiteStatus.Ready;
            if (blocked[i]) continue;
            int level = LevelAt(tx, ty);
            min = Math.Min(min, level);
            max = Math.Max(max, level);
            hasPlatform |= FixedHeight(tx, ty);
        }
        if (min >= max) return;

        // 以可用平地中最常见的高度为基准，避免首格恰好是孤立的异高格。
        // 纯沙丘或水面以容纳格数最多的合法高度带为准。平票优先高处。
        int anchor = min, low = min, best = -1;
        for (int candidate = min; candidate <= max; candidate++)
        {
            int same = 0, below = 0, above = 0;
            for (int i = 0; i < width * height; i++)
            {
                if (blocked[i]) continue;
                int tx = x + i % width, ty = y + i / width;
                int delta = LevelAt(tx, ty) - candidate;
                bool fixedHeight = FixedHeight(tx, ty);
                if (delta == 0 && (!hasPlatform || fixedHeight)) same++;
                if (fixedHeight || Math.Abs(delta) > TerrainHeight.SlopeRise) continue;
                if (delta < 0) below++;
                if (delta > 0) above++;
            }
            int score = hasPlatform ? same : same + below;
            if (score < best) continue;
            best = score;
            anchor = candidate;
            low = hasPlatform && above >= below ? candidate : candidate - TerrainHeight.SlopeRise;
        }
        for (int i = 0; i < width * height; i++)
        {
            if (blocked[i]) continue;
            int tx = x + i % width, ty = y + i / width, level = LevelAt(tx, ty);
            blocked[i] = FixedHeight(tx, ty) ? level != anchor : level < low || level > low + TerrainHeight.SlopeRise;
        }

        bool FixedHeight(int tx, int ty) => !needsWater && _foundations?[ty * Width + tx] != FoundationKind.Dune;
    }
#endif

    /// <summary>预览、施工和基地车展开共用整块占地的地形与建筑判定。</summary>
    public BuildSiteStatus CheckBuildSite(int x, int y, int width, int height, bool needsWater = false,
        bool allowDecorations = false)
    {
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || x > Width - width || y > Height - height)
            return BuildSiteStatus.Terrain;

        int minLevel = int.MaxValue, maxLevel = int.MinValue;
#if NEX_BETA
        int platform = -1;
#endif
        for (var ty = y; ty < y + height; ty++)
            for (var tx = x; tx < x + width; tx++)
            {
#if NEX_BETA
                if (IsBeach(tx, ty) || Sea?.Ice?.Blocked(tx,ty)==true ||
                    BridgeVersion != 0 && BridgeAt(tx, ty) != null)
                    return BuildSiteStatus.Terrain;
#endif
                var terrain = TerrainAt(tx, ty);
                if (needsWater ? terrain != TerrainType.Water :
                    terrain != TerrainType.Clear && !(allowDecorations && terrain == TerrainType.Decoration))
                    return BuildSiteStatus.Terrain;
                if (IsOccupied(tx, ty))
                    return BuildSiteStatus.Occupied;

                var level = LevelAt(tx, ty);
#if NEX_BETA
                if (!needsWater)
                {
                    var kind = _foundations?[ty * Width + tx] ?? FoundationKind.Flat;
                    if (kind == FoundationKind.Slope)
                        return BuildSiteStatus.Terrain;
                    // 沙丘只豁免自身。占地中其余格仍须属于同一高度的平台。
                    if (kind != FoundationKind.Dune)
                    {
                        if (platform >= 0 && platform != level)
                            return BuildSiteStatus.Terrain;
                        platform = level;
                    }
                }
#endif
                minLevel = Math.Min(minLevel, level);
                maxLevel = Math.Max(maxLevel, level);
            }

        // 沙丘和水面也不能跨越两级及以上的高差。
        return maxLevel - minLevel <= TerrainHeight.SlopeRise ? BuildSiteStatus.Ready : BuildSiteStatus.Terrain;
    }

    /// <summary>在指定位置放置建筑；资金不足或位置冲突时返回 null。
    /// complete 为 false 时建筑从施工状态开始，耐久只先给一成。
    /// 花钱开工的建筑受同时施工数量限制；基地车展开（cost 为 0）不受这条限制。</summary>
    public Structure? PlaceStructure(string type, int owner, int x, int y, int width, int height, int cost,
        bool complete = true)
    {
        var definition = BuildingCatalog.Get(type);
        if (CreditsFor(owner) < cost || !CanPlace(x, y, width, height, definition.NeedsWater))
            return null;

#if NEX_BETA
        if (!complete && cost>0 && BuildingBill(owner,type)!=null) return null;
        if (cost>0 && (!MatchAllowsSite(type) || ExceedsPlayerTechLevel(owner,type,true) || SiteLimitReached(owner,type))) return null;
        if(!complete && cost>0 && BattleRules.For(type) is {} setup &&
            (!IsUnlocked(owner,type) || !WithinBase(owner,x,y,width,height,setup.Adjacent)))return null;
#endif
        if (!complete && cost > 0 && !CanStartConstruction(owner))
            return null;

        var structure = new Structure(_nextStructureId++, type, owner, x, y, width, height,
            BuildingCatalog.Get(type).MaxHp);
        structure.SetBuildSeconds(definition.BuildSeconds);
#if NEX_BETA
        ObstacleRevision++;
#endif
        _structures.Add(structure);
        IndexStructure(structure);
#if NEX_BETA
        _gapPresenceDirty = true;
#endif
        TrySpendCredits(owner, cost);
#if NEX_BETA
        if (!complete && cost > 0 && (Experience.SharedOnlineMs.HasValue || owner == Scenario.PlayerOwner && Avionics != null))
            structure.CommissionCost = cost;
#endif

        if (!complete)
            structure.BeginConstruction();

        return structure;
    }

    /// <summary>某归属当前正在施工的建筑数量（不含已完工与被摧毁的）。</summary>
    public int ConstructionCount(int owner)
    {
        var count = 0;
        foreach (var structure in _structures)
            if (structure.Owner == owner && !structure.IsDead && structure.IsUnderConstruction)
                count++;

        return count;
    }

    /// <summary>还能不能再开一座新工地：同时施工的建筑不能超过上限。</summary>
    public bool CanStartConstruction(int owner) => ConstructionCount(owner) < MaxSimultaneousConstruction;

    /// <summary>某种单位对玩家是否已解锁：产品段登记的前置建筑必须已完工（可以有多条）。</summary>
    public bool IsProductUnlocked(int owner, string unitType)
    {
#if NEX_BETA
        if (!AllowNavalCombat && ProductCatalog.Get(unitType)?.FactoryType==BuildingCatalog.NavalYard) return false;
        if (ExceedsPlayerTechLevel(owner,unitType,false) || NeedsUpgrade(owner, unitType)) return false;
        var actor = ProductionProfile(owner,unitType);
        if (BattleRules.Active?.CheckLimits!=false && actor?.BuildLimit is {} limit)
        {
            int count = QueuedCountFor(owner,unitType);
            if (count >= limit) return false;
            foreach (var unit in _units)
                if (!unit.IsDead && unit.Owner == owner && unit.ProfileType == actor.Type && ++count >= limit)
                    return false;
        }
        if (BattleRules.Active is {CheckTech:true} rules && actor is {Variant:false})
            return !NeedsStolenTech(owner,unitType) && HasPrerequisites(owner,rules,actor.Id);
        if (AllowStolenTech && _stolenTech.Contains((owner,unitType))) return true;
#endif
        var product = ProductCatalog.Get(unitType);
        if (product is null)
            return true;

        // 舰载型：厂里得先有一艘完工的航母，建造栏才会出现这一条
        if (product.CarrierDeck && !HasCompletedCarrier(owner))
            return false;

        foreach (var requirement in BuildingCatalog.RequiresList(product.Requires))
            if (!HasCompletedStructure(owner, requirement))
                return false;

        return true;
    }

    /// <summary>该归属场上有没有完工的航母（舰载型飞机的解锁条件）。</summary>
    public bool HasCompletedCarrier(int owner)
    {
        foreach (var unit in _units)
            if (!unit.IsDead && unit.Owner == owner && IsCarrier(unit))
                return true;

        return false;
    }

    /// <summary>
    /// 该归属是否还有空闲的航母甲板机位：每艘航母 3 个，
    /// 已经归属航母的飞机与排队中的舰载型各占一个。
    /// </summary>
    public bool HasFreeCarrierBerth(int owner)
    {
        var capacity = 0;
        foreach (var unit in _units)
        {
            if (!unit.IsDead && unit.Owner == owner && IsCarrier(unit))
                capacity += UnitArtRules.DeckPadCountFor(unit.Type);
        }

        var used = 0;
        foreach (var unit in _units)
        {
            // 母舰自带的子机（鱼鹰）不算舰载机名额
            if (!unit.IsDead && !unit.IsSpawned && unit.Owner == owner
                && unit.IsAircraft && unit.HomeCarrierId is not null)
                used++;
        }

        used += CountQueuedAircraft(owner, carrierDeck: true);
        return capacity - used > 0;
    }

    /// <summary>
    /// 该归属是否还有空闲的机场停机位：每座机场 4 个，
    /// 没归属航母的飞机与排队中的陆基型各占一个。航母甲板空着也不会顶替机场机位。
    /// </summary>
    public bool HasFreeAirfieldBerth(int owner)
    {
        var capacity = 0;
        foreach (var structure in _structures)
        {
            if (structure.Owner != owner || structure.IsDead || structure.IsUnderConstruction
                || structure.Type != BuildingCatalog.Airfield)
                continue;

            capacity += DocksFor(structure);
        }

        var used = 0;
        foreach (var unit in _units)
        {
            if (!unit.IsDead && !unit.IsSpawned && unit.Owner == owner && unit.IsAircraft &&
                ProductCatalog.NeedsBerth(unit.Type) && unit.HomeCarrierId is null)
                used++;
        }

        used += CountQueuedAircraft(owner, carrierDeck: false);
        return capacity - used > 0;
    }

    /// <summary>该归属是否已解锁某种建筑：前置建筑必须已完工、还在场上，更上游的前置也要依次满足。</summary>
    /// 卖掉或打掉前置建筑后，依赖它的建筑会重新变回未解锁。
    /// </summary>
    public bool IsUnlocked(int owner, string type)
    {
#if NEX_BETA
        if (!MatchAllowsSite(type) || ExceedsPlayerTechLevel(owner,type,true) || SiteLimitReached(owner,type)) return false;
        if (BattleRules.Active is {CheckTech:true} rules && rules.Site(type) is {} site)
            return HasPrerequisites(owner,rules,site.Id);
#endif
        return IsUnlocked(owner,type,0);
    }

    private bool IsUnlocked(int owner, string type, int depth)
    {
        // 前置链最多几层，防止配置写错成环时无限递归
        if (depth > 8)
            return true;

#if NEX_BETA
        // 机场是两阵营共用的建筑：苏军玩家的科技链接在苏军矿厂之后
        // （原版 GAAIRC 的前置是 GAREFN + GACNST，苏军对应 NAREFN + NACNST），
        // 不能要求他们去造盟军兵营与盟军电厂
        if (type == BuildingCatalog.Airfield && HasCompletedStructure(owner, BuildingCatalog.SovietRefinery))
            return true;
#endif

        // Requires 允许逗号分隔的多条前置：全部完工、且各自的上游前置也都满足才算解锁
        foreach (var requirement in BuildingCatalog.RequiresList(BuildingCatalog.Get(type).Requires))
        {
            if (!HasCompletedStructure(owner, requirement) || !IsUnlocked(owner, requirement, depth + 1))
                return false;
        }

        return true;
    }

    /// <summary>场上是否已有该归属一座已完工的某类建筑。</summary>
    public bool HasCompletedStructure(int owner, string type)
    {
        foreach (var structure in _structures)
        {
            if (structure.Owner != owner || structure.IsDead || structure.IsUnderConstruction)
                continue;

            // 两阵营的建造厂在科技树里是同一个根节点，查前置时按等价处理
            if (structure.Type == type
                || (BuildingCatalog.IsConstructionYard(structure.Type) && BuildingCatalog.IsConstructionYard(type)))
                return true;
        }

        return false;
    }

    /// <summary>存续判定与战报共用同一套建筑筛选，基地车无需先展开。</summary>
    public bool HasBase(int owner)
    {
        foreach (var structure in _structures)
            if (!structure.IsDead && structure.Owner == owner
#if NEX_BETA
                && CountsAsBase(structure)
#endif
                )
                return true;

        foreach (var unit in _units)
            if (!unit.IsDead && unit.Owner == owner && IsMcv(unit.Type))
                return true;

        return false;
    }

    /// <summary>基地车：两种阵营的 MCV 都算「还没展开的基地」。</summary>
    private static bool IsMcv(string type) => type is "amcv" or "smcv";

    /// <summary>
    /// 遭遇战胜负：先判玩家——建筑与基地车都没了就是失败；
    /// 再判敌方——同样都没了就是胜利。敌方剩下的散兵不会拖住胜利，
    /// 布景里那架不参战的靶机也就不会让对局永远打不完。
    /// </summary>
    private SkirmishOutcome EvaluateOutcome()
    {
        if (!HasBase(Scenario.PlayerOwner))
        {
#if NEX_BETA
            if (WinSimultaneousLoss && !HasBase(Scenario.EnemyOwner)) return SkirmishOutcome.Victory;
#endif
            return SkirmishOutcome.Defeat;
        }

        return HasBase(Scenario.EnemyOwner) ? SkirmishOutcome.Ongoing : SkirmishOutcome.Victory;
    }

    /// <summary>统计阵亡单位：每个单位编号只记一次，尸体在场上停留期间不会重复累加。</summary>
    private void UpdateMatchStats()
    {
#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Death))
#else
        foreach (var unit in _units)
#endif
        {
            if (unit.IsDead)
                RecordDeath(unit);
        }
    }

    /// <summary>
    /// 记一次阵亡：按编号去重，同一个单位只算一次损失、只响一次阵亡音效。
    /// 没留残骸的单位当帧就被移除，所以移除前也要走这里，否则战报会漏掉这些损失。
    /// </summary>
    private void RecordDeath(Unit unit)
    {
        if (!_countedDeaths.Add(unit.Id))
            return;

        _unitsLost[unit.Owner] = UnitsLost(unit.Owner) + 1;

#if NEX_BETA
        _airfieldRepair.Remove(unit.Id);
        ResolveBombDeath(unit);
        // 阵亡音效与统计同一个节拍：每个单位只响一次
        if (unit.Owner == Scenario.PlayerOwner) CombatLoss?.Invoke(unit.ProfileType, unit.X, unit.Y);
        if (Drawer!=null && unit.Owner==Commander)
        {
            string key=ProductCatalog.Get(unit.ProfileType)!=null?unit.ProfileType:unit.Type;
            AddCount(Lost,key);AddCount(RetiredKills,key,unit.Kills);
        }
        PushSound(UnitSounds.Death(VoiceTypeOf(unit)), (unit.X, unit.Y));
#endif
    }

    private void IndexStructure(Structure site)
    {
        _structureRows ??= new Structure?[Height][];
        for (int y = site.Y; y < site.Y + site.Height; y++)
        {
            var row = _structureRows[y] ??= new Structure?[Width];
            Array.Fill(row, site, site.X, site.Width);
        }
    }

    private void UnindexStructure(Structure site)
    {
        // 残骸清理前原位置可能已经重建，旧对象不得清除新地基。
        for (int y = site.Y; y < site.Y + site.Height; y++)
        {
            var row = _structureRows![y]!;
            for (int x = site.X; x < site.X + site.Width; x++)
                if (row[x] == site) row[x] = null;
        }
    }

    private Structure? LiveStructureAt(int x, int y)
    {
        if (_structureRows is null || !IsInside(x, y)) return null;
        var site = _structureRows[y]?[x];
        return site is { IsDead: false } ? site : null;
    }

    public bool IsOccupied(int x, int y) => LiveStructureAt(x, y) != null;

    /// <summary>
    /// 寻路与站位用的建筑阻挡判定。门口格虽然属于建筑占地（不能在上面盖楼），
    /// 但对单位来说是坡道，载具与步兵可以横穿，因此不算阻挡。
    /// </summary>
    private bool IsBlockedByStructure(int x, int y) =>
        LiveStructureAt(x, y) is { } site && !site.IsDoorCell(x, y);

    // ---------- 地形 ----------

    public TerrainType TerrainAt(int x, int y) =>
        IsInside(x, y) ? _terrain[y * Width + x] : TerrainType.Clear;

    // 仅追踪载具必定不能穿过的岩石和步兵占格。清除装饰不改变该集合。
    internal long VehicleBarrierRevision { get; private set; }

    /// <summary>修改一块矩形区域的地形，用于地图生成。</summary>
    public void FillTerrain(int x, int y, int width, int height, TerrainType type)
    {
        VehicleBarrierRevision++;
        for (var ty = y; ty < y + height; ty++)
            for (var tx = x; tx < x + width; tx++)
                if (IsInside(tx, ty))
                {
                    ref var cell = ref _terrain[ty * Width + tx];
                    if (cell == type) continue;
                    if (cell == TerrainType.Decoration) _decorationCount--;
                    if (type == TerrainType.Decoration) _decorationCount++;
                    cell = type;
                }
    }

    /// <summary>
    /// 逐格地形高度等级（1 级 = 半格高），与 Width × Height 同尺寸。
    /// 原版地图读取后由渲染层填进来；没有高度数据（内置沙盘）时为 null，整张图按平地处理。
    /// </summary>
    public byte[]? TileLevels { get; private set; }

    /// <summary>设置逐格高度等级；传 null 表示整张图都是平地。</summary>
    public void SetTileLevels(byte[]? levels)
    {
        TileLevels = levels;
#if NEX_BETA
        _foundations = null;
#endif
    }

#if NEX_BETA
    private FoundationKind[]? _foundations;

    public void SetTileLevels(byte[] levels, FoundationKind[] foundations)
    {
        if (levels.Length != Width * Height || foundations.Length != levels.Length)
            throw new ArgumentException("高度表和地基表必须覆盖整张地图");
        TileLevels = levels;
        _foundations = foundations;
    }
#endif

    /// <summary>格的高度等级；越界或没有高度数据时按 0（平地）。</summary>
    public int LevelAt(int x, int y) =>
        TileLevels is not null && IsInside(x, y) ? TileLevels[y * Width + x] : 0;

    /// <summary>
    /// 能否从一格踏上相邻格：原版里地面单位只能顺着坡道一级一级上下，
    /// 高差超过一级就是崖壁，走不过去（崖壁本身也多半是岩地，这里再兜一层）。
    /// </summary>
    public bool CanStep(int fromX, int fromY, int toX, int toY) =>
        CanStep(fromX, fromY, toX, toY, false);

    internal bool CanStep(int fromX, int fromY, int toX, int toY, bool underpass)
    {
#if NEX_BETA
        if (BridgeVersion != 0 && !underpass) return DeckStep(fromX, fromY, toX, toY);
#endif
        if (TileLevels is null)
            return true;

        return Math.Abs(LevelAt(toX, toY) - LevelAt(fromX, fromY)) <= TerrainHeight.SlopeRise;
    }

    /// <summary>格是否可通行：在地图范围内、没有被建筑阻挡（门口格除外）、且是平地（水域与岩地都不可通行）。</summary>
    public bool IsPassable(int x, int y) => IsPassable(x, y, false, false);

    /// <summary>带「能否压平装饰障碍」的可通行判定。</summary>
    public bool IsPassable(int x, int y, bool canCrushDecorations) =>
        IsPassable(x, y, canCrushDecorations, false);

    /// <summary>
    /// 可通行判定。canCrushDecorations 为 true 时把树木/碎石也当成可走（重型单位压平它们）；
    /// canCrossWater 为 true 时水面也可走（悬浮单位贴着水面飞过去）；
    /// waterOnly 为 true 时只能走水面（船只，对应 Naval=yes）；
    /// 两者同时为 true 就是两栖的悬浮船：水面与平地都能走。
    /// </summary>
    public bool IsPassable(int x, int y, bool canCrushDecorations, bool canCrossWater, bool waterOnly = false)
    {
        if (!IsInside(x, y) || IsBlockedByStructure(x, y))
            return false;

        var terrain = TerrainAt(x, y);

#if NEX_BETA
        if (BridgeVersion != 0 && BridgeAt(x, y) is {} span)
        {
            // A missing deck stays impassable even above a normally wadeable bank.
            if (!canCrossWater && !waterOnly) return span.Intact;
            if (span.Intact && !span.AllowUnderpass) return false;
        }
        if (Sea?.Ice?.Blocked(x,y)==true)return false;
        if (terrain is TerrainType.Clear or TerrainType.Water && IsBeach(x,y))
            return !waterOnly || canCrossWater;
#endif
        // 悬浮船（原版登陆艇这类气垫船）：水面与陆地都算可走
        if (waterOnly && canCrossWater)
            return terrain is TerrainType.Water or TerrainType.Clear
                || (canCrushDecorations && terrain == TerrainType.Decoration);

        if (waterOnly)
            return terrain == TerrainType.Water;

        return terrain == TerrainType.Clear
            || (canCrushDecorations && terrain == TerrainType.Decoration)
            || (canCrossWater && terrain == TerrainType.Water);
    }

    /// <summary>把单位脚下的装饰障碍清成平地（重型单位压过树木、碎石时调用）。</summary>
    public void ClearDecoration(int x, int y)
    {
        if (IsInside(x, y) && _terrain[y * Width + x] == TerrainType.Decoration)
        {
            _terrain[y * Width + x] = TerrainType.Clear;
            _decorationCount--;
        }
    }

    // ---------- 体积碰撞 ----------

    /// <summary>碰撞判定允许的微量侵入（格）：小于它的接触不算撞上，贴边时不会每帧来回抖。</summary>
    private const float CollisionSlop = 0.04f;

    /// <summary>推挤时多推开一点点，让两车停在「刚好不重叠」而不是卡在判定边界上。</summary>
    private const float SeparationEpsilon = 0.005f;

    /// <summary>
    /// 单位占地矩形：中心、车体朝向轴（长度方向）、横向轴、半长与半宽。
    /// 宽/长由 UnitCatalog 按类型给出（手动指派或 VXL 折算），朝向让 1×2 的长条车真的占两格。
    /// </summary>
    private readonly struct FootprintBox
    {
        public readonly float CenterX;
        public readonly float CenterY;

        /// <summary>车体朝向轴（长度方向）。</summary>
        public readonly float LengthX;
        public readonly float LengthY;

        /// <summary>横向轴（宽度方向）。</summary>
        public readonly float WidthX;
        public readonly float WidthY;

        public readonly float HalfLength;
        public readonly float HalfWidth;

        private FootprintBox(float centerX, float centerY, float angle, float halfLength, float halfWidth)
        {
            CenterX = centerX;
            CenterY = centerY;
            var (sin, cos) = angle == 0f ? (0f, 1f) : MathF.SinCos(angle);
            LengthX = cos;
            LengthY = sin;
            WidthX = -sin;
            WidthY = cos;
            HalfLength = halfLength;
            HalfWidth = halfWidth;
        }

        // 保留车身长宽比和朝向，给转弯、错车留出少量空间。
        public static FootprintBox At(Unit unit, float x, float y) =>
            new(x, y, unit.BodyAngle,
                unit.CollisionLength * 0.5f, unit.CollisionWidth * 0.5f);

        // 碾压和步兵分离按完整车体计算。
        public static FootprintBox RealBody(Unit unit, float x, float y) =>
            new(x, y, unit.BodyAngle,
                MathF.Max(unit.FootprintLength, 0.3f) * 0.5f,
                MathF.Max(unit.FootprintWidth, 0.3f) * 0.5f);

        /// <summary>矩形在世界 X/Y 上的半径，用来取 AABB 圈出它覆盖的格子。</summary>
        public float ExtentX => MathF.Abs(LengthX) * HalfLength + MathF.Abs(WidthX) * HalfWidth;

        public float ExtentY => MathF.Abs(LengthY) * HalfLength + MathF.Abs(WidthY) * HalfWidth;

        /// <summary>格心是否落在矩形内（含边界）。</summary>
        public bool Contains(float pointX, float pointY)
        {
            var dx = pointX - CenterX;
            var dy = pointY - CenterY;
            return MathF.Abs(dx * LengthX + dy * LengthY) <= HalfLength + Unit.FootprintTolerance
                && MathF.Abs(dx * WidthX + dy * WidthY) <= HalfWidth + Unit.FootprintTolerance;
        }

        /// <summary>沿轴 (nx, ny) 投影的半径（半边长度）。</summary>
        public float RadiusOn(float nx, float ny) =>
            HalfLength * MathF.Abs(LengthX * nx + LengthY * ny)
            + HalfWidth * MathF.Abs(WidthX * nx + WidthY * ny);
    }

    /// <summary>沿轴投影两个矩形，返回重叠量；小于等于 0 说明这条轴已经把它们分开了。</summary>
    private static float PenetrationOn(in FootprintBox boxA, in FootprintBox boxB, float nx, float ny)
    {
        var distance = MathF.Abs(
            (boxB.CenterX - boxA.CenterX) * nx + (boxB.CenterY - boxA.CenterY) * ny);
        return boxA.RadiusOn(nx, ny) + boxB.RadiusOn(nx, ny) - distance;
    }

    // 外接圆都不相交时，省去两组旋转和分离轴测试。
    private bool WithinCollisionRange(Unit a, float x, float y, Unit b)
    {
        var dx = x - b.X;
        var dy = y - b.Y;
        var r = a.BodyRadius + b.BodyRadius;
        if (dx * dx + dy * dy > r * r) return false;
#if NEX_BETA
        if (SeparateLevels(a, x, y, b)) return false;
#endif
        return true;
    }

    /// <summary>两个占地矩形是否相交：分离轴判定，四条候选轴（各自朝长、朝宽）。</summary>
    private static bool FootprintsOverlap(in FootprintBox boxA, in FootprintBox boxB)
    {
        return PenetrationOn(in boxA, in boxB, boxA.LengthX, boxA.LengthY) > CollisionSlop
            && PenetrationOn(in boxA, in boxB, boxA.WidthX, boxA.WidthY) > CollisionSlop
            && PenetrationOn(in boxA, in boxB, boxB.LengthX, boxB.LengthY) > CollisionSlop
            && PenetrationOn(in boxA, in boxB, boxB.WidthX, boxB.WidthY) > CollisionSlop;
    }

    /// <summary>
    /// 求把两个占地矩形分开所需的位移：沿穿透最浅的那条轴，输出方向与距离。
    /// 任意一条轴上的投影已经完全分离，就说明没撞上，返回 false。
    /// </summary>
    private static bool MinimumPush(in FootprintBox boxA, in FootprintBox boxB,
        out float pushX, out float pushY, out float distance)
    {
        pushX = 0f;
        pushY = 0f;
        distance = 0f;

        var best = float.MaxValue;
        for (var axis = 0; axis < 4; axis++)
        {
            var nx = axis switch
            {
                0 => boxA.LengthX,
                1 => boxA.WidthX,
                2 => boxB.LengthX,
                _ => boxB.WidthX,
            };
            var ny = axis switch
            {
                0 => boxA.LengthY,
                1 => boxA.WidthY,
                2 => boxB.LengthY,
                _ => boxB.WidthY,
            };

            var penetration = PenetrationOn(in boxA, in boxB, nx, ny) - CollisionSlop;
            if (penetration <= 0f)
                return false;

            if (penetration < best)
            {
                best = penetration;
                pushX = nx;
                pushY = ny;
            }
        }

        // 推出的方向统一成「从 A 指向 B」：A 反向退、B 正向退
        if ((boxB.CenterX - boxA.CenterX) * pushX + (boxB.CenterY - boxA.CenterY) * pushY < 0f)
        {
            pushX = -pushX;
            pushY = -pushY;
        }

        distance = best + SeparationEpsilon;
        return true;
    }

    /// <summary>两个占地矩形当前的重叠深度（格）：相交时返回把两者分开所需的最短距离，不相交返回 0。</summary>
    private static float OverlapDepth(in FootprintBox boxA, in FootprintBox boxB)
    {
        MinimumPush(in boxA, in boxB, out _, out _, out var distance);
        return distance;
    }

    /// <summary>在大格里找一个步兵（wantInfantry=true）或载具（false），用来报告挡路的单位。</summary>
    private Unit? FindUnitInCell(int cellX, int cellY, bool wantInfantry, bool underpass = false)
    {
        var centerX = cellX + 0.5f;
        var centerY = cellY + 0.5f;
        GetBucketRange(centerX, centerY, 0.5f, 0.5f,
            out var minBucketX, out var maxBucketX, out var minBucketY, out var maxBucketY);

        for (var by = minBucketY; by <= maxBucketY; by++)
        {
            for (var bx = minBucketX; bx <= maxBucketX; bx++)
            {
                foreach (var unit in _unitBuckets[by * _bucketColumns + bx])
                {
                    if (unit.IsDead || unit.IsLoaded || unit.IsAircraft)
                        continue;

                    if (unit.IsVehicle == wantInfantry)
                        continue;

#if NEX_BETA
                    if (BridgeVersion != 0 && BridgeAt(cellX, cellY) is { Intact: true })
                    {
                        if (LowerAt(unit, cellX, cellY) != underpass) continue;
                        // MarkUnitCell registers the centre even if no cell centre falls in the hull.
                        if ((int)unit.X == cellX && (int)unit.Y == cellY) return unit;
                    }
#endif
                    if (wantInfantry)
                    {
                        if ((int)MathF.Floor(unit.X) == cellX && (int)MathF.Floor(unit.Y) == cellY)
                            return unit;
                    }
                    else if (FootprintBox.At(unit, unit.X, unit.Y).Contains(centerX, centerY))
                    {
                        return unit;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 候选站位是否已经压到别的单位身上（占地矩形相交）。
    /// 自己与尸体不参与判定；只做体积判定，地形由可通行判定负责。
    /// blocker 带出最先挡路的单位，单位据此决定是让路还是绕行。
    /// </summary>
    private bool IsBlockedByOtherUnit(Unit self, float x, float y, out Unit? blocker)
    {
        blocker = null;

        // 大格互斥：载具不能把车头开进有步兵的大格，步兵也不能走进有载具的大格。
        // 寻路只保证「下令那一刻」满足条件，这里每一步都按最新站位再挡一次，
        // 对方中途走到路线上时同样会被挡住，不会穿过去。
        // 已经在对方格子里时放行，避免卡死在原地出不来。
        var cellX = (int)MathF.Floor(x);
        var cellY = (int)MathF.Floor(y);
        var selfCellX = (int)MathF.Floor(self.X);
        var selfCellY = (int)MathF.Floor(self.Y);
        if (cellX != selfCellX || cellY != selfCellY)
        {
            if (!self.IsVehicle)
            {
                if (RouteVehicleAt(cellX, cellY))
                {
                    blocker = FindUnitInCell(cellX, cellY, wantInfantry: false);
                    return true;
                }
            }
            else if (RouteInfantryAt(cellX, cellY, self))
            {
                blocker = FindUnitInCell(cellX, cellY, wantInfantry: true);
                return true;
            }
        }

        var selfBox = FootprintBox.At(self, x, y);

        // 只查候选站位覆盖到的桶：与它真正相交的单位一定也登记在这些桶里
        GetBucketRange(x, y, selfBox.ExtentX, selfBox.ExtentY,
            out var minBucketX, out var maxBucketX, out var minBucketY, out var maxBucketY);

        for (var by = minBucketY; by <= maxBucketY; by++)
        {
            for (var bx = minBucketX; bx <= maxBucketX; bx++)
            {
                foreach (var unit in _unitBuckets[by * _bucketColumns + bx])
                {
                    if (unit == self || unit.IsDead)
                        continue;

                    // 飞机不在路面上：地面单位从它下方或旁边通过都不算被挡
#if NEX_BETA
                    if (unit.FreeOfGroundPush)
#else
                    if (unit.IsAircraft)
#endif
                        continue;

                    // 步兵之间没有体积碰撞：互相穿过时不挡路、不推挤
                    if (!self.IsVehicle && !unit.IsVehicle)
                        continue;

                    if (!WithinCollisionRange(self, x, y, unit)) continue;
                    var otherBox = FootprintBox.At(unit, unit.X, unit.Y);
                    if (!FootprintsOverlap(in selfBox, in otherBox))
                        continue;

                    // 载具视敌方步兵为可通行：碾压在世界层按「本帧实际站位」结算，
                    // 不能放在这个候选落点探测里——探测失败的那一步其实没迈出去，步兵不该白死
#if NEX_BETA
                    if (self.IsVehicle && self.CanCrush(unit) && unit.Owner!=self.Owner) continue;
#else
                    if (self.IsVehicle
                        && !unit.IsVehicle && unit.Owner != self.Owner)
                    {
                        continue;
                    }

                    // 冲锋碾压（战斗要塞）把敌方地面载具也视作可通行：它要直接压过去，
                    // 同样不能在探测阶段被挡下，碾压同样按本帧最终站位结算
                    if (self.RamsTargets && !unit.IsNaval && unit.Owner != self.Owner)
                        continue;
#endif

                    // 已经压在对方身上时，允许朝「把重叠变浅」的方向挪出去：
                    // 贴在一起的两辆车否则任一步都在加深接触，就永远迈不出第一步。
                    // 但只是「不加深」还不够——两辆车同时往同一个交汇点挤时，
                    // 各自都算不加深，结果互相顶着、被分离推回原地，谁也不动
                    var currentDepth = OverlapDepth(FootprintBox.At(self, self.X, self.Y), otherBox);
                    if (currentDepth > 0f && OverlapDepth(in selfBox, in otherBox) < currentDepth)
                        continue;

                    // 不再允许「顶着该让路的同伴继续前进」：那等于一个坦克把另一个顶开。
                    // 一律按被挡住处理——本方停下等对方走开，等不到就侧移或绕行
                    blocker = unit;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 载具碾过敌方地面单位：无视剩余血量直接压死，并在原地留下扬尘。碾死也算一次击杀。
    /// 普通载具只会用在这里压步兵；冲锋碾压的战斗要塞也会用它压敌方载具。
    /// </summary>
    private void CrushVictim(Unit crusher, Unit victim)
    {
        var wasVehicle = victim.IsVehicle;
#if NEX_BETA
        PushSound(Media.Cue(VoiceTypeOf(crusher),"CrushSound"),(victim.X,victim.Y));
        PushSound(Media.Cue(VoiceTypeOf(victim),"CrushSound"),(victim.X,victim.Y));
#endif
        victim.CrushToDeath(crusher);
        AwardKill(crusher, victim);
        _effects.Add(new Effect(EffectKind.Crush, victim.X, victim.Y, 1.6f, 0.5f));

        // 载具被碾爆时补一团火球当作死亡动画；车身本身不留残骸，
        // 步兵按原有倒地动画播完就消失
        if (wasVehicle && victim.ActiveDeath == null)
            _effects.Add(new Effect(EffectKind.Explosion, victim.X, victim.Y, 1.9f, 1.2f));

        // 战斗要塞压过目标时车身向上抬一下再落回，看起来是真的从对方身上碾了过去
        if (crusher.RamsTargets)
            crusher.BeginCrushImpact();
    }

    /// <summary>
    /// 重型单位踩到树木/碎石时把那一格清成平地：车已经开上去了，障碍就该消失，
    /// 后面的车也能顺着这条路走。
    /// </summary>
    private void CrushDecorationsUnderVehicles()
    {
        if (_decorationCount == 0) return;
        foreach (var unit in _units)
        {
#if NEX_BETA
            if (unit.ExternallyLifted || OnBridge(unit)) continue;
#endif
            if (unit.IsDead || !unit.CanCrushDecorations)
                continue;

            ClearDecoration((int)MathF.Floor(unit.X), (int)MathF.Floor(unit.Y));
        }
    }

    /// <summary>
    /// 按本帧最终的站位结算碾压：每条载具压到（或刚碾过）敌方步兵就把它压死，
    /// 冲锋碾压的战斗要塞连敌方载具一起压死，己方单位不受伤。
    /// 和移动阻挡探测解耦，被别的单位挡住没迈出去的那一步不会误杀。
    /// </summary>
    private bool CrushInfantryUnderVehicles()
    {
#if NEX_BETA
        // 场上没有任何可被碾压的目标时整段跳过：省掉一次粗格重建，也不用让每辆载具扫一遍邻居
        if (!AnyCrushableVictim())
            return false;
#endif
        // 同一阵营没有可碾压对象。仍然重建粗格，供分离和后续索敌使用。
        bool mixed = RebuildUnitBuckets(forCrush: true);
#if NEX_BETA
        if (!mixed) return true;
#endif

        bool reusable = true;
        for (int i = 0; i < _units.Count; i++)
        {
            var crusher = _units[i];
#if NEX_BETA
            if (crusher.ExternallyLifted) continue;
#endif
            if (crusher.IsDead || crusher.IsLoaded || !crusher.IsVehicle
                || crusher.IsAircraft)
                continue;

            // 碾压按真实车体占地判定：车体碰到步兵就压死，不会让步兵留在车体里穿模
            ref readonly var row = ref CoverageAt(i, crusher);
            for (var by = row.Top; by <= row.Bottom; by++)
            {
                for (var bx = row.Left; bx <= row.Right; bx++)
                {
                    int cell = by * _bucketColumns + bx;
                    var candidates = _unitBuckets[cell];
#if NEX_BETA
                    if (!crusher.RamsTargets && (candidates = _footBuckets[cell]) == null) continue;
#endif
                    foreach (var victim in candidates)
                    {
#if NEX_BETA
                        if (victim.IsVehicle && !crusher.RamsTargets) continue;
                        if (!WithinCollisionRange(crusher, crusher.X, crusher.Y, victim) || victim.ExternallyLifted) continue;
#endif
                        if (victim.IsDead || victim.IsLoaded || victim.Owner == crusher.Owner)
                            continue;

                        // 飞机在空中、船在水里：都不参与地面碾压
#if NEX_BETA
                        if (!crusher.CanCrush(victim) || crusher.Suspended)
#else
                        if (victim.IsAircraft || victim.IsNaval)
#endif
                            continue;

#if !NEX_BETA
                        if (victim.IsVehicle && !crusher.RamsTargets) continue;
#endif

                        if (!FootprintsOverlap(row.Box, FootprintBox.At(victim, victim.X, victim.Y)))
                            continue;

                        reusable = false;
                        CrushVictim(crusher, victim);
                    }
                }
            }
        }
        return reusable;
    }

    /// <summary>
    /// 把占地矩形相交的单位沿穿透最浅的方向推开，各让一部分。
    /// 推完的落点若不可通行（掉进水里、岩地或建筑里）就退回单轴推挤，都不行就保持原位。
    /// 每帧都跑，保证任何一帧结束后场上的占地矩形都不会互相压住。
    /// </summary>
    private bool SeparateOverlappingUnits(bool bucketsCurrent)
    {
#if NEX_BETA
        // 平时只让这一帧动过的单位发起分离；每隔若干帧做一次全场复查，
        // 把「双方都停着但仍然重叠」的残留（例如刚停稳就挡住展开点的坦克）收干净
        AlignUnitRows();
        var fullSweep = ++_separationTick % SeparationFullSweepFrames == 0;

        // 没到复查帧、全场又谁都没挪窝：不会产生新的重叠，整段（含两次粗格重建）直接跳过
        if (!fullSweep && !AnyUnitMovedSinceSeparation())
            return false;
#endif

        // 两轮迭代：把 A 推开可能又让它压到 C，第二遍能把这类残余的重叠收干净。
        // 每次推挤都会改变站位，所以每一遍都按最新位置重建粗格表
#if NEX_BETA
        var lastPushCount = 0;
#endif
        for (var pass = 0; pass < 2; pass++)
        {
#if NEX_BETA
            // 上一轮一个都没推动，说明这一帧没有需要拆开的重叠，第二轮只会白扫一遍
            if (pass > 0 && lastPushCount == 0)
                break;

            var pushCount = 0;
#endif
            // 仅清除装饰不改变站位。发生碾压、没有建桶或已经推挤过则重新登记。
            if (pass != 0 || !bucketsCurrent) RebuildUnitBuckets(forSeparation: true);

            for (int i = 0; i < _units.Count; i++)
            {
#if NEX_BETA
                if (!fullSweep)
                {
                    i = NextActive(UnitWork.Position, i, _units.Count);
                    if (i >= _units.Count) break;
                }
#endif
                var a = _units[i];
#if NEX_BETA
                if (a.IsDead || a.IsLoaded || a.FreeOfGroundPush)
#else
                if (a.IsDead || a.IsLoaded || a.IsAircraft)
#endif
                    continue;

#if NEX_BETA
                // 静止的单位不发起分离：并排停驻的方阵不用每帧互相量一遍
                if (!fullSweep && !HasMovedSinceSeparation(a))
                    continue;
#endif

                var moving = a.IsTrafficMoving;
                ref readonly var row = ref CoverageAt(i, a);
                for (var by = row.Top; by <= row.Bottom; by++)
                {
                    for (var bx = row.Left; bx <= row.Right; bx++)
                    {
                        int bucketIndex = by * _bucketColumns + bx;
                        var candidates = _unitBuckets[bucketIndex];
#if NEX_BETA
                        // 两个赶路单位之间从不推挤。按登记顺序取静止者，超出位图则照常遍历。
                        bool sparse = moving && candidates.Count <= 64;
                        ulong pending = _stationaryBuckets[bucketIndex];
#endif
                        for (int j = 0; j < candidates.Count; j++)
                        {
#if NEX_BETA
                            if (sparse)
                            {
                                if (pending == 0) break;
                                j = System.Numerics.BitOperations.TrailingZeroCount(pending);
                                pending &= pending - 1;
                            }
#endif
                            var b = candidates[j];
                            if (b == a || (!a.IsVehicle && !b.IsVehicle) ||
                                !WithinCollisionRange(a, a.X, a.Y, b) || (moving && b.IsTrafficMoving)) continue;
#if NEX_BETA
                            // 同一对单位只处理一次：两个都在动的对子按编号定先后；
                            // 动的车撞上静止的车，由动的一方负责处理这一对。
                            if (b.IsDead || b.FreeOfGroundPush)
                                continue;

                            if (b.Id < a.Id && (fullSweep || HasMovedSinceSeparation(b)))
                                continue;
#else
                            // 同一对单位只处理一次：按编号定先后，不依赖桶里的登记顺序；
                            // 飞机有空中体积但不参与推挤
                            if (b == a || b.IsDead || b.Id < a.Id || b.IsAircraft)
                                continue;
#endif

                            // 载具和步兵之间按真实车体分离：车体不能压着步兵站
                            var aInfantry = !a.IsVehicle;
                            var bInfantry = !b.IsVehicle;

                            var boxA = !aInfantry && bInfantry
                                ? FootprintBox.RealBody(a, a.X, a.Y)
                                : FootprintBox.At(a, a.X, a.Y);
                            var boxB = !bInfantry && aInfantry
                                ? FootprintBox.RealBody(b, b.X, b.Y)
                                : FootprintBox.At(b, b.X, b.Y);

                            if (!MinimumPush(boxA, boxB, out var nx, out var ny, out var push))
                            {
                                continue;
                            }

                            // 占地小的让得更多：位移按面积反比分摊
                            var areaA = a.FootprintWidth * a.FootprintLength;
                            var areaB = b.FootprintWidth * b.FootprintLength;
                            var shareA = areaB / (areaA + areaB);

                            // 谁退让由「谁在赶路」决定，不能只看面积：
                            // - 一方在赶路、另一方站着：赶路的一方被挡回去。站着的单位绝不承担位移，
                            //   否则会出现「一辆坦克顶着另一辆跑」；被挡回去后单位会停下，
                            //   由交通调度侧移或绕行，从旁边绕过去
                            // - 两方都在赶路：谁也不推谁。两车相遇应该各自停下，由优先级低的一方
                            //   侧移让开；只要有一方被位移，看上去就是「一个坦克推着另一个走」
                            // - 两方都站着：按面积各让一半，仅用于拆开出生/停驻时的重叠
                            if (moving)
                                shareA = 1f;
                            else if (b.IsTrafficMoving)
                                shareA = 0f;

                            TryPushApart(a, a.X - nx * push * shareA, a.Y - ny * push * shareA);
                            TryPushApart(b, b.X + nx * push * (1f - shareA), b.Y + ny * push * (1f - shareA));
#if NEX_BETA
                            pushCount++;
#endif
                        }
                    }
                }
            }
#if NEX_BETA
            lastPushCount = pushCount;
#endif
        }

        return true;
    }

#if NEX_BETA
    /// <summary>这个单位自上次分离结算后有没有挪过窝。新建单位没有锚点，一律当成动过。</summary>
    private bool HasMovedSinceSeparation(Unit unit)
    {
        if (!unit.SeparationAnchorValid)
            return true;

        // 0.02 格以内的抖动算没动：推挤的极小余量不至于让整场一直处于「都在动」的状态
        return MathF.Abs(unit.X - unit.SeparationAnchorX)
            + MathF.Abs(unit.Y - unit.SeparationAnchorY) > 0.02f;
    }

    /// <summary>全场是否还有单位这一帧动过；没有就不必跑分离。</summary>
    private bool AnyUnitMovedSinceSeparation()
    {
        for (int i = 0; (i = NextActive(UnitWork.Position, i, _units.Count)) < _units.Count; i++)
        {
            var unit = _units[i];
            if (unit.IsDead || unit.IsLoaded || unit.IsAircraft)
                continue;

            if (HasMovedSinceSeparation(unit))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 场上是否还有可能被碾压的目标：活着的步兵，或者能连载具一起压的冲锋单位。
    /// 两个都没有（例如纯载具对冲的压测场）时，碾压结算整段可以跳过。
    /// </summary>
    private bool AnyCrushableVictim()
    {
        foreach (var unit in _units)
        {
            if (unit.IsDead || unit.IsLoaded)
                continue;

            if (!unit.IsVehicle || unit.RamsTargets)
                return true;
        }

        return false;
    }
#endif

    private bool CanPushTo(Unit unit, float x, float y)
    {
#if NEX_BETA
        if (BridgeVersion != 0 && ((int)unit.X != (int)x || (int)unit.Y != (int)y) &&
            !PathfinderFor(unit).CanSlide(unit, x, y, terrainOnly: true)) return false;
#endif
        return CanStandAt(unit, x, y);
    }

    /// <summary>
    /// 把单位挪到推挤算出的位置：优先选既不进地形、也不压到其他单位的位置，
    /// 四周都被占满时才退回「只查地形」的推挤，先把重叠拆开再说。
    /// </summary>
    private void TryPushApart(Unit unit, float x, float y)
    {
        if (TryFreeSpot(unit, x, y))
            return;

        if (TryFreeSpot(unit, x, unit.Y))
            return;

        if (TryFreeSpot(unit, unit.X, y))
            return;

        if (CanPushTo(unit, x, y))
        {
            unit.SetPosition(x, y);
            return;
        }

        if (CanPushTo(unit, x, unit.Y))
        {
            unit.SetPosition(x, unit.Y);
            return;
        }

        if (CanPushTo(unit, unit.X, y))
            unit.SetPosition(unit.X, y);
    }

    /// <summary>候选落点可行且不会压到其他单位时直接挪过去。</summary>
    private bool TryFreeSpot(Unit unit, float x, float y)
    {
        if (!CanPushTo(unit, x, y) || OverlapsOtherUnit(unit, x, y))
            return false;

        unit.SetPosition(x, y);
        return true;
    }

    /// <summary>候选站位是否与别的活单位相交；自己不算，不做碾压判定。</summary>
    private bool OverlapsOtherUnit(Unit self, float x, float y)
    {
        var box = FootprintBox.At(self, x, y);
        GetBucketRange(x, y, box.ExtentX, box.ExtentY,
            out var minBucketX, out var maxBucketX, out var minBucketY, out var maxBucketY);

        for (var by = minBucketY; by <= maxBucketY; by++)
        {
            for (var bx = minBucketX; bx <= maxBucketX; bx++)
            {
                foreach (var other in _unitBuckets[by * _bucketColumns + bx])
                {
                    if (other == self || other.IsDead)
                        continue;
#if NEX_BETA
                    if (other.ExternallyLifted || !self.IsVehicle && !other.IsVehicle)
                        continue;
#endif
                    if (WithinCollisionRange(self, x, y, other) && FootprintsOverlap(in box, FootprintBox.At(other, other.X, other.Y)))
                        return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 交通调度：处理这一帧被同伴挡住后单位提出的请求。
    /// 侧移 → 先让开通道；绕行 → 避开挡路单位重新寻路；侧移结束 → 回到原目的地。
    /// 暂时绕行失败时进入冷却，排队重试。
    /// </summary>
    private void UpdateStuckUnits(float dt)
    {
#if NEX_BETA
        _trafficBudget = TrafficBudgetPerFrame;
        UpdateYieldingVehicles(dt);
#endif

        // 超出预算的请求保留到下一帧，轮转起点，避免队尾长期抢不到重寻路机会。
        AlignUnitRows();
        int first = _units.Count == 0 ? 0 : Math.Max(0, _trafficFirst) % _units.Count;
        _trafficFirst = -1;
        ProcessTraffic(first, _units.Count, dt);
        if (first > 0) ProcessTraffic(0, first, dt);
#if NEX_BETA
        FinishRoutes();
#endif
    }

    private void ProcessTraffic(int start, int end, float dt)
    {
        for (int index = start; index < end; index++)
        {
#if NEX_BETA
            // 预算耗尽时仍按原始槽位确定下一轮起点，包括尚未唤醒的静止单位。
            if (_trafficBudget != 0 || _trafficFirst >= 0)
            {
                index = NextActive(UnitWork.Traffic, index, end);
                if (index >= end) break;
            }
#endif
            var unit = _units[index];
            ref var state = ref _traffic[index];
#if NEX_BETA
            // 临时让路的短程移动单独调度，不要再对同一辆车发侧移或绕行。
            if (unit.Yielding != null)
                continue;
            if (unit.Blocker?.Yielding?.Mover == unit)
            {
                unit.WaitForLane();
                continue;
            }
            if (_trafficBudget == 0 && _trafficFirst < 0)
                _trafficFirst = index;
            if (unit.State != UnitState.Moving && (unit.IsDead || unit.Blocker == null))
                Retire(UnitWork.Traffic, index);
#endif
            if (unit.IsDead)
            {
                state.Failures = 0;
                state.Cooldown = 0;
                state.HasTracker = false;

                continue;
            }

            // 追击单位由 UpdateChasing 定期重算路线（那里会硬避让同伴），不参与地面交通调度；
            // 尤其不能把它们当成「卡住」而调用 Stop，否则会误清掉攻击指令
            if (unit.State != UnitState.Moving
#if NEX_BETA
                || unit.SeekingPost
#endif
                )
            {
                state.Failures = 0;
                state.Cooldown = 0;
                state.HasTracker = false;

                unit.ClearSidestepRequest();
                unit.ClearDetourRequest();
                unit.ClearResumeRequest();
                continue;
            }

            // 停滞检测：不管这一帧在侧移、重寻路还是等待，只要位置几乎没变就一直计时。
            // 侧移—撞回—再侧移的循环每一步都算「处理成功」，失败计数永远攒不满，
            // 只有这段独立的计时器能把它逼到强制推行，否则单位会原地转圈到永远
            if (TryTrackStall(unit, dt, ref state))
            {
                state.Failures = 0;
                state.Cooldown = 0;
                continue;
            }

            // 能自由前进说明上一段卡顿已经解决，失败计数清零
            if (unit.Blocker is null && !unit.NeedsSidestep && !unit.NeedsDetour && !unit.NeedsResume)
            {
                state.Failures = 0;
                state.Cooldown = 0;
            }

            if (unit.NeedsResume)
            {
                if (!TakeTrafficBudget())
                    continue;
                unit.ClearResumeRequest();

                ResumeTrafficMove(unit);
                continue;
            }

            if (unit.NeedsSidestep)
            {
                if (!TakeTrafficBudget())
                    continue;
                unit.ClearSidestepRequest();

                TrySidestep(unit);
                continue;
            }

            if (!unit.NeedsDetour)
                continue;

            // 上一次绕行刚刚失败：这半秒内先别重算路线，下一帧再试。卡住的单位每帧跑一次
            // A* 会把帧时间拖垮，而重试本身不可能这么快就变出新的走法
            if (state.Cooldown > dt)
            {
                state.Cooldown -= dt;
                continue;
            }

            state.Cooldown = 0;
            if (!TakeTrafficBudget())
                continue;

            unit.ClearDetourRequest();
            if (TryDetour(unit, index))
                continue;

            FailedDetour(ref state);
        }
    }

    private static void FailedDetour(ref TrafficState state)
    {
        if (++state.Failures >= MaxDetourFailures) state.Failures = 0;
        state.Cooldown = DetourRetryInterval;
    }

    /// <summary>
    /// 追踪移动单位的净位移：连续 StallDetourDelay 秒几乎没挪动就请求重新寻路，返回 true。
    /// 离目的地 1.5 格以内的单位不追踪——那种「停在旁边等人让开」是正常到位。
    /// </summary>
    private bool TryTrackStall(Unit unit, float dt, ref TrafficState state)
    {
        var goalDx = unit.X - unit.GoalX;
        var goalDy = unit.Y - unit.GoalY;
        if (goalDx * goalDx + goalDy * goalDy <= unit.ArriveRadius * unit.ArriveRadius)
        {
            state.HasTracker = false;
            return false;
        }

        var time = 0f;
        if (state.HasTracker)
        {
            var tracker = state.Tracker;
            var traveled = MathF.Abs(unit.X - tracker.X) + MathF.Abs(unit.Y - tracker.Y);
            float threshold = StallMoveEpsilon;
#if NEX_BETA
            if (unit.HasDrive) threshold = unit.ProgressThreshold(threshold);
#endif
            if (traveled < threshold && tracker.Angle == unit.BodyAngle)
                time = tracker.Time + dt;
        }

        if (time >= StallDetourDelay)
        {
            state.HasTracker = false;

            // 一直在小幅挪动却始终到不了目标：请世界层重新规划路线，从旁边绕过去。
            // 不推挤别的单位，也不静默停下——停下等于把玩家的移动指令丢掉
            unit.RequestDetour();
            return true;
        }

        state.HasTracker = true;
        state.Tracker = (unit.X, unit.Y, unit.BodyAngle, time);
        return false;
    }

    /// <summary>
    /// 侧移结束：从新位置重新寻路回到原目的地。
    /// 优先把同伴占着的格当成不可通行（硬避让），否则很容易又挑一条穿过挡路者的路线，
    /// 侧移—撞回—再侧移来回打转；只有被围死时才退回软代价寻路。
    /// </summary>
    private void ResumeTrafficMove(Unit unit)
    {
        if (unit.State != UnitState.Moving)
            return;

#if NEX_BETA
        QueueTrafficRoute(unit, -1);
#else
        var resolution = PathResolution(unit);
        var pathfinder = PathfinderFor(unit);
        var startX = (int)MathF.Floor(unit.X * resolution);
        var startY = (int)MathF.Floor(unit.Y * resolution);
        var goalX = (int)MathF.Floor(unit.GoalX * resolution);
        var goalY = (int)MathF.Floor(unit.GoalY * resolution);
        var exempt = ExemptCells(unit);

        var cells = pathfinder.FindPathAroundUnits(startX, startY, goalX, goalY, exempt,
            unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
        var avoidUnits = cells is not null;
        cells ??= pathfinder.FindPath(startX, startY, goalX, goalY, unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);

        if (cells is null || cells.Count == 0)
        {
            // 侧移结束后连地形寻路都失败：保持移动指令，下一轮继续尝试绕行，
            // 不硬推、也不静默丢掉指令
            unit.RequestDetour();
            return;
        }

        var waypoints = pathfinder.SmoothPath(unit.X, unit.Y, cells, avoidUnits, exempt,
            unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
        unit.MoveAlong(ToWaypoints(waypoints, resolution));
#endif
    }

    /// <summary>
    /// 侧移找空位：优先横向让开，离得越近、越靠侧向越好；正前方本来就被挡住，直接靠评分排到最后。
    /// 找不到任何空位就返回 false，交给绕行处理。
    /// </summary>
    private bool TrySidestep(Unit unit)
    {
        if (unit.State != UnitState.Moving)
            return false;

        var forwardX = unit.TargetX - unit.X;
        var forwardY = unit.TargetY - unit.Y;
        var forwardLength = MathF.Sqrt(forwardX * forwardX + forwardY * forwardY);
        if (forwardLength <= 0.01f)
        {
            forwardX = 1f;
            forwardY = 0f;
        }
        else
        {
            forwardX /= forwardLength;
            forwardY /= forwardLength;
        }

        var resolution = PathResolution(unit);
        var startCellX = (int)MathF.Floor(unit.X * resolution);
        var startCellY = (int)MathF.Floor(unit.Y * resolution);

        var bestScore = float.MaxValue;
        var bestX = unit.X;
        var bestY = unit.Y;
        var found = false;

        // 步兵按小格找位：搜索半径也跟着放大，实际世界距离与载具一致
        var sidestepRadius = MaxSidestepRadius * resolution;
        for (var offsetY = -sidestepRadius; offsetY <= sidestepRadius; offsetY++)
        {
            for (var offsetX = -sidestepRadius; offsetX <= sidestepRadius; offsetX++)
            {
                if (offsetX == 0 && offsetY == 0)
                    continue;

                // 斜向移动要求两个正交格都能走，避免贴着墙角或单位挤过去
                if (offsetX != 0 && offsetY != 0
                    && (!CanOccupyTerrain(unit, (startCellX + offsetX) / resolution, startCellY / resolution)
                        || !CanOccupyTerrain(unit, startCellX / resolution, (startCellY + offsetY) / resolution)))
                {
                    continue;
                }

                var candidateX = (startCellX + offsetX + 0.5f) / resolution;
                var candidateY = (startCellY + offsetY + 0.5f) / resolution;
                var offsetToX = candidateX - unit.X;
                var offsetToY = candidateY - unit.Y;
                var distance = MathF.Sqrt(offsetToX * offsetToX + offsetToY * offsetToY);
                if (distance <= 0.01f)
                    continue;

                var forwardAmount = (offsetToX * forwardX + offsetToY * forwardY) / distance;
                var lateralAmount = MathF.Abs(offsetToX * -forwardY + offsetToY * forwardX) / distance;

                // 侧向最合适（正好让开通道），前进与后退都要多绕路，按行进方向统一加罚
                // 后退尤其要罚：往自己来路退，看上去就像被对面的车顶着走
                var backwardAmount = MathF.Max(0f, -forwardAmount);
                var score = distance + MathF.Abs(forwardAmount) * 1.5f
                    + backwardAmount * 2f - lateralAmount;
                // 对向车辆优先向各自行进方向的右侧让行，避免双方选中同一侧。
                if (offsetToY * forwardX - offsetToX * forwardY < 0f)
                    score += 0.25f;
                if (score >= bestScore)
                    continue;

                if (!CanStandAt(unit, candidateX, candidateY) || OverlapsOtherUnit(unit, candidateX, candidateY))
                    continue;

                // 侧移前也要检查整段地形、墙角和高度差。
                if (!PathfinderFor(unit).CanSlide(unit, candidateX, candidateY))
                    continue;

                // 也不能从别的单位身上穿过去，否则侧移结束又是一团重叠
                if (LineHitsUnit(unit, candidateX, candidateY))
                    continue;

                bestScore = score;
                bestX = candidateX;
                bestY = candidateY;
                found = true;
            }
        }

#if NEX_BETA
        // 能自己横移就绕开单车。只剩倒车时，先试着让前车腾道，避免反复退回阵心。
        if ((!found || (bestX - unit.X) * forwardX + (bestY - unit.Y) * forwardY < -0.5f)
            && unit.Blocker is { } parked && TryOpenLane(unit, parked))
            return true;
#endif
        if (!found)
            return false;

        unit.SidestepTo(bestX, bestY);
        return true;
    }

    /// <summary>
    /// 绕行：先把同伴占着的格当成不可通行重新寻路，实在绕不过去就退回软代价寻路，
    /// 仍然找不到路就先侧移一格，下一帧再从新位置继续找路。
    /// </summary>
    private bool TryDetour(Unit unit, int index)
    {
        if (unit.State != UnitState.Moving)
            return false;

        // 当前这一步正被同伴顶着：车体已经和它接触，任何前进方向都还压着它，
        // 先按交通优先级决定谁让路，再重新规划
        if (unit.Blocker is { } blocker && blocker.IsTrafficMoving)
        {
            // 对方也在赶路：谁让给谁由交通优先级决定，让路本身不算「绕不过去」，
            // 否则一排队让路就会把绕行失败次数攒满，最后丢掉移动指令
            if (unit.ShouldYieldTo(blocker))
            {
                // 侧移不成也先停在原地：对方有优先权，体积分离会顺带把自己挪到旁边
                TrySidestep(unit);
                return true;
            }

            // 该对方让路：原地等它挪开。两边一起侧移会同时让开、
            // 再同时回到原路线，反而永远对不上；等太久（对方也是死等）再自己挪
            if (unit.BlockedDuration < WaitForTrafficTimeout)
                return true;

            TrySidestep(unit);
            return true;
        }

        // 对方站着不动：先挪开一步（侧移点按车体实际占地扫过，能贴着它让开），
        // 挪不开再整条路线重新寻路
        if (TrySidestep(unit))
            return true;

#if NEX_BETA
        // 侧移已按顺序试过。后续搜索不会改变站位，正在移动的单位也不能被征用来让路。
        QueueTrafficRoute(unit, index);
        return true;
#else
        var resolution = PathResolution(unit);
        var pathfinder = PathfinderFor(unit);
        var startX = (int)MathF.Floor(unit.X * resolution);
        var startY = (int)MathF.Floor(unit.Y * resolution);
        var goalX = (int)MathF.Floor(unit.GoalX * resolution);
        var goalY = (int)MathF.Floor(unit.GoalY * resolution);

        // 自己占地盖到的格不算障碍，否则紧贴着的挡路者会把起点四周全封死
        var exempt = ExemptCells(unit);
        var cells = pathfinder.FindPathAroundUnits(startX, startY, goalX, goalY, exempt,
            unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
        var avoidUnits = cells is not null;
        cells ??= pathfinder.FindPath(startX, startY, goalX, goalY, unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
        if (cells is null || cells.Count == 0)
            return TrySidestep(unit);

        // 硬避让时空出一条不穿过人群的路线，避免平滑把路径又拉回挡路者身上
        var waypoints = pathfinder.SmoothPath(unit.X, unit.Y, cells, avoidUnits, exempt,
            unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
        unit.MoveAlong(ToWaypoints(waypoints, resolution));
        return true;
#endif
    }

    /// <summary>
    /// 绕行用的自身豁免格：自己占地盖到的格子里，去掉已经被别的单位占着的格。
    /// 碰撞体缩到 0.3 格后两个单位经常共用一个格子；若把共享格算作自己的豁免格，
    /// 硬避让会把同格里的同伴当成不存在，路线反复穿过它，单位就会原地打转。
    /// </summary>
    /// <summary>步兵走 2×2 小格网格，其它单位走大格网格。</summary>
    private static int PathResolution(Unit unit) => !unit.IsVehicle ? 2 : 1;

    private Pathfinder PathfinderFor(Unit unit)
    {
        var finder = PathResolution(unit) == 2 ? _infantryPathfinder : _pathfinder;
#if NEX_BETA
        finder.UseMover(unit);
#endif
        return finder;
    }

    private bool AllowsMover(int x,int y,Unit? unit)
    {
#if NEX_BETA
        if (BridgeVersion != 0 && unit != null && !unit.IsAircraft && BridgeAt(x, y) != null)
            return SurfaceCell(x, y, unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, AccessOf(unit));
        if (Sea!=null && unit!=null && !unit.IsAircraft && Sea.KindAt(x,y)!=WaterKind.None)
            return !IsBlockedByStructure(x,y) && Sea.Speed(x,y,AccessOf(unit))>0;
#endif
        return IsPassable(x,y,unit?.CanCrushDecorations??false,unit?.IsHovering??false,unit?.IsNaval??false);
    }

    private List<(int X, int Y)> ExemptCells(Unit unit, List<(int X, int Y)>? buffer = null)
    {
        // 步兵走 2×2 小格：只需豁免自己脚下那一个小格
        if (!unit.IsVehicle)
        {
            var sx = Math.Clamp((int)MathF.Floor(unit.X * 2f), 0, Width * 2 - 1);
            var sy = Math.Clamp((int)MathF.Floor(unit.Y * 2f), 0, Height * 2 - 1);
            return new List<(int X, int Y)>(1) { (sx, sy) };
        }

        var cells = buffer ?? new List<(int X, int Y)>(4);
        cells.Clear();
        FootprintCells(unit, cells);

        // 保序压实，保留自身独占的格子。同伴共享的格子仍要挡路。
        int keep = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            var shared = false;
            if (!IsInside(cell.X, cell.Y))
                continue;
            var bucket = cell.Y / CollisionBucketSize * _bucketColumns + cell.X / CollisionBucketSize;
            foreach (var other in _unitBuckets[bucket])
            {
                if (other != unit && !other.IsDead && !other.IsLoaded && !other.IsAirborne
                    && (int)MathF.Floor(other.X) == cell.X && (int)MathF.Floor(other.Y) == cell.Y
#if NEX_BETA
                    && !SeparateLevels(unit, unit.X, unit.Y, other)
#endif
                    )
                {
                    shared = true;
                    break;
                }
            }

            if (shared) continue;
            if (keep != i) cells[keep] = cell;
            keep++;
        }

        cells.RemoveRange(keep, cells.Count - keep);
        return cells;
    }

    /// <summary>单位当前占地盖到的格子：绕行时这些格是自己站着的地方，不能当障碍。</summary>
    private static void FootprintCells(Unit unit, List<(int X, int Y)> cells)
    {
        var box = FootprintBox.At(unit, unit.X, unit.Y);
        var minX = (int)MathF.Floor(unit.X - box.ExtentX);
        var maxX = (int)MathF.Floor(unit.X + box.ExtentX);
        var minY = (int)MathF.Floor(unit.Y - box.ExtentY);
        var maxY = (int)MathF.Floor(unit.Y + box.ExtentY);

        for (var cy = minY; cy <= maxY; cy++)
            for (var cx = minX; cx <= maxX; cx++)
                if (box.Contains(cx + 0.5f, cy + 0.5f))
                    cells.Add((cx, cy));

        // 单位正好停在格边界附近时，占地可能一格都没盖满，至少把中心格算进去
        var centerX = (int)MathF.Floor(unit.X);
        var centerY = (int)MathF.Floor(unit.Y);
        if (!cells.Contains((centerX, centerY)))
            cells.Add((centerX, centerY));
    }

    /// <summary>浮点站位是否落在可通行格内（地形与建筑）。</summary>
    private bool CanStandAt(Unit unit, float x, float y)
    {
        var cellX = (int)MathF.Floor(x);
        var cellY = (int)MathF.Floor(y);
        return CanOccupyTerrain(unit, cellX, cellY);
    }

    private bool CanOccupyTerrain(Unit unit, int x, int y)
    {
        var r = unit.PathClearance;
#if NEX_BETA
        if (GroundNodeCount!=0 && unit.IsVehicle && !UsesUnderpass(unit) &&
            BridgeAt(x,y) is {} crossing && OnLowerSurface(unit,crossing))
            return _pathfinder.GroundFits(x,y,r,unit.CanCrushDecorations,AccessOf(unit));
        bool underpass = BridgeVersion != 0 && LowerAt(unit,x,y);
#else
        const bool underpass = false;
#endif
        for (var cy = y - r; cy <= y + r; cy++)
            for (var cx = x - r; cx <= x + r; cx++)
                if (
#if NEX_BETA
                    !(GroundNodeCount!=0 && unit.IsVehicle && !underpass &&
                        SideClearance(x,y,cx,cy,unit.CanCrushDecorations)) &&
#endif
                    (!AllowsMover(cx, cy, unit) || !CanStep(x, y, cx, cy, underpass)))
                    return false;
        return true;
    }

    /// <summary>
    /// 从当前位置到候选点的直线是否扫到别的单位（0.25 格采样）。
    /// 已经重叠时，Alpha 只允许朝实际移动能通过的方向脱困。Beta 继续交给让路流程处理。
    /// </summary>
    private bool LineHitsUnit(Unit self, float toX, float toY)
    {
        bool escaping = OverlapsOtherUnit(self, self.X, self.Y);
#if NEX_BETA
        if (escaping) return false;
#endif

        var dx = toX - self.X;
        var dy = toY - self.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var steps = Math.Max(1, (int)MathF.Ceiling(length / 0.25f));

        for (var i = 1; i <= steps; i++)
        {
            var x = self.X + dx * i / steps;
            var y = self.Y + dy * i / steps;
            if (escaping ? IsBlockedByOtherUnit(self, x, y, out _) : OverlapsOtherUnit(self, x, y))
                return true;
        }

        return false;
    }

    /// <summary>该格是否已经有活着的单位站着，供寻路评估与出厂找空位使用。</summary>
    public bool HasUnitAt(int x, int y) =>
        IsInside(x, y) && (_unitCells[y * Width + x] & Occupied) != 0;

    /// <summary>该大格是否有非步兵的地面单位（载具、船只）；步兵不能走进这些格。</summary>
    public bool HasVehicleAt(int x, int y) =>
        IsInside(x, y) && (_unitCells[y * Width + x] & VehicleCell) != 0;

    // Keep aggregate occupancy for generic queries. Only a contested bridge
    // cell needs a second look in the existing spatial bucket.
    internal bool RouteVehicleAt(int x, int y, bool underpass = false)
    {
        if (!HasVehicleAt(x, y)) return false;
#if NEX_BETA
        if (BridgeVersion != 0 && BridgeAt(x, y) is { Intact: true })
            return FindUnitInCell(x, y, false, underpass) != null;
#endif
        return true;
    }

    internal bool RouteInfantryAt(int x, int y, bool underpass)
    {
        if (!HasInfantryInBigCell(x, y)) return false;
#if NEX_BETA
        if (underpass && BridgeVersion != 0 && BridgeAt(x, y) is { Intact: true }) return false;
#endif
        return true;
    }

    private bool RouteInfantryAt(int x, int y, Unit? mover)
    {
#if NEX_BETA
        if (BridgeVersion != 0 && mover != null) return RouteInfantryAt(x, y, LowerAt(mover,x,y));
#endif
        return HasInfantryInBigCell(x, y);
    }

    /// <summary>该小格是否已有步兵；每个小格最多站一个。</summary>
    public bool HasInfantryAtSubCell(int x, int y)
    {
        var gridWidth = Width * 2;
        return x >= 0 && y >= 0 && x < gridWidth && y < Height * 2
            && (_unitCells[(y >> 1) * Width + (x >> 1)] & InfantryBit(x, y)) != 0;
    }

    /// <summary>
    /// 该大格里是否站着步兵（任意一个小格有就算）。
    /// 载具寻路时整格视为不可通行：步兵占住大格的一角，车也不能从那格里挤过去。
    /// </summary>
    public bool HasInfantryInBigCell(int x, int y)
    {
        if (!IsInside(x, y))
            return false;

        return (_unitCells[y * Width + x] & InfantryMask) != 0;
    }

    /// <summary>
    /// 把单位记入占格表：它自己的格子一定记上，占地矩形盖到的其他格子（1×2 的第二格）也一并记上，
    /// 寻路与出厂找空位就会把这两格都当成已经站着人。
    /// </summary>
    private void MarkUnitCell(Unit unit)
    {
#if NEX_BETA
        if (unit.FreeOfGroundCells) return;
#else
        if (unit.IsAirborne || unit.IsDockedOnCarrier) return;
#endif

        var cellX = (int)MathF.Floor(unit.X);
        var cellY = (int)MathF.Floor(unit.Y);
        byte footprint = unit.IsVehicle ? (byte)(Occupied | VehicleCell) : Occupied;
        if (IsInside(cellX, cellY))
            _unitCells[cellY * Width + cellX] |= footprint;

        // 步兵按 2×2 小格登记；载具/船只登记到大格表，供步兵寻路时整格绕开
        var isInfantry = !unit.IsVehicle;
        if (isInfantry)
        {
            var subGridWidth = Width * 2;
            var subX = Math.Clamp((int)MathF.Floor(unit.X * 2f), 0, subGridWidth - 1);
            var subY = Math.Clamp((int)MathF.Floor(unit.Y * 2f), 0, Height * 2 - 1);
            VehicleBarrierRevision++;
            _unitCells[(subY >> 1) * Width + (subX >> 1)] |= InfantryBit(subX, subY);
        }

        // 本格已经写入。其他格心至少相距 1 - 最大轴向偏移，外接圆碰不到便无需旋转矩形。
        float margin = unit.CellCenterMargin;
        if (margin > .5f || MathF.Max(MathF.Abs(unit.X - (cellX + .5f)),
                MathF.Abs(unit.Y - (cellY + .5f))) < margin) return;

        var box = FootprintBox.At(unit, unit.X, unit.Y);
        var minX = Math.Max(0, (int)MathF.Floor(unit.X - box.ExtentX));
        var maxX = Math.Min(Width - 1, (int)MathF.Floor(unit.X + box.ExtentX));
        var minY = Math.Max(0, (int)MathF.Floor(unit.Y - box.ExtentY));
        var maxY = Math.Min(Height - 1, (int)MathF.Floor(unit.Y + box.ExtentY));

        for (var cy = minY; cy <= maxY; cy++)
            for (var cx = minX; cx <= maxX; cx++)
                if (box.Contains(cx + 0.5f, cy + 0.5f))
                {
                    _unitCells[cy * Width + cx] |= footprint;
                }
    }

#if !NEX_BETA
    private bool _hasEngineer, _hasSpy, _hasC4, _hasMindController;

    private void NoteAbilities(Unit u)
    {
        _hasEngineer |= u.Type == ProductCatalog.EngineerType;
        _hasSpy |= u.IsInfiltrator;
        _hasC4 |= u.HasC4;
        _hasMindController |= u.IsMindController;
    }
#endif

    /// <summary>推挤完成后在登记占格时一并更新锚点与能力标记。跳过推挤的帧保留位移累计。</summary>
    private void RebuildUnitCells(bool separated = false)
    {
#if !NEX_BETA
        _hasEngineer = _hasSpy = _hasC4 = _hasMindController = false;
#endif
        Array.Clear(_unitCells);
        VehicleBarrierRevision++;
        foreach (var unit in _units)
        {
#if NEX_BETA
            if (separated)
            {
                unit.SeparationAnchorX = unit.X;
                unit.SeparationAnchorY = unit.Y;
                unit.SeparationAnchorValid = true;
            }
#else
            NoteAbilities(unit);
#endif
            if (!unit.IsDead && !unit.IsLoaded)
                MarkUnitCell(unit);
        }
#if NEX_BETA
        if (separated)
            for (int i = 0; i < (_units.Count + 63) >> 6; i++) _activity[i][UnitWork.Position] = 0;
#endif
    }

    // 与当前单位次序对齐，仅缓存几何。死亡、装载、阵营、桶成员与次序每次照常重建。
    private readonly record struct BucketCoverage(int Id, float Angle, FootprintBox Box,
        int Left, int Right, int Top, int Bottom);
    private BucketCoverage[] _coverage = [];

    private BucketCoverage MeasureCoverage(Unit unit)
    {
        var box = unit.IsVehicle ? FootprintBox.RealBody(unit, unit.X, unit.Y)
            : FootprintBox.At(unit, unit.X, unit.Y);
        GetBucketRange(unit.X, unit.Y, box.ExtentX, box.ExtentY,
            out int left, out int right, out int top, out int bottom);
        return new(unit.Id, unit.BodyAngle, box, left, right, top, bottom);
    }

    private ref readonly BucketCoverage CoverageAt(int index, Unit unit)
    {
        ref var row = ref _coverage[index];
        // 新槽可能正好对应 0 号单位在原点。有效的碰撞框始终有正半长。
        if (row.Box.HalfLength == 0 || row.Id != unit.Id || row.Angle != unit.BodyAngle ||
            row.Box.CenterX != unit.X || row.Box.CenterY != unit.Y)
            row = MeasureCoverage(unit);
        return ref row;
    }

    // 生成、抛落和脱离强制运动时，单位表可能刚刚改变，不依赖上一次重建的槽位。
    private void AddUnitToBuckets(Unit unit)
    {
        if (InBuckets(unit)) RegisterBuckets(unit, MeasureCoverage(unit), false);
    }

    private void RegisterBuckets(Unit unit, in BucketCoverage row, bool foot, bool stationary = false)
    {
        int left = row.Left, right = row.Right, bottom = row.Bottom;
        for (int by = row.Top; by <= bottom; by++)
            for (int bx = left; bx <= right; bx++)
            {
                int index = by * _bucketColumns + bx;
                var bucket = _unitBuckets[index];
                if (bucket.Count == 0) _occupiedBuckets.Add(index);
#if NEX_BETA
                if (stationary && bucket.Count < 64) _stationaryBuckets[index] |= 1UL << bucket.Count;
#endif
                bucket.Add(unit);
#if NEX_BETA
                if (foot)
                    (_footBuckets[index] ??= new List<Unit>()).Add(unit);
#endif
            }
    }

    /// <summary>以 (x, y) 为中心、给定半宽半高的 AABB 覆盖到哪些桶，结果夹在地图范围内。</summary>
    private void GetBucketRange(float x, float y, float extentX, float extentY,
        out int minX, out int maxX, out int minY, out int maxY)
    {
        minX = Math.Max(0, (int)MathF.Floor((x - extentX) / CollisionBucketSize));
        maxX = Math.Min(_bucketColumns - 1, (int)MathF.Floor((x + extentX) / CollisionBucketSize));
        minY = Math.Max(0, (int)MathF.Floor((y - extentY) / CollisionBucketSize));
        maxY = Math.Min(_bucketRows - 1, (int)MathF.Floor((y + extentY) / CollisionBucketSize));
    }

    /// <summary>按场上所有活着的单位的最新站位重建粗格表。</summary>
    private bool RebuildUnitBuckets(bool forCrush = false, bool forSeparation = false)
    {
        foreach (int index in _occupiedBuckets)
        {
            _unitBuckets[index].Clear();
#if NEX_BETA
            _footBuckets[index]?.Clear();
            _stationaryBuckets[index] = 0;
#endif
        }
        _occupiedBuckets.Clear();

        int owner = _units.Count != 0 ? _units[0].Owner : 0;
        bool mixed = false;
        if (_coverage.Length < _units.Count)
            Array.Resize(ref _coverage, Math.Max(_units.Count, _coverage.Length * 2));
#if NEX_BETA
        if (forCrush && CanBatchCoverage) return RegisterCrushBatch();
#endif
        for (int i = 0; i < _units.Count; i++)
        {
            var unit = _units[i];
#if NEX_BETA
            var member = ClassifyBucket(unit, owner, forCrush, forSeparation);
            if (!member.Included) continue;
            mixed |= member.OtherOwner;
            RegisterBuckets(unit, CoverageAt(i, unit), member.Foot, member.Stationary);
#else
            if (!InBuckets(unit)) continue;
            if (forCrush && unit.Owner != owner) mixed = true;
            RegisterBuckets(unit, CoverageAt(i, unit), false);
#endif
        }
        return mixed;
    }

    private static bool InBuckets(Unit unit) => !unit.IsDead && !unit.IsLoaded && !unit.IsDockedOnCarrier;

    /// <summary>
    /// 给单位下达移动指令：沿 A* 路径绕开建筑，逐个航点走到目的地。
    /// 完全不可达时放弃指令，不做直线穿墙。
    /// </summary>
    public void OrderMove(Unit unit, float x, float y)
    {
#if NEX_BETA
        InterruptMoveJobs(unit);
#endif
        MoveCore(unit, x, y);
    }

#if NEX_BETA
    private void InterruptMoveJobs(Unit unit)
    {
        if (unit.IsDead || unit.IsLoaded || unit.InMotion) return;
        if (unit.BoardingTransport != null) ClearBoarding(unit);
        if (unit.Type == ProductCatalog.HarvesterType) CancelHarvest(unit);
    }
#endif

    // Automatic refinery exits and boarding approaches retain their owning job.
    private void MoveCore(Unit unit, float x, float y)
    {
        if (unit.IsDead || unit.IsLoaded)
            return;

#if NEX_BETA
        if (unit.InMotion) return;
        _plans.Remove(unit);
        // 即使玩家点的恰好是临时停靠点，也要取消之后的自动归位。
        if (unit.Yielding != null) unit.Stop();
#endif
        // 玩家重新下令即取消返航，飞机按新目标继续飞
        _returningAircraft.Remove(unit.Id);

        // 步兵只认 2×2 小格：先把点击点吸附到空小格，再按小格寻路
        var isInfantry = !unit.IsVehicle;
#if NEX_BETA
        if (unit.HasJetpack)
        {
            if (IsInside(x,y)) unit.MoveTo(x,y);
            return;
        }
#endif
#if NEX_BETA
        // 队列已经按同一份预约表选定精确落点，再次就近吸附可能把人派回车头。
        bool snapGoal = isInfantry && !(unit.BoardingTransport != null && TransportSettings.Active.UsesQueue);
#else
        bool snapGoal = isInfantry;
#endif
        if (snapGoal)
        {
#if NEX_BETA
            RefreshReservations();
#endif
            (x, y) = ResolveInfantryGoal(unit, x, y);
        }

        // 超时空传送：直接落到吸附后的目标小格，不参与地面寻路
        if (unit.IsTeleporter)
        {
            unit.SetMovePriority(++_moveOrderSequence);
#if NEX_BETA
            Warp(unit,x,y);
#else
            unit.TeleportTo(x, y);
#endif
            return;
        }

        // 目标未变化且仍在赶路时无需重算（矿车会每帧请求同一个目的地）。
        // 步兵目标落在 0.5 格的小格上，去重范围也要相应缩小
        var goalTolerance = isInfantry ? 0.3f : 0.75f;
        if (unit.State == UnitState.Moving
            && MathF.Abs(unit.GoalX - x) < goalTolerance
            && MathF.Abs(unit.GoalY - y) < goalTolerance
#if NEX_BETA
            && (BridgeVersion == 0 || unit.IsAircraft || unit.RouteIsOpen(PathfinderFor(unit)))
#endif
            )
        {
            return;
        }

        // 飞机在空中直线飞过去：没有地面障碍，也不需要寻路
        if (unit.IsAircraft)
        {
            // 收到移动指令一律起飞：停在机位上的、还在降落进近中的都要先让出机位再飞
            unit.TakeOff();

            unit.SetMovePriority(++_moveOrderSequence);
            unit.MoveAlong(new[] { (x, y) });
            return;
        }

        var resolution = isInfantry ? 2 : 1;
        var pathfinder = PathfinderFor(unit);
        var cells = pathfinder.FindPath(
            (int)MathF.Floor(unit.X * resolution),
            (int)MathF.Floor(unit.Y * resolution),
            (int)MathF.Floor(x * resolution),
            (int)MathF.Floor(y * resolution),
            unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);

        if (cells is null)
        {
#if NEX_BETA
            if (Experience.StopOnNoPath && unit.State == UnitState.Moving && unit.BoardingTransport == null)
                unit.Stop();
#endif
            return;
        }

        // 新的移动指令：序号越大越「后到」，遇到对向交通时由后到的一方让路
        unit.SetMovePriority(++_moveOrderSequence);
#if NEX_BETA
        if (isInfantry && cells.Count == 0)
        {
            // 同一个小格里改令仍要取消旧路线，并走到格心。
            unit.Stop();
            return;
        }
#endif
        unit.MoveAlong(ToWaypoints(pathfinder.SmoothPath(unit.X, unit.Y, cells,
            exempt: isInfantry ? ExemptCells(unit) : null,
            canCrushDecorations: unit.CanCrushDecorations, canCrossWater: unit.IsHovering,
            waterOnly: unit.IsNaval, clearance: unit.PathClearance), resolution));
    }

    /// <summary>
    /// 群体移动：在点击点周围生成互不重复的队形槽位，再用一次多源流场算出所有单位
    /// 到最近槽位的路径。几百个单位也只有一次寻路遍历，而不是每个单位各跑一次 A*。
    /// 不可达的单位不会退回目标中心，也不会带着旧指令乱走。
    /// </summary>
    /// <summary>
    /// 步兵移动目标吸附到小格：优先点击点所在小格；被占或不可走时先找同一大格内的空小格，
    /// 再逐圈向外找最近的空小格（满员绕行）。返回小格中心。
    /// </summary>
    private (float X, float Y) ResolveInfantryGoal(Unit unit, float x, float y)
    {
        var subWidth = Width * 2;
        var subHeight = Height * 2;
        var centerX = Math.Clamp((int)MathF.Floor(x * 2f), 0, subWidth - 1);
        var centerY = Math.Clamp((int)MathF.Floor(y * 2f), 0, subHeight - 1);

#if !NEX_BETA
        var ownX = Math.Clamp((int)MathF.Floor(unit.X * 2f), 0, subWidth - 1);
        var ownY = Math.Clamp((int)MathF.Floor(unit.Y * 2f), 0, subHeight - 1);
#endif

        // 在点击点附近挑「离点击点最近」的空小格。
        // 不能按小格一圈圈行优先取第一个空位：点击点被占时，会挑到同一圈里
        // 离点击点更远的斜对角小格，看起来就像走到远一点的格子去了
        const int searchRadius = 6;
        var bestDistance = float.MaxValue;
        var bestX = centerX;
        var bestY = centerY;
        var found = false;

        for (var offsetY = -searchRadius; offsetY <= searchRadius; offsetY++)
        {
            for (var offsetX = -searchRadius; offsetX <= searchRadius; offsetX++)
            {
                var sx = centerX + offsetX;
                var sy = centerY + offsetY;
                if (sx < 0 || sy < 0 || sx >= subWidth || sy >= subHeight)
                    continue;

                var bigX = sx / 2;
                var bigY = sy / 2;
                if (RouteVehicleAt(bigX, bigY))
                    continue;

                if (!AllowsMover(bigX, bigY, unit))
                    continue;

#if NEX_BETA
                if (ReservedByOther(unit, (sx, sy))) continue;
#else
                if (HasInfantryAtSubCell(sx, sy) && (sx != ownX || sy != ownY))
                    continue;

                // 别人正在赶往这个小格（还没走到，占位表里还是空的）也算被占
                if (IsSubCellTargetedByOtherInfantry(unit, sx, sy))
                    continue;
#endif

                var candidateX = (sx + 0.5f) / 2f;
                var candidateY = (sy + 0.5f) / 2f;
                var dx = candidateX - x;
                var dy = candidateY - y;
                var distance = (dx * dx) + (dy * dy);
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                bestX = sx;
                bestY = sy;
                if (distance == 0f) return (candidateX, candidateY);
                found = true;
            }
        }

        if (!found)
            return (x, y);

        return ((bestX + 0.5f) / 2f, (bestY + 0.5f) / 2f);
    }

#if NEX_BETA
    // 这些临时槽位仅用于挑选落点。物理占格表仍登记途经的步兵，供载具判定。
    private readonly HashSet<(int X, int Y)> _infantrySlots = new();
    private readonly List<Unit> _waitingForSlot = new();

    private static (int X, int Y) SubCell(float x, float y) =>
        ((int)MathF.Floor(x * 2), (int)MathF.Floor(y * 2));

    private readonly Dictionary<(int X, int Y), int> _reservations = new();
    private List<Unit> _slotChanges = new();
    private int _reservationCount = -1, _reservationSequence;

    private static (int X, int Y)? Reservation(Unit u)
    {
        if (u.IsDead || u.IsLoaded || u.HasJetpack) return null;
        if (u.SeekingPost) return u.PostGoal is {} goal ? SubCell(goal.X, goal.Y) : null;
        if (u.State == UnitState.Moving) return SubCell(u.GoalX, u.GoalY);
        return u.IsTrafficMoving ? null : SubCell(u.X, u.Y);
    }

    // 单人下令只排除自己。多人共用一格时保留其他人的引用。
    private void RefreshReservations()
    {
        // 新增单位必定递增序号。只移除时数量变化，同时增删也能识别。
        if (_reservationCount != _units.Count || _reservationSequence != _nextUnitId)
        {
            _reservationCount = _units.Count;
            _reservationSequence = _nextUnitId;
            _reservations.Clear();
            // 离场单位可能被外部继续引用，旧通知不能写入新表。
            _slotChanges.Clear();
            _slotChanges = new();
            foreach (var u in _units)
                if (!u.IsVehicle) Record(u);
            return;
        }
        foreach (var u in _slotChanges)
        {
            if (u.LastReservation is {} prior)
            {
                int n = _reservations[prior];
                if (n == 1) _reservations.Remove(prior);
                else _reservations[prior] = n - 1;
            }
            Record(u);
        }
        _slotChanges.Clear();

        void Record(Unit u)
        {
            u.SlotChanges = _slotChanges;
            u.LastReservation = Reservation(u);
            if (u.LastReservation is {} slot)
                _reservations[slot] = _reservations.GetValueOrDefault(slot) + 1;
        }
    }

    private void CollectInfantrySlots(HashSet<Unit> group)
    {
        _infantrySlots.Clear();
        foreach (var other in _units)
            if (!other.IsVehicle && !group.Contains(other) && Reservation(other) is {} slot)
                _infantrySlots.Add(slot);
    }

    private void SettleIdleInfantry()
    {
        _infantrySlots.Clear();
        _waitingForSlot.Clear();
        // 先保留原有站位和正在架设、开火的单位。经过这里的步兵不占停靠位。
        foreach (var u in Candidates(UnitWork.Infantry))
        {
            if (u.IsVehicle || u.HasJetpack || u.IsDead || u.IsLoaded || u.MovementControlled || u.IsTrafficMoving) continue;
            if (u.State != UnitState.Idle || u.IsDeployed)
                _infantrySlots.Add(SubCell(u.X, u.Y));
            else if (u.NeedsInfantrySlot || !_infantrySlots.Add(SubCell(u.X, u.Y)))
                _waitingForSlot.Add(u);
        }
        if (_waitingForSlot.Count == 0) return;

        // 正常到位不另发移动指令。重复落点和中途停止才需要就近补位。
        bool needsSpace = false;
        foreach (var u in _waitingForSlot)
        {
            var cell = SubCell(u.X, u.Y);
            u.NeedsInfantrySlot = !(u.X == (cell.X + .5f) / 2 && u.Y == (cell.Y + .5f) / 2 &&
                _infantrySlots.Add(cell));
            needsSpace |= u.NeedsInfantrySlot;
        }
        if (!needsSpace) return;
        foreach (var u in Candidates(UnitWork.Infantry))
            if (!u.IsVehicle && (u.State == UnitState.Moving || u.SeekingPost) && Reservation(u) is {} goal)
                _infantrySlots.Add(goal);

        foreach (var u in _waitingForSlot)
        {
            if (!u.NeedsInfantrySlot) continue;
            var path = _infantryPathfinder.FindInfantryStop(u, (x, y) => !_infantrySlots.Contains((x, y)));
            if (path is null) continue;
            _infantrySlots.Add(path[^1]);
            // 用八向步法入位，沿用地形和载具检查，不瞬移或挤开邻兵。
            float delay = u.ScanDelay;
            u.MoveAlong(ToWaypoints(path, 2));
            u.ScanDelay = delay;
            u.NeedsInfantrySlot = false;
        }
    }
#else
    /// <summary>这个小格是否已经被别的步兵当作移动目标（还没走到时占位表是空的）。</summary>
    private bool IsSubCellTargetedByOtherInfantry(Unit unit, int subX, int subY)
    {
        foreach (var other in _units)
        {
            // 只把「自己人」正在赶往的目标算作被占，敌人去哪不影响我们的落点
            if (other == unit || other.IsDead || other.IsLoaded
                || other.Owner != unit.Owner
                || other.State != UnitState.Moving
                || other.IsVehicle)
                continue;

            if ((int)MathF.Floor(other.GoalX * 2f) == subX
                && (int)MathF.Floor(other.GoalY * 2f) == subY)
                return true;
        }

        return false;
    }

#endif

    public void OrderMoveGroup(IReadOnlyList<Unit> units, float x, float y)
    {
#if NEX_BETA
        foreach(var member in units)
            if (!member.InMotion)
            {
                _plans.Remove(member);
                InterruptMoveJobs(member);
            }
#endif
        var alive = new List<Unit>();
        foreach (var unit in units)
            if (!unit.IsDead
#if NEX_BETA
                && !unit.InMotion
#endif
                ) alive.Add(unit);

        if (alive.Count == 0)
            return;

        if (alive.Count == 1)
        {
            OrderMove(alive[0], x, y);
            return;
        }

        // 飞机不参与地面队形：各自直线飞向点击点，其余单位再按槽位排布
#if NEX_BETA
        var aircraft = alive.FindAll(unit => unit.IsAirTarget);
#else
        var aircraft = alive.FindAll(unit => unit.IsAircraft);
#endif
        if (aircraft.Count > 0)
        {
#if NEX_BETA
            alive.RemoveAll(unit => unit.IsAirTarget);
#else
            alive.RemoveAll(unit => unit.IsAircraft);
#endif
            foreach (var plane in aircraft)
                OrderMove(plane, x, y);

            if (alive.Count == 0)
                return;

            if (alive.Count == 1)
            {
                OrderMove(alive[0], x, y);
                return;
            }
        }

        // 超时空步兵不参与队形：各自传送到点击点附近，单兵寻路会自动吸附到空小格
        var teleporters = alive.FindAll(unit => unit.IsTeleporter);
        if (teleporters.Count > 0)
        {
            alive.RemoveAll(unit => unit.IsTeleporter);
            foreach (var teleporter in teleporters)
                OrderMove(teleporter, x, y);

            if (alive.Count == 0)
                return;

            if (alive.Count == 1)
            {
                OrderMove(alive[0], x, y);
                return;
            }
        }

        // 步兵和载具用两套网格：载具先按大格编队，步兵随后按 2×2 小格编队，
        // 并把载具槽位占用的大格整体排除，避免步兵小格落进车体占位块
        var infantry = alive.FindAll(unit => !unit.IsVehicle);
        if (infantry.Count > 0)
            alive.RemoveAll(unit => !unit.IsVehicle);

        if (alive.Count == 0)
        {
            OrderInfantryGroupMove(infantry, x, y, null);
            return;
        }

        var centerX = (int)MathF.Floor(x);
        var centerY = (int)MathF.Floor(y);

#if NEX_BETA
        if (infantry.Count == 0 && CanKeepGroup(alive, centerX, centerY)) return;
#endif
        // 按到点击点的远近排队：离得近的单位分靠前的槽位，后排单位就会穿过前排
        // 走向队形深处。若反过来乱配，整支队伍会全堵在队形靠近自己的那一条边上
        alive.Sort((a, b) => DistanceSquaredTo(a, x, y).CompareTo(DistanceSquaredTo(b, x, y)));

        // 各种通行能力独立规划，共用同一张预留表与同一个指令序号。
        var reserved = new bool[Width * Height];
        var groupPriority = ++_moveOrderSequence;
#if NEX_BETA
        (_lastGroupX, _lastGroupY, _lastGroupSize, _lastGroupPriority) =
            (centerX, centerY, alive.Count, groupPriority);
#endif
        foreach (var batch in alive.GroupBy(MovementProfile))
        {
            var members = batch.ToList();
            var blocks = members.Select(FormationBlockOf).ToArray();
            var slots = BuildFormationSlots(centerX, centerY, blocks, reserved, members[0]);
            // 同型车从远端开始填充队形，先到的前排不用挡住后排的入口。
            if (slots.Count > 1 && blocks.All(block => block == blocks[0]))
            {
                var dx = x - members.Average(u => u.X);
                var dy = y - members.Average(u => u.Y);
                if (dx * dx + dy * dy > slots.Count)
                {
                    slots = slots.OrderByDescending(c => c.X * dx + c.Y * dy).ToList();
#if NEX_BETA
                    AlignRanks(members, slots, dx, dy);
#endif
                }
            }
            // 落在新队形内的同尺寸车辆优先保留脚下的位置，减少近距离对穿。
            var lookup = new Dictionary<(int X, int Y), int>();
            for (var i = 0; i < slots.Count; i++)
                lookup[slots[i]] = i;
            for (var i = 0; i < slots.Count; i++)
            {
                var current = ((int)MathF.Floor(members[i].X), (int)MathF.Floor(members[i].Y));
                if (!lookup.TryGetValue(current, out var j) || blocks[i] != blocks[j]
                    || !lookup.ContainsKey(slots[i])) continue;
                lookup.Remove(current);
                if (i == j) continue;
                lookup[slots[i]] = j;
                (slots[i], slots[j]) = (slots[j], slots[i]);
            }
            MoveToSlots(members, slots, groupPriority);
        }

        // 载具走完后，步兵再按小格队形各自出发
        if (infantry.Count > 0)
            OrderInfantryGroupMove(infantry, x, y, reserved);
    }

    /// <summary>步兵按 2×2 小格编队移动，每个小格最多分给一个步兵。</summary>
    private void OrderInfantryGroupMove(List<Unit> alive, float x, float y, bool[]? reservedVehicleCells)
    {
        if (alive.Count == 0)
            return;

        alive.Sort((a, b) => DistanceSquaredTo(a, x, y).CompareTo(DistanceSquaredTo(b, x, y)));

        var centerSubX = Math.Clamp((int)MathF.Floor(x * 2f), 0, Width * 2 - 1);
        var centerSubY = Math.Clamp((int)MathF.Floor(y * 2f), 0, Height * 2 - 1);

        var slots = BuildInfantryFormationSlots(alive, centerSubX, centerSubY, reservedVehicleCells);

        MoveToSlots(alive, slots, ++_moveOrderSequence);
    }

    private readonly record struct MovementKey(int Grid, bool Crush, bool Hover, bool Naval, int Clearance, int Surface, bool Below);

    private MovementKey MovementProfile(Unit u)
    {
        int surface=0;
        bool below=false;
#if NEX_BETA
        if(Sea!=null || GroundNodeCount!=0) surface=(int)AccessOf(u);
        below=u.BelowSpan!=null;
#endif
        return new(PathResolution(u), u.CanCrushDecorations, u.IsHovering, u.IsNaval, u.PathClearance, surface, below);
    }

    private void MoveToSlots(List<Unit> members, List<(int X, int Y)> slots, int priority)
    {
        foreach (var batch in members.Take(slots.Count).Select((unit, i) => (unit, i))
                     .GroupBy(item => MovementProfile(item.unit)))
        {
            var p = batch.Key;
            var finder = PathfinderFor(batch.First().unit);
#if NEX_BETA
            // 全队直达时不必先铺整图距离场。任意一条受阻就保留批量寻路。
            if (p.Grid == 1 && batch.All(item =>
                item.unit.UsesMotion && finder.CanSlide(item.unit, slots[item.i].X + 0.5f, slots[item.i].Y + 0.5f, preferDry:true)))
            {
                foreach (var (unit, i) in batch)
                {
                    var goal = slots[i];
                    unit.SetMovePriority(priority);
                    if ((int)unit.X == goal.X && (int)unit.Y == goal.Y) unit.Stop();
                    else unit.MoveAlong(new[] { (goal.X + 0.5f, goal.Y + 0.5f) });
                }
                continue;
            }
#endif
            var starts = batch.Select(item => ((int)MathF.Floor(item.unit.X * p.Grid),
                (int)MathF.Floor(item.unit.Y * p.Grid))).ToArray();
            var goals = batch.Select(item => slots[item.i]).ToArray();
            var paths = finder.FindSlottedPaths(starts, goals, p.Crush, p.Hover, p.Naval, p.Clearance);
            var index = 0;
            foreach (var (unit, _) in batch)
            {
                var path = paths[index++];
                if (path is null || path.Count == 0)
                {
                    unit.Stop();
                    continue;
                }
                unit.SetMovePriority(priority);
                var waypoints = finder.SmoothPath(unit.X, unit.Y, path, p.Grid == 2,
                    p.Grid == 2 ? ExemptCells(unit) : null, p.Crush, p.Hover, p.Naval, p.Clearance);
                unit.MoveAlong(ToWaypoints(waypoints, p.Grid));
            }
        }
        for (var i = slots.Count; i < members.Count; i++)
            members[i].Stop();
    }

    /// <summary>
    /// 步兵小格队形：以点击小格为中心逐圈外扫，每个小格最多一个步兵；
    /// 载具占位的大格整体跳过；组员自己脚下的小格不算被占，允许原地站定。
    /// </summary>
    private List<(int X, int Y)> BuildInfantryFormationSlots(
        IReadOnlyList<Unit> units, int centerSubX, int centerSubY, bool[]? reservedVehicleCells)
    {
        var subWidth = Width * 2;
        var subHeight = Height * 2;
        var slots = new List<(int X, int Y)>(units.Count);
        var assigned = new bool[subWidth * subHeight];
#if NEX_BETA
        CollectInfantrySlots(new HashSet<Unit>(units));
        foreach (var (sx, sy) in _infantrySlots)
            if ((uint)sx < subWidth && (uint)sy < subHeight)
                assigned[sy * subWidth + sx] = true;
#endif

        var maxRadius = Math.Max(Width, Height);
        var candidates = new (int X, int Y, int Distance)[4];
        var full = new bool[Width * Height];
        var centerBigX = centerSubX / 2;
        var centerBigY = centerSubY / 2;
        foreach (var unit in units)
        {
#if !NEX_BETA
            var ownX = Math.Clamp((int)MathF.Floor(unit.X * 2f), 0, subWidth - 1);
            var ownY = Math.Clamp((int)MathF.Floor(unit.Y * 2f), 0, subHeight - 1);
#endif
            var placed = false;

            // 先按大格一圈圈外扫：同一个大格的四个小格会先被填满，再占用相邻大格
            for (var radius = 0; radius <= maxRadius && !placed; radius++)
            {
                for (var offsetY = -radius; offsetY <= radius && !placed; offsetY++)
                {
                    for (var offsetX = -radius; offsetX <= radius && !placed; offsetX++)
                    {
                        if (Math.Abs(offsetX) != radius && Math.Abs(offsetY) != radius)
                            continue;

                        var bigX = centerBigX + offsetX;
                        var bigY = centerBigY + offsetY;
                        if (bigX < 0 || bigY < 0 || bigX >= Width || bigY >= Height)
                            continue;

                        if (full[bigY * Width + bigX]) continue;
                        if (reservedVehicleCells is not null
                            && reservedVehicleCells[bigY * Width + bigX])
                            continue;

                        if (RouteVehicleAt(bigX, bigY))
                            continue;

                        if (!AllowsMover(bigX, bigY, unit))
                            continue;

                        // 这一个格里的四个小格，按离点击点由近到远依次尝试

                        var count = 0;
                        for (var sy = bigY * 2; sy < bigY * 2 + 2; sy++)
                            for (var sx = bigX * 2; sx < bigX * 2 + 2; sx++)
                                candidates[count++] = (sx, sy,
                                    Math.Abs(sx - centerSubX) + Math.Abs(sy - centerSubY));
                        Array.Sort(candidates, (a, b) => a.Distance.CompareTo(b.Distance));

                        foreach (var candidate in candidates)
                        {
                            var index = candidate.Y * subWidth + candidate.X;
                            if (assigned[index])
                                continue;

#if !NEX_BETA
                            // 已经被别人占着的小格跳过；自己脚下的那个小格可以分给自己
                            if (HasInfantryAtSubCell(candidate.X, candidate.Y)
                                && (candidate.X != ownX || candidate.Y != ownY))
                                continue;
#endif

                            assigned[index] = true;
                            var first = bigY * 2 * subWidth + bigX * 2;
                            full[bigY * Width + bigX] = assigned[first] && assigned[first + 1]
                                && assigned[first + subWidth] && assigned[first + subWidth + 1];
                            slots.Add((candidate.X, candidate.Y));
                            placed = true;
                            break;
                        }
                    }
                }
            }

            if (!placed)
                break;
        }

        return slots;
    }

    /// <summary>走进这个距离以内就算上船（格）：船体大，靠岸时乘客要能从岸上够到船身。</summary>
    private const float BoardingRange = 3.2f;

    /// <summary>
    /// 走到离船这么近才算进了船体（格）：船所在格本来就能站人时（悬浮船停在陆地上），
    /// 载具要一直走到船所在的格心，走到跟前才上船。
    /// </summary>
    private const float BoardingOnFootRange = 1.0f;

    /// <summary>按 F 卸货时，两个乘客下船之间的间隔（秒）。</summary>
    private const float UnloadInterval = 0.35f;

    /// <summary>上船间隔（秒）：同一艘船一次只收一个载具，不会一帧全进去。</summary>
    private const float BoardingInterval = 0.35f;

    /// <summary>在船边 / 落点周围向外找几格。</summary>
    private const int BoardingSearchRadius = 3;

    /// <summary>
    /// 上船：把选中的载具派到船边，靠近后按各自 Size 占用载员容量。
    /// 船装不下的单位会留在原地；船只自己也上不了别的船。
    /// </summary>
    public void OrderLoad(IReadOnlyList<Unit> units, Unit transport)
    {
        _ = TryOrderLoad(units,transport);
    }

    public Unit? TryOrderLoad(IReadOnlyList<Unit> units, Unit transport)
    {
        if (transport.IsDead || transport.IsLoaded || transport.CargoCapacity <= 0)
            return null;

        // 直升机必须落地后才能装载：悬停/降落途中不允许上机
        if (transport.IsHelicopter && (transport.IsAirborne || transport.IsLanding))
            return null;

        foreach (var unit in units)
        {
            if (unit == transport || unit.IsDead || unit.IsLoaded || unit.IsNaval)
                continue;

            if (!transport.CanCarry(unit))
                continue;

#if NEX_BETA
            if (unit.Owner != transport.Owner || FindUnit(transport.Id) != transport || FindUnit(unit.Id) != unit)
                continue;
            if (unit.Type == ProductCatalog.HarvesterType)
            {
                _plans.Remove(unit);
                CancelHarvest(unit);
            }
            transport.QueueBoarder(unit);
#endif
            unit.BoardingTransport = transport;
#if NEX_BETA
            if (TransportSettings.Active.UsesQueue) continue;
#endif
            OrderMoveToShip(unit, transport);
        }
#if NEX_BETA
        if (TransportSettings.Active.UsesQueue && transport.Boarders != null)
        {
            TrimBoarders(transport);
            ArrangeBoarders(transport, 0);
        }
#endif
        foreach (var unit in units)
            if (!unit.IsDead && unit != transport && unit.BoardingTransport == transport) return unit;
        return null;
    }

    /// <summary>
    /// 按 F 卸货：从最后上船的那个开始，每隔一小段时间放出一个乘客，
    /// 全部放完自动结束；周围挤得没地方落脚时停在队列里等下一帧。
    /// </summary>
    public void OrderUnloadAll(Unit transport)
    {
#if NEX_BETA
        _plans.Remove(transport);
#endif
        if (transport.IsDead || transport.IsLoaded || transport.Cargo.Count == 0)
            return;

        // 直升机必须落地后才能卸载：空中不允许放人
        if (transport.IsHelicopter && (transport.IsAirborne || transport.IsLanding))
            return;

        // 卸货时船必须停着：先停下再逐个放人
#if NEX_BETA
        transport.OnlyPassenger = null;
        transport.RapidUnload = false;
#endif
        transport.Stop();
        transport.BeginUnload();
        transport.UnloadDelay = UnloadInterval;
    }

    /// <summary>逐个卸货的计时器：每过一个间隔从船尾放出一个乘客（与上船顺序相反）。</summary>
    private void UpdateUnloading(float dt)
    {
#if NEX_BETA
        foreach (var transport in Candidates(UnitWork.Boarding))
#else
        foreach (var transport in _units)
#endif
        {
            if (!transport.IsUnloading)
                continue;
#if NEX_BETA
            if (transport.MovementControlled) continue;
#endif

            // 船开起来就不能继续卸货：有卸载任务但船在动时直接取消剩余队列
            if (transport.IsDead || transport.IsLoaded || transport.Cargo.Count == 0
                || transport.State == UnitState.Moving
                || (transport.IsHelicopter && (transport.IsAirborne || transport.IsLanding)))
            {
                transport.StopUnload();
                continue;
            }

            transport.UnloadDelay -= dt;
            if (transport.UnloadDelay > 0f)
                continue;

#if NEX_BETA
            // 每次到达卸载时刻才取当前队首。没有落点时保留顺序。
            var passenger = transport.OnlyPassenger ?? transport.PassengerAtExit(0);
            // 连续点上、下车时，先走完入舱这一步，再从下车口出现。
            if (passenger.ShowingEntry) continue;
            if (transport.OnlyPassenger != null && !transport.Cargo.Contains(passenger))
            {
                transport.StopUnload();
                continue;
            }
#else
            var passenger = transport.Cargo[transport.Cargo.Count - 1];
#endif
            var centerX = (int)MathF.Floor(transport.X);
            var centerY = (int)MathF.Floor(transport.Y);
#if NEX_BETA
            TransportDoor door=default;
            (float X,float Y) position;
            if (!(TransportSettings.Active.Enabled
                ? DoorLanding(transport,passenger,false,out door,out position)
                : TryFindDropCell(passenger,centerX,centerY,out position)))
#else
            if (!TryFindDropCell(passenger, centerX, centerY, out var position))
#endif
            {
                transport.UnloadDelay = UnloadInterval;
                continue;
            }

#if NEX_BETA
            if(!RampReady(transport,passenger,door,new(position.X,position.Y),dt))continue;
            bool single = transport.OnlyPassenger != null;
            if (single) MovePassenger(transport, passenger, 0, false);
            if (transport.PassengerAtExit(0) != passenger) { transport.StopUnload(); continue; }
            transport.RemovePassengerAtExit(passenger);
            if (single) transport.StopUnload();
#else
            transport.Cargo.RemoveAt(transport.Cargo.Count - 1);
#endif
            passenger.ExitTransport(position.X, position.Y);
#if NEX_BETA
            passenger.ThroughDoor(transport,door,new(position.X,position.Y),false);
            PushSound(Media.Cue(transport.Type,"LeaveTransportSound"),(transport.X,transport.Y));
#endif
            MarkUnitCell(passenger);
#if NEX_BETA
            if (transport.RapidUnload && Avionics != null) transport.UnloadDelay = Avionics.UnloadMs * .001f;
            else
#endif
                transport.UnloadDelay = UnloadInterval;

            // 卸掉乘客后 IFV 立刻换回对应档位（空车即默认导弹）
            transport.RefreshIfvMode();

            // 最后一个乘客下机就立刻结束卸货，避免残留在卸货状态里把刚装回来的乘客又放下去
            if (transport.Cargo.Count == 0)
                transport.StopUnload();
        }
    }

    /// <summary>
    /// 不启用尾后队列时，按原有舱门或船格选择接驳点。
    /// </summary>
    private void OrderMoveToShip(Unit unit, Unit transport)
    {
#if NEX_BETA
        if(TransportSettings.Active.Enabled)
        {
            if(AtDoor(unit,transport)) unit.Stop();
            else if(DoorLanding(transport,unit,true,out _,out var spot)) MoveCore(unit,spot.X,spot.Y);
            else if(unit.State==UnitState.Moving) unit.Stop();
            return;
        }
#endif
        if (CanStepOntoShip(unit, transport))
        {
            MoveCore(unit, transport.X, transport.Y);
            return;
        }

        if (TryGetBoardingCell(unit, transport, out var cell))
            MoveCore(unit, cell.X + 0.5f, cell.Y + 0.5f);
        else
            unit.Stop();
    }

    /// <summary>这个单位能不能站到运输船所在的那一格上（悬浮船停在陆地时才能走进去）。</summary>
    private bool CanStepOntoShip(Unit unit, Unit transport)
    {
        // 直升机落地后机身本身占着格子，乘客站不进去；让它走到旁边再上机
        if (transport.IsHelicopter)
            return false;

        var cellX = (int)MathF.Floor(transport.X);
        var cellY = (int)MathF.Floor(transport.Y);
        return AllowsMover(cellX, cellY, unit);
    }

    /// <summary>船周围对某个单位可走、且没被别的单位占住的格子（离船最近的一个）。</summary>
    private bool TryGetBoardingCell(Unit unit, Unit transport, out (int X, int Y) cell)
        => TryFindNearbyCell(unit, (int)MathF.Floor(transport.X), (int)MathF.Floor(transport.Y), out cell);

    /// <summary>从圆心向外找一块该单位能站、且没被占住的格子。</summary>
    private bool TryFindNearbyCell(Unit unit, int centerX, int centerY, out (int X, int Y) cell)
    {
        cell = default;
        for (var radius = 0; radius <= BoardingSearchRadius; radius++)
        {
            var best = float.MaxValue;
            var found = false;

            for (var dy = -radius; dy <= radius; dy++)
                for (var dx = -radius; dx <= radius; dx++)
                {
                    // 只看当前这一圈，内圈上一轮已经扫过
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                        continue;

                    var x = centerX + dx;
                    var y = centerY + dy;
                    if (!AllowsMover(x, y, unit))
                        continue;
                    if (IsBlockedByOtherUnit(unit, x + 0.5f, y + 0.5f, out _))
                        continue;

                    var distance = dx * dx + dy * dy;
                    if (distance >= best)
                        continue;

                    best = distance;
                    cell = (x, y);
                    found = true;
                }

            if (found)
                return true;
        }

        return false;
    }

    /// <summary>卸载落点：步兵落到空小格，其它单位沿用「向外找可走空地」的规则。</summary>
    private bool TryFindDropCell(Unit passenger, int centerX, int centerY, out (float X, float Y) position)
    {
        // 步兵按 2×2 小格落位：一个大格可以同时下来四个步兵
        if (!passenger.IsVehicle)
        {
            var subWidth = Width * 2;
            var subHeight = Height * 2;
            var centerSubX = (centerX * 2) + 1;
            var centerSubY = (centerY * 2) + 1;

            for (var radius = 0; radius <= BoardingSearchRadius * 2; radius++)
            {
                var best = float.MaxValue;
                var found = false;
                var bestPosition = default((float X, float Y));

                for (var dy = -radius; dy <= radius; dy++)
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                            continue;

                        var sx = centerSubX + dx;
                        var sy = centerSubY + dy;
                        if (sx < 0 || sy < 0 || sx >= subWidth || sy >= subHeight)
                            continue;

                        var bigX = sx / 2;
                        var bigY = sy / 2;
                        if (RouteVehicleAt(bigX, bigY)
                            || !AllowsMover(bigX, bigY, passenger))
                            continue;

                        var x = (sx + 0.5f) / 2f;
                        var y = (sy + 0.5f) / 2f;
                        if (HasInfantryAtSubCell(sx, sy) || IsBlockedByOtherUnit(passenger, x, y, out _))
                            continue;

                        var distance = dx * dx + dy * dy;
                        if (distance >= best)
                            continue;

                        best = distance;
                        bestPosition = (x, y);
                        found = true;
                    }

                if (found)
                {
                    position = bestPosition;
                    return true;
                }
            }

            position = default;
            return false;
        }

        if (TryFindNearbyCell(passenger, centerX, centerY, out var cell))
        {
            position = (cell.X + 0.5f, cell.Y + 0.5f);
            return true;
        }

        position = default;
        return false;
    }

    /// <summary>
    /// 上船队列：走到 BoardingRange 以内就装船；船没了或装满了就取消任务。
    /// 同一艘船按 BoardingInterval 一个接一个地收人，不会把等着上船的单位一帧全吞进去。
    /// 每帧在单位更新之后跑一次。
    /// </summary>
    private bool UpdateBoarding(float dt)
    {
        bool work = false;
        // 先统一走计时，免得计时器挂在后面的运输船上、排在前面的乘客多等一帧
#if NEX_BETA
        AlignUnitRows();
        for (int i = 0; (i = NextActive(UnitWork.Boarding, i, _units.Count)) < _units.Count; i++)
#else
        foreach (var unit in _units)
#endif
        {
#if NEX_BETA
            var unit = _units[i];
            if (!unit.HasBoardingWork)
            {
                Retire(UnitWork.Boarding, i);
                continue;
            }
            if (unit.Boarders != null)
            {
                TrimBoarders(unit);
                if (TransportSettings.Active.UsesQueue) ArrangeBoarders(unit, dt);
            }
            // Cargo 允许外部直接添加乘客，在既有的登船检查中同步一次。
            if (unit.CargoCount != 0) unit.WakeWeapons();
#endif
            if (unit.BoardDelay > 0f)
                unit.BoardDelay = MathF.Max(0f, unit.BoardDelay - dt);
            if (!work && (unit.BoardingTransport != null || unit.CargoCount != 0 || unit.IsUnloading)) work = true;
        }
        // 登卸与乘员位置同步都在后面，此前只消耗计时和移除失效的排队者。
        if (!work) return false;

#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Boarding))
#else
        foreach (var unit in _units)
#endif
        {
            // 船上的乘客跟着船走：位置每帧对齐一次，卸载时才有正确的出发点
            if (unit.CargoCount > 0)
            {
                foreach (var passenger in unit.Cargo)
                    passenger.SetPosition(unit.X, unit.Y);
            }

            var transport = unit.BoardingTransport;
            if (transport is null)
                continue;

#if NEX_BETA
            if (!MayBoard(transport, unit))
#else
            if (unit.IsDead || unit.IsLoaded || transport.IsDead || !transport.CanCarry(unit))
#endif
            {
                unit.BoardingTransport = null;
                continue;
            }

            // 直升机没落地时不能上机：乘客先留在原地等它降落
            if (transport.IsHelicopter && (transport.IsAirborne || transport.IsLanding))
                continue;

#if NEX_BETA
            // 只放行已经从尾后队列走到舱门的乘员，其他人的路径由整队统一维护。
            if (TransportSettings.Active.UsesQueue && transport.AtRamp != unit)
                continue;
#endif
            if (InBoardingRange(unit, transport))
            {
                // 上一个刚进舱：等在原地，让船一个一个收
                if (transport.BoardDelay > 0f)
                    continue;

#if NEX_BETA
                var entering = TransportSettings.Active.UsesQueue ? unit : FirstReadyBoarder(transport, unit);
                var door=Entrance(transport,entering);
                var start=new System.Numerics.Vector2(entering.X,entering.Y);
                if(!RampReady(transport,entering,door,start,dt))continue;
                transport.ForgetBoarder(entering);
                transport.ExitOrder?.Add(entering);
#else
                var entering = unit;
#endif
                transport.Cargo.Add(entering);
                entering.EnterTransport(transport);
#if NEX_BETA
                transport.WakeWeapons();
                entering.ThroughDoor(transport,door,start,true);
                PushSound(Media.Cue(transport.Type,"EnterTransportSound"),(transport.X,transport.Y));
#endif
                transport.BoardDelay = BoardingInterval;

                // IFV 的炮塔与武器立刻按新乘客切换
                transport.RefreshIfvMode();

                // 上了船的载具从选择与编队里剔除，面板与指令不再指向它
                _selection.Remove(entering);
                foreach (var group in _controlGroups.Values)
                    group.Remove(entering);
                continue;
            }

#if NEX_BETA
            if (TransportSettings.Active.UsesQueue) continue;
#endif
            // 还没走到：被地形或同伴挡住停下时重新派一次，避免卡在半路
            if (unit.State != UnitState.Moving)
                OrderMoveToShip(unit, transport);
        }
        return true;
    }

    private bool InBoardingRange(Unit unit, Unit transport)
    {
#if NEX_BETA
        if(TransportSettings.Active.Enabled) return AtDoor(unit,transport);
#endif
        var range = CanStepOntoShip(unit, transport) ? BoardingOnFootRange : BoardingRange;
        return DistanceSquaredTo(unit, transport.X, transport.Y) <= range * range;
    }

    private static float DistanceSquaredTo(Unit unit, float x, float y)
    {
        var dx = unit.X - x;
        var dy = unit.Y - y;
        return dx * dx + dy * dy;
    }

    private static Unit.WaypointSource ToWaypoints(List<(int X, int Y)> cells, int resolution) =>
        new(cells, resolution);

    /// <summary>
    /// 以点击格为圆心逐圈向外扫描，收集指定数量的互不重复、可通行的队形槽位。
    /// 每个单位分一格，不会出现过去「偏移重复导致多单位挤在同一格」的情况。
    /// </summary>
    internal List<(int X, int Y)> BuildFormationSlots(int centerX, int centerY, int count)
    {
        var blocks = new (int Width, int Height)[count];
        for (var i = 0; i < count; i++)
            blocks[i] = (1, 1);

        return BuildFormationSlots(centerX, centerY, blocks);
    }

    /// <summary>
    /// 按每个单位申请的占位方块大小分配队形槽位：方块之间互不重叠，
    /// 目标格本身也包含在方块内，所以载具之间不会再出现「两格车体压在一格槽位上」。
    /// 逐个单位从点击格向外扫描，先到先得，队形仍然从中心向外铺开。
    /// </summary>
    internal List<(int X, int Y)> BuildFormationSlots(int centerX, int centerY,
        IReadOnlyList<(int Width, int Height)> blocks, bool[]? reserved = null, Unit? mover = null)
    {
        var slots = new List<(int X, int Y)>(blocks.Count);
        reserved ??= new bool[Width * Height];
        // 预留只会增加。相同形状从上次成功位置继续，不再从中心反复扫描。
        var positions = new Dictionary<(int, int), IEnumerator<(int X, int Y)>>();
        foreach (var block in blocks)
        {
            if (!positions.TryGetValue(block, out var cells))
                positions[block] = cells = FormationCandidates(centerX, centerY).GetEnumerator();
            var placed = false;
            while (cells.MoveNext())
            {
                var (x, y) = cells.Current;
                if (mover is { PathClearance: > 0 } && !CanOccupyTerrain(mover, x, y))
                    continue;
                if (!TryReserveFormationBlock(x, y, Math.Max(1, block.Width), Math.Max(1, block.Height),
                        mover, reserved))
                    continue;
                slots.Add((x, y));
                placed = true;
                break;
            }
            if (!placed)
                break;
        }
        foreach (var cells in positions.Values)
            cells.Dispose();
        return slots;
    }

    private IEnumerable<(int X, int Y)> FormationCandidates(int centerX, int centerY)
    {
        centerX = Math.Clamp(centerX, 0, Width - 1);
        centerY = Math.Clamp(centerY, 0, Height - 1);
        for (var r = 0; r < Math.Max(Width, Height); r++)
        {
            for (var dy = -r; dy <= r; dy++)
            {
                var y = centerY + dy;
                if (y < 0 || y >= Height) continue;
                var step = Math.Abs(dy) == r ? 1 : 2 * r;
                for (var dx = -r; dx <= r; dx += step)
                    if (IsInside(centerX + dx, y))
                        yield return (centerX + dx, y);
            }
        }
    }

    /// <summary>
    /// 队形占位方块的边长（格）：把单位占地四舍五入成整格。
    /// 普通载具（车体一格上下）只占一格，队形里就是车挨着车停，与原版聚拢的样子一致；
    /// 大车按较长的一边预留方块，避免旋转后压进邻居的格子。
    /// 步兵固定 1×1，密集排列就是原版步兵方阵的样子。
    /// </summary>
    internal static (int Width, int Height) FormationBlockOf(Unit unit)
    {
        if (!unit.IsVehicle)
            return (1, 1);

        var size = MathF.Max(unit.FootprintLength, unit.FootprintWidth);
    #if NEX_BETA
        var side = Math.Max(1, (int)MathF.Floor(size + 0.5f));
    #else
        var side = Math.Max(2, (int)MathF.Ceiling(size));
    #endif
        return (side, side);
    }

    /// <summary>
    /// 队形占位方块相对目标格的左上角。方块以目标格为中心向外扩，
    /// 偶数边长时向左、向上各多占一格，保证目标格永远在方块内部。
    /// </summary>
    internal static (int MinX, int MinY) FormationBlockOrigin(int centerX, int centerY,
        int width, int height)
        => (centerX - width / 2, centerY - height / 2);

    /// <summary>
    /// 尝试在目标格周围圈出一块 width×height 的占位方块：所有格必须可通行且没有被占用。
    /// 成功时把整块标成已占，失败时一格都不动。
    /// </summary>
    private bool TryReserveFormationBlock(int centerX, int centerY, int width, int height,
        Unit? mover, bool[] reserved)
    {
        var (minX, minY) = FormationBlockOrigin(centerX, centerY, width, height);

        for (var y = minY; y < minY + height; y++)
        {
            if (y < 0 || y >= Height)
                return false;

            var row = y * Width;
            for (var x = minX; x < minX + width; x++)
            {
                if (x < 0 || x >= Width)
                    return false;

                var index = row + x;
                if (reserved[index] || RouteInfantryAt(x, y, mover)
                    || !AllowsMover(x, y, mover))
                    return false;
            }
        }

        for (var y = minY; y < minY + height; y++)
        {
            var row = y * Width;
            for (var x = minX; x < minX + width; x++)
                reserved[row + x] = true;
        }

        return true;
    }

    /// <summary>
    /// 找最近的同类型建筑。completedOnly 为 true 时跳过还在施工的建筑，
    /// 矿车交货只认建好的矿场，施工中的那座不能算目标。
    /// </summary>
    public Structure? NearestStructure(string type, int owner, float x, float y, bool completedOnly = false)
    {
        Structure? best = null;
        var bestDistance = float.MaxValue;

        foreach (var structure in _structures)
        {
            if (structure.Type != type || structure.Owner != owner || structure.IsDead)
                continue;

            if (completedOnly && structure.IsUnderConstruction)
                continue;

            var dx = structure.CenterX - x;
            var dy = structure.CenterY - y;
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                best = structure;
                bestDistance = distance;
            }
        }

        return best;
    }

    // ---------- 采矿 ----------

#if !NEX_BETA
    /// <summary>
    /// 采矿被打断后，隔多少秒自动回去继续。玩家手动下达移动/攻击指令时会中断采矿，
    /// 原版矿车也会在指令执行完后自行回到矿田；这里留一小段缓冲，
    /// 避免刚点完移动就被采矿任务立刻拽回去。
    /// </summary>
    private const float HarvestResumeDelay = 5f;
#endif

    /// <summary>
    /// 给矿车下达采矿指令：cellX/cellY 是指定的矿格（玩家点的那格），
    /// 传 -1 表示不指定、自动寻找最近的矿格（矿车出厂时的默认行为）。
    /// </summary>
    public void OrderHarvest(Unit unit, int cellX = -1, int cellY = -1)
    {
        if (unit.Type != "harv" || unit.IsDead)
            return;

        var job = GetOrCreateHarvestJob(unit);
        job.Phase = HarvestPhase.Approach;
        job.CellX = cellX;
        job.CellY = cellY;
        job.RefineryId = -1;
        job.Interrupted = false;
        job.ResumeTimer = 0f;
        job.Timer = 0f;
#if NEX_BETA
        ResetMiner(job, cellX >= 0);
        job.Dispatch.AssignedKey = Mining.AssignedRadius > 0 && IsInside(cellX,cellY) && OreAt(cellX,cellY)>0
            ? CellKey(cellX,cellY) : -1;
#endif
    }

    /// <summary>
    /// 手动交货：选中矿车后点自己的精炼厂，矿车直接开到这座厂卸货，
    /// 不用等采满。卸完会重新选择矿格。
    /// </summary>
    public bool OrderDeliver(Unit unit, Structure refinery)
    {
        if (unit.Type != "harv" || unit.IsDead || refinery.IsDead || refinery.IsUnderConstruction
            || !BuildingCatalog.IsRefinery(refinery.Type) || refinery.Owner != unit.Owner)
            return false;

        var job = GetOrCreateHarvestJob(unit);
        job.Phase = HarvestPhase.Hauling;
        job.RefineryId = refinery.Id;
        job.Interrupted = false;
        job.ResumeTimer = 0f;
        job.Timer = 0f;
#if NEX_BETA
        job.CellX = job.CellY = -1;
        ResetMiner(job, false);
#endif
        return true;
    }

    /// <summary>
    /// 采矿被打断：不动任务本身，只标记中断并开始计时。等玩家下达的指令执行完、
    /// 计时也走完，矿车会自己接着采（或接着把车上的矿运回矿场）。
    /// </summary>
    public void CancelHarvest(Unit unit)
    {
        if (!_jobs.TryGetValue(unit.Id, out var job))
            return;

        job.Interrupted = true;
#if NEX_BETA
        InterruptMiner(job);
#else
        job.ResumeTimer = HarvestResumeDelay;
#endif
    }

    private HarvestJob GetOrCreateHarvestJob(Unit unit)
    {
        var job = _jobs.TryGetValue(unit.Id, out var existing)
            ? existing
            : new HarvestJob { UnitId = unit.Id };

        _jobs[unit.Id] = job;
        return job;
    }

    /// <summary>
    /// 待机观察：给每辆静止的载具找一个最近的可视敌方目标，让它待机时把炮塔转向威胁方向；
    /// 看不到敌人就交回单位自己的走走停停观察。
    /// </summary>
    private void UpdateIdleThreats()
    {
        const float radiusSq = 7f * 7f;

#if NEX_BETA
        foreach (var unit in ReadCandidates(UnitWork.Guard))
#else
        foreach (var unit in _units)
#endif
        {
            if (unit.IsDead || !unit.IsVehicle || unit.State != UnitState.Idle)
                continue;
#if NEX_BETA
            if (!ScanDue(unit) || !unit.HasTurret || unit.IsLoaded) continue;
            if (!_multipleOwners && _structures.Count == 0)
            {
                unit.ClearIdleThreat();
                continue;
            }
#endif

            var nearest = float.MaxValue;
            var hasThreat = false;
            var threatX = 0f;
            var threatY = 0f;

#if NEX_BETA
            // 威胁表同样是平方级扫描：只扫 7 格半径覆盖的粗格（±2 个 4 格桶），
            // 桶内仍按平方距离精确比较，结果与扫全军一致
            const int threatBucketRadius = 2;
            var originX = (int)MathF.Floor(unit.X / CollisionBucketSize);
            var originY = (int)MathF.Floor(unit.Y / CollisionBucketSize);
            var minX = Math.Max(0, originX - threatBucketRadius);
            var maxX = Math.Min(_bucketColumns - 1, originX + threatBucketRadius);
            var minY = Math.Max(0, originY - threatBucketRadius);
            var maxY = Math.Min(_bucketRows - 1, originY + threatBucketRadius);

            for (var by = minY; by <= maxY; by++)
            {
                for (var bx = minX; bx <= maxX; bx++)
                {
                    var bucket = by * _bucketColumns + bx;
                    if (_unitBuckets[bucket].Count == 0 || _bucketOwners[bucket] == unit.Owner) continue;
                    foreach (var other in _unitBuckets[bucket])
                    {
                        if (other.Owner == unit.Owner || other.IsDead)
                            continue;

                        var dx = other.X - unit.X;
                        var dy = other.Y - unit.Y;
                        var distance = dx * dx + dy * dy;
                        if (distance >= radiusSq || distance >= nearest || !Fog.IsVisible(other))
                            continue;

                        nearest = distance;
                        hasThreat = true;
                        threatX = other.X;
                        threatY = other.Y;
                    }
                }
            }
#else
            foreach (var other in _units)
            {
                if (other.Owner == unit.Owner || other.IsDead || !Fog.IsVisible(other))
                    continue;

                var dx = other.X - unit.X;
                var dy = other.Y - unit.Y;
                var distance = dx * dx + dy * dy;
                if (distance >= radiusSq || distance >= nearest)
                    continue;

                nearest = distance;
                hasThreat = true;
                threatX = other.X;
                threatY = other.Y;
            }
#endif

            foreach (var structure in _structures)
            {
                if (structure.Owner == unit.Owner || structure.IsDead || !Fog.IsVisible(structure))
                    continue;

                var dx = structure.CenterX - unit.X;
                var dy = structure.CenterY - unit.Y;
                var distance = dx * dx + dy * dy;
                if (distance >= radiusSq || distance >= nearest)
                    continue;

                nearest = distance;
                hasThreat = true;
                threatX = structure.CenterX;
                threatY = structure.CenterY;
            }
            if (hasThreat)
                unit.SetIdleThreat(threatX, threatY);
            else
                unit.ClearIdleThreat();
        }
    }

    public void Update(float dt)
    {
        MatchSeconds += dt;
#if NEX_BETA
        Sea?.TickGyres(this,dt);
        if (Drawer!=null) DrawerTick();
        _spawnTime+=(double)dt*UnitRules.LogicFramesPerSecond;
#endif
#if NEX_BETA
        for(int ri=_lightRays.Count-1;ri>=0;--ri)
            if(MatchSeconds-_lightRays[ri].At>=_lightRays[ri].Life)_lightRays.RemoveAt(ri);
#endif
#if NEX_BETA
        StepVolcanics(dt);
        StartAbilityStep(dt);
        if(BattleRules.Active is {} weapons)
        {
            RecoverUnits(dt,weapons);
            TickBombs(weapons);
            UpdateFields(dt,weapons);
            TickParasites(weapons);
            TickWaves(weapons);
        }
        _scanFrame++;
#endif

#if NEX_BETA
        if (PerfLogEnabled)
            _perfMark = Stopwatch.GetTimestamp();
#endif

        // 碰撞粗格表按上一帧的最终站位先建一次：本帧的移动阻挡判定用的就是这套邻居。
        // 同时把上一帧被移除（尸体到期）或部署成建筑的单位留下的陈旧登记清掉
        RebuildUnitBuckets();

#if NEX_BETA
        // 索敌与威胁表都吃这一份缓存：没有裂缝发生器时整轮建筑扫描直接省掉
        RefreshGapGeneratorPresence();
        RefreshBucketOwners();
        StepTacticalOrders();
        PerfStamp(0);
#endif

        UpdateIdleThreats();

#if NEX_BETA
        PerfStamp(1);
#endif

        // 电脑对手的决策放在单位更新之前：这一帧新下的展开、建造与进攻指令
        // 立刻就能被后面的战斗与生产流程看到
        EnemyAi?.Update(dt);

#if NEX_BETA
        // 这一帧的风力与风向：与表现层同源，刮风类天气按强度折算，其余天气为 0。
        // 每架飞机再按自己的机头方向求夹角倍率，垂直风向时倍率正好是 1
        var mixedWind = Climates?.Mixed==true;
        var windStrength = WindForces.Strength(_weather.Type, _weather.Intensity);
        var windDirection = _weather.WindDirection;

        // 天气对单位的持续影响：酸雨的腐蚀与冰雹的砸伤
        StepVortex(dt);
        ApplyWeatherDamage(dt);
        StepUnitDrivers(dt, windDirection, windStrength, mixedWind);
#else
        foreach (var unit in _units)
        {
            if (unit.IsLoaded) unit.AdvanceDamageSmoke(dt);
            else unit.Update(dt);
        }
#endif

#if NEX_BETA
        PerfStamp(2);
#endif
        if (UpdateBoarding(dt)) UpdateUnloading(dt);
#if NEX_BETA
        PerfStamp(3);
#endif

        // 碾压按本帧实际站位结算：先按新位置重建粗格表，再让每条载具压死脚下和刚碾过的敌方步兵。
        // 放在移动阻挡的候选点探测里会误杀——那一步可能因为后面又碰到友军而根本没迈出去
        bool bucketsCurrent = CrushInfantryUnderVehicles();

        // 重型单位压过树木/碎石：脚下的装饰障碍清成平地，树林里开出一条路
        CrushDecorationsUnderVehicles();

#if NEX_BETA
        PerfStamp(4);
#endif

        // 体积碰撞：先把这一帧造成的重叠（新出生、被挤到一起）推回各自的格子里，
        // 再按新的站位重建占格表，后面的追击重算寻路才会绕开同伴
        bool separated = SeparateOverlappingUnits(bucketsCurrent);
        RebuildUnitCells(separated);

#if NEX_BETA
        SettleIdleInfantry();
        PerfStamp(5);
#endif

        ConvertDeployedVehicles();

        // 处理本帧被同伴挡住后单位提出的侧移/绕行请求：这一步必须在占格表刷新之后，
        // 侧移落点的空位判定看到的才是这一帧最终的站位
        UpdateStuckUnits(dt);

#if NEX_BETA
        PerfStamp(6);
#endif

#if NEX_BETA
        UpdateEngineerCaptures();
        UpdateInfiltrations();
        UpdateGarrisons();
        UpdateC4Attacks();
#else
        if (_hasEngineer) UpdateEngineerCaptures();
        if (_hasSpy) UpdateInfiltrations();
        if (_hasC4) UpdateC4Attacks();
#endif
        UpdateMindControls(dt);
#if NEX_BETA
        UpdateErasure(dt);
#endif
#if NEX_BETA
        RefreshBucketOwners();
        PerfStamp(7);
#endif
        LaunchPendingShots();
        UpdateCombatAi(dt);
#if NEX_BETA
        PerfStamp(8);
#endif
        UpdateChasing(dt);
#if NEX_BETA
        PerfStamp(9);
#endif
#if NEX_BETA
        if (BattleRules.Active is {} economyRules)
        {
            AdvanceMinerals(dt, economyRules.MineralCycle);
            AdvanceRefineries(dt, economyRules);
        }
#endif
        UpdateHarvesterJobs(dt);
        UpdateProduction(dt);
#if NEX_BETA
        UpdateAlliedSites(dt);
#endif
        UpdateStructureDefenses(dt);
        UpdateSuperWeapons(dt);
        UpdateWeatherStorms(dt);
#if NEX_BETA
        // 环境天气的强度过渡：切换后两秒左右爬到目标值，表现层按强度增减降水粒子
        if(Climates is {} climate)climate.Update(dt);else _weather.Update(dt);
#endif
        UpdatePendingNukes(dt);
        UpdateInvulnerabilities(dt);
#if NEX_BETA
        UpdateOverflights(dt);
#endif
        UpdateAircraft(dt);
        UpdateAircraftCrashImpacts();
        UpdateSpawners(dt);
#if NEX_BETA
        UpdateStrikeGroups();
#endif
#if NEX_BETA
        AdvanceBuildingOrders(dt);
#endif
        UpdateConstruction(dt);
        UpdatePacking(dt);
        UpdateRepairs(dt);
#if NEX_BETA
        if(BattleRules.Active is {} service && service.Service.Has("RepairWeapon",true))
            ServiceVehicles(service);
        else
#endif
            UpdateIfvRepairs(dt);
#if NEX_BETA
        if(BattleRules.Active is {} dock && dock.Service.Has("DockRepairs",true))
            ServiceDocks(dt,dock);
        else
#endif
            UpdateDepotRepairs(dt);
#if NEX_BETA
        PerfStamp(10);
#endif
        UpdateShells(dt);
#if NEX_BETA
        SyncMissiles();
#endif
        UpdateEffects(dt);
        UpdateAttackFlashes(dt);
#if NEX_BETA
        PerfStamp(11);
#endif
        RemoveDestroyedStructures();
#if NEX_BETA
        // OnDeath 可以先释放乘员。仍在船内的乘员按原有规则阵亡。
        FlushDeathActions();
#endif

        // 运输船被击沉时船上的载具一并损失：沉船不会把乘客完好地吐出来
#if NEX_BETA
        foreach (var ship in Candidates(UnitWork.Death))
#else
        foreach (var ship in _units)
#endif
        {
            if (!ship.IsDead || ship.CargoCount == 0)
                continue;

            for (var i = ship.Cargo.Count - 1; i >= 0; i--)
            {
                var passenger = ship.Cargo[i];
                passenger.ExitTransport(ship.X, ship.Y);
                passenger.TakeDamage(passenger.MaxHp * 2f,null,new DamageOrigin(DeathCause.TransportLoss));
                ship.Cargo.RemoveAt(i);
            }
        }

#if NEX_BETA
        FlushDeathActions();
#endif
        // 死亡动画播完的单位先留一具尸体，停留期结束后再从世界移除，对应的采矿任务一并清理。
        // 载具的残骸比步兵尸体留得更久，烧黑的车身慢慢冷却后才被抹掉
        _units.RemoveAll(unit =>
        {
            // 被战斗要塞碾死的单位只播死亡动画，不留尸体或残骸，动画一结束就从战场抹掉
#if NEX_BETA
            if (!unit.IsDead) return false;
            if (unit.IsMissileBody) return true;
            // 没抽中留残骸的载具同样当帧清掉：大片交火时残骸会堆满地面，既挡视线又拖渲染
            if (unit.IsCrashing) return false;
            var stay = unit.CrushKilled || unit.SkipGroundBody || (unit.IsVehicle && !unit.LeavesWreck)
                ? 0f
                : unit.IsVehicle ? Unit.WreckDuration : CorpseDuration;
#else
            var stay = unit.CrushKilled
                ? 0f
                : unit.IsVehicle ? Unit.WreckDuration : CorpseDuration;
#endif
            if (unit.State != UnitState.Dead || unit.DeadTime < stay)
                return false;

#if NEX_BETA
            // 当帧就被抹掉的单位赶不上本节末尾的战况统计，先在这里记一次阵亡
            ExpireWreck(unit);
            RecordDeath(unit);
            _passengerReady.Remove(unit);
#endif

            _chaseTimers.Remove(unit.Id);
            _retreatTimers.Remove(unit.Id);
            _rearmTimers.Remove(unit.Id);
            _returningAircraft.Remove(unit.Id);
#if NEX_BETA
            _chasePlanTargets.Remove(unit.Id);
#endif
            return true;
        });
#if NEX_BETA
        FlushExpiredDeaths();
#endif
        RemoveFinishedJobs();

        // 选择与编队里阵亡的单位就地剔除，面板与指令不会再指向已消失的目标
        _selection.RemoveAll(unit => unit.IsDead);
        foreach (var group in _controlGroups.Values)
            group.RemoveAll(unit => unit.IsDead);

        // 胜负判定放在本帧所有阵亡清理之后：建筑与基地车都被拔掉的归属才算出局
        if (TrackOutcome)
            Outcome = EvaluateOutcome();
#if NEX_BETA
        if(Outcome==SkirmishOutcome.Victory && float.IsPositiveInfinity(WonAt))WonAt=MatchSeconds;
#endif

        // 结算统计同样放在阵亡清理之后，尸体本帧刚刚出现时就能记上
        UpdateMatchStats();

        // 迷雾按本帧的最终站位重算：阵亡单位不再提供视野，看见过的格子只降为已探索
        Fog.Recompute(this, Scenario.PlayerOwner);

#if NEX_BETA
        PerfStamp(12);
        PerfReport();
#endif
    }

    /// <summary>开火：把单位刚打出的一发炮弹变成一段飞行中的弹道。</summary>
    private void LaunchPendingShots()
    {
#if NEX_BETA
        AlignUnitRows();
        for (int slotIndex = 0;
             (slotIndex = NextActive(UnitWork.Weapons, slotIndex, _units.Count)) < _units.Count;
             slotIndex++)
#else
        foreach (var unit in _units)
#endif
        {
#if NEX_BETA
            var unit = _units[slotIndex];
            if (!unit.HasWeaponWork)
            {
                Retire(UnitWork.Weapons, slotIndex);
                continue;
            }
            if (unit.Suspended || unit.IsDead || unit.IsLoaded) continue;
            if (unit.HeadingForService(unit.Target)) { unit.TakePendingShot(); continue; }
            if (unit.IsRadiationSource && BattleRules.Active is {} rules)
            {
                Radiate(unit,rules);
                unit.TakePendingShot();
                continue;
            }
            if (unit.CargoCount!=0) FireOpenWeapons(unit);
#endif
            // 工程师与矿车没有实战武器：工程师只在贴到敌楼时占领，矿车专责采矿
            if (unit.Type == ProductCatalog.EngineerType || unit.AttackDamage <= 0f)
                continue;

            var target = unit.TakePendingShot();
#if NEX_BETA
            if(unit.SpawnPool is {Missile:true} rack)
            {
                if(rack.MissileStep(unit,target,SpawnFrame,out var aim,out int slot))
                    LaunchSalvoAt(unit,aim!,slot);
                continue;
            }
#endif
            if (target is null || target.IsDead)
                continue;

#if NEX_BETA
            if(target is Structure tower && unit.IsCharging(tower))continue;
#endif
            // 散射防空：神盾巡洋舰把这一轮齐射分给射程内多架敌机，
            // 其余单位仍然只打锁定目标
            var aims = CollectScatterAims(unit, target);
            for (var i = 0; i < aims.Count; i++)
                LaunchSalvoAt(unit, aims[i]);

            // 战斗要塞：车内步兵跟着要塞的射击节拍一起开火
#if NEX_BETA
            if (unit.Ability==null) FirePassengerSalvo(unit,aims[0]);
#else
            FirePassengerSalvo(unit, aims[0]);
#endif
        }
    }

    /// <summary>
    /// 这一轮齐射要打的目标列表。普通单位只有锁定目标；
    /// 配了 ScatterTargets 的防空单位会再挑射程内的其它敌机，凑够目标数。
    /// </summary>
    private List<IDamageable> CollectScatterAims(Unit unit, IDamageable primary)
    {
        _scatterAims.Clear();
#if NEX_BETA
        if(unit.DistributedTargets is {} visited && primary is Unit {IsAirTarget:true} air)
        {
            _scatterAims.Add(DistributedAim(unit,air,visited));
            return _scatterAims;
        }
#endif
        _scatterAims.Add(primary);

        var wanted = unit.ScatterTargets;
#if NEX_BETA
        if (wanted <= 1 || primary is not Unit { IsAirTarget: true })
#else
        if (wanted <= 1 || primary is not Unit { IsAircraft: true })
#endif
            return _scatterAims;

        var rangeSquared = unit.AttackRange * unit.AttackRange;
        foreach (var other in _units)
        {
            if (_scatterAims.Count >= wanted)
                break;

            if (other.IsDead || other == primary || other.Owner == unit.Owner
#if NEX_BETA
                || !other.IsAirTarget || !unit.CanTargetUnit(other) || !unit.CanReachAircraft(other))
#else
                || !other.IsAircraft || !unit.CanTargetUnit(other) || !unit.CanReachAircraft(other))
#endif
            {
                continue;
            }

            var dx = other.X - unit.X;
            var dy = other.Y - unit.Y;
            if (dx * dx + dy * dy > rangeSquared)
                continue;

            _scatterAims.Add(other);
        }

        return _scatterAims;
    }

    /// <summary>朝单个目标打出一轮齐射：弹道、炮口闪光与抛壳都在这里生成。</summary>
    private void LaunchSalvoAt(Unit unit, IDamageable target, int missileSlot = -1)
    {
        var dx = target.CenterX - unit.X;
        var dy = target.CenterY - unit.Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        var safeDistance = MathF.Max(0.001f, distance);

        // 飞行时间：给了抛射体速度就按速度算（格/秒），否则沿用按距离估的经验值。
        // 打飞机时这一发走对空副武器：伤害、弹道、弹头都换成副武器那一套
#if NEX_BETA
        var projectile = unit.ProjectileAgainst(target);
        var shotDamage = unit.DamageAgainst(target);
        var shotWarhead = unit.WarheadAgainst(target);
        string? name = unit.PendingWeapon ?? unit.WeaponName;
        unit.RevealFirer(name);
        if (BattleRules.Active is {} special &&
            (PlaceBomb(unit,target,special) || Designate(unit,target,special) ||
             TryParasite(unit,target,name,special) || TrySonic(unit,target,name,special))) return;
        if (WeaponRules.Get(name) is { Suicide: true } suicide)
        {
            // 贴身攻击和被击毁走同一个一次性爆炸入口，绝不再额外发射一枚直接伤害炮弹。
            if (unit.IsDead || unit.IsInvulnerable || unit.ContactDistance(target) > unit.RangeAgainst(target)) return;
            if (shotWarhead is { CellSpread: > 0 } blast)
                unit.ConfigureDeathExplosion(shotDamage, blast.CellSpread, blast);
            DamageUnit(unit, unit.Hp, null,
                new DamageOrigin(DeathCause.DeathExplosion, (unit.X,unit.Y), Warhead:suicide.Warhead));
            return;
        }
        if (unit.IsAircraft && WeaponRules.Get(unit.PendingWeapon) is {} payload)
        {
            projectile=ProjectileRules.Get(payload.Projectile);
            shotWarhead=WarheadRules.Get(payload.Warhead);
            shotDamage=(payload.Damage??shotDamage)*unit.DamageBonus;
        }
        if (unit.Ability?.Bite==true && target is Unit {IsVehicle:false}) shotDamage=target.MaxHp;
#else
        var projectile = unit.Projectile;
        var shotDamage = unit.AttackDamage;
        var shotWarhead = unit.Warhead;
#endif
        var travelTime = projectile is { Speed: > 0.01f }
            ? Math.Clamp(distance / projectile.Speed, 0.02f, 1.2f)
            : Math.Clamp(distance * 0.025f, 0.08f, 0.3f);

        // 双管单位（天启）一次扣扳机打出两发：起点沿炮管垂直方向一左一右分开，
        // 各自带一份 AttackDamage，命中时各结算一次伤害
#if NEX_BETA
        if(missileSlot>=0)travelTime=MissileDuration(unit,distance,travelTime);
        var salvo = Math.Max(1, unit.UsesAntiAirWeapon(target)
            ? WeaponRules.Get(name)?.Burst ?? unit.SalvoCount : unit.SalvoCount);
#else
        var salvo = Math.Max(1, unit.SalvoCount);
#endif
        var sideX = -dy / safeDistance;
        var sideY = dx / safeDistance;
        int start=missileSlot<0?0:missileSlot%salvo;
        for (var shot = start; shot < (missileSlot<0?salvo:start+1); shot++)
        {
            var lateral = salvo > 1 ? (shot == 0 ? -SalvoSpread : SalvoSpread) : 0f;
            var shell = new Shell(unit.X + sideX * lateral, unit.Y + sideY * lateral,
                shotDamage, travelTime, target, !unit.HasTurret, unit,
#if NEX_BETA
                projectile, shotWarhead) { FiredWeapon=name };
            if(missileSlot>=0)RegisterMissile(shell,unit);
#else
                projectile, shotWarhead);
#endif

            // 航空炸弹从飞机当前高度开始下落
            if (projectile is { Kind: ProjectileKind.Bomb })
                shell.StartAltitude = unit.Altitude;

            _shells.Add(shell);
#if NEX_BETA
            shell.SalvoIndex = shot;
            shell.SalvoSize = salvo;
            PresentLaunch(shell,unit,shot==start?WeaponSounds.ForUnit(unit,target):null,shot,salvo);
#endif
        }

#if !NEX_BETA
        // 炮口闪光推到炮管前端（朝目标方向偏出），而不是压在车体中心；
        // 有炮管/炮塔体素登记过炮口长度时按真实长度取，没登记才退回旧的经验值。
        // 步兵的枪口在手部，偏移要小得多，否则火光会飘到身前
        var registeredMuzzle = UnitCatalog.MuzzleLengthFor(unit.Type);
        var muzzleOffset = registeredMuzzle > 0f
            ? Math.Clamp(registeredMuzzle, 0.05f, 1.5f)
            : (unit.HasTurret ? 0.55f : 0.16f);

        string? muzzleSound = null;

        for (var shot = 0; shot < salvo; shot++)
        {
            var lateral = salvo > 1 ? (shot == 0 ? -SalvoSpread : SalvoSpread) : 0f;
            var muzzleX = unit.X + dx / safeDistance * muzzleOffset + sideX * lateral;
            var muzzleY = unit.Y + dy / safeDistance * muzzleOffset + sideY * lateral;
            _effects.Add(new Effect(EffectKind.Muzzle, muzzleX, muzzleY, 0.45f, 0.12f, null, muzzleSound));
        }
#endif

        // 抛壳：每发弹壳一颗，从炮塔右侧弹出、带一点后掠，再按重力落地。
        // 单位段 Casing= 写了美术名就记进特效，渲染端有对应的 vxl/shp 就画模型，
        // 没登记素材时退回引擎程序化的黄铜弹壳
        if (unit.EjectsCasing)
        {
            for (var shot = 0; shot < salvo; shot++)
            {
                var lateral = salvo > 1 ? (shot == 0 ? -SalvoSpread : SalvoSpread) : 0f;
                _effects.Add(new Effect(EffectKind.Casing,
                    unit.X + sideX * (CasingSpawnOffset + lateral),
                    unit.Y + sideY * (CasingSpawnOffset + lateral),
                    0.12f, CasingLifeTime, unit.CasingArt)
                {
                    VelocityX = sideX * 1.5f - dx / safeDistance * 0.2f,
                    VelocityY = sideY * 1.5f - dy / safeDistance * 0.2f,
                    Lift = 2.2f,
                    SpinRate = CasingSpinRate,
                });
            }
        }
    }

    /// <summary>
    /// 载员开火（战斗要塞）：要塞每打一轮，舱内步兵各自朝同一目标开一枪。
    /// 伤害、弹道与弹头全部取乘客自己的武器配置，看起来就是步兵从车里向外射击；
    /// 战功仍记在要塞头上，载员随车移动，不会因为开火被拉出舱外。
    /// </summary>
    private void FirePassengerSalvo(Unit transport, IDamageable target)
    {
        var count = transport.Cargo.Count;
        if (count == 0 || target.IsDead)
            return;

        var dx = target.CenterX - transport.X;
        var dy = target.CenterY - transport.Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        var safeDistance = MathF.Max(0.001f, distance);
        var sideX = -dy / safeDistance;
        var sideY = dx / safeDistance;

        for (var i = 0; i < count; i++)
        {
            var passenger = transport.Cargo[i];
            if (passenger.IsDead || passenger.AttackDamage <= 0f)
                continue;

            var projectile = passenger.Projectile;
            var travelTime = projectile is { Speed: > 0.01f }
                ? Math.Clamp(distance / projectile.Speed, 0.02f, 1.2f)
                : Math.Clamp(distance * 0.025f, 0.08f, 0.3f);

            // 每名乘客沿车身横向均匀错开，子弹从要塞两侧不同位置射出，而不是叠成一条线
            var lateral = (i - (count - 1) * 0.5f) * PassengerMuzzleSpacing;
            var startX = transport.X + sideX * lateral;
            var startY = transport.Y + sideY * lateral;

            _shells.Add(new Shell(startX, startY, passenger.AttackDamage, travelTime,
                target, false, transport, projectile, passenger.Warhead)
#if NEX_BETA
                { FiredWeapon = passenger.WeaponName }
#endif
            );

#if NEX_BETA
            PresentLaunch(_shells[^1],transport,WeaponSounds.ForUnit(passenger,target),passenger:i);
#else
            _effects.Add(new Effect(EffectKind.Muzzle, startX, startY, 0.3f, 0.1f));
#endif
        }
    }

    private static bool AdvanceStandardShell(Shell shell, float dt)
    {
        shell.Elapsed += dt;

        var progress = shell.Progress;
        shell.X = shell.StartX + (shell.TargetX - shell.StartX) * progress;
        shell.Y = shell.StartY + (shell.TargetY - shell.StartY) * progress;

        // 抛物线弹按进度拱起再落下；直射弹始终贴地。
        // 航空炸弹从投放高度往地面加速下落，落地时高度正好归零
        shell.Altitude = shell.Projectile switch
        {
#if NEX_BETA
            _ when shell.MissilePeak>0 => MathF.Sin(progress*MathF.PI)*shell.MissilePeak,
            { Name: "AAHeatSeeker" } when shell.FiredWeapon=="RedEye2" && shell.Target is Unit plane =>
                .84f*(1-progress)+plane.Altitude*progress,
            { Name:"GrandCannonBall" } arc => .93f*(1-progress)+MathF.Sin(progress*MathF.PI)*arc.ArcHeight,
#endif
            { Kind: ProjectileKind.Bomb } => shell.StartAltitude * (1f - progress * progress),
            { Kind: ProjectileKind.Arcing } arcing => MathF.Sin(progress * MathF.PI) * arcing.ArcHeight,
            _ => 0f,
        };

#if NEX_BETA
        if (shell.DeathShot && shell.Projectile?.Kind != ProjectileKind.Bomb)
        {
            float endZ = shell.Target is Unit tracked ? tracked.Altitude : 0;
            shell.Altitude = shell.StartAltitude*(1-progress) + endZ*progress +
                (shell.Projectile is { Kind:ProjectileKind.Arcing } arcShot
                    ? MathF.Sin(progress*MathF.PI)*arcShot.ArcHeight : 0);
        }
#endif
        // 拖尾采样：导弹沿途留点，渲染端据此画烟尾
        if (shell.Projectile is { Trail: true } && progress < 1f)
        {
#if NEX_BETA
            if(shell.Visual is {} flight)
            {
                var history=shell.FlightSamples??=new(25){(0,flight.To)};
                history.Add((progress,flight.To));
                if(history.Count>24)history.RemoveAt(0);
            }
            else
#endif
            {
                shell.Trail.Add((shell.X, shell.Y));
                if (shell.Trail.Count > 24)
                    shell.Trail.RemoveAt(0);
            }
        }
        return progress < 1f;
    }

    private void UpdateShells(float dt)
    {
        // Stable compaction keeps impact and draw order even when a whole volley expires.
        bool indexed = false;
        int write = 0;
        for (var i = 0; i < _shells.Count; i++)
        {
            var shell = _shells[i];
#if NEX_BETA
            if(shell.MissileBody is {IsDead:true} || shell.Target is Unit {IsMissileBody:true,IsDead:true})continue;
#endif

#if NEX_BETA
            if (shell.Elapsed == 0 && shell.Motion == null) shell.BindMotion(this);
#endif
            // 追踪弹：目标还活着就一路修正落点，导弹才不会打在空地上
            if (shell.Projectile is { Homing: true } && shell.Target is { IsDead: false } chased
#if NEX_BETA
                && (shell.Motion == null || chased is not Unit { IsLoaded:true })
#endif
                )
            {
                shell.TargetX = chased.CenterX;
                shell.TargetY = chased.CenterY;
#if NEX_BETA
                if(shell.Visual is {} visual)
                    shell.Visual=visual with {To=Media.TargetPoint(chased,shell.TargetX,shell.TargetY),
                        Air=chased is Unit {IsAirborne:true},Hull=Media.HullHit(chased)};
#endif
            }

            bool flying;
#if NEX_BETA
            if (shell.Motion != null)
            {
                var result = AdvanceFlight(shell,dt);
                if (result == FlightResult.Intercepted) continue;
                flying = result == FlightResult.Flying;
            }
            else
#endif
                flying = AdvanceStandardShell(shell,dt);
            if (flying)
            {
                if (write != i) _shells[write] = shell;
                write++;
                continue;
            }

            var target = shell.Target;
#if NEX_BETA
            if (!shell.DeathShot && shell.FiredWeapon=="RedEye2" && !AirborneTarget(target)) continue;
            if(BridgeVersion!=0 && target is GroundTarget && BridgeRules.Has("DamageFromGroundFire",true))
                DamageBridge((int)shell.TargetX,(int)shell.TargetY,shell.Damage);
            if(CampaignImpact!=null && shell.Damage>0 && shell.Warhead is {CellSpread:>0})
                CampaignImpact((int)shell.TargetX,(int)shell.TargetY,shell.Damage);
            if (shell.FiredWeapon=="GrandCannonWeapon")
            {
                if(BattleRules.Active==null)
                foreach(var structure in _structures)
                {
                    if (structure.IsDead) continue;
                    float dx=structure.CenterX-shell.TargetX,dy=structure.CenterY-shell.TargetY;
                    float d=MathF.Sqrt(dx*dx+dy*dy);
                    if(d<2f) DamageUnit(structure,shell.Damage*(1f-d/2f));
                }
                PresentHeavyBlast(shell);
            }
#endif
            if (target is not null && !target.IsDead)
            {
#if NEX_BETA
                if (!shell.Fragment && !shell.DeathShot) Refract(shell,target);
#endif
                // 弹头按目标护甲档位修正伤害；没配护甲（或不是单位）时倍率为 1
                var multiplier = target is Unit targetUnit
                    ? targetUnit.DamageMultiplierFor(shell.Warhead)
                    : 1f;
#if NEX_BETA
                if (target is Structure && (BattleRules.Active!=null || shell.Shooter?.Ability!=null))
                    multiplier=ArmorModifier(target,shell.Warhead);
                if (target is Unit hit && shell.Damage * multiplier > 0)
                    hit.NoteImpact(shell.StartX, shell.StartY);
#endif
                DamageUnit(target, shell.Damage * multiplier, shell.Originator ?? shell.Shooter,
                    DamageOrigin.FromShell(shell, false));
#if NEX_BETA
                if (target is Unit victim) ApplyMotionImpact(shell, victim, false);
#endif

                // 这一发把目标打死了才算击杀：开火者累计击杀数，够门槛就当场晋升
                if (target.IsDead)
                    AwardKill(shell.Shooter, target);
            }

            var hitsStructure = target is Structure;
#if NEX_BETA
            PresentLanding(shell);
#else
            _effects.Add(new Effect(EffectKind.Impact, shell.TargetX, shell.TargetY,
                hitsStructure ? 1.4f : 0.8f, hitsStructure ? 0.6f : 0.4f,shell.Warhead?.Anim));
#endif

            // 载具被击毁时在它停下的位置炸开一团火球。坦克不会立刻消失：
            // 世界层会把它留在原地当残骸，过一段时间再抹除。
            // 飞机不算在内：被击落时它还在空中滑翔，真正的爆炸要等坠地那一刻（UpdateAircraftCrashImpacts）
            // 时长按原版爆炸动画（S_BANG48 / S_TUMU60）的整段长度留足，否则动画会被中途截断
            if (target is Unit wreckedUnit && wreckedUnit.IsVehicle && wreckedUnit.IsDead
                && !wreckedUnit.IsCrashing && wreckedUnit.ActiveDeath == null)
            {
                string? blast=null;
#if NEX_BETA
                if (wreckedUnit.IsSubmerged) blast=WaterImpact.DepthBlast;
#endif
                _effects.Add(new Effect(EffectKind.Explosion, wreckedUnit.X, wreckedUnit.Y, 1.9f, 2.4f, sound:blast));
            }

            // 建筑被击毁时补一团更大的爆炸，原地留下的焦痕由表现层补给
            if (hitsStructure && target!.IsDead)
                _effects.Add(new Effect(EffectKind.Explosion, target.CenterX, target.CenterY, 2.6f, 2.5f));

            // 弹头带溅射时，落点附近的其它单位也吃一份按距离衰减的伤害
            if (shell.Warhead is { CellSpread: > 0f } warhead)
                ApplySplash(shell, target, warhead, ref indexed);
        }
        if (write < _shells.Count) _shells.RemoveRange(write, _shells.Count - write);
    }

    // Impact positions are fixed during UpdateShells. Collision buckets omit carried
    // units and can contain duplicates, so build a center-only index on demand.
    private int[]? _blastHeads;
    private int[] _blastNext = Array.Empty<int>();
    private readonly List<int> _blastHits = new();

    private static int BlastCell(float p, int limit) =>
        Math.Clamp((int)MathF.Floor(p / CollisionBucketSize), 0, limit - 1);

    private void IndexBlastTargets()
    {
        _blastHeads ??= new int[_unitBuckets.Length];
        Array.Fill(_blastHeads, -1);
        if (_blastNext.Length < BlastTargetCount)
            _blastNext = new int[Math.Max(BlastTargetCount, _blastNext.Length * 2)];
        for (int i = BlastTargetCount - 1; i >= 0; i--)
        {
            var unit = BlastTargetAt(i);
            if (unit.IsDead) continue;
            int bucket = BlastCell(unit.Y, _bucketRows) * _bucketColumns + BlastCell(unit.X, _bucketColumns);
            _blastNext[i] = _blastHeads[bucket];
            _blastHeads[bucket] = i;
        }
    }

    // IndexBlastTargets preserves unit order inside each bucket. The caller owns the
    // snapshot lifetime and applies the precise shape, ownership and eligibility filters.
    private void CollectAreaCandidates(float centerX, float centerY, float radius)
    {
        _blastHits.Clear();
        int x0 = BlastCell(MathF.BitDecrement(centerX - radius), _bucketColumns);
        int y0 = BlastCell(MathF.BitDecrement(centerY - radius), _bucketRows);
        int x1 = BlastCell(MathF.BitIncrement(centerX + radius), _bucketColumns);
        int y1 = BlastCell(MathF.BitIncrement(centerY + radius), _bucketRows);
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        for (int k = _blastHeads![y * _bucketColumns + x]; k >= 0; k = _blastNext[k])
            _blastHits.Add(k);
        // Death explosions and kill credit must follow original unit order.
        if (x0 != x1 || y0 != y1) _blastHits.Sort();
    }

    /// <summary>
    /// 弹头溅射：以落点为圆心，半径内的其它单位按「越远越轻」结算一次伤害。
    /// 只作用于载具与步兵单位，建筑不参与（建筑体积大，按单体结算即可）。
    /// </summary>
    private void ApplySplash(Shell shell, IDamageable? directTarget, WarheadRule warhead, ref bool indexed)
    {
        var radius = warhead.CellSpread;
#if NEX_BETA
        var battle=BattleRules.Active;
        if(battle!=null)SplashSites(shell,directTarget,warhead,battle);
        bool separate=battle?.Defense.Has("SeparateAirSplash",true)==true;
#endif

        bool useGrid = _shells.Count >= 8 && BlastTargetCount >= 128;
        if (useGrid)
        {
            if (!indexed)
            {
                IndexBlastTargets();
                indexed = true;
            }
            CollectAreaCandidates(shell.TargetX, shell.TargetY, radius);
        }

        int count = useGrid ? _blastHits.Count : BlastTargetCount;
        for (int i = 0; i < count; i++)
        {
            var unit = BlastTargetAt(useGrid ? _blastHits[i] : i);
#if NEX_BETA
            if (unit.IsLoaded || (separate ? AirborneTarget(directTarget)!=AirborneTarget(unit) :
                shell.Shooter?.Ability!=null && directTarget is Unit direct && direct.IsAirTarget!=unit.IsAirTarget))continue;
            if (shell.FiredWeapon=="GrandCannonWeapon" && (unit.IsAirborne||unit.IsLoaded||unit.IsSubmerged)) continue;
#endif
            if (unit.IsDead || ReferenceEquals(unit, directTarget) || ReferenceEquals(unit, shell.Shooter))
                continue;

            var dx = unit.X - shell.TargetX;
            var dy = unit.Y - shell.TargetY;
            if (MathF.Abs(dx) > radius || MathF.Abs(dy) > radius) continue;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance > radius)
                continue;

#if NEX_BETA
            float edge=shell.Shooter?.Ability!=null ? Math.Min(1,AbilityRules.WeaponFor(warhead.Name)?.Number("PercentAtMax")??0) : 0;
            var falloff=battle!=null ? BlastFactor(battle,warhead,distance) : 1f-(1-edge)*distance/radius;
#else
            var falloff = 1f - distance / radius;
#endif
            var damage = shell.Damage * falloff * unit.DamageMultiplierFor(warhead);
#if NEX_BETA
            if (damage > 0f) unit.NoteImpact(shell.TargetX, shell.TargetY);
#endif
            var hitOrigin = DamageOrigin.FromShell(shell, true);
            DamageUnit(unit, damage, shell.Originator ?? shell.Shooter, hitOrigin);
#if NEX_BETA
            if (unit.IsWildlife) continue;
            ApplyMotionImpact(shell, unit, true);
#endif

            // 冲击同样来自这一跳伤害：轻车会被震得歪一下，够猛就直接掀翻
            unit.ApplyBlast(damage, shell.TargetX, shell.TargetY, shell.Originator ?? shell.Shooter, hitOrigin);

            if (unit.IsDead)
                AwardKill(shell.Shooter, unit);
        }
    }

    /// <summary>
    /// 已经结算的敌方击毁才计入战功。原版规则下单位与建筑按实际造价结算。
    /// </summary>
    private void AwardKill(Unit? shooter, IDamageable target)
    {
        if (shooter is null || shooter.IsDead || !target.IsDead || shooter.Owner == target.Owner)
            return;
#if NEX_BETA
        if (target is Unit { IsWildlife:true } animal && animal.Ability?.Flag("Insignificant")==true) return;
        if(CreditKill(shooter,target)) return;
#endif
        if(target is Unit)shooter.RegisterKill();
    }

    /// <summary>抛壳的重力（格/秒²）：弹壳弹起后按这个加速度落回地面。</summary>
    private const float CasingGravity = 7f;

    /// <summary>战斗要塞载员开火时，每名步兵沿车身横向的间距（格）。</summary>
    private const float PassengerMuzzleSpacing = 0.18f;

    /// <summary>弹壳在空中翻滚的角速度（弧度/秒）；落地后归零。</summary>
    private const float CasingSpinRate = 14f;

    /// <summary>抛出的弹壳在空中停留多久（秒）：落地后还会在画面里躺一会儿再消失。</summary>
    private const float CasingLifeTime = 1.1f;

    /// <summary>坠机翼片的存活时间（秒）：落在地上后还会留一小段时间再淡出。</summary>
    private const float WingShardLifeTime = 2.6f;

    /// <summary>翼片下坠的重力（格/秒²）：比弹壳轻，落得更飘一点。</summary>
    private const float WingShardGravity = 5.2f;

    /// <summary>弹壳从车体中心往炮管右侧偏出多远（格），避免从车体正中冒出来。</summary>
    private const float CasingSpawnOffset = 0.12f;

    private void UpdateEffects(float dt)
    {
        // Stable compaction keeps impact and draw order even when a whole volley expires.
        int write = 0;
        for (var i = 0; i < _effects.Count; i++)
        {
            var effect = _effects[i];
#if NEX_BETA
            if(effect.Contact!=null && !effect.ContactActive)continue;
            if(effect.Age==0 && (effect.Anchor==null || effect.FirstFrame) && effect.Kind==EffectKind.Explosion)
                TriggerOverlay(OverlayTrigger.Explosion,effect.Anchor!=null?"Explosion":effect.Anim??"Explosion",effect.X,effect.Y);
#endif
#if NEX_BETA
            // A release and effect update can occur in the same tick. Preserve the first SHP frame.
            if(effect.Anchor.HasValue && effect.FirstFrame)effect.FirstFrame=false;
            else
#endif
                effect.Age += dt;

            // 弹壳与坠机翼片：水平按初速滑出去、被空气慢慢拖住，竖直按重力落回地面，落地后停住
            if (effect.Kind is EffectKind.Casing or EffectKind.WingShard)
            {
                var isShard = effect.Kind == EffectKind.WingShard;
                var drag = 1f - MathF.Min(1f, (isShard ? 0.8f : 3.2f) * dt);
                effect.VelocityX *= drag;
                effect.VelocityY *= drag;
                effect.X += effect.VelocityX * dt;
                effect.Y += effect.VelocityY * dt;
                effect.Altitude += effect.Lift * dt;
                effect.Lift -= (isShard ? WingShardGravity : CasingGravity) * dt;
                if (effect.Altitude <= 0f)
                {
                    effect.Altitude = 0f;
                    effect.Lift = 0f;
                    effect.SpinRate = 0f;
                    if (effect.DeathParticle.HasValue) effect.VelocityX=effect.VelocityY=0f;
                }
                else
                {
                    effect.Spin += effect.SpinRate * dt;
                }
            }

            if (effect.Age >= effect.Duration)
                continue;
            if (write != i) _effects[write] = effect;
            write++;
        }
        if (write < _effects.Count) _effects.RemoveRange(write, _effects.Count - write);

#if NEX_BETA
        TrimEffects();
#endif
    }

#if NEX_BETA
    /// <summary>
    /// 同时存在的特效上限。大规模交火时炮口闪光与抛壳会瞬间堆到上千个，
    /// 它们只活 0.1~1 秒、屏幕上也分不清谁是谁，超出上限就先丢最旧的这类装饰特效，
    /// 爆炸、弹坑、超时空这些有辨识度的效果照常保留。
    /// </summary>
    private const int MaxLiveEffects = 256;

    /// <summary>
    /// 特效总量的硬上限。爆炸、命中这类有辨识度的效果先按装饰上限保留，
    /// 但两千辆坦克同时开火时爆炸本身也会堆到几千个，超过这个数就从最旧的开始丢——
    /// 否则每帧要画上万个精灵，画面全被烟糊住，帧率也撑不住。
    /// </summary>
    private const int MaxLiveEffectsHard = 768;

    private void TrimEffects()
    {
        var overflow = _effects.Count - MaxLiveEffects;
        if (overflow > 0)
        {
            // 一趟原地压缩：从最旧的开始丢装饰特效，其余保持原有先后顺序
            var write = 0;
            for (var read = 0; read < _effects.Count; read++)
            {
                var effect = _effects[read];
                if (overflow > 0 && effect.Kind is EffectKind.Muzzle or EffectKind.Casing)
                {
                    overflow--;
                    continue;
                }

                _effects[write++] = effect;
            }

            if (write < _effects.Count)
                _effects.RemoveRange(write, _effects.Count - write);
        }

        // 装饰特效丢完还超量：连爆炸一起从最旧的开始截断
        if (_effects.Count > MaxLiveEffectsHard)
            _effects.RemoveRange(0, _effects.Count - MaxLiveEffectsHard);
    }
#endif

    /// <summary>血量归零的建筑直接移除，占地随之释放，采矿与生产任务会自动失效。</summary>
    private void RemoveDestroyedStructures()
    {
        for (var i = _structures.Count - 1; i >= 0; i--)
        {
            var structure = _structures[i];
            if (!structure.IsDead)
                continue;

            if (SelectedStructure == structure)
                SelectedStructure = null;

            // 战损建筑记进结算统计；出售与打包是有序拆除，不算损失
            var dismantled = _dismantled.Contains(structure.Id);
#if NEX_BETA
            if (!dismantled && structure.Owner == Scenario.PlayerOwner)
            {
                CombatLoss?.Invoke(structure.Type, structure.CenterX, structure.CenterY);
                RecordRuin(structure);
            }
            if(!dismantled)
            {
                ScorchFoundation(structure);
                SiteExplosion(structure);
            }
#endif
            if (!dismantled)
                _structuresLost[structure.Owner] = StructuresLost(structure.Owner) + 1;

#if NEX_BETA
            // 只有被打掉的建筑才播倒塌声，卖楼与基地车打包不该响
            if (!dismantled)
                PushSound(Media.Cue(structure.Type,"DieSound",UnitSounds.BuildingDie), (structure.CenterX, structure.CenterY));
#endif

            _repairs.Remove(structure.Id);
#if NEX_BETA
            _refineries.Remove(structure.Id);
            ObstacleRevision++;
#endif
            _structures.RemoveAt(i);
            UnindexStructure(structure);
#if NEX_BETA
            _gapPresenceDirty = true;
#endif
        }
    }

#if NEX_BETA
    public enum HarvestPhase
#else
    private enum HarvestPhase
#endif
    {
        Approach,
        Mining,
        Hauling,
        Unloading,
    }

    private sealed class HarvestJob
    {
        public int UnitId;
        public HarvestPhase Phase = HarvestPhase.Approach;
        public int CellX = -1;
        public int CellY = -1;
        public float Timer;
        public int Cargo;
#if NEX_BETA
        public readonly CargoComposition OreMix = new();
        public readonly MinerDispatch Dispatch = new();
#endif

        /// <summary>玩家手动指定的精炼厂；-1 表示运去最近的矿场。</summary>
        public int RefineryId = -1;

        /// <summary>是否被玩家指令打断，以及恢复采矿前的倒计时。</summary>
        public bool Interrupted;
        public float ResumeTimer;
    }

    /// <summary>已释放、还在预警中的核弹。</summary>
#if NEX_BETA
    public sealed class PendingNuke
    {
        public int LaunchSite {get;internal set;}
        public FirePoint Port {get;internal set;}
        public string? Launcher {get;internal set;}
        public string? Payload {get;internal set;}
        public int Owner {get;internal set;}
        public float X {get;internal set;}
        public float Y {get;internal set;}
        public float Remaining {get;internal set;}
#else
    private sealed class PendingNuke
    {
        public int Owner;
        public float X;
        public float Y;
        public float Remaining;
#endif
    }

    /// <summary>一个正在无敌的目标与剩余时间。</summary>
    private sealed class InvulnerabilityState
    {
        public IDamageable Target = null!;
        public float Remaining;
#if NEX_BETA
        public float ShieldRemaining;
#endif
    }

    private sealed class ProductionJob
    {
        public int StructureId;

        /// <summary>由航母甲板生产时记录航母单位编号；建筑工厂的任务保持 -1。</summary>
        public int CarrierUnitId = -1;
        public string UnitType = string.Empty;
        public float Remaining;
        public float Total;

        /// <summary>下单时实际扣掉的金额；取消生产按这个数额退款。</summary>
        public int Paid;
#if NEX_BETA
        public ProductionBill? Bill;
#endif
    }

    /// <summary>单位出厂提示：记录归属与产品类型，剩余时长走完即消失。</summary>
    private struct ReadyNotice
    {
        public int Owner;
        public string UnitType;
        public float Remaining;
    }

    /// <summary>
    /// 推进超级武器充能：各类型的建筑完工并通电后按各自的时长充满。
    /// 断电或施工中暂停充能，已积累的进度保留。
    /// </summary>
    private void UpdateSuperWeapons(float dt)
    {
#if NEX_BETA
        if(BattleRules.Active is {SuperWeapons:true})
        {
            UpdateSupportPowers(dt);
            return;
        }
        if (!AllowSuperWeapons) return;
#endif
        foreach (var structure in _structures)
        {
            if (structure.IsDead || structure.IsUnderConstruction
                || !IsSuperWeaponStructure(structure.Type))
                continue;

#if NEX_BETA
            if (structure.Disconnected || _erasing.ContainsKey(structure) || !HasPower(structure.Owner))
#else
            if (!HasPower(structure.Owner))
#endif
                continue;

            structure.AdvanceSuperWeapon(dt / SuperWeaponChargeSecondsFor(structure.Type));
        }
    }

    /// <summary>该类型是否是可以充能 / 释放的超级武器建筑。</summary>
    public static bool IsSuperWeaponStructure(string type) => type is BuildingCatalog.WeatherControl
        or BuildingCatalog.SovietIronCurtain or BuildingCatalog.Chronosphere or BuildingCatalog.SovietMissileSilo;

    /// <summary>超级武器充满所需的秒数；非超级武器返回 0。</summary>
    public static float SuperWeaponChargeSecondsFor(string type) =>
#if NEX_BETA
        SupportFor(type) is {} power ? power.Value("RechargeTime",0,0)*60 :
#endif
        type switch
    {
        BuildingCatalog.WeatherControl => WeatherStormChargeSeconds,
        BuildingCatalog.SovietIronCurtain => IronCurtainChargeSeconds,
        BuildingCatalog.Chronosphere => ChronosphereChargeSeconds,
        BuildingCatalog.SovietMissileSilo => NuclearMissileChargeSeconds,
        _ => 0f,
    };

    /// <summary>超级武器的释放半径（格）：瞄准圈与作用范围共用同一套数值。</summary>
    public static float SuperWeaponRadiusFor(string type) =>
#if NEX_BETA
        SupportFor(type) is {} power ? power.Value("Range",0,0) :
#endif
        type switch
    {
        BuildingCatalog.WeatherControl => WeatherStormRadius,
        BuildingCatalog.SovietIronCurtain => IronCurtainRadius,
        BuildingCatalog.Chronosphere => ChronosphereRadius,
        BuildingCatalog.SovietMissileSilo => NuclearMissileRadius,
        _ => 0f,
    };

    /// <summary>按建筑类型释放对应的超级武器；充能未满或落点越界时返回 false。</summary>
    public bool FireSuperWeapon(Structure source, float x, float y)
    {
#if NEX_BETA
        if (!AllowSuperWeapons && IsSuperWeaponStructure(source.Type)) return false;
        if(BattleRules.Active is {SuperWeapons:true} rules)
            return GrantsSupport(source) && source.IsSuperWeaponReady && SupportPowered(source) &&
                IsInside(x,y) && LaunchSupport(source,x,y,rules);
        if (Avionics != null && source.Owner == Scenario.PlayerOwner && (source.Disconnected || !HasPower(source.Owner))) return false;
#endif
        if (source.IsDead || source.IsUnderConstruction
            || !source.IsSuperWeaponReady || !IsInside(x, y))
            return false;

        var fired=source.Type switch
        {
            BuildingCatalog.WeatherControl => FireWeatherStorm(source, x, y),
            BuildingCatalog.SovietIronCurtain => FireIronCurtain(source, x, y),
            BuildingCatalog.Chronosphere => FireChronosphere(source, x, y),
            BuildingCatalog.SovietMissileSilo => FireNuclearMissile(source, x, y),
            _ => false,
        };
#if NEX_BETA
        if(fired)TriggerOverlay(OverlayTrigger.Skill,source.Type,x,y);
#endif
        return fired;
    }

    /// <summary>
    /// 铁幕：目标点周围的友军单位与建筑一起进入无敌，持续一段时间后自动解除。
    /// 圈内没有友军目标时不消耗充能。
    /// </summary>
    private bool FireIronCurtain(Structure source, float x, float y)
    {
        var radiusSquared = IronCurtainRadius * IronCurtainRadius;
        var affected = 0;

        foreach (var unit in _units)
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner != source.Owner)
                continue;

            var dx = unit.X - x;
            var dy = unit.Y - y;
            if (dx * dx + dy * dy > radiusSquared)
                continue;

            ApplyInvulnerability(unit, IronCurtainDurationSeconds);
            affected++;
        }

        foreach (var structure in _structures)
        {
            if (structure.IsDead || structure.Owner != source.Owner)
                continue;

            var nearestX = Math.Clamp(x, structure.X, structure.X + structure.Width);
            var nearestY = Math.Clamp(y, structure.Y, structure.Y + structure.Height);
            var dx = nearestX - x;
            var dy = nearestY - y;
            if (dx * dx + dy * dy > radiusSquared)
                continue;

            ApplyInvulnerability(structure, IronCurtainDurationSeconds);
            affected++;
        }

        if (affected == 0)
            return false;

        source.ResetSuperWeapon();
#if NEX_BETA
        CurtainPulse(source, x, y, IronCurtainRadius);
#else
        _effects.Add(new Effect(EffectKind.ChronoIn, x, y, IronCurtainRadius, 1f));
#endif
        return true;
    }

    /// <summary>
    /// 超时空传送：优先传送玩家选中的同归属地面单位，没选人时把传送仪周围的友军带走。
    /// 落点按黄金角散开，避免所有人叠在同一格。
    /// </summary>
    private void CollectChronoUnits(Structure source, List<Unit> targets)
    {
        targets.Clear();

        foreach (var unit in _selection)
        {
            if (unit.IsDead || unit.IsLoaded || unit.IsAircraft || unit.Owner != source.Owner)
                continue;

            targets.Add(unit);
        }

#if NEX_BETA
        if (targets.Count == 0 && !(source.Owner == Scenario.PlayerOwner && Avionics?.RequireGroundSelection == true))
#else
        if (targets.Count == 0)
#endif
        {
            float radius=SuperWeaponRadiusFor(source.Type);
            var radiusSquared = radius*radius;
            foreach (var unit in _units)
            {
                if (unit.IsDead || unit.IsLoaded || unit.IsAircraft || unit.Owner != source.Owner)
                    continue;

                var dx = unit.X - source.CenterX;
                var dy = unit.Y - source.CenterY;
                if (dx * dx + dy * dy > radiusSquared)
                    continue;

                targets.Add(unit);
            }
        }
    }

    private (float X,float Y) ChronoPoint(int i,float x,float y)
    {
        var angle = i * 2.399963f;
        var distance = i == 0 ? 0f : 0.9f * MathF.Sqrt(i);
        return (Math.Clamp(x + MathF.Cos(angle) * distance, 0.5f, Width - 0.5f),
                Math.Clamp(y + MathF.Sin(angle) * distance * 0.7f, 0.5f, Height - 0.5f));
    }

    private bool FireChronosphere(Structure source, float x, float y)
    {
        var targets = new List<Unit>();
        CollectChronoUnits(source, targets);
        if (targets.Count == 0)
            return false;
#if NEX_BETA
        if (source.Owner == Scenario.PlayerOwner && !LandingClear(targets, x, y)) return false;
#endif

        source.ResetSuperWeapon();
#if NEX_BETA
        PowerDischarged(source);
#endif

        for (var i = 0; i < targets.Count; i++)
        {
            var unit = targets[i];
#if NEX_BETA
            if(BattleRules.Active is {SuperWeapons:true} rules && ChronoKills(source,unit,rules))continue;
#endif
            var (targetX, targetY) = ChronoPoint(i,x,y);

#if NEX_BETA
            TransferUnit(source, unit, targetX, targetY);
#else
            _effects.Add(new Effect(EffectKind.ChronoOut, unit.X, unit.Y, 1f, ChronoEffectSeconds));
            unit.TeleportTo(targetX, targetY);
            _effects.Add(new Effect(EffectKind.ChronoIn, unit.X, unit.Y, 1f, ChronoEffectSeconds));
#endif
        }

        return true;
    }

    /// <summary>核弹：先记录预警，过几秒才落地结算伤害并生成大爆炸。</summary>
    private bool FireNuclearMissile(Structure source, float x, float y)
    {
        source.ResetSuperWeapon();
        _pendingNukes.Add(new PendingNuke
        {
            Owner = source.Owner,
            X = x,
            Y = y,
#if NEX_BETA
            Remaining = NukeTravelTime,
            Payload = BattleRules.Active?.Support["NuclearPayload"],
#else
            Remaining = NuclearMissileWarningSeconds,
#endif
        });
#if NEX_BETA
        PresentSilo(_pendingNukes[^1],source);
        PowerDischarged(source);
#endif

        return true;
    }

    /// <summary>推进核弹预警；时间到点后原地引爆。</summary>
    private void UpdatePendingNukes(float dt)
    {
        for (var i = _pendingNukes.Count - 1; i >= 0; i--)
        {
            var nuke = _pendingNukes[i];
            nuke.Remaining -= dt;
            if (nuke.Remaining > 0f)
                continue;

            _pendingNukes.RemoveAt(i);
            DetonateNuke(nuke);
        }
    }

    /// <summary>核弹落地：范围内敌方单位与建筑一起吃满伤害，并抛出两层爆炸特效。</summary>
    private void DetonateNuke(PendingNuke nuke)
    {
#if NEX_BETA
        if(BattleRules.Active is {SuperWeapons:true} rules &&
           NuclearPayload(nuke.Owner,nuke.X,nuke.Y,nuke.Payload,1,null,rules))return;
        NuclearFlash(nuke.Owner,nuke.X,nuke.Y,NuclearMissileRadius);
        bool replacesNuke=PresentExplosion(new(nuke.X,nuke.Y),NuclearMissileRadius*2f,NuclearMissileDamage,
            nuke.Payload,WarheadRules.Get(WeaponRules.Get(nuke.Payload)?.Warhead),powerLayer:true);
        // Both original impulses still drive overlays, audio and wildlife. Only the first draws.
        if(!replacesNuke)
            _effects.Add(new Effect(EffectKind.Explosion,nuke.X,nuke.Y,NuclearMissileRadius*2f,2.2f){PowerLayer=true});
        _effects.Add(new Effect(EffectKind.Explosion,nuke.X,nuke.Y,NuclearMissileRadius,1.4f)
            {PowerLayer=true,NoSprite=replacesNuke,Anchor=replacesNuke?new FirePoint(nuke.X,nuke.Y):null});
#else
        _effects.Add(new Effect(EffectKind.Explosion, nuke.X, nuke.Y, NuclearMissileRadius * 2f, 2.2f));
        _effects.Add(new Effect(EffectKind.Explosion, nuke.X, nuke.Y, NuclearMissileRadius, 1.4f));
#endif

        var radiusSquared = NuclearMissileRadius * NuclearMissileRadius;

        foreach (var unit in AllUnits)
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner == nuke.Owner)
                continue;

            var dx = unit.X - nuke.X;
            var dy = unit.Y - nuke.Y;
            if (dx * dx + dy * dy > radiusSquared)
                continue;

            DamageUnit(unit, NuclearMissileDamage,null,new DamageOrigin(DeathCause.Nuclear,(nuke.X,nuke.Y)));
        }

        foreach (var structure in _structures)
        {
            if (structure.IsDead || structure.Owner == nuke.Owner)
                continue;

            var nearestX = Math.Clamp(nuke.X, structure.X, structure.X + structure.Width);
            var nearestY = Math.Clamp(nuke.Y, structure.Y, structure.Y + structure.Height);
            var dx = nearestX - nuke.X;
            var dy = nearestY - nuke.Y;
            if (dx * dx + dy * dy > radiusSquared)
                continue;

            structure.TakeDamage(NuclearMissileDamage);
        }
    }

    /// <summary>给目标挂上无敌；已经无敌时把持续时间刷新到更长的那个。</summary>
    private void ApplyInvulnerability(IDamageable target, float seconds, bool curtain = true)
    {
#if NEX_BETA
        if (curtain)
            PowerPresented?.Invoke(new(PowerBeat.Protected, MatchSeconds, target.CenterX, target.CenterY,
                target.Owner, target, Seconds: seconds));
#endif
        foreach (var state in _invulnerabilities)
        {
            if (!ReferenceEquals(state.Target, target))
                continue;

            state.Remaining = MathF.Max(state.Remaining, seconds);
#if NEX_BETA
            if (!curtain) state.ShieldRemaining = MathF.Max(state.ShieldRemaining, seconds);
#endif
            return;
        }

        SetInvulnerable(target, true);
        _invulnerabilities.Add(new InvulnerabilityState { Target = target, Remaining = seconds
#if NEX_BETA
            , ShieldRemaining = curtain ? 0 : seconds
#endif
        });
    }

    /// <summary>推进无敌计时，到期后解除并清掉条目。</summary>
    private void UpdateInvulnerabilities(float dt)
    {
        for (var i = _invulnerabilities.Count - 1; i >= 0; i--)
        {
            var state = _invulnerabilities[i];
            state.Remaining -= dt;
#if NEX_BETA
            if (state.ShieldRemaining > 0) state.ShieldRemaining -= dt;
#endif
            if (state.Remaining > 0f && !state.Target.IsDead)
                continue;

            SetInvulnerable(state.Target, false);
            _invulnerabilities.RemoveAt(i);
        }
    }

    /// <summary>无敌标记落在单位与建筑两套实现上，统一在这里改。</summary>
    private static void SetInvulnerable(IDamageable target, bool value)
    {
        switch (target)
        {
            case Unit unit:
                unit.IsInvulnerable = value;
                break;
            case Structure structure:
                structure.IsInvulnerable = value;
                break;
        }
    }

    /// <summary>
    /// 防御建筑自动索敌：冷却走完后向范围内最近的敌方单位开火。
    /// 防空炮可以打空中目标，其余防御只打地面。
    /// </summary>
    private void UpdateStructureDefenses(float dt)
    {
        foreach (var structure in _structures)
        {
#if NEX_BETA
            if (CampaignActive && structure.Owner == NeutralOwner) continue;
            if (structure.Disconnected || _erasing.ContainsKey(structure))continue;
            if(BattleRules.Active is {WeaponDefenses:true} rules && rules.Site(structure.Type) is {} site)
            {
                if(!structure.IsDead && !structure.IsUnderConstruction && site.Primary!=null)
                {
                    structure.DefenseCooldown=Math.Max(0,structure.DefenseCooldown-dt);
                    EngageSite(structure,site,rules);
                }
                continue;
            }
            if(InBlackout(structure.Owner)) continue;
#endif
            if (structure.IsDead || structure.IsUnderConstruction)
                continue;

#if NEX_BETA
            if (structure.Type is BuildingCatalog.PrismTower or BuildingCatalog.Patriot or BuildingCatalog.GrandCannon)
            {
                EngageAlliedDefense(structure);
                continue;
            }
#endif
            if (!TryGetDefenseStats(structure.Type, out var range, out var damage,
                    out var cooldown, out var hitsAir))
                continue;

            if (structure.DefenseCooldown > 0f)
                structure.DefenseCooldown = MathF.Max(0f, structure.DefenseCooldown - dt);

            var rangeSquared = range * range;
            Unit? target = null;
            var nearest = float.MaxValue;

            foreach (var unit in _units)
            {
                if (unit.IsDead || unit.IsLoaded || unit.Owner == structure.Owner)
                    continue;

#if NEX_BETA
                if (Concealed(unit,structure.Owner) || unit.IsSubmerged || unit.IsAirTarget && !hitsAir)
#else
                if (unit.IsAircraft && !hitsAir)
#endif
                    continue;

                var dx = unit.X - structure.CenterX;
                var dy = unit.Y - structure.CenterY;
                var distance = dx * dx + dy * dy;
                if (distance > rangeSquared || distance >= nearest)
                    continue;

                nearest = distance;
                target = unit;
            }

            if (target is null || structure.DefenseCooldown > 0f)
                continue;

            structure.DefenseCooldown = cooldown;

#if NEX_BETA
            PresentDefense(structure,target,damage,WeaponSounds.ForStructure(structure.Type));
#else
            var muzzleX = structure.CenterX + (target.X - structure.CenterX) * 0.4f;
            var muzzleY = structure.CenterY + (target.Y - structure.CenterY) * 0.4f;

            _effects.Add(new Effect(EffectKind.Muzzle, muzzleX, muzzleY, 1f, 0.12f));
            _effects.Add(new Effect(EffectKind.Impact, target.X, target.Y, 1f, 0.25f));
#endif
            DamageUnit(target, damage, structure,new DamageOrigin(DeathCause.Defense));
        }
    }

    /// <summary>各防御建筑的射程、单发伤害、射击间隔与能否打空；非防御建筑返回 false。</summary>
    private static bool TryGetDefenseStats(string type,
        out float range, out float damage, out float cooldown, out bool hitsAir)
    {
        switch (type)
        {
            case BuildingCatalog.Pillbox:
                range = 5f; damage = 25f; cooldown = 0.5f; hitsAir = false; return true;
            case BuildingCatalog.GunTurret:
                range = 6f; damage = 40f; cooldown = 1f; hitsAir = false; return true;
            case BuildingCatalog.SovietSentryGun:
                range = 5f; damage = 20f; cooldown = 0.4f; hitsAir = false; return true;
            case BuildingCatalog.SovietFlakCannon:
                range = 7f; damage = 30f; cooldown = 0.7f; hitsAir = true; return true;
            case BuildingCatalog.SovietTeslaCoil:
                range = 6f; damage = 100f; cooldown = 2f; hitsAir = false; return true;
            default:
                range = 0f; damage = 0f; cooldown = 0f; hitsAir = false; return false;
        }
    }

    /// <summary>
    /// 天气控制机释放一次天气风暴：先压暗天空、生成乌云，随后在目标区域内
    /// 持续落雷一段时间。每道闪电只伤敌方单位与建筑。释放后充能清零，重新计时。
    /// </summary>
    public bool FireWeatherStorm(Structure source, float x, float y)
    {
#if NEX_BETA
        if (!AllowSuperWeapons) return false;
        if(BattleRules.Active is {SuperWeapons:true} && (!SupportPowered(source) || _weatherStorms.Count>0))return false;
#endif
        if (source.IsDead || source.IsUnderConstruction
            || source.Type != BuildingCatalog.WeatherControl)
            return false;

        if (!source.IsSuperWeaponReady || !IsInside(x, y))
            return false;

        source.ResetSuperWeapon();

#if NEX_BETA
        PowerDischarged(source);
#endif
        _weatherStorms.Add(new WeatherStormState
        {
            Owner = source.Owner,
            X = x,
            Y = y,
#if NEX_BETA
            Duration = StormLength,
            NextStrike = StormWarning,
            ScatterAt = StormWarning,
            Scatter = new Random(unchecked(source.Id*65537+(int)(x*37+y*181+MatchSeconds*UnitRules.LogicFramesPerSecond))),
#else
            Duration = WeatherStormDurationSeconds,
            NextStrike = WeatherStormWarningSeconds,
#endif
        });

        return true;
    }

    /// <summary>
    /// 推进天气风暴：前奏阶段只压暗天空，之后按固定间隔在覆盖范围内落雷，
    /// 时间走完后移除风暴，画面自行淡出。
    /// </summary>
    private void UpdateWeatherStorms(float dt)
    {
        for (var i = _weatherStorms.Count - 1; i >= 0; i--)
        {
            var storm = _weatherStorms[i];
            storm.Elapsed += dt;
#if NEX_BETA
            if(BattleRules.Active is {SuperWeapons:true} rules)
            {
                StepStockStorm(storm,rules);
                if(storm.Elapsed>=storm.Duration)_weatherStorms.RemoveAt(i);
                continue;
            }
#endif
            while (storm.NextStrike <= storm.Duration && storm.Elapsed >= storm.NextStrike)
            {
                StrikeWeatherStorm(storm);
                storm.NextStrike += WeatherStormStrikeInterval;
            }

            if (storm.Elapsed >= storm.Duration)
                _weatherStorms.RemoveAt(i);
        }
    }

    /// <summary>落下一道闪电：落点按黄金角散布，保证一片区域都被覆盖且每次释放可复现。</summary>
    private void StrikeWeatherStorm(WeatherStormState storm)
    {
        var index = storm.StrikeIndex++;
        var angle = index * 2.399963f;
        var distance = index == 0
            ? 0f
            : WeatherStormRadius * (0.35f + 0.6f * (index * 37 % 17) / 17f);

        var strikeX = storm.X + MathF.Cos(angle) * distance;
        var strikeY = storm.Y + MathF.Sin(angle) * distance * 0.7f;
        if (!IsInside(strikeX, strikeY))
            return;

        _effects.Add(new Effect(EffectKind.Lightning, strikeX, strikeY, 1f, 0.4f));
#if NEX_BETA
        if(!PresentLightning(strikeX,strikeY,0.8f))
#endif
            _effects.Add(new Effect(EffectKind.Explosion, strikeX, strikeY, 0.8f, 0.55f));
        DamageWeatherStrike(storm.Owner, strikeX, strikeY, 1.7f, WeatherStormStrikeDamage);

        // 同一时间再补一道纯视觉闪电，让整片云层下面都有电光，而不是只亮一个点
        var extraAngle = angle + 1.9f;
        var extraDistance = WeatherStormRadius * (0.45f + 0.5f * (index * 53 % 19) / 19f);
        var extraX = storm.X + MathF.Cos(extraAngle) * extraDistance;
        var extraY = storm.Y + MathF.Sin(extraAngle) * extraDistance * 0.7f;
        if (IsInside(extraX, extraY))
        {
            _effects.Add(new Effect(EffectKind.Lightning, extraX, extraY, 0.85f, 0.4f));
#if NEX_BETA
            if(!PresentLightning(extraX,extraY,0.5f))
#endif
                _effects.Add(new Effect(EffectKind.Explosion, extraX, extraY, 0.5f, 0.45f));
        }

        WeatherStrikeVersion++;
    }

    /// <summary>一道闪电的伤害结算：只打敌方，建筑按最近点判定，避免大占地边缘漏伤。</summary>
    private void DamageWeatherStrike(int owner, float x, float y, float radius, float damage)
    {
        var radiusSquared = radius * radius;

        foreach (var unit in AllUnits)
        {
            // 原版闪电风暴打不到空中单位
            if (unit.IsDead || unit.IsLoaded || unit.IsAircraft || unit.Owner == owner)
                continue;

            var dx = unit.X - x;
            var dy = unit.Y - y;
            if (dx * dx + dy * dy > radiusSquared)
                continue;

            DamageUnit(unit, damage,null,new DamageOrigin(DeathCause.Lightning,(x,y)));
        }

        foreach (var structure in _structures)
        {
            if (structure.IsDead || structure.Owner == owner)
                continue;

            var nearestX = Math.Clamp(x, structure.X, structure.X + structure.Width);
            var nearestY = Math.Clamp(y, structure.Y, structure.Y + structure.Height);
            var dx = nearestX - x;
            var dy = nearestY - y;
            if (dx * dx + dy * dy > radiusSquared)
                continue;

            structure.TakeDamage(damage * 1.5f);
        }
    }

    /// <summary>
    /// 推进各生产者的任务：工厂在门口出单位，航母在自己的甲板上出舰载机。
    /// 电力短缺时速度降到 35%。
    /// </summary>
    private void UpdateProduction(float dt)
    {
        TickReadyNotices(dt);

        for (var i = 0; i < _production.Count; i++)
        {
            var job = _production[i];
            var structure = job.CarrierUnitId >= 0 ? null : FindStructure(job.StructureId);
            var carrier = job.CarrierUnitId >= 0 ? FindCarrier(job.CarrierUnitId) : null;
            if (structure is null && carrier is null)
            {
                _production.RemoveAt(i--);
                continue;
            }

            // 同一个生产者一次只造一个，后面的任务排队
            var busy = false;
            for (var j = 0; j < i; j++)
            {
                if (SameProducer(_production[j], job))
                {
                    busy = true;
                    break;
                }
            }

            if (busy)
                continue;

#if NEX_BETA
            if (structure?.FactoryHeld == true || structure?.Disconnected == true) continue;
            if (structure!=null && _erasing.ContainsKey(structure) || carrier is {Suspended:true}) continue;
#endif
            var owner = carrier?.Owner ?? structure!.Owner;
#if NEX_BETA
            var speed = ProductionSpeed(owner,job);
#else
            var speed = SpeedFactorFor(owner);
#endif
#if NEX_BETA
            if (job.Bill is { } bill)
            {
                bill.Advance(this, owner, dt * speed);
                job.Paid = bill.Paid;
                job.Remaining = job.Total * (1f - bill.Progress);
                if (bill.Held) continue;
            }
            else
#endif
                job.Remaining -= dt * speed;
            if (job.Remaining > 0f)
                continue;

            // 船只只能从水面出厂；飞机停在机场或航母的固定机位；其余单位从普通空地出厂
#if NEX_BETA
            if(structure!=null)structure=ExitFactory(structure,job.UnitType);
#endif
            var naval = UnitRules.Get(job.UnitType)?.Naval == true;
            var aircraft = ProductCatalog.NeedsBerth(job.UnitType);

            float spawnX;
            float spawnY;
            var padIndex = -1;
            var berthAirfieldId = -1;
            var berthCarrierId = -1;
            if (aircraft)
            {
                // 全阵营飞机总量上限 = 每个机场 4 架 + 每艘航母 3 架，入侵者与黑鹰共用一个计数池；
                // 到上限后任务保持就绪，等新建机场/航母或者有飞机损失腾出名额再出厂
                if (CountOwnerAircraft(owner) >= AircraftCapacity(owner))
                    continue;

                // 航母自造舰载机：先停回自己的甲板；机场的舰载型订单优先找航母甲板
                var berth = carrier is not null
                    ? FindAircraftBerth(owner, -1, carrier.Id, preferCarrier: true)
                    : FindAircraftBerth(structure!,
                        preferCarrier: ProductCatalog.IsCarrierDeckVariant(job.UnitType));
                if (berth is null)
                    continue;

                spawnX = berth.Value.X;
                spawnY = berth.Value.Y;
                padIndex = berth.Value.Index;
                berthAirfieldId = berth.Value.AirfieldId;
                berthCarrierId = berth.Value.CarrierId;
            }
            else
            {
                var cell = FindDoorCell(structure!, naval);
                if (cell is null)
                    continue;

                spawnX = cell.Value.X + 0.5f;
                spawnY = cell.Value.Y + 0.5f;
            }

            _production.RemoveAt(i--);

            var unit = Spawn(job.UnitType, owner, spawnX, spawnY,
                DefaultSpeed(job.UnitType));
#if NEX_BETA
            TrainRecruit(unit);
            var dispatch=ReleaseProduct(unit,job);
#endif

            // 出厂了就让建造按钮上的图标闪一下，一眼能看出「单位已就绪」
            MarkReady(owner, job.UnitType);

            // 车厂出厂瞬间记下时刻：渲染层据此播放一次开门动画
            if (structure is not null)
                _doorAnimStart[structure.Id] = MatchSeconds;

            // 矿车出厂后直接进入采矿循环，Spawn 里已经下好指令
#if NEX_BETA
            if(dispatch is {} point && !aircraft)
            {
                if(unit.IsAircraft)unit.TakeOff();
                OrderMove(unit,point.X,point.Y);
                continue;
            }
#endif
            if (unit.Type == "harv")
                continue;

#if NEX_BETA
            if (unit.IsAircraft && !aircraft)
            {
                unit.TakeOff();
                if (structure!.HasRally) OrderMove(unit,structure.RallyX,structure.RallyY);
                continue;
            }
#endif
            // 机场和甲板生产的飞机停在分配的机位上。
            if (unit.IsAircraft)
            {
                if (berthCarrierId >= 0)
                    unit.SetHomeCarrier(berthCarrierId);
                else
                    unit.SetHomeAirfield(berthAirfieldId >= 0 ? berthAirfieldId : structure?.Id ?? -1);

                unit.SetParkedPad(padIndex);
#if NEX_BETA
                if(dispatch is {} sortie){unit.TakeOff();OrderMove(unit,sortie.X,sortie.Y);}
#endif
                continue;
            }

            // 设了集结点就走过去；没设也先走出门外两格，
            // 让新单位从兵营门口走出来，而不是原地闪现堵在门前
            if (structure!.HasRally)
            {
                OrderMove(unit, structure.RallyX, structure.RallyY);
            }
            else if (FindExitCell(((int)spawnX, (int)spawnY), naval, !unit.IsVehicle) is { } exit)
            {
                OrderMove(unit, exit.X + 0.5f, exit.Y + 0.5f);
            }
        }
    }

    private static bool SameProducer(ProductionJob a, ProductionJob b)
        => a.StructureId == b.StructureId && a.CarrierUnitId == b.CarrierUnitId;

    /// <summary>返航的飞机离机场多近时开始降落进近（格）。</summary>
    private const float AircraftLandingApproachRange = 8f;

    /// <summary>
    /// 飞机装填弹药需要多久（秒）的默认值。具体时长按飞机当前武器段里的 RearmTime= 读取，
    /// 没写时才用这个默认值，这样不同武器可以各自配置补给节奏。
    /// </summary>
    private const float DefaultAircraftRearmSeconds = 10f;

    /// <summary>停稳后先等 1 秒再开始补弹：刚停进机位/甲板就立刻补满显得太跳。</summary>
    private const float AircraftRearmSettleSeconds = 1f;

    /// <summary>机场地勤装填速度比航母甲板高 25%，所以耗时缩短为 1 / 1.25。</summary>
    private const float AirfieldRearmSpeedBonus = 1.25f;

    /// <summary>某一类弹仓对应武器的补给时长（秒），武器段没写 RearmTime= 时取默认 10 秒。</summary>
    private static float BaseRearmSecondsFor(Unit unit, AircraftWeaponKind kind)
    {
        var rule = UnitRules.Get(unit.Type);
        var weapon = kind == AircraftWeaponKind.Air ? rule?.SecondaryWeapon : rule?.PrimaryWeapon;
        return WeaponRules.Get(weapon)?.RearmSeconds ?? DefaultAircraftRearmSeconds;
    }

    /// <summary>单类弹仓在当前母港上的装填时长：在武器基线上折算，机场比航母快 25%。</summary>
    private float RearmSecondsFor(Unit unit, AircraftWeaponKind kind)
    {
#if NEX_BETA
        if(BattleRules.Active is {} stock && stock.Service.Has("AircraftSupply",true) &&
            kind==AircraftWeaponKind.Ground && (unit.IsSpawned || stock.Actor(unit.ProfileType).Has("AirportBound")))
            return GroundSupplySeconds(unit,stock);
#endif
        var seconds = BaseRearmSecondsFor(unit, kind);
        return unit.HomeCarrierId is not null ? seconds : seconds / AirfieldRearmSpeedBonus;
    }

    /// <summary>装填计时初始化：只给打空的弹仓上计时，两类都空就同时开始补。</summary>
    private RearmTimers StartRearmTimers(Unit unit)
    {
        return new RearmTimers
        {
            Settle =
#if NEX_BETA
                BattleRules.Active is {} rules && rules.Service.Has("AircraftSupply",true) &&
                (unit.IsSpawned || unit.HomeCarrierId==null && rules.Actor(unit.ProfileType).Has("AirportBound"))
                    ? rules.Service.Value("AirfieldSettleSeconds",0,0,30) :
#endif
                    AircraftRearmSettleSeconds,
            Ground = unit.NeedsRearmFor(AircraftWeaponKind.Ground)
                ? RearmSecondsFor(unit, AircraftWeaponKind.Ground)
                : 0f,
            Air = unit.NeedsRearmFor(AircraftWeaponKind.Air)
                ? RearmSecondsFor(unit, AircraftWeaponKind.Air)
                : 0f,
        };
    }

    /// <summary>
    /// 飞机是否刚停稳、还在等待装填开始（这 1 秒内不画读条）。
    /// </summary>
    public bool IsRearmSettling(Unit unit)
        => _rearmTimers.TryGetValue(unit.Id, out var rearm) && rearm.Settle > 0f;

    /// <summary>
    /// 某一类弹仓的装填进度（0~1）：1 表示不需要补或已经补满。
    /// 选兵界面用它给飞机画装填读条，对地与对空分开显示。
    /// </summary>
    public float RearmProgressOf(Unit unit, AircraftWeaponKind kind)
    {
        if (!_rearmTimers.TryGetValue(unit.Id, out var rearm))
            return 1f;

        var left = kind == AircraftWeaponKind.Air ? rearm.Air : rearm.Ground;
        if (left <= 0f)
            return 1f;

        return 1f - Math.Clamp(left / RearmSecondsFor(unit, kind), 0f, 1f);
    }

    /// <summary>飞机在目标格上空盘旋多久后自动返航（秒）。</summary>
    private const float AircraftLoiterSeconds = 8f;

    /// <summary>
    /// 只打空一类弹药时的盘旋时间（秒）：比常规待机更长，
    /// 先把剩下那类弹药的作战机会留给玩家，等够时间再回港补给。
    /// </summary>
    private const float AircraftPartialRearmLoiterSeconds = 12f;

    /// <summary>
    /// 飞机返航补给：弹尽后飞回母机场，在机场上空降落并装填；
    /// 飞到目标格后若没有新指令，会绕该格盘旋一段时间再自动返航降落。
    /// 装填完成后飞机留在机场上，等玩家再次下令才起飞。
    /// 飞机不参与地面交通，因此这段逻辑独立于寻路与战斗 AI。
    /// </summary>
    private void UpdateAircraft(float dt)
    {
        _returnCarriers.Clear();
        _returnCarriersReady = false;
        AssignOrbitSlots();
        _airPositionsReady = false;

#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Aircraft))
#else
        foreach (var unit in _units)
#endif
        {
            if (!unit.IsAircraft || unit.IsDead || unit.IsLoaded)
                continue;

#if NEX_BETA
            // 风柱独占导航，保留返航、机位和目标，脱离时继续由本控制器接管。
            if(unit.LiftedByVortex || unit.SupportFlight || BattleRules.Active is {Docks:true} && !ProductCatalog.NeedsBerth(unit.Type))continue;
            ServiceParkedPlane(unit);
#endif
            var hadCarrierHome = unit.HomeCarrierId is not null;
            var carrier = FindCarrier(unit.HomeCarrierId);

            // 母舰被击沉：解除舰载归属，飞机回到普通飞机状态，否则会永远停着又点不到
            if (unit.HomeCarrierId is not null && carrier is null)
            {
                // 母舰自带的子机（鱼鹰）没有别处可去，跟着母舰一起坠毁
                if (unit.IsSpawned)
                    unit.TakeDamage(unit.MaxHp,null,new DamageOrigin(DeathCause.TransportLoss));

                unit.ClearHomeCarrier();
            }

            // 原本停在甲板上的飞机失去了母舰：重新起飞到空中，之后按就近原则另找停靠位置，
            // 不能留在海面上贴着地面停着
            if (!unit.IsDead && hadCarrierHome && carrier is null
                && unit.ParkedPadIndex >= 0 && unit.Altitude <= 0.01f)
                unit.TakeOff();

            // 停在航母甲板上：位置和机头都跟着母舰走，航母开动时甲板上的飞机一起被带走
            if (carrier is not null && !unit.IsLanding && unit.Altitude <= 0.01f && unit.ParkedPadIndex >= 0)
            {
                var slot =
#if NEX_BETA
                    unit.IsStrikeCraft ? StrikePad(carrier,unit.StrikeSlot,true) :
#endif
                    CarrierPadPosition(carrier,unit.ParkedPadIndex);
                if (_airPositionsReady && AirCell(unit.X, unit.Y) != AirCell(slot.X, slot.Y))
                    _airPositionsReady = false;
                unit.SetPosition(slot.X, slot.Y);
                unit.SetBodyAngle(carrier.BodyAngle);
                unit.SetDeckHeight(slot.Height);
            }

            // 手动降落在野地的直升机就停在那里：不自动拉起巡航，也不自动返航
            if (unit.IsHelicopter && unit.IsManualLanded)
                continue;

            // 没在进近、也不在机位上的飞机始终按巡航高度飞：进近被打断后高度目标可能残留成 0
            unit.MaintainCruiseAltitude();

            // 已经在空中的飞机把残留的机位索引让出来，别让它挡住别的飞机停靠
            unit.ReleaseStalePad();

            // 正在母港上装填：对地 / 对空各走各的计时，谁先补满谁先恢复；
            // 两类都补完才算装填结束，飞机停在机位上等下一步指令。
            // 装填只能在机场机位或航母甲板上进行：飞机一起飞就中断，空中不会自己补弹
            if (_rearmTimers.TryGetValue(unit.Id, out var rearm))
            {
                if (unit.IsLanding || unit.ParkedPadIndex < 0 || unit.Altitude > 0.01f)
                {
                    _rearmTimers.Remove(unit.Id);
                }
                else
                {
                    // 刚停稳的前 1 秒只是等待：读条还没开始，计时也不动
                    if (rearm.Settle > 0f)
                    {
                        rearm.Settle -= dt;
                        if (rearm.Settle > 0f)
                        {
                            _rearmTimers[unit.Id] = rearm;
                            continue;
                        }
                    }

                    var active = false;

                    if (rearm.Ground > 0f)
                    {
                        rearm.Ground -= dt;
                        if (rearm.Ground <= 0f)
                            unit.Rearm(AircraftWeaponKind.Ground);
                        else
                            active = true;
                    }

                    if (rearm.Air > 0f)
                    {
                        rearm.Air -= dt;
                        if (rearm.Air <= 0f)
                            unit.Rearm(AircraftWeaponKind.Air);
                        else
                            active = true;
                    }

                    if (active)
                        _rearmTimers[unit.Id] = rearm;
                    else
                        _rearmTimers.Remove(unit.Id);

                    continue;
                }
            }

            // 已经停稳（落在机位/甲板上、不在进近）：返航到此结束，弹尽就装填。
            // 这一步必须挡在返航/改道之前——停好的飞机再被“就近改道”一次，
            // 归属和机位会被清掉，然后被巡航高度逻辑拉回空中，看起来就是“降落后又被逼着起飞”
            if (!unit.IsLanding && unit.ParkedPadIndex >= 0 && unit.Altitude <= 0.01f)
            {
                if (_returningAircraft.Remove(unit.Id))
                    unit.ClearLandingReroute();

                if (unit.NeedsRearm && !_rearmTimers.ContainsKey(unit.Id))
                    _rearmTimers[unit.Id] = StartRearmTimers(unit);

                continue;
            }

            // 对空武器自动交战：巡航 / 盘旋中的飞机自己找附近敌机，不必玩家手动点名。
            // 正在打地面目标的飞机不抢指令，打完或待机后才接管
            if (unit.IsAirborne && !unit.IsLanding && unit.AirAmmo > 0
                && unit.State == UnitState.Idle
                && FindNearestEnemyAircraft(unit) is { } enemyAircraft)
            {
                unit.Attack(enemyAircraft);
            }

            // 反潜机（鱼鹰）自动索敌：巡航中自己找附近的敌方潜艇，不需要玩家点名
            if (unit.AntiSubOnly && unit.IsAirborne && !unit.IsLanding && unit.GroundAmmo > 0
                && unit.State == UnitState.Idle
                && FindNearestEnemySubmarine(unit) is { } enemySub)
            {
                unit.Attack(enemySub);
            }

            // 弹尽，或者在目标格上空盘旋够久：返航降落。
            // 但玩家手动下达的移动指令优先：先把这条航线飞完，抵达后再考虑返航，
            // 不能一打空弹药就中途拐向机场
            var returning = _returningAircraft.Contains(unit.Id);
            if (!returning)
            {
                if (unit.State == UnitState.Moving)
                    continue;

                // 只打空一类弹药：先在原地盘旋，攒够 12 秒再返航补给；
                // 期间另一类也打光的话，下面会直接按弹尽处理
                if (unit.NeedsRearm && !unit.AllAmmoSpent
                    && !(unit.IsAirborne && unit.State == UnitState.Idle
                        && unit.LoiterTime >= AircraftPartialRearmLoiterSeconds))
                {
                    continue;
                }

                if (!unit.NeedsRearm && !(unit.IsAirborne && unit.State == UnitState.Idle
                    && unit.LoiterTime >= unit.LoiterSeconds))
                {
                    continue;
                }

                _returningAircraft.Add(unit.Id);

                // 返航遵守就近原则：在还有空位的己方机场和航母里挑最近的一个，
                // 这样从远处打完仗的飞机不会舍近求远飞回老机场
                unit.ClearLandingReroute();
                AssignNearestLandingHome(unit, force: true);
            }

            // 降落进近中：交给飞机自己对准甲板/机场下降；航母会动，每帧把落点更新到当前机位
            if (unit.IsLanding)
            {
                // 进近途中母舰被打掉了：中止这次进近、爬回空中，别顺着旧落点一路降到海面上
                if (carrier is null && hadCarrierHome)
                {
                    unit.AbortLanding();
                    continue;
                }

                if (carrier is not null && unit.ParkedPadIndex >= 0)
                {
                    var slot=CarrierPadPosition(carrier,unit.ParkedPadIndex);
#if NEX_BETA
                    if(unit.IsStrikeCraft)
                    {
                        slot=StrikePad(carrier,unit.StrikeSlot,true);
                        unit.BayHeight=ModelLayout.Bay(carrier.Type,unit.StrikeSlot)!=null?slot.Height:0;
                    }
#endif
                    unit.UpdateLandingTarget(slot.X, slot.Y);
                }
                continue;
            }

            Structure? homeStructure = null;
            if (carrier is null)
                homeStructure = FindHomeAirfield(unit);

            // 母港没了（被打掉）或者机位被占满：换一个还有空机位的机场/航母。
            // 但短时间内只换一次——反复换说明两个机位在互相踢皮球，这时按“没有停机位”处理，
            // 保持巡航高度在原地空中盘旋，等有飞机腾出机位，绝不再来回找
            var hasHome = carrier is not null || homeStructure is not null;
            if (!hasHome || !HasFreeLandingSlot(unit))
            {
                if (TryRerouteLandingHome(unit))
                {
                    carrier = FindCarrier(unit.HomeCarrierId);
                    homeStructure = carrier is null ? FindHomeAirfield(unit) : null;
                }
            }

            if (carrier is null && homeStructure is null)
            {
                // 满地图都没有可停的地方：先解除返航，回到上空盘旋等机位，
                // 一旦有机位空出来就会重新进入返航流程
                _returningAircraft.Remove(unit.Id);
                continue;
            }

            var homeX = carrier is not null ? carrier.X : homeStructure!.CenterX;
            var homeY = carrier is not null ? carrier.Y : homeStructure!.CenterY;

            var dx = homeX - unit.X;
            var dy = homeY - unit.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);

            // 刚投完弹的脱离段还没飞完：先让它直线冲出去，飞够距离再掉头回母港，
            // 不要投完弹就在目标头顶原地转弯。这一步必须挡在降落/返航判定之前：
            // 目标离母舰很近时，否则会直接进入进近甚至判定为已到家，短距离攻击就会立刻掉头
            if (unit.IsBombingEscape)
                continue;

            // 已经停在母港里：结束返航；弹尽的话接着装填
            if (distance <= 2f && unit.Altitude <= 0.05f)
            {
                _returningAircraft.Remove(unit.Id);
                unit.ClearLandingReroute();
                if (unit.NeedsRearm && !_rearmTimers.ContainsKey(unit.Id))
                    _rearmTimers[unit.Id] = StartRearmTimers(unit);
                continue;
            }

            // 进入进近范围：对准空机位降落。航母用甲板机位，机场用四个停机坪方框
            if (distance <= AircraftLandingApproachRange)
            {
#if NEX_BETA
                if (carrier!=null && unit.IsStrikeCraft)
                {
                    var landing=StrikePad(carrier,unit.StrikeSlot,true);
                    unit.BayHeight=ModelLayout.Bay(carrier.Type,unit.StrikeSlot)!=null?landing.Height:0;
                    unit.BeginLanding(landing.X,landing.Y,landing.Index);
                    continue;
                }
#endif
                var pad = carrier is not null ? FindFreeCarrierPad(carrier) : FindFreeAirfieldPad(homeStructure!);
                if (pad is null)
                    continue; // 机位都被占着：保持巡航高度在空中盘旋等机位，不往低空压

                // 落点设施必须和归属一致，否则这架飞机的机位记录会记到别的机场/航母上，
                // 变成那边“看着有空位、其实停着飞机”的幽灵空位
                if (carrier is null && unit.HomeAirfieldId != homeStructure!.Id)
                    unit.SetHomeAirfield(homeStructure.Id);

                unit.BeginLanding(pad.Value.X, pad.Value.Y, pad.Value.Index);
                continue;
            }

            // 刚投完弹的脱离段还没飞完：先让它直线冲出去，飞够距离再掉头回母港，
            // 不要投完弹就在目标头顶原地转弯
            if (unit.IsBombingEscape)
                continue;

            // 脱离段结束：正式放弃攻击目标，不再对着旧目标继续通场
            unit.CancelAttack();

            // 内部返航指令不走 OrderMove，避免把返航标记清掉
            unit.SetMovePriority(++_moveOrderSequence);
            unit.MoveAlong(new[] { (homeX, homeY) });
        }
    }

    /// <summary>
    /// 被击落的飞机坠地：在摔落点补一团爆炸。命中时飞机还在天上滑翔，
    /// 爆炸必须等它真正扎到地面才炸开，否则会出现「空中命中、地面先爆炸」的错位。
    /// 机翼撕裂的瞬间也在这里抛碎片，返回速度越快、砸得越狠。
    /// </summary>
    private void UpdateAircraftCrashImpacts()
    {
#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Aircraft))
#else
        foreach (var unit in _units)
#endif
        {
            var tears = unit.ConsumeCrashWingTears();
            for (var tear = 0; tear < tears; tear++)
                SpawnWingShards(unit, tear, MathF.Max(0.25f, unit.Altitude));

            if (!unit.ConsumeCrashImpact() || unit.ActiveDeath != null)
                continue;

            // 带着惯性砸地：速度越快火球越大，再补一圈炸飞的翼片
            var impactSize = 2f + Math.Clamp(unit.CrashImpactSpeed * 0.08f, 0f, 0.9f);
            _effects.Add(new Effect(EffectKind.Explosion, unit.X, unit.Y, impactSize, 2.4f));
            _effects.Add(new Effect(EffectKind.Impact, unit.X, unit.Y, 1.2f, 0.5f));
            if (unit.HasAirframeFailure) continue;
            for (var i = 0; i < 4; i++)
                SpawnWingShards(unit, i, 0.15f + i * 0.05f);
        }
    }

    /// <summary>
    /// 在飞机翼根/翼尖的位置抛出一撮翼片：沿机翼外侧飞散，再按重力翻滚落地。
    /// 伪随机量只由编号与碎片序号决定，重放时同一架飞机的碎片轨迹一致。
    /// </summary>
    private void SpawnWingShards(Unit unit, int index, float altitude)
    {
        var headingX = MathF.Cos(unit.BodyAngle);
        var headingY = MathF.Sin(unit.BodyAngle);
        // 两块翼面交替：第一块左翼，第二块右翼；坠地时按序号左右都撒
        var side = ((unit.CrashTornWings + index) & 1) == 0 ? 1f : -1f;
        var wingX = -headingY * side;
        var wingY = headingX * side;

        for (var i = 0; i < 4; i++)
        {
            var spread = ((unit.Id * 37 + unit.CrashTornWings * 17 + index * 11 + i * 5) % 23) / 23f - 0.5f;
            var outward = 1.1f + 0.35f * i + spread * 0.4f;
            var along = 0.35f + 0.25f * spread;

            _effects.Add(new Effect(EffectKind.WingShard,
                unit.X + wingX * (0.3f + 0.12f * i) + headingX * along,
                unit.Y + wingY * (0.3f + 0.12f * i) + headingY * along,
                0.26f, WingShardLifeTime)
            {
                Altitude = altitude,
                VelocityX = wingX * outward + headingX * 0.5f,
                VelocityY = wingY * outward + headingY * 0.5f,
                Lift = 0.35f + 0.25f * i,
                Spin = (unit.Id + index + i) * 0.7f,
                SpinRate = 6f + 2.4f * i,
            });
        }

        // 撕裂处再补一小团烟与火星，让断翼这一下更有冲击感
        _effects.Add(new Effect(EffectKind.Crush,
            unit.X + wingX * 0.35f, unit.Y + wingY * 0.35f, 0.55f, 0.55f));
        _effects.Add(new Effect(EffectKind.Impact,
            unit.X + wingX * 0.35f, unit.Y + wingY * 0.35f, 0.6f, 0.3f));
    }

    /// <summary>按 C 顺序切换选中飞机的武器（对地 ↔ 对空），飞行中也可以用。</summary>
    public void CycleAircraftWeapon(IEnumerable<Unit> aircraft)
    {
        foreach (var unit in aircraft)
            if (!unit.IsDead && !unit.IsLoaded)
                unit.CycleWeapon();
    }

    /// <summary>把玩家选中的飞机统一切换到对地 / 对空武器（没有这类弹仓的会被忽略）。</summary>
    public void SelectAircraftWeapon(IEnumerable<Unit> aircraft, AircraftWeaponKind kind)
    {
        foreach (var unit in aircraft)
            if (!unit.IsDead && !unit.IsLoaded)
                unit.SelectWeapon(kind);
    }

    /// <summary>找离 seeker 最近的敌方飞机（返航装填不影响索敌），没有就返回 null。</summary>
    private Unit? FindNearestEnemyAircraft(Unit seeker)
    {
        if (!_airPositionsReady)
        {
            ResetAirGrid();
            for (int i = 0; i < _units.Count; i++)
            {
                var u = _units[i];
                // 收录停机、降落中的飞机。目标资格在查询时读取。
                if (u.IsAircraft
#if NEX_BETA
                    || u.HasJetpack
#endif
                    )
                    LinkAir(i, AirCell(u.X, u.Y));
            }
            _airPositionsReady = true;
        }
        int best = -1;
        float limit = AircraftAutoEngageRange;
        var (cx, cy) = AirCell(seeker.X, seeker.Y);
        for (int y = cy - 1; y <= cy + 1; y++)
        for (int x = cx - 1; x <= cx + 1; x++)
        for (int i = _airHeads.GetValueOrDefault((x, y), -1); i >= 0; i = _airNext[i])
        {
            var other = _units[i];
            if (other == seeker || other.IsDead || other.Owner == seeker.Owner) continue;
#if NEX_BETA
            if (!other.IsAirTarget) continue;
#endif
            float dx = other.X - seeker.X, dy = other.Y - seeker.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            // 距离相同时仍选原列表首项，正好等于最大距离的目标不入选。
            if (distance > limit || (distance == limit && (best < 0 || i >= best))) continue;
            if (!seeker.CanReachAircraft(other)) continue;
            best = i;
            limit = distance;
        }
        return best < 0 ? null : _units[best];
    }

    /// <summary>
    /// 找离 seeker 最近的敌方潜艇（反潜机自动索敌、母舰决定是否放鱼鹰都用它）。
    /// radius 是搜索半径（格）。
    /// </summary>
    private Unit? FindNearestEnemySubmarine(Unit seeker, float radius = AutoAcquireRadius)
    {
        Unit? best = null;
#if NEX_BETA
        if(radius<=0)return null;
        var bestDistance = float.PositiveInfinity;
#else
        var bestDistance = radius;
#endif

#if NEX_BETA
        foreach (var other in ReadCandidates(UnitWork.Submarine))
#else
        foreach (var other in _units)
#endif
        {
            if (other == seeker || other.IsDead || other.Owner == seeker.Owner || !other.IsSubmarine)
                continue;

            var dx = other.X - seeker.X;
            var dy = other.Y - seeker.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
#if NEX_BETA
            if (distance > radius * SonarFactor(other) || HiddenInWater(other,seeker.Owner)) continue;
#endif
            if (distance >= bestDistance)
                continue;

            best = other;
            bestDistance = distance;
        }

        return best;
    }

#if NEX_BETA
    // Type 在出生时固定，规则可在局内修改。每步按出现过的类型复查，不能把规则固化在出生时。
    private readonly HashSet<string> _spawnedTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Unit> _childByHome = new();
    private bool HasSpawnerType()
    {
        foreach (string type in _spawnedTypes)
            if (UnitRules.Get(type) is { Spawns: { Length: > 0 }, Carrier: false }) return true;
        return false;
    }
#endif

    /// <summary>
    /// 母舰自带的子机（驱逐舰的鱼鹰）：补员、放飞、回收全部自动进行。
    /// 没有敌方潜艇时鱼鹰留在背上；发现潜艇才起飞，打完弹药返航补给，补完再看有没有新目标。
    /// </summary>
    private void UpdateSpawners(float dt)
    {
#if NEX_BETA
        _childByHome.Clear();
        if (!HasSpawnerType()) return;
        // 本阶段只派遣已有子机，补员在遍历后执行。按原下标保留每个母单位的第一架存活子机。
        foreach (var unit in Candidates(UnitWork.Spawned))
            if (!unit.IsDead && unit.IsSpawned && unit.HomeCarrierId is int home)
                _childByHome.TryAdd(home, unit);
#endif
        List<Unit>? respawns = null;

        foreach (var mother in _units)
        {
            if (mother.IsDead || mother.IsLoaded)
                continue;

            var rule = UnitRules.Get(mother.Type);
            if (rule is not { Spawns: { Length: > 0 } } || rule.Carrier)
                continue;

#if NEX_BETA
            _childByHome.TryGetValue(mother.Id, out var child);
#else
            Unit? child = null;
            foreach (var unit in _units)
            {
                if (!unit.IsDead && unit.IsSpawned && unit.HomeCarrierId == mother.Id)
                {
                    child = unit;
                    break;
                }
            }
#endif

            // 子机被打掉：按 SpawnRegenRate 倒计时补一架，母舰沉了就不再补
            if (child is null)
            {
                if (_spawnRegenTimers.TryGetValue(mother.Id, out var remaining))
                {
                    remaining -= dt;
                    if (remaining > 0f)
                    {
                        _spawnRegenTimers[mother.Id] = remaining;
                        continue;
                    }

                    _spawnRegenTimers.Remove(mother.Id);
                }
                else
                {
                    _spawnRegenTimers[mother.Id] = MathF.Max(1f, rule.SpawnRegenSeconds);
                    continue;
                }

                respawns ??= new List<Unit>();
                respawns.Add(mother);
                continue;
            }

            // 只有停稳在背上、弹药也补满了才考虑放飞
            var parked = !child.IsLanding && child.ParkedPadIndex >= 0 && child.Altitude <= 0.01f;
            if (!parked || child.NeedsRearm || _rearmTimers.ContainsKey(child.Id))
                continue;

            // 母舰的视野内出现敌方潜艇：放飞鱼鹰，让它自己去追
            var sight = MathF.Max(4f, rule.Sight);
#if NEX_BETA
            if (!mother.CanLaunchAsw) continue;
            sight = mother.SensorRadius>0 ? mother.SensorRadius : WeatherAt(mother.X,mother.Y).UnitSight(sight);
#endif
            if (FindNearestEnemySubmarine(mother, sight) is not { } submarine)
                continue;

#if NEX_BETA
            if(mother.SpawnPool?.TryDispatch(SpawnFrame)==false)continue;
#endif
            child.TakeOff();
            _returningAircraft.Remove(child.Id);
            child.Attack(submarine);
        }

        if (respawns is null)
            return;

        foreach (var mother in respawns)
            SpawnDockedChild(mother, UnitRules.Get(mother.Type)!.Spawns!);
    }

    /// <summary>航母甲板上的停机位数量（默认值）：原版航母一次带 3 架舰载机。</summary>
    public const int CarrierPadCount = 3;

    /// <summary>
    /// 甲板上第 index 个机位的世界坐标：先按舰体朝向前进到机位，再横向排开。
    /// 机位数值来自 art 段的 DeckPad0/1/2（舰体坐标，单位格），方便在 artmd.ini 里手动微调。
    /// </summary>
    private static (int Index, float X, float Y, float Height) CarrierPadPosition(Unit carrier, int padIndex)
    {
        var pads = UnitArtRules.DeckPadsFor(carrier.Type);
        var count = Math.Max(1, Math.Min(UnitArtRules.DeckPadCountFor(carrier.Type), pads.Length));
        var index = Math.Clamp(padIndex, 0, count - 1);

        var angle = carrier.BodyAngle;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        var (forward, lateral, height) = pads[index];

        // 机位数值按基准 0.6 的舰体写死，航母放大模型后机位坐标与甲板高度一起等比放大
        var padScale = UnitArtRules.ModelScaleFor(carrier.Type) / UnitArtRules.DefaultModelScale;

#if NEX_BETA
        if(ModelLayout.For(carrier.Type) is {} layout&&layout.ChangesPlacement(ModelLayout.Body))
        {
            var p=layout.DeckGame(new(forward,lateral,height),padScale);
            return (index,carrier.X+cos*p.X-sin*p.Y,carrier.Y+sin*p.X+cos*p.Y,p.Z);
        }
#endif
        return (index,
            carrier.X + (cos * forward - sin * lateral) * padScale,
            carrier.Y + (sin * forward + cos * lateral) * padScale,
            height * padScale);
    }

    /// <summary>找一个甲板上还没被占用的机位；降落中的飞机也算占用，满员返回 null。</summary>
    private (int Index, float X, float Y)? FindFreeCarrierPad(Unit carrier)
    {
        var padCount = UnitArtRules.DeckPadCountFor(carrier.Type);
        for (var index = 0; index < padCount; index++)
        {
            var taken = false;
            foreach (var unit in _units)
            {
                if (unit.IsDead || unit.HomeCarrierId != carrier.Id)
                    continue;
#if NEX_BETA
                if (unit.IsStrikeCraft) continue;
#endif

                if (unit.ParkedPadIndex != index)
                    continue;

                // 只有真正停在甲板上、或者正在进近降落（预留）的飞机才算占用；
                // 已经飞走的飞机残留的机位索引不算，否则会出现看着被占、实际没人的幽灵空位
                if (!unit.IsLanding && unit.Altitude > 0.01f)
                    continue;

                taken = true;
                break;
            }

            if (!taken)
            {
                var slot = CarrierPadPosition(carrier, index);
                return (index, slot.X, slot.Y);
            }
        }

        return null;
    }

    /// <summary>按编号取还活着的航母；编号为空或母舰已经被击沉时返回 null。</summary>
    private Unit? FindCarrier(int? carrierId)
    {
        if (carrierId is null)
            return null;

        var unit = FindUnit(carrierId.Value);
        return unit is { IsDead: false, IsLoaded: false } ? unit : null;
    }

    /// <summary>航母挨打时，甲板上的飞机一并承受的伤害比例。</summary>
    private const float CarrierDockedDamageShare = 0.2f;

#if NEX_BETA
    /// <summary>酸雨对步兵的腐蚀速度：满强度时每秒掉血。</summary>
    private const float AcidRainInfantryDamage = 2.2f;

    /// <summary>酸雨对建筑的腐蚀速度：满强度时每秒掉血。</summary>
    private const float AcidRainStructureDamage = 1.4f;

    /// <summary>冰雹对空地上步兵的砸伤速度：满强度时每秒掉血。</summary>
    private const float HailInfantryDamage = 1.8f;

    /// <summary>冰雹对飞行中直升机的砸伤速度：满强度时每秒掉血。</summary>
    private const float HailHelicopterDamage = 3.2f;

    /// <summary>
    /// 天气对单位的持续影响：酸雨缓慢腐蚀步兵与建筑，冰雹持续砸伤飞行中的直升机。
    /// 载具、停在地面/甲板上的飞机与装载中的单位不受影响；
    /// 伤害按强度线性结算、不带随机，保证战斗结算与测试可复现。
    /// </summary>
    private void ApplyWeatherDamage(float dt)
    {
        if(Climates is {} map)
        {
            if(!map.Damaging)return;
        }
        else if(_weather.Intensity<=.01f || _weather.Type is not (WeatherType.AcidRain or WeatherType.Hail))return;
        foreach(var unit in AllUnits)
        {
            if(unit.IsDead || unit.IsLoaded)continue;
            var sky=WeatherAt(unit.X,unit.Y);
            if(sky.Intensity<=.01f)continue;
            float exposure=sky.Intensity*dt;
            if(sky.Type==WeatherType.AcidRain && !unit.IsVehicle)
                DamageUnit(unit,AcidRainInfantryDamage*exposure,null,new DamageOrigin(DeathCause.AcidRain));
            else if(sky.Type==WeatherType.Hail)
            {
                if(!unit.IsVehicle)DamageUnit(unit,HailInfantryDamage*exposure,null,new DamageOrigin(DeathCause.Hail));
                else if(unit.IsHelicopter && unit.IsAirborne)
                    DamageUnit(unit,HailHelicopterDamage*exposure,null,new DamageOrigin(DeathCause.Hail));
            }
        }
        foreach(var structure in _structures)
        {
            if(structure.IsDead)continue;
            var sky=WeatherAt(structure.CenterX,structure.CenterY);
            if(sky.Type==WeatherType.AcidRain && sky.Intensity>.01f)
                structure.TakeDamage(AcidRainStructureDamage*sky.Intensity*dt);
        }
    }
#endif

    /// <summary>
    /// 对目标结算一次伤害。航母中弹时甲板上的飞机也一起掉血——炸弹砸在飞行甲板上，
    /// 停在上面的飞机不可能毫发无伤，按 20% 传递。
    /// </summary>
    internal void DamageUnit(IDamageable target, float amount, IDamageable? killer = null, DamageOrigin hit = default)
    {
#if NEX_BETA
        if(CampaignAttacked!=null && amount>0 && killer!=null)CampaignAttacked(target,killer);
        if (amount > 0 && PowerPresented != null &&
            (target is Unit {IsInvulnerable:true} victim && !victim.ForcedWindLoss(hit.Cause) ||
             target is Structure {IsInvulnerable:true}))
            PowerPresented.Invoke(new(PowerBeat.Blocked, MatchSeconds, target.CenterX, target.CenterY, target.Owner, target,
                ToX: killer?.CenterX ?? target.CenterX, ToY: killer?.CenterY ?? target.CenterY));
#endif
        if (target is not Unit unit)
        {
            target.TakeDamage(amount);
            return;
        }

        var wasDead = unit.IsDead;
#if NEX_BETA
        float priorHp=unit.Hp;
#endif
        unit.TakeDamage(amount, killer, hit);
#if NEX_BETA
        if(unit.IsMissileBody || unit.IsWildlife)return;
        if(killer!=null && unit.Hp<priorHp)
        {
            Feedback(unit);
            if(!unit.IsDead)ReturnFire(unit,killer);
        }
        if(!wasDead && unit.IsDead)ResolveBombDeath(unit);
#endif

        // 自爆卡车 / 恐怖分子：刚被打死时原地炸开，对周围单位结算一次溅射
        if (!wasDead && unit.IsDead
#if NEX_BETA
            && !unit.IsLoaded && (unit.ActiveDeath == null || WeaponRules.Get(unit.WeaponName)?.Suicide == true)
#else
            && unit.ActiveDeath == null
#endif
            && unit.TryConsumeDeathExplosion(out var deathDamage, out var deathRadius, out var deathWarhead))
        {
            ApplyDeathExplosion(unit, deathDamage, deathRadius, deathWarhead);
        }

        if (!IsCarrier(unit))
            return;

        foreach (var aircraft in _units)
        {
            if (aircraft.IsDead || !aircraft.IsDockedOnCarrier || aircraft.HomeCarrierId != unit.Id)
                continue;

            aircraft.TakeDamage(amount * CarrierDockedDamageShare,killer,hit);
        }
    }

    /// <summary>
    /// 单位阵亡自爆：以阵亡位置为圆心，半径内所有其它单位按距离衰减吃一次伤害。
    /// 与炮弹溅射共用同一套护甲倍率与冲击表现；自爆者本身已经被移出结算。
    /// </summary>
    private void ApplyDeathExplosion(Unit source, float damage, float radius, WarheadRule? warhead)
    {
#if NEX_BETA
        string? bomb = WeaponRules.Get(source.WeaponName)?.Suicide == true ? source.WeaponName : null;
        if (BattleRules.Active is {} rules)
            Contaminate(source.X,source.Y,radius,rules.Row(bomb??rules.Actor(source.ProfileType)["DeathWeapon"]).Int("RadLevel"),source.Owner);
        float edge = Math.Min(1f, AbilityRules.WeaponFor(warhead?.Name)?.Number("PercentAtMax") ?? 0f);
        if(!PresentExplosion(new(source.X,source.Y,source.Altitude*Media.CellPixels),
            MathF.Max(1.4f,radius*1.2f),damage,bomb ?? Media.Field("WeaponDeath",source.Type),warhead))
#endif
        _effects.Add(new Effect(EffectKind.Explosion, source.X, source.Y,
            MathF.Max(1.4f, radius * 1.2f), 1.6f));

        foreach (var other in AllUnits)
        {
            if (other.IsDead || ReferenceEquals(other, source))
                continue;

            var dx = other.X - source.X;
            var dy = other.Y - source.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance > radius)
                continue;

#if NEX_BETA
            if (bomb != null && (other.IsAirTarget || other.IsLoaded || other.IsSubmerged)) continue;
            float falloff = 1f - (1f - edge) * distance / radius;
#else
            var falloff = 1f - distance / radius;
#endif
            var applied = damage * falloff;
            if (warhead is not null)
                applied *= other.DamageMultiplierFor(warhead);

            var hitOrigin = new DamageOrigin(DeathCause.DeathExplosion,(source.X,source.Y),Warhead:warhead?.Name);
            DamageUnit(other, applied, source,hitOrigin);
            other.ApplyBlast(applied, source.X, source.Y, source,hitOrigin);
        }
#if NEX_BETA
        if (bomb == null) return;
        foreach (var building in _structures)
        {
            if (building.IsDead) continue;
            float distance = DistanceToStructure(source.X,source.Y,building);
            if (distance > radius) continue;
            DamageUnit(building, damage * ArmorModifier(building,warhead) * (1f - (1f - edge) * distance / radius), source);
        }
#endif
    }

    /// <summary>
    /// 就近选择返航母港：在所有还空着机位的己方机场和航母里挑距离最近的一个。
    /// 当前母港还有空位时不做改动（除非 force），避免两处差不多近时每帧来回改母港。
    /// </summary>
    private void AssignNearestLandingHome(Unit aircraft, bool force = false)
    {
        // 母舰自带的子机只能回自己的母舰，不能改派到别的机场/航母
        if (aircraft.IsSpawned)
            return;

        if (!force && HasFreeLandingSlot(aircraft))
            return;

        var bestDistance = float.MaxValue;
        Structure? bestAirfield = null;
        Unit? bestCarrier = null;

        foreach (var structure in _structures)
        {
            if (structure.Owner != aircraft.Owner || structure.IsDead || structure.IsUnderConstruction)
                continue;

            if (structure.Type != BuildingCatalog.Airfield || FindFreeAirfieldPad(structure) is null)
                continue;

            var dx = structure.CenterX - aircraft.X;
            var dy = structure.CenterY - aircraft.Y;
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestAirfield = structure;
                bestCarrier = null;
            }
        }

        // 同一轮 UpdateAircraft 内只筛一次航母类型，保留原顺序和同距选择。
        // 进近和降落会抢占机位，实际可用性仍须逐架判断。
        if (!_returnCarriersReady)
        {
            foreach (var candidate in _units)
                if (IsCarrier(candidate)) _returnCarriers.Add(candidate);
            _returnCarriersReady = true;
        }
        foreach (var unit in _returnCarriers)
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner != aircraft.Owner)
                continue;

            if (FindFreeCarrierPad(unit) is null)
                continue;

            var dx = unit.X - aircraft.X;
            var dy = unit.Y - aircraft.Y;
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestCarrier = unit;
                bestAirfield = null;
            }
        }

        if (bestCarrier is not null)
            aircraft.SetHomeCarrier(bestCarrier.Id);
        else if (bestAirfield is not null)
            aircraft.SetHomeAirfield(bestAirfield.Id);
    }

    /// <summary>返航改道的冷却时间（秒）：冷却期内不再换落脚点，避免在两个机位之间来回踢皮球。</summary>
    private const float AircraftRerouteCooldown = 6f;

    /// <summary>
    /// 给返航飞机换一个还有空机位的机场/航母。刚改过道就不会再改：
    /// 短时间内来回改说明两个机位在互相踢皮球，这时按“没有停机位”处理，让它在空中盘旋等。
    /// </summary>
    private bool TryRerouteLandingHome(Unit aircraft)
    {
        // 子机只认母舰：母舰不在了就原地等（母舰沉没时子机已经跟着坠毁）
        if (aircraft.IsSpawned || !aircraft.CanRerouteLanding)
            return false;

        var carrierId = aircraft.HomeCarrierId;
        var airfieldId = aircraft.HomeAirfieldId;

        AssignNearestLandingHome(aircraft, force: true);

        if (aircraft.HomeCarrierId == carrierId && aircraft.HomeAirfieldId == airfieldId)
            return false;

        aircraft.NoteLandingReroute(AircraftRerouteCooldown);
        return true;
    }

    /// <summary>当前母港是否还能给这架飞机腾出一个机位（母港没了、机位占满都算不能）。</summary>
    private bool HasFreeLandingSlot(Unit aircraft)
    {
        if (aircraft.HomeCarrierId is { } carrierId)
        {
            var carrier = FindCarrier(carrierId);
#if NEX_BETA
            if(carrier is {IsDead:false}&&aircraft.IsStrikeCraft&&ModelLayout.Bay(carrier.Type,aircraft.StrikeSlot)!=null)return true;
#endif
            return carrier is not null && !carrier.IsDead && FindFreeCarrierPad(carrier) is not null;
        }

        if (aircraft.HomeAirfieldId is { } airfieldId)
        {
            var airfield = FindStructure(airfieldId);
            return airfield is not null
                && !airfield.IsDead
                && !airfield.IsUnderConstruction
                && FindFreeAirfieldPad(airfield) is not null;
        }

        return false;
    }

    /// <summary>甲板上停着的飞机（轮盘选择用）：按机位顺序返回。</summary>
    public List<Unit> DockedAircraft(Unit carrier)
    {
        var padCount = UnitArtRules.DeckPadCountFor(carrier.Type);
        var list = new List<Unit>(padCount);

        for (var pad = 0; pad < padCount; pad++)
        {
            foreach (var unit in _units)
            {
                if (!unit.IsDead && unit.IsDockedOnCarrier
                    && unit.HomeCarrierId == carrier.Id && unit.ParkedPadIndex == pad)
                {
                    list.Add(unit);
                    break;
                }
            }
        }

        return list;
    }

    /// <summary>这艘船是不是航母（原版 Spawns= 的母舰）。</summary>
    public static bool IsCarrier(Unit unit) => UnitRules.Get(unit.Type)?.Carrier == true;

    /// <summary>
    /// 同一目标点上空的盘旋序号：按编号排序取自己的名次。
    /// 序号决定同心圆半径与盘旋方向（奇偶交替），几架飞机因此分成内外圈、顺逆时针交错，
    /// 不会挤在同一个圆上排成一列。每帧重算，成员变化时自动收敛到新的分层。
    /// </summary>
    private void AssignOrbitSlots()
    {
        ResetAirGrid();
        // Spawn 递增分配 Id，删除不重排。已登记的正好是原来筛选的较小编号。
#if NEX_BETA
        AlignUnitRows();
        for (int i = 0; (i = NextActive(UnitWork.Aircraft, i, _units.Count)) < _units.Count; i++)
#else
        for (int i = 0; i < _units.Count; i++)
#endif
        {
            var unit = _units[i];
            if (!IsLoiteringAircraft(unit)) continue;
            int cx = (int)MathF.Floor(unit.GoalX / 2), cy = (int)MathF.Floor(unit.GoalY / 2);
            int slot = 0;
            for (int y = cy - 1; y <= cy + 1; y++)
            for (int x = cx - 1; x <= cx + 1; x++)
            for (int j = _airHeads.GetValueOrDefault((x, y), -1); j >= 0; j = _airNext[j])
            {
                var other = _units[j];
                if (MathF.Abs(other.GoalX - unit.GoalX) <= 1f && MathF.Abs(other.GoalY - unit.GoalY) <= 1f)
                    slot++;
            }
            unit.SetOrbitSlot(slot);
            LinkAir(i, (cx, cy));
        }
    }

    // 盘旋按目标点、接战按实时位置，两阶段复用同一块临时存储。
    private readonly Dictionary<(int, int), int> _airHeads = new();
    private int[] _airNext = [];
    private bool _airPositionsReady;
    private readonly List<Unit> _returnCarriers = new();
    private bool _returnCarriersReady;
    private static (int, int) AirCell(float x, float y) =>
        ((int)MathF.Floor(x / AircraftAutoEngageRange), (int)MathF.Floor(y / AircraftAutoEngageRange));

    private void ResetAirGrid()
    {
        _airHeads.Clear();
        if (_airNext.Length < _units.Count)
            Array.Resize(ref _airNext, Math.Max(_units.Count, _airNext.Length * 2));
    }

    private void LinkAir(int i, (int, int) cell)
    {
        _airNext[i] = _airHeads.GetValueOrDefault(cell, -1);
        _airHeads[cell] = i;
    }

    /// <summary>是否正在某个目标点上空盘旋（活着、已离地、待机中且不在降落进近）。</summary>
    private bool IsLoiteringAircraft(Unit unit)
    {
        return unit.IsAircraft && !unit.IsDead && !unit.IsLoaded
            && unit.IsAirborne && unit.State == UnitState.Idle && !unit.IsLanding
            && !_returningAircraft.Contains(unit.Id);
    }

    /// <summary>飞机的母机场：优先用出厂时记下的那栋，找不到就退回最近的己方空军指挥部。</summary>
    private Structure? FindHomeAirfield(Unit unit)
    {
        Structure? nearest = null;
        var nearestDistance = float.MaxValue;

        foreach (var structure in _structures)
        {
            if (structure.Owner != unit.Owner || structure.IsDead || structure.IsUnderConstruction)
                continue;

            if (structure.Type != BuildingCatalog.Airfield)
                continue;

            if (unit.HomeAirfieldId == structure.Id)
                return structure;

            var dx = structure.CenterX - unit.X;
            var dy = structure.CenterY - unit.Y;
            var distance = dx * dx + dy * dy;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = structure;
            }
        }

        return nearest;
    }

    /// <summary>记录一次出厂提示；同归属同类型已有提示时只刷新剩余时长。</summary>
    private void MarkReady(int owner, string unitType)
    {
#if NEX_BETA
        if (owner == Scenario.PlayerOwner)
        {
            PushSound("EVA_UnitReady");
            PushSound(Media.Cue(unitType,"CreateSound"));
        }
#endif
        for (var i = 0; i < _readyNotices.Count; i++)
        {
            var notice = _readyNotices[i];
            if (notice.Owner != owner || notice.UnitType != unitType)
                continue;

            notice.Remaining = ReadyFlashDuration;
            _readyNotices[i] = notice;
            return;
        }

        _readyNotices.Add(new ReadyNotice
        {
            Owner = owner,
            UnitType = unitType,
            Remaining = ReadyFlashDuration,
        });
    }

    /// <summary>推进出厂提示的剩余时长，走完的提示直接移除。</summary>
    private void TickReadyNotices(float dt)
    {
        for (var i = _readyNotices.Count - 1; i >= 0; i--)
        {
            var notice = _readyNotices[i];
            notice.Remaining -= dt;
            if (notice.Remaining <= 0f)
                _readyNotices.RemoveAt(i);
            else
                _readyNotices[i] = notice;
        }
    }

    /// <summary>推进在建建筑：进度随时间增长，耐久随之恢复，完工后才计入电力与生产。
    /// 电力不足时施工同样降速，逼玩家先补发电厂。</summary>
    private void UpdateConstruction(float dt)
    {
        foreach (var structure in _structures)
        {
            // 正在打包的建筑进度是往回走的，交给 UpdatePacking 处理
#if NEX_BETA
            if (structure.UpgradeLeft > 0 && !structure.IsDead && !structure.IsPacking && !structure.Disconnected && HasPower(structure.Owner))
            {
                structure.UpgradeLeft = Math.Max(0, structure.UpgradeLeft - dt);
                if (structure.UpgradeLeft == 0) structure.Upgraded = true;
            }
            if (structure.SiteHeld) continue;
#endif
            if (structure.IsDead || !structure.IsUnderConstruction || structure.IsPacking)
                continue;

#if NEX_BETA
            if (structure.CommissionLeft > 0)
                structure.CommissionLeft = Math.Max(0, structure.CommissionLeft - dt);
            else
#endif
            {
#if NEX_BETA
                structure.AdvanceConstruction(dt * ConstructionSpeed(structure), structure.BuildSeconds);
#else
                structure.AdvanceConstruction(dt * SpeedFactorFor(structure.Owner), structure.BuildSeconds);
#endif
#if NEX_BETA
                if (structure.BuildProgress >= 1 && structure.CommissionCost >= 0)
                    structure.CommissionLeft = SiteOnlineSeconds;
#endif
            }

            if (!structure.IsUnderConstruction)
                OnStructureCompleted(structure);
        }
    }

    /// <summary>建筑完工时的附带效果：矿场附送一辆矿车，按当前经济规则处理堵塞的出车口。</summary>
    private void OnStructureCompleted(Structure structure, bool announce = true)
    {
#if NEX_BETA
        if(Drawer!=null && structure.Owner==Commander) AddCount(Built,structure.Type);
        if (announce && structure.Owner == Scenario.PlayerOwner) PushSound("EVA_ConstructionComplete");
        if (GrantFreeUnit(structure)) return;
#endif
        if (!BuildingCatalog.IsRefinery(structure.Type))
            return;

        var cell = FindFreeCellAround(structure);
        if (cell is null)
        {
#if NEX_BETA
            AddCredits(structure.Owner, HarvesterCost, LedgerEntry.Refund);
#else
            AddCredits(structure.Owner, HarvesterCost);
#endif
            return;
        }

        Spawn("harv", structure.Owner, cell.Value.X + 0.5f, cell.Value.Y + 0.5f, 1.6f);
    }

    /// <summary>在建筑占地外一圈找一格能站单位的空地；找不到返回 null。</summary>
    private (int X, int Y)? FindFreeCellAround(Structure structure)
    {
        var minX = structure.X - 1;
        var minY = structure.Y - 1;
        var maxX = structure.X + structure.Width;
        var maxY = structure.Y + structure.Height;

        for (var y = maxY; y >= minY; y--)
        {
            for (var x = minX; x <= maxX; x++)
            {
                if (x >= structure.X && x < structure.X + structure.Width
                    && y >= structure.Y && y < structure.Y + structure.Height)
                    continue;

                if (IsPassable(x, y) && !HasUnitAt(x, y))
                    return (x, y);
            }
        }

        return null;
    }

    /// <summary>修满这栋建筑还需要的钱：按缺失耐久比例收取原造价的 25%，向上取整到 1。</summary>
    public int RepairCost(Structure structure)
    {
#if NEX_BETA
        if(BattleRules.Active is {Repairs:true} rules)
            return CanRepairSite(structure)?RepairStepsLeft(structure,rules)*rules.RepairStepCost(structure):0;
#endif
        var missing = 1f - Math.Clamp(structure.Hp / structure.MaxHp, 0f, 1f);
        return (int)MathF.Ceiling(BuildingCatalog.Get(structure.Type).Cost * RepairCostRatio * missing);
    }

    /// <summary>这栋建筑是否正在维修。</summary>
    public bool IsRepairing(Structure structure) => _repairs.ContainsKey(structure.Id);

    /// <summary>
    /// 切换维修状态：正在修的再点一次就停工并返回 false，否则开始修并返回 true。
    /// 施工中、已损毁或满血的建筑不能开始，同样返回 false。
    /// </summary>
    public bool ToggleRepair(Structure structure)
    {
        if (_repairs.Remove(structure.Id))
        {
#if NEX_BETA
            RepairFeedback(structure, RepairEvent.Stop);
#endif
            return false;
        }

#if NEX_BETA
        if (!CanRepairSite(structure)) return false;
        if (structure.Hp >= structure.MaxHp)
        {
            RepairFeedback(structure, RepairEvent.Full);
            return false;
        }
#else
        if (structure.IsDead || structure.IsUnderConstruction || structure.Hp >= structure.MaxHp)
            return false;
#endif
        _repairs[structure.Id] = 0f;
#if NEX_BETA
        RepairFeedback(structure, RepairEvent.Start);
#endif
        return true;
    }

    /// <summary>
    /// 推进维修：耐久按「修满一栋 8 秒」的速度回升，费用按恢复量实时结算，
    /// 每恢复相当于造价 25% 的耐久就扣一次钱。资金花光时停工，钱一到账自动接着修。
    /// </summary>
    private void UpdateRepairs(float dt)
    {
#if NEX_BETA
        if(BattleRules.Active is {Repairs:true} rules)
        {
            AdvanceSiteRepairs(dt,rules);
            return;
        }
#endif
        if (_repairs.Count == 0)
            return;

        List<int>? finished = null;

        foreach (var structure in _structures)
        {
            if (!_repairs.TryGetValue(structure.Id, out var pending))
                continue;

            // 修满、被打掉或还在施工，都不该再继续算维修费
            if (structure.IsDead || structure.IsUnderConstruction || structure.Hp >= structure.MaxHp)
            {
                (finished ??= new()).Add(structure.Id);
                continue;
            }

            // 没钱就停手：建筑留在待修状态，资金到位后自动续上
            if (CreditsFor(structure.Owner) <= 0)
                continue;

            var missing = structure.MaxHp - structure.Hp;
            var heal = MathF.Min(structure.MaxHp / RepairSeconds * dt, missing);
            structure.Heal(heal);

            pending += heal / structure.MaxHp * BuildingCatalog.Get(structure.Type).Cost * RepairCostRatio;

            var charge = (int)MathF.Floor(pending);
            if (charge > 0)
            {
                charge = Math.Min(charge, CreditsFor(structure.Owner));
                TrySpendCredits(structure.Owner, charge);
                pending -= charge;
            }

            _repairs[structure.Id] = pending;
        }

        if (finished is not null)
            foreach (var id in finished)
                _repairs.Remove(id);
    }

    /// <summary>IFV 维修臂档（车内是工程师）：给身边受伤的友军地面载具缓慢回血，不耗资金、不参与战斗。</summary>
    private void UpdateIfvRepairs(float dt)
    {
        // 没有维修臂 IFV 时整段跳过，避免每帧做无意义的双循环
        var anyRepairIfv = false;
#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Ifv))
#else
        foreach (var unit in _units)
#endif
        {
            if (!unit.IsDead && unit.IsIfv && unit.IfvMode == 2)
            {
                anyRepairIfv = true;
                break;
            }
        }

        if (!anyRepairIfv)
            return;

#if NEX_BETA
        var repairRadius=Abilities.Number("RepairRadius",IfvRepairRange);
        var rangeSq=repairRadius*repairRadius;
#else
        var rangeSq = IfvRepairRange * IfvRepairRange;
#endif
#if NEX_BETA
        foreach (var ifv in Candidates(UnitWork.Ifv))
#else
        foreach (var ifv in _units)
#endif
        {
#if NEX_BETA
            if (ifv.IsDead || ifv.IsLoaded || ifv.Suspended || !ifv.IsIfv || ifv.IfvMode != 2)
#else
            if (ifv.IsDead || !ifv.IsIfv || ifv.IfvMode != 2)
#endif
                continue;
#if NEX_BETA
            if (ifv.RepairsVehicles && ifv.Target is Unit requested)
            {
                if (!ifv.CanRepair(requested)) ifv.Stop();
                else if (DistanceSquaredTo(ifv,requested.X,requested.Y)<=ifv.AttackRange*ifv.AttackRange &&
                    WeaponRules.Get(ifv.WeaponName)?.Damage is <0 and {} repair)
                {
                    if (ifv.NextRepairAt <= MatchSeconds)
                    {
                        RepairInfestation(requested);
                        requested.Heal(-repair);
                        RepairCue(ifv);
                        ifv.NextRepairAt = MatchSeconds + ifv.AttackCooldown;
                    }
                    requested.NoteNextRepair(ifv.NextRepairAt - MatchSeconds, -repair);
                }
            }
#endif

            foreach (var other in _units)
            {
                if (other == ifv || other.IsDead || other.IsLoaded || other.Owner != ifv.Owner
                    || other.Hp >= other.MaxHp)
                    continue;

                // 只修地面载具：步兵与飞行器不吃维修臂
                if (InfantryRules.Get(other.Type) is not null || other.IsAircraft)
                    continue;

                var dx = other.X - ifv.X;
                var dy = other.Y - ifv.Y;
                if (dx * dx + dy * dy > rangeSq)
                    continue;

#if NEX_BETA
                RepairInfestation(other);
                other.HealContinuously(other.MaxHp * Abilities.Number("RepairFraction",IfvRepairPerSecond), dt);
                RepairCue(ifv);
#else
                other.Heal(other.MaxHp * IfvRepairPerSecond * dt);
#endif
            }
        }
    }

    /// <summary>
    /// 维修厂（GADEPT）：自动修复半径内同归属的地面载具。
    /// 只修载具，步兵与飞机不进厂；修复不额外扣钱，作为原版“开上维修平台”的简化。
    /// </summary>
    private void UpdateDepotRepairs(float dt)
    {
        var anyDepot = false;
        foreach (var structure in _structures)
        {
            if (!structure.IsDead && !structure.IsUnderConstruction
                && structure.Type is BuildingCatalog.ServiceDepot or BuildingCatalog.SovietServiceDepot)
            {
                anyDepot = true;
                break;
            }
        }

        if (!anyDepot)
            return;

        var rangeSq = DepotRepairRange * DepotRepairRange;
        foreach (var depot in _structures)
        {
            if (depot.IsDead || depot.IsUnderConstruction
                || depot.Type is not (BuildingCatalog.ServiceDepot or BuildingCatalog.SovietServiceDepot))
                continue;

            foreach (var unit in _units)
            {
                if (unit.IsDead || unit.IsLoaded || unit.Owner != depot.Owner
                    || unit.Hp >= unit.MaxHp)
                    continue;

                if (InfantryRules.Get(unit.Type) is not null || unit.IsAircraft)
                    continue;

                var dx = unit.X - depot.CenterX;
                var dy = unit.Y - depot.CenterY;
                if (dx * dx + dy * dy > rangeSq)
                    continue;

#if NEX_BETA
                unit.HealContinuously(unit.MaxHp * DepotRepairPerSecond, dt);
#else
                unit.Heal(unit.MaxHp * DepotRepairPerSecond * dt);
#endif
            }
        }
    }

    /// <summary>
    /// 矿车每卸一份矿石的收益。场上有一座已完工的矿石精炼器（GAOREP）时提高 25%，
    /// 按整数向下取整，避免出现半块钱；电脑归属再按难度倍率缩放，玩家始终按标准价结算。
    /// </summary>
    public int OreValuePerUnit(int owner)
    {
#if NEX_BETA
        if(BattleRules.Active is {Minerals:true} rules)return (int)MineralIncome(owner,false,rules);
#endif
        var value = CreditsPerOre;
        if (HasCompletedStructure(owner, BuildingCatalog.OrePurifier))
            value += value / 4;

        if (owner != Scenario.PlayerOwner && _oreIncomePercent.TryGetValue(owner, out var percent))
            value = value * percent / 100;

        return value;
    }

    /// <summary>
    /// 生产实际扣费：苏军工业工厂（NAINDP）建成后，战车工厂载具造价降低 25%。
    /// 只作用于载具，步兵、飞机和建筑保持原价。
    /// </summary>
    public int ProductionCostFor(int owner, ProductDefinition product)
    {
        int cost = product.Cost;
#if NEX_BETA
        if (ProductionProfile(owner,product.UnitType) is {} actor)
        {
            cost = actor.Cost ?? cost;
            if (BattleRules.Active is {} rules) return DiscountedCost(owner,actor,cost,rules);
        }
#endif
        if (product.FactoryType == BuildingCatalog.WarFactory
            && HasCompletedStructure(owner, BuildingCatalog.SovietIndustrialPlant))
            return (int)MathF.Ceiling(cost * 0.75f);

        return cost;
    }

    /// <summary>按原价退款，计入竣工时已经发放的赠品价值。</summary>
    public int SellRefund(Structure structure)
    {
        int cost = BuildingCatalog.Get(structure.Type).Cost;
#if NEX_BETA
        if (structure.IsUnderConstruction && structure.CommissionCost >= 0)
            return Withdrawal(structure);
        var rules = BattleRules.Active;
        int refund = (int)(cost * (rules?.General.Value("RefundPercent", .5f, 0, 1) ?? .5f));
        if (rules?.Refining.LimitRefund == true)
            refund = Math.Min(refund, Math.Max(0, cost - structure.GrantedValue));
        return refund;
#else
        return (int)(cost * .5f);
#endif
    }

    /// <summary>
    /// 某座已经消失的建筑是被有序拆除（出售 / 打包收起）而不是被击毁的。
    /// 表现层用它决定要不要在原地留废墟焦痕。
    /// </summary>
    public bool WasDismantled(int structureId) => _dismantled.Contains(structureId);

    /// <summary>表现层处理完一条拆除记录后清掉，集合不会随对局无限增长。</summary>
    public void ForgetDismantled(int structureId) => _dismantled.Remove(structureId);

    /// <summary>光标、报价确认、AI 都通过本局的实体检查，已收起、失效或受保护的目标不可出售。</summary>
    public bool CanSell(Structure structure) =>
        !structure.IsDead && !structure.IsInvulnerable && !structure.IsPacking
#if NEX_BETA
        && (!structure.IsUnderConstruction || (structure.CommissionCost >= 0 &&
            (structure.Owner != Scenario.PlayerOwner || Avionics?.AllowWithdraw != false)))
#endif
        && FindStructure(structure.Id) == structure;

    public bool Sell(Structure structure)
    {
        if (!CanSell(structure)) return false;
        int refund = SellRefund(structure);
        structure.TakeDamage(structure.Hp);
        if (!structure.IsDead) return false;

        // 先移除再入账，失效目标和重入调用都不能重复退款。
        _repairs.Remove(structure.Id);
        _dismantled.Add(structure.Id);
#if NEX_BETA
        RemoveBomb(structure);
#endif
        RemoveDestroyedStructures();
#if NEX_BETA
        AddCredits(structure.Owner, refund, LedgerEntry.Refund);
#else
        AddCredits(structure.Owner, refund);
#endif
        return true;
    }

    private Structure? FindStructure(int id)
    {
        foreach (var structure in _structures)
            if (structure.Id == id && !structure.IsDead)
                return structure;

        return null;
    }

    /// <summary>从建筑正下方开始向下找一格空地，作为出厂集结点。已经被单位站着的格子不算空地。</summary>
    private (int X, int Y)? FindSpawnCell(Structure structure, bool waterOnly = false)
    {
        var centerX = structure.X + structure.Width / 2;
        var bottomY = structure.Y + structure.Height;

        for (var radius = 0; radius <= 8; radius++)
        {
            for (var x = centerX - radius; x <= centerX + radius; x++)
            {
                var y = bottomY + radius;
                if (IsPassable(x, y, false, false, waterOnly) && !HasUnitAt(x, y))
                    return (x, y);
            }
        }

        return null;
    }

    /// <summary>
    /// 生产建筑的门格：精炼厂与战争工厂用占地最右下角的门口格（混凝土坡道所在的那一格），
    /// 其余建筑用正下方居中一格，步兵就从这里走出来。
    /// 门格不可通行（水域、岩地、被别的建筑压着）或已经有兵站在门口时，退回就近的空格。
    /// </summary>
    private (int X, int Y)? FindDoorCell(Structure structure, bool waterOnly = false)
    {
#if NEX_BETA
        var rules = CliffTerrainRules.Active;
        if (rules.ConnectedExits) return ConnectedExit(structure, waterOnly, rules.ExitRadius);
#endif
        if (structure.HasDoor)
        {
            var doorX = structure.DoorX;
            var doorY = structure.DoorY;
            if (IsPassable(doorX, doorY, false, false, waterOnly) && !HasUnitAt(doorX, doorY))
                return (doorX, doorY);

            return FindSpawnCell(structure, waterOnly);
        }

        var centerX = structure.X + structure.Width / 2;
        var bottomY = structure.Y + structure.Height;

        if (IsPassable(centerX, bottomY, false, false, waterOnly) && !HasUnitAt(centerX, bottomY))
            return (centerX, bottomY);

        return FindSpawnCell(structure, waterOnly);
    }

    /// <summary>空军指挥部的停机坪数量：贴图上的四个蓝色方框。</summary>
    public const int AirfieldPadCount = 4;
    private static int DocksFor(Structure s) =>
#if NEX_BETA
        BattleRules.For(s.Type)?.Data.Int("NumberOfDocks",AirfieldPadCount,0,AirfieldPadCount) ??
#endif
        AirfieldPadCount;

    /// <summary>
    /// 机场四个机位的世界坐标。原版 GAAIRC 的机坪画在基座贴图右侧的 2×2 区域里，
    /// 占地 3×2 时正好是右起两列的两行：单位坐标加半格绘制后，四个蓝框中心与这四个点重合。
    /// </summary>
    private static (float X, float Y)[] AirfieldPadPositions(Structure structure)
    {
        var left = structure.X + structure.Width - 2;
        var right = structure.X + structure.Width - 1;
        var top = structure.Y;
        var bottom = structure.Y + 1;

        return new[]
        {
            ((float)left, (float)top),
            ((float)right, (float)top),
            ((float)left, (float)bottom),
            ((float)right, (float)bottom),
        };
    }

    /// <summary>
    /// 找一个四格里还没被占用的机位；机位按编号独占，一架飞机一格。
    /// 停在地上和正在降落的飞机都算占用，全满时返回 null。
    /// 已经飞走的飞机残留的机位索引不算占用，否则会出现“方框空着却一直没人能停”的幽灵空位。
    /// </summary>
    private (int Index, float X, float Y)? FindFreeAirfieldPad(Structure structure)
    {
        var pads = AirfieldPadPositions(structure);
        var count = Math.Min(pads.Length,DocksFor(structure));
        for (var index = 0; index < count; index++)
        {
            var taken = false;
            foreach (var unit in _units)
            {
                if (unit.IsDead || unit.HomeAirfieldId != structure.Id)
                    continue;

                if (unit.ParkedPadIndex != index)
                    continue;

                if (!unit.IsLanding && unit.Altitude > 0.01f)
                    continue;

                taken = true;
                break;
            }

            if (!taken)
                return (index, pads[index].X, pads[index].Y);
        }

        return null;
    }

    /// <summary>这栋空军指挥部名下的飞机总数，含已经起飞、在外执行任务的飞机。</summary>
    private int CountAirfieldAircraft(Structure structure)
    {
        var count = 0;
        foreach (var unit in _units)
            if (!unit.IsDead && unit.HomeAirfieldId == structure.Id)
                count++;

        return count;
    }

    /// <summary>
    /// 全阵营的飞机总量上限：每座完工的空军指挥部 4 架，每艘航母 3 架。
    /// 入侵者与黑鹰共用这一个名额池，不按机型分算。
    /// </summary>
    private int AircraftCapacity(int owner)
    {
        var capacity = 0;

        foreach (var structure in _structures)
        {
            if (structure.Owner != owner || structure.IsDead || structure.IsUnderConstruction)
                continue;

            if (structure.Type == BuildingCatalog.Airfield)
                capacity += DocksFor(structure);
        }

        foreach (var unit in _units)
        {
            if (!unit.IsDead && unit.Owner == owner && IsCarrier(unit))
                capacity += UnitArtRules.DeckPadCountFor(unit.Type);
        }

        return capacity;
    }

    /// <summary>全阵营的飞机总数（含停在场上的和在外执行任务的）。</summary>
    private int CountOwnerAircraft(int owner)
    {
        var count = 0;
        foreach (var unit in _units)
        {
            // 母舰自带的子机（鱼鹰）不占机场/航母的飞机名额
            if (!unit.IsDead && !unit.IsSpawned && unit.Owner == owner && unit.IsAircraft && ProductCatalog.NeedsBerth(unit.Type))
                count++;
        }

        return count;
    }

    /// <summary>
    /// 已排队（含正在生产）的飞机数量：每一架在下单时就先占住一个停机位。
    /// carrierDeck 传入时只统计舰载型（true）或陆基型（false）。
    /// </summary>
    private int CountQueuedAircraft(int owner, bool? carrierDeck = null)
    {
        var count = 0;
        foreach (var job in _production)
        {
            if (JobOwner(job) != owner)
                continue;

            if (!ProductCatalog.NeedsBerth(job.UnitType))
                continue;

            if (carrierDeck is { } want
                && ProductCatalog.IsCarrierDeckVariant(job.UnitType) != want)
                continue;

            count++;
        }

        return count;
    }

    /// <summary>
    /// 还能造几架飞机：机场 + 航母的总机位数，减去已有的飞机和已经排队（占了位）的飞机。
    /// </summary>
    public int FreeAircraftBerths(int owner) =>
        Math.Max(0, AircraftCapacity(owner) - CountOwnerAircraft(owner) - CountQueuedAircraft(owner));

    /// <summary>还能不能再造飞机：停机位已经不够时返回 false，建造栏据此压暗图标。</summary>
    public bool HasFreeAircraftBerth(int owner) => FreeAircraftBerths(owner) > 0;

    /// <summary>
    /// 按归属找飞机机位：航母自己造舰载机时用 preferCarrier 把飞机停回 carrierId 的甲板；
    /// airfieldId 指定某座机场时优先用它，-1 表示不限定。找不到空机位返回 null。
    /// </summary>
    private (float X, float Y, int Index, int AirfieldId, int CarrierId)? FindAircraftBerth(
        int owner, int airfieldId, int carrierId, bool preferCarrier = false)
    {
        if (preferCarrier)
        {
            var home = carrierId >= 0 ? FindCarrier(carrierId) : null;
            if (home is not null && !home.IsDead && FindFreeCarrierPad(home) is { } carrierPad)
                return (carrierPad.X, carrierPad.Y, carrierPad.Index, -1, home.Id);

            // 本舰甲板满了就找其他己方航母，再不行才退回机场
            foreach (var unit in _units)
            {
                if (unit.Owner != owner || unit.IsDead || !IsCarrier(unit) || unit.Id == carrierId)
                    continue;

                if (FindFreeCarrierPad(unit) is { } otherPad)
                    return (otherPad.X, otherPad.Y, otherPad.Index, -1, unit.Id);
            }
        }

        var airfield = airfieldId >= 0 ? FindStructure(airfieldId) : null;
        if (airfield is not null && FindFreeAirfieldPad(airfield) is { } pad)
            return (pad.X, pad.Y, pad.Index, airfield.Id, -1);

        foreach (var structure in _structures)
        {
            if (structure.Owner != owner || structure.IsDead || structure.IsUnderConstruction
                || structure.Type != BuildingCatalog.Airfield)
                continue;

            if (FindFreeAirfieldPad(structure) is { } other)
                return (other.X, other.Y, other.Index, structure.Id, -1);
        }

        // 陆基飞机只回机场：航母甲板留给舰载型，不拿来顶替机场机位
        return null;
    }

    /// <summary>
    /// 给新出厂的飞机找机位：优先生产它的那栋机场的空机位，其次其他己方机场的空机位，
    /// 最后是己方航母的甲板；哪儿都满了返回 null。
    /// 只看“实际空着的机位”，不再按归属数量提前排除——否则机场明明有空位却把飞机推到远处去。
    /// </summary>
    private (float X, float Y, int Index, int AirfieldId, int CarrierId)? FindAircraftBerth(
        Structure producer, bool preferCarrier = false)
        => FindAircraftBerth(producer.Owner, producer.Id, -1, preferCarrier);

    /// <summary>
    /// 出厂后要走的空地：从门格往外找 2~4 格、当前没有单位站着的平地。
    /// 连续出厂的步兵因此会依次往外排开，不会全部叠在门口。
    /// waterOnly 为 true 时改成找水格，船只出厂后先驶离船坞再停住。
    /// </summary>
    private (int X, int Y)? FindExitCell((int X, int Y) door, bool waterOnly = false, bool infantry = false)
    {
        for (var distance = 2; distance <= 4; distance++)
        {
            var y = door.Y + distance;
            foreach (var x in new[] { door.X, door.X - 1, door.X + 1 })
            {
                if (!IsPassable(x, y, false, false, waterOnly))
                    continue;

                // 步兵只看大格里还有没有空小格：同一格可以依次走出来四个人
                if (infantry ? HasFreeInfantrySubCell(x, y) : !HasUnitAt(x, y))
                    return (x, y);
            }
        }

        return null;
    }

    /// <summary>这个大方格里是否还有空着的小格（步兵可以站进去）。</summary>
    private bool HasFreeInfantrySubCell(int bigX, int bigY)
    {
        if (!IsInside(bigX, bigY) || RouteVehicleAt(bigX, bigY))
            return false;

        for (var sy = bigY * 2; sy < bigY * 2 + 2; sy++)
            for (var sx = bigX * 2; sx < bigX * 2 + 2; sx++)
                if (!HasInfantryAtSubCell(sx, sy))
                    return true;

        return false;
    }

    /// <summary>按单位类型给出默认移动速度，用于生产出厂。</summary>
    private static float DefaultSpeed(string type)
    {
        return type switch
        {
            "gi" or "cons" or "engineer" => 2.4f,
            "fv" => 2.2f,
            "harv" => 1.6f,
            "mirage" => 3.5f,
            "prism" => 2.0f,
            "robo" => 5.0f,
            "lcrf" => 3.0f,
            "bfort" => 2.0f,
            _ => 1.8f,
        };
    }

    /// <summary>
    /// 战斗 AI：待机单位自动索敌（优先残血目标，形成集火），
    /// 血量过低的单位在交火时脱离并后撤（Unit.CanRetreat 可逐个关闭），撤退期间不再索敌。
    /// 矿车不参与索敌，避免采矿被拉去打仗。
    /// </summary>
    private void UpdateCombatAi(float dt)
    {
#if NEX_BETA
        // 谓词闭包即使只对控制者执行，也会在外层循环的每次迭代分配。
        bool ControlsUnit(Unit controller)
        {
            foreach (var link in _controlled)
                if (link.Controller == controller) return true;
            return false;
        }
#endif
        if (_retreatTimers.Count > 0)
        {
            List<int>? finished = null;
            foreach (var pair in _retreatTimers)
            {
                var remaining = pair.Value - dt;
                if (remaining <= 0f)
                    (finished ??= new List<int>()).Add(pair.Key);
                else
                    _retreatTimers[pair.Key] = remaining;
            }

            if (finished is not null)
                foreach (var id in finished)
                    _retreatTimers.Remove(id);
        }

#if NEX_BETA
        AlignUnitRows();
        for (int i = 0; (i = NextActive(UnitWork.Guard, i, _units.Count)) < _units.Count; i++)
#else
        foreach (var unit in _units)
#endif
        {
#if NEX_BETA
            var unit = _units[i];
            if (!unit.HasGuardWork)
            {
                Retire(UnitWork.Guard, i);
                continue;
            }
            // 无敌方单位也无建筑时没有警戒目标。攻击中的撤退仍须立即处理。
            if (unit.State == UnitState.Idle && !_multipleOwners && _structures.Count == 0) continue;
#endif
            // 矿车不参战：没有武器，也不接受攻击指令，只负责采矿；
            // 工程师要留给玩家手动点建筑占领；飞机与原版一样不主动索敌，
            // 只按玩家指令行动
#if NEX_BETA
            if (unit.Suspended || unit.IsInfiltrator || unit.IsMindController && ControlsUnit(unit)) continue;
            if (unit.IsDead || unit.Type == "harv" || unit.AttackDamage <= 0f && !unit.HasStrikeGroup
#else
            if (unit.IsDead || unit.Type == "harv" || unit.AttackDamage <= 0f
#endif
                || unit.Type == ProductCatalog.EngineerType || unit.NeedsRearm
                || unit.IsAircraft)
                continue;

            // 交火中且血量掉到阈值以下：每个单位只脱离一次（布景里的测试单位关闭了撤退）
            if (unit.CanRetreat
                && unit.State == UnitState.Attacking
                && unit.Hp <= unit.MaxHp * RetreatHpRatio
                && _retreated.Add(unit.Id))
            {
                RetreatToSafety(unit);
                continue;
            }

            if (unit.State != UnitState.Idle || _retreatTimers.ContainsKey(unit.Id))
                continue;

#if NEX_BETA
            if (_structures.Count != 0 && SeekAdjacentCoil(unit)) continue;
            if (unit.Ability is { CanAcquire: false } || !ScanDue(unit) || unit.ScanDelay > 0f || unit.IsLoaded) continue;
#endif
            var target = FindBestTarget(unit);
            if (target is not null)
#if NEX_BETA
                unit.PassiveAttack(target);
#else
                unit.Attack(target);
#endif
        }
    }

    /// <summary>
    /// 挑选自动攻击目标：优先敌方单位（半径内按距离与残血加权打分，
    /// 残血目标得分更低，于是多个单位会同时盯上同一个），
    /// 附近没有敌军时再攻城建筑。
    /// </summary>
    private IDamageable? FindBestTarget(Unit unit)
    {
        var unitTarget = FindBestUnitTarget(unit);

        // 只打空的单位（神盾巡洋舰）附近没有敌机就不出手，不会转而攻城；
        // 警犬与狙击手同理，只认步兵，不会去啃建筑
        if (unit.AirTargetsOnly || unit.TargetsInfantryOnly)
            return unitTarget;

        return unitTarget is not null ? unitTarget : FindBestStructureTarget(unit);
    }

    private Unit? FindBestUnitTarget(Unit unit, bool inRangeOnly = false, HashSet<int>? skip = null)
    {
#if NEX_BETA
        if (!_multipleOwners || CampaignNeutralCeaseFire && unit.Owner==NeutralOwner) return null;
#endif
        Unit? best = null;
        var bestScore = float.MaxValue;

#if NEX_BETA
        // 扫全军是平方级开销（4000 打 4000 时一帧要上千万次判定），改成只扫索敌半径覆盖的粗格。
        // 粗筛桶半径覆盖实际 GuardRange 或最长武器，再按当前目标的武器细筛。
        var fixedScan = unit.FixedScanRange(AutoAcquireRadius);
        int bucketRadius = Math.Max(1,(int)MathF.Ceiling(unit.ScanBound(AutoAcquireRadius)/CollisionBucketSize));
        var originX = (int)MathF.Floor(unit.X / CollisionBucketSize);
        var originY = (int)MathF.Floor(unit.Y / CollisionBucketSize);
        var minX = Math.Max(0, originX - bucketRadius);
        var maxX = Math.Min(_bucketColumns - 1, originX + bucketRadius);
        var minY = Math.Max(0, originY - bucketRadius);
        var maxY = Math.Min(_bucketRows - 1, originY + bucketRadius);

        for (var by = minY; by <= maxY; by++)
        {
            for (var bx = minX; bx <= maxX; bx++)
            {
                var bucket = by * _bucketColumns + bx;
                if (_unitBuckets[bucket].Count == 0 || _bucketOwners[bucket] == unit.Owner) continue;
                foreach (var other in _unitBuckets[bucket])
                {
                    if (other.Owner == unit.Owner || other.IsDead || other.IsLoaded ||
                        CampaignNeutralCeaseFire && other.Owner==NeutralOwner)
                        continue;

                    var dx = other.X - unit.X;
                    var dy = other.Y - unit.Y;
                    var distanceSq = dx * dx + dy * dy;
                    float detect = fixedScan ?? unit.ScanRange(other,AutoAcquireRadius);
#if NEX_BETA
                    if(other.IsSubmerged) detect*=SonarFactor(other);
#endif
                    if (distanceSq > detect * detect || skip?.Contains(other.Id)==true || !unit.InGuardReach(other,distanceSq) || Concealed(other,unit.Owner))
                        continue;

                    // 射高不够：飞得更高的敌机看不见，也打不到
                    if (!unit.CanReachAircraft(other))
                        continue;

                    // 目标类型不合：潜航潜艇只有反潜武器能锁，反潜机也不会去咬水面/地面目标
                    if (!unit.CanTargetUnit(other) || !unit.EffectiveAgainst(other))
                        continue;

                    var range = unit.RangeAgainst(other);
                    var minRange = unit.MinimumAgainst(other);
                    if (distanceSq < minRange * minRange) continue;
                    if (inRangeOnly && distanceSq > range * range) continue;

                    if (IsHiddenByGap(other))
                        continue;

                    // 距离为主权重，血量越低得分越小 → 已受伤的目标会被多个单位同时盯上
                    var score = MathF.Sqrt(distanceSq) + other.Hp / other.MaxHp * 5f;
                    // 优先还击和正在威胁友军的敌人，仍保留距离与残血权重。
                    if (unit.UsesMotion)
                    {
                        if (other.Target == unit || other.MovingTarget == unit) score -= 2.5f;
                        else if (other.Target is Unit ally && ally.Owner == unit.Owner) score -= 1f;
                        if (distanceSq <= range * range) score -= 0.75f;
                    }
                    if (score < bestScore || (score == bestScore && best != null && other.Id < best.Id))
                    {
                        best = other;
                        bestScore = score;
                    }
                }
            }
        }

        return best;
#else
        foreach (var other in _units)
        {
            if (other.Owner == unit.Owner || other.IsDead)
                continue;

            // 射高不够：飞得更高的敌机看不见，也打不到
            if (!unit.CanReachAircraft(other))
                continue;

            // 目标类型不合：潜航潜艇只有反潜武器能锁，反潜机也不会去咬水面/地面目标
            if (!unit.CanTargetUnit(other))
                continue;

            // 裂缝发生器掩盖的敌方单位不参与自动索敌
            if (IsHiddenByGap(other))
                continue;

            var dx = other.X - unit.X;
            var dy = other.Y - unit.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance > AutoAcquireRadius)
                continue;

            // 距离为主权重，血量越低得分越小 → 已受伤的目标会被多个单位同时盯上
            var score = distance + other.Hp / other.MaxHp * 5f;
            if (score < bestScore)
            {
                best = other;
                bestScore = score;
            }
        }

        return best;
#endif
    }

    /// <summary>
    /// 目标是否落在其所属方的裂缝发生器（GAGAP）掩盖范围内。
    /// 只在敌方索敌与点名攻击时使用：己方单位仍能正常操作自己人。
    /// </summary>
    private bool IsHiddenByGap(Unit target)
    {
#if NEX_BETA
        // 场上没有裂缝发生器时直接返回，省掉「候选单位 × 全部建筑」的一整层循环；
        // 建筑集合刚变过就先补算一次，不在世界循环里的调用也能得到正确结果
        if (_gapPresenceDirty)
            RefreshGapGeneratorPresence();

        if (!_anyGapGenerator)
            return false;
#endif

        var radius=GapGeneratorRadius;
#if NEX_BETA
        if(BattleRules.For(BuildingCatalog.GapGenerator) is {} generator)
        {
            if(generator.Powered&&!HasPower(target.Owner))return false;
            radius=generator.Data.Value("GapRadiusInCells",radius,0);
        }
#endif
        var radiusSq = radius*radius;
        foreach (var structure in _structures)
        {
            if (structure.IsDead || structure.IsUnderConstruction
                || structure.Type != BuildingCatalog.GapGenerator
                || structure.Owner != target.Owner)
                continue;

            var dx = target.X - structure.CenterX;
            var dy = target.Y - structure.CenterY;
            if (dx * dx + dy * dy <= radiusSq)
                return true;
        }

        return false;
    }

    /// <summary>没有敌军可打时，选择半径内最近的敌方建筑（同样按残血加权）。</summary>
    private Structure? FindBestStructureTarget(Unit unit)
    {
#if NEX_BETA
        if(CampaignNeutralCeaseFire && unit.Owner==NeutralOwner)return null;
#endif
        Structure? best = null;
        var bestScore = float.MaxValue;

        foreach (var structure in _structures)
        {
            if (structure.Owner == unit.Owner || structure.IsDead)
                continue;

#if NEX_BETA
            if (CampaignActive && structure.Owner == NeutralOwner) continue;
            if (!unit.Allows(structure) || unit.CanPlantBomb && HasTimedBomb(structure) || !unit.EffectiveAgainst(structure)) continue;
#endif
            var dx = structure.CenterX - unit.X;
            var dy = structure.CenterY - unit.Y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
#if NEX_BETA
            if (unit.ContactDistance(structure)<unit.MinimumAgainst(structure))continue;
            if (distance > unit.ScanRange(structure,AutoAcquireRadius))
#else
            if (distance > AutoAcquireRadius)
#endif
                continue;

            var score = distance + structure.Hp / structure.MaxHp * 5f;
            if (score < bestScore)
            {
                best = structure;
                bestScore = score;
            }
        }

        return best;
    }

    /// <summary>朝背离敌人的方向后撤一段距离，并进入撤退冷却。</summary>
    private void RetreatToSafety(Unit unit)
    {
        _retreatTimers[unit.Id] = RetreatDuration;

        var threat = unit.Target;
        var dx = threat is null ? unit.X - 1f : unit.X - threat.CenterX;
        var dy = threat is null ? unit.Y : unit.Y - threat.CenterY;
        var length = MathF.Max(0.001f, MathF.Sqrt(dx * dx + dy * dy));

        var awayX = Math.Clamp(unit.X + dx / length * RetreatDistance, 0f, Width - 0.01f);
        var awayY = Math.Clamp(unit.Y + dy / length * RetreatDistance, 0f, Height - 0.01f);

        // 目标格可能落在水里，寻路会自动退到最近的可通行格
        OrderMove(unit, awayX, awayY);
    }

    /// <summary>
    /// 工程师占领：工程师被指定攻击敌方建筑后贴到楼边，接触即转移归属并消耗工程师。
    /// 施工中的建筑不能占领，已经被自己人修好的楼也不会被工程师误碰。
    /// </summary>
    private void UpdateEngineerCaptures()
    {
        List<Unit>? consumed = null;
#if NEX_BETA
        // 每帧按当前到位的工程师重新组队，撤离、被载走或改换目标后不累计人数。
        Dictionary<(int Owner,Structure Target),List<Unit>>? teams = null;
#endif
#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Engineer))
#else
        foreach (var unit in _units)
#endif
        {
            if (unit.IsDead || unit.Type != ProductCatalog.EngineerType)
                continue;
#if NEX_BETA
            if (unit.IsLoaded || unit.Suspended) continue;
            if (AdvanceBridgeWork(unit,ref consumed)) continue;
            if (TryDisarm(unit)) continue;
            if (unit.CanRepairBuilding && unit.Target is Structure home && home.Owner==unit.Owner)
            {
                if (home.IsDead || home.IsUnderConstruction || (!CanRepairSite(home)||home.Hp>=home.MaxHp) && !HasCharge(home)) unit.Stop();
                else if (DistanceToStructure(unit.X,unit.Y,home)<=Abilities.Number("CaptureRange",CaptureDistance))
                {
                    if (_charges.RemoveAll(c=>c.Target==home)>0) unit.Stop();
                    else
                    {
                        if (IsRepairing(home)) ToggleRepair(home);
                        home.Heal(home.MaxHp);
                        RepairFeedback(home, RepairEvent.Engineer);
                        (consumed ??= new()).Add(unit);
                    }
                }
                continue;
            }
#endif

            if (unit.Target is not Structure structure || structure.IsDead
                || structure.Owner == unit.Owner || structure.IsUnderConstruction)
                continue;

#if NEX_BETA
            if (!CanCapture(structure)) { unit.Stop(); continue; }
            if (DistanceToStructure(unit.X,unit.Y,structure)>Abilities.Number("CaptureRange",CaptureDistance))
#else
            if (DistanceToStructure(unit.X, unit.Y, structure) > CaptureDistance)
#endif
                continue;

#if NEX_BETA
            if (EngineersRequired>1)
            {
                teams ??= new();
                var key = (unit.Owner,structure);
                if (!teams.TryGetValue(key,out var team)) teams.Add(key,team=new());
                team.Add(unit);
                if (team.Count<EngineersRequired) continue;
                (consumed ??= new()).AddRange(team);
            }
            else
#endif
                (consumed ??= new List<Unit>()).Add(unit);
            CaptureStructure(structure, unit.Owner);
        }

        if (consumed is null)
            return;

        foreach (var unit in consumed)
            RemoveUnit(unit);
    }

    /// <summary>间谍渗透：贴到敌方建筑边后窃取资金，随后原地停下等待下一次指令。</summary>
    private void UpdateInfiltrations()
    {
#if NEX_BETA
        List<Unit>? spies=null;
#endif
#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Infiltration))
#else
        foreach (var unit in _units)
#endif
        {
            if (unit.IsDead || !unit.IsInfiltrator)
                continue;

            if (unit.Target is not Structure structure || structure.IsDead
                || structure.Owner == unit.Owner || structure.IsUnderConstruction)
                continue;

#if NEX_BETA
            if (!(unit.CashRaid ? CanInfiltrate(structure) : CanOrderInfiltration(structure))) { unit.Stop(); continue; }
            if (DistanceToStructure(unit.X,unit.Y,structure)>Abilities.Number("InfiltrationRange",InfiltrationDistance))
#else
            if (DistanceToStructure(unit.X, unit.Y, structure) > InfiltrationDistance)
#endif
                continue;

#if NEX_BETA
            if (unit.Ability!=null)
            {
                if (unit.IsLoaded || unit.Suspended) continue;
                if (unit.CashRaid) { CashRaid(unit,structure); continue; }
                Infiltrate(unit,structure);
                if (Abilities.Flag("ConsumeSpy")) (spies ??= new()).Add(unit);
                continue;
            }
#endif
#if NEX_BETA
            int stolen = Math.Min(CreditsFor(structure.Owner),(int)Abilities.Number("SpyFallbackCredits",1000));
            TransferStolen(structure.Owner,unit.Owner,stolen);
#else
            const int stolen = 1000;
            if (unit.Owner == Scenario.PlayerOwner)
                Credits += stolen;
            else
                Credits = Math.Max(0, Credits - stolen);
#endif

            unit.Stop();
        }
#if NEX_BETA
        if (spies!=null) foreach (var spy in spies) RemoveUnit(spy);
#endif
    }

    /// <summary>贴到楼边后立刻引爆 C4，把敌方建筑直接炸毁；施放者本身不消耗。</summary>
    private void UpdateC4Attacks()
    {
        List<Unit>? planted = null;
#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.Demolition))
#else
        foreach (var unit in _units)
#endif
        {
            if (unit.IsDead || !unit.HasC4)
                continue;
#if NEX_BETA
            if (unit.IsLoaded || unit.Suspended || unit.C4ReadyAt>MatchSeconds) continue;
            if (unit.Target is Unit {IsDead:false} ship && unit.Demolishes(ship) && ship.Owner!=unit.Owner)
            {
                var range=unit.RangeAgainst(ship);
                if (DistanceSquaredTo(unit,ship.X,ship.Y)<=range*range) PlantCharge(unit,ship);
                continue;
            }
#endif

            if (unit.Target is not Structure structure || structure.IsDead
                || structure.Owner == unit.Owner || structure.IsUnderConstruction)
                continue;

#if NEX_BETA
            if (DistanceToStructure(unit.X,unit.Y,structure)>Abilities.Number("DemolitionRange",C4Distance))
#else
            if (DistanceToStructure(unit.X, unit.Y, structure) > C4Distance)
#endif
                continue;

#if NEX_BETA
            if (unit.Ability!=null) { PlantCharge(unit,structure); continue; }
#endif
            structure.TakeDamage(structure.MaxHp * 2f);
            (planted ??= new List<Unit>()).Add(unit);
        }

        if (planted is null)
            return;

        foreach (var unit in planted)
            unit.Stop();
    }

    /// <summary>
    /// 心灵控制：锁定并贴近敌方单位后把它转为己方。
    /// 同一名控制者两次夺取之间要隔一段时间，避免一帧之内连续抢走整支部队。
    /// </summary>
    private void UpdateMindControls(float dt)
    {
        if (_mindControlCooldowns.Count > 0)
        {
            List<int>? finished = null;
            foreach (var id in new List<int>(_mindControlCooldowns.Keys))
            {
                var remaining = _mindControlCooldowns[id] - dt;
                if (remaining <= 0f)
                    (finished ??= new List<int>()).Add(id);
                else
                    _mindControlCooldowns[id] = remaining;
            }

            if (finished is not null)
                foreach (var id in finished)
                    _mindControlCooldowns.Remove(id);
        }

#if NEX_BETA
        foreach (var unit in Candidates(UnitWork.MindControl))
#else
        if (!_hasMindController) return;
        foreach (var unit in _units)
#endif
        {
            if (unit.IsDead || !unit.IsMindController || unit.IsDeployTransactional
                || _mindControlCooldowns.ContainsKey(unit.Id))
                continue;

            if (unit.Target is not Unit target || target.IsDead || target.Owner == unit.Owner)
                continue;

            var dx = target.X - unit.X;
            var dy = target.Y - unit.Y;
#if NEX_BETA
            if (unit.Suspended || unit.IsLoaded) continue;
            float reach=unit.Ability==null ? MindControlRange : unit.RangeAgainst(target);
            if (dx*dx+dy*dy>reach*reach)
#else
            if (dx * dx + dy * dy > MindControlRange * MindControlRange)
#endif
                continue;

#if NEX_BETA
            if (unit.Ability!=null)
            {
                if (ClaimControl(unit,target)) _mindControlCooldowns[unit.Id]=Abilities.Number("ControlCooldown");
                unit.Stop();
                continue;
            }
#endif
            target.SetOwner(unit.Owner);
            target.Stop();

            _selection.Remove(target);
            foreach (var group in _controlGroups.Values)
                group.Remove(target);
            _chaseTimers.Remove(target.Id);
            _retreatTimers.Remove(target.Id);
            _retreated.Remove(target.Id);
            _jobs.Remove(target.Id);
            RebuildUnitCells();

#if NEX_BETA
            PresentContact(unit,target,unit.WeaponName);
#endif
            _mindControlCooldowns[unit.Id] = MindControlInterval;
            unit.Stop();
        }
    }

    /// <summary>建筑易主：清掉原主人的生产队列与维修状态，已付的钱不退还。</summary>
    private void CaptureStructure(Structure structure, int newOwner)
    {
#if NEX_BETA
        structure.PreviousOwner = structure.Owner;
        structure.Shed=structure.Isolated=false;structure.CircuitPriority=1;
        structure.SiteHeld = structure.FactoryHeld = structure.Upgraded = false;
        structure.UpgradeLeft = 0;
        structure.CommissionCost = -1;
#endif
        structure.Capture(newOwner);
        _production.RemoveAll(job => job.StructureId == structure.Id);
        _repairs.Remove(structure.Id);
    }

    /// <summary>
    /// 把被消耗的人从世界里彻底移除（工程师占领后不留下尸体）：
    /// 选择、编队、寻路计时、采矿任务与闪烁表一并清理。
    /// </summary>
    private void RemoveUnit(Unit unit)
    {
#if NEX_BETA
        unit.ActiveMotion = null;
        _airfieldRepair.Remove(unit.Id);
#endif
        _units.Remove(unit);
        _selection.Remove(unit);
        foreach (var group in _controlGroups.Values)
            group.Remove(unit);

        _chaseTimers.Remove(unit.Id);
        _retreatTimers.Remove(unit.Id);
        _retreated.Remove(unit.Id);
        _jobs.Remove(unit.Id);
        _attackFlashes.Remove(unit);
        RebuildUnitCells();
    }

    /// <summary>点到建筑矩形最近点的距离；点在楼内时为 0。</summary>
    internal static float DistanceToStructure(float x, float y, Structure structure)
    {
        var nearestX = Math.Clamp(x, structure.X, structure.X + structure.Width);
        var nearestY = Math.Clamp(y, structure.Y, structure.Y + structure.Height);
        var dx = x - nearestX;
        var dy = y - nearestY;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 追击中的单位定期重算一次寻路：绕开水域和建筑追赶目标，
    /// 目标进入射程或完全不可达时就不再给航点，退回直线追击。
    /// 到期的单位按目标分组，同一目标的一群追击者共用一张距离场。
    /// </summary>
    /// <summary>
    /// 是否应该冲到目标格上碾压，而不是停在射程边缘开火：
    /// 配了冲锋碾压的单位（战斗要塞）对敌方地面单位（步兵与载具）都这样打。
    /// </summary>
    private static bool ShouldRam(Unit unit, IDamageable? target)
        => unit.RamsTargets
            && target is Unit { IsAircraft: false, IsNaval: false, IsLoaded: false } victim
#if NEX_BETA
            && unit.CanCrush(victim)
#endif
            && victim.Owner != unit.Owner;

    private void UpdateChasing(float dt)
    {
        _chaseGroups.Clear();

#if NEX_BETA
        AlignUnitRows();
        for (int i = 0; (i = NextActive(UnitWork.Chase, i, _units.Count)) < _units.Count; i++)
        {
            var unit = _units[i];
            if (!unit.IsChasing)
            {
                Retire(UnitWork.Chase, i);
                continue;
            }
            if (unit.IsDead || unit.SeekingPost || unit.Target is null || unit.IsAirTarget)
#else
        foreach (var unit in _units)
        {
            if (unit.IsDead || !unit.IsChasing || unit.Target is null || unit.IsAircraft)
#endif
                continue;

            var remaining = _chaseTimers.TryGetValue(unit.Id, out var timer) ? timer - dt : 0f;
            if (remaining > 0f)
            {
                _chaseTimers[unit.Id] = remaining;
                continue;
            }

            _chaseTimers[unit.Id] = ChaseRepathInterval;

            var target = unit.Target;
            var dx = target.CenterX - unit.X;
            var dy = target.CenterY - unit.Y;
            // 普通单位进入射程就停下开火；冲锋碾压单位（战斗要塞）对步兵要继续贴上去压死
#if NEX_BETA
            var reach = unit.RangeAgainst(target);
#else
            var reach = unit.AttackRange;
#endif
            if (dx * dx + dy * dy <= reach * reach && !ShouldRam(unit, target))
                continue;

#if NEX_BETA
            if (PerfLogEnabled)
                _perfChaseCandidates++;

            // 直线可达：开阔地上没必要为一次追击跑全场 A*，让单位沿直线压过去，
            // 撞到同伴由交通调度负责让路；只有地形挡住去路时才需要重新寻路
            if (MathF.Abs(dx) + MathF.Abs(dy) < 48f
                && PathfinderFor(unit).CanSlide(unit, target.CenterX, target.CenterY, terrainOnly: true, preferDry:true))
            {
                if (PerfLogEnabled)
                    _perfChaseStraight++;

                continue;
            }

#if NEX_BETA
            if (PerfLogEnabled)
            {
                if (MathF.Abs(dx) + MathF.Abs(dy) >= 48f)
                    _perfChaseFar++;
                else
                    _perfChaseLineBlocked++;
            }
#endif

            // 旧路线还没走完、目标也几乎没挪动：沿用现有路线，省掉一次全场 A*。
            // 大规模交火时每帧有上千个追兵要重算路线，这一层能砍掉绝大部分重复寻路
            if (unit.HasRemainingPath
                && _chasePlanTargets.TryGetValue(unit.Id, out var plannedTarget)
                && MathF.Abs(plannedTarget.X - target.CenterX) + MathF.Abs(plannedTarget.Y - target.CenterY)
                    < ChaseRepathMoveEpsilon)
            {
                if (PerfLogEnabled)
                    _perfChaseKept++;

                continue;
            }

            if (PerfLogEnabled)
                _perfChasePlanned++;
#endif

            if (!_chaseGroups.TryGetValue(target, out var group))
            {
                group = new List<Unit>();
                _chaseGroups.Add(target, group);
            }

            group.Add(unit);
#if NEX_BETA
            _chasePlanTargets[unit.Id] = (target.CenterX, target.CenterY);
#endif
        }

        foreach (var pair in _chaseGroups)
            RecomputeChasePaths(pair.Key, pair.Value);
#if NEX_BETA
        FinishRoutes();
#endif
    }

    /// <summary>给追同一个目标的一组单位重算路线：够多时共用一张距离场，少数则各自 A*。</summary>
    private void RecomputeChasePaths(IDamageable target, List<Unit> chasers)
    {
        if (chasers.Count == 1)
        {
            RecomputeChasePathsFor(target, chasers, PathResolution(chasers[0]));
            return;
        }
        foreach (var batch in chasers.GroupBy(MovementProfile))
            RecomputeChasePathsFor(target, batch.ToList(), batch.Key.Grid);
    }

    private void RecomputeChasePathsFor(IDamageable target, List<Unit> chasers, int resolution)
    {
        var goalX = (int)MathF.Floor(target.CenterX * resolution);
        var goalY = (int)MathF.Floor(target.CenterY * resolution);

        if (chasers.Count >= SharedChaseFieldMinUnits)
        {
#if NEX_BETA
            FinishRoutes();
#endif
            var pathfinder = PathfinderFor(chasers[0]);
            var starts = new List<(int X, int Y)>(chasers.Count);
            foreach (var unit in chasers)
                starts.Add(((int)MathF.Floor(unit.X * resolution), (int)MathF.Floor(unit.Y * resolution)));

            var p = MovementProfile(chasers[0]);
            var paths = pathfinder.FindPathsToSharedGoal(starts, goalX, goalY,
                p.Crush, p.Hover, p.Naval, p.Clearance);
            for (var i = 0; i < chasers.Count; i++)
                ChaseAlong(chasers[i], paths[i], resolution);

            return;
        }

#if NEX_BETA
        foreach (var unit in chasers)
            _routes.Add(new(unit, goalX, goalY, resolution, RouteKind.Chase));
#else
        var singleFinder = PathfinderFor(chasers[0]);
        foreach (var unit in chasers)
        {
            var startX = (int)MathF.Floor(unit.X * resolution);
            var startY = (int)MathF.Floor(unit.Y * resolution);
            var exempt = ExemptCells(unit);

            // 追击也硬避让同伴：路线直接穿过友军时，追兵会被挡住原地不动，
            // 一群追兵就会挤成一列永远推进不了；绕不过去才退回软代价寻路
            var cells = singleFinder.FindPathAroundUnits(startX, startY, goalX, goalY, exempt,
                unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
            cells ??= singleFinder.FindPath(startX, startY, goalX, goalY,
                unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);

            ChaseAlong(unit, cells, resolution);
        }
#endif
    }

    /// <summary>把格子路径转成航点交给单位；没有路径时保持原来的直线追击。</summary>
    private static void ChaseAlong(Unit unit, List<(int X, int Y)>? cells, int resolution)
    {
        if (cells is null || cells.Count == 0)
            return;

        unit.ChaseAlong(ToWaypoints(cells, resolution));
    }

    private static (float X, float Y) RefineryLanding(Structure refinery, int slot)
    {
        // 超时空返矿：采满或玩家手动回矿时不再一路开回去，而是原地瞬移到矿场的
        // 卸矿平台上交货。停靠格按原版 GAREFN 的 Refinery.DockOffset=3,1 微调：
        // 占地最右列的格心、自下往上第二排的上沿（车头朝 +X，往前半格）
        var dockX = refinery.X + refinery.Width - 0.5f - Math.Clamp(slot, 0, refinery.Width - 1);
        var dockY = refinery.Y + refinery.Height - (slot == 0 ? 2f : 0.5f);

        return (dockX, dockY);
    }

    private void WarpToRefinery(Unit unit, Structure refinery, int slot = 0)
    {
        var (dockX, dockY) = RefineryLanding(refinery, slot);
        // 车尾朝钻井：车头朝 +X（屏幕上右下），屁股正好对着楼体上的钻井塔
        unit.SetBodyAngle(0f);

        var dx = dockX - unit.X;
        var dy = dockY - unit.Y;
        if (dx * dx + dy * dy > 0.25f)
        {
#if NEX_BETA
            PushSound(Media.Cue(VoiceTypeOf(unit),"ChronoOutSound"),(unit.X,unit.Y));
            PushSound(Media.Cue(VoiceTypeOf(unit),"ChronoInSound"),(dockX,dockY));
#endif
            _effects.Add(new Effect(EffectKind.ChronoOut, unit.X, unit.Y, 1f, ChronoEffectSeconds));
            unit.TeleportTo(dockX, dockY);
            _effects.Add(new Effect(EffectKind.ChronoIn, unit.X, unit.Y, 1f, ChronoEffectSeconds));
        }
    }

    private void UpdateHarvesterJobs(float dt)
    {
        foreach (var job in _jobs.Values)
        {
            var unit = FindUnit(job.UnitId);
            if (unit is null || unit.IsDead)
                continue;

#if NEX_BETA
            UpdateMiner(unit, job, dt);
#else
            UpdateHarvester(unit, job, dt);
#endif
        }
    }

    private void RemoveFinishedJobs()
    {
        List<int>? stale = null;
        foreach (var pair in _jobs)
        {
            if (FindUnit(pair.Key) is null)
                (stale ??= new List<int>()).Add(pair.Key);
        }

        if (stale is not null)
            foreach (var id in stale)
                _jobs.Remove(id);
    }

#if !NEX_BETA
    private void UpdateHarvester(Unit unit, HarvestJob job, float dt)
    {
        // 被打断的采矿任务先等倒计时，且要等玩家下达的移动真正走完再接管，
        // 否则矿车会在半路掉头，看起来像指令没生效
        if (job.Interrupted)
        {
            job.ResumeTimer -= dt;
            if (job.ResumeTimer > 0f || unit.State != UnitState.Idle)
                return;

            job.Interrupted = false;
            job.Timer = 0f;

            // 车上还有矿、且原本就在运矿/卸货，就先把矿送完；其余情况一律重新去矿格
            job.Phase = job.Phase is HarvestPhase.Hauling or HarvestPhase.Unloading
                ? HarvestPhase.Hauling
                : HarvestPhase.Approach;

            if (job.Phase == HarvestPhase.Approach
                && job.CellX >= 0 && OreAt(job.CellX, job.CellY) <= 0)
                job.CellX = -1;
        }

        switch (job.Phase)
        {
            case HarvestPhase.Approach:
                if (job.CellX < 0 || OreAt(job.CellX, job.CellY) <= 0)
                    job.CellX = -1;

                if (job.CellX < 0)
                {
                    var cell = FindNearestOre(unit.X, unit.Y, 24f);
                    if (cell is null)
                        return;

                    job.CellX = cell.Value.X;
                    job.CellY = cell.Value.Y;
                    OrderMove(unit, job.CellX + 0.5f, job.CellY + 0.5f);
                    return;
                }

                if (unit.State != UnitState.Idle)
                    return;

                // 玩家点的是具体某一格矿，可能离得很远；停稳后确认已经站到那格上，
                // 没走到就继续开过去，不能站在远处直接「采」那一格的矿
                var toCellX = job.CellX + 0.5f - unit.X;
                var toCellY = job.CellY + 0.5f - unit.Y;
                if (toCellX * toCellX + toCellY * toCellY > 1.2f * 1.2f)
                {
                    OrderMove(unit, job.CellX + 0.5f, job.CellY + 0.5f);
                    return;
                }

                job.Phase = HarvestPhase.Mining;
                job.Timer = 0f;
                return;

            case HarvestPhase.Mining:
                if (OreAt(job.CellX, job.CellY) <= 0)
                {
                    job.CellX = -1;
                    job.Phase = HarvestPhase.Approach;
                    return;
                }

                job.Timer += dt;
                if (job.Timer < 0.25f)
                    return;

                job.Timer = 0f;
                var taken = ExtractOre(job.CellX, job.CellY, 1);
                job.Cargo += taken;
                if (job.Cargo >= HarvesterCapacity(unit))
                    job.Phase = HarvestPhase.Hauling;
                return;

            case HarvestPhase.Hauling:
                // 玩家点过某座精炼厂就优先去那座；那座没了、不是自己的或还没建好，
                // 就退回场上最近一座已完工的矿场
                var refinery = job.RefineryId >= 0 ? FindStructure(job.RefineryId) : null;
                if (!CanDeliver(refinery, unit.Owner))
                    refinery = NearestStructure("refinery", unit.Owner, unit.X, unit.Y, completedOnly: true);

                // 场上还没有能交货的矿场：满载后把车停在原地不动，
                // 等矿场建好，下一帧这里就会重新找到它并自动开过去卸货
                if (!CanDeliver(refinery, unit.Owner))
                {
                    job.RefineryId = -1;
                    return;
                }

                job.RefineryId = refinery!.Id;

                WarpToRefinery(unit, refinery!);

                // 已经站在矿场里：直接进入卸货
                job.Phase = HarvestPhase.Unloading;
                job.Timer = 0f;
                return;

            case HarvestPhase.Unloading:
                // 空车被叫到矿场（手动交货时常见）：不付钱，直接回矿田
                if (job.Cargo <= 0)
                {
                    if (job.RefineryId >= 0 && FindStructure(job.RefineryId) is { } emptyRefinery)
                        ExitRefinery(unit, emptyRefinery);

                    job.RefineryId = -1;
                    job.CellX = -1;
                    job.Phase = HarvestPhase.Approach;
                    return;
                }

                job.Timer += dt;
                if (job.Timer < 0.12f)
                    return;

                job.Timer = 0f;
                AddCredits(unit.Owner, OreValuePerUnit(unit.Owner));
                job.Cargo--;

                if (job.Cargo <= 0)
                {
                    // 卸完货直接从平台上开下来（给移动指令，不瞬移），再照常开去矿区
                    if (job.RefineryId >= 0 && FindStructure(job.RefineryId) is { } delivered)
                        ExitRefinery(unit, delivered);

                    job.RefineryId = -1;
                    job.CellX = -1;
                    job.Phase = HarvestPhase.Approach;
                }
                return;
        }
    }
#endif

    /// <summary>
    /// 卸完矿后让矿车自己从卸矿平台上开下来：从矿场下沿开始向两侧找最近的通行格，
    /// 直接给它一条移动指令，让它沿坡道开出建筑。不再瞬移到建筑外侧，
    /// 下次采矿的找矿指令会接着接管。下沿被堵死时留在原地，等路通了再走。
    /// </summary>
    private void ExitRefinery(Unit unit, Structure refinery)
    {
        var centerX = refinery.X + refinery.Width / 2;
        var exitY = refinery.Y + refinery.Height;

        for (var dy = 0; dy <= 3; dy++)
        {
            for (var offset = 0; offset <= refinery.Width + 2; offset++)
            {
                for (var side = 0; side < 2; side++)
                {
                    var x = centerX + (side == 0 ? -offset : offset);
                    var y = exitY + dy;
                    if (!IsPassable(x, y))
                        continue;

                    MoveCore(unit, x + 0.5f, y + 0.5f);
                    return;
                }
            }
        }
    }

    public static int HarvesterCapacity(Unit unit)
#if NEX_BETA
        => unit.Ability is { Storage: > 0 } data ? data.Storage : HarvesterCargo;
#else
        => HarvesterCargo;
#endif

    /// <summary>
    /// 矿车能否把矿交到这座建筑：必须是自己的、没被打掉的、已经建好的精炼厂。
    /// 还在施工的矿场不接货，矿车会原地等它建好。
    /// </summary>
    private static bool CanDeliver(Structure? structure, int owner)
    {
        return structure is not null && !structure.IsDead && !structure.IsUnderConstruction
            && BuildingCatalog.IsRefinery(structure.Type) && structure.Owner == owner;
    }

    /// <summary>矿车当前载矿量（单位矿石）；没有采矿任务的单位返回 0，采矿条据此填充。</summary>
    public int HarvesterCargoOf(Unit unit)
        => _jobs.TryGetValue(unit.Id, out var job) ? job.Cargo : 0;

#if NEX_BETA
    // 供界面只读查询。中断期间 Phase 仍保留恢复目标，不能将其当成正在采掘。
    public (HarvestPhase? Phase, bool Interrupted, bool HasTarget) HarvestStatusOf(Unit unit)
        => _jobs.TryGetValue(unit.Id,out var job) ? (job.Phase,job.Interrupted,job.CellX>=0) : (null,false,false);
#endif

    /// <summary>矿车是否正在矿格上采掘；渲染层据此播放采矿动作。</summary>
    public bool IsMining(Unit unit)
        => _jobs.TryGetValue(unit.Id, out var job) && !job.Interrupted && job.Phase == HarvestPhase.Mining;

    /// <summary>这座建筑最近一次出厂单位的时刻（秒）；没出过厂返回 -1。</summary>
    public float DoorAnimationStart(Structure structure)
        => _doorAnimStart.TryGetValue(structure.Id, out var start) ? start : -1f;

    /// <summary>
    /// 是否有矿车正在该精炼厂卸货。原版用这个状态触发 SpecialAnim（卸矿动画），
    /// 渲染层据此叠加 GAREFNOR，平时不播，免得矿场一直有个多余的翻斗在动。
    /// </summary>
    public bool IsUnloadingAt(Structure structure)
    {
#if NEX_BETA
        foreach (var job in _jobs.Values)
            if (job.Phase == HarvestPhase.Unloading && !job.Dispatch.ExitPending && job.RefineryId == structure.Id &&
                ActiveMiner(job, structure.Owner) && RefineryOnline(structure, structure.Owner)) return true;
        return false;
#else
        // 矿车停在卸矿平台上卸货：最右列的格心、自下往上第二排的上沿
        var dockX = structure.X + structure.Width - 0.5f;
        var dockY = structure.Y + structure.Height - 2f;

        foreach (var job in _jobs.Values)
        {
            if (job.Phase != HarvestPhase.Unloading)
                continue;

            var unit = FindUnit(job.UnitId);
            if (unit is null || unit.IsDead)
                continue;

            if (MathF.Abs(unit.X - dockX) <= 1.5f && MathF.Abs(unit.Y - dockY) <= 1.5f)
                return true;
        }

        return false;
#endif
    }

#if !NEX_BETA
    private (int X, int Y)? FindNearestOre(float x, float y, float maxDistance)
    {
        (int X, int Y)? best = null;
        var bestDistance = maxDistance;

        foreach (var key in _ore.Keys)
        {
            var cellX = key % Width;
            var cellY = key / Width;
            var dx = cellX - x;
            var dy = cellY - y;
            var distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance <= bestDistance)
            {
                best = (cellX, cellY);
                bestDistance = distance;
            }
        }

        return best;
    }
#endif

    private Unit? FindUnit(int id)
    {
#if NEX_BETA
        if (id < 0) return _neutralById.GetValueOrDefault(id);
#endif
        // Army IDs start at zero. Spawns append and removals preserve order.
        if ((uint)id < (uint)_units.Count && _units[id].Id == id) return _units[id];
        int lo = 0, hi = _units.Count - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            var unit = _units[mid];
            if (unit.Id == id) return unit;
            if (unit.Id < id) lo = mid + 1;
            else hi = mid - 1;
        }
        return null;
    }

    /// <summary>按编号取建筑：渲染排序时用它取母机场的纵深，让停好的飞机能参与遮挡。</summary>
    public Structure? GetStructure(int id) => FindStructure(id);

    /// <summary>按编号取单位：渲染排序时用它取母舰的纵深，让甲板上的飞机能参与遮挡。</summary>
    public Unit? GetUnit(int id) => FindUnit(id);

    public bool IsInside(float x, float y)
    {
        return x >= 0 && y >= 0 && x < Width && y < Height;
    }
}

/// <summary>
/// 飞行中的弹体。普通弹按飞行进度结算，Beta 自定义弹道在到达、碰撞或超时时结束。
/// 目标可能在途中死亡或已被移除，此时只保留落点爆炸，不再造成伤害。
/// </summary>
public sealed partial class Shell
{
    public Shell(float startX, float startY, float damage, float travelTime, IDamageable? target,
        bool smallArms = false, Unit? shooter = null, ProjectileRule? projectile = null,
        WarheadRule? warhead = null)
    {
        Shooter = shooter;
#if NEX_BETA
        FiredWeapon = shooter?.WeaponName;
#endif
        StartX = startX;
        StartY = startY;
        X = startX;
        Y = startY;
        Damage = damage;
        TravelTime = MathF.Max(0.01f, travelTime);
        Target = target;
        TargetX = target?.CenterX ?? startX;
        TargetY = target?.CenterY ?? startY;
        Projectile = projectile;
        Warhead = warhead;

        // 轻武器弹道优先看弹头（原版 SA），再看抛射体类型
        SmallArms = smallArms || (warhead?.SmallArms ?? projectile is { Kind: ProjectileKind.Bullet });
    }

    /// <summary>轻武器弹（步枪/机枪）：渲染成细曳光，而不是坦克那样的粗炮弹轨迹。</summary>
    public bool SmallArms { get; set; }

    /// <summary>开火者：命中并击杀目标时，这一发的战功记到它头上。</summary>
    public Unit? Shooter { get; }
    public IDamageable? Originator { get; init; }
    public bool DeathShot { get; init; }
#if NEX_BETA
    public string? FiredWeapon { get; init; }
    public WeaponPath? Visual {get;internal set;}
    public List<(float Progress,FirePoint End)>? FlightSamples {get;internal set;}
    internal bool Fragment { get; init; }
    internal string? MissileProfile {get;set;}
    internal Unit? MissileBody {get;set;}
    internal float MissilePeak {get;set;}
#endif

    public float StartX { get; }

    public float StartY { get; }

    /// <summary>落点：追踪弹会在飞行途中按目标当前位置更新。</summary>
    public float TargetX { get; set; }

    public float TargetY { get; set; }

    /// <summary>这一发用的抛射体与弹头；null 表示走引擎内置的曳光弹与无修正伤害。</summary>
    public ProjectileRule? Projectile { get; }

    public WarheadRule? Warhead { get; }

    /// <summary>抛物线弹当前抬升的高度（格），由飞行进度算出。</summary>
    public float Altitude { get; set; }

    /// <summary>投放时的高度（格）：航空炸弹从飞机高度往下落，其它弹种为 0。</summary>
    public float StartAltitude { get; set; }

    /// <summary>拖尾采样：导弹沿途留下的历史位置，渲染时由远到近淡出。</summary>
    public List<(float X, float Y)> Trail { get; } = new();

    public float Damage { get; }

    public float TravelTime { get; }

    public float Elapsed { get; set; }

    public float X { get; set; }

    public float Y { get; set; }

    public IDamageable? Target { get; internal set; }

    public float Progress => MathF.Min(1f, Elapsed / TravelTime);
}

public enum EffectKind
{
    /// <summary>炮口闪光。</summary>
    Muzzle,

    /// <summary>弹丸命中。</summary>
    Impact,

    /// <summary>建筑被摧毁的大爆炸。</summary>
    Explosion,

    /// <summary>载具碾过步兵时扬起的尘土。</summary>
    Crush,

    /// <summary>开火抛出的弹壳：从炮塔侧面弹出、划一道小弧线落地。</summary>
    Casing,

    /// <summary>飞机坠毁时撕裂的翼片：带初速甩出去、翻滚着落向地面。</summary>
    WingShard,

    /// <summary>天气风暴的闪电：从屏幕上方劈到落点，随即消失。</summary>
    Lightning,

    /// <summary>超时空传送的出发闪光：单位在原位置消失（原版 warpout）。</summary>
    ChronoOut,

    /// <summary>超时空传送的到达闪光：单位在新位置出现（原版 warpin）。</summary>
    ChronoIn,
#if NEX_BETA
    WaterSplash,
#endif
}

/// <summary>一次性视觉特效，尺寸以格为单位，渲染层换算成像素。</summary>
public sealed class Effect
{
#if NEX_BETA
    /// <summary>特效的全局递增编号：表现层靠它只认领新出现的特效，不必每帧比对整张表。</summary>
    private static int _nextEffectId;
    public WaterImpact Splash { get; init; }
    public bool PowerLayer { get; init; }
#endif

    public Effect(EffectKind kind, float x, float y, float size, float duration, string? anim = null,
        string? sound = null)
    {
        Kind = kind;
        X = x;
        Y = y;
        Size = size;
        Duration = duration;
        Anim = anim;
        Sound = sound;
#if NEX_BETA
        Id = ++_nextEffectId;
#endif
    }

#if NEX_BETA
    /// <summary>创建顺序编号，越大越新。</summary>
    public int Id { get; }
#endif

    public EffectKind Kind { get; }
    public float? DeathScale { get; init; }
    public int? DeathParticle { get; init; }

    public float X { get; set; }

    public float Y { get; set; }

    public float Size { get; }

    public float Duration { get; }

    /// <summary>这一发特效要播的专属动画名（弹头 Anim= / 抛壳的美术名）；null 表示用引擎默认表现。</summary>
    public string? Anim { get; }

    /// <summary>
    /// 这一发特效要播的音效事件名（原版 soundmd.ini 的段名）；null 表示不播。
    /// 由世界层在各处生成特效时填好，渲染层只负责按名字交给音效库。
    /// </summary>
    public string? Sound { get; }
#if NEX_BETA
    public string? WeaponId {get;init;}
    public FirePoint? Anchor {get;init;}
    public bool NoSprite {get;init;}
    public bool VisualOnly {get;init;}
    public (Unit Source,IDamageable Target)? Contact {get;init;}
    public bool ContactActive
    {
        get
        {
            if(Contact is not {} pair)return false;
            var (attacker,victim)=pair;
            if(attacker.IsDead || attacker.IsLoaded || victim.IsDead || victim is Unit {IsLoaded:true} ||
                attacker.Target!=victim)return false;
            // Stop and automatic reacquisition can occur between two effect updates.
            // A new attack pose cannot own a contact older than the pose itself.
            if(attacker.AttackAnimTime<Age)return false;
            float dx=victim.CenterX-attacker.CenterX,dy=victim.CenterY-attacker.CenterY;
            float reach=attacker.RangeAgainst(victim);
            return dx*dx+dy*dy<=reach*reach;
        }
    }
    internal bool FirstFrame = true;
#endif

    public float Age { get; set; }

    public float Progress => MathF.Min(1f, Age / Duration);

    /// <summary>抛壳的水平速度（格/秒），只对 Casing 生效。</summary>
    public float VelocityX { get; set; }

    /// <summary>抛壳的水平速度（格/秒），只对 Casing 生效。</summary>
    public float VelocityY { get; set; }

    /// <summary>抛壳的垂直速度（格/秒）：弹起时为正，落向地面时为负。</summary>
    public float Lift { get; set; }

    /// <summary>抛壳当前离地高度（格），渲染时按这个值把弹壳抬到空中。</summary>
    public float Altitude { get; set; }

    /// <summary>抛壳的翻滚角度（弧度）：留给以后用 vxl 弹壳时按它旋转模型。</summary>
    public float Spin { get; set; }

    /// <summary>抛壳的翻滚角速度（弧度/秒）。</summary>
    public float SpinRate { get; set; }
}
