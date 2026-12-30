using System;
using System.Numerics;

namespace Nex.Core;

/// <summary>How ordered waypoints are advanced. Air targeting and ground occupancy are separate tests.</summary>
public enum MovementDriver { Infantry, Surface, FixedWing, Helicopter, Airship }

#if NEX_BETA
/// <summary>Who currently owns the unit's translation. A sea current or slip modifies ordinary motion.</summary>
public enum MotionOwner { Unit, Cargo, Deck, Path, Wind, Missile, Suspended, Death, Wildlife }
#endif

public sealed partial class Unit
{
    public MovementDriver Driver =>
#if NEX_BETA
        IsAircraft && !IsHelicopter && HoldsAltitude ? MovementDriver.Airship :
#endif
        IsAircraft
        ? IsHelicopter ? MovementDriver.Helicopter : MovementDriver.FixedWing
#if NEX_BETA
        : !IsVehicle ? MovementDriver.Infantry
#endif
        : MovementDriver.Surface;

#if NEX_BETA
    public MotionOwner PositionOwner
    {
        get
        {
            if (IsLoaded) return MotionOwner.Cargo;
            if (LiftedByVortex) return MotionOwner.Wind;
            if (InMotion) return MotionOwner.Path;
            if (IsMissileBody) return MotionOwner.Missile;
            if (IsDead) return MotionOwner.Death;
            if (IsWildlife) return MotionOwner.Wildlife;
            if (Suspended) return MotionOwner.Suspended;
            return IsDockedOnCarrier ? MotionOwner.Deck : MotionOwner.Unit;
        }
    }

    // An aircraft on the apron can reserve its cell while not participating in ground pushes.
    internal bool FreeOfGroundCells => ExternallyLifted || IsAirborne || IsDockedOnCarrier;
    internal bool FreeOfGroundPush => IsAirTarget || ExternallyLifted;
    internal bool AcceptsPath(bool airborne) => !IsAircraft && !IsAirTarget && (!airborne || !IsNaval || IsHovering);
#endif

    private void UpdateMoving(float dt)
    {
        switch (Driver)
        {
            case MovementDriver.FixedWing:
                UpdateFlight(dt);
                break;
            case MovementDriver.Helicopter:
#if NEX_BETA
                // A repeated waypoint must not consume the incoming velocity.
                while (_drive != null && _pathIndex + 1 < _path.Count && TargetX == X && TargetY == Y)
                    AdvanceWaypoint();
                if (ReverseRotor(TargetX, TargetY, ref dt)) break;
                if (_drive != null && _pathIndex + 1 < _path.Count)
                    PreviewRotorRoute(_path, _pathIndex, dt);
#endif
                UpdateHoverFlight(dt);
                break;
#if NEX_BETA
            case MovementDriver.Airship:
                MoveToHover(TargetX, TargetY, dt, false);
                break;
            case MovementDriver.Infantry:
                CheckMoveProgress(dt);
                if (WalkInfantry(TargetX, TargetY, MathF.Min(Speed, ColumnSpeed) * dt, dt))
                    AdvanceWaypoint();
                break;
#endif
            default:
                DriveSurface(dt);
                break;
        }
    }

    private void ChaseTarget(IDamageable target, float dx, float dy, float distance, float bearing, float dt)
    {
        var driver = Driver;
        if (driver is MovementDriver.FixedWing or MovementDriver.Helicopter or MovementDriver.Airship)
        {
#if NEX_BETA
            if (driver == MovementDriver.Helicopter)
            {
                if (ReverseRotor(target.CenterX, target.CenterY, ref dt)) return;
                if (_drive != null)
                {
                    MoveToHover(target.CenterX, target.CenterY, dt, true);
                    return;
                }
            }
#endif
            if (driver != MovementDriver.Helicopter && UpdateBombRunEscape(dt)) return;
            FlyTowards(bearing, dt, distance);
            if (driver == MovementDriver.Helicopter) _hoverTranslating = true;
            return;
        }

        float budget = Speed * dt * (_usesMotionRules ? 1f : 1.2f);
#if NEX_BETA
        if (driver == MovementDriver.Infantry)
        {
            var (x, y) = HasRemainingPath ? _path[_pathIndex] : (target.CenterX, target.CenterY);
            if (WalkInfantry(x, y, budget, dt) && HasRemainingPath) _pathIndex++;
            return;
        }
#endif
        ChaseSurface(dx, dy, distance, bearing, budget, dt);
    }

    private void Translate(Vector2 delta) => SetPosition(X + delta.X, Y + delta.Y);
    private static float NormalizeAngle(float angle) => MotionKinematics.Wrap(angle);
    private static float RotateTowards(float current, float target, float maxStep) =>
        MotionKinematics.Turn(current, target, maxStep);
    private static float MoveTowards(float current, float target, float maxStep) =>
        MotionKinematics.Approach(current, target, maxStep);
}

#if NEX_BETA
public sealed partial class GameWorld
{
    // One fixed step. Keep commands, weather damage, door animation, AI and the post-step
    // collision passes in their original order. A suspended unit must still age its smoke.
    private void StepUnitDrivers(float dt, int windDirection, float windStrength, bool mixedWind)
    {
        foreach (var unit in _units)
        {
            unit.AdvanceTransfer(dt);
            var owner = unit.PositionOwner;
            if (owner is MotionOwner.Cargo or MotionOwner.Wind or MotionOwner.Path or
                MotionOwner.Missile or MotionOwner.Suspended)
            {
                unit.ReleaseFlightField();
                unit.ReleaseDrive();
                unit.CurrentContact = null;
                unit.AdvanceDamageSmoke(dt);
                if (owner is MotionOwner.Wind or MotionOwner.Path) unit.BeginWorldStep();
                continue;
            }

            // Deck position is synchronized in UpdateAircraft. Death still needs the crash tick.
            unit.BeginWorldStep();
            PaceColumn(unit);
            AcquireOnMove(unit);
            if (unit.IsAircraft && unit.IsAirborne)
                unit.SetWindSpeedFactor(WindForces.SpeedFactor(unit.BodyAngle, windDirection,
                    mixedWind ? WindStrengthAt(unit.X, unit.Y) : windStrength));

            bool wasDeployed = unit.IsDeployed, wasIdle = unit.State == UnitState.Idle;
            if (_plans.Count != 0 && unit.IsHelicopter && unit.HasDrive && unit.State == UnitState.Moving &&
                _plans.TryGetValue(unit, out var plan) && plan.Index + 1 < plan.Nodes.Length)
                unit.PreviewRotorRoute(plan.Nodes, plan.Index, dt);
            unit.Update(dt);
            if (unit.Ship.Class != ShipClass.None)
            {
                if (Sea?.Gyre is {} gyre) StepSeaGyre(unit, gyre, dt);
                else unit.CurrentContact = null;
            }
            TrackWater(unit);
            if (!unit.IsVehicle && !wasIdle && unit.State == UnitState.Idle) unit.NeedsInfantrySlot = true;
            if (unit.IsDeployed != wasDeployed && !unit.IsDead)
                PushSound(Media.Cue(unit.Type, unit.IsDeployed ? "DeploySound" : "UndeploySound",
                    UnitSounds.Deploy(unit.Type, unit.IsDeployed)), (unit.X, unit.Y));
        }

        StepVortexUnits(dt);
        StepUnitMotions(dt);
        StepVortexPlants();
    }
}
#endif
