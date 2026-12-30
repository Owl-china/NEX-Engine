#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;
using static Nex.App.MediaRules;

namespace Nex.App;

/// <summary>Scenario-local teams. The world owns every actor, its movement and weapon simulation.</summary>
internal sealed class CampaignTeams
{
    private static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    private readonly GameWorld world;
    private readonly MapFile map;
    private readonly IniFile scenario,settings;
    private readonly Func<string,int> owner;
    private readonly Func<string,bool> canRender;
    private readonly Action<int,int>? signal;
    private readonly Action<Unit,string,string,string>? register;
    private readonly Func<string,string?>? resolve;
    private readonly Func<Unit,string?>? country;
    private readonly Action<Unit>? withdraw;
    private readonly Func<string,string>? canonical;
    internal Func<int,string?>? BuildingCode;
    internal Func<Structure,string?>? OriginalBuilding;
    internal Func<bool>? Locked;
    internal Func<string,MapWaypoint?>? BaseCenter;
    internal Action<Unit,int>? Flash;
    internal Action<int,int>? Center;
    internal Action<bool,int>? Media;
    internal Func<string,string,bool>? Civilian;
    internal Action<Unit,string>? ChangeModel;
    internal Func<Unit,string?>? OriginalUnit;
    private readonly Dictionary<string,(int? Air,int? Infantry)> ratios=new(Names);
    public void SetRatio(string house,bool aircraft,int percent)
    {
        int ratio=Math.Clamp(percent,0,100);
        var old=ratios.GetValueOrDefault(house);
        ratios[house]=aircraft?(ratio,old.Infantry):(old.Air,ratio);
    }
    private bool FitsRatio(string house,List<Unit> group)
    {
        if(!ratios.TryGetValue(house,out var ratio))return true;
        bool air=group[0].IsAircraft,infantry=!air && !group[0].IsVehicle;
        int? limit=air?ratio.Air:infantry?ratio.Infantry:null;
        if(limit==null)return true;
        int total=0,matching=0;
        foreach(var s in active)
        {
            if(s.Released || s.Members.Count==0 || !Names.Equals(country?.Invoke(s.Members[0]),house))continue;
            var u=s.Members[0];total++;
            if(air?u.IsAircraft:!u.IsAircraft&&!u.IsVehicle)matching++;
        }
        return matching*100<limit.Value*(total+1);
    }
    private readonly RuleRow options;
    private readonly HashSet<string> defined=new(Names),automatic=new(Names);
    private readonly HashSet<string> exited=new(Names),completed=new(Names),destroyed=new(Names);
    private readonly HashSet<Unit> busy=new();
    private readonly List<Squad> active=new();
    private readonly Dictionary<string,Order[]> programs=new(Names);
    private readonly float tick,timeout,guardRadius,arrival;
    private float elapsed,nextAuto;
    internal readonly Dictionary<string,int> Issues=new(Names);
    private bool Report(string kind,string id,int n=1)
    {
        var key=kind+":"+id;
        Issues[key]=Issues.GetValueOrDefault(key)+n;
        return false;
    }
    public int SkippedMembers { get; private set; }
    public int UnhandledOrders { get; private set; }
    public bool Completed(string teamId)=>completed.Contains(teamId);
    public bool Destroyed(string teamId)=>destroyed.Contains(teamId);
    public bool Exited(string teamId)=>exited.Contains(teamId);
    internal IEnumerable<Unit> Members(string teamId)=>active.Where(t=>Names.Equals(t.Id,teamId))
        .SelectMany(t=>t.Members).Where(u=>!u.IsDead && !u.IsLoaded);

    private readonly record struct Order(string Command,int Argument);
    private sealed class Squad(string id,List<Unit> members,Order[] orders)
    {
        public string Id=id;
        public readonly List<Unit> Members=members;
        public Order[] Program=orders;
        public int Index;
        public float Wait;
        public bool Issued,Released;
        public IDamageable? Target;
        public (float X,float Y)? Destination;
        public void Next(int? index=null)
        {
            Issued=false; Wait=0; Target=null; Destination=null; Index=index??(Index+1);
        }
    }

    public CampaignTeams(GameWorld world,MapFile map,IniFile scenario,IniFile settings,
        Func<string,int> owner,Func<string,bool> canRender,Action<int,int>? signal=null,
        Action<Unit,string,string,string>? register=null,Func<string,string?>? resolve=null,
        Func<Unit,string?>? country=null,Action<Unit>? withdraw=null,Func<string,string>? canonical=null)
    {
        this.world=world; this.map=map; this.scenario=scenario; this.settings=settings;
        this.owner=owner; this.canRender=canRender; this.signal=signal; this.register=register;
        this.resolve=resolve; this.country=country; this.withdraw=withdraw; this.canonical=canonical;
        options=new(settings.GetSection("CampaignTeams")?.Values??new Dictionary<string,string>());
        tick=options.Value("StepSeconds",.1f,.01f,1);
        timeout=options.Value("TransitLimitSeconds",90,.1f,600);
        guardRadius=options.Value("GuardRadius",6,0,128);
        arrival=options.Value("ArrivalRadius",2,.5f,16);
        if(scenario.GetSection("TeamTypes") is {} types)
            foreach(string raw in types.Values.Values)if(Clean(raw) is {} id)defined.Add(id);
        foreach(var section in scenario.Sections)
            if(section.Values.ContainsKey("TaskForce") && section.Values.ContainsKey("Script") &&
                section.Values.ContainsKey("House"))defined.Add(section.Name);
    }

    private string? House(IniSection? team)=>Field(team,"House") is {} value ? canonical?.Invoke(value)??value : null;

    public static int Waypoint(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return -1;
        var letters=value.AsSpan().Trim();
        if(int.TryParse(letters,NumberStyles.None,CultureInfo.InvariantCulture,out int n))return n;
        long number=0;
        foreach(char c in letters)
        {
            int digit=char.ToUpperInvariant(c)-'A'+1;
            if(digit is <1 or >26)return -1;
            number=number*26+digit;
            if(number>int.MaxValue)return -1;
        }
        return (int)number-1;
    }
    private MapWaypoint? Point(int id)=>map.Waypoints.GetValueOrDefault(id);
    private static string Key(int n)=>n.ToString(CultureInfo.InvariantCulture);
    private string? Code(string section,int id)=>Field(settings.GetSection(section),Key(id));
    private static IEnumerable<KeyValuePair<string,string>> Rows(IniSection s)=>s.Values
        .Where(p=>int.TryParse(p.Key,out int n)&&n>=0).OrderBy(p=>int.Parse(p.Key,CultureInfo.InvariantCulture));

    private Order[] Orders(string? id)
    {
        if(id==null || scenario.GetSection(id) is not {} source)return [];
        if(programs.TryGetValue(id,out var found))return found;
        var result=new List<Order>();
        foreach(var row in Rows(source))
        {
            var p=Clean(row.Value)?.Split(',',StringSplitOptions.TrimEntries);
            if(p is not {Length:>=2} || !int.TryParse(p[0],out int key) || !int.TryParse(p[1],out int arg))
                result.Add(new("",0));
            else result.Add(new(Code("CampaignScripts",key)??"",arg));
        }
        return programs[id]=result.ToArray();
    }

    public void StartAutomatic(string? house=null)
    {
        foreach(string id in defined)
        {
            var team=scenario.GetSection(id);
            if(team?.ReadBool("Autocreate")==true && (house==null||Names.Equals(canonical?.Invoke(house)??house,House(team))))
                automatic.Add(id);
        }
        nextAuto=0;
    }
    public void StopAutomatic(string? house=null)
    {
        if(house==null)automatic.Clear();
        else automatic.RemoveWhere(id=>Names.Equals(canonical?.Invoke(house)??house,House(scenario.GetSection(id))));
    }

    // Recruitment cannot manufacture absent units. Reinforcements alone may create a new profile.
    public bool Execute(int kind,string teamId,string waypoint)
    {
        string? mode=Code("CampaignTeamActions",kind);
        if(mode=="Disband")
        {
            for(int i=active.Count-1;i>=0;i--)
                if(Names.Equals(active[i].Id,teamId)){Release(active[i]);active.RemoveAt(i);}
            return defined.Contains(teamId);
        }
        if(mode is not ("Recruit" or "Reinforce" or "AtWaypoint" or "Chrono"))return false;
        return Create(teamId,mode,waypoint);
    }

    private bool Create(string id,string mode,string waypoint,bool auto=false)
    {
        if(!defined.Contains(id) || scenario.GetSection(id) is not {} team ||
            Field(team,"TaskForce") is not {} forceId || scenario.GetSection(forceId) is not {} force ||
            House(team) is not {} house)return Report("Definition",id);
        int side=owner(house);
        if(side<0 && Civilian==null)return Report("House",house);
        var origin=Point(Waypoint(mode is "AtWaypoint" or "Chrono"?waypoint:Field(team,"Waypoint")));
        bool recruit=mode=="Recruit";
        if(!recruit && origin==null)return Report("Origin",id);
        string tag=Field(team,"Tag")??"";
        var members=new List<Unit>();
        var program=Orders(Field(team,"Script"));
        bool preloaded=program.FirstOrDefault(op=>op.Command is "Load" or "Unload").Command=="Unload";
        bool atSea=options.Has("BoardAtSea",true) && !program.Any(o=>o.Command=="Load") &&
            origin!=null && world.IsInside(origin.X,origin.Y) && world.TerrainAt(origin.X,origin.Y)==TerrainType.Water;
        bool embark=!recruit && options.Has("EmbarkAtOrigin",true) && (preloaded || atSea || team.ReadBool("UseTransportOrigin"));
        var passengers=new List<(string Code,string Type)>();
        int remaining=options.Int("MemberLimit",128,1,512);
        var occupied=new HashSet<(int,int)>();
        if(!recruit)foreach(var actor in world.Units)
            if(!actor.IsDead&&!actor.IsLoaded)occupied.Add(((int)actor.X,(int)actor.Y));
        foreach(var row in Rows(force))
        {
            var p=Clean(row.Value)?.Split(',',StringSplitOptions.TrimEntries);
            if(p is not {Length:>=2} || !int.TryParse(p[0],out int count) || count<=0)continue;
            count=Math.Min(remaining,count);
            remaining-=count;
            string code=p[1];
            if(side<0 && Civilian?.Invoke(house,code)!=true){Report("House",house);continue;}
            string? type=resolve!=null ? resolve(code) :
                OriginalUnits.Active?.Excluded(code)==true ? null : MapScenario.EngineName(code);
            if(type==null || !canRender(type)){Report("Profile",code,count);SkippedMembers+=count;continue;}
            for(int i=0;i<count;i++)
            {
                Unit? actor;
                if(recruit)
                {
                    actor=world.Units.Where(u=>u.Owner==side && !u.IsDead && !u.IsLoaded && !busy.Contains(u) &&
                        !members.Contains(u) && Names.Equals(u.ProfileType,type) &&
                        (OriginalUnit?.Invoke(u) is not {} original || Names.Equals(original,code) || Names.Equals(original,type)) &&
                        (country?.Invoke(u) is not {} current || Names.Equals(current,house)))
                        .MinBy(u=>origin==null ? 0 : Distance(u,origin.X+.5f,origin.Y+.5f));
                    if(actor==null)break;
                }
                else
                {
                    if(Placement(type,origin!,occupied) is not {} pos)
                    {
                        if(embark && options.Has("BoardAtSea",true))passengers.Add((code,type));
                        else {Report("Placement",code);SkippedMembers++;}
                        continue;
                    }
                    occupied.Add(pos);
                    actor=world.SpawnProfile(type,side,pos.X+.5f,pos.Y+.5f,options.Value("FallbackSpeed",1.6f,.1f,30));
                    actor.CanRetreat=false;
                    if(options.Has("MapPassengers",true) && scenario.GetSection(code)?.ReadInt("Passengers",-1) is >=0 and int capacity)
                        actor.ConfigureTransport(actor.IsNaval,Math.Min(capacity,512));
                }
                members.Add(actor);
                if(!recruit)register?.Invoke(actor,house,tag,code);
            }
            if(remaining==0)break;
        }
        if(members.Count==0)
        {
            foreach(var p in passengers){Report("Placement",p.Code);SkippedMembers++;}
            return auto?false:Report(recruit?"Recruit":"Spawn",id);
        }
        if(auto && !FitsRatio(house,members))return false;
        if(recruit && tag.Length>0)
            foreach(var actor in members)register?.Invoke(actor,house,tag,actor.ProfileType);
        if(embark)
        {
            var transportOrigin=team.ReadBool("UseTransportOrigin") ? Point(Waypoint(Field(team,"TransportWaypoint"))) : null;
            foreach(var transport in members.Where(u=>u.CargoCapacity>0))
            {
                if(transportOrigin!=null && mode=="Reinforce" && Placement(transport.ProfileType,transportOrigin,occupied) is {} cell)
                {
                    transport.TeleportTo(cell.X+.5f,cell.Y+.5f);
                    occupied.Add(cell);
                }
                foreach(var actor in members)
                {
                    if(actor.CargoCapacity>0 || !transport.CanCarry(actor))continue;
                    transport.Cargo.Add(actor);actor.EnterTransport(transport);
                }
                transport.RefreshIfvMode();
            }
            foreach(var passenger in passengers)
            {
                var actor=world.SpawnProfile(passenger.Type,side,origin!.X+.5f,origin.Y+.5f,options.Value("FallbackSpeed",1.6f,.1f,30));
                var transport=members.FirstOrDefault(u=>u.CargoCapacity>0 && !u.IsLoaded && u.CanCarry(actor));
                if(transport==null)
                {
                    world.WithdrawCampaignUnit(actor);Report("Capacity",passenger.Code);SkippedMembers++;continue;
                }
                actor.CanRetreat=false;
                transport.Cargo.Add(actor);actor.EnterTransport(transport);transport.RefreshIfvMode();
                members.Add(actor);
                register?.Invoke(actor,house,tag,passenger.Code);
            }
        }
        var squad=new Squad(id,members,program);
        // Retain old members for destruction events, without counting a recruited unit twice.
        if(recruit)
        {
            foreach(var old in active)
                if(old.Released && Names.Equals(old.Id,id))old.Members.RemoveAll(members.Contains);
            active.RemoveAll(old=>old.Released && old.Members.Count==0);
        }
        active.Add(squad); busy.UnionWith(members);
        completed.Remove(id);destroyed.Remove(id);exited.Remove(id);
        return true;
    }

    private (int X,int Y)? Placement(string type,MapWaypoint point,HashSet<(int,int)> occupied)
    {
        var rules=UnitRules.Get(type);
        bool floating=rules?.Hover==true || InfantryRules.Get(type)?.Hover==true;
        bool naval=rules?.Naval==true;
        bool crush=UnitCatalog.CrushesDecorations(type);
        int max=options.Int("PlacementRadius",12,0,48);
        for(int r=0;r<=max;r++)
        for(int y=point.Y-r;y<=point.Y+r;y++)
        for(int x=point.X-r;x<=point.X+r;x++)
        {
            if(Math.Abs(y-point.Y)!=r && Math.Abs(x-point.X)!=r)continue;
            if(!world.IsInside(x,y) || occupied.Contains((x,y)))continue;
            if(rules?.Aircraft==true || world.IsPassable(x,y,crush,floating,naval))return (x,y);
        }
        return null;
    }

    private void Release(Squad team)
    {
        if(team.Released)return;
        foreach(var u in team.Members)busy.Remove(u);
        team.Released=true;
    }

    public void Update(float elapsedSeconds)
    {
        if(!(elapsedSeconds>0) || !float.IsFinite(elapsedSeconds))return;
        elapsed+=elapsedSeconds;
        if(elapsed<tick)return;
        float dt=elapsed; elapsed=0;
        if(automatic.Count>0 && (nextAuto-=dt)<=0)
        {
            nextAuto=options.Value("AutoIntervalSeconds",8,.1f,3600);
            int slots=options.Int("AutoTeamLimit",64,1,1024)-active.Count(t=>!t.Released);
            foreach(string id in automatic)
            {
                if(slots<=0)break;
                if(active.Count(t=>Names.Equals(t.Id,id)&&!t.Released)<(scenario.GetSection(id)?.ReadInt("Max",1)??1)
                    && Create(id,"Recruit","",true))slots--;
            }
        }
        for(int i=active.Count-1;i>=0;i--)
        {
            var s=active[i];
            for(int j=s.Members.Count-1;j>=0;j--)
                if(s.Members[j].IsDead)
                {
                    if(!s.Released)busy.Remove(s.Members[j]);
                    s.Members.RemoveAt(j);
                }
            if(s.Members.Count==0)
            {
                active.RemoveAt(i);
                if(!exited.Contains(s.Id)&&!active.Any(t=>Names.Equals(t.Id,s.Id)))destroyed.Add(s.Id);
                continue;
            }
            if(s.Released)continue;
            if(s.Index<s.Program.Length)Step(s,s.Program[s.Index],dt);
            if(s.Index>=s.Program.Length)
            {
                completed.Add(s.Id);Release(s);
                if(exited.Contains(s.Id))active.RemoveAt(i);
            }
        }
    }

    private static float Distance(IDamageable actor,float x,float y)=>
        (actor.CenterX-x)*(actor.CenterX-x)+(actor.CenterY-y)*(actor.CenterY-y);

    private void Step(Squad team,Order op,float dt)
    {
        var group=team.Members;
        int arg=op.Argument;
        if(team.Issued)
        {
            team.Wait-=dt;
            if(team.Destination is {} end)
            {
                if(team.Wait>0 && group.Any(u=>!u.IsLoaded && (u.State==UnitState.Moving || world.HasTacticalOrder(u)) &&
                    Distance(u,end.X,end.Y)>arrival*arrival))return;
            }
            else if(op.Command=="Load" && team.Wait>0 && group.Any(u=>u.BoardingTransport!=null))return;
            else if(op.Command=="Unload")
            {
                if(team.Wait>0 && group.Any(u=>u.IsUnloading))return;
                if(options.Has("SplitAfterUnload",true))
                {
                    for(int i=group.Count-1;i>=0;i--)
                    {
                        if((arg&(group[i].CargoCapacity>0?2:1))==0)continue;
                        busy.Remove(group[i]);group.RemoveAt(i);
                    }
                    if(group.Count==0){team.Next(team.Program.Length);return;}
                }
            }
            else if(op.Command=="WaitLoaded" && team.Wait>0 && group.Any(u=>u.CargoCapacity>u.CargoUsed))return;
            else if(op.Command=="Guard" && team.Wait>0)return;
            else if(team.Target is {IsDead:false} target && team.Wait>0 && group.Any(u=>u.Target==target))return;
            team.Next();return;
        }
        var lead=group.FirstOrDefault(u=>!u.IsLoaded);
        if(lead==null){team.Next();return;}
        void Wait(float seconds){team.Issued=true;team.Wait=seconds;}
        void Move(float x,float y,bool patrol)
        {
            var moving=group.Any(u=>u.IsLoaded) ? group.FindAll(u=>!u.IsLoaded) : group;
            if(patrol)world.OrderRoute(moving,[(x,y)],true);
            else world.OrderMoveGroup(moving,x,y);
            team.Destination=(x,y);Wait(timeout);
        }
        void Engage(IDamageable? target)
        {
            if(target!=null && lead.Owner==Scenario.PlayerOwner && Locked?.Invoke()==true &&
                scenario.GetSection(team.Id)?.ReadBool("Suicide")!=true && lead.IsMindController)
            {
                float reach=options.Value("ControlledGuardRadius",8,0,128);
                if(reach>0 && Distance(target,lead.X,lead.Y)>reach*reach){team.Next();return;}
            }
            if(target==null || world.TryOrderAttack(group,target)==null){team.Next();return;}
            team.Target=target;Wait(timeout);
        }
        switch(op.Command)
        {
            case "TruckEmpty":case "TruckLoaded":
                if(Field(settings.GetSection("CampaignTeams"),op.Command) is {} model)
                    foreach(var u in group)ChangeModel?.Invoke(u,model);
                break;
            case "Flash":foreach(var u in group)Flash?.Invoke(u,arg);break;
            case "Center":Center?.Invoke((int)lead.X,(int)lead.Y);break;
            case "Speech":case "Sound":Media?.Invoke(op.Command=="Speech",arg);break;
            case "WaitLoaded":Wait(timeout);return;
            case "SetGlobal":case "ClearGlobal":signal?.Invoke(op.Command=="SetGlobal"?28:29,arg);break;
            case "Follow":
                var escort=world.Units.Where(u=>u.Owner==lead.Owner && !u.IsDead && !u.IsLoaded && !group.Contains(u))
                    .MinBy(u=>Distance(u,lead.X,lead.Y));
                if(escort!=null)foreach(var u in group)world.OrderGuard(u,escort,guardRadius);
                break;
            case "Scout":
                var scout=map.Waypoints.Values.Where(w=>world.IsInside(w.X,w.Y) && !world.Fog.IsExplored(w.X,w.Y))
                    .MinBy(w=>Distance(lead,w.X,w.Y));
                if(scout!=null){Move(scout.X+.5f,scout.Y+.5f,false);return;}
                break;
            case "Script":case "Team":
                bool change=op.Command=="Team";
                var next=Field(scenario.GetSection(change?"TeamTypes":"ScriptTypes"),Key(arg));
                var program=Orders(change && next!=null?Field(scenario.GetSection(next),"Script"):next);
                if(program.Length==0){UnhandledOrders++;break;}
                if(change)team.Id=next!;
                team.Program=program;team.Next(0);return;
            case "Idle":foreach(var u in group)u.CampaignIdle(arg);break;
            case "Protect":case "Chrono":
                bool chrono=op.Command=="Chrono";
                var weapon=world.Structures.FirstOrDefault(s=>s.Owner==lead.Owner && !s.IsDead && s.IsSuperWeaponReady &&
                    world.GrantsSupport(s) && GameWorld.SupportFor(s.Type)?["Type"]==(chrono?"ChronoSphere":"IronCurtain"));
                if(weapon==null)break;
                if(!chrono){world.FireSuperWeapon(weapon,lead.X,lead.Y);break;}
                var aim=BuildingCode?.Invoke(arg&65535);
                var dest=world.Structures.Where(b=>!b.IsDead && b.Owner>=0 && b.Owner!=lead.Owner && aim!=null &&
                    Names.Equals(aim,OriginalBuilding?.Invoke(b))).MinBy(b=>Distance(b,lead.X,lead.Y));
                if(dest!=null)world.FireChronoFrom(weapon,lead.X,lead.Y,dest.CenterX,dest.CenterY);
                break;
            case "AttackWaypoint":
                if(Point(arg) is not {} wp){UnhandledOrders++;break;}
                var mark=world.Structures.FirstOrDefault(b=>!b.IsDead && b.Contains(wp.X,wp.Y));
                if(mark!=null){Engage(mark);return;}
                world.OrderAttackGround(group,wp.X+.5f,wp.Y+.5f);break;
            case "Grinder":case "Reactor":case "TankBunker":
                var ids=(Field(settings.GetSection("CampaignTeams"),op.Command)??"").Split(',',StringSplitOptions.TrimEntries);
                var station=world.Structures.Where(s=>!s.IsDead && s.Owner==lead.Owner &&
                    ids.Contains(OriginalBuilding?.Invoke(s)??"",Names)).MinBy(s=>Distance(s,lead.X,lead.Y));
                if(station==null)break;
                if(world.CanGarrison(lead,station)){Engage(station);return;}
                Move(station.CenterX,station.CenterY,false);return;
            case "Move":case "Patrol":case "AttackGround":
                if(Point(arg) is not {} p){UnhandledOrders++;break;}
                if(op.Command=="AttackGround")world.OrderAttackGround(group,p.X+.5f,p.Y+.5f);
                else {Move(p.X+.5f,p.Y+.5f,op.Command=="Patrol");return;}
                break;
            case "Guard":
                foreach(var u in group)world.OrderGuard(u,null,guardRadius);
                Wait(Math.Max(0,arg)*options.Value("GuardUnitSeconds",1,.01f,60));return;
            case "Jump":
                if(arg>0 && arg<=team.Program.Length){team.Next(arg-1);return;}
                UnhandledOrders++;break;
            case "Load":
                foreach(var transport in group.Where(u=>u.CargoCapacity>0))
                    world.OrderLoad(group.Where(u=>u.CargoCapacity==0 && !u.IsLoaded && u.BoardingTransport==null).ToList(),transport);
                Wait(timeout);return;
            case "Unload":
                foreach(var transport in group)if(transport.CargoCapacity>0)world.OrderUnloadAll(transport);
                Wait(timeout);return;
            case "Deploy":
                foreach(var u in group)if(u.CanDeploy&&!u.IsLoaded&&!u.IsDeployed)u.Deploy();
                break;
            case "Exit":
                if(withdraw==null){UnhandledOrders++;break;}
                foreach(var u in group)withdraw(u);
                exited.Add(team.Id);team.Next(team.Program.Length);return;
            case "ChangeHouse":
                // Stock scripts use the merged country index, which need not exist in [Houses].
                string? house=canonical!=null ? canonical(Key(arg)) : Field(scenario.GetSection("Houses"),Key(arg));
                if(string.IsNullOrEmpty(house) || owner(house)<0){UnhandledOrders++;break;}
                foreach(var u in group)
                {
                    if(register!=null)register(u,house,"",OriginalUnits.Active?.FindType(u.ProfileType)?.Id??u.ProfileType);
                    else u.SetOwner(owner(house));
                }
                break;
            case "SetLocal":case "ClearLocal":
                signal?.Invoke(op.Command=="SetLocal"?56:57,arg);break;
            case "Success":completed.Add(team.Id);break;
            case "Face":
                foreach(var u in group)u.SetBodyAngle(((arg&7)-2)*MathF.PI/4);
                break;
            case "Stop":foreach(var u in group)world.OrderStop(u);break;
            case "Scatter":
                for(int i=0;i<group.Count;i++)
                {
                    var u=group[i];
                    float angle=(u.Id+i)*MathF.Tau/group.Count;
                    if(!u.IsLoaded)world.OrderMove(u,Math.Clamp(u.X+MathF.Cos(angle)*arrival,0,world.Width-1),
                        Math.Clamp(u.Y+MathF.Sin(angle)*arrival,0,world.Height-1));
                }
                break;
            case "Mission":
                switch(Code("CampaignMissions",arg))
                {
                    case "Attack":Engage(NearestEnemy(lead,"Any"));return;
                    case "Guard":foreach(var u in group)world.OrderGuard(u,null,guardRadius);break;
                    case "Stop":foreach(var u in group)world.OrderStop(u);break;
                    case "Harvest":foreach(var u in group)world.OrderHarvest(u);break;
                    default:UnhandledOrders++;break;
                }
                break;
            case "Attack":Engage(NearestEnemy(lead,Code("CampaignTargetClasses",arg)??"Any"));return;
            case "Garrison":
                Engage(world.Structures.Where(b=>world.CanGarrison(lead,b)).MinBy(b=>Distance(b,lead.X,lead.Y)));return;
            case "HomeBase":case "EnemyBase":case "AttackSite":case "ApproachSite":case "FriendlySite":
                bool friendly=op.Command is "HomeBase" or "FriendlySite";
                if(op.Command=="HomeBase" && country?.Invoke(lead) is {} own && BaseCenter?.Invoke(own) is {} home)
                {Move(home.X+.5f,home.Y+.5f,false);return;}
                string? siteType=null,original=null;
                if(op.Command is "AttackSite" or "ApproachSite" or "FriendlySite")
                {
                    var code=BuildingCode?.Invoke(arg&65535)??Field(scenario.GetSection("BuildingTypes"),Key(arg&65535))??
                        BattleRules.Active?.Row("BuildingTypes")[Key(arg&65535)];
                    original=code;
                    if(code!=null)siteType=MapScenario.BuildingName(code);
                }
                var sites=world.Structures.Where(b=>!b.IsDead && b.Owner>=0 && (b.Owner==lead.Owner)==friendly);
                var site=sites.Where(b=>original!=null && Names.Equals(original,OriginalBuilding?.Invoke(b)) ||
                    Names.Equals(siteType,b.Type)).MinBy(b=>Distance(b,lead.X,lead.Y))??
                    sites.MinBy(b=>Distance(b,lead.X,lead.Y));
                if(site==null)break;
                if(op.Command=="AttackSite")Engage(site);
                else Move(site.CenterX,site.CenterY,!friendly);
                return;
            default:UnhandledOrders++;break;
        }
        team.Next();
    }

    internal bool InCategory(IDamageable t,int index)=>Matches(t,Code("CampaignTargetClasses",index)??"Any");
    private static bool Matches(IDamageable t,string category)=>category switch
        {
            "Building"=>t is Structure,
            "Vehicle"=>t is Unit {IsVehicle:true,IsAirTarget:false},
            "Infantry"=>t is Unit {IsVehicle:false,IsAirTarget:false},
            "Aircraft"=>t is Unit {IsAirTarget:true},
            "Naval"=>t is Unit {IsNaval:true},
            "Harvester"=>t is Unit {Type:ProductCatalog.HarvesterType},
            "Factory"=>t is Structure && BattleRules.For(t.Type)?.Data["Factory"]!=null,
            "Power"=>t is Structure && BattleRules.For(t.Type)?.Power>0,
            "Defense"=>t is Structure && BattleRules.For(t.Type)?.Primary!=null,
            _=>true
        };
    private IDamageable? NearestEnemy(Unit lead,string category)
    {
        IDamageable? best=null;
        float distance=float.PositiveInfinity;
        void Visit(IDamageable target)
        {
            if(target.IsDead||target.Owner<0||target.Owner==lead.Owner||!Matches(target,category))return;
            float d=Distance(target,lead.X,lead.Y);
            if(d>=distance)return;
            if(target is Unit u && (u.IsLoaded||!u.Targetable||!lead.CanTargetUnit(u)))return;
            if(target is Structure b && !lead.CanTargetStructure(b))return;
            best=target;distance=d;
        }
        foreach(var unit in world.Units)Visit(unit);
        foreach(var b in world.Structures)Visit(b);
        return best;
    }
}
#endif
