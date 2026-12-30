#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private sealed class Plan
    {
        public required (float X,float Y)[] Nodes;
        public int Index;
        public bool Guard, Engage, Resume;
        public Unit? Escort;
        public float Radius;
    }

    private readonly Dictionary<Unit,Plan> _plans=new();
    private readonly List<Unit> _plannedUnits=new();
    public bool HasTacticalOrder(Unit unit)=>_plans.ContainsKey(unit);

    public void OrderRoute(IReadOnlyList<Unit> units,(float X,float Y)[] nodes,bool attackMove)
    {
        if(nodes.Length==0)return;
        var route=((float X,float Y)[])nodes.Clone();
        OrderMoveGroup(units,route[0].X,route[0].Y);
        foreach(var u in units)
            if(!u.IsDead&&!u.IsLoaded&&!u.InMotion&&!u.IsDeployed && !u.IsDeployTransactional)
                _plans[u]=new Plan{Nodes=route,Engage=attackMove};
    }

    public static bool CanGuard(Unit u,Unit? escort) =>
        !u.IsDead && !u.IsLoaded && !u.InMotion && !u.IsAircraft && !u.IsDeployTransactional &&
        u!=escort && (escort==null || escort.Owner==u.Owner);

    public void OrderGuard(Unit u,Unit? escort,float radius)
    {
        if(!CanGuard(u,escort))return;
        OrderStop(u);
        u.ScanDelay=0;
        u.PlayerStopped=false;
        _plans[u]=new Plan{Nodes=new[]{(u.X,u.Y)},Guard=true,Engage=true,Escort=escort,Radius=radius};
    }

    private void StepTacticalOrders()
    {
        if(_plans.Count==0)return;
        _plannedUnits.Clear();
        _plannedUnits.AddRange(_plans.Keys);
        foreach(var u in _plannedUnits)
        {
            if(!_plans.TryGetValue(u,out var p))continue;
            if(u.IsDead || u.IsLoaded || u.IsDeployTransactional || u.BoardingTransport!=null ||
                p.Escort is {} e && (e.IsDead || e.Owner!=u.Owner || e.IsLoaded))
            { _plans.Remove(u); continue; }
            if(u.State==UnitState.Attacking)continue;
            if(p.Engage && (p.Guard || u.Ability is not {PreventAttackMove:true}) && u.AttackDamage>0 && !u.IsAircraft && ScanDue(u) && !u.Suspended &&
               FindBestTarget(u) is {} enemy)
            {
                u.Attack(enemy);
                p.Resume=true;
                continue;
            }
            if(u.State!=UnitState.Idle)continue;
            if(p.Guard)
            {
                var (x,y)=p.Escort is {} target?(target.X,target.Y):p.Nodes[0];
                float dx=x-u.X,dy=y-u.Y;
                if(dx*dx+dy*dy<=p.Radius*p.Radius || u.IsDeployed || !ScanDue(u))continue;
                OrderMove(u,x,y);
            }
            else
            {
                if(!p.Resume && ++p.Index>=p.Nodes.Length){_plans.Remove(u);continue;}
                p.Resume=false;
                if(u.IsHelicopter && u.HasDrive)
                    while(p.Index+1<p.Nodes.Length && p.Nodes[p.Index]==(u.X,u.Y))p.Index++;
                var node=p.Nodes[p.Index];
                OrderMove(u,node.X,node.Y);
            }
            _plans[u]=p;
        }
    }
}
#endif
