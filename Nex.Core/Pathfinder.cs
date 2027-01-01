using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>
/// 网格寻路（A*）。支持 8 方向移动，禁止斜切建筑拐角，
/// 通行判定完全交给 GameWorld，不涉及任何渲染逻辑。
/// </summary>
public sealed partial class Pathfinder
{
    private const float Diagonal = 1.4142135f;

    /// <summary>
    /// 走过「已经有单位站着」的格子的附加代价。只是软代价（不禁止通行）：
    /// 路线能绕开同伴就绕开，绕不开时仍会从旁边挤过去，不会因为前方站了人就彻底找不到路。
    /// </summary>
    private const float OccupiedCellPenalty = 4f;

    private static readonly int[] DirX = { 1, -1, 0, 0, 1, 1, -1, -1 };
    private static readonly int[] DirY = { 0, 0, 1, -1, 1, -1, 1, -1 };

    private readonly GameWorld _world;
#if NEX_BETA
    internal bool IsWaterTargetCell(float x,float y) => _world.IsWaterTargetCell(x,y);
#endif

    /// <summary>网格分辨率：1=大格（载具/建筑），2=2×2 小格（步兵专用）。</summary>
    private readonly int _resolution;

    private readonly int _width;
    private readonly int _height;
    private float[] _cost;
    private int[] _parent;
    // 正数为已入队，负数为已展开。新一轮 A* 不必清空整张地图。
    private int[] _seen;
    private int _search;
    // 同一批指令的地形、建筑、占格一致。新指令（包括平滑）重新采集。
    private readonly int[] _walkable;
    private int _batch;
    private int _clearance;
    private bool _terrainOnly;

    /// <summary>「到队形区域」的距离场，由一次多源 Dijkstra 算出，作为 A* 的可采纳启发式。</summary>
    private float[] _hint;
    private int[] _next;

    private readonly PriorityQueue<int, float> _open = new();

#if NEX_BETA
    private long _barrierRequest = -1, _barrierBuilt = -1;
    private int _barrierBridges, _routeBridges;
    private int[]? _regions;

    // 只在同一份占格上遇到昂贵的失败搜索后才建表。忽略水深、坡度、建筑等限制，
    // 得到的是实际可达区域的超集。斜走必须两侧可通行，所以四邻接不会误拒合法斜步。
    private bool Disconnected(int start, int goal)
    {
        if (_barrierRequest != _world.VehicleBarrierRevision) return false;
        if (_barrierBuilt != _barrierRequest || _barrierBridges != _world.BridgeVersion)
        {
            _regions ??= new int[_width * _height];
            for (int y = 0, k = 0; y < _height; y++)
            for (int x = 0; x < _width; x++, k++)
                // A wall in one plane may be open in the other. This cache is
                // shared across profiles, so only mark barriers common to both.
                _regions[k] = (_world.TerrainAt(x, y) == TerrainType.Rock ||
                    _world.HasInfantryInBigCell(x, y)) &&
                    (_world.BridgeVersion == 0 || _world.BridgeAt(x, y) == null) ? -1 : 0;
            _barrierBridges = _world.BridgeVersion;
            LabelRegions(_regions, _width);
            _barrierBuilt = _barrierRequest;
        }
        // Search 允许从障碍里走出去，不允许把受阻起点判成孤岛。
        return _regions![start] > 0 && _regions[goal] > 0 && _regions[start] != _regions[goal];
    }
#endif

    /// <summary>
    /// 本次寻路是否允许穿过树木/碎石。由重型单位的调用方置位：
    /// 它们能把这些装饰障碍压平，寻路时就不该绕路。
    /// </summary>
    private bool _crushDecorations;

    /// <summary>本次寻路是否允许越过水面（悬浮单位）。</summary>
    private bool _crossWater;

    /// <summary>本次寻路是否只能走水面（船只，Naval=yes）。</summary>
    private bool _waterOnly;

    /// <summary>可通行判定：带上本次寻路的「能不能压平装饰障碍 / 能不能过水面 / 是不是只能走水面」。</summary>
    private bool IsWalkable(int x, int y) =>
        IsInsideGrid(x, y) && IsWalkableAt(x, y, y * _width + x);

    // 已知格坐标和下标有效的搜索边不再做第二次边检。
    private bool IsWalkableAt(int x, int y, int index)
    {
        var state = _walkable[index];
        if (state == _batch || state == -_batch)
            return state > 0;
        var ok = CheckWalkable(x, y);
        _walkable[index] = ok ? _batch : -_batch;
        return ok;
    }

#if NEX_BETA
    private MarineAccess? _access;
    // 局部禁入圆随寻路请求一起设置。A*、折线合并、临时绕障和转弯检查共用同一约束。
    private float _avoidX, _avoidY, _avoidRadiusSquared;
    internal void UseMover(Unit u)
    {
        _access=GameWorld.AccessOf(u);
        _startsBelow=u.BelowSpan!=null;
        _avoidRadiusSquared=0;
        if (u.ApproachObstacle is not { } area) return;
        (_avoidX,_avoidY,float radius)=area;
        // 从圈内收到命令时只准向外离开，不能把起点封死。
        float dx=CellCenter(ToGrid(u.X))-_avoidX, dy=CellCenter(ToGrid(u.Y))-_avoidY;
        _avoidRadiusSquared=Math.Min(radius*radius,dx*dx+dy*dy);
    }
    internal float SpeedHere(Unit u) => _world.SurfaceSpeed(u);
    private MarineAccess Profile => _access ?? (_crossWater ? MarineAccess.Hover :
        _waterOnly ? MarineAccess.Ship : _resolution==2 ? MarineAccess.Foot : MarineAccess.Track);
    private bool Underpass => _world.BridgeVersion != 0 && GameWorld.UsesUnderpass(Profile);

    private float TravelCost(int x,int y)
    {
        if (_world.Sea is not {} sea) return 1f;
        if (_world.BridgeVersion != 0 && !Underpass &&
            _world.BridgeAt(MapCell(x), MapCell(y)) is { Intact: true }) return 1f;
        float speed=sea.Speed(MapCell(x),MapCell(y),Profile);
        return speed>0 ? 1f/speed : float.PositiveInfinity;
    }
#else
    private const bool Underpass = false;
#endif
    private bool OpenCell(int x,int y)
    {
#if NEX_BETA
        return _world.SurfaceCell(x, y, _crushDecorations, _crossWater, _waterOnly, Profile);
#else
        return _world.IsPassable(x,y,_crushDecorations,_crossWater,_waterOnly);
#endif
    }

    // 大格与步兵小格是常用分辨率，其他网格仍支持任意正整数倍率。
    private int MapCell(int grid) => _resolution switch
    {
        1 => grid,
        2 => grid / 2,
        _ => grid / _resolution
    };

    private bool CanStepOnMap(int x, int y, int nx, int ny) =>
#if NEX_BETA
        _world.BridgeVersion == 0 &&
#endif
        _world.TileLevels is null || _world.CanStep(MapCell(x), MapCell(y), MapCell(nx), MapCell(ny), Underpass);

    private bool CheckWalkable(int x, int y)
    {
#if NEX_BETA
        if (_avoidRadiusSquared > 0)
        {
            float dx=CellCenter(x)-_avoidX, dy=CellCenter(y)-_avoidY;
            if (dx*dx+dy*dy < _avoidRadiusSquared) return false;
        }
#endif
        var bigX = MapCell(x);
        var bigY = MapCell(y);
        if (!OpenCell(bigX,bigY))
            return false;

        // 小格模式：大格里有地面载具时步兵不能走进去——载具会直接从他们身上压过去
        if (_resolution > 1)
            return _terrainOnly || !_world.RouteVehicleAt(bigX, bigY);

        // 大格模式（载具/船只）：只要这格里有步兵，整格都不可通行，
        // 车体不会从站了人的格子里挤过去，也不会把步兵压在车下
        if (!_terrainOnly && _world.RouteInfantryAt(bigX, bigY, Underpass))
            return false;

        // 宽车在格心需要两侧的净空。长而窄的车仍可纵向通过窄路。
        if (_clearance > 0)
            for (int dy = -_clearance; dy <= _clearance; dy++)
                for (int dx = -_clearance; dx <= _clearance; dx++)
                    if (
#if NEX_BETA
                        !(_driveBelow && _world.SideClearance(x,y,x+dx,y+dy,_crushDecorations)) &&
#endif
                        (!OpenCell(x+dx,y+dy) || !_world.CanStep(x, y, x + dx, y + dy, Underpass)))
                        return false;
        return true;
    }

    /// <summary>网格是否在地图内：网格比世界大格多 resolution 倍。</summary>
    private bool IsInsideGrid(int x, int y) => x >= 0 && y >= 0 && x < _width && y < _height;

    /// <summary>网格格心对应的单位坐标：大格 +0.5，小格 +0.25 / +0.75。</summary>
    private float CellCenter(int gridCoord) => (gridCoord + 0.5f) / _resolution;

    /// <summary>单位坐标换算到本寻路网格的格子下标。</summary>
    private int ToGrid(float worldCoord) => (int)MathF.Floor(worldCoord * _resolution);

    /// <summary>
    /// 本网格里某个格子是否已有单位站着：
    /// 载具网格避让地面载具，步兵小格的通行和最终站位分开判断。
    /// </summary>
    private bool IsCellOccupied(int x, int y, bool below = false)
    {
        if (_resolution == 1)
            return _world.RouteVehicleAt(x, y, below || Underpass);

#if NEX_BETA
        // 小格只分配停靠位置。步兵在途中互穿，不阻挡 A*、共享距离场或视线简化。
        return false;
#else
        return _world.HasInfantryAtSubCell(x, y);
#endif
    }

#if NEX_BETA
    // 所有合法斜步的两个正交格都可走。忽略坡度和同类车的占位后，
    // 四连通区域一定包含真实可达集合。只排除确实不相连的终点，不用它选路。
    private static void LabelRegions(int[] cells, int width)
    {
        int[] queue = System.Buffers.ArrayPool<int>.Shared.Rent(cells.Length);
        try
        {
            int region = 0, tail = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] != 0) continue;
                region++;
                tail = 0;
                Visit(i);
                for (int head = 0; head < tail; head++)
                {
                    int p = queue[head], x = p % width;
                    if (x > 0) Visit(p - 1);
                    if (x + 1 < width) Visit(p + 1);
                    if (p >= width) Visit(p - width);
                    if (p + width < cells.Length) Visit(p + width);
                }
            }
            void Visit(int i)
            {
                if (cells[i] != 0) return;
                cells[i] = region;
                queue[tail++] = i;
            }
        }
        finally { System.Buffers.ArrayPool<int>.Shared.Return(queue); }
    }

    internal sealed class RouteRegions
    {
        private int[] _cells = [];
        private Unit? _mover;
        private int _count;
        private bool _ready;
        internal void Reset() { _mover = null; _count = 0; _ready = false; }
        internal void Consider(Unit u, int count)
        {
            if (count <= _count) return;
            _mover = u;
            _count = count;
        }

        internal void Build(Pathfinder finder, int threshold)
        {
            if (_mover is not { } u || _count < threshold) return;
            finder.UseMover(u);
            // 连通区供整批请求共享，不能包含单个移动者的局部禁入区。
            finder._avoidRadiusSquared = 0;
            finder.SetMoveProfile(u.CanCrushDecorations, u.IsHovering, u.IsNaval, u.PathClearance);
            int w = finder._world.Width, h = finder._world.Height, grid = finder._resolution;
            if (_cells.Length != w * h) _cells = new int[w * h];
            // 步兵的四个小格共享同一大格通行性，停靠预约不阻挡途中通行。
            for (int y = 0, k = 0; y < h; y++)
            for (int x = 0; x < w; x++, k++)
                _cells[k] = finder.CheckWalkable(x * grid, y * grid) ? 0 : -1;
            LabelRegions(_cells, w);
            _ready = true;
        }

        internal bool Matches(Unit u) => _ready && _mover is { } m &&
            m.CanCrushDecorations == u.CanCrushDecorations && m.IsHovering == u.IsHovering &&
            m.IsNaval == u.IsNaval && m.PathClearance == u.PathClearance &&
            GameWorld.AccessOf(m) == GameWorld.AccessOf(u);

        internal bool Disconnected(int sx, int sy, int gx, int gy, int width)
        {
            int start = _cells[sy * width + sx], goal = _cells[gy * width + gx];
            return start > 0 && goal > 0 && start != goal;
        }
    }

    private long _routeBatch;

    // 仅供 GameWorld 的只读批次调用。相同网格、移动配置和时间段才共享逐格通行缓存。
    // A* 的开放表、代价、父节点及豁免格仍按请求独立处理。
    internal List<(int X, int Y)>? FindRoute(Unit unit, int goalX, int goalY,
        IReadOnlyList<(int X, int Y)>? exempt, bool smooth, long batch, RouteRegions? regions = null,
        List<(int X, int Y)>? buffer = null)
    {
        if (_routeBatch != batch || batch == 0 || _routeBridges != _world.BridgeVersion ||
            _avoidRadiusSquared > 0 || unit.ApproachObstacle != null ||
            _access != GameWorld.AccessOf(unit) ||
            _crushDecorations != unit.CanCrushDecorations || _crossWater != unit.IsHovering ||
            _waterOnly != unit.IsNaval || _clearance != unit.PathClearance)
        {
            UseMover(unit);
            SetMoveProfile(unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
            _routeBatch = batch;
            _routeBridges = _world.BridgeVersion;
        }

        _startsBelow=unit.BelowSpan!=null;
        int x = ToGrid(unit.X), y = ToGrid(unit.Y);
        if (regions?.Matches(unit) != true || _driveBelow) regions = null;
        buffer?.Clear();
        var cells = Search(x, y, goalX, goalY, false, true, exempt, regions, buffer: buffer);
        bool avoid = cells != null;
        // Beta 二倍网格的 IsCellOccupied 恒为 false，硬、软搜索的邻居和代价相同。
        if (cells == null && _resolution == 1)
            cells = Search(x, y, goalX, goalY, false, regions: regions, probeSoftGoal: true, buffer: buffer);
        return smooth && cells is { Count: > 0 }
            ? SmoothCurrent(unit.X, unit.Y, cells, avoid, exempt, inPlace: true)
            : cells;
    }
#endif

    /// <summary>记录本次寻路的通行约束，公开入口各自重新采集。</summary>
    private void SetMoveProfile(bool canCrushDecorations, bool canCrossWater, bool waterOnly, int clearance)
    {
#if NEX_BETA
        _routeBatch = 0;
#endif
        NextStamp(ref _batch, _walkable);
        _terrainOnly = false;
        _clearance = Math.Clamp(clearance, 0, Math.Max(_width, _height));
        _crushDecorations = canCrushDecorations;
        _crossWater = canCrossWater;
        _waterOnly = waterOnly;
#if NEX_BETA
        PrepareGroundNodes();
#endif
    }

    private static void NextStamp(ref int stamp, int[] table)
    {
        if (stamp == int.MaxValue)
        {
            Array.Clear(table);
            stamp = 0;
        }
        stamp++;
    }

    public Pathfinder(GameWorld world, int resolution = 1)
    {
        _world = world;
        _resolution = Math.Max(1, resolution);
        _width = world.Width * _resolution;
        _height = world.Height * _resolution;

        var count = _width * _height;
        _cost = new float[count];
        _parent = new int[count];
        _seen = new int[count];
        _walkable = new int[count];
        _hint = new float[count];
        _next = new int[count];
    }

    /// <summary>
    /// 求从起点格到终点格的路径。返回的格子不含起点；已经在终点时返回空列表；
    /// 完全不可达时返回 null。
    /// </summary>
    public List<(int X, int Y)>? FindPath(int startX, int startY, int goalX, int goalY,
        bool canCrushDecorations = false, bool canCrossWater = false, bool waterOnly = false, int clearance = 0)
    {
        SetMoveProfile(canCrushDecorations, canCrossWater, waterOnly, clearance);
        return Search(startX, startY, goalX, goalY, false);
    }

    /// <summary>
    /// 硬避让同伴的寻路：把「已经有单位站着」的格子当成不可通行，用来绕开挡路的单位。
    /// exempt 是自身占地盖到的格子——那些格是自己站着的地方，不能当障碍把自己封死；
    /// 终点格也允许落在别人身上。完全被围住时返回 null，由调用方退回软代价寻路或先侧移。
    /// </summary>
    public List<(int X, int Y)>? FindPathAroundUnits(int startX, int startY, int goalX, int goalY,
        IReadOnlyList<(int X, int Y)>? exempt = null, bool canCrushDecorations = false,
        bool canCrossWater = false, bool waterOnly = false, int clearance = 0)
    {
        SetMoveProfile(canCrushDecorations, canCrossWater, waterOnly, clearance);
        return Search(startX, startY, goalX, goalY, false, true, exempt);
    }

    /// <summary>
    /// 群体寻路至少有这么多单位，才值得先铺一次整图距离场。
    /// 距离场是整张网格的 Dijkstra（步兵网格是 2×2 小格，格子数是四倍），
    /// 150×150 的地图上铺一次约 20 毫秒；两三个单位时它的开销远大于各自跑一次 A*，
    /// 表现就是点一下指令卡一下。实测约 16 个单位以上距离场才开始比逐个 A* 划算。
    /// </summary>
    internal const int SharedFieldUnitThreshold = 16;

    /// <summary>
    /// 群体队形移动：每个单位去自己独占的槽位，目标互不重复，队伍才能真正铺开。
    /// 单位多时先用一次多源 Dijkstra 算出「到队形区域」的距离场，再把它当成可采纳启发式逐个寻路：
    /// 每个单位的搜索都被直接引向队形方向，不会各自从零铺开整张地图。
    /// 返回数组与 starts / goals 一一对应；不可达时为 null。
    /// </summary>
    public List<(int X, int Y)>?[] FindSlottedPaths(
        IReadOnlyList<(int X, int Y)> starts,
        IReadOnlyList<(int X, int Y)> goals, bool canCrushDecorations = false,
        bool canCrossWater = false, bool waterOnly = false, int clearance = 0)
    {
        SetMoveProfile(canCrushDecorations, canCrossWater, waterOnly, clearance);
        var paths = new List<(int X, int Y)>?[starts.Count];
        if (starts.Count == 0 || goals.Count == 0)
            return paths;

        var useSharedField = starts.Count >= SharedFieldUnitThreshold;
        if (useSharedField)
            BuildGoalDistances(goals);

        var count = Math.Min(starts.Count, goals.Count);
        for (var i = 0; i < count; i++)
        {
            if (count >= 64 && _resolution == 1)
                paths[i] = TrySharedDetour(starts[i], goals[i]);
            paths[i] ??= Search(starts[i].X, starts[i].Y, goals[i].X, goals[i].Y, useSharedField);
        }

        return paths;
    }

    // 大编队远距离绕障才共享前段，开阔地保持各走各的直路。后段单独寻路到指定槽位。
    // 若总成本超过下界的 115%，或两段相接需要折返，就回到完整 A*。
    private List<(int X, int Y)>? TrySharedDetour((int X, int Y) start, (int X, int Y) goal)
    {
#if NEX_BETA
        // A shared prefix may end inside a second surface. The full A* below
        // keeps its node identity and still uses the shared reverse distances.
        if (_driveBelow) return null;
#endif
        if (!IsWalkable(start.X, start.Y) || !IsWalkable(goal.X, goal.Y))
            return null;
        var source = start.Y * _width + start.X;
        var lower = _hint[source];
        if (lower == float.MaxValue || lower < 48f
            || lower < 1.15f * Heuristic(start.X, start.Y, goal.X, goal.Y))
            return null;

        var split = source;
        while (_hint[split] > lower * 0.25f)
            split = _next[split];
        var tail = Search(split % _width, split / _width, goal.X, goal.Y, true);
        if (tail is null || lower - _hint[split] + (tail.Count == 0 ? 0 : _cost[goal.Y * _width + goal.X]) > lower * 1.15f)
            return null;

        var path = new List<(int X, int Y)>();
        for (var node = source; node != split;)
        {
            if (_seen[node] == -_search && tail.Contains((node % _width, node / _width)))
                return null;
            node = _next[node];
            path.Add(PositionOf(node));
        }
        path.AddRange(tail);
        return path;
    }

    /// <summary>
    /// 追击同一目标的一群单位：反向搜索一次，每个单位沿下一跳表直接取路。
    /// 几十个单位追同一个敌人时，不必各自从零铺开整张地图。
    /// 返回数组与 starts 一一对应；不可达时为 null。
    /// </summary>
    public List<(int X, int Y)>?[] FindPathsToSharedGoal(
        IReadOnlyList<(int X, int Y)> starts, int goalX, int goalY, bool canCrushDecorations = false,
        bool canCrossWater = false, bool waterOnly = false, int clearance = 0)
    {
        SetMoveProfile(canCrushDecorations, canCrossWater, waterOnly, clearance);
        var paths = new List<(int X, int Y)>?[starts.Count];
        if (starts.Count == 0)
            return paths;

        var useSharedField = starts.Count >= SharedFieldUnitThreshold;
        if (useSharedField)
        {
            goalX = Math.Clamp(goalX, 0, _width - 1);
            goalY = Math.Clamp(goalY, 0, _height - 1);
            // 目标格不可通行时，距离场以最近的空地格为源；Search 对目标也做同样的回退
            var anchor = IsWalkable(goalX, goalY)
                ? (goalX, goalY)
                : FindNearestPassable(goalX, goalY, 6);
            if (anchor is null)
                return paths;

            BuildGoalDistances(new[] { anchor.Value });
            var goal = anchor.Value.Item2 * _width + anchor.Value.Item1;
            // 先取完所有路径。被堵在不可通行起点的单位稍后单独 A*，避免覆盖下一跳表。
            for (var i = 0; i < starts.Count; i++)
            {
                var (x, y) = starts[i];
                if (!IsWalkable(x, y))
                    continue;
#if NEX_BETA
                var node = StartNode(x,y);
#else
                var node = y * _width + x;
#endif
                if (_hint[node] == float.MaxValue)
                    continue;
                var path = new List<(int X, int Y)>();
                while (node != goal)
                {
                    node = _next[node];
                    path.Add(PositionOf(node));
                }
                paths[i] = path;
            }
            for (var i = 0; i < starts.Count; i++)
                if (!IsWalkable(starts[i].X, starts[i].Y))
                    paths[i] = Search(starts[i].X, starts[i].Y, goalX, goalY, false);
            return paths;
        }

        for (var i = 0; i < starts.Count; i++)
            paths[i] = Search(starts[i].X, starts[i].Y, goalX, goalY, useSharedField);

        return paths;
    }

    /// <summary>
    /// 以所有目标格为源点做一次完整的 Dijkstra，填出每格到最近目标格的距离。
    /// 必须跑到底：只有全部格子的距离都确定，启发式才不会高估而破坏 A* 的最优性。
    /// </summary>
    private void BuildGoalDistances(IReadOnlyList<(int X, int Y)> goals)
    {
        Array.Fill(_hint, float.MaxValue);
        NextStamp(ref _search, _seen);
        _open.Clear();

        foreach (var goal in goals)
        {
            if (!IsInsideGrid(goal.X, goal.Y) || !IsWalkable(goal.X, goal.Y))
                continue;

            var cell = goal.Y * _width + goal.X;
            if (_hint[cell] == 0f)
                continue;

            _hint[cell] = 0f;
            _open.Enqueue(cell, 0f);
        }

        while (_open.Count > 0)
        {
            var current = _open.Dequeue();
            if (_seen[current] == -_search)
                continue;

            _seen[current] = -_search;
            var (cx,cy) = PositionOf(current);
            // 反向边 neighbour → current 按进入 current 收费。
            var occupied = IsCellOccupied(cx, cy, current >= _walkable.Length);
            if (_resolution > 1 && occupied && _hint[current] != 0f)
                continue;
#if NEX_BETA
            var entryCost = RoadCost(cx, cy, current >= _walkable.Length);
#endif

            for (var direction = 0; direction < 8; direction++)
            {
                if (!TryStep(cx, cy, direction, out _, out _, out var neighbour, -_search, current))
                    continue;

                var stepCost = direction >= 4 ? Diagonal : 1f;
#if NEX_BETA
                stepCost *= entryCost;
#endif
                if (occupied)
                    stepCost += OccupiedCellPenalty;

                var cost = _hint[current] + stepCost;
                if (cost >= _hint[neighbour])
                    continue;

                _hint[neighbour] = cost;
                _next[neighbour] = current;
                _open.Enqueue(neighbour, cost);
            }
        }
    }

    /// <summary>
    /// A* 主循环。useHint 时把队形距离场并入启发式，仅用于群体槽位寻路；
    /// avoidUnits 时把有单位站着的格当成不可通行，用于绕开挡路的同伴（exempt 为自身占地格）。
    /// </summary>
    private List<(int X, int Y)>? Search(int startX, int startY, int goalX, int goalY, bool useHint,
        bool avoidUnits = false, IReadOnlyList<(int X, int Y)>? exempt = null
#if NEX_BETA
        , RouteRegions? regions = null, bool probeSoftGoal = false
#endif
        , List<(int X, int Y)>? buffer = null)
    {
        if (!IsInsideGrid(startX, startY))
            return null;

        goalX = Math.Clamp(goalX, 0, _width - 1);
        goalY = Math.Clamp(goalY, 0, _height - 1);

        // 目标格被建筑占用时，退而求其次走到附近最近的可通行格
        if (!IsWalkable(goalX, goalY))
        {
            var adjusted = FindNearestPassable(goalX, goalY, 6);
            if (adjusted is null)
                return null;

            goalX = adjusted.Value.X;
            goalY = adjusted.Value.Y;
        }

#if NEX_BETA
        var start=StartNode(startX,startY);
#else
        var start = startY * _width + startX;
#endif
        var goal = goalY * _width + goalX;

        if (start == goal)
            return buffer ?? new List<(int X, int Y)>();

#if NEX_BETA
        int expanded = 0;
        if (regions != null)
        {
            if (regions.Disconnected(MapCell(startX), MapCell(startY), MapCell(goalX), MapCell(goalY), _world.Width))
                return null;
        }
        else if (_resolution == 1 && !_terrainOnly && Disconnected(startY*_width+startX, goal)) return null;
        // 回退时仍可能被地形或步兵围死。重新按软避让规则检查，车辆只加代价，不封路。
        bool hard = avoidUnits || _resolution > 1;
        if (start<_walkable.Length && (hard || probeSoftGoal) && IsSealedGoal(start, goal, hard, exempt))
            return null;
#endif
        NextStamp(ref _search, _seen);
        _open.Clear();

        // 反向穷尽搜索已经确认整片区域不可达，无需再逐人搜索。
        useHint = useHint && _hint[goal] == 0f;
        if (useHint && _hint[start] == float.MaxValue && IsWalkable(startX, startY))
            return null;
        _seen[start] = _search;
        _cost[start] = 0f;
        _parent[start] = -1;
        _open.Enqueue(start, Estimate(startX, startY, goalX, goalY, useHint,start));

        while (_open.Count > 0)
        {
            var current = _open.Dequeue();
            if (_seen[current] == -_search)
                continue;

            _seen[current] = -_search;
            if (current == goal)
                return BuildPath(goal, start, buffer);
#if NEX_BETA
            expanded++;
#endif

            var (cx,cy) = PositionOf(current);

            for (var direction = 0; direction < 8; direction++)
            {
                if (!TryStep(cx, cy, direction, out var nx, out var ny, out var neighbour, -_search, current))
                    continue;

                // 硬避让：别人站着的格直接不能走；自身占地格不算障碍，不能把自己封死。
                var occupied = IsCellOccupied(nx, ny, neighbour >= _walkable.Length);
                if (occupied && (avoidUnits || _resolution > 1) && neighbour != goal
                    && !IsExemptCell(exempt, nx, ny))
                {
                    continue;
                }

                var stepCost = direction >= 4 ? Diagonal : 1f;
#if NEX_BETA
                stepCost *= RoadCost(nx,ny,neighbour >= _walkable.Length);
#endif
                if (occupied)
                    stepCost += OccupiedCellPenalty;

                var cost = _cost[current] + stepCost;
                if (_seen[neighbour] == _search && cost >= _cost[neighbour])
                    continue;

                _seen[neighbour] = _search;
                _cost[neighbour] = cost;
                _parent[neighbour] = current;
                _open.Enqueue(neighbour, cost + Estimate(nx, ny, goalX, goalY, useHint,neighbour));
            }
        }

#if NEX_BETA
        if (_resolution == 1 && expanded >= 4096)
            _barrierRequest = _world.VehicleBarrierRevision;
#endif
        return null;
    }

#if NEX_BETA
    internal GameWorld World => _world;

    // 由近到远寻找可达的停靠位，沿用寻路的八邻格、坡度和拐角检查。
    // 被占用的步兵小格能穿过，只在选取终点时排除，不限定队伍大小。
    internal List<(int X, int Y)>? FindInfantryStop(Unit unit,
        Func<int, int, bool> available, int budget = int.MaxValue)
    {
        UseMover(unit);
        SetMoveProfile(unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, 0);
        int x = ToGrid(unit.X), y = ToGrid(unit.Y);
        if (!IsInsideGrid(x, y)) return null;

        NextStamp(ref _search, _seen);
        _open.Clear();
        int start = y * _width + x;
        _open.Enqueue(start, 0);
        _seen[start] = _search;
        _cost[start] = 0;
        while (_open.TryDequeue(out int current, out float cost))
        {
            if (_seen[current] == -_search) continue;
            _seen[current] = -_search;
            if (budget-- <= 0) return null;
            int cx = current % _width, cy = current / _width;
            if (available(cx, cy) && IsWalkable(cx, cy) &&
                unit.BlockedByUnit?.Invoke(CellCenter(cx), CellCenter(cy), out _) != true)
            {
                if (current == start) return [(cx, cy)];
                return BuildPath(current, start);
            }
            for (int dir = 0; dir < 8; dir++)
            {
                if (!TryStep(cx, cy, dir, out int nx, out int ny, out int next) ||
                    _seen[next] == -_search) continue;
                float distance = cost + (dir < 4 ? 1f : Diagonal);
                if (current == start)
                {
                    float dx = (CellCenter(nx) - unit.X) * _resolution;
                    float dy = (CellCenter(ny) - unit.Y) * _resolution;
                    distance = MathF.Sqrt(dx * dx + dy * dy);
                }
                distance = cost + (distance-cost)*TravelCost(nx,ny);
                if (_seen[next] == _search && _cost[next] <= distance) continue;
                _seen[next] = _search;
                _cost[next] = distance;
                _parent[next] = current;
                _open.Enqueue(next, distance);
            }
        }
        return null;
    }
#endif

#if NEX_BETA
    private const int GoalProbeLimit = 128;

    // Traverse incoming edges using the same corner and slope rules as Search.
    // Use a dedicated stamp so none of the visited nodes close a later A* path.
    // Reaching the bound is inconclusive and leaves normal A* untouched.
    private bool IsSealedGoal(int start, int goal, bool hard, IReadOnlyList<(int X, int Y)>? exempt)
    {
        // 短路线沿格心连线从终点向外核查。通路只证明目标没有被围死，
        // 不代替 A* 选路。碰壁、起点被占或跨度过大仍走原来的入边搜索。
        int gx = goal % _width, gy = goal / _width;
        int sx = start % _width, sy = start / _width;
        if (Math.Abs(sx - gx) + Math.Abs(sy - gy) < GoalProbeLimit &&
            LineIsClear(CellCenter(gx), CellCenter(gy), CellCenter(sx), CellCenter(sy), hard, exempt))
            return false;

        Span<int> fringe = stackalloc int[GoalProbeLimit];
        NextStamp(ref _search, _seen);
        _seen[goal] = _search;
        fringe[0] = goal;
        int count = 1;
        for (int head = 0; head < count; head++)
        {
            int cx = fringe[head] % _width, cy = fringe[head] / _width;
            if (_driveBelow && _world.NearGround(cx,cy)) return false;
            for (int d = 0; d < 8; d++)
            {
                int x = cx + DirX[d], y = cy + DirY[d];
                if (!IsInsideGrid(x, y)) continue;
                int cell = y * _width + x;
                // 起点本身可以被占或落在障碍中，但离开它的边仍须通过拐角和坡度检查。
                if (cell != start)
                {
                    if (_seen[cell] == _search || !IsWalkableAt(x, y, cell)) continue;
                    if (hard && IsCellOccupied(x, y) && !IsExemptCell(exempt, x, y)) continue;
                }
                int reverse = d < 4 ? d ^ 1 : 11 - d;
                if (!TryStep(x, y, reverse, out _, out _, out _)) continue;
                if (cell == start) return false;
                _seen[cell] = _search;
                fringe[count++] = cell;
                if (count == fringe.Length) return false;
            }
        }
        return true;
    }
#endif

    /// <summary>判断一步是否可以走：在界内、可通行，斜走时两个正交格也必须能走。</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private bool TryStep(int cx, int cy, int direction, out int nx, out int ny, out int neighbour, int closed = 0, int fromNode = -1)
    {
        nx = cx + DirX[direction];
        ny = cy + DirY[direction];
        neighbour = ny * _width + nx;
#if NEX_BETA
        if (_driveBelow && _world.NearGround(cx,cy))
        {
            if (!IsInsideGrid(nx,ny) || !CrossStep(cx,cy,fromNode>=_walkable.Length,nx,ny,out var lower))
                return false;
            if (lower) neighbour=FloorNode(nx,ny);
            return closed==0 || _seen[neighbour]!=closed;
        }
#endif

        // 正向搜索已关闭的节点不会再次入队，不必重复校验拐角和坡度。
        if (!IsInsideGrid(nx, ny) || (closed != 0 && _seen[neighbour] == closed) || !IsWalkableAt(nx, ny, neighbour))
            return false;

        // 起点和目标都已在界内，两格正交拐角也必然在界内。仍逐格核查地形。
        if (direction >= 4
            && (!IsWalkableAt(nx, cy, cy * _width + nx) || !IsWalkableAt(cx, ny, ny * _width + cx)))
        {
            return false;
        }

        // 高度差：地面单位只能顺着坡道一级一级上下，崖壁跨不过去
        if (!CanStepOnMap(cx, cy, nx, ny))
            return false;

        return true;
    }

    /// <summary>启发式：取「对角距离」与「队形距离场」的较大值，两者都是可采纳且一致的。</summary>
    private float Estimate(int x, int y, int goalX, int goalY, bool useHint,int node)
    {
        var octile = Heuristic(x, y, goalX, goalY);
        if (!useHint)
            return octile;

        var hint = _hint[node];
        return hint == float.MaxValue ? octile : MathF.Max(octile, hint);
    }

    /// <summary>
    /// 网格路径最多向前看多少格来拉直。远景探测每多一格都要多采样一次视线，
    /// 限定距离后整体代价随路径长度线性增长，几百个单位的群体指令也能即时完成。
    /// </summary>
    private const int SmoothingLookahead = 12;

    /// <summary>格是否属于自身占地范围：那些格是自己站着的地方，硬避让时不能算障碍。</summary>
    private static bool IsExemptCell(IReadOnlyList<(int X, int Y)>? exempt, int x, int y)
    {
        if (exempt is null)
            return false;

        for (var i = 0; i < exempt.Count; i++)
            if (exempt[i].X == x && exempt[i].Y == y)
                return true;

        return false;
    }

    /// <summary>
    /// 视线简化：在整条直线都落在可通行格的前提下，把逐格路径压成尽量少的航点。
    /// 既去掉网格走出来的锯齿，也不会为了拉直而穿墙。
    /// avoidUnits 时直线上也不能有别的单位站着（exempt 里的自身占地格除外）。
    /// </summary>
    public List<(int X, int Y)> SmoothPath(float startX, float startY, List<(int X, int Y)> cells,
        bool avoidUnits = false, IReadOnlyList<(int X, int Y)>? exempt = null,
        bool canCrushDecorations = false, bool canCrossWater = false, bool waterOnly = false, int clearance = 0)
    {
        SetMoveProfile(canCrushDecorations, canCrossWater, waterOnly, clearance);
        return SmoothCurrent(startX, startY, cells, avoidUnits, exempt);
    }

    private List<(int X, int Y)> SmoothCurrent(float startX, float startY, List<(int X, int Y)> cells,
        bool avoidUnits, IReadOnlyList<(int X, int Y)>? exempt, bool inPlace = false)
    {
        var smoothed = inPlace ? cells : new List<(int X, int Y)>(cells.Count);
        int written = 0;
        if (cells.Count == 0)
            return smoothed;

        var anchorX = startX;
        var anchorY = startY;
        var index = 0;
        while (index < cells.Count)
        {
            var furthest = index;
            var limit = Math.Min(cells.Count - 1, index + SmoothingLookahead - 1);
#if NEX_BETA
            // Preserve an intermediate vertex inside a span when the shortcut
            // cannot leave the crossing on the same continuous surface.
            if (_driveBelow && _world.BridgeAt((int)anchorX,(int)anchorY)!=null) limit=index;
#endif
            for (var probe = limit; probe > index; probe--)
            {
#if NEX_BETA
                if (_driveBelow && _world.BridgeAt(cells[probe].X,cells[probe].Y)!=null) continue;
#endif
                var endX = CellCenter(cells[probe].X);
                var endY = CellCenter(cells[probe].Y);
#if NEX_BETA
                // 步兵小格只能合并横、竖或正对角的路段，不能把拐角拉成任意斜率。
                if (_resolution == 2 && anchorX != endX && anchorY != endY &&
                    MathF.Abs(endX - anchorX) != MathF.Abs(endY - anchorY))
                    continue;
#endif
                if (LineIsClear(anchorX, anchorY, endX, endY, avoidUnits, exempt, preferDry:true))
                {
                    furthest = probe;
                    break;
                }
            }

            // 批次独占的路径可原地压实，写入位置不超过当前读头。公开入口保留输入列表。
            if (inPlace) cells[written++] = cells[furthest];
            else smoothed.Add(cells[furthest]);
            anchorX = CellCenter(cells[furthest].X);
            anchorY = CellCenter(cells[furthest].Y);
            index = furthest + 1;
        }

        if (inPlace) cells.RemoveRange(written, cells.Count - written);
        return smoothed;
    }

    internal bool CanSlide(Unit unit, float x, float y, bool terrainOnly = false, bool preferDry = false)
    {
#if NEX_BETA
        UseMover(unit);
#endif
        SetMoveProfile(unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
        _terrainOnly = terrainOnly;
#if NEX_BETA
        // 绕行让路及追击的直达检查要覆盖真正走过的两段路。
        if (!unit.IsVehicle)
        {
            var corner = Unit.InfantryLegEnd(unit.X, unit.Y, x, y);
            return LineIsClear(unit.X, unit.Y, corner.X, corner.Y, false, null, preferDry)
                && (corner == (x, y) || LineIsClear(corner.X, corner.Y, x, y, false, null, preferDry));
        }
#endif
        return LineIsClear(unit.X, unit.Y, x, y, false, null, preferDry);
    }

#if NEX_BETA
    internal bool ClearFrom(Unit unit, float x, float y, float endX, float endY, bool terrainOnly = true)
    {
#if NEX_BETA
        UseMover(unit);
#endif
        SetMoveProfile(unit.CanCrushDecorations, unit.IsHovering, unit.IsNaval, unit.PathClearance);
        _terrainOnly = terrainOnly;
        return LineIsClear(x, y, endX, endY, false, null);
    }
#endif

    // 逐一穿越网格边界，不会跳过短暂擦过的格子。正穿格角时沿用 A* 的双侧检查。
    private bool LineIsClear(float fromX, float fromY, float toX, float toY,
        bool avoidUnits, IReadOnlyList<(int X, int Y)>? exempt, bool preferDry=false)
    {
        var x = ToGrid(fromX);
        var y = ToGrid(fromY);
        var endX = ToGrid(toX);
        var endY = ToGrid(toY);
        var stepX = Math.Sign(endX - x);
        var stepY = Math.Sign(endY - y);
        var dx = Math.Abs((double)(toX - fromX) * _resolution);
        var dy = Math.Abs((double)(toY - fromY) * _resolution);
        var edgeX = Math.Abs(x + (stepX > 0 ? 1 : 0) - fromX * _resolution);
        var edgeY = Math.Abs(y + (stepY > 0 ? 1 : 0) - fromY * _resolution);
#if NEX_BETA
        bool lower=_driveBelow && _startsBelow && _world.BridgeAt(x,y) is {GroundOffset:>=0};
#endif
        while (x != endX || y != endY)
        {
            var crossX = x == endX ? double.PositiveInfinity : edgeX * dy;
            var crossY = y == endY ? double.PositiveInfinity : edgeY * dx;
            var nx = crossX <= crossY ? x + stepX : x;
            var ny = crossY <= crossX ? y + stepY : y;
#if NEX_BETA
            if (_driveBelow && _world.NearGround(x,y))
            {
                if (!CrossStep(x,y,lower,nx,ny,out bool next) ||
                    (preferDry && RoadCost(x,y,lower)!=RoadCost(nx,ny,next)) ||
                    (!_terrainOnly && avoidUnits && IsCellOccupied(nx,ny,next) && !IsExemptCell(exempt,nx,ny)))
                    return false;
                lower=next;
            }
            else
#endif
            if (
#if NEX_BETA
                // 平滑只合并同速区间，不能把已经绕开的慢速滩头重新拉回直线。
                (preferDry && _world.Sea!=null && TravelCost(x,y)!=TravelCost(nx,ny)) ||
#endif
                !IsWalkable(nx, ny)
                || (nx != x && ny != y && (!IsWalkable(nx, y) || !IsWalkable(x, ny)))
                || !CanStepOnMap(x, y, nx, ny)
                || (!_terrainOnly && (avoidUnits || _resolution > 1) && IsCellOccupied(nx, ny)
                    && !IsExemptCell(exempt, nx, ny)))
                return false;
            if (nx != x) edgeX++;
            if (ny != y) edgeY++;
            x = nx;
            y = ny;
        }
#if NEX_BETA
        if (lower && preferDry) return false;
#endif
        return true;
    }

    internal const int RouteBufferLimit = 256;

    private List<(int X, int Y)> BuildPath(int goal, int start, List<(int X, int Y)>? buffer = null)
    {
        var first=PositionOf(start);
        int steps = Math.Max(Math.Abs(goal % _width - first.X),Math.Abs(goal / _width - first.Y));
        var cells = buffer ?? new List<(int X, int Y)>();
        cells.EnsureCapacity(Math.Min(steps, RouteBufferLimit));
        var node = goal;
        while (node != -1 && node != start)
        {
            cells.Add(PositionOf(node));
            node = _parent[node];
        }

        cells.Reverse();
        return cells;
    }

    private (int X, int Y)? FindNearestPassable(int x, int y, int maxRadius)
    {
        for (var radius = 1; radius <= maxRadius; radius++)
        {
            for (var offsetY = -radius; offsetY <= radius; offsetY++)
            {
                for (var offsetX = -radius; offsetX <= radius; offsetX++)
                {
                    // 只检查当前这一圈，避免重复扫描内侧格子
                    if (Math.Abs(offsetX) != radius && Math.Abs(offsetY) != radius)
                        continue;

                    var nx = x + offsetX;
                    var ny = y + offsetY;
                    if (IsInsideGrid(nx, ny) && IsWalkable(nx, ny))
                        return (nx, ny);
                }
            }
        }

        return null;
    }

    /// <summary>对角启发式（octile），保证 8 方向下仍然可采纳。</summary>
    private static float Heuristic(int x, int y, int goalX, int goalY)
    {
        var dx = Math.Abs(x - goalX);
        var dy = Math.Abs(y - goalY);
        return dx + dy + (Diagonal - 2f) * Math.Min(dx, dy);
    }
}
