#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // The snapshot changes on studio reload. Avoid parsing INI numbers in every simulation tick.
    private sealed class MiningSettings(BattleRules? source, RuleRow row, RuleRow movement)
    {
        public readonly BattleRules? Source = source;
        public readonly int Radius = row.Int("SearchRadius",24,1,512);
        public readonly int ExtendedRadius = row.Int("ExtendedSearchRadius",48,0,512);
        public readonly bool PreferAssigned = row.Has("PreferAssignedCell",true);
        public readonly int AssignedRadius = row.Int("AssignedRadius",6,0,64);
        public readonly float Range = row.Value("MineRange",1.2f,.1f,8);
        public readonly float Mine = row.Value("MineSeconds",.25f,.01f,60);
        public readonly float Unload = row.Value("UnloadSeconds",.12f,.01f,60);
        public readonly float Resume = row.Value("ResumeSeconds",5,0,600);
        public readonly float Retry = row.Value("RetrySeconds",1,.05f,60);
        public readonly float Blocked = row.Value("BlockedSeconds",5,.25f,600);
        public readonly float TravelLimit = row.Value("TravelTimeFactor",3,1,100);
        public readonly bool Reserve = row.Has("ReserveCells",true);
        public readonly bool StopHolds = row.Has("StopHolds",true);
        public readonly bool Partial = row.Has("ReturnPartial",true);
        public readonly float RouteWeight = row.Value("RouteWeight",1,0,100);
        public readonly float ValueWeight = row.Value("ValueWeight",1,0,100);
        public readonly bool Efficiency = row.Has("EfficiencyScoring",true);
        public readonly bool AvoidThreats = row.Has("AvoidThreats",true);
        public readonly bool ManualRiskOverride = row.Has("ManualRiskOverride",true);
        public readonly HashSet<string> EnemyBaseTypes = new(
            (row["EnemyBaseTypes"] ?? "GACNST,NACNST,GAREFN,NAREFN,GAPILE,GABRCK,NAHAND,GAWEAP,NAWEAP")
                .Split(',',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            StringComparer.OrdinalIgnoreCase);
        public readonly bool CheckRoutes = row.Has("CheckRouteSafety",true);
        public readonly float ThreatBuffer = row.Value("ThreatBuffer",1,0,32);
        public readonly float BaseBuffer = row.Value("EnemyBaseBuffer",4,0,32);
        public readonly float SafetyInterval = row.Value("SafetyCheckSeconds",.5f,.05f,30);
        public readonly int ProbeLimit = row.Int("PathProbes",8,1,64);
        public readonly float QueuePenalty = row.Value("QueuePenalty",6,0,512);
        public readonly bool ReserveDockCells = row.Has("ReserveDockCells",true);
        public readonly bool RetryDockCells = row.Has("RetryDockCells",true);
        public readonly bool DivertFull = row.Has("DivertFullRefineries",true);
        public readonly int ExitRadius = row.Int("ExitSearchRadius",2,0,8);
        public readonly float DockRange = movement.Value("RefineryUnloadRange",1.5f,.5f,8);
        public readonly float DockRetry = movement.Value("RefineryRetrySeconds",1,.05f,60);
        private readonly Dictionary<string,int> _docks = new(StringComparer.OrdinalIgnoreCase);
        public int Docks(Structure site)
        {
            if (!_docks.TryGetValue(site.Type,out int count))
                _docks[site.Type] = count = Source?.Site(site.Type)?.Data.Int("NumberOfDocks",1,0,64) ?? 1;
            return count;
        }
    }

    private static readonly RuleRow MineDefaults = new(new Dictionary<string,string>());
    private MiningSettings? _miningSettings;
    private MiningSettings Mining
    {
        get
        {
            var rules = BattleRules.Active;
            if (_miningSettings == null || _miningSettings.Source != rules)
                _miningSettings = new(rules, rules?.Row("NexHarvest") ?? MineDefaults, rules?.Row("NexAbilities") ?? MineDefaults);
            return _miningSettings!;
        }
    }

    // Store claims on the job itself. A dead, captured, loaded or interrupted truck cannot
    // leave a stale entry in a separate, global reservation table.
    private sealed class MinerDispatch
    {
        // A player hold survives route cancellation, transport, and temporary movement.
        public bool Paused;
        public bool NewOrder, Claimed, Driving, Exiting, SearchingOuter;
        public bool ManualMine, WaitingForSafety;
        public float SafetyAt, MiningStarted;
        public readonly List<MineDanger> Danger = new();
        public readonly List<Structure> ReturnSites = new();
        public float RetryAt, Deadline, LastProgress, LastX, LastY;
        public long Ticket;
        public int Slot = -1;
        public int ManualRefinery = -1, DockCell = -1;
        public bool ExitPending;
        public readonly Dictionary<int,float> BlockedDocks = new();
        public int AssignedKey = -1;
        public readonly Dictionary<int,float> BlockedMines = new(), BlockedSites = new();
        public readonly List<(float Bound,int Key)> Choices = new();
        public int Cursor;

        public void Release()
        {
            Claimed = Driving = Exiting = NewOrder = SearchingOuter = false;
            ManualMine = WaitingForSafety = false;
            SafetyAt = 0;
            Danger.Clear();
            ReturnSites.Clear();
            DockCell = -1;
            ExitPending = false;
            BlockedDocks.Clear();
            Slot = -1;
            Ticket = 0;
            RetryAt = 0;
            Choices.Clear();
            Cursor = 0;
        }
    }

    private long _nextDockTicket;

    // A designated district survives transient route, dock and retry state.
    public (int X,int Y)? AssignedMineOf(Unit truck)
    {
        if (Mining.AssignedRadius<=0 || !_jobs.TryGetValue(truck.Id,out var job) ||
            job.Dispatch.AssignedKey < 0) return null;
        int key=job.Dispatch.AssignedKey;
        return (key%Width,key/Width);
    }

    public Structure? DeliveryTargetOf(Unit truck)
    {
        if (!_jobs.TryGetValue(truck.Id,out var job) || job.Interrupted ||
            job.Phase is not (HarvestPhase.Hauling or HarvestPhase.Unloading) || job.RefineryId<0) return null;
        var site=FindStructure(job.RefineryId);
        return RefineryOnline(site,truck.Owner) && Mining.Docks(site!)>0 ? site : null;
    }

    public bool ReturnsByRoad(Unit truck) => truck.Ability is {RoadHaul:true};

    public bool MiningPaused(Unit truck) =>
        _jobs.TryGetValue(truck.Id,out var job) && job.Dispatch.Paused;

    private bool MinerReadyToResume(Unit truck) =>
        truck.State == UnitState.Idle && truck.BoardingTransport == null && !_plans.ContainsKey(truck);

    // Report the live simulation timer only when it is the last remaining blocker.
    public float? MiningResumeSeconds(Unit truck)
    {
        if (!_jobs.TryGetValue(truck.Id,out var job) || !job.Interrupted || job.Dispatch.Paused ||
            truck.IsDead || truck.IsLoaded || truck.Suspended || truck.InMotion ||
            !MinerReadyToResume(truck))
            return null;
        return Math.Max(0,job.ResumeTimer);
    }

    private static void ClearBoarding(Unit truck)
    {
        truck.BoardingTransport?.ForgetBoarder(truck);
        truck.BoardingTransport = null;
    }

    private void ResetMiner(HarvestJob job, bool manualCell)
    {
        var d = job.Dispatch;
        d.Release();
        d.Paused = false;
        d.NewOrder = manualCell || job.Phase == HarvestPhase.Hauling;
        d.ManualRefinery = job.Phase == HarvestPhase.Hauling ? job.RefineryId : -1;
        if (FindUnit(job.UnitId) is {} truck)
        {
            ClearBoarding(truck);
            _plans.Remove(truck);
            // The Harvest button has no cell but still supersedes a move or an attack.
            if (truck.State != UnitState.Idle) d.NewOrder = true;
            truck.PlayerStopped = false;
        }
        d.BlockedMines.Clear();
        d.BlockedSites.Clear();
    }

    private void InterruptMiner(HarvestJob job)
    {
        job.Dispatch.Release();
        // CellX/Y belong to the discarded trip. Don't turn them into an explicit
        // long-distance order on resume. The assigned field and cargo stay intact.
        job.CellX = job.CellY = -1;
        job.ResumeTimer = Mining.Resume;
    }

    private void UpdateMiner(Unit truck, HarvestJob job, float dt)
    {
        var d = job.Dispatch;
        if (truck.IsLoaded || truck.Suspended || truck.InMotion)
        {
            d.Release();
            job.CellX = job.CellY = -1;
            job.Timer = 0;
            job.Phase = job.Phase is HarvestPhase.Unloading or HarvestPhase.Hauling
                ? HarvestPhase.Hauling : HarvestPhase.Approach;
            return;
        }
        var p = Mining;
        if (job.Interrupted)
        {
            if (d.Paused) return;
            job.ResumeTimer -= dt;
            if (job.ResumeTimer > 0 || !MinerReadyToResume(truck)) return;
            job.Interrupted = false;
            job.Timer = 0;
            job.Phase = job.Phase is HarvestPhase.Unloading or HarvestPhase.Hauling
                ? HarvestPhase.Hauling : HarvestPhase.Approach;
        }
        if (d.NewOrder)
        {
            truck.Stop();
            d.NewOrder = false;
        }
        if (d.Exiting)
        {
            if (truck.State == UnitState.Moving && MatchSeconds < d.Deadline) return;
            if (truck.State == UnitState.Moving) truck.Stop();
            d.Exiting = false;
        }
        if (job.Phase is HarvestPhase.Approach or HarvestPhase.Mining)
        {
            // The player may redirect a full truck or change its capacity in the studio.
            if (job.Cargo >= HarvesterCapacity(truck)) BeginHaul(truck,job);
            else
            {
                WorkMine(truck,job,p,dt);
                return;
            }
        }
        DeliverMinerals(truck,job,p,dt);
    }

    private static void BeginHaul(Unit truck,HarvestJob job)
    {
        truck.Stop();
        job.Dispatch.Release();
        job.CellX = job.CellY = -1;
        job.Phase = HarvestPhase.Hauling;
        job.Timer = 0;
    }

    private static float MineDistance(Unit truck,int x,int y)
    {
        float dx = x+.5f-truck.X, dy = y+.5f-truck.Y;
        return MathF.Sqrt(dx*dx + dy*dy);
    }

    private bool MayExtractHere(Unit truck,int x,int y,MiningSettings p) =>
        MineDistance(truck,x,y) <= p.Range && PathfinderFor(truck).CanSlide(truck,x+.5f,y+.5f,terrainOnly:true);

    private bool StillDriving(Unit truck,MinerDispatch d,MiningSettings p)
    {
        if (!d.Driving || truck.State != UnitState.Moving || MatchSeconds >= d.Deadline) return false;
        if ((int)truck.X != (int)d.LastX || (int)truck.Y != (int)d.LastY)
        {
            d.LastX = truck.X;
            d.LastY = truck.Y;
            d.LastProgress = MatchSeconds;
        }
        return MatchSeconds < d.LastProgress + p.Blocked;
    }

    // The extraction timer resets on every portion. Keep a continuous clock for the current stop.
    public float? MiningAge(Unit truck) => IsMining(truck)
        ? MatchSeconds - _jobs[truck.Id].Dispatch.MiningStarted : null;

    private void WorkMine(Unit truck, HarvestJob job, MiningSettings p, float dt)
    {
        var d = job.Dispatch;
        if (MatchSeconds < d.RetryAt) return;
        if (d.Claimed)
        {
            int x = job.CellX, y = job.CellY;
            bool existing = OreAt(x,y)>0 && AllowsMover(x,y,truck);
            if (existing && !d.ManualMine && p.AvoidThreats && MatchSeconds >= d.SafetyAt)
            {
                SurveyMineSafety(truck,d,p);
                // Let the next search consider this tile again as soon as danger clears.
                // It is still physically accessible, so do not blacklist it as a failed path.
                if (UnsafeMinerOrder(truck,d,p,x,y)) existing = false;
            }
            if (existing && MayExtractHere(truck,x,y,p))
            {
                if (d.Driving) truck.Stop();
                d.Driving = false;
                if (job.Phase != HarvestPhase.Mining) d.MiningStarted = MatchSeconds;
                job.Phase = HarvestPhase.Mining;
                job.Timer += dt;
                if (job.Timer < p.Mine) return;
                job.Timer = 0;
                bool gems = IsGemCell(x,y);
                if (ExtractOre(x,y,1)>0)
                {
                    job.OreMix.Load(gems);
                    job.Cargo++;
                }
                if (job.Cargo >= HarvesterCapacity(truck)) BeginHaul(truck,job);
                return;
            }
            if (existing && StillDriving(truck,d,p)) return;
            if (existing) d.BlockedMines[CellKey(x,y)] = MatchSeconds + p.Blocked;
            if (d.Driving) truck.Stop();
            d.Release();
            job.CellX = job.CellY = -1;
            job.Phase = HarvestPhase.Approach;
            job.Timer = 0;
        }
        if (truck.State == UnitState.Moving) return;
        if (ChooseMine(truck,job,p)) return;
        if (job.Cargo>0 && p.Partial) BeginHaul(truck,job);
        else d.RetryAt = MatchSeconds + p.Retry;
    }

    private readonly HashSet<int> _claimedMines = new();

    // Estimate by direct distance first, then rank the best candidates by actual A* length.
    // Keep the untested tail when the whole batch is unreachable, so a wall of rich ore
    // cannot permanently hide a reachable poor cell behind the path-probe budget.
    private bool ChooseMine(Unit truck, HarvestJob job, MiningSettings p)
    {
        var d = job.Dispatch;
        _claimedMines.Clear();
        if (p.Reserve)
            foreach (var other in _jobs.Values)
                if (other != job && other.Dispatch.Claimed && ActiveMiner(other,truck.Owner))
                    _claimedMines.Add(CellKey(other.CellX,other.CellY));

        bool Available(int key) => !_claimedMines.Contains(key) &&
            d.BlockedMines.GetValueOrDefault(key) <= MatchSeconds && _ore.GetValueOrDefault(key)>0 &&
            AllowsMover(key%Width,key/Width,truck);

        int ore = p.ValueWeight > 0 ? OreValuePerUnit(truck.Owner) : 0;
        int gems = p.ValueWeight > 0 ? GemValuePerUnit(truck.Owner) : 0;
        bool efficiency = p.Efficiency && p.ValueWeight > 0;
        int remaining = HarvesterCapacity(truck)-job.Cargo;
        float speed = Math.Max(.01f,truck.Speed);
        d.ReturnSites.Clear();
        if (efficiency && ReturnsByRoad(truck))
            foreach (var refinery in _structures)
                if (RefineryOnline(refinery,truck.Owner) && p.Docks(refinery)>0 &&
                    d.BlockedSites.GetValueOrDefault(refinery.Id)<=MatchSeconds)
                    d.ReturnSites.Add(refinery);
        float Score(int key,float distance)
        {
            int price = _gemOreCells.Contains(key) ? gems : ore;
            if (!efficiency) return (1+p.RouteWeight*distance)/(1+p.ValueWeight*price);
            // Rank by estimated seconds per credit. Only value the next loadable bales.
            // Road trucks must reach a working dock. Teleporters need no return drive.
            int count = Math.Min(remaining,_ore[key]);
            float back = d.ReturnSites.Count == 0 ? 0 : float.PositiveInfinity;
            foreach (var refinery in d.ReturnSites)
                back = Math.Min(back,DistanceToStructure(key%Width+.5f,key/Width+.5f,refinery));
            float drive = (distance+Math.Max(0,back-p.DockRange))/speed;
            float work = count*p.Mine+(job.Cargo+count)*p.Unload;
            return (work+p.RouteWeight*drive)/(1+p.ValueWeight*price*count);
        }
        if (p.AvoidThreats) SurveyMineSafety(truck,d,p);
        else d.Danger.Clear();
        bool assigned = d.AssignedKey>=0 && p.AssignedRadius>0;
        void Collect(int inner,int radius,int selected = -1)
        {
            d.Choices.Clear();
            d.Cursor = 0;
            if (selected >= 0 && Available(selected)) d.Choices.Add((float.NegativeInfinity,selected));
            int cx = assigned ? d.AssignedKey%Width : (int)truck.X;
            int cy = assigned ? d.AssignedKey/Width : (int)truck.Y;
            if (assigned) radius = p.AssignedRadius;
            int x0 = Math.Max(0,cx-radius), x1 = Math.Min(Width-1,cx+radius);
            int y0 = Math.Max(0,cy-radius), y1 = Math.Min(Height-1,cy+radius);
            void Offer(int key)
            {
                if (key == selected || !_ore.ContainsKey(key)) return;
                int dx = key%Width-cx, dy = key/Width-cy;
                float distance = MineDistance(truck,key%Width,key/Width);
                if (assigned ? dx*dx+dy*dy>radius*radius : distance<=inner || distance>radius) return;
                if (!Available(key)) return;
                // Resuming a designated field prefers its center but never bypasses safety checks.
                float rank = assigned && p.PreferAssigned && key==d.AssignedKey ? -1 : Score(key,distance);
                d.Choices.Add((rank,key));
            }
            if (_ore.Count < (x1-x0+1)*(y1-y0+1))
                foreach (var key in _ore.Keys) Offer(key);
            else
                for (int y=y0; y<=y1; y++)
                    for (int x=x0; x<=x1; x++) Offer(CellKey(x,y));
            d.Choices.Sort();
        }

        if (d.Choices.Count == 0)
        {
            d.WaitingForSafety = false;
            // Explicit player orders can exceed both radii and precede all automatic candidates.
            int selected = IsInside(job.CellX,job.CellY) ? CellKey(job.CellX,job.CellY) : -1;
            job.CellX = job.CellY = -1;
            Collect(-1,p.Radius,selected);
        }
        int best = -1, probes = 0;
        bool manual = false;
        float merit = float.PositiveInfinity, length = 0;
        List<(int X,int Y)>? path = null;
        void Probe()
        {
            while (d.Cursor < d.Choices.Count && probes < p.ProbeLimit)
            {
                var (bound,key) = d.Choices[d.Cursor++];
                if (bound >= merit) break;
                if (!Available(key)) continue;
                int x = key%Width, y = key/Width;
                bool ordered = p.ManualRiskOverride && float.IsNegativeInfinity(bound);
                if (!ordered && UnsafeMine(d,x+.5f,y+.5f))
                {
                    d.WaitingForSafety = true;
                    continue;
                }
                float distance = MineDistance(truck,x,y);
                List<(int X,int Y)>? route = null;
                if (!MayExtractHere(truck,x,y,p))
                {
                    probes++;
                    route = MinerRoute(truck,x,y,out distance);
                    if (route == null)
                    {
                        d.BlockedMines[key] = MatchSeconds + p.Blocked;
                        continue;
                    }
                }
                if (!ordered && p.CheckRoutes && d.Danger.Count>0 &&
                    (route == null ? UnsafeMine(d,truck.X,truck.Y) : UnsafeMineRoute(truck,d,route)))
                {
                    d.WaitingForSafety = true;
                    continue;
                }
                float score = Score(key,distance);
                if (score < merit) (best,merit,length,path,manual) = (key,score,distance,route,ordered);
                if (float.IsNegativeInfinity(bound) || (assigned && p.PreferAssigned && key==d.AssignedKey)) break;
            }
        }

        Probe();
        // Only empty trucks exhaust the local search before considering distant deposits.
        // Both rings share the path budget, including when the last local probe failed.
        if (best < 0 && d.Cursor == d.Choices.Count && !assigned && !d.SearchingOuter &&
            job.Cargo == 0 && p.ExtendedRadius > p.Radius)
        {
            d.SearchingOuter = true;
            Collect(p.Radius,p.ExtendedRadius);
            Probe();
        }
        if (best<0 && d.Cursor < d.Choices.Count)
        {
            d.RetryAt = MatchSeconds + p.Retry;
            return true;
        }
        bool waiting = d.WaitingForSafety;
        d.Release();
        if (best<0)
        {
            d.WaitingForSafety = waiting;
            return false;
        }
        job.CellX = best%Width;
        job.CellY = best/Width;
        d.Claimed = true;
        d.ManualMine = manual;
        d.SafetyAt = MatchSeconds+p.SafetyInterval;
        if (path != null) FollowMinerRoute(truck,d,p,path,length);
        return true;
    }

    private List<(int X,int Y)>? MinerRoute(Unit truck,int x,int y,out float length)
    {
        length = 0;
        var path = PathfinderFor(truck).FindPath((int)truck.X,(int)truck.Y,x,y,
            truck.CanCrushDecorations,truck.IsHovering,truck.IsNaval,truck.PathClearance);
        // Normal move orders can fall back to a nearby passable tile. Never score that
        // fallback as a route to a different ore cell or a valid unloading location.
        if (path == null || (path.Count > 0 ? path[^1] : ((int)truck.X,(int)truck.Y)) != (x,y)) return null;
        if (path.Count == 0) path.Add((x,y));
        float px = truck.X, py = truck.Y;
        foreach (var (cx,cy) in path)
        {
            float dx = cx+.5f-px, dy = cy+.5f-py;
            length += MathF.Sqrt(dx*dx + dy*dy);
            (px,py) = (cx+.5f,cy+.5f);
        }
        return path;
    }

    private void FollowMinerRoute(Unit truck,MinerDispatch d,MiningSettings p,List<(int X,int Y)> path,float length)
    {
        // Reuse the selected route instead of searching again in OrderMove.
        _plans.Remove(truck);
        truck.SetMovePriority(++_moveOrderSequence);
        truck.MoveAlong(ToWaypoints(PathfinderFor(truck).SmoothPath(truck.X,truck.Y,path,
            canCrushDecorations:truck.CanCrushDecorations,canCrossWater:truck.IsHovering,
            waterOnly:truck.IsNaval,clearance:truck.PathClearance),1));
        d.Driving = true;
        d.LastX = truck.X;
        d.LastY = truck.Y;
        d.LastProgress = MatchSeconds;
        d.Deadline = MatchSeconds + p.Blocked + (truck.Speed>0 ? p.TravelLimit*length/truck.Speed : 0);
    }

    public bool RefineryFull(Structure site)
    {
        int capacity = MineralCapacity(site);
        return capacity > 0 && StoredMinerals(site) >= capacity;
    }

    public bool LeavingRefinery(Unit truck) =>
        _jobs.TryGetValue(truck.Id,out var job) && (job.Dispatch.Exiting || job.Dispatch.ExitPending);

    public bool WaitingForRefineryExit(Unit truck) =>
        _jobs.TryGetValue(truck.Id,out var job) && job.Dispatch.ExitPending && !job.Dispatch.Driving;

    private void DeliverMinerals(Unit truck, HarvestJob job, MiningSettings p, float dt)
    {
        var d = job.Dispatch;
        bool road = ReturnsByRoad(truck);
        var site = job.RefineryId >= 0 ? FindStructure(job.RefineryId) : null;
        // An empty truck can leave a disconnected site. A demolished site needs no exit.
        if (d.ExitPending)
        {
            LeaveMinerDock(truck,job,site,p);
            return;
        }
        if (job.RefineryId >= 0 && (!RefineryOnline(site,truck.Owner) || p.Docks(site!) == 0))
        {
            BeginHaul(truck,job);
            d.ManualRefinery = -1;
            job.RefineryId = -1;
            site = null;
        }
        if (job.Phase == HarvestPhase.Unloading && site != null)
        {
            // Recheck both ownership and physical presence before removing anything from
            // the FIFO. Forced movement, a captured building or a changed dock count can
            // interrupt an unload between two bales.
            if (DistanceToStructure(truck.X,truck.Y,site) > p.DockRange ||
                d.Slot < 0 || d.Slot >= p.Docks(site) || LostMinerSlot(job,truck.Owner))
            {
                BeginHaul(truck,job);
                return;
            }
            if (job.Cargo>0)
            {
                if (MatchSeconds < d.RetryAt) return;
                job.Timer += dt;
                if (job.Timer < p.Unload) return;
                if (!TryUnloadBale(truck,job,site))
                {
                    if (DivertFromFullRefinery(truck,job,site,p)) return;
                    d.RetryAt = MatchSeconds + p.DockRetry;
                    return;
                }
                job.Timer = 0;
                if (job.Cargo>0) return;
            }
            LeaveMinerDock(truck,job,road ? null : site,p);
            return;
        }

        if (MatchSeconds < d.RetryAt) return;
        if (site == null)
        {
            site = ChooseMinerRefinery(truck,job,p);
            if (site == null)
            {
                d.RetryAt = MatchSeconds + p.DockRetry;
                return;
            }
            job.RefineryId = site.Id;
        }
        if (road && DistanceToStructure(truck.X,truck.Y,site)>p.DockRange)
        {
            d.Ticket = 0;
            if (StillDriving(truck,d,p)) return;
            if (d.Driving && p.RetryDockCells) AvoidStalledEdge(truck,d,p);
            if (!d.Driving && DriveDockEdge(truck,d,p,site,false)) return;
            // Avoid binding to a walled-off or indefinitely blocked site. Keep all cargo.
            d.BlockedSites[site.Id] = MatchSeconds + p.Blocked;
            d.ManualRefinery = -1;
            job.RefineryId = -1;
            BeginHaul(truck,job);
            return;
        }
        if (DivertFromFullRefinery(truck,job,site,p)) return;
        if (d.Ticket == 0)
        {
            truck.Stop();
            d.Driving = false;
            d.DockCell = -1;
            d.Ticket = ++_nextDockTicket;
        }
        d.Slot = FreeMinerSlot(job,truck,site,p.Docks(site));
        if (d.Slot < 0)
        {
            d.RetryAt = MatchSeconds + p.DockRetry;
            return;
        }
        if (!road) WarpToRefinery(truck,site,d.Slot);
        job.Timer = 0;
        job.Phase = HarvestPhase.Unloading;
    }

    private void LeaveMinerDock(Unit truck, HarvestJob job, Structure? site, MiningSettings p)
    {
        var d = job.Dispatch;
        // Keep the berth until the truck physically clears the footprint. On a sealed
        // platform retry without losing the ticket or warping another truck on top.
        if (p.ExitRadius > 0 && site != null && site.Contains((int)truck.X,(int)truck.Y))
        {
            d.ExitPending = true;
            if (MatchSeconds < d.RetryAt || StillDriving(truck,d,p)) return;
            if (d.Driving) AvoidStalledEdge(truck,d,p);
            if (!DriveDockEdge(truck,d,p,site,true)) d.RetryAt = MatchSeconds + p.DockRetry;
            return;
        }
        job.RefineryId = job.CellX = job.CellY = -1;
        job.Phase = HarvestPhase.Approach;
        job.Timer = 0;
        d.Release();
        d.ManualRefinery = -1;
        if (site == null) return;
        if (p.ExitRadius == 0) ExitRefinery(truck,site);
        d.Exiting = truck.State == UnitState.Moving;
        d.Deadline = MatchSeconds + p.Blocked;
    }

    private void AvoidStalledEdge(Unit truck, MinerDispatch d, MiningSettings p)
    {
        if (d.DockCell >= 0) d.BlockedDocks[d.DockCell] = MatchSeconds + p.Blocked;
        d.DockCell = -1;
        d.Driving = false;
        truck.Stop();
    }

    private bool DivertFromFullRefinery(Unit truck,HarvestJob job,Structure site,MiningSettings p)
    {
        if (!p.DivertFull || job.Cargo <= 0 || job.Dispatch.ManualRefinery == site.Id || !RefineryFull(site))
            return false;
        var alternate = ChooseMinerRefinery(truck,job,p);
        if (alternate == null || RefineryFull(alternate)) return false;
        BeginHaul(truck,job);
        job.RefineryId = alternate.Id;
        return true;
    }

    private Structure? ChooseMinerRefinery(Unit truck,HarvestJob job,MiningSettings p)
    {
        float best = float.PositiveInfinity;
        bool bestFull = true;
        Structure? result = null;
        foreach (var site in _structures)
        {
            if (!RefineryOnline(site,truck.Owner) || job.Dispatch.BlockedSites.GetValueOrDefault(site.Id)>MatchSeconds) continue;
            int docks = p.Docks(site);
            if (docks == 0) continue;
            bool full = p.DivertFull && job.Cargo > 0 && RefineryFull(site);
            if (full && !bestFull) continue;
            float score = DistanceToStructure(truck.X,truck.Y,site);
            if (full == bestFull && score >= best) continue;
            if (p.QueuePenalty > 0)
            {
                int busy = 0;
                foreach (var other in _jobs.Values)
                    if (other != job && other.RefineryId == site.Id && ActiveMiner(other,truck.Owner)) busy++;
                score += p.QueuePenalty * (busy/docks);
            }
            if (full != bestFull || score < best) (bestFull,best,result) = (full,score,site);
        }
        return result;
    }

    private readonly HashSet<int> _claimedDockCells = new();

    private bool DriveDockEdge(Unit truck,MinerDispatch d,MiningSettings p,Structure site,bool leaving)
    {
        var edges = d.Choices;
        edges.Clear();
        // This reserves a destination cell only. FIFO service is still granted at arrival.
        _claimedDockCells.Clear();
        if (p.ReserveDockCells)
            foreach (var other in _jobs.Values)
                if (other.Dispatch != d && other.Dispatch.DockCell >= 0 && ActiveMiner(other,truck.Owner))
                    _claimedDockCells.Add(other.Dispatch.DockCell);
        int radius = leaving ? p.ExitRadius : 1;
        for (int y=site.Y-radius; y<site.Y+site.Height+radius; y++)
        for (int x=site.X-radius; x<site.X+site.Width+radius; x++)
        {
            if (!IsInside(x,y) || site.Contains(x,y) || !AllowsMover(x,y,truck) || HasUnitAt(x,y) ||
                (!leaving && DistanceToStructure(x+.5f,y+.5f,site)>p.DockRange)) continue;
            int key = CellKey(x,y);
            if (_claimedDockCells.Contains(key) || d.BlockedDocks.GetValueOrDefault(key)>MatchSeconds) continue;
            edges.Add((MineDistance(truck,x,y),key));
        }
        edges.Sort();
        foreach (var (_,key) in edges)
        {
            var route = MinerRoute(truck,key%Width,key/Width,out float length);
            if (route == null) continue;
            d.DockCell = key;
            FollowMinerRoute(truck,d,p,route,length);
            return true;
        }
        return false;
    }

    private bool ActiveMiner(HarvestJob job,int owner) =>
        !job.Interrupted && FindUnit(job.UnitId) is {IsDead:false,IsLoaded:false,Suspended:false,InMotion:false} truck &&
        truck.Owner == owner;

    public int DockQueuePosition(Unit truck)
    {
        if (!_jobs.TryGetValue(truck.Id,out var job) || job.Phase != HarvestPhase.Hauling ||
            job.Dispatch.Ticket == 0 || !ActiveMiner(job,truck.Owner)) return 0;
        int rank=1;
        foreach (var other in _jobs.Values)
            if (other.RefineryId==job.RefineryId && other.Phase==HarvestPhase.Hauling &&
                other.Dispatch.Ticket>0 && other.Dispatch.Ticket<job.Dispatch.Ticket &&
                ActiveMiner(other,truck.Owner)) rank++;
        return rank;
    }

    // A temporary suspension can leave a returning truck with a slot that was reassigned.
    private bool LostMinerSlot(HarvestJob job,int owner)
    {
        foreach (var other in _jobs.Values)
            if (other.RefineryId == job.RefineryId && other.Phase == HarvestPhase.Unloading &&
                other.Dispatch.Slot == job.Dispatch.Slot && other.Dispatch.Ticket > job.Dispatch.Ticket &&
                ActiveMiner(other,owner)) return true;
        return false;
    }

    // Tickets are assigned at arrival, not on departure. A distant or trapped road truck
    // never reserves the platform. Earlier arrivals are counted even between retry ticks.
    private int FreeMinerSlot(HarvestJob job,Unit truck,Structure site,int slots)
    {
        int owner = truck.Owner;
        ulong used = 0;
        int earlier = 0;
        foreach (var other in _jobs.Values)
        {
            if (other == job || other.RefineryId != job.RefineryId || !ActiveMiner(other,owner)) continue;
            var wait = other.Dispatch;
            if (other.Phase == HarvestPhase.Unloading && wait.Slot >= 0) used |= 1UL << wait.Slot;
            else if (wait.Ticket > 0 && wait.Ticket < job.Dispatch.Ticket) earlier++;
        }
        // A player can stop on the platform, releasing the logical ticket while
        // still occupying the landing cell. Let that truck finish before the queue.
        bool checkLanding = Mining.ReserveDockCells && !ReturnsByRoad(truck);
        for (int slot=0; slot<slots; slot++)
        {
            if ((used & (1UL<<slot)) != 0) continue;
            if (checkLanding)
            {
                var (x,y)=RefineryLanding(site,slot);
                if ((int)truck.X==(int)x && (int)truck.Y==(int)y) return slot;
                if (HasUnitAt((int)x,(int)y)) continue;
            }
            if (earlier-- == 0) return slot;
        }
        return -1;
    }
}
#endif
