using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    private void CheckMoveProgress(float dt)
    {
        // 净位移检查：体积分离可能把刚迈出去的步子又推回原处，单看「有没有撞到人」
        // 发现不了这种原地打转，只能比较这一帧之前实际挪了多远
        var progressed = MathF.Abs(X - _progressX) + MathF.Abs(Y - _progressY);
        _progressX = X;
        _progressY = Y;
        // 高刷新率下单帧位移可能小于 0.02 格，按预期步长缩小阈值。
        float threshold = _usesMotionRules ? MathF.Min(0.02f, Speed * dt * 0.5f) : 0.02f;
#if NEX_BETA
        if (_drive != null) threshold = ProgressThreshold(threshold);
#endif
        if (progressed < threshold)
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

    // Pursuit keeps its own path index and does not convert a blocked last leg to arrival.
    // A direct chase reaching the target's center waits for attack resolution without overlapping it.
    private void ChaseSurface(float dx, float dy, float distance, float bearing, float budget, float dt)
    {
        bool routed = _pathIndex < _path.Count;
        if (routed)
        {
            var waypoint = _path[_pathIndex];
            dx = waypoint.X - X;
            dy = waypoint.Y - Y;
            distance = MathF.Sqrt(dx * dx + dy * dy);
            bearing = MathF.Atan2(dy, dx);
        }

#if NEX_BETA
        bool holdHeading = false;
        if (_drive != null)
        {
            if (routed && distance == 0) { _pathIndex++; return; }
            if (RequiresPivot)
            {
                // A target moving across the line of sight changes its bearing on
                // every tick. Hold a straight leg, then stop to correct the aim.
                holdHeading = !routed && !IsAligned(bearing) &&
                    MathF.Abs(NormalizeAngle(bearing - _bodyAngle)) <= _drive.Profile.TrackTolerance;
                if (!holdHeading && !StopAndFace(bearing, dt)) return;
            }
            else
            {
                _bodyAngle = RotateTowards(_bodyAngle, bearing, BodyStepRate * dt);
                if (!TurnsWhileMoving && !Gliding && !IsAligned(bearing)) return;
            }
            budget = SurfaceRun(distance, bearing, MathF.Min(Speed, ColumnSpeed), dt, true);
        }
        else
#endif
        {
            _bodyAngle = RotateTowards(_bodyAngle, bearing, BodyStepRate * dt);
            if (!TurnsWhileMoving && !IsAligned(bearing)) return;
        }
        var step = MathF.Min(budget, distance);
        if (!(step > 0)) return;
        var delta = MotionKinematics.Along(dx, dy, distance, step);
#if NEX_BETA
        if (holdHeading)
        {
            delta = MotionKinematics.Forward(_bodyAngle, step);
            if (TerrainProbe != null && !TerrainProbe.ClearFrom(this, X, Y, X + delta.X, Y + delta.Y))
            {
                StopAndFace(bearing, dt);
                _drive!.Speed = 0;
                return;
            }
        }
#endif
        if (ProbeSurface(ref delta, bearing, distance, step, X + dx, Y + dy, dt, out var blocker))
        {
            RecordBlocked(blocker, dt);
            return;
        }

        RecordFree(dt);
        AnimTime += dt;
        if (budget < distance) Translate(delta);
        else if (routed)
        {
            var waypoint = _path[_pathIndex++];
            SetPosition(waypoint.X, waypoint.Y);
        }
#if NEX_BETA
        RememberGlide(delta, dt);
#endif
    }

    // Both ships and land vehicles retain their own terrain, helm and turn rules.
    private void DriveSurface(float dt)
    {
        float dx = TargetX - X;
        float dy = TargetY - Y;
        float distance = MathF.Sqrt(dx * dx + dy * dy);
#if NEX_BETA
        if (_drive != null && _pathIndex < _path.Count)
        {
            while (distance == 0 && _pathIndex + 1 < _path.Count)
            {
                AdvanceWaypoint();
                dx = TargetX - X;
                dy = TargetY - Y;
                distance = MathF.Sqrt(dx * dx + dy * dy);
            }
        }
        if (distance <= (_drive == null ? .01f : 0))
#else
        if (distance <= 0.01f)
#endif
        {
            X = TargetX;
            Y = TargetY;
            AdvanceWaypoint();
            return;
        }
#if NEX_BETA
        float bearing = MathF.Atan2(dy, dx);
        var heading = DriveHeading(bearing, distance, dt);
        AimOnMove(dt);
        if (float.IsNaN(heading)) return;
#else
        float bearing = MathF.Atan2(dy, dx);
        _bodyAngle = RotateTowards(_bodyAngle, bearing, BodyStepRate * dt);
        _turretAngle = RotateTowards(_turretAngle, _bodyAngle, _turretStepRate * dt);

        // 被同伴挡住时也是先转身再起步：让路的侧移同样要车头对准目标格之后才开始挪，
        // 不允许一边平移一边旋转，看上去才不会像横着滑出去；
        // 悬浮机器人开了 TurnWhileMoving，转向和移动同时进行，走弧线
        if (!TurnsWhileMoving && !IsAligned(bearing))
        {
            return;
        }

#endif
        CheckMoveProgress(dt);

#if NEX_BETA
        float cap = MathF.Min(Speed, ColumnSpeed);
        float step = _drive == null ? MathF.Min(cap * dt, distance) :
            SurfaceRun(distance, bearing, cap, dt, false);
#else
        float step = MathF.Min(Speed * dt, distance);
#endif
        if (step <= 0f)
            return;

        var delta = MotionKinematics.Along(dx, dy, distance, step);
#if NEX_BETA
        // 弧线不能切过地形或使余下直线穿墙。最后一步始终落到精确的航点。
        if (heading != bearing && distance > MathF.Max(0.25f, step * 2))
        {
            var arc = MotionKinematics.Forward(heading, step);
            if (SafeArc(X + arc.X, Y + arc.Y)) delta = arc;
        }
#endif

        // 侧移（让路）同样要按体积判定：已经贴着挡路者时，朝「把重叠变浅」的方向仍然允许走，
        // 但侧移落点若被后来的单位占住就不能再压过去，否则又会绕回「顶开别人」的老路
        var blocked = ProbeSurface(ref delta, bearing, distance, step, TargetX, TargetY, dt, out var blocker);

        if (!blocked)
        {
            RecordFree(dt);
            AnimTime += dt;
            if (step >= distance)
            {
                X = TargetX;
                Y = TargetY;
                AdvanceWaypoint();
            }
            else
            {
                Translate(delta);
            }
#if NEX_BETA
            RememberGlide(delta, dt);
#endif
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
#if NEX_BETA
        if (_drive != null)
        {
            _drive.Speed = _drive.TurnLoad = 0;
            _drive.Velocity = default;
        }
#endif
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
}
