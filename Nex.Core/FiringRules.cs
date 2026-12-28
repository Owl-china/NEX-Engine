#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    internal string? OpenSeatWeapon() => Ability?.Text("OpenTransportWeapon") switch
    {
        "0" => RankedWeapon("Primary","ElitePrimary"),
        "1" => RankedWeapon("Secondary","EliteSecondary"),
        _ => Ability?.OpenWeapon
    };
    private float _guardRange = -1;
    internal void SetGuardRange(BattleRules rules)
    {
        var row=rules.Actor(ProfileType);
        ConfigureIntel(rules,row);
        if(rules.Field.Has("GuardRanges",true))
        {
            _guardRange=row.Value("GuardRange",0,0,1024);
            if(row.Has("DefaultToGuardArea") && rules.Intel.Has("AreaGuard",true))
            {
                float basis=_guardRange>0?_guardRange:Math.Max(WeaponRules.Get(row["Secondary"])?.Range??0,AttackRange);
                _guardRange=Math.Min(rules.Intel.Value("AreaMaximum",16,0,1024),
                    basis*rules.Intel.Value("AreaMultiplier",2,0,100));
            }
        }
        if(!rules.Field.Has("AutoRetreat"))CanRetreat=false;
    }
    // Guard range is a target acquisition limit, not a cap on manually ordered shots.
    internal float ScanRange(IDamageable target,float fallback)
    {
        if(_guardRange<0)return Ability==null?fallback:Math.Max(fallback,RangeAgainst(target));
        return _guardRange>0?_guardRange:RangeAgainst(target);
    }
    internal float? FixedScanRange(float fallback) =>
        _guardRange > 0 ? _guardRange : _guardRange < 0 && Ability == null ? fallback : null;

    internal float ScanBound(float fallback)
    {
        if(_guardRange>0)return _guardRange;
        float reach=Math.Max(AttackRange,HasAntiAirWeapon?_antiAirRange:0);
        reach=Math.Max(reach,Ability?.Number("StrikeRange")??0);
        reach+=Math.Max(0,Ability?.AirBonus??0);
        return _guardRange<0 ? Math.Max(reach,fallback) : reach;
    }
}

public sealed partial class GameWorld
{
    private sealed class OccupiedGun
    {
        public int Seat;
        public float Ready;
    }
    private readonly Dictionary<Structure,OccupiedGun> _occupiedWeapons=new();

    // VERA occupied_reach_cells + combat/rof: one rotating occupant,
    // a building-wide timer, one divide by crew count and another by the ROF factor.
    internal static float OccupantReach(Structure b,BattleRules rules) =>
        Math.Min(b.Width,b.Height)/2 + rules.Combat.Int("OccupyWeaponRange",5,0,1024);

    private void FireOccupied(Structure site,List<Unit> team,BattleRules rules)
    {
        if(!_occupiedWeapons.TryGetValue(site,out var state))_occupiedWeapons[site]=state=new();
        if(state.Ready>MatchSeconds || !IsOperational(site))return;
        int seat=state.Seat%team.Count;
        var u=team[seat];
        if(WeaponRules.Get(u.RankedWeapon("OccupyWeapon","EliteOccupyWeapon")) is not
            {Damage:{} damage,Cooldown:{} reload} weapon)
        {state.Seat=(seat+1)%team.Count;return;}
        float reach=OccupantReach(site,rules);
        float best=reach*reach;
        Unit? aim=null;
        foreach(var enemy in _units)
        {
            if(enemy.IsDead || enemy.IsLoaded || enemy.Owner==u.Owner || !u.CanTargetUnit(enemy) ||
                Concealed(enemy,u.Owner) || IsHiddenByGap(enemy))continue;
            float d=DistanceSquaredTo(enemy,site.CenterX,site.CenterY);
            if(d>best || d==best&&aim!=null)continue;
            best=d;
            aim=enemy;
        }
        if(aim==null)return;
        var projectile=ProjectileRules.Get(weapon.Projectile);
        // The building is the firer. The occupant rank selects the gun, not a second firepower stage.
        float power=(int)(damage*rules.Combat.Value("OccupyDamageMultiplier",1,0));
        float seconds=MathF.Sqrt(best)/Math.Max(.01f,projectile?.Speed??45);
        var shell=new Shell(site.CenterX,site.CenterY,power,seconds,aim,true,u,projectile,WarheadRules.Get(weapon.Warhead))
            {FiredWeapon=weapon.Name};
        _shells.Add(shell);
        PresentLaunch(shell,site,Media.Report(weapon.Name,null),passenger:seat);
        state.Seat=(seat+1)%team.Count;
        int ticks=(int)Math.Round(reload*WeaponTicks)/team.Count;
        double rate=rules.Combat.Value("OccupyROFMultiplier",1,0);
        if(rate>0)ticks=(int)(ticks/rate);
        state.Ready=MatchSeconds+Math.Max(1,ticks)/WeaponTicks;
    }

    internal static float WarpSeconds(BattleRules rules,float distance)
    {
        int leptons=(int)Math.Max(0,distance*256);
        int minimum=rules.General.Int("ChronoMinimumDelay",16,0);
        int factor=rules.General.Int("ChronoDistanceFactor",48,0);
        int ticks=rules.General.Has("ChronoTrigger",true) && factor>0 &&
            leptons>=rules.General.Int("ChronoRangeMinimum",0,0) ? leptons/factor : 0;
        return Math.Max(ticks,minimum)/WeaponTicks;
    }
}
#endif
