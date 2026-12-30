#if NEX_BETA
using System;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // Rebind in place between frames. Do not respawn units, transfer owners or touch order queues.
    public void RefreshStudioUnits()
    {
        foreach(var unit in Units)
        {
            if(unit.IsDead || unit.IsCrashing)continue;
            string type=unit.ProfileType;
            if(OriginalUnits.Active?.FindType(type)==null)continue;
            var vehicle=UnitRules.Get(type);
            var infantry=InfantryRules.Get(type);
            if(vehicle==null && infantry==null)continue;
            var stats=GetCombatStats(type);
            var name=vehicle?.PrimaryWeapon??infantry?.PrimaryWeapon;
            var weapon=WeaponRules.Get(name);
            unit.RebindStudio(stats,infantry?.Speed??vehicle!.Speed,vehicle);
            unit.ConfigureWeaponName(name);
            unit.ConfigureSalvo(Math.Max(vehicle?.Salvo??1,weapon?.Burst??1));
            unit.ConfigureTurnWhileMoving(vehicle?.TurnWhileMoving??false);
            unit.ConfigureSizeAndWeight(vehicle?.Size??3,vehicle?.Weight??3.5f);
            ConfigureLoadout(unit,type,weapon);
        }
    }
}

public sealed partial class Unit
{
    internal void RebindStudio((float MaxHp,float Range,float Damage,float Cooldown) stats,float speed,UnitRule? rule)
    {
        // Preserve the fraction of remaining health. Never revive a destroyed actor.
        if(stats.MaxHp>0 && stats.MaxHp!=MaxHp && MaxHp>0)
        {
            Hp=Math.Clamp(Hp/MaxHp,0,1)*stats.MaxHp;
            MaxHp=stats.MaxHp;
        }
        _baseSpeed=speed;
        _flight=rule?.Flight??FlightTuning.Default;
        if(IsAircraft && rule!=null)
        {
            // Preserve momentum and orders on ordinary value edits. A change
            // of driver alone invalidates its transient guidance state.
            if (_drive?.Profile.Float!=rule.Drive?.Float)
            {
                _drive=rule.Drive is {} next ? new DriveState(next) : null;
                if (HoldsAltitude) _orbiting=false;
                _reversal=null;
            }
            else if (_drive!=null)
                _drive.Profile=rule.Drive!;
            // Keep the incoming course when a live edit releases an active pause.
            // ReverseRotor will resume on the next simulation tick.
            ConfigureAircraftFlight(rule.AircraftArriveRadius, rule.BombRunDistance,
                rule.BombReleaseCone, rule.LoiterSeconds);
            bool cruising=_altitudeTarget>=_flightAltitude-.001f&&!IsLanding;
            _flightAltitude=MathF.Max(.5f,rule.FlightAltitude);
            if(cruising)_altitudeTarget=_flightAltitude;
        }
        ConfigureMotionRates(rule,UnitCatalog.BodyTurnRateFor(ProfileType),UnitCatalog.TurretTurnRateFor(ProfileType),
            UnitCatalog.IdleTurretTurnRateFor(ProfileType));
        _baseRange=stats.Range;_baseDamage=stats.Damage;_baseCooldown=stats.Cooldown;
        if(!IsDeployed)RestoreStandingWeapon();
    }
}
#endif
