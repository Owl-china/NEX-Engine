#if NEX_BETA
using System;

namespace Nex.Core;

public sealed partial class Unit
{
    public float MinimumFireRange(IDamageable? target) =>
        target == null ? _currentWeapon?.MinimumRange ?? 0 : MinimumAgainst(target);

    // For structures the weapon's blind zone starts at the closest edge, just as in UpdateWeaponCycle.
    public bool InsideMinimumRange(IDamageable? target,float x,float y)
    {
        float min=MinimumFireRange(target);
        if (min<=0) return false;
        if (target!=null) return ContactDistance(target)<min;
        float dx=x-X,dy=y-Y;
        return dx*dx+dy*dy<min*min;
    }

    public bool MissingFlightAmmo(IDamageable? target) =>
        IsAircraft && !InfiniteAmmo && (target is Unit { IsAirTarget:true }
            ? AirAmmoMax>0 && AirAmmo<=0 : GroundAmmoMax>0 && GroundAmmo<=0);

    // New orders must not clear an existing route or interrupt rearming if the weapon cannot fire.
    public bool RejectWeaponOrder(IDamageable? target,float x,float y) =>
        MissingFlightAmmo(target) && BattleRules.Active?.Field.Has("KeepEmptyAircraftDocked",true)!=false ||
        Owner==Scenario.PlayerOwner && InsideMinimumRange(target,x,y) &&
            BattleRules.Active?.Field.Has("RejectCloseAttack",true)!=false;
}
#endif
