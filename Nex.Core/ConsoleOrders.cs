#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public readonly record struct ConsoleOrder(ProductionBill Bill,string Type,int Building,int Carrier,
    float Seconds,bool AtFront);

public sealed partial class GameWorld
{
    private readonly HashSet<(int Building,int Carrier)> _seenConsoleLines=new();
    public static float ReadyIndicatorSeconds => ReadyFlashDuration;

    public void ReadConsoleOrders(int owner,List<ConsoleOrder> result)
    {
        result.Clear();
        _seenConsoleLines.Clear();
        if(_production.Count==0)return;
        float rate=SpeedFactorFor(owner);
        for (int i=0;i<_production.Count;i++)
        {
            var j=_production[i];
            bool first=_seenConsoleLines.Add((j.StructureId,j.CarrierUnitId));
            if (j.Bill is not {} bill || JobOwner(j)!=owner) continue;
            result.Add(new(bill,j.UnitType,j.StructureId,j.CarrierUnitId,
                Math.Max(0,j.Remaining)/Math.Max(.001f,Drawer!=null?ProductionSpeed(owner,j):rate),first));
        }
    }

    // Keep the bill, elapsed work and payment attached to the same order.
    // Both endpoints are revalidated because a job may finish while dragging.
    public bool MoveConsoleOrder(int owner,ProductionBill source,ProductionBill target)
    {
        if(source==null||target==null||source==target)return false;
        int a=-1,b=-1;
        for (int i=0;i<_production.Count;i++)
        {
            if (_production[i].Bill==source) a=i;
            if (_production[i].Bill==target) b=i;
        }
        if(a<0||b<0||a==b||JobOwner(_production[a])!=owner||
           !SameProducer(_production[a],_production[b]))return false;
        var job=_production[a];
        _production.RemoveAt(a);
        _production.Insert(b,job);
        return true;
    }

    public bool OrderSingleExit(int owner,Unit host,Unit rider)
    {
        if(host.Owner!=owner||host.MovementControlled||!host.Cargo.Contains(rider)||
           !CanEditOrder(host,false,out _)||
           host.IsHelicopter&&(host.IsAirborne||host.IsLanding))return false;
        OrderUnloadAll(host);
        if(!host.IsUnloading)return false;
        host.OnlyPassenger=rider;
        return true;
    }

    public float RepairSecondsLeft(Structure s) =>
        BattleRules.Active is {Repairs:true} rules ? TimeToRepair(s,rules) :
        Math.Clamp(1-s.Hp/s.MaxHp,0,1)*RepairSeconds;

    public (int X,int Y)? ProductionExit(Structure s,string type) =>
        FindDoorCell(s,UnitRules.Get(type)?.Naval==true);

    public void ChronoPreview(Structure source,List<Unit> units) => CollectChronoUnits(source,units);
    public (float X,float Y) ChronoLanding(int index,float x,float y) => ChronoPoint(index,x,y);
}
#endif
