#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nex.Core;

public sealed partial class GameWorld
{
    internal bool FallingBack(Unit u) => _retreatTimers.ContainsKey(u.Id);
}

public sealed partial class SkirmishAi
{
    // A squad uses the same Section, ownership set and movement orders as a search party.
    // Only metadata lives here. No cloned units, independent production queue or damage model.
    private sealed record Formation(string[] Core, string[] Support,int CoreSlots,int SupportSlots);
    private readonly Dictionary<string,Formation> _formations=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _replacementOrders=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _siegeTargets=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _flankTargets=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _siegeOrder=new(StringComparer.OrdinalIgnoreCase);
    private int _nextSquad;
    private bool _squadsEnabled;
    private float _nextMinerCheck;

    // Deliberately lazy: the headless test runner can inspect an immutable snapshot of membership.
    internal IEnumerable<(int Id,string Role,int Leader,string Phase,int[] Members,IDamageable? Target)> Squads =>
        _sections.Where(t=>t.Id!=0).Select(t=>(t.Id,t.Plan,t.Leader?.Id??-1,
            t.Protected!=null?"Guard":t.ReformUntil>0?"Regroup":t.Rally?"Rally":"Engage",
            t.Units.Select(u=>u.Id).ToArray(),t.Objective));

    private void ConfigureSquads()
    {
        if(!_policy.Has("Squads"))return;
        foreach(string role in _policy.List("SquadPlans"))
        {
            var core=_policy.List("SquadCore."+role);
            if(core.Length==0 || role is "Guard" or "Search")continue;
            _formations[role]=new(core,_policy.List("SquadSupport."+role),
                _policy.Int("CoreSlots."+role,1,1,100),_policy.Int("SupportSlots."+role,1,0,100));
        }
        _squadsEnabled=_formations.Count>0;
        _flankTargets.UnionWith(_policy.List("FlankTargets"));
        _siegeTargets.UnionWith(_policy.List("SiegeTargets"));
    }

    private bool FreeGround(Unit u) => Combatant(u) && !u.IsNaval && !u.IsAircraft && !u.IsAirTarget &&
        !u.IsUnloading && u.Cargo.Count==0 && !_guardOrders.ContainsKey(u) &&
        u.Hp>=u.MaxHp*_policy.Value("RetreatBelow",0,0,1) &&
        u.State==UnitState.Idle && !_world.HasTacticalOrder(u);

    private bool CanCommandMember(Unit u)=> u.Owner==_owner && !u.IsDead && !u.IsLoaded && !u.IsSpawned &&
        !u.Suspended && !u.IsCrashing && !u.IsDeployed && !u.IsDeployTransactional && !u.InMotion &&
        u.BoardingTransport==null && u.RepairDestination==null && !_world.FallingBack(u) &&
        _world.GetUnit(u.Id)==u && !InOperation(u);

    private static bool Listed(string[] types,Unit u)=>OperationRank(types,u.Type)>0;
    private bool EligiblePlan(string plan,List<Unit> idle)
    {
        if(_policy.Value("Plan."+plan,1,0)<=0 || PlanFactor(plan)<=0)return false;
        if(plan=="Raid" && _policy.Has("RaidNeedsEconomy") &&
            !_sites.Any(b=>BuildingCatalog.IsRefinery(b.Type)) &&
            !_contacts.Any(u=>u.Type==ProductCatalog.HarvesterType))return false;
        return idle.Any(u=>Listed(_formations[plan].Core,u));
    }

    private bool Fortified()=>_sites.Any(b=>!b.IsDead && _siegeTargets.Contains(SiteCode(b)));

    private bool PrepareSiege(List<Unit> idle)
    {
        if(!_squadsEnabled || !_policy.Has("PrioritizeGuns") || !_formations.TryGetValue("Siege",out var spec) ||
            _sections.Any(t=>t.Plan=="Siege") || !Fortified() || !EligiblePlan("Siege",idle))return false;
        return idle.Any(u=>Listed(spec.Support,u));
    }

    private bool ReserveGun(Unit u,Unit enemy)
    {
        if(!_squadsEnabled || !_policy.Has("PrioritizeGuns") || !_formations.TryGetValue("Siege",out var spec) ||
            !Listed(spec.Core,u))return false;
        float d=u.ContactDistance(enemy);
        return d<u.MinimumAgainst(enemy) || d>u.RangeAgainst(enemy);
    }

    private float SituationWeight(string plan)
    {
        float bias=_sections.Any(t=>t.Plan==plan)?_policy.Value("RepeatPlanFactor",1,0,1):1;
        if(plan=="Siege" && Fortified())
            bias*=_policy.Value("SiegePlanFactor",1,0);
        return bias*PlanFactor(plan);
    }

    private float ObjectiveAdjustment(IDamageable target,string plan,Section? current)
    {
        float value=0;
        if(target is Structure b)
        {
            if(plan=="Siege" && _siegeTargets.Contains(SiteCode(b)))value+=_policy.Value("SiegeTargetBonus",0,0);
            if(plan=="Flank" && _flankTargets.Contains(SiteCode(b)))value+=_policy.Value("FlankTargetBonus",0,0);
        }
        if(target is Unit u && plan=="Raid" && u.Type==ProductCatalog.HarvesterType)
            value+=_policy.Value("MinerBonus",0,0);
        foreach(var s in _sections)
        {
            if(s==current || s.Id==0 || s.Protected!=null || (s.Objective??s.Intent)!=target)continue;
            value+=plan=="Air"?_policy.Value("AirAssistBonus",0,0):-_policy.Value("SharedTargetCost",0,0);
        }
        return value;
    }

    // Core and support slots use type priority and health. Ties keep the pool order,
    // which for reinforcements is nearest to the current leader first.
    private List<Unit> Compose(List<Unit> pool,string role,int size,Section? existing)
    {
        var spec=_formations[role];
        var result=new List<Unit>();
        int core=spec.CoreSlots-(existing?.Units.Count(u=>Listed(spec.Core,u))??0);
        int support=spec.SupportSlots-(existing?.Units.Count(u=>Listed(spec.Support,u))??0);
        void Fill(string[] types,int count)
        {
            if(count<=0 || result.Count>=size)return;
            foreach(var u in pool.Where(u=>!result.Contains(u) && Listed(types,u))
                .OrderByDescending(u=>OperationRank(types,u.Type)).ThenByDescending(u=>u.Hp/u.MaxHp)
                .Take(Math.Min(count,size-result.Count)).ToArray())result.Add(u);
        }
        Fill(spec.Core,core);
        Fill(spec.Support,support);
        result.AddRange(pool.Where(u=>!result.Contains(u)).OrderByDescending(u=>Listed(spec.Core,u))
            .ThenByDescending(u=>u.IsVehicle).Take(size-result.Count).ToArray());
        return result;
    }

    private void Enlist(Section t,bool squad)
    {
        foreach(var u in t.Units)_assigned.Add(u);
        _sections.Add(t);
        if(!squad)return;
        t.Id=++_nextSquad;
        AssignLeader(t);
        Note("SquadForm",$"id={t.Id} role={t.Plan} leader={t.Leader!.Id} roster="+
            string.Join(',',t.Units.Select(u=>$"{u.Type}#{u.Id}")));
    }

    private void AssignLeader(Section t)
    {
        if(t.Leader!=null && t.Units.Contains(t.Leader))return;
        var previous=t.Leader;
        _formations.TryGetValue(t.Plan,out var spec);
        t.Leader=t.Units.OrderByDescending(u=>spec==null?0:OperationRank(spec.Core,u.Type))
            .ThenByDescending(u=>u.Hp/u.MaxHp).First();
        if(previous==null)return;
        Note("SquadLeader",$"id={t.Id} old={previous.Id} new={t.Leader.Id}");
        BindEscorts(t);
    }

    private void BindEscorts(Section t)
    {
        if(t.Plan!="Siege" || t.Id==0 || t.Leader==null || t.ReformUntil>0 || !_policy.Has("ProtectGuns"))return;
        foreach(var u in t.Units)
            if(u!=t.Leader && !Listed(_formations[t.Plan].Core,u) && u.Target==null)
                _world.OrderGuard(u,t.Leader,_policy.Value("EscortRadius",5,1));
    }

    private void RequestReplacements()
    {
        _replacementOrders.Clear();
        _siegeOrder.Clear();
        if(_squadsEnabled && _policy.Has("PrioritizeGuns") && _formations.TryGetValue("Siege",out var guns) &&
            _policy.Value("Plan.Siege",1,0)>0 && !_shortOfFunds && Fortified() &&
            guns.Core.Sum(type=>_troops.GetValueOrDefault(type))<_policy.Int("GunReserve",1,0,10))
            foreach(var type in guns.Core) _siegeOrder.Add(type);
        if(!_squadsEnabled || !_policy.Has("SquadReinforce"))return;
        foreach(var t in _sections)
        {
            if(t.Id==0 || t.Protected!=null || t.Reinforced>=_policy.Int("SquadFillLimit",3,0) ||
                !_formations.TryGetValue(t.Plan,out var spec))continue;
            var live=t.Units.Where(CanCommandMember).ToList();
            if(live.Count==0 || live.Count>=t.Original)continue;
            void Prefer(string[] types)
            {
                foreach(var type in types)
                    if(_world.IsProductUnlocked(_owner,type) && _world.QueuedCountFor(_owner,type)==0)
                    { _replacementOrders.Add(type);break; }
            }
            if(live.Count(u=>Listed(spec.Core,u))<spec.CoreSlots)Prefer(spec.Core);
            else if(live.Count(u=>Listed(spec.Support,u))<spec.SupportSlots)Prefer(spec.Support);
        }
    }

    private void Reinforce(Section t)
    {
        int limit=_policy.Int("SquadFillLimit",3,0,100);
        if(!_policy.Has("SquadReinforce") || t.Reinforced>=limit || t.Units.Count>=t.Original ||
            _elapsed<t.NextFill || t.Leader is not {} leader)return;
        t.NextFill=_elapsed+_policy.Value("SquadFillSeconds",5,.5f);
        float radius=_policy.Value("SquadJoinRadius",24,1);
        if(_policy.Has("HoldReserves") && Combined)radius=Math.Max(radius,Setting("SupplyDistance"));
        float Distance(Unit u)=>DistanceSquared(u.X,u.Y,leader.X,leader.Y);
        var free=_ownForce.Where(FreeGround).OrderBy(Distance).ToList();
        int keep=_shortOfFunds?_policy.Int("LowCashGuard",0,0):_policy.Int("HomeGuard",2,0);
        int size=Math.Min(free.Count-keep,Math.Min(limit-t.Reinforced,t.Original-t.Units.Count));
        if(size<=0)return;
        free.RemoveAll(u=>Distance(u)>radius*radius);
        var added=Compose(free,t.Plan,size,t);
        if(added.Count==0)return;
        foreach(var u in added){_assigned.Add(u);t.Units.Add(u);}
        t.Reinforced+=added.Count;
        var goal=t.Rally || t.ReformUntil>0?(t.X,t.Y):(leader.X,leader.Y);
        _world.OrderRoute(added,[goal],t.ReformUntil==0);
        if(t.Plan=="Siege" && t.ReformUntil==0 && _policy.Has("ProtectGuns"))
            foreach(var u in added)if(!Listed(_formations[t.Plan].Core,u))
                _world.OrderGuard(u,leader,_policy.Value("EscortRadius",5,1));
        Note("SquadFill",$"id={t.Id} added={string.Join(',',added.Select(u=>u.Id))} size={t.Units.Count}/{t.Original}");
    }

    private bool BeginReform(Section t)
    {
        if(t.Id==0 || !_hasHome || !_policy.Has("SquadReinforce") || !_policy.Has("Regroup") ||
            t.Reforms>=_policy.Int("SquadReformLimit",1,0,8) ||
            t.Reinforced>=_policy.Int("SquadFillLimit",3,0,100) ||
            !FindApproach(_homeX,_homeY,_policy.Int("SearchTolerance",6,0,24),_world.IsPassable,out var home))
            return false;
        t.Reforms++;
        t.Objective=t.Intent=null;
        t.Rally=false;
        t.ReformUntil=_elapsed+_policy.Value("SquadReformSeconds",35,1);
        t.X=home.X;t.Y=home.Y;
        foreach(var u in t.Units)u.CancelAttack();
        CoverRetreat(t,home);
        Note("SquadBack",$"id={t.Id} left={t.Units.Count} home={home}");
        return true;
    }

    private bool Muster(Section t)
    {
        if(_elapsed>=t.ReformUntil)return Finish(t,false);
        if(t.ScreenUntil>0 && _elapsed>=t.ScreenUntil)
        {
            t.ScreenUntil=0;
            _world.OrderRoute(t.Units,[(t.X,t.Y)],false);
        }
        Reinforce(t);
        float radius=_policy.Value("SquadHomeRadius",10,1);
        int ready=t.Units.Count(u=>DistanceSquared(u.X,u.Y,t.X,t.Y)<=radius*radius);
        float required=Math.Max(_policy.Value("BreakOffFraction",.4f,0,1),_policy.Value("SquadReformRatio",.65f,0,1));
        if(_policy.Has("WaitForLeader") && t.Leader is {} lead && DistanceSquared(lead.X,lead.Y,t.X,t.Y)>radius*radius)
            return true;
        if(ready<t.Original*required)return true;
        t.Intent=PickObjective(t.Units,t.Plan,t);
        (float X,float Y)? goal=t.Intent is {} b?(b.CenterX,b.CenterY):LastSite();
        if(goal is not {} p)return Finish(t,false);
        t.ReformUntil=0;
        Note("SquadReform",$"id={t.Id} ready={ready} size={t.Units.Count}");
        March(t,p);
        return true;
    }

    private bool FollowThrough(Section t)
    {
        if(t.Id==0 || t.Retargets>=_policy.Int("SquadFollowLimit",1,0,20) ||
            t.Units.Count<t.Original*_policy.Value("BreakOffFraction",.4f,0,1))return false;
        t.Retargets++;
        t.Objective=t.Intent=null;
        t.Next=_elapsed;
        t.Progress=_elapsed;t.Distance=float.MaxValue;
        Note("SquadNext",$"id={t.Id} objectives={t.Retargets}");
        return true;
    }

    private void ReleaseOrders(Unit u)
    {
        if(!CanCommandMember(u))return;
        if(_world.HasTacticalOrder(u) || u.State==UnitState.Attacking || u.State==UnitState.Moving)
        {
            _world.OrderStop(u);
            u.PlayerStopped=false;
        }
    }

    private Unit? MinerThreat(Unit miner)
    {
        float r=_policy.Value("MinerAlarmRadius",11,0);
        Unit? best=null; float score=float.MaxValue;
        foreach(var enemy in _contacts)
        {
            float d=DistanceSquared(enemy.X,enemy.Y,miner.X,miner.Y);
            if(d>r*r || enemy.AttackDamage<=0 || !enemy.CanTargetUnit(miner) ||
                !_world.CanDesignate(_owner,enemy))continue;
            if(enemy.Target==miner)d-=r*r;
            if(d>=score)continue;
            best=enemy;score=d;
        }
        return best;
    }

    private void GuardMiners()
    {
        if(_elapsed<_nextMinerCheck)return;
        _nextMinerCheck=_elapsed+_policy.Value("GuardCheckSeconds",2,.2f);
        int remaining=_policy.Int("GuardSquads",1,0,10)-_sections.Count(t=>t.Protected!=null);
        if(remaining<=0 || _contacts.Count==0)return;
        float radius=_policy.Value("GuardDispatchRadius",24,1);
        foreach(var miner in _world.Units)
        {
            if(miner.Owner!=_owner || miner.IsDead || miner.IsLoaded || miner.Type!=ProductCatalog.HarvesterType ||
                _sections.Any(t=>t.Protected==miner) || MinerThreat(miner) is not {} threat ||
                _sections.Any(t=>t.Protected!=null && t.Objective==threat))continue;
            float Dist(Unit u)=>DistanceSquared(u.X,u.Y,miner.X,miner.Y);
            var group=_ownForce.Where(u=>Dist(u)<=radius*radius && CanEngage(u,threat) &&
                (FreeGround(u) || u.Target==threat && Available(u) && !InOperation(u) && !_special.Contains(u.Type)
                    && !u.IsAirTarget && !u.IsNaval && !u.IsAircraft && u.AttackDamage>0 && u.Cargo.Count==0))
                .OrderBy(u=>Dist(u)).Take(_policy.Int("GuardSize",3,1,16)).ToList();
            if(group.Count<_policy.Int("GuardMinimum",2,1,16))continue;
            var guard=new Section("Guard",group,_elapsed,miner.X,miner.Y){Protected=miner};
            Enlist(guard,true);
            AdvanceGuard(guard);
            if(--remaining<=0)return;
        }
    }

    private bool AdvanceGuard(Section t)
    {
        var miner=t.Protected!;
        if(miner.IsDead || miner.Owner!=_owner || miner.IsLoaded || _world.GetUnit(miner.Id)!=miner)
            return Finish(t,false);
        var threat=MinerThreat(miner);
        if(threat==null)
        {
            if(t.QuietUntil==0)
            {
                t.Objective=null;
                t.QuietUntil=_elapsed+_policy.Value("GuardQuietSeconds",6,0);
                foreach(var u in t.Units)_world.OrderGuard(u,miner,_policy.Value("EscortRadius",5,1));
            }
            return _elapsed<t.QuietUntil || Finish(t,true);
        }
        t.QuietUntil=0;
        if(t.Objective==threat && _elapsed<t.Next)return true;
        t.Next=_elapsed+_policy.Value("OrdersSeconds",3,.2f);
        t.Objective=threat;
        var respond=t.Units.Where(u=>u.Target!=threat && CanEngage(u,threat)).ToList();
        if(respond.Count>0)_world.OrderAttack(respond,threat);
        int engaged=t.Units.Count(u=>u.Target==threat);
        if(engaged==0)return Finish(t,false);
        if(respond.Count>0)Note("Defend",$"{threat.Type} x{engaged} miner={miner.Id} id={t.Id}");
        return true;
    }

    // Short-range escorts secure the gun, while the gun uses its own weapon's range limits.
    private bool BackOut(Unit u,IDamageable target)
    {
        float min=u.MinimumAgainst(target);
        if(min<=0 || !_policy.Has("AvoidMinimumRange") || u.ContactDistance(target)>=min)return false;
        float dx=u.X-target.CenterX,dy=u.Y-target.CenterY,len=MathF.Sqrt(dx*dx+dy*dy);
        if(len<=0)return false;
        float step=min-u.ContactDistance(target)+_policy.Value("GunStandOff",2,0);
        if(!FindApproach(u.X+dx*step/len,u.Y+dy*step/len,_policy.Int("SearchTolerance",6,0,24),
            (x,y)=>_world.IsPassable(x,y) && (target is Structure site ?
                SiteDistanceSq(site,x+.5f,y+.5f):DistanceSquared(x+.5f,y+.5f,target.CenterX,target.CenterY))>=min*min,
            out var p))return false;
        u.CancelAttack();
        _world.OrderMove(u,p.X,p.Y);
        if(u.State==UnitState.Moving)Note("SquadRange",$"gun={u.Id} min={min} to={p}");
        return true;
    }

    private void IssueFocus(Section t,IDamageable obj)
    {
        var free=new List<Unit>();
        Unit? gun=null;
        if(t.Id!=0 && t.Plan=="Siege" && _policy.Has("ProtectGuns"))
            gun=t.Units.FirstOrDefault(u=>Listed(_formations[t.Plan].Core,u));
        foreach(var u in t.Units)
        {
            if(_evading.ContainsKey(u))continue;
            if(gun!=null && !Listed(_formations[t.Plan].Core,u))
            {
                float leash=_policy.Value("EscortLeash",10,1);
                if(DistanceSquared(u.X,u.Y,gun.X,gun.Y)>leash*leash && u.Target!=null)u.CancelAttack();
                if(u.Target==null && !_world.HasTacticalOrder(u))
                    _world.OrderGuard(u,gun,_policy.Value("EscortRadius",5,1));
                continue;
            }
            if(t.Id!=0 && _policy.Has("SquadAirCover") && obj is not Unit {IsAirTarget:true})
            {
                var hostile=_contacts.Where(foe=>foe.IsAirTarget && CanEngage(u,foe) &&
                    u.ContactDistance(foe)<=u.RangeAgainst(foe)+_policy.Value("AirCoverMargin",1,0))
                    .MinBy(u.ContactDistance);
                if(hostile!=null)
                {
                    if(u.Target!=hostile)
                    {
                        _world.OrderAttack([u],hostile);
                        if(u.Target==hostile)Note("SquadCover",$"id={t.Id} gun={u.Id} target={hostile.Id}");
                    }
                    continue;
                }
            }
            if(t.Id!=0 && LocalFire(t,u,obj))continue;
            if(!CanEngage(u,obj))continue;
            if(t.Id!=0 && BackOut(u,obj))continue;
            if(u.Target!=obj && (u.Target==null || obj is Structure && t.Plan!="Search"))
            {
                if(t.Id!=0 && _policy.Has("AvoidOverkill") && obj is Unit &&
                   t.Units.Where(v=>v.Target==obj && v.ContactDistance(obj)<=v.RangeAgainst(obj)).Sum(v=>v.DamageAgainst(obj))+
                   free.Where(v=>v.ContactDistance(obj)<=v.RangeAgainst(obj)).Sum(v=>v.DamageAgainst(obj))>=obj.Hp*Setting("VolleyRatio"))continue;
                free.Add(u);
            }
        }
        if(free.Count==0)return;
        _world.OrderAttack(free,obj);
        if(t.Id!=0 && free.Any(u=>u.Target==obj))
            Note("SquadFire",$"id={t.Id} target={obj.Type}#{obj.Id} locked={t.Units.Count(u=>u.Target==obj)}");
    }
}
#endif
