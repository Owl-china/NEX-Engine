#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private const int Commander=Scenario.PlayerOwner;
    public DrawerRules? Drawer {get;private set;}
    public int ProductionReserve {get;set;}
    public int RepairAt {get;set;}
    public bool ShedLoads {get;private set;}
    public readonly record struct Ruin(string Type,int X,int Y,float At);
    public readonly record struct Release(Unit Unit,ProductionBill Bill);
    public readonly List<Ruin> Ruins=new();
    public readonly Queue<Release> Releases=new();
    public readonly Dictionary<string,int> Built=new(),Lost=new(),RetiredKills=new();
    public readonly Dictionary<string,int> AssignedFactory=new();
    public readonly HashSet<string> Loops=new();
    public readonly HashSet<int> AutoTeams=new();
    private readonly Dictionary<int,Dictionary<string,int>> _rosters=new();
    private readonly List<Structure> _switches=new();
    private float _drawerNext;
    public void EnableDrawer(DrawerRules cfg)
    {
        if(Avionics is not {Enabled:true}||!cfg.Enabled)return;
        Drawer=cfg;ProductionReserve=cfg.Reserve;RepairAt=cfg.AutoRepair?cfg.RepairPercent:0;
    }
    internal int ProductionFunds(int owner)=>Math.Max(0,CreditsFor(owner)-
        (owner==Commander&&Drawer?.Orders==true?Math.Max(0,ProductionReserve):0));
    private static void AddCount(Dictionary<string,int> map,string id,int n=1)=>map[id]=map.GetValueOrDefault(id)+n;
    private void RecordRuin(Structure s)
    {
        if(Drawer is not {} cfg)return;
        AddCount(Lost,s.Type);
        if(cfg.Rebuild&&!s.IsUnderConstruction)
        {
            if(Ruins.Count>=cfg.LossSlots)Ruins.RemoveAt(0);
            Ruins.Add(new(s.Type,s.X,s.Y,MatchSeconds));
        }
    }
    public bool SetCircuit(Structure s,bool disconnect)
    {
        if(Drawer?.Priorities!=true||!OwnSite(s)||s.IsUnderConstruction||BuildingCatalog.Get(s.Type).Power>=0)return false;
        s.Isolated=disconnect;DistributePower();return true;
    }
    public bool PrioritizeCircuit(Structure s)
    {
        if(Drawer?.Priorities!=true||!OwnSite(s)||s.IsUnderConstruction||BuildingCatalog.Get(s.Type).Power>=0)return false;
        s.CircuitPriority=(s.CircuitPriority+1)%3;DistributePower();return true;
    }
    public void SetLoadShedding(bool active)
    {
        if(Drawer?.Priorities!=true)return;
        ShedLoads=active;DistributePower();
    }
    private void DistributePower()
    {
        _switches.Clear();
        int balance=0;
        foreach(var s in _structures)
        {
            if(s.Owner!=Commander)continue;
            s.Shed=false;
            if(s.IsDead||s.IsUnderConstruction||s.Isolated)continue;
            int power=BuildingCatalog.Get(s.Type).Power;
            balance+=power;
            if(power<0)_switches.Add(s);
        }
        if(!ShedLoads||balance>=0)return;
        _switches.Sort(static(a,b)=>a.CircuitPriority!=b.CircuitPriority?
            a.CircuitPriority.CompareTo(b.CircuitPriority):b.Id.CompareTo(a.Id));
        foreach(var s in _switches)
        {
            s.Shed=true;
            balance-=BuildingCatalog.Get(s.Type).Power;
            if(balance>=0)break;
        }
    }

    public int RepairAll(bool stop)
    {
        int count=0;
        if(Drawer?.AutoRepair!=true)return 0;
        if(stop)RepairAt=0;
        foreach(var s in _structures)
        {
            if(s.Owner!=Commander||s.IsDead||s.IsPacking||s.IsUnderConstruction)continue;
            if(stop){if(IsRepairing(s)){ToggleRepair(s);count++;}}
            else if(s.Hp<s.MaxHp&&!IsRepairing(s)&&ToggleRepair(s))count++;
        }
        return count;
    }

    private void RememberTeam(int group)
    {
        if(Drawer?.Reinforce!=true)return;
        AutoTeams.Remove(group);
        foreach(var j in _production)if(j.Bill?.Team==group)j.Bill.Team=0;
        var wanted=new Dictionary<string,int>();
        foreach(var u in _selection)
        {
            if(u.Owner!=Commander||u.IsDead)continue;
            var id=ProductCatalog.Get(u.ProfileType)!=null?u.ProfileType:u.Type;
            if(ProductCatalog.Get(id)!=null)AddCount(wanted,id);
        }
        if(wanted.Count==0)_rosters.Remove(group);
        else _rosters[group]=wanted;
    }
    public IEnumerable<int> SavedTeams=>_rosters.Keys;
    public IEnumerable<(string Type,int Count)> MissingMembers(int group)
    {
        if(!_rosters.TryGetValue(group,out var wanted))yield break;
        foreach(var (type,need) in wanted)
        {
            int missing=need;
            if(_controlGroups.TryGetValue(group,out var members))
                foreach(var u in members)
                    if(u.Owner==Commander&&!u.IsDead&&(u.Type==type||u.ProfileType==type))missing--;
            foreach(var j in _production)
                if(j.Bill?.Team==group&&j.UnitType==type&&JobOwner(j)==Commander)missing--;
            if(missing>0)yield return(type,missing);
        }
    }
    public int RefillTeam(int group)
    {
        if(Drawer?.Reinforce!=true)return 0;
        int queued=0;
        foreach(var (id,n) in MissingMembers(group))
            for(int i=0;i<n;i++)
            {
                if(DispatchProduct(id,null,group)==null)break;
                queued++;
            }
        return queued;
    }

    // Use the same producer and payment checks as a normal sidebar order.
    public ProductionBill? DispatchProduct(string type,(float X,float Y)? destination=null,int team=0)
    {
        if(Drawer is not {} cfg||ProductCatalog.Get(type)==null||
           destination is {} p&&(!cfg.DragDeploy||!IsInside(p.X,p.Y))||
           team!=0&&(!_rosters.ContainsKey(team)||!cfg.Reinforce))return null;
        if(ProductCatalog.IsCarrierDeckVariant(type))
        {
            var carrier=_units.Where(u=>u.Owner==Commander&&!u.IsDead&&!u.Suspended&&IsCarrier(u)&&ProductionQueueCount(u,type)<MaxProductionQueue)
                .MinBy(u=>ProductionQueueCount(u));
            if(carrier==null||!QueueSidebarUnit(carrier,type))return null;
        }
        else
        {
            Structure? best=null;int fewest=int.MaxValue;
            bool pinned=AssignedFactory.TryGetValue(type,out int id);
            foreach(var s in _structures)
            {
                if(s.Owner!=Commander||s.IsUnderConstruction||s.IsDead||s.IsPacking||!ProductCatalog.CanProduce(s.Type,type))continue;
                if(pinned&&s.Id==id){best=s;break;}
                if(ProductionQueueCount(s,type)>=MaxProductionQueue)continue;
                int jobs=ProductionQueueCount(s);
                bool offline=s.FactoryHeld||s.Disconnected;
                bool previousOffline=best!=null&&(best.FactoryHeld||best.Disconnected);
                if(best==null||!offline&&previousOffline||offline==previousOffline&&jobs<fewest){fewest=jobs;best=s;}
            }
            if(best==null||!QueueSidebarUnit(best,type))return null;
            if(pinned&&best.Id!=id)AssignedFactory.Remove(type);
        }
        var bill=_production[^1].Bill!;
        bill.Destination=destination;bill.Team=team;
        return bill;
    }

    public bool Expedite(ProductionBill bill)
    {
        if(Drawer?.Orders!=true)return false;
        int index=_production.FindIndex(j=>j.Bill==bill);
        if(index<0||JobOwner(_production[index])!=Commander)return false;
        var job=_production[index];
        int head=_production.FindIndex(j=>SameProducer(j,job));
        if(head!=index){_production.RemoveAt(index);_production.Insert(head,job);}
        bill.Held=false;return true;
    }

    private void DrawerTick()
    {
        if(Drawer is not {} cfg)return;
        if(ShedLoads)DistributePower();
        if(MatchSeconds<_drawerNext)return;
        _drawerNext=MatchSeconds+cfg.PollMs*.001f;
        for(int i=Ruins.Count-1;i>=0;i--)if(MatchSeconds-Ruins[i].At>cfg.RecentMs*.001f)Ruins.RemoveAt(i);
        if(cfg.AutoRepair && RepairAt>0)
            foreach(var s in _structures)
                if(s.Owner==Commander&&!s.IsDead&&!s.IsPacking&&!s.IsUnderConstruction&&
                    s.Hp<s.MaxHp*RepairAt*.01f&&!IsRepairing(s)&&
                    (BattleRules.Active is not {Repairs:true} rules || CreditsFor(s.Owner)>=rules.RepairStepCost(s)))
                    ToggleRepair(s);
        if(ProductionFunds(Commander)<=0)return;
        if(cfg.Reinforce)foreach(int group in AutoTeams)RefillTeam(group);
        if(cfg.Repeat)foreach(string type in Loops)
            if(QueuedCountFor(Commander,type)==0)DispatchProduct(type);
    }

    private (float X,float Y)? ReleaseProduct(Unit u,ProductionJob job)
    {
        if(Drawer is not {} cfg||u.Owner!=Commander||job.Bill is not {} bill)return null;
        AddCount(Built,job.UnitType);
        if(bill.Watched)Releases.Enqueue(new(u,bill));
        if(bill.Team!=0&&_rosters.ContainsKey(bill.Team))
        {
            if(!_controlGroups.TryGetValue(bill.Team,out var units))_controlGroups[bill.Team]=units=new();
            var lead=units.FirstOrDefault(m=>m.Owner==Commander&&!m.IsDead&&!m.IsLoaded);
            units.Add(u);
            if(cfg.AutoJoin&&lead!=null)return(lead.X,lead.Y);
        }
        return bill.Destination;
    }
}
#endif
