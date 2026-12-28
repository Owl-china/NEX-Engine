#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Nex.Core;

public sealed partial class SkirmishAi
{
    // Per commander. No live structure or price is cached across decisions.
    private readonly Dictionary<string,string[]> _baseLists = new();
    private readonly Dictionary<string,(int Failures,float Retry)> _blockedSites = new();
    private readonly Dictionary<int,float> _baseHealth = new();
    private float _restrictBaseUntil, _nextSale, _nextInvestment, _nextDefense;
    private string? _savingFor;
    private float _savingSince;
    private int _defenseRoll;

    private string[] BaseList(string key)
    {
        if (_baseLists.TryGetValue(key,out var list)) return list;
        return _baseLists[key] = _policy.List(key)
            .Select(id => BattleRules.Active?.FindCode(id)?.Type ?? id.ToLowerInvariant())
            .Where(type => BuildingCatalog.Contains(type) && !BuildingCatalog.IsConstructionYard(type))
            .Distinct().ToArray();
    }

    // Called after MCV deployment/replacement. Return only unspent cash commitments.
    private int PlanBase()
    {
        if (!_policy.Has("BasePlanning")) return 0;
        float now = _world.MatchSeconds;
        var own = _world.Structures.Where(s => s.Owner == _owner && !s.IsDead && !s.IsPacking).ToArray();
        var yard = _headquarters is { IsPacking:false } ? _headquarters : null;
        var core = BaseList("BaseCore");
        var defenses = BaseList("BaseDefenses");
        int Count(string type) => own.Count(s => s.Type == type);
        int credits = _world.CreditsFor(_owner);
        int floor = _policy.Int("ArmyCreditFloor",0,0);
        int reserve = 0, army = 0;
        int mines = own.Count(s => !s.IsUnderConstruction && BuildingCatalog.IsRefinery(s.Type));
        int plannedMines = own.Count(s => BuildingCatalog.IsRefinery(s.Type));
        int miners = QueuedOrAlive(ProductCatalog.HarvesterType);
        int power = _world.PowerFor(_owner);
        int demand = _world.PowerUsageFor(_owner);
        bool addingPower = false;
        bool hit = false;
        int completed = 0;
        foreach (var s in own)
        {
            if (s.IsUnderConstruction)
            {
                int change = BuildingCatalog.Get(s.Type).Power;
                power += change;
                addingPower |= change > 0;
                continue;
            }
            completed++;
            if(!s.HasRally && BuildingCatalog.FactoryKind(s.Type)==BuildingCatalog.WarFactory &&
                _policy.Has("KeepFactoryExits"))
            {
                int distance=_policy.Int("FactoryExitLength",4,1,12);
                if(_world.IsPassable(s.DoorX,s.DoorY+distance))
                    _world.SetRallyPoint(s,s.DoorX+.5f,s.DoorY+distance+.5f);
            }
            if (_baseHealth.TryGetValue(s.Id,out float old) && old > s.Hp) hit = true;
            _baseHealth[s.Id] = s.Hp;
        }
        if (_baseHealth.Count > completed)
            foreach (int id in _baseHealth.Keys.ToArray())
                if (_world.GetStructure(id) is not { IsDead:false, IsPacking:false } old || old.Owner != _owner)
                {
                    if (!_world.WasDismantled(id) && _world.GetStructure(id)?.IsPacking != true) hit = true;
                    _baseHealth.Remove(id);
                }
        if (hit) _restrictBaseUntil = now + _policy.Frames("AIRestrictReplaceTime");
        bool pressured = now < _restrictBaseUntil;
        foreach (var unit in _world.Units)
        {
            if (unit.Owner != _owner || unit.IsDead || unit.IsLoaded || unit.IsSpawned) continue;
            if (unit.Type == ProductCatalog.HarvesterType)
            {
                if (_policy.Has("ResumeMining") && _world.HarvestStatusOf(unit).Phase == null)
                    _world.OrderHarvest(unit);
            }
            else if (unit.AttackDamage > 0) army++;
        }
        // A missing yard must not lose its MCV budget to an optional order.
        if (yard == null && _policy.Has("RestoreYard") && QueuedOrAlive(McvType) == 0 && ProductCatalog.Get(McvType) is {} mcv &&
            _world.IsProductUnlocked(_owner,McvType))
            reserve = _world.ProductionCostFor(_owner,mcv);

        bool ore = _world.OreCells().Any();
        if(!ore)SalvageDry(own,mines,army);
        int minersWanted = mines * _policy.Int("HarvestersPerRefinery",1,0,20);
        bool coreReady = core.All(type => _world.HasCompletedStructure(_owner,type));
        bool recovery = false;
        if (ore && miners < minersWanted && _policy.Has("AutoHarvesters") &&
            _world.IsProductUnlocked(_owner,ProductCatalog.HarvesterType))
        {
            var product = ProductCatalog.Harvester;
            int cost = _world.ProductionCostFor(_owner,product);
            var factory = own.FirstOrDefault(s => !s.IsUnderConstruction && !s.FactoryHeld &&
                BuildingCatalog.FactoryKind(s.Type) == product.FactoryType && _world.ProductionQueueCount(s) == 0);
            if (miners == 0 && plannedMines == mines &&
                own.Any(s => !s.IsUnderConstruction && BuildingCatalog.FactoryKind(s.Type) == product.FactoryType))
            {
                // No unloading income: restore a single miner even when saving for a new MCV.
                recovery = true;
                reserve = cost;
            }
            if (factory != null && (recovery ? credits >= cost :
                coreReady && credits >= cost + floor + reserve && plannedMines == mines) &&
                _world.EnqueueProduction(factory,product.UnitType))
            {
                Note("Economy","补充矿车");
                credits = _world.CreditsFor(_owner);
                if (recovery) reserve = 0;
                miners++;
                recovery = false;
            }
        }

        string? plant = BaseList("AdvancedPower").FirstOrDefault(type => _world.IsUnlocked(_owner,type)
            && _blockedSites.GetValueOrDefault(type).Retry <= now && BuildingCatalog.Get(type).Cost <= credits);
        plant ??= core.FirstOrDefault(type => BuildingCatalog.Get(type).Power > 0) ?? PowerType;
        bool deficit = demand > 0 && _world.PowerOutputFor(_owner) < demand * _policy.Value("PowerEmergency",0,0,1);
        bool powerSale = deficit && !addingPower && _policy.Has("SellForPower") &&
            (yard == null || credits < BuildingCatalog.Get(plant).Cost);

        // Missing prerequisites use the same side-specific groups as the side bar.
        string? NextStep(string type, HashSet<string> visited)
        {
            if (!visited.Add(type) || !BuildingCatalog.Contains(type) || BuildingCatalog.IsConstructionYard(type)
                || _world.SiteLimitReached(_owner,type) || _blockedSites.GetValueOrDefault(type).Retry > now) return null;
            if (_world.IsUnlocked(_owner,type)) return type;
            foreach (string parent in _world.ProductionRequirements(_owner,type,true))
                if (Count(parent) == 0 && NextStep(parent,visited) is {} prerequisite) return prerequisite;
            return null;
        }
        string? Next(string type) => NextStep(type,new HashSet<string>());
        string? candidate = null;
        bool essential = true, defense = false, wall = false;
        (int X,int Y)? dockPosition = null;
        if (yard != null && !recovery)
        {
            if (power < 0 && !addingPower) candidate = Next(plant);
            foreach (string type in core)
            {
                if (candidate != null) break;
                if (Count(type) == 0) candidate = Next(type);
            }
            // When the factory has fallen and there is no miner, a refinery provides its own free unit.
            if (mines > 0 && miners == 0 && plannedMines == mines && ore && _policy.Has("AutoHarvesters") &&
                plannedMines < _policy.Int("RefineryLimit",1,1) &&
                !own.Any(s => BuildingCatalog.FactoryKind(s.Type) == BuildingCatalog.WarFactory) &&
                core.FirstOrDefault(BuildingCatalog.IsRefinery) is {} refType &&
                BattleRules.For(refType)?.Data["FreeUnit"] != null)
                candidate = Next(refType) ?? candidate;
            if (candidate == null && coreReady)
            {
                essential = false;
                int count = own.Count(s => defenses.Contains(s.Type));
                int cap = _policy.Int(_faction == Faction.Soviet ? "SovietBaseDefenseCounts" : "AlliedBaseDefenseCounts",0,0);
                int target = Math.Min(cap,Math.Max(_policy.Int("EarlyDefenseCount",0,0),
                    (int)MathF.Ceiling((own.Length-count) * _policy.Value("DefenseRatio",0,0,1))));
                if (count < target && now >= _nextDefense && _policy.Has("BaseDefenseEnabled"))
                {
                    if (_policy.Has("BuildWalls") && BaseList("BaseWall").FirstOrDefault() is {} wallType &&
                        Count(wallType) < _policy.Int("WallLimit",0,0) &&
                        DefenseChance(0) < _policy.Value("AIPickWallDefensePercent",0,0,1) && Next(wallType) == wallType)
                    {
                        candidate = wallType;
                        wall = true;
                    }
                    candidate ??= PickDefense(defenses.Where(type => Next(type) == type).ToArray());
                    defense = candidate != null;
                }
                if (candidate == null && !pressured && SafeToSpend && now >= _nextInvestment)
                {
                    var development = BaseList("BaseDevelopment");
                    int priority = _policy.Int("PriorityDevelopmentCount",0,0,development.Length);
                    string? Develop(int first,int last)
                    {
                        for (int i = first; i < last; ++i)
                        {
                            string type = development[i];
                            if (Count(type) > 0 || (GameWorld.IsSuperWeaponStructure(type) &&
                                BattleRules.Active?.SuperWeapons != true)) continue;
                            if (Next(type) is {} step) return step;
                        }
                        return null;
                    }
                    if(_stance!="Economy")candidate = Develop(0,priority);
                    if (candidate == null && ore && plannedMines < Math.Min(_policy.Int("RefineryLimit",1,1),1 + _policy.Int("AIExtraRefineries",0,0))
                        && core.FirstOrDefault(BuildingCatalog.IsRefinery) is {} refinery)
                        candidate = Next(refinery);
                    if(candidate==null && _stance=="Economy")candidate=Develop(0,priority);
                    // A dry map must never cause the commander to save for a naval yard.
                    if (candidate == null && BaseList("NavalSite").FirstOrDefault(type =>
                        BuildingCatalog.FactoryKind(type) == BuildingCatalog.NavalYard &&
                        BattleRules.For(type)?.Data.Int("AIBasePlanningSide",-1) == (_faction == Faction.Soviet ? 1 : 0)) is {} dock &&
                        Count(dock) == 0 && Next(dock) == dock)
                    {
                        if (_savingFor == dock && credits < BuildingCatalog.Get(dock).Cost + floor) candidate = dock;
                        else
                        {
                            dockPosition = BasePosition(yard,BuildingCatalog.Get(dock),own,false,false);
                            if (dockPosition != null) candidate = dock;
                            else _blockedSites[dock] = (0,now + _policy.Value("PlacementBackoff",0,0));
                        }
                    }
                    candidate ??= Develop(priority,development.Length);
                    if (candidate == null && credits >= _policy.Int("ExpansionCash",0,0))
                        foreach (string type in core)
                        {
                            string? role = BuildingCatalog.FactoryKind(type) switch
                            {
                                BuildingCatalog.WarFactory => "War",
                                BuildingCatalog.Barracks => "Barracks",
                                _ => null
                            };
                            if (role == null || Count(type) >= Math.Min(_policy.Int(role+"Limit",1,1),
                                own.Length * _policy.Value(role+"Ratio",0,0,1))) continue;
                            candidate = Next(type);
                            if (candidate != null) break;
                        }
                }
            }
        }
        if (candidate != null && !addingPower && BuildingCatalog.Get(candidate).Power < 0 &&
            power + BuildingCatalog.Get(candidate).Power < _policy.Int("PowerSurplus",0,0) &&
            Next(plant) is {} supply)
        {
            candidate = supply;
            defense = wall = false;
        }
        if (_savingFor != candidate) { _savingFor = candidate; _savingSince = now; }
        int targetCost = candidate == null ? 0 : BuildingCatalog.Get(candidate).Cost;
        if (essential && candidate != null) reserve = Math.Max(reserve,targetCost);
        bool fundsSale = _policy.Has("SellForRecovery") && ore && (miners == 0 || mines == 0) &&
            plannedMines == mines && credits < reserve;
        if ((fundsSale || powerSale) && now >= _nextSale)
        {
            foreach (string type in BaseList("SellPriority"))
            {
                var sale = own.FirstOrDefault(s => s.Type == type && !s.IsUnderConstruction &&
                    _world.ProductionQueueCount(s) == 0 && BuildingCatalog.Get(type).Power <= (powerSale ? -1 : 0));
                if (sale == null || !_world.Sell(sale)) continue;
                _baseHealth.Remove(sale.Id);
                _nextSale = now + _policy.Value("SellCooldown",0,0);
                Note("Economy",(powerSale ? "缺电出售 " : "恢复采矿出售 ")+type);
                return reserve;
            }
        }
        if (yard != null && candidate != null)
        {
            int keep = essential ? 0 : defense ? _policy.Int("DefenseCashFloor",0,0) : floor;
            if (credits >= targetCost + keep && _world.CanStartConstruction(_owner))
            {
                var b = BuildingCatalog.Get(candidate);
                var anchor=yard;
                if(_policy.Has("Outposts") && BuildingCatalog.IsRefinery(candidate))
                    anchor=own.Where(s=>BuildingCatalog.IsConstructionYard(s.Type) && !s.IsUnderConstruction)
                        .OrderBy(s=>own.Count(m=>BuildingCatalog.IsRefinery(m.Type) &&
                            InRange(s.CenterX,s.CenterY,m.CenterX,m.CenterY,Setting("OutpostMinOreDistance")))).FirstOrDefault()??yard;
                var spot = b.NeedsWater && dockPosition != null ? dockPosition : BasePosition(anchor,b,own,defense,wall);
                if(spot==null && anchor!=yard)spot=BasePosition(yard,b,own,defense,wall);
                if (defense) _defenseRoll++;
                if (spot is {} p && _world.PlaceStructure(candidate,_owner,p.X,p.Y,b.Width,b.Height,b.Cost,complete:false) != null)
                {
                    _blockedSites.Remove(candidate);
                    if (defense) _nextDefense = now + _policy.Value("DefenseCycleSeconds",0,0);
                    else if (!essential) _nextInvestment = now + _policy.Value("InvestmentDelay",0,0)*(_stance is "Economy" or "Tech"?Setting("InvestmentFactor"):1);
                    Note("Build",candidate+" @ "+p.X+","+p.Y);
                    credits = _world.CreditsFor(_owner);
                }
                else
                {
                    int failed = _blockedSites.GetValueOrDefault(candidate).Failures + 1;
                    bool backoff = failed >= _policy.Int("MaximumBuildingPlacementFailures",1,1);
                    _blockedSites[candidate] = (backoff ? 0 : failed,
                        now + _policy.Value(backoff ? "PlacementBackoff" : "PlacementRetry",0,0));
                    if (backoff) Note("Build","暂缓选址 "+candidate);
                }
                reserve = 0;
                _savingFor = null;
            }
            else if (!essential && ore && army >= _policy.Int("MinArmyForSaving",0,0))
                reserve = Math.Min(targetCost + keep,(int)((now - _savingSince) * _policy.Value("InvestmentPerSecond",0,0)));
        }
        // During construction reserve the next core item even if its prerequisite is still unfinished.
        if (yard != null && !recovery && !coreReady)
            foreach (string type in core)
                if (Count(type) == 0 && _blockedSites.GetValueOrDefault(type).Retry <= now)
                { reserve = Math.Max(reserve,BuildingCatalog.Get(type).Cost); break; }
        int maintenance = _policy.Int("CreditReserve",0,0);
        int slots = _policy.Int("ConcurrentRepairs",0,0) - own.Count(_world.IsRepairing);
        if (slots > 0 && credits > reserve + maintenance)
            foreach (var s in own.Where(s => GameWorld.CanRepairSite(s) && !_world.IsRepairing(s) &&
                s.Hp < s.MaxHp * _policy.Value("RepairBelow",0,0,1)).OrderBy(s => s.Hp/s.MaxHp))
            {
                int price = _world.RepairCost(s);
                if (price > credits - reserve - maintenance || !_world.ToggleRepair(s)) continue;
                Note("Repair",s.Type);
                reserve += price;
                if (--slots == 0) break;
            }
        return reserve;
    }

    // Stable commander-local draws. No dependence on the renderer or the game's combat RNG.
    private float DefenseChance(int channel)
    {
        uint x = unchecked((uint)(_defenseRoll * 397 + _owner * 31 + channel));
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
        return (x >> 8) / 16777216f;
    }

    private string? PickDefense(string[] choices)
    {
        if (choices.Length == 0) return null;
        if (!_policy.Has("AdaptDefense",true))return choices[0];
        string role = _policy["DefenseFallbackRole"] ?? "Infantry";
        float best = 0;
        int channel = 0;
        foreach (string category in new[]{"Air","Armor","Infantry"})
        {
            int seen = 0, value = 0;
            foreach (var u in _contacts)
            {
                string kind = u.IsAirTarget ? "Air" : u.IsVehicle ? "Armor" : "Infantry";
                if (kind != category) continue;
                seen++;
                value += OriginalUnits.Active?.FindType(u.ProfileType)?.Cost ?? _policy.Int("DefenseMemoryUnitCost",0,0);
            }
            value += Math.Max(0,Threat(category)-seen) * _policy.Int("DefenseMemoryUnitCost",0,0);
            float score = value * (1 + (2*DefenseChance(++channel)-1)*_policy.Value("AIForcePredictionFudge",0,0,1));
            if (score > best) { best = score; role = category; }
        }
        int Weight(string type) => BattleRules.For(type)?.Data.Int("Anti"+role+"Value",0,0) ?? 0;
        int total = choices.Sum(Weight);
        float draw = DefenseChance(++channel) * total;
        foreach (string type in choices)
            if ((draw -= Weight(type)) < 0) return type;
        return choices[0];
    }

    // Shared across commanders on the same map. Label only when a legal naval foundation is
    // first found. Dynamic ice, ships and occupied foundations still use live placement checks.
    private static readonly ConditionalWeakTable<GameWorld,NavalAreas> WaterAreas = new();
    private sealed class NavalAreas
    {
        internal readonly WaterDepthMap? Sea;
        internal readonly int[] Area;
        internal readonly List<int> Size = new() { 0 };
        internal int Largest { get; }

        internal NavalAreas(GameWorld world)
        {
            Sea = world.Sea;
            int width = world.Width;
            Area = new int[width * world.Height];
            for (int i = 0; i < Area.Length; ++i)
            {
                int x = i % width, y = i / width;
                if (world.TerrainAt(x,y) != TerrainType.Water ||
                    (Sea != null && (Sea[x,y].Pond || Sea.KindAt(x,y) == WaterKind.Beach))) Area[i] = -1;
            }
            var fringe = new Queue<int>();
            for (int i = 0; i < Area.Length; ++i)
            {
                if (Area[i] != 0) continue;
                int id = Size.Count, count = 0;
                void Mark(int k)
                {
                    if ((uint)k >= Area.Length || Area[k] != 0) return;
                    Area[k] = id;
                    fringe.Enqueue(k);
                }
                Mark(i);
                while (fringe.TryDequeue(out int p))
                {
                    count++;
                    if (p % width > 0) Mark(p-1);
                    if (p % width < width-1) Mark(p+1);
                    Mark(p-width);
                    Mark(p+width);
                }
                Size.Add(count);
                if (count > Size[Largest]) Largest = id;
            }
        }
    }

    private bool NavalAccess(int x,int y)
    {
        if (WaterAreas.TryGetValue(_world,out var old) && old.Sea != _world.Sea) WaterAreas.Remove(_world);
        var areas = WaterAreas.GetValue(_world,static world => new NavalAreas(world));
        int id = areas.Area[y * _world.Width + x];
        return id > 0 && (!_policy.Has("NavalMainWaterOnly") || id == areas.Largest) &&
            areas.Size[id] >= _policy.Int("NavalMinWaterCells",0,0);
    }

    private (int X,int Y)? BasePosition(Structure yard,BuildingDefinition b,Structure[] own,bool defense,bool wall)
    {
        int w = b.Width, h = b.Height;
        int radius = _policy.Int(b.NeedsWater ? "AINavalYardAdjacency" : "BaseSearchRadius",0,0,80);
        float tx = yard.CenterX, ty = yard.CenterY;
        if (BuildingCatalog.IsRefinery(b.Type))
        {
            float range = _policy.Value("OreSearchRadius",0,0);
            var ore = _world.OreCells().Where(c => DistanceSquared(c.X,c.Y,tx,ty) <= range*range).DefaultIfEmpty()
                .MinBy(c => DistanceSquared(c.X,c.Y,tx,ty));
            if (ore.Amount > 0)
            {
                float bias = _policy.Value("OreBias",0,0,1);
                tx += (ore.X-tx)*bias; ty += (ore.Y-ty)*bias;
            }
        }
        else if (defense && !wall)
        {
            IDamageable? enemy = _contacts.MinBy(u => DistanceSquared(u.X,u.Y,tx,ty));
            enemy ??= _sites.MinBy(s => DistanceSquared(s.CenterX,s.CenterY,tx,ty));
            if (enemy != null)
            {
                float range = MathF.Sqrt(DistanceSquared(enemy.CenterX,enemy.CenterY,tx,ty));
                float bias = _policy.Value("FrontBias",0,0,1) * radius / Math.Max(1,range);
                tx += (enemy.CenterX-tx)*bias; ty += (enemy.CenterY-ty)*bias;
            }
        }
        int adjacency = BattleRules.For(b.Type)?.Adjacent ?? radius;
        int spacing = _policy.Int("AIBaseSpacing",0,0,8);
        int wallGap = _policy.Int("WallSpacing",0,0,8);
        bool exits = _policy.Has("KeepFactoryExits"), avoid = _policy.Has("AvoidOre");
        int lane = _policy.Int("FactoryExitLength",4,1,12);
        int half = _policy.Int("FactoryExitMargin",1,0,4);
        bool factory = exits && BuildingCatalog.FactoryKind(b.Type) == BuildingCatalog.WarFactory;
        // The door is in the lower right tile. Reserve the turning space on both sides of it
        // while placing the factory and when filling in neighbouring plots later.
        bool OpenExit(int right,int bottom)
        {
            for(int px=right+1;px<=right+half;px++)
                if(!_world.IsPassable(px,bottom-1))return false;
            for(int py=bottom;py<bottom+lane;py++)
                for(int px=right-half;px<=right+half;px++)
                    if(!_world.IsPassable(px,py,true))return false;
            return true;
        }
        int cx = (int)yard.CenterX, cy = (int)yard.CenterY;
        for (int gap = wall || b.NeedsWater ? 0 : spacing; gap >= 0; gap--)
        {
            (int X,int Y)? best = null;
            float score = float.MaxValue;
            for (int y = Math.Max(0,cy-radius); y <= Math.Min(cy+radius,_world.Height-h); y++)
                for (int x = Math.Max(0,cx-radius); x <= Math.Min(cx+radius,_world.Width-w); x++)
                {
                    if (b.NeedsWater && DistanceSquared(x+w*.5f,y+h*.5f,yard.CenterX,yard.CenterY) > radius*radius) continue;
                    float distance = DistanceSquared(x+w*.5f,y+h*.5f,tx,ty);
                    if (distance >= score || (_world.TerrainAt(x,y) == TerrainType.Water) != b.NeedsWater) continue;
                    if (!_world.WithinBase(_owner,x,y,w,h,adjacency)) continue;
                    bool blocked = false, protectedEdge = false;
                    foreach (var s in own)
                    {
                        int dx = Math.Max(x-s.X-s.Width,s.X-x-w);
                        int dy = Math.Max(y-s.Y-s.Height,s.Y-y-h);
                        if (Math.Max(dx,dy) < gap) { blocked = true; break; }
                        if (wall && Math.Max(dx,dy) == wallGap && BattleRules.For(s.Type)?.Data.Has("ProtectWithWall") == true)
                            protectedEdge = true;
                        if (!exits) continue;
                        int door = s.HasDoor ? s.DoorX : s.X+s.Width/2;
                        if (BuildingCatalog.FactoryKind(s.Type)==BuildingCatalog.WarFactory &&
                            door+half>=x && door-half<x+w && s.Y+s.Height+lane>y && s.DoorY<y+h)
                        { blocked = true; break; }
                        if (door >= x && door < x+w && s.Y+s.Height >= y && s.Y+s.Height < y+h &&
                            (s.HasDoor || BuildingCatalog.IsRefinery(s.Type) || BuildingCatalog.FactoryKind(s.Type) == BuildingCatalog.Barracks))
                        { blocked = true; break; }
                    }
                    if (blocked || (wall && !protectedEdge) || !_world.CanPlace(x,y,w,h,b.NeedsWater)) continue;
                    if (factory && !OpenExit(x+w-1,y+h))continue;
                    if (b.NeedsWater && !NavalAccess(x,y)) continue;
                    if (avoid)
                        for (int j=y; j<y+h && !blocked; j++)
                            for (int i=x; i<x+w; i++)
                                if (_world.OreAt(i,j)>0) { blocked=true; break; }
                    if (blocked || HasUnitInside(null,x,y,w,h)) continue;
                    best = (x,y);
                    score = distance;
                }
            if (best != null) return best;
        }
        return null;
    }
}
#endif
