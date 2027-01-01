#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private int _scanFrame;
    private int _lastGroupX, _lastGroupY, _lastGroupPriority, _lastGroupSize;
    public int ReusedGroupOrders { get; private set; }

    // Only the explicit stop control holds a miner indefinitely. Guards, scripted
    // movement and AI also use OrderStop as an intermediate cancellation.
    public void OrderPlayerStop(Unit unit)
    {
        OrderStop(unit);
        if (unit.Type == ProductCatalog.HarvesterType && !unit.IsDead && !unit.IsLoaded &&
            !unit.IsAircraft && !unit.IsDeployTransactional && _jobs.TryGetValue(unit.Id, out var job))
            job.Dispatch.Paused = Mining.StopHolds;
    }

    // 玩家停止只取消地面和舰船的任务。固定翼不能停在半空。
    public void OrderStop(Unit unit)
    {
        _plans.Remove(unit);
        if (unit.IsDead || unit.IsLoaded || unit.IsAircraft || unit.IsDeployTransactional) return;
        unit.BoardingTransport = null;
        unit.StopUnload();
        CancelHarvest(unit);
        _chaseTimers.Remove(unit.Id);
        _chasePlanTargets.Remove(unit.Id);
        _retreatTimers.Remove(unit.Id);
        unit.Stop();
        unit.PlayerStopped = true;
        unit.ScanDelay = 0.4f;
    }

    private bool CanKeepGroup(List<Unit> members, int x, int y)
    {
        if (_lastGroupPriority == 0 || _lastGroupSize != members.Count || x != _lastGroupX || y != _lastGroupY)
            return false;
        foreach (var u in members)
        {
            if (u.Yielding != null || !u.CanReuseRoute || u.MovePriority != _lastGroupPriority ||
                !u.RouteIsOpen(_pathfinder) ||
                !CanStandAt(u, u.GoalX, u.GoalY)) return false;
        }
        ReusedGroupOrders++;
        return true;
    }

    // 同一排内按行军方向的垂线排序，避免左右两列在终点互换。
    private static void AlignRanks(List<Unit> members, List<(int X, int Y)> slots, float dx, float dy)
    {
        if (slots.Count != members.Count || members.Count < 2 || !members[0].UsesMotion) return;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1f) return;
        dx /= length;
        dy /= length;
        float Depth((int X, int Y) p) => p.X * dx + p.Y * dy;
        float Side(float x, float y) => y * dx - x * dy;
        members.Sort((a, b) =>
        {
            var cmp = (b.X * dx + b.Y * dy).CompareTo(a.X * dx + a.Y * dy);
            return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
        });
        var bySide = Comparer<Unit>.Create((a, b) =>
        {
            var cmp = Side(a.X, a.Y).CompareTo(Side(b.X, b.Y));
            return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
        });
        var bySlot = Comparer<(int X, int Y)>.Create((a, b) => Side(a.X, a.Y).CompareTo(Side(b.X, b.Y)));
        for (var start = 0; start < slots.Count;)
        {
            int end = start + 1;
            while (end < slots.Count && Depth(slots[start]) - Depth(slots[end]) < 0.85f) end++;
            members.Sort(start, end - start, bySide);
            slots.Sort(start, end - start, bySlot);
            start = end;
        }
    }

    // 只在有侧向障碍的路段限制后车速度。开阔地立即恢复各自速度和最终槽位。
    private void PaceColumn(Unit u)
    {
        if (u.Yielding != null || !u.UsesMotion || !u.IsVehicle || u.IsAircraft || u.MovePriority == 0 ||
            u.State != UnitState.Moving) return;
        if (!u.CanReuseRoute)
        {
            u.ColumnSpeed = float.PositiveInfinity;
            return;
        }
        if (!ScanDue(u)) return;
        u.ColumnSpeed = float.PositiveInfinity;
        float x = u.TargetX - u.X, y = u.TargetY - u.Y;
        var distance = MathF.Sqrt(x*x + y*y);
        if (distance < 0.2f) return;
        x /= distance;
        y /= distance;
        var aheadX = u.X + x;
        var aheadY = u.Y + y;
        if (CanStandAt(u, aheadX - y, aheadY + x) && CanStandAt(u, aheadX + y, aheadY - x)) return;
        GetBucketRange(u.X, u.Y, 2.5f, 2.5f, out var left, out var top, out var right, out var bottom);
        for (var j = top; j <= bottom; j++)
        for (var i = left; i <= right; i++)
        foreach (var leader in _unitBuckets[j * _bucketColumns + i])
        {
            if (leader == u || leader.MovePriority != u.MovePriority || leader.State != UnitState.Moving ||
                leader.Owner != u.Owner || leader.IsAircraft || !leader.IsVehicle ||
                SeparateLevels(u, u.X, u.Y, leader)) continue;
            var lx = leader.X - u.X;
            var ly = leader.Y - u.Y;
            var gap = lx*x + ly*y;
            if (gap <= 0f || gap > 2.5f || MathF.Abs(lx*y - ly*x) > 0.72f ||
                (leader.TargetX - leader.X)*x + (leader.TargetY - leader.Y)*y <= 0f) continue;
            var desired = 0.5f * (leader.CollisionLength + u.CollisionLength) + 0.25f;
            var limit = leader.Speed + (gap - desired) * 2f;
            u.ColumnSpeed = MathF.Min(u.ColumnSpeed, MathF.Max(u.Speed * 0.3f, limit));
        }
    }

    // 小规模即时响应。大规模战斗按单位编号错开自动扫描，已有目标仍逐步验证。
    private bool ScanDue(Unit unit) => _units.Count < 128 || _scanFrame == 1 ||
        (_scanFrame + unit.Id) % (_units.Count >= 512 ? 6 : 3) == 0;

    private void AcquireOnMove(Unit u)
    {
        if (!u.FireOnMove || u.State != UnitState.Moving || u.IsDead || u.AttackDamage <= 0f) return;
        if (!_multipleOwners || u.Ability is {CanAcquire:false} || _retreatTimers.ContainsKey(u.Id))
        {
            if (u.MovingTarget != null) u.TrackWhileMoving(null);
            return;
        }
        if (u.MovingTarget is Unit t && !t.IsDead && !t.IsLoaded && !t.IsDockedOnCarrier && t.Owner != u.Owner &&
            !Concealed(t,u.Owner) && u.CanTargetUnit(t) && u.CanReachAircraft(t) && !IsHiddenByGap(t))
        {
            var dx = t.X - u.X;
            var dy = t.Y - u.Y;
            var range = u.RangeAgainst(t);
            if (dx*dx + dy*dy <= range*range) return;
        }
        u.TrackWhileMoving(ScanDue(u) ? FindBestUnitTarget(u, inRangeOnly: true) : null);
    }
}
#endif
