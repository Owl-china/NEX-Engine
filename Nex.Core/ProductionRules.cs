#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // 每局各自持有规则，双方共用，地图预置物与原版目录不受影响。
    public bool AllowSuperWeapons { get; set; } = true;
    public bool AllowMcvRedeploy { get; set; } = true;
    public bool AllowStolenTech { get; set; } = true;
    public bool AllowNavalCombat { get; set; } = true;
    public bool MultiEngineer { get; set; }
    public int CaptureTeamSize { get; set; } = 3;
    internal int EngineersRequired => MultiEngineer ? Math.Max(1,CaptureTeamSize) : 1;

    private float _buildSpeedFactor = 1f;
    public float BuildSpeedFactor
    {
        get => _buildSpeedFactor;
        set => _buildSpeedFactor = float.IsFinite(value) && value>0 ? value : 1f;
    }

    private bool MatchAllowsSite(string type) =>
        (AllowSuperWeapons || !IsSuperWeaponStructure(type)) &&
        (AllowNavalCombat || BuildingCatalog.FactoryKind(type)!=BuildingCatalog.NavalYard);

    // 只限制本局玩家新下达的生产和建造指令。0 沿用完整科技树，仍需满足原有前置条件。
    private int _playerTechLevel;
    public int PlayerTechLevel
    {
        get => _playerTechLevel;
        set => _playerTechLevel = Math.Clamp(value, 0, 10);
    }

    public int RequiredTechLevel(int owner,string type,bool building)
    {
        if(CampaignActive && campaignLevels.TryGetValue(type,out int required))return required;
        if (BattleRules.Active is not {} rules) return 0;
        var data = building ? rules.Site(type)?.Data : rules.Actor(ProductionProfile(owner,type)?.Type);
        // 未定义和原版的 -1 均不额外设限，是否开放该项仍由原有目录和解锁流程决定。
        return data?.Int("TechLevel",0,0) ?? 0;
    }

    private bool ExceedsPlayerTechLevel(int owner,string type,bool building) =>
        owner == Scenario.PlayerOwner &&
        (CampaignActive && campaignLevels.TryGetValue(type,out int level)
            ? level<0 || level>(PlayerTechLevel>0 ? PlayerTechLevel:10)
            : PlayerTechLevel>0 && RequiredTechLevel(owner,type,building)>PlayerTechLevel);

    public OriginalUnit? ProductionProfile(int owner,string type)
    {
        var db=OriginalUnits.Active;
        return db?.FindType(db.Profile(type,FactionOf(owner)));
    }

    private bool HasExactStructure(int owner,string type)
    {
        foreach (var s in _structures)
            if (s.Owner==owner && !s.IsDead && !s.IsUnderConstruction && s.Type==type) return true;
        return false;
    }

    private bool HasGroup(int owner,string[] group)
    {
        foreach (string type in group)
            if (HasExactStructure(owner,type)) return true;
        return false;
    }

    private bool HasPrerequisites(int owner,BattleRules rules,string id)
    {
        if(rules.Alternate.TryGetValue(id,out var any) && HasGroup(owner,any))return true;
        foreach (var group in rules.Requirements(id,FactionOf(owner)))
            if (!HasGroup(owner,group)) return false;
        return true;
    }

    public bool SiteLimitReached(int owner,string type)
    {
        if (BattleRules.Active is not {CheckLimits:true} rules || rules.Site(type) is not {Limit:>0} site) return false;
        int count=0;
        foreach (var s in _structures)
            if (s.Owner==owner && !s.IsDead && s.Type==type && ++count>=site.Limit) return true;
        return false;
    }

    public bool NeedsStolenTech(int owner,string unitType)
    {
        if (BattleRules.Active is not {CheckTech:true} rules || ProductionProfile(owner,unitType) is not {} actor) return false;
        var data=rules.Actor(actor.Type);
        return (data.Has("RequiresStolenAlliedTech")||data.Has("RequiresStolenSovietTech")||data.Has("RequiresStolenThirdTech"))
            && (!AllowStolenTech || !_stolenTech.Contains((owner,unitType)));
    }

    // Give the UI a real member of the group: the owned one, otherwise the matching faction's.
    public IEnumerable<string> ProductionRequirements(int owner,string type,bool building)
    {
        if (BattleRules.Active is not {CheckTech:true} rules) yield break;
        string? id=building?rules.Site(type)?.Id:ProductionProfile(owner,type)?.Id;
        if (id==null) yield break;
        if(rules.Alternate.TryGetValue(id,out var any) && HasGroup(owner,any))
        {
            foreach(string site in any)if(HasExactStructure(owner,site)){yield return site;break;}
            yield break;
        }
        var side=FactionOf(owner);
        foreach(var group in rules.Requirements(id,side))
        {
            if(group.Length==0) continue;
            string chosen=group[0];
            foreach(string candidate in group)
            {
                if(HasExactStructure(owner,candidate)) { chosen=candidate; break; }
                if(rules.Site(candidate)?.Data.Int("AIBasePlanningSide",-1)==(side==Faction.Soviet?1:0))
                    chosen=candidate;
            }
            yield return chosen;
        }
    }

    private float ProductionPower(int owner,BattleRules rules)
    {
        if (HasPower(owner)) return 1;
        return InBlackout(owner) || (owner==Scenario.PlayerOwner&&BlackoutDrill)
            ? rules.PowerFactor(0,1) : rules.PowerFactor(PowerOutputFor(owner),PowerUsageFor(owner));
    }

    private int CompletedFactories(int owner,string kind)
    {
        int count=0;
        foreach (var s in _structures)
            if (s.Owner==owner && !s.IsDead && !s.IsUnderConstruction && !s.IsPacking && !s.Disconnected &&
                (kind==BuildingCatalog.ConstructionYard ? BuildingCatalog.IsConstructionYard(s.Type) :
                BuildingCatalog.FactoryKind(s.Type)==kind)) count++;
        return Math.Max(1,count);
    }

    // Store the full-power single-factory bill in the existing queue. A power outage or a
    // second factory changes the rate, not the paid fraction or the job's original price.
    public float ProductionSecondsFor(int owner,ProductDefinition product) =>
        NormalProductionSeconds(owner,product)/BuildSpeedFactor;

    private float NormalProductionSeconds(int owner,ProductDefinition product)
    {
        if (BattleRules.Active is not {Timing:true} rules)return product.Time;
        var actor=ProductionProfile(owner,product.UnitType);
        // Carrier orders belong to one ship. Land airfields cannot accelerate its deck.
        int factories=product.CarrierDeck ? 1 : CompletedFactories(owner,product.FactoryType);
        return product.SecondsFor(actor,ProductionPower(owner,rules),factories);
    }

    public float ConstructionSecondsFor(int owner,BuildingDefinition definition)
    {
        if(BattleRules.Active is not {Timing:true} rules)return definition.BuildSeconds/BuildSpeedFactor;
        return definition.SecondsFor(ProductionPower(owner,rules),
            CompletedFactories(owner,BuildingCatalog.ConstructionYard))/BuildSpeedFactor;
    }

    // A configured clock already accounts for low power. Apply the old rate only once.
    private static bool NeedsPowerAdjustment(ProductDefinition product) =>
        BattleRules.Active is not {Timing:true} rules || product.CarrierDeck && !rules.CatalogCostTiming;

    private float ProductionSpeed(int owner,ProductionJob job)
    {
        if (ProductCatalog.Get(job.UnitType) is not {} product)return SpeedFactorFor(owner);
        if (NeedsPowerAdjustment(product))
            return PowerSpeedFactorFor(owner)*job.Total/Math.Max(.001f,ProductionSecondsFor(owner,product));
        return job.Total/Math.Max(.001f,ProductionSecondsFor(owner,product));
    }

    private float ConstructionSpeed(Structure s)
    {
        if(BuildingCatalog.IsConstructionYard(s.Type))return PowerSpeedFactorFor(s.Owner);
        if(BattleRules.Active?.TimesBuilding(s.Type)!=true)
            return BuildingCatalog.Contains(s.Type)
                ? SpeedFactorFor(s.Owner)*s.BuildSeconds/Math.Max(.001f,BuildingCatalog.Get(s.Type).BuildSeconds)
                : SpeedFactorFor(s.Owner);
        return s.BuildSeconds/Math.Max(.001f,ConstructionSecondsFor(s.Owner,BuildingCatalog.Get(s.Type)));
    }

    private int DiscountedCost(int owner,OriginalUnit actor,int cost,BattleRules rules)
    {
        if(!rules.Options.Has("CostBonus",true)) return cost;
        float factor=1;
        foreach(var structure in _structures)
        {
            if(structure.Owner!=owner || structure.IsDead || structure.IsUnderConstruction ||
                rules.Site(structure.Type) is not {} site || !site.Data.Has("FactoryPlant") ||
                (rules.Economy.Has("PlantNeedsPower") && !IsOperational(structure))) continue;
            string key=actor.Family switch {
                "InfantryTypes"=>"InfantryCostBonus", "AircraftTypes"=>"AircraftCostBonus", _=>"UnitsCostBonus" };
            factor*=site.Data.Value(key,1,0,100);
        }
        return (int)(cost*factor);
    }
}
#endif
