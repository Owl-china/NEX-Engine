#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    public bool Infested {get;internal set;}
    public bool Grappled {get;internal set;}
    internal float ParasiteReady;
    internal bool ParasiteAttack => BattleRules.Active?.Special.Has("Parasites",true)==true && WeaponFlag(WeaponName,"Parasite");
}

public sealed partial class GameWorld
{
    public sealed class Infestation(Unit eater,Unit victim,string weapon,float next)
    {
        public Unit Eater { get; }=eater;
        public Unit Victim { get; }=victim;
        internal readonly string Weapon=weapon;
        internal float Next=next;
    }
    private readonly List<Infestation> _infestations=new();
    public IReadOnlyList<Infestation> Infestations=>_infestations;
    private sealed class Wave(Unit source,IDamageable target,string name,float now)
    {
        internal Unit Source=source;
        internal IDamageable Target=target;
        internal string Name=name;
        internal float Next=now,Front,Back;
    }
    private readonly List<Wave> _waves=new();

    private bool TryParasite(Unit source,IDamageable target,string? name,BattleRules rules)
    {
        if(!source.ParasiteAttack || name==null)return false;
        if(target is not Unit victim || victim.IsDead || victim.IsLoaded || victim.Infested ||
            victim.IsInvulnerable || source.ParasiteReady>MatchSeconds)
        { source.Stop();return true; }
        var gun=WeaponRules.Get(name);
        if(gun==null || source.ContactDistance(victim)>source.RangeAgainst(victim))return true;
        var head=rules.Row(gun.Warhead);
        var data=rules.Actor(victim.ProfileType);
        bool grapple=head.Int("Paralyzes")>0;
        if(!data.Has("Parasiteable",true) || grapple && (!victim.IsNaval || data.Has("Organic")))
        {
            if(grapple && source.RankedWeapon("Secondary","EliteSecondary") is {} fallback &&
                WeaponRules.Get(fallback) is {Damage:>0} punch)
            {
                PresentContact(source,victim,fallback);
                DamageUnit(victim,punch.Damage.Value*victim.DamageMultiplierFor(WarheadRules.Get(punch.Warhead)),source,
                    new DamageOrigin(DeathCause.Direct,(source.X,source.Y),fallback,punch.Warhead));
                if(victim.IsDead)AwardKill(source,victim);
            }
            else source.Stop();
            return true;
        }
        PresentContact(source,victim,name);
        if(!victim.IsVehicle)
        {
            DamageUnit(victim,victim.Hp,source,new DamageOrigin(DeathCause.Direct,(source.X,source.Y),name,gun.Warhead));
            if(victim.IsDead)AwardKill(source,victim);
            return true;
        }
        if(victim==source || AirborneTarget(victim) || !rules.Row(name).Has("LimboLaunch"))return false;
        source.EnterCargo(victim.X,victim.Y);
        _selection.Remove(source);
        foreach(var group in _controlGroups.Values)group.Remove(source);
        victim.Infested=true;
        victim.Grappled=grapple;
        if(grapple)victim.Stop();
        _infestations.Add(new(source,victim,name,MatchSeconds+
            (grapple?rules.Special.Frames("GrappleFrames",30):0)));
        return true;
    }

    private void ReleaseParasite(int index,bool destroyed=false)
    {
        var entry=_infestations[index];
        _infestations.RemoveAt(index);
        var u=entry.Eater;
        var victim=entry.Victim;
        victim.Grappled=false;
        victim.Infested=false;
        if(u.IsDead)return;
        if(TryFindDropCell(u,(int)victim.X,(int)victim.Y,out var cell))u.ExitTransport(cell.X,cell.Y);
        else u.ExitTransport(victim.X,victim.Y);
        u.ParasiteReady=MatchSeconds+(BattleRules.Active?.Special.Frames("ParasiteRecoveryFrames",30)??0);
        if(destroyed)DamageUnit(u,u.MaxHp,null);
        else MarkUnitCell(u);
    }
    partial void ClearInfestation(Unit target)
    {
        for(int i=_infestations.Count-1;i>=0;i--)
            if(_infestations[i].Victim==target)ReleaseParasite(i);
    }

    private void RepairInfestation(Unit target)
    {
        if(!target.Infested || BattleRules.Active?.Special.Has("ClearParasiteOnRepair",true)!=true)return;
        for(int i=_infestations.Count-1;i>=0;i--)
            if(_infestations[i].Victim==target)ReleaseParasite(i,true);
    }

    private void TickParasites(BattleRules rules)
    {
        for(int i=_infestations.Count-1;i>=0;i--)
        {
            var e=_infestations[i];
            var u=e.Eater;
            var v=e.Victim;
            if(v.IsDead || u.IsDead || v.IsInvulnerable || !_units.Contains(v) || !_units.Contains(u))
            { ReleaseParasite(i);continue; }
            u.SetPosition(v.X,v.Y);
            if(e.Next>MatchSeconds || v.IsLoaded)continue;
            if(WeaponRules.Get(e.Weapon) is not {Cooldown:>0,Damage:>0} gun)
            { ReleaseParasite(i);continue; }
            e.Next=MatchSeconds+gun.Cooldown.Value;
            float damage=u.AttackDamage*v.DamageMultiplierFor(WarheadRules.Get(gun.Warhead));
            if(rules.Row(gun.Warhead).Has("Culling") &&
                v.Hp<=v.MaxHp*rules.Row("AudioVisual").Value(u.Elite?"ConditionYellow":"ConditionRed",u.Elite?.5f:.25f,0,1))
                damage=v.Hp;
            DamageUnit(v,damage,u,new DamageOrigin(DeathCause.Direct,(u.X,u.Y),e.Weapon,gun.Warhead));
            if(v.IsDead)
            {
                AwardKill(u,v);
                ReleaseParasite(i);
            }
        }
    }

    private bool TrySonic(Unit source,IDamageable target,string? name,BattleRules rules)
    {
        if(name==null||!rules.Special.Has("Sonic",true)||!rules.Row(name).Has("IsSonic"))return false;
        var w=WeaponRules.Get(name);
        var shot=new Shell(source.X,source.Y,w?.Damage??0,0,target,shooter:source,warhead:WarheadRules.Get(w?.Warhead))
            {FiredWeapon=name,Originator=source};
        PresentLaunch(shot,source,Media.Report(name,null));
        for(int i=0;i<(w?.Burst??1);i++)_waves.Add(new(source,target,name,MatchSeconds));
        return true;
    }

    private void TickWaves(BattleRules rules)
    {
        if(_waves.Count==0)return;
        float width=rules.Special.Value("SonicWidth",.65f,.01f,10);
        float step=rules.Special.Value("SonicStep",.05f,.001f,1);
        float length=rules.Special.Value("SonicLength",.1f,.001f,1);
        for(int i=_waves.Count-1;i>=0;i--)
        {
            var wave=_waves[i];
            var a=wave.Source;
            var b=wave.Target;
            if(a.IsDead || a.IsLoaded || WeaponRules.Get(wave.Name) is not {} gun)
            { _waves.RemoveAt(i);continue; }
            var head=WarheadRules.Get(gun.Warhead);
            float vx=b.CenterX-a.X,vy=b.CenterY-a.Y;
            float power=rules.Row(wave.Name).Value("AmbientDamage",gun.Damage??0);
            void Pulse(IDamageable victim)
            {
                DamageUnit(victim,power*ArmorModifier(victim,head),a,
                    new DamageOrigin(DeathCause.Splash,(a.X,a.Y),wave.Name,gun.Warhead));
                if(victim.IsDead)AwardKill(a,victim);
            }
            float mag=Math.Max(.001f,vx*vx+vy*vy);
            while(MatchSeconds>=wave.Next && wave.Back<=1)
            {
                wave.Next+=1/WeaponTicks;
                wave.Front+=step;
                wave.Back=Math.Max(0,wave.Front-length);
                if (b is Structure {IsDead:false} && wave.Front>=1 && wave.Back<=1) Pulse(b);
                foreach(var other in _units)
                {
                    if(other==a||other.IsDead||other.IsLoaded||AirborneTarget(other)||
                       other.ProfileType==a.ProfileType&&rules.Actor(a.ProfileType).Has("TypeImmune"))continue;
                    float dx=other.X-a.X,dy=other.Y-a.Y;
                    float t=(dx*vx+dy*vy)/mag;
                    if(t<wave.Back || t>wave.Front || t>1 || Math.Abs(dx*vy-dy*vx)>width*MathF.Sqrt(mag))continue;
                    if(other.Infested)ClearInfestation(other);
                    Pulse(other);
                }
            }
            if(wave.Back>1)_waves.RemoveAt(i);
        }
    }
}
#endif
