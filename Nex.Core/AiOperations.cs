#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>支援能力、渗透与运输突袭。决策只发原有命令，充能、占领、装卸和伤害由世界结算。</summary>
public sealed partial class SkirmishAi
{
    private readonly Dictionary<string,string[]> _operationLists = new();
    private readonly HashSet<Structure> _claimedSites = new();
    private readonly List<Unit> _armorGroup = new();
    private Raid? _raid;
    private float _raidAgain;

    private string[] OperationList(string key) =>
        _operationLists.TryGetValue(key,out var list) ? list : _operationLists[key] = _policy.List(key);

    private static int OperationRank(string[] names,string? type)
    {
        for (int i=0; i<names.Length; i++)
            if (string.Equals(names[i],type,StringComparison.OrdinalIgnoreCase)) return names.Length-i;
        return 0;
    }

    private static string SiteCode(Structure site) => BattleRules.For(site.Type)?.Id ?? site.Type;
    private static float SiteDistanceSq(Structure site,float x,float y) =>
        DistanceSquared(x,y,Math.Clamp(x,site.X,site.X+site.Width),Math.Clamp(y,site.Y,site.Y+site.Height));

    private bool InOperation(Unit u) => _raid is {} raid && (u==raid.Carrier || raid.Party.Contains(u));

    private void PlanOperations()
    {
        // 工程师结算在本轮下令之后。下一次决策先撤回对新占领建筑的旧攻击，
        // 保留友方维修、驻军和磁暴充能命令。
        if (_claimedSites.Count>0 && _policy.Has("UseCapture"))
            foreach (var u in _ownForce)
                if (u.Target is Structure captured && captured.Owner==_owner && _claimedSites.Contains(captured)
                    && !u.CanRepairBuilding && !u.IsCharging(captured) && !_world.CanGarrison(u,captured))
                    u.CancelAttack();
        if (BattleRules.Active is {SuperWeapons:true} db)
            foreach (var source in _world.Structures)
            {
                if (source.Owner!=_owner || !source.IsSuperWeaponReady || !_world.GrantsSupport(source) ||
                    !_world.SupportPowered(source) || GameWorld.SupportFor(source.Type)?["Type"] is not {} action ||
                    !_policy.Has("Use"+action)) continue;
                if (FireSupport(source,action,db))
                {
                    Note("Support",action);
                    if(action is "MultiMissile" or "LightningStorm" or "IronCurtain" or "ChronoSphere")Coordinate(action);
                }
            }

        _claimedSites.Clear();
        foreach (var u in _world.Units)
            if (u.Owner==_owner && !u.IsDead && !u.IsLoaded && (u.IsInfiltrator || u.Type==ProductCatalog.EngineerType)
                && u.Target is Structure b && b.Owner!=_owner && !b.IsDead) _claimedSites.Add(b);
        if (_raid!=null) AdvanceRaid(_raid);
        if (_raid==null && _elapsed>=_raidAgain)
        {
            if(_policy.Has("UseRaidTransport"))AssembleRaid(false);
            if(_raid==null && _policy.Has("UseLanding"))AssembleRaid(true);
        }
        AssignSpecialists();
    }

    private bool FireSupport(Structure source,string action,BattleRules db)
    {
        switch (action)
        {
            case "ForceShield": return ProtectBase(source,db);
            case "IronCurtain": return SupportArmor(source,db,false);
            case "ChronoSphere": return SupportArmor(source,db,true);
            case "MultiMissile": return StrikeArea(source,NuclearRadius(db));
            case "LightningStorm": return _world.WeatherStorms.Count==0 && StrikeArea(source,GameWorld.CloudRadius);
            case "SpyPlane":
            case "AmerParaDrop":
                var site = OperationSite(source.CenterX,source.CenterY,"StrikePriority");
                (float X,float Y)? point = site==null ? LastSite() : (site.CenterX,site.CenterY);
                if(action=="SpyPlane")point??=ReconPoint();
                return point is {} p && _world.FireSuperWeapon(source,p.X,p.Y);
            default: return false;
        }
    }

    private static float NuclearRadius(BattleRules db) =>
        WarheadRules.Get(WeaponRules.Get(db.Support["NuclearPayload"])?.Warhead)?.CellSpread ??
        GameWorld.SuperWeaponRadiusFor(BuildingCatalog.SovietMissileSilo);

    // 只使用地图上的公开预警。避免把传送队或刚取得的新建筑放入己方火力区。
    private bool UnderStrike(float x,float y)
    {
        if (_world.MissileFlights.Count==0 && _world.WeatherStorms.Count==0) return false;
        if (!_policy.Has("StrikeAvoidFriendly") || BattleRules.Active is not {} db) return false;
        bool hitsOwn=db.Support.Has("BlastAllSides",true);
        float blast=NuclearRadius(db), cloud=GameWorld.CloudRadius;
        foreach (var missile in _world.MissileFlights)
            if ((hitsOwn || missile.Owner!=_owner) && DistanceSquared(x,y,missile.X,missile.Y)<=blast*blast) return true;
        foreach (var storm in _world.WeatherStorms)
            if ((hitsOwn || storm.Owner!=_owner) && Math.Abs(x-storm.X)<=cloud && Math.Abs(y-storm.Y)<=cloud) return true;
        return false;
    }

    // 护盾强制断电，只有预警范围覆盖我方高价值建筑时才消耗。
    private bool ProtectBase(Structure source,BattleRules db)
    {
        if (_world.MissileFlights.Count==0 && _world.WeatherStorms.Count==0) return false;
        float warning = Math.Min(db.General.Frames("ForceShieldDuration"),_policy.Value("ShieldWarningSeconds",0,0));
        int best = _policy.Int("ShieldMinCost",0,0);
        Structure? chosen = null;
        void Consider(float x,float y,float radius)
        {
            foreach (var b in _world.Structures)
            {
                if (b.Owner!=_owner || b.IsDead || b.IsInvulnerable || b.IsPacking ||
                    db.Site(b.Type) is not {} def || def.Cost<best || SiteDistanceSq(b,x,y)>radius*radius) continue;
                chosen=b;
                best=def.Cost;
            }
        }
        foreach (var n in _world.MissileFlights)
            if (n.Owner!=_owner && n.Remaining<=warning) Consider(n.X,n.Y,NuclearRadius(db));
        foreach (var s in _world.WeatherStorms)
            if (s.Owner!=_owner && GameWorld.StormWarning-s.Elapsed<=warning) Consider(s.X,s.Y,GameWorld.CloudRadius);
        return chosen!=null && _world.FireSuperWeapon(source,chosen.CenterX,chosen.CenterY);
    }

    private bool StrikeArea(Structure source,float radius)
    {
        float rr=radius*radius, unitScore=_policy.Value("StrikeUnitScore",0,0);
        float bonus=_policy.Value("StrikeMultiplier",1,0);
        var priorities=OperationList("StrikePriority");
        bool safe=_policy.Has("StrikeAvoidFriendly") && BattleRules.Active?.Support.Has("BlastAllSides",true)==true;
        float best=0, tx=0,ty=0;
        void Evaluate(float x,float y)
        {
            if (safe)
            {
                foreach (var b in _world.Structures)
                    if (b.Owner==_owner && !b.IsDead && SiteDistanceSq(b,x,y)<=rr) return;
                foreach (var u in _world.Units)
                    if (u.Owner==_owner && !u.IsDead && !u.IsLoaded && !u.IsAirborne &&
                        DistanceSquared(u.X,u.Y,x,y)<=rr) return;
            }
            float score=0;
            foreach (var b in _sites)
            {
                if (b.IsDead || b.IsInvulnerable || b.Owner==_owner || SiteDistanceSq(b,x,y)>rr) continue;
                float value=BattleRules.For(b.Type)?.Cost ?? b.MaxHp;
                score+=OperationRank(priorities,SiteCode(b))>0 ? value*bonus : value;
            }
            foreach (var u in _contacts)
                if (!u.IsInvulnerable && !u.IsAirTarget && DistanceSquared(u.X,u.Y,x,y)<=rr) score+=unitScore;
            if(_policy.Has("CombinedArms") && _sections.Exists(s=>s.Intent is {} obj && DistanceSquared(obj.CenterX,obj.CenterY,x,y)<=rr))
                score*=Setting("StrikeAssist");
            if (score>best) { best=score; tx=x; ty=y; }
        }
        foreach (var b in _sites)
            if (!b.IsDead && !b.IsInvulnerable && b.Owner!=_owner) Evaluate(b.CenterX,b.CenterY);
        int samples=_policy.Int("StrikeUnitCandidates",0,0);
        foreach (var u in _contacts)
        {
            if (samples<=0) break;
            if (u.IsInvulnerable || u.IsAirTarget) continue;
            Evaluate(u.X,u.Y);
            samples--;
        }
        return best>0 && best>=_policy.Value("StrikeMinScore",0,0) && _world.FireSuperWeapon(source,tx,ty);
    }

    // 铁幕与超时空作用于整块区域。逐格排除同区步兵、采矿车、运输队和敌方装甲。
    private bool SupportArmor(Structure source,BattleRules db,bool warp)
    {
        float travel=_policy.Value("ChronoMinDistance",0,0);
        var objective=warp ? OperationSite(source.CenterX,source.CenterY,"StrikePriority",minDistance:travel) : null;
        if (warp && objective==null) return false;
        var allowed=OperationList("SupportArmor");
        float reach=_policy.Value("CurtainContactRange",0,0);
        int r=GameWorld.SupportCellRadius(source.Type);
        int minimum=_policy.Int(warp?"ChronoMinVehicles":"CurtainMinVehicles",1,1);
        int best=0, sx=0, sy=0;
        bool Inside(Unit u,int x,int y) => Math.Abs((int)u.X-x)<=r && Math.Abs((int)u.Y-y)<=r;
        bool Armor(Unit u) => u.IsVehicle && !u.IsNaval && !u.IsAircraft && !u.Suspended && !u.IsInvulnerable &&
            (!warp || Available(u)) &&
            !InOperation(u) && !db.Actor(u.ProfileType).Has("Organic") && OperationRank(allowed,u.Type)>0;
        bool InCombat(Unit lead)
        {
            foreach (var foe in _contacts)
                if (DistanceSquared(lead.X,lead.Y,foe.X,foe.Y)<=reach*reach) return true;
            foreach (var site in _sites)
                if (SiteDistanceSq(site,lead.X,lead.Y)<=reach*reach) return true;
            return false;
        }

        foreach (var lead in _world.Units)
        {
            if (lead.Owner!=_owner || lead.IsDead || lead.IsLoaded || !Armor(lead)) continue;
            if (warp ? SiteDistanceSq(objective!,lead.X,lead.Y)<travel*travel : !InCombat(lead)) continue;
            int x=(int)lead.X, y=(int)lead.Y, count=0;
            foreach (var u in _world.Units)
            {
                if (u.Owner!=_owner || u.IsDead || u.IsLoaded || u.IsAirborne || !Inside(u,x,y)) continue;
                if (!Armor(u)) { count=0; break; }
                count++;
            }
            if (count<minimum || count<=best) continue;
            foreach (var foe in _contacts)
                if (!foe.IsAirborne && Inside(foe,x,y)) { count=0; break; }
            if (!warp && db.Support.Has("CurtainAllSides",true))
                foreach (var site in _sites)
                    if (site.X<=x+r && site.X+site.Width>x-r && site.Y<=y+r && site.Y+site.Height>y-r)
                        { count=0; break; }
            if (count>best) { best=count; sx=x; sy=y; }
        }
        if (best==0) return false;
        if (!warp) return _world.FireSuperWeapon(source,sx+.5f,sy+.5f);

        _armorGroup.Clear();
        foreach (var u in _world.Units)
            if (u.Owner==_owner && !u.IsDead && !u.IsLoaded && !u.IsAirborne && Inside(u,sx,sy)) _armorGroup.Add(u);
        bool Clear(int x,int y)
        {
            foreach (var u in _armorGroup)
            {
                int tx=(int)u.X+x-sx, ty=(int)u.Y+y-sy;
                if (_world.HasUnitAt(tx,ty) || !_world.IsInside(tx,ty) || UnderStrike(tx+.5f,ty+.5f)) return false;
                int m=u.PathClearance;
                for (int dy=-m;dy<=m;dy++)
                    for (int dx=-m;dx<=m;dx++)
                        if (!_world.IsPassable(tx+dx,ty+dy) || !_world.CanStep(tx,ty,tx+dx,ty+dy)) return false;
            }
            return true;
        }
        if (objective==null || !FindApproach(objective.CenterX,objective.CenterY,
                _policy.Int("ChronoLandingRadius",0,0,32),Clear,out var dest) ||
            !_world.FireChronoFrom(source,sx+.5f,sy+.5f,dest.X,dest.Y)) return false;
        _world.OrderAttack(_armorGroup,objective);
        return true;
    }

    private static bool FindApproach(float cx,float cy,int radius,Func<int,int,bool> clear,out (float X,float Y) dest)
    {
        for (int ring=0;ring<=radius;ring++)
            for (int dy=-ring;dy<=ring;dy++)
                for (int dx=-ring;dx<=ring;dx++)
                {
                    if (Math.Max(Math.Abs(dx),Math.Abs(dy))!=ring) continue;
                    int x=(int)cx+dx, y=(int)cy+dy;
                    if (clear(x,y)) { dest=(x+.5f,y+.5f); return true; }
                }
        dest=default;
        return false;
    }

    // 优先列表每提升一位，相当于把目标拉近若干格。未列出的合法目标仍可补位。
    private Structure? OperationSite(float x,float y,string key,Unit? actor=null,float minDistance=0)
    {
        var ranking=OperationList(key);
        float weight=_policy.Value("SpecialistPriorityCells",0,0);
        bool specialist=actor!=null && (actor.IsInfiltrator || actor.Type==ProductCatalog.EngineerType);
        float contact=specialist && _policy.Has("SpecialistImmediate")
            ? AbilityRules.General.Number(actor!.IsInfiltrator?"InfiltrationRange":"CaptureRange") : 0;
        bool immediate=false;
        float best=float.NegativeInfinity;
        Structure? result=null;
        foreach (var b in _sites)
        {
            if (b.IsDead || b.Owner==_owner || b.IsPacking || b.IsUnderConstruction || BattleRules.For(b.Type)?.Wall==true) continue;
            float distanceSq=SiteDistanceSq(b,x,y);
            if (distanceSq<minDistance*minDistance) continue;
            if (actor!=null)
            {
                if (!actor.CanTargetStructure(b)) continue;
                if (specialist && UnderStrike(b.CenterX,b.CenterY)) continue;
                if (actor.IsInfiltrator && (!_world.CanOrderInfiltration(b) || _claimedSites.Contains(b))) continue;
                if (actor.Type==ProductCatalog.EngineerType && (!GameWorld.CanCapture(b) || CaptureTeamFull(b))) continue;
            }
            float score=weight*OperationRank(ranking,SiteCode(b))-MathF.Sqrt(distanceSq);
            bool adjacent=contact>0 && distanceSq<=contact*contact;
            if (adjacent==immediate ? score<=best : immediate) continue;
            immediate=adjacent;
            best=score;
            result=b;
        }
        return result;
    }

    private bool CaptureTeamFull(Structure site)
    {
        if (!_claimedSites.Contains(site)) return false;
        if (_world.EngineersRequired==1) return true;
        int assigned=0;
        foreach (var u in _world.Units)
        {
            if (u.Owner!=_owner || u.IsDead || u.IsLoaded || u.Target!=site) continue;
            if (u.IsInfiltrator || u.Type==ProductCatalog.EngineerType && ++assigned>=_world.EngineersRequired)
                return true;
        }
        return false;
    }

    private void AssignSpecialists()
    {
        bool capture=_policy.Has("UseCapture"), spy=_policy.Has("UseInfiltration");
        if (!capture && !spy) return;
        foreach (var u in _world.Units)
        {
            if (u.Owner!=_owner || !(capture && u.Type==ProductCatalog.EngineerType || spy && u.IsInfiltrator) ||
                !Available(u) || InOperation(u) || u.Target!=null) continue;
            var target=OperationSite(u.X,u.Y,u.IsInfiltrator?"SpyPriority":"CapturePriority",u);
            if (target==null)
            {
                if (u.State==UnitState.Idle && _policy.Has("SpecialistApproachMemory") &&
                    LastSite() is {} p && !UnderStrike(p.X,p.Y) &&
                    FindApproach(p.X,p.Y,_policy.Int("SearchTolerance",6,0,24),_world.IsPassable,out var approach))
                    _world.OrderMove(u,approach.X,approach.Y);
                continue;
            }
            _world.OrderAttack(new[]{u},target);
            if (u.Target!=target) continue;
            _claimedSites.Add(target);
            Note(u.IsInfiltrator?"Infiltrate":"Capture",SiteCode(target));
        }
    }

    private sealed class Raid(Unit carrier,List<Unit> party,(float X,float Y) drop,float deadline)
    {
        internal readonly Unit Carrier=carrier;
        internal readonly List<Unit> Party=party;
        internal readonly (float X,float Y) Drop=drop;
        internal float Deadline=deadline;
        internal bool Loaded,Departed;
    }

    private void AssembleRaid(bool landing)
    {
        if (_policy[landing?"LandingCarrier":"RaidCarrier"] is not {} type || _sites.Count==0 && LastSite()==null) return;
        float pickup=_policy.Value("RaidPickupRange",0,0), min=_policy.Value("RaidMinDistance",0,0);
        foreach (var h in _world.Units)
        {
            if (h.Type!=type || !Available(h) || h.IsUnloading || h.Cargo.Count!=0 || h.CargoCapacity<=0 ||
                h.IsLanding || h.Target!=null) continue;
            var party=new List<Unit>();
            int used=0;
            bool Add(string id)
            {
                Unit? candidate=null;
                float nearest=pickup*pickup;
                foreach (var u in _world.Units)
                {
                    if (u.Type!=id || u.IsVehicle || !Available(u) ||
                        u.Type==ProductCatalog.EngineerType && !_policy.Has("UseCapture") ||
                        u.IsInfiltrator && !_policy.Has("UseInfiltration") ||
                        u.Target!=null || party.Contains(u) || !h.CanCarry(u) ||
                        h.PassengerCargoCost(u)+used>h.CargoCapacity) continue;
                    float d=DistanceSquared(h.X,h.Y,u.X,u.Y);
                    if (d>nearest) continue;
                    nearest=d;
                    candidate=u;
                }
                if (candidate==null) return false;
                party.Add(candidate);
                used+=h.PassengerCargoCost(candidate);
                return true;
            }
            foreach (var id in OperationList(landing?"AmphibiousLeaders":"RaidLeaders"))
                if (Add(id)) break;
            if (party.Count==0) continue;
            var site=OperationSite(h.X,h.Y,"RaidPriority",party[0],min);
            (float X,float Y)? goal=site==null ? LastSite() : (site.CenterX,site.CenterY);
            if (goal is not {} p || DistanceSquared(h.X,h.Y,p.X,p.Y)<min*min) continue;
            bool Landing(int x,int y) => _world.IsPassable(x,y) && !_world.HasUnitAt(x,y) &&
                (!h.IsHelicopter || h.FlightTerrain?.CanLand(x+.5f,y+.5f)!=false);
            if (!FindApproach(p.X,p.Y,_policy.Int("RaidUnloadRadius",0,0,32),Landing,out var drop)) continue;
            foreach (var id in OperationList(landing?"LandingEscorts":"RaidEscorts")) Add(id);
            _raid=new Raid(h,party,drop,_elapsed+_policy.Value("RaidLoadSeconds",0,0));
            Note("Load",h.Type+" + "+party[0].Type);
            AdvanceRaid(_raid);
            return;
        }
    }

    private void AdvanceRaid(Raid raid)
    {
        Unit h=raid.Carrier;
        void ReleaseBoarders()
        {
            foreach (var u in raid.Party)
                if (u.BoardingTransport==h)
                {
                    h.ForgetBoarder(u);
                    u.BoardingTransport=null;
                }
        }
        void Finish()
        {
            ReleaseBoarders();
            _raid=null;
            _raidAgain=_elapsed+_policy.Value("RaidIntervalSeconds",0,0);
        }
        if (h.IsDead || h.Owner!=_owner || h.IsLoaded || _world.GetUnit(h.Id)!=h) { Finish(); return; }
        if (h.Suspended || h.IsLanding) return;
        if (!raid.Departed)
        {
            // 刚离厂的直升机可能在第一批乘员靠近前自动升空。只在全员上机后才允许出发。
            if (_elapsed<raid.Deadline && h.Cargo.Count<raid.Party.Count && h.IsHelicopter && h.IsAirborne)
            {
                h.ToggleHelicopterLanding();
                return;
            }
            if (_elapsed<raid.Deadline && !raid.Loaded)
            {
                h.Stop();
                _world.OrderLoad(raid.Party,h);
                raid.Loaded=true;
                return;
            }
            if (_elapsed<raid.Deadline && h.Cargo.Count<raid.Party.Count) return;
            ReleaseBoarders();
            if (!h.Cargo.Contains(raid.Party[0]))
            {
                _world.OrderUnloadAll(h);
                Finish();
                return;
            }
            raid.Party.RemoveAll(u=>!h.Cargo.Contains(u));
            raid.Departed=true;
            raid.Deadline=_elapsed+_policy.Value("RaidTravelSeconds",0,0);
            Note("Raid",h.Type);
            Coordinate(h.Type);
        }
        if (h.Cargo.Count==0)
        {
            // 乘员先按各自能力重新检查现场。工程师和间谍随后统一派遣，避免几人争同一栋楼。
            foreach (var u in raid.Party)
            {
                if (u.IsDead || u.Owner!=_owner || u.IsLoaded || u.IsInfiltrator || u.Type==ProductCatalog.EngineerType) continue;
                var target=OperationSite(u.X,u.Y,"RaidPriority",u);
                if (target!=null) _world.OrderAttack(new[]{u},target);
            }
            Note("Unload",h.Type);
            Finish();
            return;
        }
        if (h.IsUnloading) return;
        float arrival=_policy.Value("RaidArrivalRange",0,0);
        if (_elapsed<raid.Deadline && DistanceSquared(h.X,h.Y,raid.Drop.X,raid.Drop.Y)>arrival*arrival)
        {
            _world.OrderMove(h,raid.Drop.X,raid.Drop.Y);
            return;
        }
        if (h.IsHelicopter && h.IsAirborne)
        {
            if (!h.ToggleHelicopterLanding() && _elapsed>=raid.Deadline)
                _world.OrderMove(h,raid.Drop.X,raid.Drop.Y);
            return;
        }
        _world.OrderUnloadAll(h);
    }
}
#endif
