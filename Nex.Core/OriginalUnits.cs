#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Row = System.Collections.Generic.Dictionary<string,string>;
using Table = System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;

namespace Nex.Core;

/// <summary>Source code, runtime type and local section are different namespaces.
/// Keep them separate, especially for MTNK/GTNK/APOC and the two miners.</summary>
public sealed record OriginalUnit(string Id, string Type, string Section, string Family,
    IReadOnlyDictionary<string,string> Original, IReadOnlyDictionary<string,string> Effective,
    bool Variant)
{
    public int? Cost { get; } = Effective.TryGetValue("Cost",out var raw) &&
        int.TryParse(raw,NumberStyles.Integer,CultureInfo.InvariantCulture,out var n) && n>=0 ? n : null;
    public int? BuildLimit { get; } = Effective.TryGetValue("BuildLimit",out var rawLimit) &&
        int.TryParse(rawLimit,NumberStyles.Integer,CultureInfo.InvariantCulture,out var limit) && limit>0 ? limit : null;
    internal float SecondsOverride { get; } = ProductionClock.Read(Effective.GetValueOrDefault(ProductionClock.Key));
    public float BuildTimeMultiplier { get; } = Effective.TryGetValue("BuildTimeMultiplier",out var rawTime) &&
        float.TryParse(rawTime,NumberStyles.Float,CultureInfo.InvariantCulture,out var factor) &&
        float.IsFinite(factor) && factor>0 ? factor : 1f;
}

/// <summary>Compose the imported Beta tables once, before binding any weapon references.
/// The snapshot is also used in simulations without a mounted media library.</summary>
public sealed class OriginalUnits
{
    private static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    private static readonly string[] Families={"InfantryTypes","VehicleTypes","AircraftTypes"};
    private static readonly string[] Definitions={"OriginalWeaponTypes","OriginalProjectileTypes","OriginalWarheadTypes"};
    private readonly Dictionary<string,OriginalUnit> byCode=new(Names), byType=new(Names);
    private readonly Dictionary<(string Type,Faction Side),string> profiles=new();
    private readonly Row roles;
    private readonly HashSet<string> blocked=new(Names);

    public static OriginalUnits? Active { get; private set; }
    public IReadOnlyCollection<OriginalUnit> Entries => byCode.Values;
    public OriginalUnit? FindCode(string id) => byCode.GetValueOrDefault(id);
    public OriginalUnit? FindType(string type) => byType.GetValueOrDefault(type);
    public bool Excluded(string id) => blocked.Contains(id);
    public BattleRules? Battle { get; }
    public Table Sections { get; } = new(Names);

    public static OriginalUnits Compose(string original,string overlay)
        => new(UnitRules.ParseSections(original),UnitRules.ParseSections(overlay));

    private OriginalUnits(Table data,Table local)
    {
        static Row Options(Table t,string name) => t.GetValueOrDefault(name)??new(Names);
        roles=Options(local,"NexUnitRoles");
        var types=Options(local,"NexUnitTypes");
        var remap=Options(local,"NexUnitSections");
        var armor=Options(local,"NexUnitArmor");
        var stores=Options(local,"NexAircraftStores");
        foreach(var list in Options(local,"NexExcludedUnits").Values)
            foreach(string id in list.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
                blocked.Add(id);

        foreach(string list in Definitions)
        {
            foreach(var id in Require(data,list).Values)
                Sections.Add(id,new Row(Require(data,id),Names));
        }
        foreach(var list in new[]{"OriginalBuildingTypes","OriginalMissionSites","OriginalSuperWeapons",
            "OriginalSiteWeapons","OriginalSiteProjectiles","OriginalSiteWarheads"})
            foreach(var id in Options(data,list).Values)
                Sections.Add(id,new Row(Require(data,id),Names));
        foreach(var section in new[]{"General","CombatDamage","AudioVisual","OriginalFoundations","Riparius","Cruentus","Radiation"})
            if(data.TryGetValue(section,out var entry)) Sections.Add(section,new Row(entry,Names));
        // Native per-weapon extensions and other Beta settings always win, key by key.
        foreach(var (id,fields) in local)
        {
            if(Sections.TryGetValue(id,out var dst)) Merge(dst,fields);
            else Sections.Add(id,new Row(fields,Names));
        }
        AdaptLaunchers(data,Options(local,"NexRocketLaunchers"));

        foreach(string family in Families)
        foreach(string id in Require(data,family).Values)
        {
            if(blocked.Contains(id))continue;
            string type=types.GetValueOrDefault(id)??id.ToLowerInvariant();
            string section=remap.GetValueOrDefault(id)??id;
            var original=Require(data,id);
            var row=new Row(original,Names);
            if(local.TryGetValue(section,out var extra))Merge(row,extra);
            // An equipment slot with the value 'none' must not inherit an old combat weapon.
            foreach(var key in new[]{"Primary","Secondary","ElitePrimary","EliteSecondary"})
                if(row.TryGetValue(key,out string? n)&&IsEmpty(n))row.Remove(key);
            if(row.TryGetValue("Armor",out var value)&&armor.TryGetValue(value,out var tier))row["Armor"]=tier;
            Alias(row,"Ifv","Gunner");
            Alias(row,"RamsTargets","OmniCrusher");
            Alias(row,"DisguisesAsTree","DisguiseWhenStill");
            if(Names.Equals(row.GetValueOrDefault("SpeedType"),"Amphibious")) row.TryAdd("Swim","yes");
            if(row.TryGetValue("Weapon1",out var gun))row.TryAdd("Primary",gun);
            if(row.TryGetValue("EliteWeapon1",out var elite))row.TryAdd("ElitePrimary",elite);
            if(row.TryGetValue("OpenTransportWeapon",out var index) &&
                row.TryGetValue(index=="1"?"Secondary":"Primary",out var open))row.TryAdd("OpenWeapon",open);
            if(row.TryGetValue("Trainable",out var training))row.TryAdd("CanPromote",training);

            if(family=="AircraftTypes" || family=="VehicleTypes" &&
                (Has(row,"ConsideredAircraft")||Names.Equals(row.GetValueOrDefault("MovementZone"),"Fly")))
                row.TryAdd("Aircraft","yes");
            if(stores.TryGetValue(id,out var air))
            {
                row.TryAdd("Secondary",air);
                Alias(row,"StrikeWeapon","Primary");
                Alias(row,"EliteStrike","ElitePrimary");
            }
            if(Has(row,"Carrier"))
            {
                Alias(row,"StrikeCount","SpawnsNumber");
                Alias(row,"ReplacementFrames","SpawnRegenRate");
                Alias(row,"RecoveryFrames","SpawnReloadRate");

                if(row.TryGetValue("Primary",out var launcher)&&Sections.TryGetValue(launcher,out var fire))
                    Copy(fire,"Range",row,"StrikeRange");
            }

            if(row.TryGetValue("Primary",out var primary)&&Sections.TryGetValue(primary,out var weapon))
            {
                // A spawner fires its payload through the existing hangar. A missile carrier
                // instead fires a rendered projectile. Neither creates a docked ASW plane.
                if(Has(weapon,"Spawner"))row.Remove("Primary");
                if(weapon.ContainsKey("NexMissile") && row.Remove("Spawns",out var body))
                    row["SpawnBody"]=body;
            }
            if(row.TryGetValue("DeathWeapon",out var death) && Has(row,"Explodes") &&
                Sections.TryGetValue(death,out var bomb) && Has(bomb,"Suicide") &&
                bomb.TryGetValue("Warhead",out var warhead) && Sections.TryGetValue(warhead,out var blast))
            {
                Copy(bomb,"Damage",row,"DeathExplosionDamage");
                Copy(bomb,"Warhead",row,"DeathExplosionWarhead");
                Copy(blast,"CellSpread",row,"DeathExplosionRadius");
            }
            Register(id,type,section,family,original,row,false);
        }

        foreach(var (section,baseId) in Options(local,"NexUnitVariants"))
        {
            var parent=FindCode(baseId)??throw new InvalidDataException("Unknown base unit "+baseId);
            var row=new Row(Sections[parent.Section],Names);
            row.Remove(ProductionClock.Key); // A separate carrier queue has its own duration.
            if(local.TryGetValue(section,out var mod))Merge(row,mod);
            Register(section,section.ToLowerInvariant(),section,parent.Family,parent.Original,row,true);
        }
        // Aircraft may follow their parent in the source. Resolve the final merged child row here.
        foreach(var parent in Entries)
        {
            var row=Sections[parent.Section];
            if(Has(row,"Carrier") && row.TryGetValue("Spawns",out var child) && FindCode(child) is {} plane)
            {
                var craft=Sections[plane.Section];
                row.TryAdd("StrikeCraft",plane.Type);
                Copy(craft,"Strength",row,"StrikeHP");
                Copy(craft,"Primary",row,"StrikePayload");
            }
        }
        foreach(var (key,type) in Options(local,"NexFactionProfiles"))
        {
            int dot=key.LastIndexOf('.');
            if(dot<=0 || !Enum.TryParse<Faction>(key[(dot+1)..],true,out var side) || !byType.ContainsKey(type))
                throw new InvalidDataException("Invalid faction profile "+key+"="+type);
            profiles.Add((key[..dot].ToLowerInvariant(),side),type);
        }

        if (data.ContainsKey("OriginalBuildingTypes") &&
            BattleRules.Flag(Options(local,"NexParity"),"Enabled",true))
            Battle = new BattleRules(this,data);

        void Register(string id,string type,string section,string family,IReadOnlyDictionary<string,string> original,
            Row fields,bool variant)
        {
            fields["NexType"]=type;
            var actor=new OriginalUnit(id,type,section,family,original,fields,variant);
            if(!byCode.TryAdd(id,actor)||!byType.TryAdd(type,actor))
                throw new InvalidDataException("Conflicting unit ID "+id+" -> "+type);
            Sections[section]=fields;
        }
    }

    private void AdaptLaunchers(Table data,Row launchers)
    {
        foreach(var (id,config) in launchers)
        {
            if(config.Split(',',StringSplitOptions.TrimEntries) is not [var prefix,var projectile,var normal,var elite])
                throw new InvalidDataException("Invalid missile mapping "+id);
            var damage=Require(data,"OriginalRocketDamage");
            var weapon=Require(Sections,id);
            weapon["NexMissile"]=prefix;
            var general=Sections.GetValueOrDefault("General")??damage;
            weapon["Damage"]=general.GetValueOrDefault(prefix+"Damage")??damage[prefix+"Damage"];
            weapon["EliteDamage"]=general.GetValueOrDefault(prefix+"EliteDamage")??damage[prefix+"EliteDamage"];
            weapon["Warhead"]=normal;
            weapon["EliteWarhead"]=elite;
            weapon["Projectile"]=projectile;
            weapon["Spawner"]="no";
        }
    }

    private static bool IsEmpty(string name) => name.Length==0||Names.Equals(name,"none")||Names.Equals(name,"<none>");
    private static bool Has(Row row,string key) => UnitRules.TryParseFlag(row,key,out var enabled)&&enabled;
    private static void Copy(Row from,string key,Row to,string target)
    {
        if(from.TryGetValue(key,out var value))to.TryAdd(target,value);
    }
    private static void Alias(Row row,string target,string key) => Copy(row,key,row,target);
    private static Row Require(Table t,string id) => t.TryGetValue(id,out var row)
        ?row:throw new InvalidDataException("Missing unit data section ["+id+"]");
    private static void Merge(Row dst,Row src)
    {
        foreach(var (key,value) in src)dst[key]=value;
    }
    internal string Profile(string type,Faction side) => profiles.GetValueOrDefault((type,side))??type;
    internal string Role(string type) => roles.GetValueOrDefault(type)??type;

    /// <summary>Keep legacy buildings and support rules. Never bind stock actors twice.
    /// Ignore weapons belonging only to a filtered actor, while retaining shared definitions.</summary>
    public void FilterLegacy(Table legacy)
    {
        foreach (var id in blocked)
        {
            if (!legacy.TryGetValue(id,out var excluded)) continue;
            foreach (var (key,weapon) in excluded)
            {
                var field = key.StartsWith("Elite",StringComparison.OrdinalIgnoreCase) ? key[5..] : key;
                if (!Names.Equals(field,"Primary") && !Names.Equals(field,"Secondary") &&
                    !Names.Equals(field,"DeathWeapon") && !Names.Equals(field,"OccupyWeapon") &&
                    !(field.StartsWith("Weapon",StringComparison.OrdinalIgnoreCase) &&
                      int.TryParse(field.AsSpan(6),out _))) continue;
                if (!Sections.ContainsKey(weapon) && legacy.TryGetValue(weapon,out var entry) &&
                    entry.ContainsKey("Warhead")) legacy.Remove(weapon);
            }
        }
        foreach (var family in Families)
            if (legacy.TryGetValue(family,out var list))
                foreach (var name in list.Values)
                    if (legacy.TryGetValue(name,out var actor) && actor.ContainsKey("Strength")) legacy.Remove(name);
    }

    /// <summary>Visual and voice references use original IDs, even when local gameplay rows use
    /// aliases. Move the keys in two passes so HARV cannot overwrite or erase CMIN.</summary>
    public Table PresentationSections()
    {
        var result = new Table(Sections, Names);
        foreach (var item in Entries) result.Remove(item.Section);
        var actors = result.TryGetValue("AlliedActors",out var configured)
            ? new Row(configured,Names) : new Row(Names);
        result["AlliedActors"] = actors;
        if(Battle is {} battle)
            foreach(var site in battle.Sites)
                actors.TryAdd(site.Type,site.Id);
        foreach (var item in Entries)
        {
            result[item.Id] = Sections[item.Section];
            actors.TryAdd(item.Type,item.Id);
        }
        return result;
    }

    /// <summary>Called once per world rules reload, after the legacy shared layer.</summary>
    public void Install()
    {
        if(Active!=null)
            foreach(var item in Active.Entries)
            {
                if(item.Family=="InfantryTypes")InfantryRules.DropImported(item.Type);
                else UnitRules.DropImported(item.Type);
            }
        foreach(var item in Entries)
        {
            if(item.Family=="InfantryTypes")InfantryRules.RegisterImported(item.Type,item.Section);
            else UnitRules.RegisterImported(item.Type,item.Section);
        }
        UnitSounds.BindVoices(Entries);
        Active=this;
    }
}
#endif
