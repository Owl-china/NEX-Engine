#if NEX_BETA
using System;

namespace Nex.Core;

public enum FieldAbility { None, Repair, Pulse, Strike, Unload }

public sealed partial class GameWorld
{
    public FieldAbility AbilityFor(Unit u)
    {
        if (Avionics is not {Enabled:true, UnitAbilities:true} || u.Owner != Scenario.PlayerOwner ||
            u.IsDead || u.IsLoaded || u.Suspended || u.IsDockedOnCarrier) return FieldAbility.None;
        if (u.IsAircraft && u.MaxAmmo > 0) return FieldAbility.Strike;
        if (u.IsNaval && u.CargoCapacity > 0) return FieldAbility.Unload;
        if (u.CargoCapacity > 0 || !u.IsVehicle) return FieldAbility.Pulse;
        return FieldAbility.Repair;
    }

    public bool UseFieldAbility(Unit u,IDamageable? target=null)
    {
        if (Avionics is not {} c || u.AbilityReadyAt > MatchSeconds || FindUnit(u.Id) != u ||
            !u.Selectable || u.MovementControlled) return false;
        int cooldown;
        switch (AbilityFor(u))
        {
            case FieldAbility.Repair:
                if (u.Hp >= u.MaxHp) return false;
                u.Heal(u.MaxHp*c.RepairPercent*.01f);
                cooldown=c.RepairCooldown;
                break;
            case FieldAbility.Pulse:
                u.PulseUntil=MatchSeconds+c.ScanSeconds;
                cooldown=c.ScanCooldown;
                break;
            case FieldAbility.Unload:
                if (u.IsUnloading || !CanEditOrder(u,false,out _)) return false;
                OrderUnloadAll(u);
                if (!u.IsUnloading) return false;
                u.RapidUnload=true;
                u.UnloadDelay=c.UnloadMs*.001f;
                cooldown=c.UnloadCooldown;
                break;
            case FieldAbility.Strike:
                if (u.SelectedAmmo<=0 || target==null || target.Owner==u.Owner || target.IsDead ||
                    !u.CanEngage(u.WeaponKind,target)) return false;
                if (target is Unit foe && (FindUnit(foe.Id)!=foe || !Fog.IsVisible(foe) || IsHiddenByGap(foe) || Concealed(foe,u.Owner)))return false;
                if (target is Structure site && (FindStructure(site.Id)!=site || !Fog.IsVisible(site))) return false;
                // Aircraft still fly, aim, expend ammunition and produce damage through the normal attack path.
                OrderAttack(new[]{u},target);
                if (u.Target!=target) return false;
                u.PrepareStrike();
                cooldown=c.StrikeCooldown;
                break;
            default: return false;
        }
        u.AbilityReadyAt=MatchSeconds+cooldown;
        return true;
    }
}
#endif
