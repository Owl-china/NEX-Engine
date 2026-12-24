using System;
using System.Collections.Generic;
using System.Linq;

namespace Nex.App;

/// <summary>征服模式里的阵营。</summary>
public enum ConquestSide
{
    None,
    Player,
    Enemy,
}

/// <summary>六边形格子的地形。</summary>
public enum ConquestTerrain
{
    Plain,
    Forest,
    Hill,
    Mountain,
    Water,
    Swamp,
    Mud,
    City,
    Desert,
    Bridge,
}

/// <summary>兵种。</summary>
public enum ConquestUnitKind
{
    Infantry,
    Tank,
    Artillery,
}

/// <summary>兵种数值。移动是行动点，射程按六边形距离计算。</summary>
public readonly record struct ConquestUnitType(string Name, int Hp, int Move, int MinRange, int MaxRange, int Attack, int Cost)
{
    public static ConquestUnitType Of(ConquestUnitKind kind) => kind switch
    {
        ConquestUnitKind.Infantry => new ConquestUnitType("步兵", 100, 3, 1, 1, 42, 100),
        ConquestUnitKind.Tank => new ConquestUnitType("坦克", 140, 5, 1, 1, 62, 220),
        _ => new ConquestUnitType("炮兵", 90, 2, 2, 2, 58, 180),
    };
}

/// <summary>一块六边形格子。CityOwner 只在 Terrain == City 时有效。</summary>
public sealed class ConquestCell
{
    public ConquestCell(ConquestTerrain terrain)
    {
        Terrain = terrain;
    }

    public ConquestTerrain Terrain { get; set; }

    public ConquestSide CityOwner { get; set; }

    public bool IsCity => Terrain == ConquestTerrain.City;

    /// <summary>
    /// 地形的视觉高度（相对海平面，数值约等于一个屏幕像素）。
    /// 用来做浮雕明暗、崖壁和投影；不参与寻路，只是美术参数。
    /// </summary>
    public int Elevation => Terrain switch
    {
        ConquestTerrain.Water => -10,
        ConquestTerrain.Swamp => -7,
        ConquestTerrain.Desert => -5,
        ConquestTerrain.Mud => -3,
        ConquestTerrain.Bridge => 2,
        ConquestTerrain.Plain => 4,
        ConquestTerrain.City => 6,
        ConquestTerrain.Forest => 8,
        ConquestTerrain.Hill => 22,
        _ => 52, // Mountain
    };

    /// <summary>进入这一格消耗的行动点；水域与山地不可通行。</summary>
    public int MoveCost => Terrain switch
    {
        ConquestTerrain.Plain => 1,
        ConquestTerrain.City => 1,
        ConquestTerrain.Bridge => 1,
        ConquestTerrain.Forest => 2,
        ConquestTerrain.Hill => 2,
        ConquestTerrain.Desert => 2,
        ConquestTerrain.Mud => 2,
        ConquestTerrain.Swamp => 3,
        _ => int.MaxValue,
    };

    /// <summary>驻守在该地形时获得的伤害减免。</summary>
    public float Defense => Terrain switch
    {
        ConquestTerrain.Forest => 0.2f,
        ConquestTerrain.Hill => 0.3f,
        ConquestTerrain.Swamp => 0.15f,
        ConquestTerrain.Mud => 0.05f,
        ConquestTerrain.Desert => 0.05f,
        ConquestTerrain.City => 0.35f,
        _ => 0f,
    };

    public string TerrainName => Terrain switch
    {
        ConquestTerrain.Plain => "平原",
        ConquestTerrain.Forest => "森林",
        ConquestTerrain.Hill => "丘陵",
        ConquestTerrain.Mountain => "山地",
        ConquestTerrain.Water => "海洋",
        ConquestTerrain.Swamp => "沼泽",
        ConquestTerrain.Mud => "泥地",
        ConquestTerrain.Desert => "沙漠",
        ConquestTerrain.Bridge => "桥梁",
        _ => "城市",
    };
}

/// <summary>一名作战单位。Moved / Attacked 每回合重置；攻击后视为行动结束。</summary>
public sealed class ConquestUnit
{
    public int Id { get; init; }

    public ConquestSide Side { get; init; }

    public ConquestUnitKind Kind { get; init; }

    public int Col { get; set; }

    public int Row { get; set; }

    public int Hp { get; set; }

    public bool Moved { get; set; }

    public bool Attacked { get; set; }

    public ConquestUnitType Type => ConquestUnitType.Of(Kind);

    public bool IsSpent => Moved && Attacked;
}

/// <summary>
/// 征服模式的纯逻辑层：六边形地图、回合、移动、战斗、城市与招募。
/// 不依赖渲染与输入，方便单元测试，也方便以后替换成战役 / 存档。
/// </summary>
public sealed class ConquestGame
{
    public const int Columns = 14;
    public const int Rows = 10;

    // 地形图：. 平原、f 森林、h 丘陵、m 山地、~ 海洋、s 沼泽、d 泥地、D 沙漠、B 桥梁、
    // C 城市、P / E 双方指挥部
    private static readonly string[] Layout =
    {
        "mmmf..DDDf....",
        "m.f..C.DDDC...",
        "..ff...hDDDD..",
        ".f...C.DDh....",
        "P..f.......E..",
        "..C...d...C...",
        "...ssdd....~~~",
        "..sssd...~B~~~",
        "..ss....~~~DD~",
        ".......~~~~DC~",
    };

    private static readonly (int Col, int Row)[] EvenRowNeighbors =
    {
        (1, 0), (-1, 0), (0, -1), (-1, -1), (0, 1), (-1, 1),
    };

    private static readonly (int Col, int Row)[] OddRowNeighbors =
    {
        (1, 0), (-1, 0), (1, -1), (0, -1), (1, 1), (0, 1),
    };

    private readonly ConquestCell[,] _cells = new ConquestCell[Columns, Rows];
    private readonly List<ConquestUnit> _units = new();
    private readonly List<string> _log = new();
    private readonly Random _rng = new(20261203);
    private int _nextUnitId = 1;

    public ConquestGame()
    {
        BuildMap();
        DeployStartingForces();
    }

    public IReadOnlyList<ConquestUnit> Units => _units;

    public IReadOnlyList<string> Log => _log;

    public ConquestSide Turn { get; private set; } = ConquestSide.Player;

    public int TurnNumber { get; private set; } = 1;

    public int PlayerMoney { get; private set; } = 420;

    public int EnemyMoney { get; private set; } = 420;

    public bool GameOver { get; private set; }

    public ConquestSide Winner { get; private set; }

    public ConquestCell Cell(int col, int row) => _cells[col, row];

    public static bool InBounds(int col, int row)
        => col >= 0 && col < Columns && row >= 0 && row < Rows;

    public static int RecruitCost(ConquestUnitKind kind) => ConquestUnitType.Of(kind).Cost;

    public ConquestUnit? UnitAt(int col, int row)
    {
        foreach (var unit in _units)
            if (unit.Col == col && unit.Row == row)
                return unit;

        return null;
    }

    /// <summary>
    /// 在地图上放一支部队。开局布景、AI 增援与测试都走这里，
    /// 以后做场景编辑器时也可以直接复用。
    /// </summary>
    public ConquestUnit SpawnUnit(ConquestSide side, ConquestUnitKind kind, int col, int row)
    {
        if (!InBounds(col, row))
            throw new ArgumentOutOfRangeException(nameof(col), "单位坐标超出地图");

        return AddUnit(side, kind, col, row);
    }

    public int CityCount(ConquestSide side)
    {
        var count = 0;
        for (var col = 0; col < Columns; col++)
            for (var row = 0; row < Rows; row++)
                if (_cells[col, row].IsCity && _cells[col, row].CityOwner == side)
                    count++;

        return count;
    }

    public int UnitCount(ConquestSide side) => _units.Count(unit => unit.Side == side);

    /// <summary>六边形距离（cube 坐标换算），用于射程与 AI 评估。</summary>
    public static int Distance(int colA, int rowA, int colB, int rowB)
    {
        var ax = colA - (rowA - (rowA & 1)) / 2;
        var az = rowA;
        var ay = -ax - az;

        var bx = colB - (rowB - (rowB & 1)) / 2;
        var bz = rowB;
        var by = -bx - bz;

        return Math.Max(Math.Abs(ax - bx), Math.Max(Math.Abs(ay - by), Math.Abs(az - bz)));
    }

    public IEnumerable<(int Col, int Row)> Neighbors(int col, int row)
    {
        var offsets = (row & 1) == 0 ? EvenRowNeighbors : OddRowNeighbors;
        foreach (var (dc, dr) in offsets)
        {
            var nc = col + dc;
            var nr = row + dr;
            if (InBounds(nc, nr))
                yield return (nc, nr);
        }
    }

    /// <summary>
    /// 单位本回合能走到的格子（不含出发格）。水域与山地不可进入，
    /// 敌方单位挡路；友军可以穿过但不能停在上面。
    /// </summary>
    public Dictionary<(int Col, int Row), int> Reachable(ConquestUnit unit)
    {
        var result = new Dictionary<(int Col, int Row), int>();
        if (unit.Moved || GameOver)
            return result;

        var start = (unit.Col, unit.Row);
        var cost = new Dictionary<(int Col, int Row), int> { [start] = 0 };
        var queue = new Queue<(int Col, int Row)>();
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var currentCost = cost[current];

            foreach (var next in Neighbors(current.Col, current.Row))
            {
                var cell = _cells[next.Col, next.Row];
                if (cell.MoveCost == int.MaxValue)
                    continue;

                var occupant = UnitAt(next.Col, next.Row);
                if (occupant is not null && occupant.Side != unit.Side)
                    continue;

                var nextCost = currentCost + cell.MoveCost;
                if (nextCost > unit.Type.Move)
                    continue;

                if (cost.TryGetValue(next, out var known) && known <= nextCost)
                    continue;

                cost[next] = nextCost;
                queue.Enqueue(next);
            }
        }

        foreach (var (position, value) in cost)
        {
            if (position == start)
                continue;

            if (UnitAt(position.Col, position.Row) is not null)
                continue;

            result[position] = value;
        }

        return result;
    }

    /// <summary>
    /// 找一条从单位当前格走到目标格的最短路径（含起点），用来做逐格移动动画。
    /// 通行规则与 <see cref="Reachable"/> 完全一致；走不到时返回空列表。
    /// </summary>
    public List<(int Col, int Row)> FindPath(ConquestUnit unit, int col, int row)
    {
        var path = new List<(int Col, int Row)>();
        if (GameOver || unit.Moved || !InBounds(col, row))
            return path;

        var start = (unit.Col, unit.Row);
        var goal = (col, row);
        if (start == goal || _cells[col, row].MoveCost == int.MaxValue || UnitAt(col, row) is not null)
            return path;

        var cost = new Dictionary<(int Col, int Row), int> { [start] = 0 };
        var cameFrom = new Dictionary<(int Col, int Row), (int Col, int Row)>();
        var queue = new Queue<(int Col, int Row)>();
        queue.Enqueue(start);

        var found = false;
        while (queue.Count > 0 && !found)
        {
            var current = queue.Dequeue();
            var currentCost = cost[current];

            foreach (var next in Neighbors(current.Col, current.Row))
            {
                var cell = _cells[next.Col, next.Row];
                if (cell.MoveCost == int.MaxValue)
                    continue;

                var occupant = UnitAt(next.Col, next.Row);
                if (occupant is not null && (occupant.Side != unit.Side || next == goal))
                    continue;

                var nextCost = currentCost + cell.MoveCost;
                if (nextCost > unit.Type.Move)
                    continue;

                if (cost.TryGetValue(next, out var known) && known <= nextCost)
                    continue;

                cost[next] = nextCost;
                cameFrom[next] = current;

                if (next == goal)
                {
                    found = true;
                    break;
                }

                queue.Enqueue(next);
            }
        }

        if (!found)
            return path;

        var cursor = goal;
        path.Add(cursor);
        while (cursor != start)
        {
            cursor = cameFrom[cursor];
            path.Add(cursor);
        }

        path.Reverse();
        return path;
    }

    /// <summary>当前单位可以攻击的敌方单位。</summary>
    public List<ConquestUnit> AttackTargets(ConquestUnit unit)
    {
        var targets = new List<ConquestUnit>();
        if (unit.Attacked || GameOver)
            return targets;

        foreach (var other in _units)
        {
            if (other.Side == unit.Side)
                continue;

            if (CanAttack(unit, other))
                targets.Add(other);
        }

        return targets;
    }

    public bool CanAttack(ConquestUnit attacker, ConquestUnit defender)
    {
        if (GameOver || attacker.Attacked || attacker.Side == defender.Side)
            return false;

        var distance = Distance(attacker.Col, attacker.Row, defender.Col, defender.Row);
        return distance >= attacker.Type.MinRange && distance <= attacker.Type.MaxRange;
    }

    /// <summary>把单位移动到可达格；落在敌方 / 中立城市上会直接占领。</summary>
    public bool MoveUnit(ConquestUnit unit, int col, int row)
    {
        if (GameOver)
            return false;

        if (!Reachable(unit).TryGetValue((col, row), out _))
            return false;

        unit.Col = col;
        unit.Row = row;
        unit.Moved = true;

        var cell = _cells[col, row];
        if (cell.IsCity && cell.CityOwner != unit.Side)
        {
            cell.CityOwner = unit.Side;
            AddLog($"{TypeName(unit)} 占领了城市");
            CheckVictory();
        }

        return true;
    }

    /// <summary>攻击一次。守方若存活且射程够得着，会反击一半伤害。</summary>
    public bool AttackUnit(ConquestUnit attacker, ConquestUnit defender)
    {
        if (!CanAttack(attacker, defender))
            return false;

        var damage = RollDamage(attacker, defender);
        defender.Hp -= damage;
        attacker.Moved = true;
        attacker.Attacked = true;

        AddLog($"{TypeName(attacker)} 攻击 {TypeName(defender)}，造成 {damage} 伤害");

        if (defender.Hp <= 0)
        {
            AddLog($"{TypeName(defender)} 被消灭");
            RemoveDead();
            CheckVictory();
            return true;
        }

        var distance = Distance(attacker.Col, attacker.Row, defender.Col, defender.Row);
        if (distance >= defender.Type.MinRange && distance <= defender.Type.MaxRange)
        {
            var counter = Math.Max(4, (int)(RollDamage(defender, attacker) * 0.5f));
            attacker.Hp -= counter;
            AddLog($"{TypeName(defender)} 反击，造成 {counter} 伤害");

            if (attacker.Hp <= 0)
            {
                AddLog($"{TypeName(attacker)} 在反击中被消灭");
                RemoveDead();
            }
        }

        CheckVictory();
        return true;
    }

    /// <summary>玩家点击“结束回合”：结算敌方收入并进入 AI 行动阶段。</summary>
    public void BeginEnemyTurn()
    {
        if (GameOver)
            return;

        Turn = ConquestSide.Enemy;
        GrantIncome(ConquestSide.Enemy);
        ResetActions(ConquestSide.Enemy);
        AiRecruit();
        AddLog("敌方回合");
    }

    /// <summary>AI 每调用一次执行一个单位的行动；没有可行动单位时返回 false。</summary>
    public bool AiStep()
    {
        if (GameOver)
            return false;

        ConquestUnit? unit = null;
        foreach (var candidate in _units)
        {
            if (candidate.Side == ConquestSide.Enemy && !candidate.IsSpent)
            {
                unit = candidate;
                break;
            }
        }

        if (unit is null)
            return false;

        ConquestUnit? target = null;
        var bestTargetDistance = int.MaxValue;
        foreach (var candidate in _units)
        {
            if (candidate.Side != ConquestSide.Player)
                continue;

            var distance = Distance(unit.Col, unit.Row, candidate.Col, candidate.Row);
            if (distance < bestTargetDistance)
            {
                bestTargetDistance = distance;
                target = candidate;
            }
        }

        if (target is not null && CanAttack(unit, target))
        {
            AttackUnit(unit, target);
            MarkSpent(unit);
            return true;
        }

        var reachable = Reachable(unit);
        var bestScore = int.MaxValue;
        var best = (unit.Col, unit.Row);

        foreach (var (position, _) in reachable)
        {
            var score = 0;
            if (target is not null)
            {
                var distance = Distance(position.Col, position.Row, target.Col, target.Row);
                score = distance * 10;
                if (distance >= unit.Type.MinRange && distance <= unit.Type.MaxRange)
                    score -= 7;
            }
            else
            {
                score = NearestPlayerCityDistance(position.Col, position.Row) * 10;
            }

            var cell = _cells[position.Col, position.Row];
            if (cell.IsCity && cell.CityOwner != ConquestSide.Enemy)
                score -= 5;

            if (score < bestScore)
            {
                bestScore = score;
                best = position;
            }
        }

        if (best != (unit.Col, unit.Row))
            MoveUnit(unit, best.Col, best.Row);

        if (target is not null && _units.Contains(target) && CanAttack(unit, target))
            AttackUnit(unit, target);

        // 已经移动过或攻击过：无论有没有真正接火，这个单位本回合都算行动完毕，
        // 避免 AI 在同一回合里反复评估同一个单位造成卡死。
        MarkSpent(unit);
        return true;
    }

    /// <summary>AI 行动结束，进入下一回合。</summary>
    public void BeginPlayerTurn()
    {
        if (GameOver)
            return;

        TurnNumber++;
        Turn = ConquestSide.Player;
        GrantIncome(ConquestSide.Player);
        ResetActions(ConquestSide.Player);
        AddLog($"第 {TurnNumber} 回合");
    }

    /// <summary>玩家在有城市的格子上招募一支部队。</summary>
    public bool TryRecruit(ConquestUnitKind kind)
    {
        if (GameOver || Turn != ConquestSide.Player)
            return false;

        var type = ConquestUnitType.Of(kind);
        if (PlayerMoney < type.Cost)
        {
            AddLog("资金不足，无法招募");
            return false;
        }

        var spot = FindSpawnCell(ConquestSide.Player);
        if (spot is null)
        {
            AddLog("没有空闲的出兵城市");
            return false;
        }

        PlayerMoney -= type.Cost;
        AddUnit(ConquestSide.Player, kind, spot.Value.Col, spot.Value.Row);
        AddLog($"招募了{type.Name}（${type.Cost}）");
        return true;
    }

    private void BuildMap()
    {
        for (var row = 0; row < Rows; row++)
        {
            var line = Layout[row];
            for (var col = 0; col < Columns; col++)
            {
                var symbol = col < line.Length ? line[col] : '.';
                _cells[col, row] = new ConquestCell(symbol switch
                {
                    'f' => ConquestTerrain.Forest,
                    'h' => ConquestTerrain.Hill,
                    'm' => ConquestTerrain.Mountain,
                    '~' => ConquestTerrain.Water,
                    's' => ConquestTerrain.Swamp,
                    'd' => ConquestTerrain.Mud,
                    'D' => ConquestTerrain.Desert,
                    'B' => ConquestTerrain.Bridge,
                    'C' or 'P' or 'E' => ConquestTerrain.City,
                    _ => ConquestTerrain.Plain,
                });

                if (symbol is 'P' or 'E' or 'C')
                {
                    _cells[col, row].CityOwner = symbol switch
                    {
                        'P' => ConquestSide.Player,
                        'E' => ConquestSide.Enemy,
                        _ => ConquestSide.None,
                    };
                }
            }
        }

        // 双方各多两座城市；中央的 (5,3) 留作争夺点
        _cells[5, 1].CityOwner = ConquestSide.Player;
        _cells[2, 5].CityOwner = ConquestSide.Player;
        _cells[10, 1].CityOwner = ConquestSide.Enemy;
        _cells[10, 5].CityOwner = ConquestSide.Enemy;
    }

    private void DeployStartingForces()
    {
        AddUnit(ConquestSide.Player, ConquestUnitKind.Infantry, 0, 3);
        AddUnit(ConquestSide.Player, ConquestUnitKind.Infantry, 1, 4);
        AddUnit(ConquestSide.Player, ConquestUnitKind.Tank, 0, 5);
        AddUnit(ConquestSide.Player, ConquestUnitKind.Artillery, 1, 5);

        AddUnit(ConquestSide.Enemy, ConquestUnitKind.Infantry, 13, 3);
        AddUnit(ConquestSide.Enemy, ConquestUnitKind.Infantry, 12, 4);
        AddUnit(ConquestSide.Enemy, ConquestUnitKind.Tank, 13, 5);
        AddUnit(ConquestSide.Enemy, ConquestUnitKind.Artillery, 12, 5);

        AddLog("第 1 回合 · 夺取城市，消灭敌军");
    }

    private ConquestUnit AddUnit(ConquestSide side, ConquestUnitKind kind, int col, int row)
    {
        var type = ConquestUnitType.Of(kind);
        var unit = new ConquestUnit
        {
            Id = _nextUnitId++,
            Side = side,
            Kind = kind,
            Col = col,
            Row = row,
            Hp = type.Hp,
        };

        _units.Add(unit);
        return unit;
    }

    private void AiRecruit()
    {
        if (EnemyMoney >= 220 && TrySpawnEnemy(ConquestUnitKind.Tank))
            return;

        if (EnemyMoney >= 100)
            TrySpawnEnemy(ConquestUnitKind.Infantry);
    }

    private bool TrySpawnEnemy(ConquestUnitKind kind)
    {
        var type = ConquestUnitType.Of(kind);
        if (EnemyMoney < type.Cost)
            return false;

        var spot = FindSpawnCell(ConquestSide.Enemy);
        if (spot is null)
            return false;

        EnemyMoney -= type.Cost;
        AddUnit(ConquestSide.Enemy, kind, spot.Value.Col, spot.Value.Row);
        AddLog($"敌方招募了{type.Name}");
        return true;
    }

    private (int Col, int Row)? FindSpawnCell(ConquestSide side)
    {
        for (var col = 0; col < Columns; col++)
        {
            for (var row = 0; row < Rows; row++)
            {
                var cell = _cells[col, row];
                if (cell.IsCity && cell.CityOwner == side && UnitAt(col, row) is null)
                    return (col, row);
            }
        }

        // 所有城市都被占着时，退而求其次，找一个贴着己方城市的空地
        for (var col = 0; col < Columns; col++)
        {
            for (var row = 0; row < Rows; row++)
            {
                var cell = _cells[col, row];
                if (!cell.IsCity || cell.CityOwner != side)
                    continue;

                foreach (var next in Neighbors(col, row))
                {
                    if (_cells[next.Col, next.Row].MoveCost == int.MaxValue)
                        continue;
                    if (UnitAt(next.Col, next.Row) is not null)
                        continue;

                    return next;
                }
            }
        }

        return null;
    }

    private void GrantIncome(ConquestSide side)
    {
        var income = 0;
        for (var col = 0; col < Columns; col++)
        {
            for (var row = 0; row < Rows; row++)
            {
                var cell = _cells[col, row];
                if (cell.IsCity && cell.CityOwner == side)
                    income += 30;
            }
        }

        if (side == ConquestSide.Player)
            PlayerMoney += income;
        else
            EnemyMoney += income;

        if (income > 0)
            AddLog($"{(side == ConquestSide.Player ? "我方" : "敌方")}获得 ${income} 收入");
    }

    private void ResetActions(ConquestSide side)
    {
        foreach (var unit in _units)
            if (unit.Side == side)
            {
                unit.Moved = false;
                unit.Attacked = false;
            }
    }

    private void MarkSpent(ConquestUnit unit)
    {
        var current = _units.FirstOrDefault(candidate => candidate.Id == unit.Id);
        if (current is null)
            return;

        current.Moved = true;
        current.Attacked = true;
    }

    private int RollDamage(ConquestUnit attacker, ConquestUnit defender)
    {
        var modifier = attacker.Kind switch
        {
            ConquestUnitKind.Tank when defender.Kind == ConquestUnitKind.Infantry => 1.3f,
            ConquestUnitKind.Infantry when defender.Kind == ConquestUnitKind.Tank => 0.75f,
            _ => 1f,
        };

        var defense = _cells[defender.Col, defender.Row].Defense;
        var roll = 0.9f + (float)_rng.NextDouble() * 0.2f;
        return Math.Max(6, (int)MathF.Round(attacker.Type.Attack * modifier * roll * (1f - defense)));
    }

    private int NearestPlayerCityDistance(int col, int row)
    {
        var best = 99;
        for (var x = 0; x < Columns; x++)
            for (var y = 0; y < Rows; y++)
                if (_cells[x, y].IsCity && _cells[x, y].CityOwner == ConquestSide.Player)
                    best = Math.Min(best, Distance(col, row, x, y));

        return best;
    }

    private void RemoveDead() => _units.RemoveAll(unit => unit.Hp <= 0);

    private void CheckVictory()
    {
        if (GameOver)
            return;

        var playerAlive = _units.Any(unit => unit.Side == ConquestSide.Player) || CityCount(ConquestSide.Player) > 0;
        var enemyAlive = _units.Any(unit => unit.Side == ConquestSide.Enemy) || CityCount(ConquestSide.Enemy) > 0;

        if (!enemyAlive)
        {
            GameOver = true;
            Winner = ConquestSide.Player;
            AddLog("敌方已被全歼，你赢得了这场征服！");
        }
        else if (!playerAlive)
        {
            GameOver = true;
            Winner = ConquestSide.Enemy;
            AddLog("我方全灭，征服失败");
        }
    }

    private static string TypeName(ConquestUnit unit)
        => $"{(unit.Side == ConquestSide.Player ? "我方" : "敌方")}{unit.Type.Name}";

    private void AddLog(string message)
    {
        _log.Add(message);
        if (_log.Count > 40)
            _log.RemoveAt(0);
    }
}
