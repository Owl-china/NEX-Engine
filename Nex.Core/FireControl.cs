#if NEX_BETA
using System;

namespace Nex.Core;

public sealed partial class Unit
{
    private bool _stayOnGuard;
    internal void PassiveAttack(IDamageable target)
    {
        Attack(target);
        _stayOnGuard=Target==target && BattleRules.Active is {} rules &&
            rules.Field.Has("PassiveApproach",true) && !rules.Actor(ProfileType).Has("CanApproachTarget",true);
    }

    internal bool EffectiveAgainst(IDamageable target,bool retaliation=false)
    {
        if(BattleRules.Active is not {} rules || HasStrikeGroup || CanPlantBomb ||
            target is Unit ship && Demolishes(ship) ||
            target is Structure && (HasC4 || Designator(target)!=null) ||
            WarheadAgainst(target) is not {} warhead)return true;
        int tier=target switch { Unit u=>u.ArmorTier,Structure b=>GameWorld.ArmorFor(b),_=>0 };
        return tier<=0 || warhead.AgainstTier(tier) >
            (retaliation?rules.ReturnFireThreshold:rules.GuardThreshold);
    }
}

public sealed partial class GameWorld
{
    // The normal scan and a hit response are distinct orders. Never replace
    // the player's current target, movement, work, or explicit stop.
    private void ReturnFire(Unit u,IDamageable source)
    {
        if(u.State!=UnitState.Idle || u.IsDead || u.IsLoaded || u.Suspended || u.IsAircraft ||
            u.Target!=null || u.ScanDelay>0 || u.IsInfiltrator || u.IsMindController ||
            u.AttackDamage<=0 || u.HasStrikeGroup || u.SpawnPool!=null || u.NeedsRearm ||
            source.IsDead || source.Owner==u.Owner || u.Type=="harv" || _retreatTimers.ContainsKey(u.Id) ||
            BattleRules.Active is not {} rules || !rules.Field.Has("Retaliate",true) ||
            !rules.Actor(u.ProfileType).Has("CanRetaliate",true))return;
        if(source is Unit attacker)
        {
            if(!u.CanTargetUnit(attacker) || !u.CanReachAircraft(attacker) || attacker.IsDockedOnCarrier ||
                Concealed(attacker,u.Owner) || IsHiddenByGap(attacker))return;
        }
        else if(source is not Structure || u.AirTargetsOnly || u.TargetsInfantryOnly ||
            u.HasC4 || !u.Allows(source))return;
        if(!u.EffectiveAgainst(source,true) || u.ContactDistance(source)<u.MinimumAgainst(source))return;
        u.PassiveAttack(source);
    }
}
#endif
