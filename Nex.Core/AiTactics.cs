#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nex.Core;

public sealed partial class SkirmishAi
{
    private sealed class Section(string plan,List<Unit> members,float started,float x,float y)
    {
        public readonly string Plan=plan;
        public readonly List<Unit> Units=members;
        public readonly int Original=members.Count;
        public readonly float Started=started;
        public float X=x,Y=y,Next,Progress=started,Distance=float.MaxValue,LastHp,Damage;
        public IDamageable? Objective;
        public bool Rally;
        public int Id;
        public Unit? Leader, Protected;
        public IDamageable? Intent;
        public float EntryX,EntryY,ScreenUntil;
        public string[] Roster=[];
        public float NextFill,ReformUntil,QuietUntil,MarchStarted;
        public int Reinforced,Reforms,Retargets;
    }
    private readonly List<Section> _sections=new();
    private readonly HashSet<Unit> _assigned=new();
    private readonly Dictionary<Unit,float> _recovering=new(),_scouting=new();
    private readonly Dictionary<Unit,float> _guardOrders=new();
    private readonly Dictionary<(int X,int Y,bool Water),float> _destinations=new();
    private readonly Dictionary<string,float> _experience=new();
    private readonly Dictionary<int,float> _avoidUntil=new();
    private Pathfinder? _planner;
    private int _direction,_seaDirection,_wave,_reinforce;
    private float _nextScout,_nextSea,_nextAir;
    private bool Available(Unit u) => !u.IsDead && !u.IsLoaded && !u.IsSpawned && u.Owner==_owner &&
        !u.IsDeployTransactional && !u.IsDeployed && !u.IsCrashing && !u.Suspended && !u.InMotion &&
        u.RepairDestination==null && u.BoardingTransport==null && !_assigned.Contains(u) &&
        !_recovering.ContainsKey(u) && !_scouting.ContainsKey(u) && !_world.FallingBack(u) && !_evading.ContainsKey(u);
    private bool Combatant(Unit u) => Available(u) && !InOperation(u) && !_special.Contains(u.Type) &&
        u.Target==null && u.AttackDamage>0 && !u.IsLanding && !u.AllAmmoSpent;

    private void CommandForces()
    {
        foreach(var (u,until) in _guardOrders)
            if(u.IsDead || u.Owner!=_owner || _elapsed>=until) _guardOrders.Remove(u);
        foreach(var (p,until) in _destinations)
            if(_elapsed>=until) _destinations.Remove(p);
        foreach(var (u,until) in _recovering)
            if(u.IsDead || u.Owner!=_owner || _elapsed>=until) _recovering.Remove(u);
        foreach(var (u,until) in _scouting)
            if(u.IsDead || u.Owner!=_owner || _elapsed>=until || u.IsLoaded || u.State==UnitState.Idle)
            {
                if(!u.IsDead && u.Owner==_owner && u.State==UnitState.Moving && !u.IsLoaded)_world.OrderStop(u);
                _scouting.Remove(u);
            }
        foreach(var (id,until) in _avoidUntil)
            if(until<=_elapsed)_avoidUntil.Remove(id);
        for(int i=_sections.Count-1;i>=0;i--)
            if(!Advance(_sections[i])) _sections.RemoveAt(i);
        if(!_hasHome)return;
        if(_policy.Has("Service")) ServiceWounded();
        if(_squadsEnabled && _policy.Has("GuardMiners")) GuardMiners();
        if(_policy.Has("Respond")) Respond();
        if(!Omniscient && _policy.Has("Recon")) Scout();
        if(_policy.Has("AirMissions") && _elapsed>=_nextAir)
        {
            _nextAir=_elapsed+_policy.Value("AirSeconds",10,1);
            Sortie(false);
        }
        if(_policy.Has("FleetMissions") && _elapsed>=_nextSea)
        {
            _nextSea=_elapsed+_policy.Value("FleetSeconds",15,1);
            Sortie(true);
        }
        if(!InCrisis && _policy.Has("Offensive") && _attackTimer<=0 && _sections.Count(s=>s.Protected==null)<_policy.Int("ConcurrentTeams",3,0,30))
            Mobilize();
    }

    private void ServiceWounded()
    {
        float threshold=_policy.Value("ServiceBelow",.4f,0,1);
        foreach(var u in _ownForce)
        {
            if(!u.IsVehicle || u.IsAircraft || !Available(u) || InOperation(u) || u.Hp>=threshold*u.MaxHp)continue;
            foreach(var depot in _world.Structures)
                if(_world.CanService(u,depot) && _world.OrderService(u,depot))
                { Note("Service",u.Type+" #"+u.Id); break; }
        }
    }

    private bool CanEngage(Unit u,IDamageable t) => t switch
    {
        Unit foe=>!foe.IsDead && !foe.IsLoaded && u.CanTargetUnit(foe) && u.CanReachAircraft(foe) &&
            (!Omniscient || _world.CanDesignate(_owner,foe)),
        Structure site=>u.CanTargetStructure(site),
        _=>false
    };

    private void Respond()
    {
        float radius=_policy.Value("AlarmRadius",14,0);
        if(_contacts.Count==0 || radius<=0)return;
        var nearby=new List<(float Distance,Unit Hostile)>();
        foreach(var enemy in _contacts)
        {
            float d=DistanceSquared(_homeX,_homeY,enemy.X,enemy.Y);
            foreach(var b in _world.Structures)
                if(b.Owner==_owner && !b.IsDead) d=Math.Min(d,SiteDistanceSq(b,enemy.X,enemy.Y));
            if(d<=radius*radius)nearby.Add((d,enemy));
        }
        if(nearby.Count==0)return;
        int remaining=_policy.Int("Responders",5,0);
        float leash=_policy.Value("DefenderLeash",28,0);
        foreach(var (_,enemy) in nearby.OrderByDescending(t=>Intruder(t.Hostile)).ThenBy(t=>t.Distance))
        {
            if(remaining<=0)break;
            var guard=new List<Unit>();
            int need=_policy.Int("FocusLimit",3,1);
            foreach(var u in _ownForce) if(u.Target==enemy)need--;
            if(need<=0)continue;
            foreach(var u in _ownForce.Where(u=>Combatant(u) && !_guardOrders.ContainsKey(u) && CanEngage(u,enemy) && !ReserveGun(u,enemy) &&
                (!_policy.Has("Ambush") || !Matches("AmbushUnits",u.Type) || u.ContactDistance(enemy)<=u.RangeAgainst(enemy)) &&
                (!u.IsNaval || enemy.IsNaval || enemy.IsAirTarget || DistanceSquared(u.X,u.Y,enemy.X,enemy.Y)<=u.AttackRange*u.AttackRange) &&
                DistanceSquared(u.X,u.Y,enemy.X,enemy.Y)<=leash*leash)
                .OrderByDescending(u=>_policy.Has("RapidResponse") && Matches("RapidUnits",u.Type))
                .ThenBy(u=>DistanceSquared(u.X,u.Y,enemy.X,enemy.Y)).Take(Math.Min(need,remaining)))
                guard.Add(u);
            if(guard.Count==0)continue;
            _world.OrderAttack(guard,enemy);
            foreach(var u in guard)_guardOrders[u]=_elapsed+_policy.Value("GuardCooldown",6,0);
            int accepted=guard.Count(u=>u.Target==enemy);
            remaining-=accepted;
            if(accepted>0)
            {
                if(_policy.Has("RapidResponse") && guard.Any(u=>Matches("RapidUnits",u.Type)))Note("Response","rapid "+enemy.Type);
                Note("Defend",enemy.Type+" x"+accepted);
            }
        }
    }

    // Search successive rings, independent of the opponent's spawn. Validate a route before
    // assigning a scout, so the volcanic rim or an isolated peninsula cannot pin the search.
    private (float X,float Y)? Explore(Unit u,bool water)
    {
        if(Omniscient)return null;
        int rays=_policy.Int("ScoutRays",8,3,64), tries=_policy.Int("ScoutAttempts",12,1,60);
        float step=_policy.Value("ScoutStride",30,3);
        int rings=Math.Max(1,(int)Math.Ceiling(Math.Max(_world.Width,_world.Height)/step));
        for(int j=0;j<tries;j++)
        {
            int index=water?_seaDirection++:_direction++;
            int cursor=index%(rays*rings);
            float angle=(cursor%rays)*MathF.Tau/rays + (_policy.Value("ScoutHeading",0)+
                index/(rays*rings)*_policy.Value("ScoutRotate",0))*MathF.PI/180;
            float r=step*(1+cursor/rays);
            int x=(int)(_homeX+MathF.Cos(angle)*r),y=(int)(_homeY+MathF.Sin(angle)*r);
            if(!_world.IsInside(x,y) || _vision!.IsExplored(x,y))continue;
            if(!FindApproach(x,y,_policy.Int("SearchTolerance",6,0,24),
                (px,py)=>_world.IsPassable(px,py,u.CanCrushDecorations,u.IsHovering,water),out var p) ||
                _vision.IsExplored((int)p.X,(int)p.Y) || _destinations.ContainsKey(((int)p.X,(int)p.Y,water)))continue;
            _destinations[((int)p.X,(int)p.Y,water)]=_elapsed+_policy.Value("ScoutRetry",90,1);
            _planner??=new Pathfinder(_world);
            _planner.UseMover(u);
            if(u.IsAirTarget || _planner.FindPath((int)u.X,(int)u.Y,(int)p.X,(int)p.Y,u.CanCrushDecorations,
                u.IsHovering,water,u.PathClearance) is { Count:>0 }) return p;
        }
        return null;
    }

    private void Scout()
    {
        if(_elapsed<_nextScout || _scouting.Count>=_policy.Int("ScoutLimit",2,0) ||
           _knownSites.Count>0 && !_policy.Has("ContinueScouting"))return;
        _nextScout=_elapsed+_policy.Value("ScoutSeconds",10,1);
        var u=_ownForce.Where(u=>Available(u) && u.State==UnitState.Idle && u.Target==null &&
            _scoutTypes.Contains(u.Type) && !InOperation(u)).MaxBy(u=>u.Speed);
        if(u==null)return;
        (float X,float Y)? destination=null;
        if(_elapsed>=_nextRecheck && ReconPoint() is {} p && FindApproach(p.X,p.Y,
            _policy.Int("SearchTolerance",6,0,24),_world.IsPassable,out var point))
        {
            _nextRecheck=_elapsed+_policy.Value("RevisitCooldown",50,1);
            destination=point;
        }
        destination??=Explore(u,false);
        if(destination is not {} goal)return;
        _scouting[u]=_elapsed+_policy.Value("ScoutTimeout",50,1);
        _world.OrderMove(u,goal.X,goal.Y);
        Note("Scout",$"{u.Type}#{u.Id} to {goal.X},{goal.Y}");
    }

    private void Sortie(bool sea)
    {
        var group=_ownForce.Where(u=>Combatant(u) && (sea?u.IsNaval:u.IsAircraft) &&
            !u.NeedsRearm && !u.IsBombingEscape && !_world.HasTacticalOrder(u))
            .Take(_policy.Int(sea?"FleetSize":"AirSize",4,0)).ToList();
        if(group.Count==0)return;
        var objective=PickObjective(group,sea?"Fleet":"Air");
        if(objective!=null)
        {
            var members=group.Where(u=>CanEngage(u,objective)).ToArray();
            if(members.Length==0)return;
            _world.OrderAttack(members,objective);
            int accepted=members.Count(u=>u.Target==objective);
            if(accepted>0)Note(sea?"Fleet":"Air",objective.Type+" x"+accepted);
        }
        else if(sea && Explore(group[0],true) is {} p)
        {
            _world.OrderRoute(group,[(p.X,p.Y)],true);
            Note("Patrol","fleet x"+group.Count);
        }
    }

    private IDamageable? PickObjective(List<Unit> group,string plan,Section? current=null)
    {
        float cx=0,cy=0;
        foreach(var u in group){cx+=u.X;cy+=u.Y;}
        cx/=group.Count;cy/=group.Count;
        float cost=_policy.Value("DistanceCost",1,0);
        IDamageable? target=null;
        float best=float.NegativeInfinity;
        void Consider(IDamageable t,float value)
        {
            float score=value+Evaluate(t,plan)-MathF.Sqrt(DistanceSquared(cx,cy,t.CenterX,t.CenterY))*cost;
            if(_squadsEnabled && value>0)score+=ObjectiveAdjustment(t,plan,current);
            if(score<=best || value<=0 || !group.Any(u=>CanEngage(u,t)))return;
            target=t; best=score;
        }
        foreach(var b in _sites)
        {
            if(b.IsDead || b.Owner==_owner || _claimedSites.Contains(b) || _avoidUntil.ContainsKey(b.Id))continue;
            float value=SitePriority(b);
            if(plan=="Raid" && BuildingCatalog.IsRefinery(b.Type))value+=_policy.Value("RaidBonus",100,0);
            if(plan=="Fleet" && BuildingCatalog.FactoryKind(b.Type)==BuildingCatalog.NavalYard)value+=_policy.Value("FleetBonus",100,0);
            Consider(b,value);
        }
        foreach(var u in _contacts)
        {
            float value=_policy.Value("UnitValue",45,0);
            if(u.Type==ProductCatalog.HarvesterType && plan=="Raid")value+=_policy.Value("RaidBonus",100,0);
            if(u.IsNaval && plan=="Fleet")value+=_policy.Value("FleetBonus",100,0);
            Consider(u,value);
        }
        return target;
    }

    private string ChoosePlan(List<Unit> idle)
    {
        var plans=_squadsEnabled ? _formations.Keys.Where(p=>EligiblePlan(p,idle)).ToArray() : _policy.List("Plans");
        if(plans.Length==0)return _squadsEnabled?"":"Assault";
        float Weight(string plan)=>Math.Max(0,_policy.Value("Plan."+plan,1,0)+_experience.GetValueOrDefault(plan))*
            (_squadsEnabled?SituationWeight(plan):1);
        double threshold=(++_wave*.61803398875%1)*plans.Sum(Weight);
        foreach(string plan in plans)if((threshold-=Weight(plan))<0)return plan;
        return _squadsEnabled?"":"Assault";
    }

    private void Mobilize()
    {
        _attackTimer=_policy.Value("RecheckSeconds",3,.1f);
        var idle=_ownForce.Where(FreeGround).OrderByDescending(u=>_screen.Contains(u.Type)).ToList();
        int min=_policy.Int("WaveMin",4,1,100);
        int max=_policy.Int("WaveMax",10,min,100);
        int keep=_policy.Int("HomeGuard",2,0);
        int required=Math.Min(max,min+_reinforce);
        if(_policy.Has("HoldReserves") && !Pushing && !Combined && idle.Count>=keep+required+_policy.Int("ReserveSize",2,0))
        {
            int n=_policy.Int("ReserveSize",2,0);
            idle=idle.OrderByDescending(u=>Matches("ReserveUnits",u.Type)).ToList();
            keep+=n;
            Note("Reserve","hold "+n);
        }
        if(_shortOfFunds)
        {
            required=Math.Min(required,_policy.Int("LowCashTeam",2,1));
            keep=Math.Min(keep,_policy.Int("LowCashGuard",0,0));
        }
        if(idle.Count<=keep)return;
        idle.RemoveRange(0,keep);
        var remembered=LastSite();
        bool siege=remembered!=null && PrepareSiege(idle);
        if(siege)required=Math.Min(required,_policy.Int("SiegeMinimum",3,2,100));
        if(idle.Count<required)return;
        string plan=remembered==null?"Search":siege?"Siege":ChoosePlan(idle);
        bool squad=_squadsEnabled && plan!="Search";
        if(squad && !_formations.ContainsKey(plan))return;
        var members=squad?Compose(idle,plan,Math.Min(max,_policy.Int("SquadSize."+plan,6,min,100)),null):
            idle.OrderByDescending(u=>u.IsVehicle).Take(max).ToList();
        if(members.Count==0)return;
        var objective=PickObjective(members,plan);
        (float X,float Y)? dest=objective!=null && (squad || remembered==null) ? (objective.CenterX,objective.CenterY) : remembered;
        if(dest==null && _policy.Has("SearchWaves") &&
            _sections.Count(t=>t.Plan=="Search")<_policy.Int("SearchTeams",1,0))dest=Explore(members[0],false);
        if(dest is not {} p)return;
        if(plan=="Search")members=members.Take(_policy.Int("SearchSize",4,1)).ToList();
        var team=new Section(plan,members,_elapsed,p.X,p.Y) {Intent=objective};
        Enlist(team,squad);
        if(squad && _policy.Has("SequenceAttacks") && !Combined && idle.Count-members.Count>=min)
            Coordinate(plan);
        _attackTimer=Pace();
        March(team,p);
    }

    private void March(Section team,(float X,float Y) p)
    {
        var plan=team.Plan;
        var members=team.Units;
        team.X=p.X;team.Y=p.Y;team.Rally=false;
        team.Progress=team.MarchStarted=_elapsed;team.Distance=float.MaxValue;
        float dx=p.X-_homeX,dy=p.Y-_homeY,len=MathF.Sqrt(dx*dx+dy*dy);
        float buffer=_policy.Value("GatherDistance",12,0);
        if(team.Id!=0 && plan=="Siege" && team.Leader is {} gun && team.Intent is {} site)
            buffer=Math.Max(buffer,gun.RangeAgainst(site));
        if(len>buffer && plan!="Search" && buffer>0)
        {
            float shift=plan is "Flank" or "Cutoff"?_policy.Value("FlankOffset",12,0)*(_wave%2==0?1:-1):0;
            if(plan=="Cutoff")buffer=-Setting("CutoffDistance");
            if(plan=="Decoy")buffer=Setting("DecoyRange");
            if(_policy.Has("ReadBattle") && plan!="Search")
            {
                float offset=Setting("FlankOffset");
                float Safe(float n)=>Risk(p.X-(dx*buffer+dy*n)/len,p.Y-(dy*buffer-dx*n)/len);
                shift=new[]{shift,offset,-offset}.MinBy(Safe);
            }
            float gx=p.X-(dx*buffer+dy*shift)/len,gy=p.Y-(dy*buffer-dx*shift)/len;
            if(FindApproach(gx,gy,_policy.Int("SearchTolerance",6,0,24),_world.IsPassable,out var point))
            {
                team.Rally=true;
                team.X=point.X;team.Y=point.Y;
            }
        }
        team.EntryX=team.X;team.EntryY=team.Y;
        if(team.Id!=0 && team.Roster.Length==0)team.Roster=members.Select(u=>u.Type).Distinct().ToArray();
        if(!ScreenAdvance(team))_world.OrderRoute(members,[(team.X,team.Y)],true);
        BindEscorts(team);
        Note("Wave",$"{plan} x{members.Count} to {team.X},{team.Y}");
    }

    private bool Advance(Section t)
    {
        t.Units.RemoveAll(u=>
        {
            bool controlled=CanCommandMember(u);
            if(controlled && u.Hp>=u.MaxHp*_policy.Value("RetreatBelow",0,0,1))return false;
            _assigned.Remove(u);
            if(controlled)Recall(u);
            return true;
        });
        var group=t.Units;
        if(group.Count==0 || _elapsed-t.Started>=_policy.Value("TeamTimeout",140,1))
            return Finish(t,false);
        if(t.Id!=0)
        {
            AssignLeader(t);
            if(t.Protected!=null)return AdvanceGuard(t);
            if(t.ReformUntil>0)return Muster(t);
            if(EmergencyManeuver(t))return true;
            if(t.Plan=="Decoy" && _elapsed-t.MarchStarted>=Setting("DecoyReturn"))
            {
                Coordinate("Decoy");
                return Finish(t,false);
            }
        }
        if(t.Objective is {} prior)
        {
            bool visible=prior is Unit unit?_contacts.Contains(unit):_sites.Contains((Structure)prior);
            if(visible || Omniscient || prior is Structure && _vision!.IsVisible(t.X,t.Y))
            {
                if(t.LastHp>prior.Hp)t.Progress=_elapsed;
                t.Damage+=Math.Max(0,t.LastHp-prior.Hp);
                t.LastHp=prior.Hp;
                if(prior.IsDead || prior.Owner==_owner)
                {
                    if(!FollowThrough(t))return Finish(t,true);
                }
                else if(visible){t.X=prior.CenterX;t.Y=prior.CenterY;}
            }
            if(!visible || prior is Structure intel && _claimedSites.Contains(intel))
            {
                foreach(var u in group)if(u.Target==prior)u.CancelAttack();
                t.Objective=t.Intent=null;
            }
        }
        if(group.Count<t.Original*_policy.Value("BreakOffFraction",.4f,0,1))
            return BeginReform(t) || Finish(t,false);
        if(t.Id!=0)Reinforce(t);
        if(_elapsed<t.Next)return true;
        t.Next=_elapsed+_policy.Value("OrdersSeconds",3,.2f);
        if(t.Id!=0 && Outmatched(t))return BeginReform(t) || Finish(t,false);
        float radius=_policy.Value("GatherRadius",6,1);
        int near=group.Count(u=>DistanceSquared(u.X,u.Y,t.X,t.Y)<=radius*radius);
        float average=group.Average(u=>DistanceSquared(u.X,u.Y,t.X,t.Y));
        if(average<t.Distance)
        {t.Distance=average;t.Progress=_elapsed;}
        if(_elapsed-t.Progress>_policy.Value("StuckSeconds",22,1))
        {
            if(t.Objective is Structure blocked)_avoidUntil[blocked.Id]=_elapsed+_policy.Value("RetryTarget",40,0);
            return Finish(t,false);
        }
        if(t.Rally && near<group.Count*_policy.Value("GatherRatio",.55f,0,1) &&
            _elapsed-t.MarchStarted<_policy.Value("GatherTimeout",20,0))return true;
        if(t.Rally){t.Rally=false;t.Distance=float.MaxValue;t.Progress=_elapsed;}
        if(t.Objective==null && PickObjective(group,t.Plan,t) is {} target)
        {
            t.Objective=t.Intent=target;t.LastHp=target.Hp;
            t.X=target.CenterX; t.Y=target.CenterY;
            t.Distance=float.MaxValue;t.Progress=_elapsed;
            Note("Focus",t.Plan+" "+target.Type+" #"+target.Id);
        }
        if(t.Objective is {} obj)
        {
            IssueFocus(t,obj);
        }
        else
        {
            if(LastSite() is {} goal && FindApproach(goal.X,goal.Y,
                _policy.Int("SearchTolerance",6,0,24),_world.IsPassable,out var approach))
            {t.X=approach.X;t.Y=approach.Y;}
            else if(near>0)return Finish(t,false);
            var idle=group.Where(u=>u.State==UnitState.Idle && u.Target==null).ToList();
            if(idle.Count>0)_world.OrderRoute(idle,[(t.X,t.Y)],true);
        }
        return true;
    }

    private void Recall(Unit u)
    {
        _recovering[u]=_elapsed+_policy.Value("RegroupSeconds",10,0);
        u.CancelAttack();
        if(FindApproach(_homeX,_homeY,_policy.Int("SearchTolerance",6,0,24),_world.IsPassable,out var home))
            _world.OrderMove(u,home.X,home.Y);
        else _world.OrderStop(u);
        Note("Retreat",u.Type+" #"+u.Id);
    }

    private bool Finish(Section t,bool captured)
    {
        if(t.Id!=0)Note("SquadEnd",$"id={t.Id} role={t.Plan} left={t.Units.Count} filled={t.Reinforced}");
        if(t.Protected!=null)
        {
            foreach(var u in t.Units){_assigned.Remove(u);ReleaseOrders(u);}
            return false;
        }
        bool success=captured || t.Damage>=_policy.Value("MissionDamage",350,1);
        Learn(t,success);
        bool losses=t.Units.Count<t.Original;
        if(t.Plan!="Search" && (success||losses))
        {
            _reinforce=success?0:Math.Min(_policy.Int("ExtraLimit",4,0),_reinforce+_policy.Int("ExtraAfterLoss",2,0));
            float delta=success?_policy.Value("SuccessDelta",20,0):-_policy.Value("FailureDelta",50,0);
            float initial=_policy.Value("Plan."+t.Plan,1,0);
            _experience[t.Plan]=Math.Clamp(_experience.GetValueOrDefault(t.Plan)+delta,
                Math.Min(0,_policy.Value("WeightFloor",10,0)-initial),Math.Max(0,_policy.Value("WeightCeiling",100,0)-initial));
        }
        foreach(var u in t.Units)
        {
            _assigned.Remove(u);
            if(!success && t.Plan!="Search" && _policy.Has("Regroup"))Recall(u);
            else if(t.Id!=0)ReleaseOrders(u);
            else if(_world.HasTacticalOrder(u) && u.Target==null)_world.OrderStop(u);
        }
        Note("Result",$"{t.Plan} success={success} damage={t.Damage:F0} left={t.Units.Count}/{t.Original}");
        return false;
    }
}
#endif
