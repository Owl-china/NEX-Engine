#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // The same count covers a standing soldier and a destination claimed on the way in.
    private bool ReservedByOther(Unit u, (int X, int Y) cell) =>
        _reservations.TryGetValue(cell, out int n) &&
        (n > 1 || u.SlotChanges != _slotChanges || u.LastReservation != cell);

    internal bool NeedsPost(Unit u)
    {
        RefreshReservations();
        return ReservedByOther(u, SubCell(u.X, u.Y));
    }

    internal List<(int X, int Y)>? FindPost(Unit u, IDamageable? target, float reach, int budget)
    {
        float min = target == null ? 0f : u.MinimumAgainst(target);
        return _infantryPathfinder.FindInfantryStop(u, (x, y) =>
            !ReservedByOther(u, (x, y)) &&
            (target == null || Unit.PostInRange((x + .5f) / 2, (y + .5f) / 2, target, reach, min)), budget);
    }
}

public sealed partial class Unit
{
    // Moving means deploy on arrival. Attacking keeps the live target and the original guard order.
    internal bool SeekingPost { get; private set; }
    internal (float X, float Y)? PostGoal => SeekingPost && HasRemainingPath ? _path[^1] : null;
    private float _postRetry;

    internal static bool PostInRange(float x, float y, IDamageable target, float reach, float min)
    {
        float dx = x - target.CenterX, dy = y - target.CenterY;
        float d2 = dx * dx + dy * dy;
        if (d2 > reach * reach) return false;
        if (min <= 0) return true;
        return target is Structure s ? GameWorld.DistanceToStructure(x, y, s) >= min : d2 >= min * min;
    }

    private void EndPostSearch()
    {
        if (!SeekingPost) return;
        SlotChanged();
        SeekingPost = false;
        IsChasing = false;
        _path.Clear();
        _pathIndex = 0;
        ResetTrafficState();
    }

    private bool SeekPost(IDamageable? target, float reach)
    {
        if (IsVehicle || HasJetpack || IsDeployed || TerrainProbe == null ||
            BattleRules.Active is not { InfantryExclusivePosts: true } rules) return false;
        var world = TerrainProbe.World;
        if (!world.NeedsPost(this)) return false;

        var path = world.FindPost(this, target, reach, rules.InfantryPostSearch);
        ResetTrafficState();
        _path.Clear();
        _pathIndex = 0;
        if (path != null) new WaypointSource(path, 2).CopyTo(_path);
        _postRetry = rules.InfantryPostRetry;
        _shotReleased = true;
        _firePoseAge = float.PositiveInfinity;
        _holdingPosition = false;
        if (target == null)
        {
            State = UnitState.Moving;
            (GoalX, GoalY) = path == null ? (X, Y) : _path[^1];
            (TargetX, TargetY) = path == null ? (X, Y) : _path[0];
        }
        else IsChasing = true;
        SlotChanged();
        SeekingPost = true;
        return true;
    }

    // Only a completed walk can lead to deployment or a shot. The caller rechecks the
    // booking before committing, including after a blocked path or a moving target.
    private bool AdvancePost(float dt, IDamageable? target, float reach)
    {
        if (BattleRules.Active is { InfantryExclusivePosts: true } rules)
        {
            if (PostGoal is not {} goal)
            {
                if ((_postRetry -= dt) > 0) return true;
            }
            else if (target == null || PostInRange(goal.X, goal.Y, target, reach, MinimumAgainst(target)))
            {
                var next = _path[_pathIndex];
                float x = X, y = Y;
                if (WalkInfantry(next.X, next.Y, Speed * dt, dt) && X == next.X && Y == next.Y)
                {
                    if (++_pathIndex < _path.Count)
                    {
                        if (target == null) (TargetX, TargetY) = _path[_pathIndex];
                        return true;
                    }
                }
                else if (X != x || Y != y)
                {
                    _postRetry = rules.InfantryPostRetry;
                    return true;
                }
                else if ((_postRetry -= dt) > 0) return true;
            }
        }
        EndPostSearch();
        return false;
    }
}
#endif
