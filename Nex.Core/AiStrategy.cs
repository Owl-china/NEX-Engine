#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Nex.Core;

public sealed partial class GameWorld
{
    internal bool CanSettle(Unit mcv,int x,int y,int w,int h) =>
        CheckBuildSite(x,y,w,h,allowDecorations:true)==BuildSiteStatus.Ready && !HasOtherUnitInside(mcv,x,y,w,h);

    // Access to intelligence never grants a weapon the ability to lock a concealed target.
    internal bool CanDesignate(int owner,Unit u) => !Concealed(u,owner) && !IsHiddenByGap(u);

    // The first tile outside the lower-right door must fit the entire vehicle. The origin
    // overlaps its own factory by design, so do not apply full-width path checks to the origin.
    internal bool LeaveFactoryDoor(Unit u)
    {
        int x=(int)u.X,y=(int)u.Y;
        if (u.PathClearance==0 || u.State!=UnitState.Idle || u.InMotion ||
            !Structures.Any(s=>s.Owner==u.Owner && !s.IsDead && s.IsDoorCell(x,y) &&
                BuildingCatalog.FactoryKind(s.Type)==BuildingCatalog.WarFactory))return false;
        if(!CanOccupyTerrain(u,x+1,y+1) || !CanStep(x,y,x+1,y+1) ||
           !IsPassable(x+1,y) || !IsPassable(x,y+1) || OverlapsOtherUnit(u,x+1.5f,y+1.5f))return false;
        u.MoveAlong([(x+1.5f,y+1.5f)]);
        return true;
    }
}

public sealed partial class SkirmishAi
{
    private readonly RuleRow _policy;
    private readonly FogOfWar? _vision;
    private readonly List<Unit> _contacts=new();
    private readonly List<Structure> _sites=new();
    private readonly List<Unit> _ownForce=new();
    private readonly Dictionary<int,(string Role,float Seen)> _sightings=new();
    private readonly Dictionary<string,int> _threats=new();
    private readonly record struct Intel(float X,float Y,float Seen,bool Capture,bool Spy,float Priority);
    private readonly Dictionary<int,Intel> _knownSites=new();
    // Expired reports provide a place to reconnoitre, never a live target or a firing solution.
    private (float X,float Y,float Until)? _recheck;
    private float _nextRecheck;
    private float _elapsed,_homeX,_homeY,_lastFunded;
    private bool _shortOfFunds;
    private bool _hasHome;
    private Structure? _headquarters;

    public Action<string,string>? Trace { get; set; }
    public bool UsesStrategy => _vision!=null;
    public bool Omniscient => _vision?.FullVisibility==true;
    internal int? HeadquartersId => _headquarters?.Id;
    internal bool HasContact(Unit u) => _contacts.Contains(u);
    private void Note(string kind,string text) => Trace?.Invoke(kind,text);

    // Resolve once per match. INI is the policy layer, never a replacement for game rule checks.
    private static RuleRow ReadPolicy(Faction faction,AiDifficulty difficulty,string? policyText)
    {
        var row=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in new[]{Environment.CurrentDirectory,AppContext.BaseDirectory})
        {
            var path=Path.Combine(root,"rules","SkirmishAi.beta.ini");
            if(policyText==null&&!File.Exists(path))continue;
            var data=UnitRules.ParseSections(policyText??File.ReadAllText(path));
            void Merge(string name)
            {
                if(data.TryGetValue(name,out var source))
                    foreach(var (k,v) in source) row[k]=v;
            }
            Merge("Skirmish");
            Merge(faction.ToString());
            Merge(difficulty.ToString());
            Merge(faction+"."+difficulty);
            if(row.TryGetValue("Personality",out var style)) Merge("Style."+style);
            break;
        }
        return new RuleRow(row);
    }

    private void UpdateStrategy(float dt)
    {
        _elapsed+=dt; _decisionTimer-=dt; _attackTimer-=dt;
        _fleeTimer=Math.Max(0,_fleeTimer-dt);
        _repositionTimer=Math.Max(0,_repositionTimer-dt);
        if(_decisionTimer>0 || !_policy.Has("Active"))return;
        _decisionTimer+=_decisionInterval;
        if(_decisionTimer<0)_decisionTimer=0;
        Observe();
        Review();
        if(_policy.Has("ClearFactoryDoor"))
            foreach (var u in _world.Units)
                if (u.Owner==_owner && u.IsVehicle && !u.IsDead && !u.IsLoaded && !u.IsAircraft &&
                    !u.IsNaval && _world.LeaveFactoryDoor(u)) Note("Exit",u.Type+" #"+u.Id);
        if(_world.CreditsFor(_owner)>=_policy.Int("LowCash",500,0))_lastFunded=_elapsed;
        bool shortage=_policy.Has("AdaptToShortage") && _elapsed-_lastFunded>=_policy.Value("LowCashSeconds",90,1);
        if(shortage!=_shortOfFunds)Note("Economy",shortage?"缩编出击":"恢复编制");
        _shortOfFunds=shortage;
        if(_policy.Has("AutoDeploy")) ExpandBase();
        if(_policy.Has("Evacuate")) FleeBase();
        if(_policy.Has("RestoreYard")) RebuildBase();
        var reserve=PlanBase();
        PlanOutpost(reserve);
        if(_policy.Has("Recruit")) Recruit(reserve);
        if(_policy.Has("Operations")) PlanOperations();
        CommandForces();
    }

    private int Threat(string role)=>_threats.GetValueOrDefault(role);

    private (float X,float Y)? LastSite()
    {
        float score=float.NegativeInfinity;
        (float X,float Y)? p=null;
        float falloff=_policy.Value("DistanceCost",1,0);
        foreach(var (id,b) in _knownSites)
        {
            if(b.Priority<=0 || _avoidUntil.ContainsKey(id) || _claimedSites.Any(s=>s.Id==id))continue;
            float value=b.Priority-falloff*MathF.Sqrt(DistanceSquared(_homeX,_homeY,b.X,b.Y));
            if(value>score) { score=value; p=(b.X,b.Y); }
        }
        return p;
    }

    private float SitePriority(Structure site)
    {
        var type=BattleRules.For(site.Type)?.Id??site.Type;
        return _policy.Value("Target."+type,_policy.Value("Target.Default",50,0),0);
    }

    private (float X,float Y)? ReconPoint()
    {
        if(_recheck is not {} p || p.Until<_elapsed || _vision!.IsVisible(p.X,p.Y))return null;
        return (p.X,p.Y);
    }

    private void Observe()
    {
        _vision!.Recompute(_world,_owner);
        _contacts.Clear(); _sites.Clear(); _ownForce.Clear(); _threats.Clear();
        // A captured yard can precede our own in the world's creation order.
        // Never move the base centre by accident when that happens.
        if(!_policy.Has("KeepHeadquarters",true) || _headquarters==null || _headquarters.IsDead ||
            _headquarters.IsPacking || _headquarters.Owner!=_owner || _world.GetStructure(_headquarters.Id)!=_headquarters)
            _headquarters=_world.Structures.FirstOrDefault(b=>b.Owner==_owner && !b.IsDead &&
                !b.IsUnderConstruction && !b.IsPacking && BuildingCatalog.IsConstructionYard(b.Type));
        var main=_headquarters;
        if(main!=null){_homeX=main.CenterX;_homeY=main.CenterY;_hasHome=true;}
        foreach(var u in _world.Units)
        {
            if(u.IsDead)continue;
            if(u.Owner==_owner)
            {
                if(u.IsLoaded || u.IsSpawned)continue;
                if(!_hasHome || u.Type==McvType && main==null){_homeX=u.X;_homeY=u.Y;_hasHome=true;}
                if(u.Type!=ProductCatalog.HarvesterType && u.Type!=McvType && !u.Suspended && !u.IsCrashing)
                    _ownForce.Add(u);
                continue;
            }
            if(!Omniscient && (u.IsLoaded || !_vision.IsVisible(u) || !_world.CanDesignate(_owner,u)))continue;
            if(!u.IsLoaded)_contacts.Add(u);
            _sightings[u.Id]=(u.IsAirTarget?"Air":u.IsNaval?"Naval":u.IsVehicle?"Armor":"Infantry",_elapsed);
        }
        float forget=_elapsed-_policy.Value("ThreatMemorySeconds",30,0);
        foreach(var (id,s) in _sightings)
        {
            if(s.Seen<forget || Omniscient && s.Seen<_elapsed){_sightings.Remove(id);continue;}
            _threats[s.Role]=Threat(s.Role)+1;
        }
        foreach(var b in _world.Structures)
        {
            if(b.IsDead || b.Owner==_owner || !Omniscient && !_vision.IsVisible(b))continue;
            _sites.Add(b);
            if(BattleRules.For(b.Type)?.Wall==true)continue;
            if(!_knownSites.ContainsKey(b.Id)) Note("Sight",b.Type+" #"+b.Id);
            _knownSites[b.Id]=new(b.CenterX,b.CenterY,_elapsed,GameWorld.CanCapture(b),GameWorld.CanInfiltrate(b),SitePriority(b));
        }
        // A moving enemy that disappears into fog no longer supplies its current position.
        // Preserve attacks on stationary last-known sites until they are rechecked.
        if(!Omniscient && _policy.Has("DropLostContacts"))
            foreach(var u in _ownForce)
                if(u.Target is Unit foe && foe.Owner!=_owner && !_contacts.Contains(foe) &&
                    !u.IsBombingEscape && !u.IsLanding)u.CancelAttack();
        if(_recheck!=null && ReconPoint()==null)_recheck=null;
        float expiry=_elapsed-_policy.Value("SiteMemorySeconds",120,0);
        foreach(var (id,m) in _knownSites)
            if(m.Seen<expiry || m.Seen<_elapsed && _vision.IsVisible(m.X,m.Y))
            {
                float window=_policy.Value("RevisitSeconds",0,0);
                if(m.Seen<expiry && m.Priority>0 && window>0 && !_vision.IsVisible(m.X,m.Y))
                    _recheck=(m.X,m.Y,_elapsed+window);
                _knownSites.Remove(id);
                Note("Forget",id.ToString());
            }
    }

    private sealed record Choice(ProductDefinition Product,float Weight,int Cap,string Need);
    private readonly Dictionary<string,List<Choice>> _pools=new();
    private readonly HashSet<string> _special=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _screen=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _scoutTypes=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,int> _troops=new();
    private float _lastRecruit;
    private void ConfigureForces()
    {
        _special.UnionWith(_policy.List("Specialists"));
        _screen.UnionWith(_policy.List("ScreenUnits"));
        _scoutTypes.UnionWith(_policy.List("Scouts"));
        ConfigureSquads();
        foreach(var type in _policy.List("Roster"))
        {
            if(ProductCatalog.Get(type.ToLowerInvariant()) is not {} p || p.CarrierDeck ||
                p.UnitType==ProductCatalog.HarvesterType || p.UnitType==McvType)continue;
            if(!_pools.TryGetValue(p.FactoryType,out var pool)) _pools.Add(p.FactoryType,pool=new());
            pool.Add(new(p,_policy.Value("Weight."+type,1,0),_policy.Int("Cap."+type,8,0,500),
                _policy["Need."+type]??""));
        }
    }

    private float Demand(string need)
    {
        return need switch
        {
            "Capture"=>_policy.Has("Operations")&&_policy.Has("UseCapture")&&_knownSites.Values.Any(b=>b.Capture)?1:0,
            "Spy"=>_policy.Has("Operations")&&_policy.Has("UseInfiltration")&&_knownSites.Values.Any(b=>b.Spy)?1:0,
            "Landing"=>_policy.Has("Operations") && _policy.Has("UseLanding") && _knownSites.Count!=0 ? 1:0,
            "Raid"=>_policy.Has("Operations")&&_policy.Has("UseRaidTransport")&&_knownSites.Count!=0?1:0,
            "Siege"=>_knownSites.Count!=0 ? _policy.Value("SiegeBonus",1,0) : 0,
            ""=>1,
            _=>1+Math.Min(Threat(need),_policy.Int("CounterCap",4,0))*_policy.Value("CounterBonus",.5f,0)
        };
    }

    private void Recruit(int reserved)
    {
        if(_elapsed<_lastRecruit)return;
        _lastRecruit=_elapsed+_policy.Value("RecruitSeconds",1,0);
        _troops.Clear();
        int forceSize=0;
        foreach(var u in _world.Units)
        {
            if(u.Owner!=_owner || u.IsDead || u.IsSpawned || u.Type==ProductCatalog.HarvesterType || u.Type==McvType)continue;
            _troops[u.Type]=_troops.GetValueOrDefault(u.Type)+1;
            forceSize++;
        }
        foreach(var pool in _pools.Values)
            foreach(var c in pool)
            {
                var type=c.Product.UnitType;
                int queued=_world.QueuedCountFor(_owner,type);
                _troops[type]=_troops.GetValueOrDefault(type)+queued;
                forceSize+=queued;
            }
        int max=_policy.Int("ForceLimit",80,0,1000);
        int floor=Math.Max(reserved,_policy.Int("CashFloor",0,0));
        if(_headquarters!=null && !_shortOfFunds && _ownForce.Count>=_policy.Int("MinArmyForSaving",3,0) && SafeToSpend)
            floor=Math.Max(floor,_policy.Int("EmergencyCash",0,0));
        RequestReplacements();
        bool armorFirst=_policy.Has("ArmorFirst");
        foreach(var s in _world.Structures.OrderByDescending(s=>armorFirst && BuildingCatalog.FactoryKind(s.Type)==BuildingCatalog.WarFactory))
        {
            if(forceSize>=max)break;
            if(s.Owner!=_owner || s.IsDead || s.IsUnderConstruction || s.FactoryHeld || s.IsPacking ||
               !_pools.TryGetValue(BuildingCatalog.FactoryKind(s.Type),out var pool) || _world.ProductionQueueCount(s)>0) continue;
            int cash=_world.CreditsFor(_owner)-floor;
            Choice? winner=null;float best=0;
            foreach(var c in pool)
            {
                var p=c.Product; var type=p.UnitType;
                int n=_troops[type];
                if(n>=c.Cap || c.Weight<=0 || _world.ProductionCostFor(_owner,p)>cash || !_world.IsProductUnlocked(_owner,type) ||
                   ProductCatalog.NeedsBerth(type)&&!_world.HasFreeAirfieldBerth(_owner))continue;
                float score=c.Weight*TrainingBias(type)*Demand(c.Need)*(_replacementOrders.Contains(type)?_policy.Value("SquadProductionBias",1,1):1)/(1+n);
                if(_siegeOrder.Contains(type))score*=_policy.Value("GunProductionBias",1,1);
                if(score>best){best=score;winner=c;}
            }
            if(winner==null)continue;
            var pick=winner.Product;
            if(!_world.EnqueueProduction(s,pick.UnitType))continue;
            _troops[pick.UnitType]++; forceSize++;
            Note("Train",pick.UnitType+" "+winner.Need);
            if(_siegeOrder.Contains(pick.UnitType))
            {
                Note("SquadOrder","Siege "+pick.UnitType);
                _siegeOrder.Clear();
            }
        }
    }
}
#endif
