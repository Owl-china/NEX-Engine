#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    internal Structure? RepairDestination;
    internal float ServiceRange;

    internal bool HeadingForService(IDamageable? target) =>
        RepairDestination!=null && RepairDestination==target && RepairDestination.Owner==Owner;

    internal void ApproachService(Structure site,float reach)
    {
        RepairDestination=site;
        ServiceRange=reach;
        Attack(site);
        if(Target!=site) RepairDestination=null;
    }
}

public sealed partial class GameWorld
{
    private sealed class DockVisit(Unit vehicle,Structure building)
    {
        public readonly Unit Vehicle=vehicle;
        public readonly Structure Building=building;
        public double Frames;
        public bool InBay;
    }
    private readonly List<DockVisit> _visits=new();
    private readonly Dictionary<Structure,int> _dockedCounts=new();
    private readonly Dictionary<int,float> _airfieldRepair=new();

    public bool CanService(Unit u,Structure b) =>
        BattleRules.Active is {} rules && rules.Service.Has("DockRepairs",true) &&
        rules.Site(b.Type)?.Data is {} data && data.Has("UnitRepair") &&
        data.Int("NumberOfDocks",rules.Service.Int("FallbackDocks",1,0,64),0,64)>0 &&
        data.Has("Naval")==u.IsNaval && b.Owner==u.Owner && !b.IsDead && !b.IsUnderConstruction &&
        !u.IsDead && !u.IsLoaded && !u.Suspended && !u.IsAircraft && u.IsVehicle &&
        (u.Hp<u.MaxHp || u.Infested) && rules.Actor(u.ProfileType).Has("Repairable",true);

    public bool OrderService(Unit u,Structure b)
    {
        if(!CanService(u,b) || BattleRules.Active is not {} rules) return false;
        foreach(var entry in _visits)
            if(entry.Vehicle==u && entry.Building==b && u.Target==b) return true;
        if(u.Type==ProductCatalog.HarvesterType)CancelHarvest(u);
        _plans.Remove(u);
        u.ApproachService(b,rules.Service.Value("DockReach",1,.1f,5));
        if(u.Target!=b)return false;
        _visits.RemoveAll(v=>v.Vehicle==u);
        _visits.Add(new(u,b));
        return true;
    }

    public int UnitRepairPrice(Unit u) =>
        BattleRules.Active is {} rules ? rules.RepairPrice(rules.Actor(u.ProfileType).Int("Cost",0,0),(int)u.MaxHp) : 0;

    private void PayAndHeal(Unit u,BattleRules rules)
    {
        if(u.Infested)RepairInfestation(u);
        if (u.Hp>=u.MaxHp || !TrySpendCredits(u.Owner,UnitRepairPrice(u)))return;
        u.Heal(rules.RepairStep);
    }

    private void ServiceDocks(float dt,BattleRules rules)
    {
        if(_visits.Count==0)return;
        _dockedCounts.Clear();
        double duration=Math.Max(1,Math.Ceiling(rules.General.Number("URepairRate",.016,0,100)*60*WeaponTicks));
        for(int i=0;i<_visits.Count;i++)
        {
            var v=_visits[i];
            var u=v.Vehicle;
            var b=v.Building;
            if (u.Target!=b || !u.HeadingForService(b) || (!u.Suspended && !CanService(u,b)) ||
                b.IsDead || u.IsDead || u.IsLoaded || !_structures.Contains(b) || !_units.Contains(u))
            {
                if(u.RepairDestination==b)
                {
                    u.RepairDestination=null;
                    if(u.Target==b && !u.IsDead)u.Stop();
                }
                _visits.RemoveAt(i--);
                continue;
            }
            if (u.Suspended || !IsOperational(b) || u.ContactDistance(b)>u.ServiceRange)continue;
            int count=_dockedCounts.GetValueOrDefault(b);
            int slots=rules.Site(b.Type)!.Data.Int("NumberOfDocks",rules.Service.Int("FallbackDocks",1,0,64),0,64);
            if(count>=slots)continue;
            _dockedCounts[b]=count+1;
            v.Frames+=dt*WeaponTicks;
            if(!v.InBay)
            {
                v.InBay=true;
                RepairInfestation(u);
            }
            while(v.Frames>=duration && u.Hp<u.MaxHp)
            {
                v.Frames-=duration;
                PayAndHeal(u,rules);
            }
            if(u.Hp>=u.MaxHp && !u.Infested)
            {
                u.Stop();
                _visits.RemoveAt(i--);
            }
            else u.NoteNextRepair((float)((duration-v.Frames)/WeaponTicks),rules.RepairStep);
        }
    }

    // The IFV uses the same gun (and cadence) for directed and opportunistic repairs.
    private void ServiceVehicles(BattleRules rules)
    {
        foreach(var medic in Candidates(UnitWork.Ifv))
        {
            if(!medic.RepairsVehicles || medic.IsDead || medic.IsLoaded || medic.Suspended ||
                medic.HeadingForService(medic.Target) || WeaponRules.Get(medic.WeaponName)?.Damage is not <0)continue;
            float reach=medic.AttackRange*medic.AttackRange;
            var target=medic.Target as Unit;
            if(target!=null && !medic.CanRepair(target)){medic.Stop();continue;}
            if(target==null)
            {
                if(medic.State!=UnitState.Idle || !rules.Service.Has("AutoRepair",true) ||
                    medic.NextRepairAt>MatchSeconds || !ScanDue(medic))continue;
                float best=reach;
                foreach(var candidate in _units)
                {
                    if(!medic.CanRepair(candidate))continue;
                    float distance=DistanceSquaredTo(medic,candidate.X,candidate.Y);
                    if(distance>best)continue;
                    best=distance;
                    target=candidate;
                }
            }
            if(target==null || DistanceSquaredTo(medic,target.X,target.Y)>reach)continue;
            float amount=-WeaponRules.Get(medic.WeaponName)!.Damage!.Value*medic.DamageBonus;
            if(medic.NextRepairAt<=MatchSeconds)
            {
                RepairInfestation(target);
                target.Heal(amount);
                RepairCue(medic);
                medic.NextRepairAt=MatchSeconds+medic.AttackCooldown;
            }
            if(target.Hp<target.MaxHp)target.NoteNextRepair(medic.NextRepairAt-MatchSeconds,amount);
        }
    }

    internal float GroundSupplySeconds(Unit u,BattleRules rules)
    {
        if(u.HomeCarrierId!=null)
        {
            if(u.IsSpawned && FindCarrier(u.HomeCarrierId) is {} ship &&
                rules.Actor(ship.ProfileType) is {} data && data["SpawnReloadRate"]!=null)
                return Math.Max(1/WeaponTicks,data.Frames("SpawnReloadRate"));
            return BaseRearmSecondsFor(u,AircraftWeaponKind.Ground);
        }
        // Retail ReadDouble scans into a float first. ReloadRate=.3 widens
        // to 0.3000000119 (270 frames); direct double/chop would yield 269.
        double minutes=rules.General.Value("ReloadRate",.3f,0,100);
        return Math.Max(1,(int)(minutes*60*WeaponTicks))/WeaponTicks;
    }

    private void ServiceParkedPlane(Unit u)
    {
        bool parked=!u.IsLanding && u.ParkedPadIndex>=0 && u.Altitude<=.01f && u.HomeCarrierId==null;
        if(!parked || BattleRules.Active is not {} rules || !rules.Service.Has("AircraftSupply",true) ||
            u.Hp>=u.MaxHp || FindHomeAirfield(u) is not {} site || rules.Site(site.Type)?.Data.Has("UnitReload")!=true)
        {
            _airfieldRepair.Remove(u.Id);
            return;
        }
        if(!_airfieldRepair.TryGetValue(u.Id,out float next))next=MatchSeconds+GroundSupplySeconds(u,rules);
        if(next<=MatchSeconds)
        {
            if(!u.NeedsRearm && IsOperational(site))PayAndHeal(u,rules);
            next=MatchSeconds+GroundSupplySeconds(u,rules);
        }
        _airfieldRepair[u.Id]=next;
    }
}
#endif
