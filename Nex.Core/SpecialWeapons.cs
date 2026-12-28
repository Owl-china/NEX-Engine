#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    internal bool AttachedBomb;
    internal bool BombDeathHandled;
    internal float NextStrikeCall,NextEruption;
    internal bool WeaponFlag(string? weapon,string flag) =>
        BattleRules.Active is {} rules && rules.Row(rules.Row(weapon)["Warhead"]).Has(flag);

    internal string? Designator(IDamageable? target)
    {
        if(target is not Structure || BattleRules.Active is not {} rules || !rules.Special.Has("Airstrikes",true))return null;
        string? gun=RankedWeapon("Secondary","EliteSecondary");
        return gun!=null && WeaponFlag(gun,"Airstrike") ? gun : null;
    }
    internal bool UsesContactRange(IDamageable target) =>
        Designator(target)!=null || BattleRules.Active?.Row(WeaponName).Has("CellRangefinding")==true ||
        WeaponFlag(WeaponName,"IvanBomb");

    internal bool IsRadiationSource => IsDeployed && BattleRules.Active is {} rules &&
        rules.Special.Has("Radiation",true) && rules.Row(WeaponName).Has("AreaFire") && rules.Row(WeaponName).Int("RadLevel")>0;

    public bool CanPlantBomb => BattleRules.Active?.Special.Has("TimedBombs",true)==true &&
        WeaponFlag(WeaponName,"IvanBomb");
    public bool CanDisarm => BattleRules.Active?.Special.Has("TimedBombs",true)==true &&
        WeaponFlag(WeaponName,"BombDisarm");
}

public sealed partial class GameWorld
{
    public sealed record TimedBomb(Unit Planter,IDamageable Target,float Detonation);
    private readonly List<TimedBomb> _timedBombs=new();
    public IReadOnlyList<TimedBomb> TimedBombs=>_timedBombs;
    private readonly List<(Unit Leader,Structure Target,float At,string Type,bool Elite,int Index)> _requests=new();
    public bool HasTimedBomb(IDamageable target)
    {
        foreach(var item in _timedBombs)if(item.Target==target)return true;
        return false;
    }
    public bool BombCommand(Unit actor,IDamageable target)
    {
        if(actor==target||actor.IsDead||actor.Suspended||actor.IsLoaded||target.IsDead)return false;
        if(actor.CanDisarm)return HasTimedBomb(target);
        return actor.CanPlantBomb && actor.Ability?.Flag("AttackCursorOnFriendlies")==true &&
            actor.Allows(target) && !HasTimedBomb(target);
    }

    private bool RemoveBomb(IDamageable target)
    {
        if(target is Unit mobile)mobile.AttachedBomb=false;
        for(int i=0;i<_timedBombs.Count;i++)
            if(_timedBombs[i].Target==target)
            {
                _timedBombs.RemoveAt(i);
                return true;
            }
        return false;
    }

    public bool OrderDetonate(Unit actor)
    {
        if(BattleRules.Active is not {} rules || !rules.Combat.Has("CanDetonateTimeBomb"))return false;
        foreach(var b in _timedBombs)
            if(b.Target==actor && b.Planter.Owner==actor.Owner)
            {
                RemoveBomb(actor);
                IvanExplosion(b.Planter,actor,rules);
                return true;
            }
        return false;
    }

    private bool PlaceBomb(Unit source,IDamageable target,BattleRules rules)
    {
        if(!source.CanPlantBomb)return false;
        if(target is Unit or Structure && !HasTimedBomb(target) && source.ContactDistance(target)<=source.RangeAgainst(target))
        {
            _timedBombs.Add(new(source,target,MatchSeconds+rules.Combat.Frames("IvanTimedDelay")+1/WeaponTicks));
            if(target is Unit mobile)mobile.AttachedBomb=true;
            PresentContact(source,target,source.WeaponName);
        }
        source.Stop();
        return true;
    }

    private void IvanExplosion(Unit source,IDamageable target,BattleRules rules)
    {
        if(WarheadRules.Get(rules.Combat["IvanWarhead"]) is not {} head || target is Unit {IsLoaded:true})return;
        float x=target.CenterX,y=target.CenterY,damage=rules.Combat.Value("IvanDamage",450,0);
        if(!PresentExplosion(new(x,y),head.CellSpread*2,damage,source.WeaponName,head,head.Name))
            _effects.Add(new Effect(EffectKind.Explosion,x,y,head.CellSpread*2,1));
        DamageArea(source.Owner,x,y,damage,source.WeaponName,head,DeathCause.DeathExplosion,
            source.IsDead?null:source,rules,true);
    }

    private void ResolveBombDeath(Unit u)
    {
        if(u.BombDeathHandled||BattleRules.Active is not {} rules || !rules.Special.Has("TimedBombs",true))return;
        u.BombDeathHandled=true;
        if(u.CanPlantBomb && rules.Actor(u.ProfileType).Has("Explodes") && !u.AttachedBomb)
            IvanExplosion(u,u,rules);
    }

    private void TickBombs(BattleRules rules)
    {
        for(int i=_timedBombs.Count-1;i>=0;i--)
        {
            var b=_timedBombs[i];
            if(b.Target is Unit mobile && !_units.Contains(mobile) ||
                b.Target is Structure site && (!_structures.Contains(site)||_dismantled.Contains(site.Id)))
            {
                RemoveBomb(b.Target);
                continue;
            }
            if(!b.Target.IsDead && (b.Detonation>MatchSeconds || b.Target is Unit {IsLoaded:true}))continue;
            RemoveBomb(b.Target);
            IvanExplosion(b.Planter,b.Target,rules);
        }
    }

    private bool TryDisarm(Unit u)
    {
        if(!u.CanDisarm || u.Target is not {} target || !HasTimedBomb(target))return false;
        if(u.ContactDistance(target)<=u.AttackRange)
        {
            RemoveBomb(target);
            PushSound(Media.Report(u.WeaponName,null),(u.X,u.Y));
            u.Stop();
        }
        return true;
    }

    private bool Designate(Unit u,IDamageable target,BattleRules rules)
    {
        if(target is not Structure b || u.Designator(target) is not {} gun)return false;
        if(u.NextStrikeCall>MatchSeconds || u.Owner==b.Owner || u.ContactDistance(b)>u.RangeAgainst(b))return true;
        var type=rules.Actor(u.ProfileType);
        string key=u.Elite?"Elite":"";
        var team=type[key+"AirstrikeTeamType"]??type["AirstrikeTeamType"];
        int count=type.Int(key+"AirstrikeTeam",type.Int("AirstrikeTeam"),0,64);
        if(team==null || count==0)return true;
        foreach(var mission in _flybys)
            if(mission.Leader==u && !mission.Fired)return true;
        foreach(var request in _requests)if(request.Leader==u)return true;
        u.NextStrikeCall=MatchSeconds+type.Frames(key+"AirstrikeRechargeTime",type.Int("AirstrikeRechargeTime"));
        PresentContact(u,b,gun);
        PushSound(Media.Cue(VoiceTypeOf(u),"VoiceSecondaryWeaponAttack"),(u.X,u.Y));
        for(int i=0;i<count;i++)
            _requests.Add((u,b,MatchSeconds+i*rules.Special.Frames("StrikeSpacingFrames",6),team,u.Elite,i));
        return true;
    }

    private static bool StrikeValid(Unit leader,Structure b,BattleRules rules) =>
        !b.IsDead && (!rules.Special.Has("RequireDesignator",true) ||
        !leader.IsDead&&!leader.IsLoaded&&!leader.Suspended&&leader.Target==b && b.Owner!=leader.Owner);

    // Creation is deferred until after the firing-unit iteration. Intercepted aircraft never
    // deliver their load. The initial launcher, projectile and warhead remain those of the MiG.
    private void DispatchStrikes(BattleRules rules)
    {
        for(int i=_requests.Count-1;i>=0;i--)
        {
            var job=_requests[i];
            if(job.At>MatchSeconds)continue;
            _requests.RemoveAt(i);
            if(!StrikeValid(job.Leader,job.Target,rules))continue;
            var target=job.Target;
            var flight=BeginFlyby(job.Leader.Owner,job.Type,"Airstrike",target.CenterX,target.CenterY,rules);
            if(flight==null)continue;
            flight.Leader=job.Leader;
            flight.Target=target;
            flight.Elite=job.Elite;
        }
    }

    private void StrikeRun(MissionFlight job,float distance,BattleRules rules)
    {
        if(job.Fired||job.Leader==null||job.Target==null)return;
        var target=job.Target;
        if(!StrikeValid(job.Leader,target,rules)){job.Fired=true;return;}
        var plane=job.Plane;
        var row=rules.Actor(plane.ProfileType);
        string? name=(job.Elite?row["ElitePrimary"]:null)??row["Primary"];
        if(WeaponRules.Get(name) is not {Damage:>0,Range:>0} gun || distance>gun.Range.Value)return;
        job.Fired=true;
        var proj=ProjectileRules.Get(gun.Projectile);
        var head=WarheadRules.Get(gun.Warhead);
        for(int i=0;i<gun.Burst;i++)
        {
            var shell=new Shell(plane.X,plane.Y,gun.Damage.Value,distance/Math.Max(.01f,proj?.Speed??45),
                target,shooter:plane,projectile:proj,warhead:head)
                {FiredWeapon=name,Originator=job.Leader,StartAltitude=plane.Altitude};
            _shells.Add(shell);
            PresentLaunch(shell,plane,i==0?Media.Report(name,null):null,i,gun.Burst);
        }
    }
}
#endif
