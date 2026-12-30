#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Nex.Core;
using Nex.Engine.Formats;
using static Nex.App.MediaRules;

namespace Nex.App;

// Keep the source identity even when an object is represented by an INI-selected
// substitute. A missing actor must never satisfy a death condition by itself.
internal sealed class CampaignObject
{
    private readonly CampaignOpening opening;
    private readonly float x,y;
    private string house;
    private int side;
    private bool removed;
    internal Unit? Unit {get;set;}
    internal Structure? Structure {get;set;}
    internal Structure? Scenery {get;set;}
    internal bool IsBuilding {get;init;}
    internal string OriginalHouse {get;}
    internal string Code {get;}
    internal string Tag {get;private set;}="";
    internal string House => Owner==side ? house : Owner==Scenario.PlayerOwner ? opening.PlayerHouse : opening.Opponent;
    internal int Owner=>Unit?.Owner??Structure?.Owner??side;
    internal bool Spawned=>Unit!=null || Structure!=null;
    internal bool Dead=>removed || Unit?.IsDead==true || Structure?.IsDead==true || Scenery?.IsDead==true;
    internal float X=>Unit?.X??Structure?.CenterX??x;
    internal float Y=>Unit?.Y??Structure?.CenterY??y;
    internal CampaignObject(CampaignOpening opening,string house,string code,string tag,float x,float y)
    {
        this.opening=opening;
        this.house=OriginalHouse=opening.Canonical(house);
        side=opening.Owner(house);
        Code=code;
        Retag(tag);
        this.x=x;this.y=y;
    }
    internal void Retag(string tag)
    {
        if(Clean(tag) is {} value && !value.Equals("None",StringComparison.OrdinalIgnoreCase))
            Tag=value;
    }
    internal void ChangeHouse(string name)
    {
        house=name;
        side=opening.Owner(name);
    }
    internal void Destroy()
    {
        if(Dead)return;
        if(Unit is {} unit)unit.TakeDamage(unit.MaxHp);
        else if(Structure is {} site)site.TakeDamage(site.MaxHp);
        else removed=true;
    }
}

/// <summary>Materialize only declared placements. No generated MCVs, ore or skirmish AI.</summary>
internal sealed class CampaignOpening
{
    private readonly GameWorld world;
    private readonly MapFile map;
    private readonly IniFile ini;
    private readonly IniFile? editionRules;
    private readonly Dictionary<string,WarheadRule> heads=new(StringComparer.OrdinalIgnoreCase);
    private readonly IniSection? settings;
    private readonly Faction faction;
    private readonly Dictionary<int,string> houses=new();
    private readonly IReadOnlyList<string>? countries;
    private readonly Dictionary<string,string> aliases=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,int> owners=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Unit,CampaignObject> troops=new();
    private readonly Dictionary<Structure,CampaignObject> sites=new();
    private readonly HashSet<(int,int,string)> placed=new();
    private readonly List<CampaignObject> objects=new();
    private Func<string,bool>? renderable;
    private readonly Dictionary<CampaignObject,MapPlacement> waiting=new();
    internal HashSet<string> Interactive {get;}=new(StringComparer.OrdinalIgnoreCase);
    private bool built,unitsReady;
    internal IReadOnlyList<CampaignObject> Objects=>objects;
    internal readonly List<Structure> Scenery=new();
    internal HashSet<string> Referenced {get;}=new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string> CivilianProfiles {get;}=new(StringComparer.OrdinalIgnoreCase);
    internal bool Civilian(string house,string code)=>owners.TryGetValue(Canonical(house),out int side) &&
        side==GameWorld.NeutralOwner && CivilianProfiles.Contains(code);
    internal string PlayerHouse {get;}
    internal string Opponent {get;private set;}="";
    // Trigger operands index the merged country table, not [Houses].
    // For maps without a country table, numeric IDs refer to [Houses] directly.
    internal string House(int index)
    {
        if(countries==null || countries.Count==0)return houses.GetValueOrDefault(index)??"";
        return (uint)index<(uint)countries.Count && Clean(countries[index]) is {} country
            ? aliases.GetValueOrDefault(country)??"" : "";
    }
    internal string Canonical(string name)
    {
        if(Clean(name) is not {} id || id.Equals("None",StringComparison.OrdinalIgnoreCase))return "";
        if(int.TryParse(id,out int index))return House(index);
        return aliases.GetValueOrDefault(id)??id;
    }
    internal int Owner(string house)
    {
        if(string.IsNullOrWhiteSpace(house))return GameWorld.NeutralOwner;
        return owners.GetValueOrDefault(Canonical(house),GameWorld.NeutralOwner);
    }

    internal CampaignOpening(GameWorld world,MapFile map,IniFile ini,Faction faction,IniSection? settings,
        IReadOnlyList<string>? countries=null,IniFile? editionRules=null)
    {
        this.world=world;this.map=map;this.ini=ini;this.settings=settings;this.faction=faction;
        this.countries=countries;
        this.editionRules=editionRules;
        if(settings?.ReadBool("MapSiteRules",true)??true)
            foreach(var section in ini.Sections)
                if(Field(section,"Verses") is {} values)
                    heads[section.Name]=WarheadRules.MissionVerses(section.Name,values);
        PlayerHouse=Field(ini.GetSection("Basic"),"Player")??"";
        if(ini.GetSection("Houses") is {} list)
            foreach(var (id,raw) in list.Values)
                if(int.TryParse(id,out int index) && Clean(raw) is {} name)
                {
                    houses[index]=name;
                    aliases[name]=name;
                    if(PlayerHouse.Length==0 && ini.GetSection(name)?.ReadBool("PlayerControl")==true)
                        PlayerHouse=name;
                }
        foreach(string name in houses.Values)
            if(Field(ini.GetSection(name),"Country") is {} country)aliases.TryAdd(country,name);
        PlayerHouse=Canonical(PlayerHouse);
        var allies=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string ally in Names(Field(ini.GetSection(PlayerHouse),"Allies")))allies.Add(Canonical(ally));
        var neutral=Names(Field(settings,"NeutralHouses")??"Neutral,Special,Civilian");
        foreach(string name in houses.Values)
        {
            var house=ini.GetSection(name);
            var country=Field(house,"Country")??name;
            int owner;
            if(name.Equals(PlayerHouse,StringComparison.OrdinalIgnoreCase))owner=Scenario.PlayerOwner;
            else if(neutral.Contains(name) || neutral.Contains(country))owner=GameWorld.NeutralOwner;
            else if(house?.ReadBool("PlayerControl")==true ||
                ((settings?.ReadBool("ShareAllies",true)??true) && allies.Contains(name)))owner=Scenario.PlayerOwner;
            else owner=Scenario.EnemyOwner;
            owners[name]=owner;
            if(owner==Scenario.EnemyOwner && Opponent.Length==0)Opponent=name;
        }
        if(PlayerHouse.Length>0)owners[PlayerHouse]=Scenario.PlayerOwner;
    }

    private static HashSet<string> Names(string? value)=>new((value??"").Split(',',
        StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries),StringComparer.OrdinalIgnoreCase);
    private int Setting(string key,int fallback,int min,int max)=>
        Math.Clamp(settings?.ReadInt(key,fallback)??fallback,min,max);
    private string Substitute(string key,string code)
    {
        if(Field(settings,key+"."+code) is {} replacement)return replacement;
        if(settings!=null)
            foreach(var (id,value) in settings.Values)
                if(id.EndsWith('*') && id.StartsWith(key+".",StringComparison.OrdinalIgnoreCase) &&
                    code.StartsWith(id[(key.Length+1)..^1],StringComparison.OrdinalIgnoreCase))
                    return Clean(value)??code;
        return code;
    }

    internal string? UnitType(string code)
    {
        string candidate=Substitute("Unit",code);
        if(OriginalUnits.Active?.Excluded(candidate)==true)return null;
        string type=MapScenario.EngineName(candidate);
        return renderable==null || renderable(type) ? type : null;
    }
    internal bool Placed(MapPlacement s)=>placed.Contains((s.X,s.Y,s.Type.ToUpperInvariant()));
    private static void ApplyHealth(IDamageable actor,int health)
    {
        if(health is <=0 or >=256)return;
        float ratio=1-health/256f;
        if(actor is Structure site)site.TakeDamage(site.MaxHp*ratio);
        if(actor is Unit unit)unit.TakeDamage(unit.MaxHp*ratio);
    }

    internal void Build()
    {
        if(built)return;
        built=true;
        world.PlayerFaction=faction;
        world.TrackOutcome=false;
        world.EnemyAi=null;
        new MineralMap(BattleRules.Active?.Row("NexMineralMap")).Restore(world,map);
        var house=ini.GetSection(PlayerHouse);
        int credits=house?.ReadInt("Credits",-1)??-1;
        if(credits>=0)
        {
            int balance=(int)Math.Min(int.MaxValue,(long)credits*Setting("CreditsMultiplier",100,1,100000));
            world.AddCredits(Scenario.PlayerOwner,balance-world.Credits,GameWorld.LedgerEntry.Opening);
        }
        if(settings?.ReadBool("MapTechLevel",true)??true)
            world.PlayerTechLevel=house?.ReadInt("TechLevel",0)??0;
        Read("Structures",6,5,(p,tag)=>Place(p.Type,p.Owner,p.X,p.Y,tag,p.Health));
    }

    internal Structure? Place(string code,string house,int x,int y,string tag="",int health=256,bool planned=false)
    {
        var item=new CampaignObject(this,house,code,tag,x+.5f,y+.5f){IsBuilding=true};
        if(!planned)objects.Add(item);
        if(!world.IsInside(x,y))return null;
        // Damageable scenery retains its map footprint without claiming land or production slots.
        if(!planned && ini.ReadString("Scenery",code)?.Split(',') is [var sx,var sy] &&
            int.TryParse(sx,out var w) && int.TryParse(sy,out var h) && w is >0 and <=64 && h is >0 and <=64)
        {
            int original=editionRules?.GetSection(code)?.ReadInt("Strength",0)??0;
            int strength=ini.GetSection(code)?.ReadInt("Strength",original)??original;
            if(strength>0)
            {
                var shape=new Structure(-1-Scenery.Count,code,item.Owner,x,y,w,h,strength);
                if(health==0)shape.TakeDamage(shape.MaxHp);else ApplyHealth(shape,health);
                Scenery.Add(shape);item.Scenery=shape;
                return null;
            }
        }
        // Never promote scenery, unknown houses or untagged civilians to combatants.
        // A named landmark may use a passive, selectable building on its actual side.
        string? landmark=item.Tag.Length==0 && !Referenced.Contains(code) ? null : Field(settings,"Landmark."+code);
        if(landmark==null && Interactive.Contains(item.Tag) && item.Owner<0)
            landmark=Field(settings,"InteractiveSite");
        if(item.Owner<0 && (landmark==null || !owners.ContainsKey(item.House)))return null;
        string source=landmark??Substitute("Site",code);
        string type=BattleRules.Active?.FindCode(source)?.Type??MapScenario.BuildingName(source);
        if(!BuildingCatalog.Contains(type) && Interactive.Contains(item.Tag) &&
           Field(settings,"InteractiveSite") is {} fallback)
        {
            landmark=fallback;
            type=BattleRules.Active?.FindCode(fallback)?.Type??MapScenario.BuildingName(fallback);
        }
        if(!BuildingCatalog.Contains(type))return null;
        if(item.Owner<0 && BattleRules.For(type)?.Primary!=null)return null;
        var def=BuildingCatalog.Get(type);
        bool compact=landmark!=null && settings?.ReadBool("CompactLandmarks",true)==true;
        var site=world.PlaceStructure(type,item.Owner,x,y,compact?1:def.Width,compact?1:def.Height,0);
        // Some authored footprints are narrower than the compatible actor.
        // Never relocate a tagged site or overwrite occupied terrain.
        if(site==null && (def.Width>1 || def.Height>1) && (settings?.ReadBool("CompactSites",true)??true))
            site=world.PlaceStructure(type,item.Owner,x,y,1,1,0);
        if(site==null)return null;
        if(settings?.ReadBool("MapSiteRules",true)??true)
        {
            var local=ini.GetSection(code);
            var original=editionRules?.GetSection(code);
            int strength=original?.ReadInt("Strength",0)??0;
            site.ConfigureMissionSite(local?.ReadInt("Strength",strength)??strength,
                Field(local,"Armor")??Field(original,"Armor"),heads);
        }
        ApplyHealth(site,health);
        if(planned)objects.Add(item);
        item.Structure=site;
        sites.Add(site,item);
        placed.Add((x,y,code.ToUpperInvariant()));
        return site;
    }

    private void Materialize(CampaignObject item,MapPlacement p,string type)
    {
        float speed=float.TryParse(Field(settings,"FallbackSpeed"),NumberStyles.Float,CultureInfo.InvariantCulture,
            out float s) && float.IsFinite(s) ? Math.Clamp(s,.1f,100f) : 1.6f;
        var unit=world.SpawnProfile(type,item.Owner,item.X,item.Y,speed);
        item.Unit=unit;
        troops.Add(unit,item);
        unit.CanRetreat=false;
        unit.SetBodyAngle(-MathF.PI/2-(p.Facing&255)*MathF.Tau/256);
        ApplyHealth(unit,p.Health);
    }
    internal void SpawnUnits(Func<string,bool> canRender)
    {
        if(unitsReady)return;
        unitsReady=true;
        renderable=canRender;
        void Spawn(MapPlacement p,string tag)
        {
            var item=new CampaignObject(this,p.Owner,p.Type,tag,p.X+.5f,p.Y+.5f);
            objects.Add(item);
            if(!world.IsInside(p.X,p.Y))return;
            if(item.Owner<0 && !Civilian(item.House,p.Type)){waiting[item]=p;return;}
            if(UnitType(p.Type) is {} type)Materialize(item,p,type);
        }
        Read("Units",7,5,Spawn);
        Read("Infantry",8,7,Spawn);
        Read("Aircraft",7,5,Spawn);
        world.Fog.Recompute(world,Scenario.PlayerOwner);
    }

    // The regular terrain parser omits tags and aircraft. Campaign INIs carry the
    // original cell coordinates; the infantry subcell is not a facing.
    private void Read(string section,int tagIndex,int facingIndex,Action<MapPlacement,string> apply)
    {
        if(ini.GetSection(section) is not {} row)return;
        foreach(var (id,raw) in row.Values)
        {
            var f=raw.Split(',',StringSplitOptions.TrimEntries);
            if(f.Length<5 || !int.TryParse(f[3],out int x) || !int.TryParse(f[4],out int y) ||
                f[0].Length==0 || f[1].Length==0)continue;
            string tag=ini.ReadString("ObjectTags",section+"."+id) ??
                (tagIndex<f.Length ? Clean(f[tagIndex])??"" : "");
            if(tag=="-")tag="";
            apply(new MapPlacement{Owner=f[0],Type=f[1],X=x,Y=y,
                Facing=facingIndex<f.Length && int.TryParse(f[facingIndex],out int angle)?angle:0,
                Health=int.TryParse(f[2],out int hp)?hp:256},tag);
        }
    }

    internal void Register(Unit unit,string house,string tag)=>
        Register(unit,house,tag,OriginalUnits.Active?.FindType(unit.ProfileType)?.Id??unit.ProfileType);
    internal void Register(Unit unit,string house,string tag,string code)
    {
        if(troops.TryGetValue(unit,out var known))
        {
            Transfer(known,house);
            known.Retag(tag);
            return;
        }
        var item=new CampaignObject(this,house,code,tag,unit.X,unit.Y){Unit=unit};
        objects.Add(item);
        troops.Add(unit,item);
    }
    internal void Register(Structure site,string house,string code)
    {
        if(sites.ContainsKey(site))return;
        var item=new CampaignObject(this,house,code,"",site.CenterX,site.CenterY){Structure=site,IsBuilding=true};
        objects.Add(item);
        sites.Add(site,item);
    }

    // With two active sides only a direct change in the player's relationships
    // is representable. Never change civilian or unknown houses implicitly.
    internal void Alliance(string source,string target,bool allied)
    {
        source=Canonical(source);
        target=Canonical(target);
        if(PlayerHouse.Length==0 || source==target)return;
        string other=source==PlayerHouse ? target : target==PlayerHouse ? source : "";
        if(!owners.TryGetValue(other,out int before) || before<0)return;
        int after=allied ? Scenario.PlayerOwner : Scenario.EnemyOwner;
        if(before==after)return;
        owners[other]=after;
        var moved=new HashSet<IDamageable>();
        foreach(var o in objects)
        {
            if(o.Dead || o.Owner!=before || o.House!=other)continue;
            Transfer(o,other);
            if(o.Unit is {} unit)moved.Add(unit);
            if(o.Structure is {} site)moved.Add(site);
        }
        if(Opponent==other || Opponent.Length==0)
        {
            Opponent="";
            foreach(var (name,side) in owners)
                if(side==Scenario.EnemyOwner){Opponent=name;break;}
        }
        foreach(var unit in world.Units)
            if(unit.Owner==after && unit.Target is {} victim && moved.Contains(victim))unit.Stop();
        world.Fog.Recompute(world,Scenario.PlayerOwner);
    }

    internal void Transfer(CampaignObject obj,string house)
    {
        house=Canonical(house);
        if(obj.Dead || !owners.TryGetValue(house,out int owner))return;
        if(owner<0 && obj.Spawned)return;
        if(obj.Owner!=owner)
        {
            if(obj.Unit is {} unit)world.TransferCampaignUnit(unit,owner);
            if(obj.Structure is {} site)
            {
                if(world.SelectedStructure==site)world.SelectStructure(null);
                world.TransferCampaignSite(site,owner);
            }
        }
        obj.ChangeHouse(house);
        if(owner>=0 && !obj.Spawned && waiting.TryGetValue(obj,out var p) &&
           settings?.ReadBool("SpawnOnTransfer",true)!=false && UnitType(p.Type) is {} type)
        {
            Materialize(obj,p,type);
            waiting.Remove(obj);
        }
    }
}
#endif
