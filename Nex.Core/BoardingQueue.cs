#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    // 名单仍由 Boarders 维护。只有通过尾后集合点的那一位可以前往真实舱门。
    internal Unit? AtRamp;
    internal float QueueRefresh;
    internal Vector2 QueueCenter, QueueAxis;

    internal float ClearanceFor(Unit passenger) =>
        Math.Max(TransportSettings.Active.QueueClearance, (CollisionWidth + passenger.CollisionWidth) * .5f);

    internal (float X, float Y, float Radius)? ApproachObstacle =>
        BoardingTransport is { IsDead:false, IsLoaded:false } host && TransportSettings.Active.UsesQueue
            ? (host.X, host.Y, host.AtRamp == this ? host.CollisionWidth * .5f : host.ClearanceFor(this))
            : null;
}

public sealed partial class GameWorld
{
    private static float LineStart(Unit host, Unit p) =>
        Math.Max(TransportSettings.Active.QueueDistance, host.ClearanceFor(p));

    // 不要求远处或暂时无路的队首先到。只在已经到尾后的候乘者中使用面板顺序。
    private bool ReadyAtRear(Unit host, Unit p, Vector2 center, Vector2 rear)
    {
        var delta = new Vector2(p.X, p.Y) - center;
        if (Vector2.Dot(delta, rear) <= 0 || !TransportDoor.Aligned(delta, rear)) return false;
        // 绕行时会经过尾门扇区。先抵达自己的队位，不能从邻道横切插队。
        var cfg = TransportSettings.Active;
        if (p.State == UnitState.Moving &&
            DistanceSquaredTo(p, p.GoalX, p.GoalY) > cfg.QueueArrival * cfg.QueueArrival) return false;
        float range = LineStart(host, p) + cfg.Tolerance;
        if (host.IsNaval && !CanStepOntoShip(p, host))
        {
            if (delta.LengthSquared() > BoardingRange * BoardingRange) return false;
            // 只有岸线截断了队首，才允许从较远的陆格接驳。
            if (delta.LengthSquared() > range * range &&
                FindLineSlot(host, p, center, rear, LineStart(host, p), 0, out var closer) &&
                Vector2.DistanceSquared(closer, center) <= range * range) return false;
        }
        else if (delta.LengthSquared() > range * range) return false;
        return CanStandAt(p, p.X, p.Y);
    }

    private void ArrangeBoarders(Unit host, float dt)
    {
        if (host.Boarders is not { Count: > 0 } line) return;
        var cfg = TransportSettings.Active;
        var center = new Vector2(host.X, host.Y);
        var rear = TransportDoor.Rear(host);
        if (host.IsHelicopter && (host.IsAirborne || host.IsLanding)) return;

        bool changed = Vector2.DistanceSquared(center, host.QueueCenter) >= .25f ||
            !TransportDoor.Aligned(rear, host.QueueAxis);
        if (changed) host.AtRamp = null;
        var head = host.AtRamp;
        if (head == null)
            foreach (var p in line)
                if (ReadyAtRear(host, p, center, rear)) { head = p; break; }
        if (!changed && head == host.AtRamp && (host.QueueRefresh -= dt) > 0) return;

        // 海上的尾门必须先对岸。用原来的接驳点搜索和转身速度，不能让乘客追着转动的艇尾跑。
        if (head == null && host.IsNaval && host.IsHovering && !TransportDoor.SideDoors(host))
        {
            foreach (var p in line)
            {
                if (CanStepOntoShip(p, host) || !DoorLanding(host, p, true, out var door, out var land)) continue;
                if (!host.FaceRampToShore(door, new(land.X, land.Y), dt))
                {
                    foreach (var waiting in line) HoldBoarder(waiting);
                    host.QueueRefresh = 0;
                    return;
                }
                break;
            }
        }

        host.QueueCenter = center;
        host.QueueAxis = rear;
        host.QueueRefresh = cfg.QueueRetry;
        host.AtRamp = head;
        if (head != null)
        {
            // 侧门和自定义入口仍由素材定义。只有通过队首后才派往入口。
            if (AtDoor(head, host)) HoldBoarder(head);
            else if (!DoorLanding(host, head, true, out _, out var door) ||
                !MoveBoarder(head, new(door.X, door.Y))) host.AtRamp = null;
        }

        Unit? previous = host.AtRamp;
        float depth = previous == null ? 0 : Math.Max(LineStart(host, previous),
            Vector2.Dot(new Vector2(previous.X, previous.Y) - center, rear));
        foreach (var p in line)
        {
            if (p == host.AtRamp) continue;
            // 同时到达且能立即交接时，不先把下一位从岸边赶回去。
            if (host.AtRamp != null && host.BoardDelay <= 0 && AtDoor(host.AtRamp, host) &&
                ReadyAtRear(host, p, center, rear))
            {
                HoldBoarder(p);
                continue;
            }
            float spacing = previous == null ? 0 : Math.Max(cfg.QueueGap,
                (previous.CollisionLength + p.CollisionLength) * .5f);
            float distance = Math.Max(LineStart(host, p), depth + spacing);
            if (!FindLineSlot(host, p, center, rear, distance, depth, out var spot))
            {
                HoldBoarder(p);
                continue;
            }
            if (!MoveBoarder(p, spot)) continue;
            depth = Vector2.Dot(spot - center, rear);
            previous = p;
        }
    }

    private void HoldBoarder(Unit p)
    {
        _plans.Remove(p);
        if (p.State != UnitState.Idle) p.Stop();
    }

    private bool MoveBoarder(Unit p, Vector2 goal)
    {
        if (p.State == UnitState.Moving && p.GoalX == goal.X && p.GoalY == goal.Y) return true;
        // 路线无解时不能保留旧车头目标。同格内 A* 返回空路径，仍要走完到格心的一段。
        HoldBoarder(p);
        if (p.X == goal.X && p.Y == goal.Y) return true;
        if (p.IsVehicle ? (int)p.X == (int)goal.X && (int)p.Y == (int)goal.Y :
            SubCell(p.X, p.Y) == SubCell(goal.X, goal.Y))
            p.MoveTo(goal.X, goal.Y);
        else MoveCore(p, goal.X, goal.Y);
        return p.State == UnitState.Moving || p.X == goal.X && p.Y == goal.Y;
    }

    // 候车位在尾轴上逐格向外延伸。向旁边找空位时也必须留在前一位后方。
    private bool FindLineSlot(Unit host, Unit p, Vector2 center, Vector2 rear, float distance,
        float previousDepth, out Vector2 spot)
    {
        var target = center + rear * distance;
        int n = p.IsVehicle ? 1 : 2;
        int cx = (int)(target.X * n), cy = (int)(target.Y * n), radius = BoardingSearchRadius * n;
        bool shore = host.IsNaval && !CanStepOntoShip(p, host);
        float best = float.PositiveInfinity;
        spot = default;
        if (!p.IsVehicle) RefreshReservations();
        for (int j = Math.Max(0, cy-radius); j <= Math.Min(Height*n-1, cy+radius); j++)
        for (int i = Math.Max(0, cx-radius); i <= Math.Min(Width*n-1, cx+radius); i++)
        {
            var pos = new Vector2((i+.5f)/n, (j+.5f)/n);
            float cost = Vector2.DistanceSquared(pos, target);
            if (cost >= best) continue;
            float depth = Vector2.Dot(pos - center, rear);
            // 允许半个网格的取整误差，不能为了避开滩涂把两个人挤到并肩的位置。
            if (depth < host.ClearanceFor(p) || previousDepth > 0 && depth < distance - .5f/n) continue;
            if (previousDepth == 0 && !TransportDoor.Aligned(pos - center, rear)) continue;
            if (shore)
            {
                if (previousDepth == 0 && Vector2.DistanceSquared(pos, center) > BoardingRange * BoardingRange) continue;
                cost += BeachPenalty(pos);
                if (cost >= best) continue;
            }
            if (!CanStandAt(p, pos.X, pos.Y) || IsBlockedByOtherUnit(p, pos.X, pos.Y, out _)) continue;
            if (!p.IsVehicle && (HasVehicleAt(i/n, j/n) ||
                _reservations.TryGetValue((i, j), out int count) && (count > 1 || p.LastReservation != (i, j)))) continue;
            best = cost;
            spot = pos;
        }
        return float.IsFinite(best);
    }
}
#endif
