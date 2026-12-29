#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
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
            && !_stolenTech.Contains((owner,unitType));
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
    public float ProductionSecondsFor(int owner,ProductDefinition product)
    {
        if (ProductionProfile(owner,product.UnitType) is not {} actor)return product.Time;
        if (BattleRules.Active is not {Timing:true} rules || actor is not {Cost:>0,Variant:false})
            return actor.SecondsOverride>0 ? actor.SecondsOverride : product.Time;
        return rules.Seconds(actor.Cost.Value,actor.BuildTimeMultiplier,false,
            ProductionPower(owner,rules),CompletedFactories(owner,product.FactoryType),actor.SecondsOverride);
    }

    public float ConstructionSecondsFor(int owner,BuildingDefinition definition)
    {
        if(BattleRules.Active is not {Timing:true} rules || rules.Site(definition.Type) is not {} site)
            return definition.BuildSeconds;
        return rules.SiteSeconds(site,
            ProductionPower(owner,rules),CompletedFactories(owner,BuildingCatalog.ConstructionYard));
    }

    private float ProductionSpeed(int owner,ProductionJob job)
    {
        if (ProductCatalog.Get(job.UnitType) is not {} product)return SpeedFactorFor(owner);
        if (BattleRules.Active is not {Timing:true} || job.CarrierUnitId>=0)
            return SpeedFactorFor(owner)*job.Total/Math.Max(.001f,ProductionSecondsFor(owner,product));
        return job.Total/Math.Max(.001f,ProductionSecondsFor(owner,product));
    }

    private float ConstructionSpeed(Structure s)
    {
        if(BuildingCatalog.IsConstructionYard(s.Type))return SpeedFactorFor(s.Owner);
        if(BattleRules.Active is not {Timing:true} rules || rules.Site(s.Type)==null)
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
