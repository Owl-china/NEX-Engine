#if NEX_BETA
using System;

namespace Nex.Core;

public sealed partial class Unit
{
    private float _previousX, _previousY;
    private bool _sampled;
    private bool _pivoting;
    private float _rollingAngle;
    private float _recovery;
    private float _recoveryLeft;
    private float _outsideRange;
    private IDamageable? _movingTarget;
    public IDamageable? MovingTarget => State == UnitState.Moving ? _movingTarget : null;
    public bool FireOnMove { get; private set; }
    internal bool UsesMotion => _usesMotionRules;
    internal float ScanDelay;
    internal float ColumnSpeed = float.PositiveInfinity;
    internal bool CanReuseRoute => State == UnitState.Moving && HasRemainingPath &&
        !_sidestepping && !NeedsDetour && !NeedsResume && !NeedsSidestep && _blockedTime == 0f;
    internal Pathfinder? TerrainProbe;

    internal void BeginWorldStep()
    {
        _previousX = X;
        _previousY = Y;
        _previousAltitude = Altitude;
        _previousTerrainBelow = TerrainBelow;
        _sampled = true;
    }

    /// <summary>转向、等路和只有移动指令时还没有发生位移。</summary>
    public bool MovedThisStep => _sampled && (X != _previousX || Y != _previousY);

    public (float X, float Y) RenderPosition(float fraction)
    {
        if (WalkingDoor)
            return DoorPosition(fraction);
        if (!_sampled || IsDead || IsLoaded || IsDockedOnCarrier || IsTeleporter ||
            MathF.Abs(X - _previousX) + MathF.Abs(Y - _previousY) > 0.75f)
            return (X, Y);
        return (_previousX + (X - _previousX) * fraction, _previousY + (Y - _previousY) * fraction);
    }

    internal void TrackWhileMoving(IDamageable? target)
    {
        if (ReferenceEquals(_movingTarget, target)) return;
        _movingTarget = target;
        if (FireOnMove && State == UnitState.Moving)
        {
            _shotReleased = true;
            AttackAnimTime = 0f;
        }
    }

    private void BeginDrive()
    {
        BridgeWork=null;
        EndPostSearch();
        if (_drive != null) _drive.Extending = _drive.Sliding = false;
        _pivoting = false;
        ColumnSpeed = float.PositiveInfinity;
        ScanDelay = 0f;
        if (FireOnMove)
        {
            if (State != UnitState.Moving)
            {
                _movingTarget = Target is Unit enemy && enemy.Owner != Owner ? enemy : null;
                if (_movingTarget == null) _shotReleased = true;
            }
        }
    }

    // 短暂越界时保持朝向。目标停在射程外则恢复追击，避免一直等在原地。
    private bool KeepRange(float distance, float reach, float dt)
    {
        if (distance <= reach)
        {
            _outsideRange = 0f;
            return true;
        }
        _outsideRange += dt;
        return _withinRange && _outsideRange < 0.12f && distance <= reach + RangeHysteresis;
    }

    internal bool RouteIsOpen(Pathfinder finder)
    {
        var x = X;
        var y = Y;
        for (int i = _pathIndex; i < _path.Count; i++)
        {
            var next = _path[i];
            if (!finder.ClearFrom(this, x, y, next.X, next.Y, terrainOnly: false)) return false;
            (x, y) = next;
        }
        return true;
    }

    private void AimOnMove(float dt)
    {
        if (!FireOnMove || _movingTarget is not Unit target || target.IsDead || target.IsLoaded)
        {
            _turretAngle = RotateTowards(_turretAngle, _bodyAngle, _turretStepRate * dt);
            return;
        }

        float dx = target.X - X, dy = target.Y - Y;
        var angle = MathF.Atan2(dy, dx);
        _turretAngle = RotateTowards(_turretAngle, angle, _turretStepRate * dt);
        var range = RangeAgainst(target);
        if (dx * dx + dy * dy <= range * range)
            UpdateWeaponCycle(target, angle, dt);
    }

    // 大角度命令在车头对齐前保持原地。小角度使用车头方向，路口前提前转向。
    private float DriveHeading(float bearing, float distance, float dt)
    {
        if (RequiresPivot)
            return StopAndFace(bearing, dt) ? bearing : float.NaN;
        if (_rollingAngle <= 0f || _sidestepping || TurnsWhileMoving || Gliding)
        {
            _bodyAngle = RotateTowards(_bodyAngle, bearing, _bodyStepRate * dt);
            return TurnsWhileMoving || Gliding || IsAligned(bearing) ? bearing : float.NaN;
        }
        var desired = bearing;
        var lead = MathF.Min(0.45f, Speed * _rollingAngle / _bodyStepRate);
        if (!_pivoting && distance < lead && _pathIndex + 1 < _path.Count)
        {
            var next = _path[_pathIndex + 1];
            var turn = NormalizeAngle(MathF.Atan2(next.Y - TargetY, next.X - TargetX) - bearing);
            if (MathF.Abs(turn) <= _rollingAngle)
                desired += turn * (1f - distance / lead) * 0.5f;
        }
        if (MathF.Abs(NormalizeAngle(bearing - _bodyAngle)) > _rollingAngle)
            _pivoting = true;
        _bodyAngle = RotateTowards(_bodyAngle, _pivoting ? bearing : desired, _bodyStepRate * dt);
        if (IsAligned(bearing))
        {
            _pivoting = false;
            return bearing;
        }
        if (_pivoting) return float.NaN;
        return _bodyAngle;
    }

    private bool SafeArc(float x, float y) => TerrainProbe is null ||
        (TerrainProbe.CanSlide(this, x, y, terrainOnly: true) &&
         TerrainProbe.ClearFrom(this, x, y, TargetX, TargetY));
}
#endif
