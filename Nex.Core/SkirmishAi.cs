using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>电脑对手的难度。Beta 的策略与经济倍率由 SkirmishAi.beta.ini 配置。</summary>
public enum AiDifficulty
{
    /// <summary>发展慢、矿车少，攒一大波才出门。</summary>
    Easy,

    /// <summary>常规节奏：边补基地边进攻。</summary>
    Normal,

    /// <summary>发展快、多留矿车与坦克，尽早出击。</summary>
    Hard,
#if NEX_BETA
    Nightmare,
#endif
}

/// <summary>
/// 每个电脑玩家独立决策。完整的 Beta 规则走 INI 策略，Alpha 和未安装规则的最小世界保留兼容逻辑。
/// </summary>
public sealed partial class SkirmishAi
{
    /// <summary>基地车展不开时，隔多久往空地挪一次。</summary>
    private const float RepositionInterval = 4f;

    /// <summary>基地被打残时，敌人进到这个半径以内才算打到家门口。</summary>
    private const float FleeThreatRadius = 12f;

    /// <summary>跑路一次之后隔多久才允许再跑，避免电脑来回搬家。</summary>
    private const float FleeCooldownSeconds = 90f;

    /// <summary>主建筑耐久掉到这个比例以下才考虑打包撤离。</summary>
    private const float FleeHealthFraction = 0.5f;

    /// <summary>机场最多养几架飞机。</summary>
    private const int MaxAircraft = 2;

    private readonly GameWorld _world;
    private readonly int _owner;
    private readonly Faction _faction;
    private readonly AiDifficulty _difficulty;

    // 难度参数：决策频率、两波进攻间隔、首波时机、矿车与坦克上限、防御工事数量与出击门槛
    private readonly float _decisionInterval;
    private readonly float _attackInterval;
    private readonly float _firstAttackDelay;
    private readonly int _maxHarvesters;
#if NEX_BETA
    // 只有 β 版有坦克生产线，α 版的电脑只出步兵，这个上限用不上
    private readonly int _maxTanks;
#endif
    private readonly int _desiredDefenses;
    private readonly int _attackGroupSize;

    // 采矿收益倍率（百分比）：难度不只管节奏，也管电脑的经济产出
    private readonly int _oreIncomePercent;

    private float _decisionTimer;
    private float _attackTimer;
    private float _repositionTimer;
    private float _fleeTimer;

    public SkirmishAi(GameWorld world, int owner, Faction faction,
        AiDifficulty difficulty = AiDifficulty.Normal
#if NEX_BETA
        , string? policyText = null
#endif
        )
    {
        _world = world;
        _owner = owner;
        _faction = faction;
        _difficulty = difficulty;
#if NEX_BETA
        _policy = ReadPolicy(faction, difficulty, policyText);
        if (BattleRules.Active != null && _policy.Has("UseStrategy"))
        {
            _vision = new FogOfWar(world.Width, world.Height) { FullVisibility = _policy.Has("Omniscient",true) };
            _decisionInterval = _policy.Value("ThinkSeconds",1,.1f,60);
            _attackTimer = _policy.Value("OpeningSeconds",40,0);
            _oreIncomePercent = _policy.Int("IncomePercent",100,1,500);
            _world.SetOreIncomePercent(_owner,_oreIncomePercent);
            ConfigureForces();
            return;
        }
#endif

        switch (difficulty)
        {
            case AiDifficulty.Easy:
                _decisionInterval = 1.5f;
                _attackInterval = 40f;
                _firstAttackDelay = 75f;
                _maxHarvesters = 1;
#if NEX_BETA
                _maxTanks = 3;
#endif
                _desiredDefenses = 1;
                _attackGroupSize = 5;
                _oreIncomePercent = 75;
                break;

            case AiDifficulty.Hard:
                _decisionInterval = 0.75f;
                _attackInterval = 15f;
                _firstAttackDelay = 22f;
                _maxHarvesters = 3;
#if NEX_BETA
                _maxTanks = 10;
#endif
                _desiredDefenses = 3;
                _attackGroupSize = 2;
                _oreIncomePercent = 125;
                break;

            default:
                _decisionInterval = 1f;
                _attackInterval = 25f;
                _firstAttackDelay = 40f;
                _maxHarvesters = 2;
#if NEX_BETA
                _maxTanks = 6;
#endif
                _desiredDefenses = 2;
                _attackGroupSize = 3;
                _oreIncomePercent = 100;
                break;
        }

        // 经济倍率登记到世界里：电脑的矿车按难度结算卸矿收益，玩家不受影响
        _world.SetOreIncomePercent(_owner, _oreIncomePercent);

        _attackTimer = _firstAttackDelay;
    }

    /// <summary>这个 AI 控制的归属。</summary>
    public int Owner => _owner;

    /// <summary>这个 AI 扮演的阵营，决定它造哪一套建筑与单位。</summary>
    public Faction Faction => _faction;

    /// <summary>这个 AI 的难度，对局入口按主菜单选择传入。</summary>
    public AiDifficulty Difficulty => _difficulty;

    public void Update(float dt)
    {
        if (dt <= 0f)
            return;
#if NEX_BETA
        if (_vision != null)
        {
            UpdateStrategy(dt);
            return;
        }
#endif

        _repositionTimer = MathF.Max(0f, _repositionTimer - dt);
        _fleeTimer = MathF.Max(0f, _fleeTimer - dt);
        _attackTimer -= dt;
        _decisionTimer -= dt;

        if (_decisionTimer <= 0f)
        {
            _decisionTimer = _decisionInterval;
            ExpandBase();
            FleeBase();
            RebuildBase();
            BuildNextStructure();
            SendEngineers();

            // 下一座建筑的钱要留出来，产出单位时不能把这个预算花掉
            ProduceUnits(NextBuildingCost());
        }

        if (_attackTimer <= 0f)
        {
            _attackTimer = _attackInterval;
            LaunchAttack();
        }
    }

    /// <summary>基地车就地展开；站不开时往旁边的空地挪一格再试。</summary>
    private void ExpandBase()
    {
        Unit? mcv = null;
        foreach (var unit in _world.Units)
        {
            if (unit.IsDead || unit.Owner != _owner || unit.Type != McvType)
                continue;

            mcv = unit;
            break;
        }

        if (mcv is null || mcv.IsDeployed || mcv.State == UnitState.Deploying)
            return;
#if NEX_BETA
        // Packing queues a move to safety. Let the order finish before trying to deploy.
        if (_vision != null && DispatchOutpost(mcv)) return;
        if (_vision != null && _fleeTimer > 0 && mcv.State == UnitState.Moving) return;
#endif

        var yard = BuildingCatalog.ConstructionYardDef;
#if NEX_BETA
        if (_vision != null && _faction == Faction.Soviet) yard = BuildingCatalog.SovietConstructionYardDef;
#endif
        if (CanExpandAt(mcv, yard.Width, yard.Height))
        {
            mcv.Deploy();
            return;
        }

        if (_repositionTimer > 0f)
            return;

        _repositionTimer = RepositionInterval;
        var radius = 8;
#if NEX_BETA
        if (_vision != null)
        {
            _repositionTimer = _policy.Value("DeployRetry", RepositionInterval,.1f);
            radius = _policy.Int("DeploySearch",radius,1,64);
        }
#endif
        var spot = FindExpansionSpot(mcv, yard.Width, yard.Height, radius);
#if NEX_BETA
        if (_vision != null && spot == null)
        {
            int outer = _policy.Int("DeployFallback",radius,radius,64);
            if (outer > radius) spot = FindExpansionSpot(mcv,yard.Width,yard.Height,outer,radius+1);
        }
#endif
        if (spot is not null)
            _world.OrderMove(mcv, spot.Value.X + 0.5f, spot.Value.Y + 0.5f);
    }

    /// <summary>
    /// 基地被拆得只剩主建筑、主建筑又被打到半血以下、敌人已经压到家门口时，
    /// 把主建筑打包成基地车撤到离敌人最远的空地，落地后再展开接着发展。
    /// 电脑不再在一波推平之后原地等死，玩家得追上去把基地车也找出来。
    /// </summary>
    private void FleeBase()
    {
        if (_fleeTimer > 0f)
            return;

        // 场上还有别的建筑就继续守：只有被打成光杆主基地时才考虑跑
        var structures = 0;
        foreach (var structure in _world.Structures)
            if (!structure.IsDead && structure.Owner == _owner)
                structures++;

        if (structures != 1)
            return;

        var yard = FindCompleted(BuildingCatalog.ConstructionYard);
        float fraction=FleeHealthFraction, radius=FleeThreatRadius, cooldown=FleeCooldownSeconds;
#if NEX_BETA
        if (_vision != null)
        {
            fraction=_policy.Value("PackHealth",fraction,0,1);
            radius=_policy.Value("PackDanger",radius,0);
            cooldown=_policy.Value("PackCooldown",cooldown,0);
        }
#endif
        if (yard is null || yard.IsPacking || yard.Hp > yard.MaxHp * fraction)
            return;

        if (!HasArmedEnemyNear(yard.CenterX, yard.CenterY, radius))
            return;

        var spot = FindRetreatSpot();
        if (spot is null)
            return;

        var definition = BuildingCatalog.ConstructionYardDef;
        var targetX = spot.Value.X + definition.Width / 2f;
        var targetY = spot.Value.Y + definition.Height / 2f;
        if (!_world.BeginPackStructure(yard, targetX, targetY))
            return;

        _fleeTimer = cooldown;
    }

    /// <summary>附近有没有带武器的敌军：只是路过的话不至于把基地吓跑。</summary>
    private bool HasArmedEnemyNear(float x, float y, float radius)
    {
        var limit = radius * radius;
        foreach (var unit in KnownUnits())
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner == _owner || unit.AttackDamage <= 0f)
                continue;

            if (DistanceSquared(unit.X, unit.Y, x, y) <= limit)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 撤到离敌人最远的一块空地：按 2 格步长扫一遍地图，取「到最近敌军距离」最大的落点。
    /// 落点仍是 4×4 的主建筑占地，基地车开过去就能直接展开。
    /// </summary>
    private (int X, int Y)? FindRetreatSpot()
    {
        var definition = BuildingCatalog.ConstructionYardDef;
        var width = definition.Width;
        var height = definition.Height;

        (int X, int Y)? best = null;
        var bestDistance = -1f;

        for (var y = 1; y + height < _world.Height; y += 2)
            for (var x = 1; x + width < _world.Width; x += 2)
            {
                if (!_world.CanPlace(x, y, width, height))
                    continue;

                if (HasUnitInside(null, x, y, width, height))
                    continue;

                var distance = NearestEnemyDistanceSquared(x + width / 2f, y + height / 2f);
                if (distance <= bestDistance)
                    continue;

                bestDistance = distance;
                best = (x, y);
            }

        return best;
    }

    /// <summary>到最近一支敌军的距离平方；场上没有敌军时返回最大值。</summary>
    private IEnumerable<Unit> KnownUnits()
    {
#if NEX_BETA
        if (_vision != null) return _contacts;
#endif
        return _world.Units;
    }

    private float NearestEnemyDistanceSquared(float x, float y)
    {
        var nearest = float.MaxValue;
        foreach (var unit in KnownUnits())
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner == _owner)
                continue;

            var distance = DistanceSquared(unit.X, unit.Y, x, y);
            if (distance < nearest)
                nearest = distance;
        }

        return nearest;
    }

    /// <summary>
    /// 主建筑被打掉、手上也没有基地车时，从还活着的战车工厂补一辆基地车重新展开。
    /// 只要还有电、有钱、有战车工厂，电脑就不会因为掉了主基地而彻底停摆。
    /// </summary>
    private void RebuildBase()
    {
        // 新基地已经在建、或者基地车还在路上，就不用再下单了
        if (CountStructures(BuildingCatalog.ConstructionYard) > 0)
            return;

        if (CountUnits(McvType) + _world.QueuedCountFor(_owner, McvType) > 0)
            return;

        var product = ProductCatalog.Get(McvType);
        if (product is null) return;
        int cost = product.Cost;
#if NEX_BETA
        if (_vision != null) cost = _world.ProductionCostFor(_owner,product);
#endif
        if (_world.CreditsFor(_owner) < cost)
            return;

        foreach (var structure in _world.Structures)
        {
            if (structure.IsDead || structure.Owner != _owner || structure.IsUnderConstruction)
                continue;

            if (BuildingCatalog.FactoryKind(structure.Type) != BuildingCatalog.WarFactory)
                continue;

            if (_world.ProductionQueueCount(structure) > 0)
                continue;

            _world.EnqueueProduction(structure, McvType);
            return;
        }
    }

    /// <summary>基地车展开时建筑占地的判定，规则与世界的展开流程保持一致。</summary>
    private bool CanExpandAt(Unit mcv, int width, int height)
        => CanExpandAt(mcv, width, height, mcv.X, mcv.Y);

    private bool CanExpandAt(Unit mcv, int width, int height, float xPos, float yPos)
    {
        var baseX = (int)MathF.Floor(xPos - width / 2f + 0.5f);
        var baseY = (int)MathF.Floor(yPos - height / 2f + 0.5f);
#if NEX_BETA
        if (_vision != null) return _world.CanSettle(mcv,baseX,baseY,width,height);
#endif

        for (var y = baseY; y < baseY + height; y++)
            for (var x = baseX; x < baseX + width; x++)
            {
                if (!_world.IsInside(x, y) || _world.IsOccupied(x, y))
                    return false;

                // 树木与碎石会在展开时被清掉；水域和岩地展不开
                if (_world.TerrainAt(x, y) is not (TerrainType.Clear or TerrainType.Decoration))
                    return false;
            }

        return !HasUnitInside(mcv, baseX, baseY, width, height);
    }

    /// <summary>按科技树顺序补下一座建筑：缺什么造什么，前置没完工就等。</summary>
    private void BuildNextStructure()
    {
        // 主建筑正在打包撤离，这时不该再往工地上砸钱
        var yard = FindCompleted(BuildingCatalog.ConstructionYard);
        if (yard is null || yard.IsPacking)
            return;

        foreach (var (type, count) in PlanFor())
        {
            if (CountStructures(type) >= count)
                continue;

            // 前置建筑还在施工、或工地已经排满时先等一等
            if (!_world.IsUnlocked(_owner, type) || !_world.CanStartConstruction(_owner))
                return;

            TryBuild(yard, type);
            return;
        }

        if (_world.PowerFor(_owner) < 0)
        {
            TryBuild(yard, PowerType);
            return;
        }

        if (CountDefenses() < _desiredDefenses)
            TryBuild(yard, DefenseType);
    }

    /// <summary>下一座计划内建筑还差多少钱；暂时不缺建筑时返回 0。</summary>
    private int NextBuildingCost()
    {
        foreach (var (type, count) in PlanFor())
        {
            if (CountStructures(type) >= count)
                continue;

            return BuildingCatalog.Get(type).Cost;
        }

        if (_world.PowerFor(_owner) < 0)
            return BuildingCatalog.Get(PowerType).Cost;

        if (CountDefenses() < _desiredDefenses)
            return BuildingCatalog.Get(DefenseType).Cost;

        return 0;
    }

    /// <summary>在基地周围找一个能放下的空位并开工；钱不够或没地方时返回 false。</summary>
    private bool TryBuild(Structure yard, string type)
    {
        var definition = BuildingCatalog.Get(type);
        if (!_world.CanStartConstruction(_owner) || _world.CreditsFor(_owner) < definition.Cost)
            return false;

        var spot = FindBuildSpot(yard, definition);
        if (spot is null)
            return false;

        return _world.PlaceStructure(type, _owner, spot.Value.X, spot.Value.Y,
            definition.Width, definition.Height, definition.Cost, complete: false) is not null;
    }

    /// <summary>以主建筑为中心向外一圈圈找空地，先把建筑紧贴着基地码起来。</summary>
    private (int X, int Y)? FindBuildSpot(Structure yard, BuildingDefinition definition)
    {
        var centerX = yard.X + yard.Width / 2;
        var centerY = yard.Y + yard.Height / 2;

        for (var radius = 1; radius <= 12; radius++)
            for (var dy = -radius; dy <= radius; dy++)
                for (var dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius)
                        continue;

                    var x = centerX + dx;
                    var y = centerY + dy;
#if NEX_BETA
                    if (BattleRules.For(definition.Type) is {} rule &&
                        !_world.WithinBase(_owner,x,y,definition.Width,definition.Height,rule.Adjacent))continue;
#endif
                    if (!_world.CanPlace(x, y, definition.Width, definition.Height, definition.NeedsWater))
                        continue;

                    if (HasUnitInside(null, x, y, definition.Width, definition.Height))
                        continue;

                    return (x, y);
                }

        return null;
    }

    /// <summary>从空着的工厂里下单：矿车补到两辆，其余按阵营出坦克或步兵。</summary>
    private void ProduceUnits(int reserve)
    {
        foreach (var structure in _world.Structures)
        {
            if (structure.IsDead || structure.Owner != _owner || structure.IsUnderConstruction)
                continue;

            var kind = BuildingCatalog.FactoryKind(structure.Type);
            if (kind != BuildingCatalog.Barracks && kind != BuildingCatalog.WarFactory
                && kind != BuildingCatalog.Airfield)
                continue;

            if (_world.ProductionQueueCount(structure) > 0)
                continue;

            var product = ChooseProduct(kind);
            if (product is null)
                continue;

            if (_world.CreditsFor(_owner) < reserve + product.Cost)
                continue;

            _world.EnqueueProduction(structure, product.UnitType);
        }
    }

    private ProductDefinition? ChooseProduct(string factoryKind)
    {
        if (factoryKind == BuildingCatalog.WarFactory)
        {
            var harvesters = CountUnits(ProductCatalog.HarvesterType)
                + _world.QueuedCountFor(_owner, ProductCatalog.HarvesterType);
            if (harvesters < _maxHarvesters)
                return ProductCatalog.Harvester;

#if NEX_BETA
            // 战车工厂先补矿车，再按阵营出主战坦克：苏军犀牛/天启，盟军灰熊/IFV
            if (_faction == Faction.Soviet)
                return CountCombatVehicles() < _maxTanks
                    ? ProductCatalog.Rhino
                    : ProductCatalog.Apocalypse;

            return CountCombatVehicles() < _maxTanks
                ? ProductCatalog.Grizzly
                : ProductCatalog.Ifv;
#else
            // α 版没有坦克生产线，战车工厂专职出矿车
            return null;
#endif
        }

#if NEX_BETA
        // 机场只养一两架：飞机贵，砸太多钱进去陆军就断了
        if (factoryKind == BuildingCatalog.Airfield)
        {
            var aircraft = QueuedOrAlive(ProductCatalog.IntruderType)
                + QueuedOrAlive(ProductCatalog.NightHawkType)
                + QueuedOrAlive(ProductCatalog.HindType)
                + QueuedOrAlive(ProductCatalog.KirovType);
            if (aircraft >= MaxAircraft)
                return null;

            // 苏军出雌鹿（原版只要求战车工厂，本工程由机场生产），盟军出入侵者
            return _faction == Faction.Soviet ? ProductCatalog.Hind : ProductCatalog.Intruder;
        }

        // 只有困难难度才有钱有闲攀科技：兵营按 3:1 混编高级步兵（磁暴步兵要作战实验室、
        // 守护者大兵要科技树跟上），简单与普通维持纯基础步兵
        if (_difficulty == AiDifficulty.Hard)
        {
            // 困难难度先派工程师去摸建筑：手上没有工程师时才回头造步兵
            if (QueuedOrAlive(ProductCatalog.EngineerType) == 0)
                return ProductCatalog.Engineer;

            if (_faction == Faction.Soviet)
            {
                if (_world.IsProductUnlocked(_owner, ProductCatalog.TeslaTrooperType)
                    && QueuedOrAlive(ProductCatalog.TeslaTrooperType) * 3
                        <= QueuedOrAlive(ProductCatalog.ConscriptType))
                    return ProductCatalog.TeslaTrooper;

                return ProductCatalog.Conscript;
            }

            if (_world.IsProductUnlocked(_owner, ProductCatalog.GuardianGiType)
                && QueuedOrAlive(ProductCatalog.GuardianGiType) * 3 <= QueuedOrAlive(ProductCatalog.GiType))
                return ProductCatalog.GuardianGi;

            return ProductCatalog.Gi;
        }

        if (_faction == Faction.Soviet)
            return ProductCatalog.Conscript;
#endif
        return ProductCatalog.Gi;
    }

    /// <summary>某个兵种在场上活着的数量加上生产队列里排着的数量。</summary>
    private int QueuedOrAlive(string type)
        => CountUnits(type) + _world.QueuedCountFor(_owner, type);

    /// <summary>
    /// 困难难度的工程师战术：把闲着的工程师派去占领最近的敌方建筑。
    /// 工程师没有武器，只能靠攻击指令把建筑设成目标，贴上去之后由世界完成占领。
    /// </summary>
    private void SendEngineers()
    {
#if NEX_BETA
        if (_difficulty != AiDifficulty.Hard)
            return;

        foreach (var unit in _world.Units)
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner != _owner
                || unit.Type != ProductCatalog.EngineerType || unit.Target is not null)
                continue;

            var target = NearestEnemyStructure(unit.X, unit.Y);
            if (target is not null)
                _world.OrderAttack(new[] { unit }, target);
        }
#endif
    }

    /// <summary>离指定坐标最近的敌方建筑；场上没有敌方建筑时返回 null。</summary>
    private Structure? NearestEnemyStructure(float x, float y)
    {
        Structure? nearest = null;
        var nearestDistance = float.MaxValue;

        foreach (var structure in _world.Structures)
        {
            if (structure.IsDead || structure.Owner == _owner
#if NEX_BETA
                || !GameWorld.CanCapture(structure)
#endif
                )
                continue;

            var distance = DistanceSquared(structure.CenterX, structure.CenterY, x, y);
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            nearest = structure;
        }

        return nearest;
    }

    /// <summary>纯投资性质的科技建筑：雷达与作战实验室。</summary>
    private static bool IsTechBuilding(string type)
        => type is BuildingCatalog.SovietRadar or BuildingCatalog.SovietBattleLab or BuildingCatalog.BattleLab;

    /// <summary>把闲置的战斗单位编成一股，去打玩家最近的一座建筑，没有建筑就打最近的部队。</summary>
    private void LaunchAttack()
    {
        var yard = FindCompleted(BuildingCatalog.ConstructionYard);
        var originX = yard?.CenterX ?? 0f;
        var originY = yard?.CenterY ?? 0f;

        var group = new List<Unit>();
        foreach (var unit in _world.Units)
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner != _owner || unit.IsAircraft)
                continue;

            // 已经指定了目标的部队继续打自己的，不重复下令
            if (unit.AttackDamage <= 0f || unit.Target is not null)
                continue;

            if (unit.Type == ProductCatalog.HarvesterType || unit.Type == ProductCatalog.EngineerType)
                continue;

            group.Add(unit);
        }

        if (group.Count < _attackGroupSize)
            return;

        var target = PickTarget(originX, originY);
        if (target is not null)
            _world.OrderAttack(group, target);
    }

    private IDamageable? PickTarget(float x, float y)
    {
        Structure? structure = null;
        var structureDistance = float.MaxValue;
        foreach (var other in _world.Structures)
        {
            if (other.IsDead || other.Owner == _owner)
                continue;

            var distance = DistanceSquared(other.CenterX, other.CenterY, x, y);
            if (distance >= structureDistance)
                continue;

            structureDistance = distance;
            structure = other;
        }

        Unit? unit = null;
        var unitDistance = float.MaxValue;
        foreach (var other in _world.Units)
        {
            if (other.IsDead || other.IsLoaded || other.Owner == _owner)
                continue;

            var distance = DistanceSquared(other.X, other.Y, x, y);
            if (distance >= unitDistance)
                continue;

            unitDistance = distance;
            unit = other;
        }

        // 优先拆建筑；玩家还没铺开时退而打最近的一支部队
        return structure is not null ? structure : unit;
    }

    /// <summary>每个阵营的建造顺序：先把经济与科技链铺完，再补防御与电力。</summary>
    /// <summary>
    /// 建造顺序：先把电、矿、兵营、战车工厂立起来；只有困难难度才继续往雷达、作战实验室攀科技，
    /// 磁暴步兵、磁暴线圈、守护者大兵这些高级货色都挂在这条科技线上。
    /// 简单与普通维持原样的短计划，把每一分钱都花在部队与扩张上。
    /// </summary>
    private (string Type, int Count)[] PlanFor()
    {
#if NEX_BETA
        if (_faction == Faction.Soviet)
        {
            if (_difficulty == AiDifficulty.Hard)
                return new[]
                {
                    (BuildingCatalog.SovietPowerPlant, 1),
                    (BuildingCatalog.SovietRefinery, 1),
                    (BuildingCatalog.SovietBarracks, 1),
                    (BuildingCatalog.SovietWarFactory, 1),
                    (BuildingCatalog.SovietRadar, 1),
                    (BuildingCatalog.SovietBattleLab, 1),
                    (BuildingCatalog.Airfield, 1),
                };

            return new[]
            {
                (BuildingCatalog.SovietPowerPlant, 1),
                (BuildingCatalog.SovietRefinery, 1),
                (BuildingCatalog.SovietBarracks, 1),
                (BuildingCatalog.SovietWarFactory, 1),
            };
        }

        // 盟军的作战实验室直接挂在战车工厂后面，不需要雷达
        if (_difficulty == AiDifficulty.Hard)
            return new[]
            {
                (BuildingCatalog.PowerPlant, 1),
                (BuildingCatalog.Refinery, 1),
                (BuildingCatalog.Barracks, 1),
                (BuildingCatalog.WarFactory, 1),
                (BuildingCatalog.BattleLab, 1),
                (BuildingCatalog.Airfield, 1),
            };
#endif
        return new[]
        {
            (BuildingCatalog.PowerPlant, 1),
            (BuildingCatalog.Refinery, 1),
            (BuildingCatalog.Barracks, 1),
            (BuildingCatalog.WarFactory, 1),
        };
    }

    private string McvType
    {
        get
        {
#if NEX_BETA
            if (_faction == Faction.Soviet)
                return "smcv";
#endif
            return "amcv";
        }
    }

    private string PowerType
    {
        get
        {
#if NEX_BETA
            if (_faction == Faction.Soviet)
                return BuildingCatalog.SovietPowerPlant;
#endif
            return BuildingCatalog.PowerPlant;
        }
    }

    private string DefenseType
    {
        get
        {
#if NEX_BETA
            if (_faction == Faction.Soviet)
                // 雷达建好后，普通与困难改用磁暴线圈；简单难度继续用哨戒炮
                return _difficulty != AiDifficulty.Easy
                    && FindCompleted(BuildingCatalog.SovietRadar) is not null
                        ? BuildingCatalog.SovietTeslaCoil
                        : BuildingCatalog.SovietSentryGun;

            // 盟军困难难度在兵工厂建成后换装机枪塔，普通与简单仍用碉堡
            if (_difficulty == AiDifficulty.Hard && FindCompleted(BuildingCatalog.WarFactory) is not null)
                return BuildingCatalog.GunTurret;
#endif
            return BuildingCatalog.Pillbox;
        }
    }

    private Structure? FindCompleted(string type)
    {
        foreach (var structure in _world.Structures)
            if (!structure.IsDead && structure.Owner == _owner
                && !structure.IsUnderConstruction && TypeMatches(structure.Type, type))
                return structure;

        return null;
    }

    private int CountStructures(string type)
    {
        var count = 0;
        foreach (var structure in _world.Structures)
            if (!structure.IsDead && structure.Owner == _owner && TypeMatches(structure.Type, type))
                count++;

        return count;
    }

    /// <summary>类型比对：两阵营的建造厂等价，AI 换用苏军建造厂后照样能找到自己的基地。</summary>
    private static bool TypeMatches(string actual, string expected)
        => actual == expected
           || (BuildingCatalog.IsConstructionYard(actual) && BuildingCatalog.IsConstructionYard(expected));

    private int CountDefenses()
    {
        var count = 0;
        foreach (var structure in _world.Structures)
            if (!structure.IsDead && structure.Owner == _owner && IsDefense(structure.Type))
                count++;

        return count;
    }

    private int CountUnits(string type)
    {
        var count = 0;
        foreach (var unit in _world.Units)
            if (!unit.IsDead && !unit.IsLoaded && unit.Owner == _owner && unit.Type == type)
                count++;

        return count;
    }

    private int CountCombatVehicles()
    {
        var count = 0;
        foreach (var unit in _world.Units)
        {
            if (unit.IsDead || unit.IsLoaded || unit.Owner != _owner)
                continue;

            if (unit.IsAircraft || unit.AttackDamage <= 0f)
                continue;

            if (UnitCatalog.IsInfantry(unit.Type))
                continue;

            count++;
        }

        return count;
    }

    private bool HasUnitInside(Unit? ignore, int x, int y, int width, int height)
    {
        foreach (var unit in _world.Units)
        {
            if (unit == ignore || unit.IsDead || unit.IsLoaded || unit.IsAircraft)
                continue;

            if (unit.X >= x && unit.X < x + width && unit.Y >= y && unit.Y < y + height)
                return true;
        }

        return false;
    }

    private (int X, int Y)? FindExpansionSpot(Unit mcv, int width, int height, int radius, int firstRing=1)
    {
        var centerX = mcv.X;
        var centerY = mcv.Y;
        var originX = (int)MathF.Floor(centerX);
        var originY = (int)MathF.Floor(centerY);

        for (var r = firstRing; r <= radius; r++)
            for (var dy = -r; dy <= r; dy++)
                for (var dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r)
                        continue;

                    var x = originX + dx;
                    var y = originY + dy;
                    if (!_world.IsInside(x, y) || _world.IsOccupied(x, y))
                        continue;

                    if (_world.TerrainAt(x, y) != TerrainType.Clear || _world.HasUnitAt(x, y))
                        continue;

                    // 目的地要放得下整座基地，避免在两块仅容车身的空地之间反复掉头。
                    if (!CanExpandAt(mcv, width, height, x + 0.5f, y + 0.5f))continue;
#if NEX_BETA
                    if (_vision != null && _policy.Has("CheckDeployRoute"))
                    {
                        _planner ??= new Pathfinder(_world);
                        _planner.UseMover(mcv);
                        if (_planner.FindPath(originX,originY,x,y,mcv.CanCrushDecorations,mcv.IsHovering,
                            false,mcv.PathClearance) is not { Count:>0 }) continue;
                    }
#endif
                    return (x, y);
                }

        return null;
    }

    private static bool IsDefense(string type)
        => type is BuildingCatalog.Pillbox or BuildingCatalog.GunTurret
            or BuildingCatalog.SovietSentryGun or BuildingCatalog.SovietFlakCannon
            or BuildingCatalog.SovietTeslaCoil or BuildingCatalog.SovietBunker;

    private static float DistanceSquared(float ax, float ay, float bx, float by)
    {
        var dx = ax - bx;
        var dy = ay - by;
        return dx * dx + dy * dy;
    }
}
