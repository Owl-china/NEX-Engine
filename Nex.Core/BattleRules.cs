#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string,string>;
using Table = System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;

namespace Nex.Core;

/// <summary>Typed view of one INI row. Invariant numbers, old-style yes/true/1 booleans and percentages.</summary>
public sealed class RuleRow(IReadOnlyDictionary<string,string> fields)
{
    public IReadOnlyDictionary<string,string> Fields { get; } = fields;
    public string? this[string key] => Fields.GetValueOrDefault(key);
    public bool Has(string key,bool fallback=false) => BattleRules.Flag(Fields,key,fallback);
    public int Int(string key,int fallback=0,int min=int.MinValue,int max=int.MaxValue) =>
        int.TryParse(this[key],NumberStyles.Integer,CultureInfo.InvariantCulture,out int n) ? Math.Clamp(n,min,max) : fallback;
    public double Number(string key,double fallback=0,double min=double.MinValue,double max=double.MaxValue)
    {
        if(this[key] is not {} raw) return fallback;
        bool pct = raw.EndsWith('%');
        if(!double.TryParse(pct ? raw.AsSpan(0,raw.Length-1) : raw.AsSpan(),
            NumberStyles.Float,CultureInfo.InvariantCulture,out double n) || !double.IsFinite(n)) return fallback;
        return Math.Clamp(pct?n/100d:n,min,max);
    }
    public float Value(string key,float fallback=0,float min=float.MinValue,float max=float.MaxValue) =>
        (float)Number(key,fallback,min,max);
    public float Frames(string key,int fallback=0) => Int(key,fallback,0)/UnitRules.LogicFramesPerSecond;
    public string[] List(string key) => BuildingCatalog.RequiresList(this[key]);
}

public sealed class OriginalBuilding
{
    public string Id { get; }
    public string Type { get; }
    public IReadOnlyDictionary<string,string> Original { get; }
    public RuleRow Data { get; }
    public int Width { get; }
    public int Height { get; }
    public int Cost { get; }
    public int Power { get; }
    public int Strength { get; }
    public int Armor { get; }
    public int Sight { get; }
    public int Adjacent { get; }
    public int Limit { get; }
    public bool Wall { get; }
    public bool Naval { get; }
    public bool Powered { get; }
    public bool Capturable { get; }
    internal int MineralStorage { get; }
    public bool Spyable { get; }
    public bool Repairable { get; }
    public float BuildMultiplier { get; }
    internal float SecondsOverride { get; }
    public string? Primary => Data["Primary"];
    public string? Secondary => Data["Secondary"];
    public string? Prerequisite => Data["Prerequisite"];

    internal OriginalBuilding(BattleRules rules,string id,string type,Row original)
    {
        Id=id;
        Type=type;
        Original=original;
        Data=rules.Row(id);
        if (rules.Row("OriginalFoundations")[id]?.Split('x','X') is not [var x,var y] ||
            !int.TryParse(x,out int w)||!int.TryParse(y,out int h)||w<=0||h<=0)
            throw new InvalidDataException("Invalid foundation for "+id);
        Width=w;
        Height=h;
        Cost=Data.Int("Cost",0,0);
        Strength=Data.Int("Strength",1,1);
        Power=Data.Int("Power");
        Armor=rules.Row("NexUnitArmor").Int(Data["Armor"]??"wood",7,1,11);
        Sight=Data.Int("Sight",0,0);
        Adjacent=Data.Int("Adjacent",2,0);
        Limit=Data.Int("BuildLimit",0,0);
        Wall=Data.Has("Wall");
        Naval=Data.Has("Naval");
        Powered=Data.Has("Powered");
        MineralStorage=Data.Int("Storage",0,0,1000000);
        Spyable=Data.Has("Spyable");
        Capturable=Data.Has("Capturable");
        Repairable=Data.Has("Repairable",true);
        SecondsOverride=ProductionClock.Read(Data[ProductionClock.Key]);
        BuildMultiplier=Data.Value("BuildTimeMultiplier",1,.001f);
    }
}

/// <summary>Bound once per Beta load, after the original sections and all local overrides have merged.
/// Parsing is shared by the build bar, commands, AI, combat simulation and tests.</summary>
public sealed class BattleRules
{
    private static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    private static readonly RuleRow Empty = new(new Row(Names));
    private readonly Dictionary<string,RuleRow> rows=new(Names);
    private readonly HashSet<string> disarmWeapons=new(Names);
    internal bool CanDisarm(string? weapon) => weapon!=null && disarmWeapons.Contains(weapon);
    private readonly Dictionary<string,OriginalBuilding> sites=new(Names), byId=new(Names);
    private readonly Dictionary<string,string[]> groups=new(Names);
    private readonly Dictionary<(string Id,Faction Side),string[][]> requirements=new();
    private readonly Dictionary<string,float> buildTimes=new(Names);
    private readonly Dictionary<string,RuleRow> actors=new(Names);
    private readonly Dictionary<string,string> factories=new(Names);
    private readonly Dictionary<string,ProductDefinition[]> products=new(Names);
    public ProductDefinition[] Products(string kind) => products.GetValueOrDefault(kind)??Array.Empty<ProductDefinition>();
    private readonly Dictionary<string,string> aliases=new(Names);
    public static BattleRules? Active => OriginalUnits.Active?.Battle;
    public static OriginalBuilding? For(string type) => Active?.Site(type);
    public OriginalUnits Catalog { get; }
    public IReadOnlyCollection<OriginalBuilding> Sites => byId.Values;
    public OriginalBuilding? Site(string type) => sites.GetValueOrDefault(type);
    public OriginalBuilding? FindCode(string id) => byId.GetValueOrDefault(id);
    public RuleRow Row(string? name) => name==null ? Empty : rows.GetValueOrDefault(name)??Empty;
    public RuleRow Actor(string? type) => type==null ? Empty : actors.GetValueOrDefault(type)??Empty;
    public string? Factory(string type) => factories.GetValueOrDefault(type);
    public bool ConstructionChoice { get; }
    public bool SplitBuildingLines { get; }
    public float PlacementBuildupSeconds { get; }
    public bool StaticConstruction { get; }
    public bool ConstructionSight { get; }
    public RuleRow Options { get; }
    public RuleRow General { get; }
    public RuleRow Combat { get; }
    public RuleRow Economy { get; }
    internal MineralCycleRules MineralCycle { get; }
    internal RefiningRules Refining { get; }
    public RuleRow Support { get; }
    public RuleRow Radiation { get; }
    public RuleRow Special { get; }
    public RuleRow Training { get; }
    internal RankSteps Promotions { get; }
    internal bool InfantryGuardLeash { get; }
    internal bool InfantryExclusivePosts { get; }
    internal float InfantryPostRetry { get; }
    internal int InfantryPostSearch { get; }
    public RuleRow Service { get; }
    public RuleRow Field { get; }
    internal float GuardThreshold {get;}
    internal float ReturnFireThreshold {get;}
    public RuleRow Intel { get; }
    internal readonly Dictionary<string,string[]> Alternate=new(StringComparer.OrdinalIgnoreCase);
    public RuleRow Defense { get; }
    public bool SiteAccess { get; }
    public bool Minerals { get; }
    public bool Repairs { get; }
    public int RepairFrames { get; }
    public int RepairStep { get; }
    public bool Timing { get; }
    public bool CatalogCostTiming { get; }
    public bool CheckTech { get; }
    public bool CheckLimits { get; }
    public bool WeaponDefenses { get; }
    public bool SuperWeapons { get; }
    public bool Docks { get; }
    private readonly ProductionClock clock;
    private readonly float powerPenalty,minPower,maxPower;

    internal static bool Flag(IReadOnlyDictionary<string,string> fields,string key,bool fallback=false) =>
        fields.TryGetValue(key,out var s) ? s.Equals("yes",StringComparison.OrdinalIgnoreCase) ||
            s.Equals("true",StringComparison.OrdinalIgnoreCase) || s=="1" || s.Equals("on",StringComparison.OrdinalIgnoreCase)
            : fallback;

    internal BattleRules(OriginalUnits catalog,Table data)
    {
        Catalog=catalog;
        foreach(var (name,fields) in catalog.Sections) rows[name]=new RuleRow(fields);
        Options=Row("NexParity");
        General=Row("General");
        Combat=Row("CombatDamage");
        Economy=Row("NexEconomy");
        MineralCycle=new(this);
        Refining=new(Economy);
        Defense=Row("NexDefense");
        Support=Row("NexSupport");
        Radiation=Row("Radiation");
        Special=Row("NexSpecialWeapons");
        // 预解析每步射击都要检查的拆弹能力。切枪时按当前武器查询，重载时与规则表一起重建。
        if (Special.Has("TimedBombs",true))
            foreach (var (name,weapon) in rows)
                if (weapon["Warhead"] is {} head && Row(head).Has("BombDisarm"))
                    disarmWeapons.Add(name);
        Training=Row("NexVeterancy");
        Promotions=RankSteps.Read(Training);
        Service=Row("NexService");
        Field=Row("NexCombat");
        InfantryGuardLeash=Field.Has("InfantryGuardLeash",true);
        InfantryExclusivePosts=Field.Has("InfantryExclusivePosts",true);
        InfantryPostRetry=(float)Field.Number("InfantryPostRetry",.35,.05,10);
        InfantryPostSearch=(int)Field.Number("InfantryPostSearch",1024,1,65536);
        GuardThreshold=Field.Value("GuardMinimumRatio",.02f,0,100);
        ReturnFireThreshold=Field.Value("RetaliateMinimumRatio",.01f,0,100);
        Intel=Row("NexIntel");
        ConstructionChoice=Options.Has("ConstructionChoice");
        SplitBuildingLines=Options.Has("SplitBuildingLines",true);
        PlacementBuildupSeconds=Options.Int("PlacementBuildupMs",1200,0,10000)*.001f;
        StaticConstruction=Options.Has("StaticConstruction");
        ConstructionSight=Intel.Has("ConstructionSight");
        SiteAccess=Economy.Has("SiteAccess",true);
        Minerals=Economy.Has("Minerals",true);
        Repairs=Economy.Has("Repair",true);
        RepairStep=General.Int("RepairStep",8,1,100000);
        RepairFrames=Math.Max(1,(int)(General.Number("RepairRate",.016,0,100)*60*UnitRules.LogicFramesPerSecond));
        Timing=Options.Has("ProductionTiming",true);
        CatalogCostTiming=Timing && Options.Has("CatalogCostTiming",false);
        CheckTech=Options.Has("Prerequisites",true);
        CheckLimits=Options.Has("BuildLimits",true);
        WeaponDefenses=Options.Has("DefenseWeapons",true);
        SuperWeapons=Options.Has("SuperWeapons",true);
        Docks=Options.Has("AircraftDocks",true);
        var steps=Options.Int("ProductionSteps",54,1,10000);
        var minFrames=Options.Int("MinStepFrames",1,1,10000);
        var maxFrames=Math.Max(minFrames,Options.Int("MaxStepFrames",255,1,10000));
        var speed=General.Number("BuildSpeed",.7,.001,100);
        var frameScale=Options.Number("FramesPerCredit",.9,.001,100);
        var multipleFactory=Options.Has("FactoryBonus",true) ? General.Value("MultipleFactory",.8f,0,10) : 0;
        powerPenalty=Options.Has("PowerPenalty",true) ? General.Value("LowPowerPenaltyModifier",1,0) : 0;
        minPower=General.Value("MinLowPowerProductionSpeed",.5f,.001f,1);
        maxPower=General.Value("MaxLowPowerProductionSpeed",.8f,minPower,1);
        var wallFactor=General.Number("WallBuildSpeedCoefficient",3,.001,100);
        clock=new ProductionClock(steps,minFrames,maxFrames,speed,frameScale,wallFactor,multipleFactory,UnitRules.LogicFramesPerSecond)
            .WithDivisors(key=>Options[key]);
        var times=Row(ProductionClock.Table);
        foreach (var (id,source) in times.Fields)
        {
            if (Names.Equals(id,ProductionClock.ScaleKey)) continue;
            float duration=ProductionClock.TableSeconds(source,times[ProductionClock.ScaleKey]);
            if (duration>0) buildTimes[id]=duration;
        }
        foreach(var (name,type) in Row("NexSiteTypes").Fields) aliases[name]=type;
        foreach(string id in data["OriginalBuildingTypes"].Values)
        {
            string type=TypeOf(id);
            var site=new OriginalBuilding(this,id,type,data[id]);
            byId.Add(id,site);
            sites.TryAdd(type,site);
        }
        foreach(var (name,key) in Row("NexPrerequisiteGroups").Fields)
            groups[name]=General.List(key).Where(byId.ContainsKey).Select(TypeOf).Distinct().ToArray();
        foreach(var site in Sites)
            BindRequirements(site.Id,site.Data);
        foreach(var item in catalog.Entries)
        {
            var row=actors[item.Type]=new RuleRow(item.Effective);
            if(item.Variant) continue;
            BindRequirements(item.Id,row);
            string family=item.Family=="VehicleTypes"&&row.Has("Naval")?"Naval":item.Family;
            if(Row("NexFactories")[family] is {} factory)factories[item.Type]=factory;
        }
        foreach(var group in ProductCatalog.All.GroupBy(p=>Factory(p.UnitType)??p.DefaultFactory,Names))
            products[group.Key]=group.ToArray();
    }

    private string TypeOf(string id) => aliases.GetValueOrDefault(id)??id.ToLowerInvariant();
    private void BindRequirements(string id,RuleRow fields)
    {
        var extra=Row("NexParityPrerequisites");
        if(fields["PrerequisiteOverride"]!=null && Intel.Has("PrerequisiteOverride",true))
            Alternate[id]=fields.List("PrerequisiteOverride").Select(TypeOf).ToArray();
        foreach(var side in new[]{Faction.Allied,Faction.Soviet})
        {
            string? spec=extra[id+"."+side]??extra[id]??fields["Prerequisite"];
            requirements[(id,side)]=BuildingCatalog.RequiresList(spec)
                .Select(key=>groups.TryGetValue(key,out var members) ? members : new[]{TypeOf(key)}).ToArray();
        }
    }
    public string[][] Requirements(string id,Faction side) => requirements.GetValueOrDefault((id,side))??Array.Empty<string[]>();

    public int RepairStepCost(Structure s) => RepairPrice(BuildingCatalog.Get(s.Type).Cost,(int)s.MaxHp);
    public int RepairPrice(int cost,int strength)
    {
        int share=cost/Math.Max(1,strength/RepairStep);
        double pct=General.Number("RepairPercent",.15,0,100);
        double product=pct*share;
        // Positive x87 chop: a rounded-up integral product belongs to the previous credit.
        if(Math.FusedMultiplyAdd(pct,share,-product)<0)product=Math.BitDecrement(product);
        return Math.Max(1,(int)product);
    }

    // VERA sim/production/factory.rs type_base_build_time -> time_to_build.
    // Truncate at every stage before quantising. Full power is never clamped to the low-power ceiling.
    public float PowerFactor(int output,int drain)
    {
        if(powerPenalty<=0 || drain<=0 || output>=drain) return 1;
        return Math.Clamp(1-(1-(float)output/drain)*powerPenalty,minPower,maxPower);
    }
    public float Seconds(int cost,float multiplier,bool wall=false,float power=1,int factories=1,float seconds=0,bool infantry=false) =>
        clock.Seconds(cost,multiplier,wall,power,factories,seconds,infantry);
    internal float BaseSeconds(string? id,float manual) =>
        manual>0 || id==null ? manual : buildTimes.GetValueOrDefault(id);
    internal float SiteSeconds(OriginalBuilding site,float power=1,int factories=1) =>
        Seconds(site.Cost,site.BuildMultiplier,site.Wall,power,factories,BaseSeconds(site.Id,site.SecondsOverride));
    internal bool TimesBuilding(string type) => Timing &&
        (Site(type)!=null || CatalogCostTiming && BuildingCatalog.Contains(type));
    internal float FallbackSeconds(string type,int cost,float fallback,float power,int factories)
    {
        var row=Row(type);
        float value=ProductionClock.Read(row[ProductionClock.Key]);
        if(CatalogCostTiming && cost>0)
            return Seconds(cost,row.Value("BuildTimeMultiplier",1,.001f),row.Has("Wall"),power,factories,BaseSeconds(type,value));
        return value>0 ? value : fallback;
    }
}
#endif
