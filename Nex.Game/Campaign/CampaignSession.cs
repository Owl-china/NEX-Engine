#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;
using static Nex.App.MediaRules;

namespace Nex.App;

/// <summary>Runtime state belongs to one world. The catalog contains only immutable source data.</summary>
internal sealed partial class CampaignSession
{
    private static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    private readonly GameWorld world;
    private readonly MapFile map;
    private readonly IniFile data,settings;
    private readonly IniSection? options;
    private readonly Dictionary<string,string[]> types=new(Names);
    private readonly Dictionary<string,List<(int X,int Y)>> cells=new(Names);
    private readonly Dictionary<Unit,CampaignObject> units=new();
    private readonly Dictionary<Structure,CampaignObject> sites=new();
    private readonly Dictionary<CampaignObject,float> hp=new();
    private readonly HashSet<CampaignObject> departed=new(),built=new(),damaged=new(),spied=new();
    private readonly Dictionary<CampaignObject,(int X,int Y)> lastCells=new();
    private readonly HashSet<Structure> pendingInfiltration=new();
    private readonly Dictionary<string,HashSet<int>> crossed=new(Names);
    private readonly HashSet<CampaignObject> captured=new();
    private bool IsAny(int index)=>index==(settings.GetSection("CampaignTriggers")?.ReadInt("AnyHouse",-1)??-1);
    private readonly HashSet<Unit> active=new();
    private readonly HashSet<Structure> standing=new();
    private readonly HashSet<string> existed=new(Names);
    private readonly Dictionary<CampaignObject,string> owners=new();
    private readonly HashSet<(string House,string Code)> justLost=new();
    private readonly Dictionary<string,int> power=new(Names);
    private readonly List<CampaignObject> openingObjects=new();
    private readonly Dictionary<string,List<CampaignObject>> tags=new(Names);
    private readonly Dictionary<int,HashSet<string>> occupancy=new();
    private readonly HashSet<string> unsupported=new();
    private readonly HashSet<Structure> construction=new();
    private readonly float interval;
    private float nextPoll;
    private int registered;
    private bool started;
    private CampaignTeams? teams;
    private readonly Dictionary<Unit,string> models=new();
    internal string? Model(Unit actor)=>models.GetValueOrDefault(actor);
    internal readonly CampaignMission Mission;
    internal readonly CampaignOpening Opening;
    internal readonly CampaignTriggers Triggers;
    internal Action<CampaignAction>? Present;
    internal Action<int,int>? Center;
    internal int FailedTeams {get;private set;}
    internal IReadOnlyDictionary<string,int>? TeamIssues=>teams?.Issues;
    internal int SkippedMembers=>teams?.SkippedMembers??0;
    internal int UnhandledOrders=>teams?.UnhandledOrders??0;
    internal IReadOnlyCollection<string> Unsupported=>unsupported;
    internal bool Locked=>world.MatchSeconds<lockedUntil;
    internal float PausedFor {get;set;}
    internal float lockedUntil;
    internal static IniFile Settings()
    {
        try{return IniFile.ParseText(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","CampaignPlay.ini")));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return IniFile.ParseText("");}
    }

    internal CampaignSession(GameWorld world,MapFile map,CampaignMission mission,IniFile settings,
        Faction faction,AiDifficulty difficulty)
    {
        this.world=world;this.map=map;this.settings=settings;
        world.CampaignActive=true;
        data=mission.ReadScenario();
        Mission=mission with {Voices=mission.Edition.Voices.ForMap(data,mission.Scenario)};
        options=settings.GetSection("CampaignPlay");
        interval=Option("PollMilliseconds",100,10,1000)*.001f;
        if(options?.ReadBool("UseLocalSize",true)==true &&
            data.ReadString("Map","LocalSize")?.Split(',') is [var x0,var y0,var width,var height] &&
            int.TryParse(x0,out int left) && int.TryParse(y0,out int top) &&
            int.TryParse(width,out int w) && int.TryParse(height,out int h))SetView(left,top,w,h);
        var rules=mission.Edition.Rules.Value;
        foreach(string key in new[]{"Countries","BuildingTypes","VehicleTypes","InfantryTypes","AircraftTypes","SuperWeaponTypes","Animations"})
        {
            var rows=new List<string>();
            foreach(var src in new[]{rules,data})
                if(src.GetSection(key) is {} section)
                    foreach(var value in section.Values.Values)
                        if(Clean(value) is {} id)rows.Add(id);
            types[key]=rows.Distinct(Names).ToArray();
        }
        Opening=new(world,map,data,faction,settings.GetSection("CampaignOpening"),types["Countries"],rules);
        var teamRules=settings.GetSection("CampaignTeams");
        if(teamRules?.ReadBool("CivilianTeams")==true && Field(teamRules,"CivilianProfiles") is {} allowed)
            Opening.CivilianProfiles.UnionWith(allowed.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries));
        world.CampaignNeutralCeaseFire=teamRules?.ReadBool("NeutralCeaseFire",true)??true;
        if(world.CampaignNeutralCeaseFire && teamRules?.ReadBool("CivilianTeams")==true &&
            Field(teamRules,"NeutralEscorts") is {} escorts)
            Opening.CivilianProfiles.UnionWith(escorts.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries));
        world.CampaignInfiltrated=site=>pendingInfiltration.Add(site);
        Triggers=new(data,(int)difficulty,settings.GetSection("CampaignTriggers"));
        foreach(var t in Triggers.Items)
        {
            if(t.Allowed && t.Tag.Length>0 && Array.Exists(t.Events,e=>e.Kind is 1 or 2 or 6 or 7 or 29 or 39 or 40 or 41 or 42 or 43 or 44 or 48))
                Opening.Interactive.Add(t.Tag);
        }
        foreach(var t in Triggers.Items)
            foreach(var e in t.Events)
                if((e.Kind switch{32 or 57=>Type(e.Kind,e.Number),60 or 61=>e.Extra,_=>null}) is {} code)
                    Opening.Referenced.Add(code);
        if(data.GetSection("CellTags") is {} attached)
        foreach(var (coord,value) in attached.Values)
        {
            if(!int.TryParse(coord,out int pos) || pos<0 || Clean(value) is not {} tag)continue;
            if(!cells.TryGetValue(tag,out var list))cells[tag]=list=new();
            list.Add((pos%1000,pos/1000));
        }
        foreach(var t in Triggers.Items)
            if(t.Allowed && Array.Exists(t.Events,e=>e.Kind==31) && cells.ContainsKey(t.Tag))bridges[t.Tag]=0;
        if(bridges.Count>0 || data.GetSection("Scenery")!=null)world.CampaignImpact=Impact;
        world.CampaignAttacked=Attacked;
    }

    internal void CollectArt(HashSet<string> wanted)
    {
        CollectSupplyArt(wanted);
        foreach(var key in new[]{"TruckEmpty","TruckLoaded"})
            if(Field(settings.GetSection("CampaignTeams"),key) is {} code && Opening.UnitType(code) is {} model)wanted.Add(model);
        foreach(var actor in new[]{"Units","Infantry","Aircraft"})
            if(data.GetSection(actor) is {} row)
                foreach(var entry in row.Values.Values)Include(entry);
        if(data.GetSection("TaskForces") is {} forces)
            foreach(var id in forces.Values.Values)
                if(data.GetSection(id) is {} row)
                    foreach(var (key,value) in row.Values)if(int.TryParse(key,out _))Include(value);
        void Include(string value)
        {
            if(value.Split(',',StringSplitOptions.TrimEntries) is [_,var code,..] &&
                Opening.UnitType(code) is {} type)wanted.Add(type);
        }
    }

    internal void Start(Func<string,bool> canRender)
    {
        if(started)return;
        started=true;
        Opening.SpawnUnits(canRender);
        openingObjects.AddRange(Opening.Objects);
        IndexNew();
        teams=new CampaignTeams(world,map,data,settings,Opening.Owner,canRender,Signal,
            (unit,house,tag,code)=>{Opening.Register(unit,house,tag,code);IndexNew();},Opening.UnitType,
            u=>units.GetValueOrDefault(u)?.House,
            u=>{if(units.TryGetValue(u,out var obj))departed.Add(obj);world.WithdrawCampaignUnit(u);},Opening.Canonical)
        {
            BuildingCode=n=>Type(19,n),OriginalBuilding=s=>sites.GetValueOrDefault(s)?.Code,
            Locked=()=>Locked,BaseCenter=house=>bases.GetValueOrDefault(house),
            OriginalUnit=u=>units.GetValueOrDefault(u)?.Code,
            Civilian=Opening.Civilian,
            ChangeModel=(u,model)=>{if(Opening.UnitType(model) is {} type)models[u]=type;},
            Flash=(unit,frames)=>highlights.Add((unit,world.MatchSeconds+Frames(frames))),
            Center=(x,y)=>Center?.Invoke(x,y),
            Media=(speech,index)=>
            {
                if(Mission.Edition.Voices.Indexed(speech,index) is {} id)
                    Present?.Invoke(new(speech?21:19,speech?7:6,id,0,0,0,0,0,"A"));
                else unsupported.Add((speech?"Speech:":"Sound:")+index);
            }
        };
        Tick(0);
    }
    private int Option(string key,int fallback,int min,int max)=>Math.Clamp(options?.ReadInt(key,fallback)??fallback,min,max);
    private static float Health(CampaignObject obj)=>obj.Unit?.Hp??obj.Structure?.Hp??obj.Scenery?.Hp??0;
    private static bool Matches(string a,string b)=>Names.Equals(a,b);
    private bool Live(CampaignObject o)=>!o.Dead&&!departed.Contains(o);
    private void IndexNew()
    {
        while(registered<Opening.Objects.Count)
        {
            var o=Opening.Objects[registered++];
            if(o.Unit is {} u)units[u]=o;
            if(o.Structure is {} s)sites[s]=o;
            hp[o]=Health(o);
            if(o.IsBuilding)owners[o]=o.House;
            existed.Add(o.Code);
        }
    }
    private void Observe()
    {
        active.Clear();standing.Clear();damaged.Clear();
        justLost.Clear();power.Clear();built.Clear();captured.Clear();
        foreach(var set in crossed.Values)set.Clear();
        foreach(var set in tags.Values)set.Clear();
        foreach(var set in occupancy.Values)set.Clear();
        foreach(var u in world.Units)
        {
            active.Add(u);
            if(units.ContainsKey(u) || u.Owner<0 || u.IsDead)continue;
            Opening.Register(u,u.Owner==Scenario.PlayerOwner ? Opening.PlayerHouse:Opening.Opponent,"");
            IndexNew();
            if(units.TryGetValue(u,out var actor))built.Add(actor);
        }
        foreach(var s in world.Structures)
        {
            standing.Add(s);
            if(!sites.ContainsKey(s) && s.Owner>=0 && !s.IsDead)
            {
                Opening.Register(s,s.Owner==Scenario.PlayerOwner ? Opening.PlayerHouse:Opening.Opponent,
                    BattleRules.For(s.Type)?.Id??s.Type);
                IndexNew();construction.Add(s);
            }
            if(!s.IsUnderConstruction && construction.Remove(s) && sites.TryGetValue(s,out var site))built.Add(site);
        }
        foreach(var o in Opening.Objects)
        {
            if(o.IsBuilding)
            {
                if(owners.TryGetValue(o,out var previous) && !Matches(o.House,previous))
                {
                    justLost.Add((previous.ToUpperInvariant(),o.Code.ToUpperInvariant()));
                    owners[o]=o.House;
                    captured.Add(o);
                }
                if(Live(o) && o.Structure?.IsUnderConstruction!=true)
                {
                    int supply=Mission.Edition.Rules.Value.GetSection(o.Code)?.ReadInt("Power",0)??0;
                    power[o.House]=power.GetValueOrDefault(o.House)+(data.GetSection(o.Code)?.ReadInt("Power",supply)??supply);
                }
            }
            if(o.Tag.Length!=0)
            {
                if(!tags.TryGetValue(o.Tag,out var group))tags.Add(o.Tag,group=new());
                group.Add(o);
            }
            if(!o.Spawned && o.Scenery==null)continue;
            if(o.Unit is {} spawned && units.TryAdd(spawned,o))hp[o]=Health(o);
            if(o.Unit is {} unit && !active.Contains(unit) && !unit.IsLoaded ||
                o.Structure is {} site && !standing.Contains(site))departed.Add(o);
            if(hp.TryGetValue(o,out float previousHp) && Health(o)<previousHp)damaged.Add(o);
            hp[o]=Health(o);
            if(!Live(o) || o.Unit is not {IsLoaded:false} actor)continue;
            int x=(int)o.X,y=(int)o.Y,pos=y*1000+x;
            if(lastCells.TryGetValue(o,out var last) && (last.X!=x || last.Y!=y))
            {
                if(!crossed.TryGetValue(o.House,out var axes))crossed[o.House]=axes=new();
                for(int i=Math.Min(x,last.X)+1;i<=Math.Max(x,last.X);i++)axes.Add(x>last.X?i:i-1);
                for(int i=Math.Min(y,last.Y)+1;i<=Math.Max(y,last.Y);i++)axes.Add(~(y>last.Y?i:i-1));
            }
            lastCells[o]=(x,y);
            if(!occupancy.TryGetValue(pos,out var houses))occupancy[pos]=houses=new(Names);
            houses.Add(o.House);
            if(!actor.IsAirborne)houses.Add("ground:"+o.House);
        }
    }
    private void Signal(int id,int value)
    {
        if(id is 28 or 29)Triggers.SetGlobal(value,id==28);
        if(id is 56 or 57)Triggers.SetLocal(value,id==56);
    }

    internal void Tick(float dt)
    {
        if(!started || world.Outcome!=SkirmishOutcome.Ongoing)return;
        teams!.Update(dt);
        if(world.MatchSeconds+0.0001f<nextPoll)return;
        nextPoll=world.MatchSeconds+interval;
        highlights.RemoveAll(h=>h.Until<=world.MatchSeconds);
        UpdateSupplies();
        UpdateMapEffects();
        UpdateBasePlans();
        Observe();
        foreach(var site in pendingInfiltration)
            if(sites.TryGetValue(site,out var obj))spied.Add(obj);
        pendingInfiltration.Clear();
        Triggers.Tick(world.MatchSeconds,Test,Apply);
        spied.Clear();
        attackers.Clear();
        brokenNow.Clear();
        IndexNew();
    }

    private string? Type(int kind,int index)
    {
        string table=kind switch{20=>"VehicleTypes",21=>"InfantryTypes",22=>"AircraftTypes",_=>"BuildingTypes"};
        if(Field(settings.GetSection(Mission.Scenario+"."+table),index.ToString()) is {} alias)return alias;
        return (uint)index<(uint)types[table].Length?types[table][index]:null;
    }
    private bool Entered(CampaignTrigger t,string house,int kind,bool any)
    {
        if(!any && house.Length==0)return false;
        if(cells.TryGetValue(t.Tag,out var refs))
        foreach(var (x,y) in refs)
        {
            if(kind is 25 or 26)
            {
                int axis=kind==25?~y:x;
                if(any?crossed.Values.Any(v=>v.Contains(axis)):
                    crossed.TryGetValue(house,out var axes) && axes.Contains(axis))return true;
            }
            else if(occupancy.TryGetValue(y*1000+x,out var found) &&
                (any?(kind==59 || found.Any(s=>s.StartsWith("ground:",StringComparison.Ordinal))):
                found.Contains(kind==59?house:"ground:"+house)))return true;
        }
        if(tags.TryGetValue(t.Tag,out var group))
            foreach(var obj in group)
                if(obj.Structure is {} site && Live(obj) && (any || Matches(obj.House,house)) &&
                    (captured.Contains(obj) || world.GarrisonSize(site)>0))return true;
        return false;
    }
    private bool Attached(CampaignTrigger t,int kind,int number)
    {
        if(!tags.TryGetValue(t.Tag,out var list) || list.Count==0)return false;
        bool every=t.Mode==1;
        foreach(var o in list)
        {
            float max=o.Unit?.MaxHp??o.Structure?.MaxHp??o.Scenery?.MaxHp??0;
            bool ok=kind switch
            {
                2=>spied.Contains(o),
                4=>Live(o)&&world.Fog.IsVisible(o.X,o.Y),
                6 or 41=>damaged.Contains(o),
                7 or 29 or 48=>o.Dead,
                33=>o.Unit is {} u && world.SelectedUnits.Contains(u),
                39 or 42=>max>0 && Health(o)<=max*.5f,
                40 or 43=>max>0 && Health(o)<=max*.25f,
                44=>damaged.Contains(o) && attackers.TryGetValue(o,out var sources) &&
                    (IsAny(number) || sources.Contains(Opening.House(number))),
                _=>false
            };
            if(ok!=every)return ok;
        }
        return every;
    }
    private bool Test(CampaignTrigger t,CampaignEvent e)
    {
        int n=e.Number;
        string target=Opening.House(n),house=Opening.Canonical(t.House);
        int owner=Opening.Owner(house);
        switch(e.Kind)
        {
            case 1:case 25:case 26:case 59:return Entered(t,target,e.Kind,IsAny(n));
            case 31:return brokenNow.Contains(t.Tag);
            case 2:case 4:case 6:case 7:case 29:case 33:case 39:case 40:case 41:case 42:case 43:case 44:case 48:
                return Attached(t,e.Kind,n);
            case 5:return Opening.Objects.Any(o=>Matches(o.House,target)&&Live(o)&&world.Fog.IsVisible(o.X,o.Y));
            case 9:case 10:case 11:case 55:case 56:
                if(target.Length==0)return false;
                bool known=false;
                foreach(var o in Opening.Objects)
                {
                    if(!o.Spawned || (e.Kind switch
                    {
                        9=>o.Unit==null,10=>o.Structure==null,55=>o.Unit?.IsNaval!=true,
                        56=>o.Unit is not {IsNaval:false,IsAircraft:false},_=>false
                    }))continue;
                    if(Matches(o.OriginalHouse,target))known=true;
                    if(Live(o)&&Matches(o.House,target))return false;
                }
                return known;
            case 15:case 16:return Opening.Objects.Count(o=>o.Dead && Matches(o.OriginalHouse,house) &&
                (e.Kind==15?o.Structure!=null:o.Unit!=null))>=n;
            case 17:
                bool Factory(CampaignObject o)=>o.Structure is {} site && Matches(o.OriginalHouse,house) &&
                    BuildingCatalog.FactoryKind(site.Type) is BuildingCatalog.Barracks or BuildingCatalog.WarFactory or
                        BuildingCatalog.NavalYard or BuildingCatalog.Airfield;
                return Opening.Objects.Any(Factory) && !Opening.Objects.Any(o=>Factory(o)&&Live(o)&&Matches(o.House,house));
            case 19:case 20:case 21:case 22:
                return Type(e.Kind,n) is {} made && built.Any(o=>Matches(o.Code,made)&&Matches(o.House,house));
            case 30:case 58:
                int side=Opening.Owner(target);
                bool powered=options?.ReadBool("HousePower",true)==false?world.HasPower(side):power.GetValueOrDefault(target)>=0;
                return side>=0 && powered==(e.Kind==58);
            case 32:case 57:
                if(Type(e.Kind,n) is not {} code || house.Length==0)return false;
                if(e.Kind==57 && justLost.Contains((house.ToUpperInvariant(),code.ToUpperInvariant())))return false;
                bool exists=Opening.Objects.Any(o=>Live(o)&&Matches(o.House,house)&&Matches(o.Code,code));
                return exists==(e.Kind==32);
            case 52:return owner>=0 && world.CreditsFor(owner)<=n;
            case 60:return Opening.Objects.Count(o=>Live(o)&&Matches(o.Code,e.Extra))>=n;
            case 61:return existed.Contains(e.Extra) && !Opening.Objects.Any(o=>Live(o)&&Matches(o.Code,e.Extra));
            default:unsupported.Add("E"+e.Kind);return false;
        }
    }
}
#endif
