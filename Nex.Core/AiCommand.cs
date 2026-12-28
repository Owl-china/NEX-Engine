#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nex.Core;

public sealed partial class SkirmishAi
{
    // All intelligence, timeouts and outcome memory belong to this commander and this match.
    private string _stance="Balanced";
    private bool _exposed,_airRisk,_tankRisk,_fortress;
    private float _nextReview,_counterUntil,_combinedUntil,_nextOutpost,_deployBy;
    private int _lossRun;
    private (int X,int Y)? _outpost;
    private readonly Dictionary<(int X,int Y),int> _danger=new();
    private readonly Dictionary<string,int> _record=new();
    private readonly Dictionary<Unit,float> _evading=new();
    internal RuleRow Doctrine=>_policy;
    internal string Stance=>_stance;
    private float Setting(string key)=>_policy.Value(key,0,0);
    private bool Matches(string list,string type)=>OperationRank(OperationList(list),type)>0;
    private bool InRange(float ax,float ay,float bx,float by,float r)=>DistanceSquared(ax,ay,bx,by)<=r*r;
    private bool Combined=>_policy.Has("CombinedArms") && _elapsed<_combinedUntil;
    private bool Pushing=>_stance is "Rush" or "Counter" or "Assault";
    private bool InCrisis=>_stance=="Survival";
    private bool Intruder(Unit u)=>_policy.Has("InterceptSpecialists") && (u.IsInfiltrator || u.Type==ProductCatalog.EngineerType);
    private float _nextSalvage;
    private void SalvageDry(Structure[] own,int mines,int army)
    {
        if(!_policy.Has("SalvageDry") || !_shortOfFunds || _elapsed<_nextSalvage ||
           mines<=_policy.Int("DryKeepMines",1,1) || army>_policy.Int("DryArmyLimit",5,0) ||
           !own.Any(s=>BuildingCatalog.FactoryKind(s.Type) is BuildingCatalog.Barracks or BuildingCatalog.WarFactory))return;
        var extra=own.Where(s=>BuildingCatalog.IsRefinery(s.Type) && !s.IsUnderConstruction)
            .MaxBy(s=>DistanceSquared(s.CenterX,s.CenterY,_homeX,_homeY));
        if(extra!=null && _world.Sell(extra))
        {
            _baseHealth.Remove(extra.Id);
            _nextSalvage=_elapsed+Setting("DrySaleSeconds");
            Note("Salvage",extra.Type);
        }
    }
    private bool SafeToSpend=>!InCrisis && _stance!="Counter";

    private void Review()
    {
        foreach(var (u,until) in _evading)
            if(until<=_elapsed || u.IsDead || u.Owner!=_owner)_evading.Remove(u);
        if(_elapsed<_nextReview || !_hasHome)return;
        _nextReview=_elapsed+_policy.Value("StrategySeconds",5,1);
        _airRisk=Threat("Air")>=_policy.Int("AirThreat",2,1);
        _tankRisk=Threat("Armor")>=_policy.Int("TankThreat",3,1);
        _fortress=_sites.Count(s=>_siegeTargets.Contains(SiteCode(s)))>=_policy.Int("FortressCount",3,1);
        int attackers=0,guards=0,enemy=0;
        var enemyYard=_sites.FirstOrDefault(b=>BuildingCatalog.IsConstructionYard(b.Type));
        foreach(var u in _contacts)
        {
            if(u.AttackDamage<=0 || u.Type==ProductCatalog.HarvesterType)continue;
            enemy++;
            if(InRange(u.X,u.Y,_homeX,_homeY,Setting("CrisisRadius")))attackers++;
            if(enemyYard!=null && InRange(u.X,u.Y,enemyYard.CenterX,enemyYard.CenterY,Setting("CrisisRadius")))guards++;
        }
        _exposed=enemyYard!=null && guards<=_policy.Int("WindowGuards",2,0) &&
            (enemy>=_policy.Int("WindowMinEnemy",4,1) ||
             _sites.Any(b=>b.IsUnderConstruction && Matches("WindowFacilities",SiteCode(b))));
        if(!_policy.Has("AdaptiveStrategy"))return;
        int army=_ownForce.Count(u=>u.AttackDamage>0);
        var structures=_world.Structures.Where(b=>b.Owner==_owner && !b.IsDead).ToArray();
        int mines=structures.Count(b=>BuildingCatalog.IsRefinery(b.Type));
        bool threat=attackers>=_policy.Int("CrisisEnemies",3,1);
        if(threat)_counterUntil=_elapsed+Setting("CounterWindow");
        string next=(_headquarters==null && structures.Length>0 && (QueuedOrAlive(McvType)>0 || !_shortOfFunds && _world.IsProductUnlocked(_owner,McvType)) || threat && attackers>=army)?"Survival":
            threat?"Defense":_elapsed<_counterUntil?"Counter":
            _lossRun>=_policy.Int("ChangeAfterLoss",2,1) || _fortress?"Attrition":
            _exposed && army>0?"Rush":
            enemy>0 && army>=enemy*Setting("PushRatio")?"Assault":
            mines<_policy.Int("EconomyGoal",2,1)?"Economy":
            _world.CreditsFor(_owner)>=Setting("TechCash") && BaseList("BaseDevelopment").Any(t=>!structures.Any(b=>b.Type==t))?"Tech":
            enemy>0 && army>=enemy*Setting("PressRatio")?"Rush":"Balanced";
        if(_stance!=next)
        {
            _stance=next;
            Note("Strategy",$"{next} army={army} enemy={enemy} guards={guards} incoming={attackers}");
            if(Pushing && _elapsed>=Setting("OpeningSeconds"))
                _attackTimer=Math.Min(_attackTimer,Setting("CombinedStep"));
        }
    }

    private float Pace()
    {
        if(_policy.Has("SequenceAttacks") && Combined)return Math.Max(1,Setting("CombinedStep"));
        return Math.Max(1,Setting("WaveSeconds")*(Pushing?Setting("PressureInterval"):
            _stance is "Defense" or "Survival"?Setting("DefendInterval"):1));
    }

    private void Coordinate(string source)
    {
        if(!_policy.Has("CombinedArms") || Combined)return;
        _combinedUntil=_elapsed+Setting("CombinedWindow");
        _nextAir=Math.Min(_nextAir,_elapsed);
        _nextSea=Math.Min(_nextSea,_elapsed);
        if(_policy.Has("SequenceAttacks") && _elapsed>=Setting("OpeningSeconds"))
        {
            _attackTimer=Math.Min(_attackTimer,Setting("CombinedStep"));
            _raidAgain=Math.Min(_raidAgain,_elapsed+Setting("CombinedStep"));
        }
        Note("Coordinate",source);
    }

    private float TrainingBias(string type)
    {
        float factor=Math.Max(0,1+_record.GetValueOrDefault(type)*Setting("VeteranBias"));
        if(!_policy.Has("ReactiveProduction"))return factor;
        if(Threat("Infantry")>Threat("Armor") && Matches("AntiInfantry",type))factor*=1+Setting("CounterBonus");
        if((_airRisk && Matches("SquadCore.AntiAir",type)) || (_tankRisk && Matches("SquadCore.Hunter",type)) ||
            (_fortress && Matches("SquadCore.Siege",type)))factor*=Setting("SpecialtyWeight");
        return factor;
    }

    private float PlanFactor(string plan)
    {
        if(plan=="AntiAir" && !_airRisk || plan=="Hunter" && !_tankRisk ||
           plan=="Cutoff" && !_contacts.Any(u=>!u.IsAirTarget && u.IsVehicle && u.State==UnitState.Moving) ||
           plan=="Decoy" && (!_fortress || _sections.Any(t=>t.Plan=="Decoy")))return 0;
        if(_stance=="Attrition")return plan is "Raid" or "Flank" or "Siege" or "Decoy"?Setting("RaidWeight"):1;
        if(Pushing && plan=="Assault" || Combined && plan=="Flank")return Setting("RushWeight");
        return 1;
    }

    private (int,int) Sector(float x,float y)
    {
        int size=_policy.Int("MemoryCells",12,1);
        return ((int)x/size,(int)y/size);
    }

    private void Learn(Section t,bool success)
    {
        if(!_policy.Has("LearnRoutes") || t.Id==0)return;
        int change=success?1:-1,limit=_policy.Int("MemoryLimit",4,0,50);
        _lossRun=success?0:_lossRun+1;
        var key=Sector(t.EntryX,t.EntryY);
        _danger[key]=Math.Clamp(_danger.GetValueOrDefault(key)-change,0,limit);
        foreach(string type in t.Roster)_record[type]=Math.Clamp(_record.GetValueOrDefault(type)+change,-limit,limit);
        Note("Learn",$"{t.Plan} sector={key} risk={_danger[key]} losses={_lossRun}");
    }

    private float Risk(float x,float y)
    {
        if(!_policy.Has("ReadBattle"))return 0;
        float r=Setting("RiskRadius");
        return _sites.Count(b=>_siegeTargets.Contains(SiteCode(b)) && SiteDistanceSq(b,x,y)<=r*r)*Setting("RiskCost")
            +_danger.GetValueOrDefault(Sector(x,y))*Setting("MemoryCost");
    }

    private float Evaluate(IDamageable target,string plan)
    {
        float bonus=0;
        if(target is Unit foe)
        {
            if(Intruder(foe))bonus+=Setting("IntruderBonus");
            if(_policy.Has("FinishWeak"))bonus+=(1-foe.Hp/foe.MaxHp)*Setting("FinishBonus");
            if(_policy.Has("RateThreats"))bonus+=foe.AttackDamage*Setting("DangerBonus");
            if(plan=="AntiAir" && foe.IsAirTarget || plan=="Hunter" && !foe.IsAirTarget && foe.IsVehicle ||
                plan=="Cutoff" && foe.State==UnitState.Moving && foe.IsVehicle)bonus+=Setting("CounterFocus");
            if(plan=="Fleet" && _policy.Has("Blockade") && foe.IsNaval)bonus+=Setting("FleetBonus");
            if(_policy.Has("CautiousPursuit"))bonus-=Risk(foe.X,foe.Y);
        }
        if(target is Structure site && _policy.Has("ReadBattle"))
        {
            string code=SiteCode(site);
            if(_airRisk && Matches("AirTargets",code) || _tankRisk && Matches("IndustryTargets",code) ||
                _fortress && Matches("EnergyTargets",code))bonus+=Setting("CounterTargetBonus");
            if(_exposed && BuildingCatalog.IsConstructionYard(site.Type))bonus+=Setting("WindowBonus");
            if(Matches("WindowFacilities",code) && site.SuperWeaponCharge>=Setting("StrikeReady"))bonus+=Setting("CounterFocus");
            if(plan!="Siege")bonus-=Risk(site.CenterX,site.CenterY);
            if(Combined && plan=="Air" && Matches("EnergyTargets",code))bonus+=Setting("JointTargetBonus");
            if(_policy.Has("Blockade") && plan=="Fleet" && BuildingCatalog.IsRefinery(site.Type))bonus+=Setting("FleetBonus");
        }
        return bonus;
    }

    // Reuse the existing deployment validation. Only an additional MCV gets a travel order.
    private void PlanOutpost(int reserve)
    {
        if(_outpost!=null && QueuedOrAlive(McvType)==0)_outpost=null;
        if(!_policy.Has("Outposts") || _headquarters==null || !SafeToSpend || _elapsed<_nextOutpost ||
            _outpost!=null || QueuedOrAlive(McvType)>0 || ProductCatalog.Get(McvType) is not {} p ||
            _world.CreditsFor(_owner)<reserve+Math.Max(Setting("OutpostCash"),_world.ProductionCostFor(_owner,p)) ||
            !_world.IsProductUnlocked(_owner,McvType))return;
        var yards=_world.Structures.Where(b=>b.Owner==_owner && !b.IsDead && BuildingCatalog.IsConstructionYard(b.Type)).ToList();
        if(yards.Count>=_policy.Int("OutpostLimit",2,1,8))return;
        var factory=_world.Structures.FirstOrDefault(b=>b.Owner==_owner && !b.IsDead && !b.IsUnderConstruction &&
            !b.FactoryHeld && BuildingCatalog.FactoryKind(b.Type)==p.FactoryType && _world.ProductionQueueCount(b)==0);
        if(factory==null)return;
        _nextOutpost=_elapsed+Setting("OutpostRetry");
        var cell=_world.OreCells().Where(c=>yards.All(b=>!InRange(c.X,c.Y,b.CenterX,b.CenterY,Setting("OutpostMinOreDistance"))) &&
            !_contacts.Any(u=>u.AttackDamage>0 && InRange(c.X,c.Y,u.X,u.Y,Setting("OutpostThreatRadius"))))
            .OrderBy(c=>DistanceSquared(c.X,c.Y,_homeX,_homeY)).FirstOrDefault();
        if(cell.Amount<=0 || !_world.EnqueueProduction(factory,McvType))return;
        _outpost=(cell.X,cell.Y);
        _deployBy=0;
        Note("Outpost","queued "+_outpost);
    }

    private bool DispatchOutpost(Unit mcv)
    {
        if(_outpost!=null && _deployBy==0)_deployBy=_elapsed+Setting("OutpostTravel");
        if(_outpost is not {} goal || _headquarters==null || _elapsed>=_deployBy)
        { _outpost=null; return false; }
        if(mcv.State==UnitState.Moving)return true;
        var b=_faction==Faction.Soviet?BuildingCatalog.SovietConstructionYardDef:BuildingCatalog.ConstructionYardDef;
        int radius=_policy.Int("OutpostRadius",7,1,24);
        if(InRange(goal.X,goal.Y,mcv.X,mcv.Y,radius) && CanExpandAt(mcv,b.Width,b.Height))
        { _outpost=null;Note("Outpost","deploy");return false; }
        _planner??=new Pathfinder(_world);
        _planner.UseMover(mcv);
        bool Clear(int x,int y)=>_world.IsPassable(x,y) && CanExpandAt(mcv,b.Width,b.Height,x+.5f,y+.5f) &&
            _planner.FindPath((int)mcv.X,(int)mcv.Y,x,y,mcv.CanCrushDecorations,mcv.IsHovering,false,mcv.PathClearance) is {Count:>0};
        if(FindApproach(goal.X,goal.Y,radius,Clear,out var spot))
        {
            _world.OrderMove(mcv,spot.X,spot.Y);
            Note("Outpost","move "+spot);
            return true;
        }
        Note("Outpost","no reachable foundation");
        _outpost=null;
        return false;
    }
    private bool ScreenAdvance(Section team)
    {
        if(team.Id==0 || !_policy.Has("ArmorScreen") || team.Plan=="Siege" || !team.Rally)return false;
        var armor=team.Units.Where(u=>u.IsVehicle && !Matches("SquadCore.AntiAir",u.Type)).ToList();
        if(armor.Count==0 || armor.Count==team.Units.Count)return false;
        float dx=_homeX-team.X,dy=_homeY-team.Y,len=Math.Max(1,MathF.Sqrt(dx*dx+dy*dy));
        float gap=Setting("FrontGap")/len;
        if(!FindApproach(team.X+dx*gap,team.Y+dy*gap,_policy.Int("SearchTolerance",6,0,24),_world.IsPassable,out var rear))return false;
        _world.OrderRoute(armor,[(team.X,team.Y)],true);
        _world.OrderRoute(team.Units.Except(armor).ToList(),[rear],true);
        Note("Screen",$"id={team.Id} front={armor.Count}");
        return true;
    }

    private void CoverRetreat(Section team,(float X,float Y) home)
    {
        var cover=_policy.Has("RetreatCover")?team.Units.Where(u=>u.IsVehicle && Matches("ReserveUnits",u.Type))
            .MaxBy(u=>u.Hp):null;
        if(cover==null || team.Units.Count<2)
        { _world.OrderRoute(team.Units,[home],false);return; }
        team.ScreenUntil=_elapsed+Setting("ScreenSeconds");
        _world.OrderRoute(team.Units.Where(u=>u!=cover).ToList(),[home],false);
        _world.OrderGuard(cover,team.Units.First(u=>u!=cover),Setting("EscortRadius"));
        Note("RearGuard",$"id={team.Id} unit={cover.Id}");
    }

    private bool EmergencyManeuver(Section team)
    {
        if(!_policy.Has("Disperse"))return false;
        int moving=0;
        foreach(var u in team.Units)
        {
            if(_evading.ContainsKey(u)){moving++;continue;}
            bool strike=UnderStrike(u.X,u.Y);
            if(!strike && !(_policy.Has("ScatterSplash") && _contacts.Any(enemy=>enemy.Target is Unit victim &&
                team.Units.Contains(victim) && victim!=u && Matches("BlastUnits",enemy.Type) &&
                InRange(u.X,u.Y,victim.X,victim.Y,Setting("SplashRadius")))))continue;
            float dx=u.X-team.Units.Average(v=>v.X),dy=u.Y-team.Units.Average(v=>v.Y);
            float len=MathF.Sqrt(dx*dx+dy*dy);
            if(len==0){dx=u.Id%2==0?1:-1;len=1;}
            float r=Setting("ScatterDistance")/len;
            if(!FindApproach(u.X+dx*r,u.Y+dy*r,_policy.Int("SearchTolerance",6,0,24),
                (x,y)=>_world.IsPassable(x,y) && !UnderStrike(x,y),out var dest))continue;
            u.CancelAttack();_world.OrderMove(u,dest.X,dest.Y);
            if(u.State!=UnitState.Moving)continue;
            _evading[u]=_elapsed+Setting("SpreadCooldown");
            moving++;Note("Disperse",$"unit={u.Id}");
        }
        return moving==team.Units.Count;
    }

    private bool Outmatched(Section team)
    {
        if(!_policy.Has("ReadBattle") || team.Leader is not {} lead || team.Plan=="Decoy")return false;
        float radius=Setting("SkirmishRadius");
        float strength=team.Units.Sum(u=>u.Hp+u.AttackDamage);
        float threat=_contacts.Where(e=>e.AttackDamage>0 && e.CanTargetUnit(lead) &&
            InRange(e.X,e.Y,lead.X,lead.Y,radius)).Sum(e=>e.Hp+e.AttackDamage);
        if(threat<=strength*Setting("DangerRatio") || InRange(lead.X,lead.Y,_homeX,_homeY,Setting("SquadHomeRadius")))return false;
        Note("Withdraw",$"id={team.Id} local={strength:F0}/{threat:F0}");
        return true;
    }

    private bool LocalFire(Section team,Unit u,IDamageable objective)
    {
        if(!_policy.Has("FinishWeak") && !_policy.Has("RateThreats"))return false;
        var enemy=_contacts.Where(foe=>foe.AttackDamage>0 && u.ContactDistance(foe)<=u.RangeAgainst(foe) &&
            CanEngage(u,foe) && (!_policy.Has("AvoidOverkill") ||
            team.Units.Where(v=>v!=u && v.Target==foe && v.ContactDistance(foe)<=v.RangeAgainst(foe))
                .Sum(v=>v.DamageAgainst(foe))<foe.Hp*Setting("VolleyRatio")))
            .MaxBy(foe=>Evaluate(foe,team.Plan)+(_policy.Has("ProtectAA") && foe.Target is Unit ally &&
                team.Units.Contains(ally) && Matches("SquadCore.AntiAir",ally.Type)?Setting("CounterFocus"):0));
        if(enemy==null)
        {
            if(team.Plan=="AntiAir" && !u.IsAirTarget && objective is not Unit {IsAirTarget:true} &&
               _sections.FirstOrDefault(s=>s!=team && s.Id!=0 && s.Protected==null && s.Leader!=null && s.Plan!="AntiAir")?.Leader is {} lead)
            {
                if(u.Target==null && !_world.HasTacticalOrder(u))_world.OrderGuard(u,lead,Setting("CoverDistance"));
                return true;
            }
            return false;
        }
        float range=u.RangeAgainst(enemy);
        if(_policy.Has("Kite") && u.ReloadLeft>=Setting("KiteReload") && range>enemy.RangeAgainst(u)+Setting("RangeLead") &&
            u.ContactDistance(enemy)<enemy.RangeAgainst(u)+Setting("RangeLead"))
        {
            float dx=u.X-enemy.X,dy=u.Y-enemy.Y,scale=Setting("KiteStep")/Math.Max(1,MathF.Sqrt(dx*dx+dy*dy));
            if(FindApproach(u.X+dx*scale,u.Y+dy*scale,_policy.Int("SearchTolerance",6,0,24),
                (x,y)=>_world.IsPassable(x,y) && DistanceSquared(x+.5f,y+.5f,enemy.X,enemy.Y)>dx*dx+dy*dy,out var p))
            {
                u.CancelAttack();_world.OrderMove(u,p.X,p.Y);
                Note("Kite",u.Type);return true;
            }
        }
        if(BackOut(u,enemy))return true;
        if(u.Target!=enemy)_world.OrderAttack([u],enemy);
        return u.Target==enemy;
    }
}
#endif
