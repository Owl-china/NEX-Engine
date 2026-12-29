#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    public int StrikeSlot {get;private set;}=-1;
    internal float BayHeight;
    internal void LeaveBay(int slot,float initialHeight)
    {
        StrikeSlot=slot;
        Altitude=initialHeight;
        TakeOff();
    }
}

public sealed partial class GameWorld
{
    // Custom bays belong to the internal strike group, never to the purchased deck slots.
    internal static (int Index,float X,float Y,float Height) StrikePad(Unit mother,int slot,bool returning)
    {
        if(ModelLayout.Bay(mother.Type,slot) is not {} bay)
            return CarrierPadPosition(mother,returning?0:slot%Math.Max(1,UnitArtRules.DeckPadCountFor(mother.Type)));
        var (sn,cs)=MathF.SinCos(mother.BodyAngle);
        float scale=UnitArtRules.ModelScaleFor(mother.Type)/UnitArtRules.DefaultModelScale;
        var p=ModelLayout.For(mother.Type)?.DeckGame(bay,scale)??bay*scale;
        return (slot,mother.X+cs*p.X-sn*p.Y,mother.Y+sn*p.X+cs*p.Y,mother.Altitude+p.Z);
    }
    private sealed class HangarSlot
    {
        public Unit? Plane;
        public float ReadyAt;
    }
    private readonly Dictionary<Unit,HangarSlot[]> _hangars = new();
    private readonly List<Unit> _lostCarriers = new();

    // Spawned planes return to the internal hangar. Purchased aircraft keep every deck pad.
    private void UpdateStrikeGroups()
    {
        if (_hangars.Count==0) return;
        foreach (var (carrier,slots) in _hangars)
        {
            if (carrier.IsDead || FindUnit(carrier.Id)!=carrier || carrier.Ability is not {Craft:{} type} rule)
            {
                _lostCarriers.Add(carrier);
                continue;
            }
            float range=rule.Number("StrikeRange");
            var target=carrier.Target;
            bool launch=target is {IsDead:false} && !carrier.Suspended && carrier.Allows(target)
                && DistanceSquaredTo(carrier,target.CenterX,target.CenterY)<=range*range;
            for (int i=0;i<slots.Length;i++)
            {
                var slot=slots[i];
                if (slot.Plane is {} plane)
                {
                    if (plane.IsDead || plane.Owner!=carrier.Owner)
                    {
                        slot.ReadyAt=MatchSeconds+rule.Number("ReplacementFrames")/WeaponTicks;
                        slot.Plane=null;
                    }
                    else if (plane.IsDockedOnCarrier)
                    {
                        _returningAircraft.Remove(plane.Id);
                        _rearmTimers.Remove(plane.Id);
                        RemoveUnit(plane);
                        slot.ReadyAt=MatchSeconds+rule.Number("RecoveryFrames")/WeaponTicks;
                        slot.Plane=null;
                    }
                    else if (!plane.IsLanding && !plane.NeedsRearm && !_returningAircraft.Contains(plane.Id))
                    {
                        if (!launch) { plane.Stop(); _returningAircraft.Add(plane.Id); }
                        else if (plane.Target!=target) plane.Attack(target!);
                    }
                    continue;
                }
                if (!launch || slot.ReadyAt>MatchSeconds || UnitRules.Get(type) is not {Aircraft:true} ||
                    WeaponRules.Get(rule.Text("StrikePayload")) is not {Damage:{} damage,Range:{} distance,Cooldown:{} cooldown} w) continue;
                if(carrier.SpawnPool?.TryDispatch(SpawnFrame)==false)continue;
                var pad=StrikePad(carrier,i,false);
                var strike=Spawn(type,carrier.Owner,pad.X,pad.Y,DefaultSpeed(type),rule.Number("StrikeHP"));
                strike.ConfigureAircraft(strike.FlightAltitude,1,0);
                strike.ConfigureAircraftWeapons(damage,distance,cooldown,ProjectileRules.Get(w.Projectile),
                    WarheadRules.Get(w.Warhead),0,0,0,null,null);
                strike.ConfigureWeaponName(w.Name);
                strike.IsStrikeCraft=true;
                strike.ConfigureSpawned(true);
                strike.SetHomeCarrier(carrier.Id);
                strike.SetBodyAngle(carrier.BodyAngle);
                strike.LeaveBay(i,ModelLayout.Bay(carrier.Type,i)!=null?pad.Height:0);
                strike.Attack(target!);
                slot.Plane=strike;
            }
        }
        foreach (var lost in _lostCarriers) _hangars.Remove(lost);
        _lostCarriers.Clear();
    }

    private void AddHangar(Unit carrier, AbilityRule rule)
    {
        var slots=new HangarSlot[(int)Math.Min(32,rule.Number("StrikeCount"))];
        for (int i=0;i<slots.Length;i++) slots[i]=new();
        _hangars[carrier]=slots;
    }

    private readonly Dictionary<Unit,float> _passengerReady = new();
    private void FireOpenWeapons(Unit transport)
    {
        if (transport.IsDead || transport.IsLoaded || transport.Suspended || transport.Ability is not {Open:true} rule) return;
        for(int seat=0;seat<transport.Cargo.Count;seat++)
        {
            var p=transport.Cargo[seat];
            if (_passengerReady.GetValueOrDefault(p)>MatchSeconds || p.IsDead || p.AttackDamage<=0) continue;
            var weapon=WeaponRules.Get(p.OpenSeatWeapon());
            var mods=BattleRules.Active is {} db && db.Field.Has("PassengerBonuses",true) ? db.Combat : null;
            float range=(weapon?.Range ?? p.AttackRange)+(mods?.Value("OpenToppedRangeBonus",rule.PassengerBonus,0)??rule.PassengerBonus);
            bool Valid(IDamageable t) => !t.IsDead && t.Owner!=transport.Owner && p.CanFireFrom(t)
                && DistanceSquaredTo(transport,t.CenterX,t.CenterY)<=range*range
                && (t is not Unit enemy || !enemy.IsLoaded && !Concealed(enemy,transport.Owner) && !IsHiddenByGap(enemy));
            var aim=transport.Target ?? transport.MovingTarget;
            if (aim==null || !Valid(aim))
            {
                if (!ScanDue(transport)) continue;
                aim=null;
                float best=float.PositiveInfinity;
                foreach (var enemy in _units)
                {
                    if (!Valid(enemy)) continue;
                    var d=DistanceSquaredTo(transport,enemy.X,enemy.Y);
                    if (d<best) { aim=enemy; best=d; }
                }
            }
            if (aim==null) continue;
            var projectile=weapon==null ? p.Projectile : ProjectileRules.Get(weapon.Projectile);
            var warhead=weapon==null ? p.Warhead : WarheadRules.Get(weapon.Warhead);
            float travel=MathF.Sqrt(DistanceSquaredTo(transport,aim.CenterX,aim.CenterY))/Math.Max(.01f,projectile?.Speed??45);
            int count=weapon?.Burst??p.SalvoCount;
            string? id=weapon?.Name??p.WeaponName;
            float power=weapon?.Damage is {} value ? value*p.DamageBonus : p.AttackDamage;
            if(mods!=null)power=(int)(power*mods.Value("OpenToppedDamageMultiplier",1,0));
            for(int i=0;i<count;i++)
            {
                _shells.Add(new Shell(transport.X,transport.Y,power,travel,aim,false,transport,projectile,warhead)
                    {FiredWeapon=id});
                PresentLaunch(_shells[^1],transport,Media.Report(id,WeaponSounds.ForUnit(p,aim)),i,count,seat,
                    flash:i==0);
            }
            _passengerReady[p]=MatchSeconds+(weapon?.Cooldown*p.RateFactor??p.AttackCooldown);
        }
    }

    private void Refract(Shell shot,IDamageable impact)
    {
        if (shot.Shooter is not {} source || AbilityRules.WeaponFor(shot.FiredWeapon) is not {} rule ||
            WeaponRules.Get(rule.Text("ShrapnelWeapon")) is not {Range:{} radius,Damage:{} damage} fragment) return;
        int count=(int)rule.Number("ShrapnelCount");
        if (count<=0) return;
        var hits=new List<(IDamageable Victim,float Distance)>();
        void Consider(IDamageable t)
        {
            if (t==impact || t.IsDead || t.Owner==source.Owner || t is Unit {IsLoaded:true} or Unit {IsAirTarget:true} or Unit {IsSubmerged:true}) return;
            float dx=t.CenterX-impact.CenterX,dy=t.CenterY-impact.CenterY;
            float d=dx*dx+dy*dy;
            if (d<=radius*radius) hits.Add((t,d));
        }
        foreach (var u in _units) Consider(u);
        foreach (var b in _structures) Consider(b);
        hits.Sort((a,b)=>a.Distance!=b.Distance ? a.Distance.CompareTo(b.Distance) : a.Victim.Id.CompareTo(b.Victim.Id));
        for (int i=0;i<Math.Min(count,hits.Count);i++)
        {
            var target=hits[i].Victim;
            var projectile=ProjectileRules.Get(fragment.Projectile);
            float time=MathF.Sqrt(hits[i].Distance)/Math.Max(.01f,projectile?.Speed??45);
            _shells.Add(new Shell(impact.CenterX,impact.CenterY,damage,time,target,false,source,projectile,
                WarheadRules.Get(fragment.Warhead)){FiredWeapon=fragment.Name,Fragment=true});
            PresentLaunch(_shells[^1],source,origin:shot.Visual?.To??
                Media.TargetPoint(impact,impact.CenterX,impact.CenterY),flash:false);
        }
    }
}
#endif
