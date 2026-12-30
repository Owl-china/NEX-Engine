#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // 只有已经决定要寻路的请求才进批次。让路、重试、计时和命令提交仍按单位次序执行。
    private enum RouteKind : byte { Resume, Detour, Chase }
    private readonly record struct RouteJob(Unit Actor, int GoalX, int GoalY, int Grid, RouteKind Kind, int Slot = -1);
    private readonly List<RouteJob> _routes = new();
    private List<(int X, int Y)>?[] _answers = [];
    private Pathfinder?[,]? _routeWorkers;
    // 每个工作线程独占。FindRoute 在返回前完成搜索和拉直，结果不引用豁免表。
    private List<(int X, int Y)>?[]? _routeExempt;
    private long _routeBatch;

    // 两种网格都按需分配。每格六个 32 位搜索数组，并给优先队列留出空间。
    // 第一个工作区复用世界原有寻路器，大地图和低内存设备可以完全串行。
    internal static int RouteWorkers(int width, int height, int processors, long memory)
    {
        long extra = Math.Max(0, memory) / 32 / (32L * width * height * 5);
        return (int)Math.Min(1 + extra, Math.Clamp(processors / 2, 1, 8));
    }

    private Pathfinder RouteFinder(int worker, int grid)
    {
        if (worker == 0) return grid == 2 ? _infantryPathfinder : _pathfinder;
        return _routeWorkers![worker, grid - 1] ??= new Pathfinder(this, grid);
    }

    private readonly Dictionary<MovementKey, int> _routeCounts = new();
    private readonly Pathfinder.RouteRegions[] _routeRegions = [new(), new()];

    private void PrepareRegions()
    {
        int cells = Width * Height;
        // 每种网格只为本批请求最多的移动配置准备一张表。大地图、小队直接搜索。
        // 追击常有大量单位指向同一片不可达区域。小批让路时按需搜索更省。
        int threshold = Math.Max(5, cells / (_routes[0].Kind == RouteKind.Chase ? 8192 : 1024));
        foreach (var field in _routeRegions) field.Reset();
        if (_routes.Count < threshold) return;
        _routeCounts.Clear();
        foreach (var job in _routes)
        {
            var key = MovementProfile(job.Actor);
            int count = _routeCounts[key] = _routeCounts.GetValueOrDefault(key) + 1;
            _routeRegions[job.Grid - 1].Consider(job.Actor, count);
        }
        for (int i = 0; i < _routeRegions.Length; i++)
            _routeRegions[i].Build(RouteFinder(0, i + 1), threshold);
    }

    private void SolveRoute(int worker, int index)
    {
        var job = _routes[index];
        var u = job.Actor;
        // Beta 步兵的小格占用只管停靠，不参与途中避让，无需准备豁免格。
        var exempt = job.Grid == 1 ? ExemptCells(u, _routeExempt![worker] ??= new(4)) : null;
        _answers[index] = RouteFinder(worker, job.Grid).FindRoute(u, job.GoalX, job.GoalY,
            exempt, job.Kind != RouteKind.Chase, _routeBatch, _routeRegions[job.Grid - 1], _answers[index]);
    }

    private void FinishRoutes()
    {
        int count = _routes.Count;
        if (count == 0) return;
        if (_answers.Length < count) Array.Resize(ref _answers, Math.Max(_answers.Length * 2, count));
        _routeWorkers ??= new Pathfinder?[RouteWorkers(Width, Height, Environment.ProcessorCount,
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes), 2];
        _routeExempt ??= new List<(int X, int Y)>?[_routeWorkers.GetLength(0)];
        ++_routeBatch;
        try
        {
            PrepareRegions();
            int workers = Math.Min(count, _routeWorkers.GetLength(0));
            if (workers == 1)
            {
                for (int i = 0; i < count; i++) SolveRoute(0, i);
            }
            else
            {
                int next = -1;
                Parallel.For(0, workers, worker =>
                {
                    int i;
                    while ((i = Interlocked.Increment(ref next)) < count) SolveRoute(worker, i);
                });
            }

            // 同批所有查询都看到同一份地图和占格。只有此循环能改单位和交通状态。
            for (int i = 0; i < count; i++)
            {
                var job = _routes[i];
                if (job.Kind == RouteKind.Chase)
                    ChaseAlong(job.Actor, _answers[i], job.Grid);
                else if (_answers[i] is { Count: > 0 } cells)
                    job.Actor.MoveAlong(ToWaypoints(cells, job.Grid));
                else if (job.Kind == RouteKind.Resume)
                    job.Actor.RequestDetour();
                else
                    FailedDetour(ref _traffic[job.Slot]);
            }
        }
        finally
        {
            // 每个下标只有一个写入者。单位已复制航点，仅保留常规大小的空缓存。
            for (int i = 0; i < count; i++)
            {
                var cells = _answers[i];
                if (cells is { Capacity: > Pathfinder.RouteBufferLimit }) _answers[i] = null;
                else cells?.Clear();
            }
            _routes.Clear();
            foreach (var field in _routeRegions) field.Reset();
        }
    }

    private void QueueTrafficRoute(Unit unit, int slot)
    {
        int grid = PathResolution(unit);
        _routes.Add(new(unit, (int)MathF.Floor(unit.GoalX * grid), (int)MathF.Floor(unit.GoalY * grid),
            grid, slot < 0 ? RouteKind.Resume : RouteKind.Detour, slot));
    }
}
#endif
