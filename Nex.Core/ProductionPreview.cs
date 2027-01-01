#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public enum LineDelay { None, NoProducer, Full, Held, Offline, Exit, Funds, Berth, Locked }
public readonly record struct ProductionEstimate(int Producer,int Ahead,float Work,float Wait,LineDelay Delay);
public readonly record struct GridEstimate(int Reserve,float? FirstDeficit);

public sealed partial class GameWorld
{
    private bool AvailableExit(Structure s,int owner) =>
        s.Owner==owner && !s.IsDead && !s.IsPacking && !s.IsUnderConstruction &&
        !s.Disconnected && !_erasing.ContainsKey(s);

    public bool CanSetPrimaryExit(Structure site) =>
        !site.PrimaryExit && AvailableExit(site,Commander) &&
        BattleRules.Active?.Options.Has("PrimaryExit",true)!=false &&
        ProductCatalog.ForFactory(BuildingCatalog.FactoryKind(site.Type)).Length>0 &&
        FindStructure(site.Id)==site;

    public bool SetPrimaryExit(Structure site)
    {
        if(!CanSetPrimaryExit(site))return false;
        var kind=BuildingCatalog.FactoryKind(site.Type);
        foreach(var s in _structures)
            if(s.Owner==Commander && BuildingCatalog.FactoryKind(s.Type)==kind)
                s.PrimaryExit=s==site;
        return true;
    }

    // Resolve only after payment. Queue ownership, work rate and refunds stay with the producer.
    private Structure ExitFactory(Structure producer,string type)
    {
        if(producer.PrimaryExit)return producer;
        foreach(var s in _structures)
            if(s.PrimaryExit && AvailableExit(s,producer.Owner) &&
               BuildingCatalog.FactoryKind(s.Type)==BuildingCatalog.FactoryKind(producer.Type) &&
               ProductCatalog.CanProduce(s.Type,type))return s;
        return producer;
    }

    public float WorkSecondsLeft(Structure site) => Math.Max(0,1-site.BuildProgress)*site.BuildSeconds/
        Math.Max(.001f,ConstructionSpeed(site));

    public float OnlineSecondsLeft(Structure site) => site.BuildProgress>=1 ? site.CommissionLeft :
        site.CommissionCost>=0 ? SiteOnlineSeconds : 0f;

    public float NewSiteSeconds(BuildingDefinition site) => NewSiteSeconds(Commander,site);

    private float NewSiteSeconds(int owner, BuildingDefinition site)
    {
        if (BattleRules.Active?.TimesBuilding(site.Type)!=true)
            return site.BuildSeconds/Math.Max(.001f,SpeedFactorFor(owner));
        return ConstructionSecondsFor(owner,site);
    }

    // Forecast at current speed. Aggregate simultaneous connections before testing the balance.
    private readonly List<(float Time,int Power)> _gridEvents=new();
    public GridEstimate PreviewGrid(BuildingDefinition site)
    {
        int power=PowerFor(Commander);
        float? deficit=power<0?0f:null;
        _gridEvents.Clear();
        foreach(var s in _structures)
        {
            if(s.Owner!=Commander || !s.IsUnderConstruction || s.IsDead || s.IsPacking ||
                s.SiteHeld || s.Disconnected)continue;
            _gridEvents.Add((WorkSecondsLeft(s)+OnlineSecondsLeft(s),BuildingCatalog.Get(s.Type).Power));
        }
        _gridEvents.Add((NewSiteSeconds(site)+SiteOnlineSeconds,site.Power));
        _gridEvents.Sort(static(a,b)=>a.Time.CompareTo(b.Time));
        for(int i=0;i<_gridEvents.Count;)
        {
            float at=_gridEvents[i].Time;
            do {power+=_gridEvents[i++].Power;} while(i<_gridEvents.Count&&_gridEvents[i].Time<=at+.001f);
            if(power<0)deficit??=at;
        }
        return new(power,deficit);
    }

    public long OutstandingProduction(int owner)
    {
        long total=0;
        foreach(var order in _buildingOrders)
            if(order.Owner==owner)total+=order.Bill.Outstanding;
        foreach(var job in _production)
            if(job.Bill is {} bill && JobOwner(job)==owner)total+=bill.Outstanding;
        return total;
    }

    // Follow the same last-in-first-out order as CancelProduction, including paid work after reordering.
    public (int Count,long Refund) CancellationQuote(string type,int limit,Structure? factory=null)
    {
        int count=0;
        long refund=0;
        for(int i=_production.Count-1;i>=0&&count<limit;i--)
        {
            var job=_production[i];
            if(job.UnitType!=type || JobOwner(job)!=Commander || factory!=null&&job.StructureId!=factory.Id)continue;
            count++;refund+=job.Paid;
        }
        return (count,refund);
    }

    private (Structure? Site,Unit? Carrier,LineDelay Delay) PickProducer(string type,Structure? selected=null)
    {
        if(ProductCatalog.IsCarrierDeckVariant(type))
        {
            Unit? carrier=null;
            int count=int.MaxValue;
            bool found=false;
            foreach(var u in _units)
            {
                if(u.Owner!=Commander||u.IsDead||u.Suspended||!IsCarrier(u))continue;
                found=true;
                if(ProductionQueueCount(u,type)>=MaxProductionQueue)continue;
                int n=ProductionQueueCount(u);
                if(n<count){carrier=u;count=n;}
            }
            return (null,carrier,carrier!=null?LineDelay.None:found?LineDelay.Full:LineDelay.NoProducer);
        }

        bool balance=BattleRules.Active?.Options.Has("BalanceQueues",true)!=false;
        int pin=selected?.Id??(Drawer?.Orders==true && AssignedFactory.TryGetValue(type,out int id)?id:-1);
        Structure? best=null;
        int fewest=int.MaxValue;
        LineDelay current=LineDelay.NoProducer;
        foreach(var s in _structures)
        {
            if(s.Owner!=Commander||s.IsDead||s.IsUnderConstruction||s.IsPacking||!ProductCatalog.CanProduce(s.Type,type))continue;
            if(selected!=null&&selected!=s)continue;
            if(ProductionQueueCount(s,type)>=MaxProductionQueue)
            {
                if(s.Id==pin)return(s,null,LineDelay.Full);
                if(best==null)current=LineDelay.Full;
                continue;
            }
            var delay=s.Disconnected||_erasing.ContainsKey(s)?LineDelay.Offline:
                s.FactoryHeld?LineDelay.Held:LineDelay.None;
            int n=0;
            foreach(var j in _production)
            {
                if(j.StructureId!=s.Id)continue;
                ++n;
                if(delay==LineDelay.None)
                    delay=j.Bill is {Held:true}?LineDelay.Held:j.Bill is {Ready:true}?
                        LineDelay.Exit:j.Bill is {Waiting:true}?LineDelay.Funds:LineDelay.None;
            }
            if(s.Id==pin)return(s,null,delay);
            if(best==null || (balance && (delay==LineDelay.None && current!=LineDelay.None ||
                (delay==LineDelay.None)==(current==LineDelay.None)&&n<fewest)))
            {
                best=s;fewest=n;current=delay;
            }
        }
        return (best,null,current);
    }

    // Read the same producer choice and live work rates as QueueSidebarUnit and the simulation.
    public ProductionEstimate PreviewProduct(string type,Structure? selected=null)
    {
        if(ProductCatalog.Get(type) is not {} product)return new(-1,0,0,0,LineDelay.NoProducer);
        var (site,carrier,delay)=PickProducer(type,selected);
        float work=ProductionSecondsFor(Commander,product);
        if(NeedsPowerAdjustment(product))
            work/=Math.Max(.001f,PowerSpeedFactorFor(Commander));
        int ahead=0;
        float wait=0;
        foreach(var job in _production)
        {
            if(site!=null?job.StructureId!=site.Id:carrier==null||job.CarrierUnitId!=carrier.Id)continue;
            ++ahead;
            wait+=JobSeconds(Commander,job);
            if(delay==LineDelay.None && job.Bill is {} bill)
                delay=bill.Held?LineDelay.Held:bill.Ready?LineDelay.Exit:bill.Waiting?LineDelay.Funds:LineDelay.None;
        }
        if(!IsProductUnlocked(Commander,type))delay=LineDelay.Locked;
        else if(ProductCatalog.NeedsBerth(type)&&(product.CarrierDeck?!HasFreeCarrierBerth(Commander):!HasFreeAirfieldBerth(Commander)))
            delay=LineDelay.Berth;
        else if(delay==LineDelay.None&&ProductionFunds(Commander)<OutstandingProduction(Commander)+
            (product.CarrierDeck?product.Cost:ProductionCostFor(Commander,product)))delay=LineDelay.Funds;
        return new(site?.Id??carrier?.Id??-1,ahead,work,wait,delay);
    }

    private float JobSeconds(int owner,ProductionJob job)=>
        Math.Max(0,job.Remaining)/Math.Max(.001f,ProductionSpeed(owner,job));

    public ProductionBill? OrderFromSidebar(string type)
    {
        if(ProductCatalog.Get(type)==null)return null;
        var (site,carrier,delay)=PickProducer(type);
        if(delay is LineDelay.Full or LineDelay.NoProducer)return null;
        if(site!=null)
        {
            if(!QueueSidebarUnit(site,type))return null;
            if(AssignedFactory.TryGetValue(type,out int pin)&&site.Id!=pin)AssignedFactory.Remove(type);
        }
        else if(carrier==null||!QueueSidebarUnit(carrier,type))return null;
        return _production[^1].Bill;
    }
}
#endif
