#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    // 普通到站也会设置 IsHoldingPosition，只有玩家明确停止才锁定站位。
    internal bool PlayerStopped;
    internal VehicleYield? Yielding;

    internal void WaitForLane()
    {
        _blockedTime = _yieldTime = _noProgressTime = 0;
        NeedsSidestep = NeedsDetour = false;
    }

    internal void ExitAlongRow(float x, float y)
    {
        // 已斜行到格角时先退回格心，避免转弯时车头抵住另一排。
        SidestepTo(MathF.Floor(X) + 0.5f, MathF.Floor(Y) + 0.5f);
        _path.Add((x, y));
    }
}

internal sealed class VehicleYield(Unit helper, Unit mover, float x, float y, float dx, float dy)
{
    internal readonly Unit Helper = helper, Mover = mover;
    internal readonly int Priority = mover.MovePriority, Owner = helper.Owner;
    internal readonly float HomeX = helper.X, HomeY = helper.Y;
    internal readonly float AsideX = x, AsideY = y;
    internal readonly float ForwardX = dx, ForwardY = dy;
    internal bool Returning;
    internal float Time;
}

public sealed partial class GameWorld
{
    private readonly List<VehicleYield> _yields = new();
    private const int MaxYieldDepth = 6;
    private readonly List<Unit> _yieldLine = new(MaxYieldDepth);

    private bool CanYield(Unit u, Unit mover) =>
        u.Owner == mover.Owner && u.State == UnitState.Idle && u.Yielding == null &&
        !u.PlayerStopped && u.IsVehicle && !u.IsAircraft && !u.IsNaval && !u.IsLoaded &&
        !u.IsFlipped && !u.IsDeployed && !u.IsDeployTransactional && !u.IsUnloading &&
        u.BoardingTransport == null && !u.IsDisguised && !_jobs.ContainsKey(u.Id) && u.Speed > 0 &&
        u.PathClearance == 0 && u.CollisionLength <= 1f && u.CollisionWidth <= 1f;

    // 只在自己无法侧移时请求友车腾道。整列都能挪动才发令，不能只挪一半。
    private bool TryOpenLane(Unit mover, Unit parked)
    {
        if (!mover.IsVehicle || mover.IsAircraft || mover.IsNaval || mover.PathClearance != 0 ||
            !CanYield(parked, mover)) return false;
        float dx = mover.TargetX - mover.X, dy = mover.TargetY - mover.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.01f) return false;
        dx /= length;
        dy /= length;
        // 不为已被占据的终点强行清场。
        if ((mover.GoalX - parked.X) * dx + (mover.GoalY - parked.Y) * dy < 0.8f)
            return false;
        // 斜穿密阵会同时顶住两列车。先沿一条直巷离阵，到出口后恢复原目标。
        if (MathF.Min(MathF.Abs(dx), MathF.Abs(dy)) > 0.05f)
        {
            int ax = Math.Sign(dx), ay = Math.Sign(dy);
            if (MathF.Abs(dx) >= MathF.Abs(dy)
                ? TryExitRow(mover, ax, 0) || TryExitRow(mover, 0, ay)
                : TryExitRow(mover, 0, ay) || TryExitRow(mover, ax, 0))
                return true;
        }
        int sx = MathF.Abs(dx) >= MathF.Abs(dy) ? 0 : -Math.Sign(dy);
        int sy = sx == 0 ? Math.Sign(dx) : 0;
        if ((parked.X - mover.X) * -dy + (parked.Y - mover.Y) * dx < 0)
            (sx, sy) = (-sx, -sy);
        return TryShiftLine(mover, parked, sx, sy, dx, dy) ||
               TryShiftLine(mover, parked, -sx, -sy, dx, dy);
    }

    private bool TryExitRow(Unit mover, int dx, int dy)
    {
        int x = (int)mover.X, y = (int)mover.Y;
        if (!IsInside(x + dx, y + dy)) return false;
        var front = FindUnitInCell(x + dx, y + dy, false);
        if (front == null || !CanYield(front, mover)) return false;
        for (int i = 2; i <= MaxYieldDepth; i++)
        {
            int tx = x + i * dx, ty = y + i * dy;
            if (!IsInside(tx, ty)) return false;
            var next = FindUnitInCell(tx, ty, false);
            if (next != null)
            {
                if (!CanYield(next, mover)) return false;
                continue;
            }
            var finder = PathfinderFor(mover);
            if (!finder.CanSlide(mover, x + 0.5f, y + 0.5f) ||
                !finder.ClearFrom(mover, x + 0.5f, y + 0.5f, tx + 0.5f, ty + 0.5f, terrainOnly: false) ||
                OverlapsOtherUnit(mover, tx + 0.5f, ty + 0.5f)) return false;
            if (!TryShiftLine(mover, front, -dy, dx, dx, dy) &&
                !TryShiftLine(mover, front, dy, -dx, dx, dy)) return false;
            mover.ExitAlongRow(tx + 0.5f, ty + 0.5f);
            return true;
        }
        return false;
    }

    private bool TryShiftLine(Unit mover, Unit first, int sx, int sy, float dx, float dy)
    {
        _yieldLine.Clear();
        var u = first;
        while (_yieldLine.Count < MaxYieldDepth)
        {
            float x = u.X + sx, y = u.Y + sy;
            if (!CanStandAt(u, x, y) || !PathfinderFor(u).CanSlide(u, x, y)) return false;
            foreach (var active in _yields)
                if (MathF.Abs(active.AsideX - x) < 0.9f && MathF.Abs(active.AsideY - y) < 0.9f)
                    return false;
            _yieldLine.Add(u);
            if (!IsBlockedByOtherUnit(u, x, y, out var next))
            {
                if (_trafficBudget < _yieldLine.Count ||
                    _yields.Count + _yieldLine.Count > TrafficBudgetPerFrame) return false;
                _trafficBudget -= _yieldLine.Count;
                mover.WaitForLane();
                for (int i = _yieldLine.Count - 1; i >= 0; i--)
                {
                    var helper = _yieldLine[i];
                    var job = new VehicleYield(helper, mover, helper.X + sx, helper.Y + sy, dx, dy);
                    helper.MoveTo(job.AsideX, job.AsideY);
                    helper.Yielding = job;
                    _yields.Add(job);
                }
                return true;
            }
            if (next == null || !CanYield(next, mover) || _yieldLine.Contains(next) ||
                MathF.Abs(next.X - x) > 0.25f || MathF.Abs(next.Y - y) > 0.25f) return false;
            u = next;
        }
        return false;
    }

    private void UpdateYieldingVehicles(float dt)
    {
        for (int i = _yields.Count - 1; i >= 0; i--)
        {
            var job = _yields[i];
            var u = job.Helper;
            if (u.Yielding == job && !u.IsDead && !u.IsLoaded && !u.IsFlipped &&
                u.Owner == job.Owner && u.State is UnitState.Idle or UnitState.Moving)
            {
                job.Time += dt;
                if (ContinueYield(job)) continue;
                if (u.State == UnitState.Moving) u.Stop();
            }
            if (u.Yielding == job) u.Yielding = null;
            _yields.RemoveAt(i);
        }
    }

    private bool ContinueYield(VehicleYield job)
    {
        var u = job.Helper;
        var mover = job.Mover;
        // 有限等待。地形改变、原位被占或移动方消失都不能长期锁住友车。
        if (job.Time >= 10f) return false;
        if (u.State == UnitState.Moving)
            return CanStandAt(u, u.TargetX, u.TargetY) &&
                PathfinderFor(u).CanSlide(u, u.TargetX, u.TargetY, terrainOnly: true);
        if (job.Returning) return false;
        float progress = (mover.X - job.HomeX) * job.ForwardX + (mover.Y - job.HomeY) * job.ForwardY;
        if (mover.State == UnitState.Moving && mover.Owner == job.Owner && mover.MovePriority == job.Priority &&
            progress < 1.1f && job.Time < 5f) return true;
        // 内侧先回，外侧可以跟着转向，避免慢车逐辆串行掉头导致队尾超时。
        if (!CanStandAt(u, job.HomeX, job.HomeY) ||
            !PathfinderFor(u).CanSlide(u, job.HomeX, job.HomeY))
            return true;
        if (IsBlockedByOtherUnit(u, job.HomeX, job.HomeY, out var next))
        {
            if (next?.Yielding is not { Returning: true } lead || lead.Mover != mover ||
                lead.AsideX != job.HomeX || lead.AsideY != job.HomeY) return true;
        }
        else if (LineHitsUnit(u, job.HomeX, job.HomeY)) return true;
        job.Returning = true;
        job.Time = 0;
        u.MoveTo(job.HomeX, job.HomeY);
        u.Yielding = job;
        return true;
    }
}
#endif
