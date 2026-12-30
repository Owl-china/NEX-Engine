namespace Nex.Tools;

sealed record Edge(Page From,Page To,string Key,Field? Via);
sealed record Choice(string Code,string Label)
{
    public override string ToString()=>Label;
}

sealed class Catalog
{
    static readonly Dictionary<string,string> Names=ReadNames("ObjectNames");
    public static readonly Dictionary<string,string> FieldNames=ReadNames("FieldNames");
    internal static Dictionary<string,string> ReadNames(string resource)
    {
        using var reader=new StreamReader(typeof(Catalog).Assembly.GetManifestResourceStream("Nex."+resource+".tsv")!);
        var names=new Dictionary<string,string>(Store.Eq);
        while(reader.ReadLine() is {} row)
        {
            if(string.IsNullOrWhiteSpace(row))continue;
            var pair=row.Split('\t');
            if(pair.Length!=2 || !Chinese(pair[1]))throw new InvalidDataException("对象名称格式错误 "+row);
            names.Add(pair[0],pair[1]);
        }
        return names;
    }
    public static bool Chinese(string name)=>name.Any(c=>c is >= '一' and <= '鿿');
    public static Page Translate(Page p)
    {
        var name=Names.GetValueOrDefault(p.Group+"|"+p.Code)??Names.GetValueOrDefault(p.Code)??Tuning.Titles.GetValueOrDefault(p.Code);
        if(p.Code.StartsWith("Drive.",StringComparison.OrdinalIgnoreCase))
            name=(Names.GetValueOrDefault(p.Code[6..])??p.Code[6..].ToUpperInvariant())+" · 动力参数";
        if(name==null)return p;
        return p with {Title=name+"   ·   "+p.Code+(p.Title.Contains("  /  ")?"  /  "+p.SourceName:"")};
    }

    readonly List<Page> pages;
    readonly Field[] aliases;
    readonly Dictionary<string,Page> ids=new(Store.Eq),runtime=new(Store.Eq),art=new(Store.Eq);
    readonly Dictionary<Page,List<Edge>> incoming=[],outgoing=[];
    readonly Dictionary<Field,List<Page>> values=[];
    readonly Dictionary<Field,Page> fields=[];
    readonly Dictionary<Page,string> terms=[];
    bool dirty;
    public Catalog(List<Page> list,IEnumerable<Field> unitTypes,IEnumerable<Field> sites)
    {
        pages=list;
        aliases=unitTypes.Concat(sites).ToArray();
        foreach(var p in list)
        {
            ids.TryAdd(p.Module+"|"+p.Group+"|"+p.Code,p);
            if(p.Module=="Art" && p.SourceName=="artmd.ini")art.TryAdd(p.Code,p);
            foreach(var f in p.Fields)fields.TryAdd(f,p);
        }
        Rebuild();
    }
    public Page? Get(string group,string id,string module="Rules")=>ids.GetValueOrDefault(module+"|"+group+"|"+id);
    Page? Actor(string id)=>Get("载具",id)??Get("步兵",id)??Get("海军",id)??Get("飞机",id)??Get("建筑",id);
    public static string? Named(string id)=>Names.GetValueOrDefault(id);
    public Page? Runtime(string id)=>runtime.GetValueOrDefault(id);
    public Page? Owner(Field f)=>fields.GetValueOrDefault(f);
    public Page? RuntimeActor(string type)
    {
        Ensure();
        return runtime.GetValueOrDefault(type);
    }
    public List<Edge> In(Page p){Ensure();return incoming[p];}
    public List<Edge> Out(Page p){Ensure();return outgoing[p];}
    public string Keywords(Page p){Ensure();return terms[p];}
    public void Invalidate(Field f)
    {
        // Only inputs actually used by Rebuild can change the graph. A value
        // change that adds the first edge must also invalidate an empty graph.
        var k=f.Key;
        if(f.Section.StartsWith("Motion.",StringComparison.Ordinal) ||
           f.Section is "NexUnitTypes" or "NexSiteTypes" or "NexPrerequisiteGroups" or "General" ||
           k is "Motion.Next" or "Motion.Origin.UseVector" or "Name" or "Image" or "Sequence" or "Weapon" or
              "Skills" or "UI.Skill" or "Spawns" or "AirstrikeTeamType" or "EliteAirstrikeTeamType" or "V3RocketType" or
              "DMislType" or "Dock" or "FreeUnit" or "DeploysInto" or "UndeploysInto" ||
           Store.Link(k)!=null || k.StartsWith("Prerequisite",StringComparison.Ordinal) ||
           f.Module=="AI" && (IsRoster(f) || k.EndsWith("Targets") || k.EndsWith("Priority") ||
               k is "WindowFacilities" or "BlastUnits" or "SupportArmor" or "AmphibiousLeaders"))dirty=true;
    }
    public void Ensure(){if(dirty)Rebuild();}
    public void Rebuild()
    {
        runtime.Clear();incoming.Clear();outgoing.Clear();values.Clear();terms.Clear();
        foreach(var p in pages)
        {
            if(p.Module=="Rules" && p.Group is "载具" or "步兵" or "海军" or "飞机" or "建筑")
                runtime.TryAdd(p.Code,p);
            incoming[p]=[];outgoing[p]=[];
        }
        foreach(var a in aliases)
            if(Actor(a.Key) is {} actor)runtime[a.Value]=actor;
        var groups=Get("世界与系统","NexPrerequisiteGroups")?.Fields;
        var general=Get("基础索引","General")?.Fields;
        void Add(Page from,Page? to,string key,Field? f=null)
        {
            if(to==null || from==to || outgoing[from].Any(e=>e.To==to&&e.Key==key))return;
            var edge=new Edge(from,to,key,f);
            outgoing[from].Add(edge);incoming[to].Add(edge);
            if(f!=null)
            {
                if(!values.TryGetValue(f,out var targets))values[f]=targets=[];
                if(!targets.Contains(to))targets.Add(to);
            }
        }
        foreach(var p in pages)
        {
            if(p.WeatherPage)continue;
            bool common=p.Group=="共用规则";
            if(p.Module=="Rules" && !common)
            {
                var split=Get(p.Group,p.Code,"Art");
                if(split!=null && split.SourceName==p.SourceName)Add(p,split,"图像属性");
                if(art.TryGetValue(p.Code,out var sprite) && Actor(p.Code)==p && split==null)Add(p,sprite,"图像资源");
            }
            if(p.Module=="Art" && p.Group!="美术与动画" && p.Fields.All(f=>f.Key!="Image"))
                Add(p,art.GetValueOrDefault(p.Code),"图像资源");
            if(p.Group=="技能")Add(p,runtime.GetValueOrDefault(p.Code),"所属对象");
            if(p.Group=="美术与动画" && p.Code.Contains('/'))
                Add(p,Get("建筑",p.Code.Split('/')[^1]),"建筑");
            foreach(var f in p.Fields)
            {
                var k=f.Key;
                if(f.Section.StartsWith("Motion."))
                {
                    var actor=f.Section switch{
                        "Motion.Impacts"=>Get("武器",k),"Motion.Projectiles"=>Get("弹体",k),
                        _=>runtime.GetValueOrDefault(k)};
                    if(actor!=null)Add(actor,p,f.Section);
                    if(Get("向量轨迹",f.Value) is {} path)
                    {
                        Add(p,path,k,f);
                        if(actor!=null)Add(actor,path,f.Section,f);
                    }
                    continue;
                }
                if(k is "Motion.Next" or "Motion.Origin.UseVector")Add(p,Get("向量轨迹",f.Value),k,f);
                if(Store.Link(k) is {} group)
                {
                    Add(p,common?Get("共用规则",f.Value):Get(group,f.Value),k,f);
                    continue;
                }
                if(k is "Sequence" or "Image"){Add(p,art.GetValueOrDefault(f.Value),k,f);continue;}
                if(k=="Weapon" && p.Group=="坠毁与死亡")
                    foreach(var id in Tokens(f.Value))Add(p,Get("武器",id)??Get("共用规则",id),k,f);
                if(k is "Skills" or "UI.Skill" or "Spawns" or "AirstrikeTeamType" or "EliteAirstrikeTeamType" or "V3RocketType" or "DMislType" or "Dock" or "FreeUnit" or "DeploysInto" or "UndeploysInto" or "Prerequisite" or "PrerequisiteOverride" or "Prerequisite.Negative")
                {
                    foreach(string id in Tokens(f.Value))
                    {
                        if(k is "Skills" or "UI.Skill"){Add(p,Get("技能",id),k,f);continue;}
                        if(k.StartsWith("Prerequisite",StringComparison.Ordinal) &&
                           groups?.FirstOrDefault(x=>Store.Eq.Equals(x.Key,id)) is {} member &&
                           general?.FirstOrDefault(x=>Store.Eq.Equals(x.Key,member.Value)) is {} options)
                        {
                            foreach(var site in Tokens(options.Value))Add(p,Get("建筑",site),k+" · "+id,f);
                        }
                        else Add(p,Actor(id),k,f);
                    }
                }
                if(p.Module=="AI")
                {
                    if(k.IndexOf('.') is int dot && dot>0 && k[..dot] is "Need" or "Cap" or "Weight" or "Target")
                        Add(p,runtime.GetValueOrDefault(k[(dot+1)..]),k,f);
                    if(IsRoster(f)||k.EndsWith("Targets")||k.EndsWith("Priority")||k is "WindowFacilities" or "BlastUnits" or "SupportArmor" or "AmphibiousLeaders")
                        foreach(string id in Tokens(f.Value))Add(p,runtime.GetValueOrDefault(id),k,f);
                }
            }
        }
        foreach(var p in pages)
        {
            var aliases=p.Code switch{
                "20mmRapid" when p.Group=="武器"=>"苏军采矿车机枪 武装矿车机枪 20毫米速射机枪 战斗要塞机枪",
                "HARV" when p.Group=="载具"=>"苏军采矿车 苏联矿车 武装矿车",
                "CMIN"=>"盟军采矿车 超时空矿车",_=>""};
            terms[p]=string.Join(" ",new[]{p.Detail,aliases}.Concat(incoming[p].Select(e=>e.From.Display))
                .Concat(outgoing[p].Select(e=>e.To.Display)));
        }
        dirty=false;
    }
    static string[] Tokens(string value)=>value.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
    public static bool IsRoster(Field f)=>f.Module=="AI" && (f.Key=="Roster" || f.Key.StartsWith("SquadCore.") || f.Key.StartsWith("SquadSupport."));
    public Choice[] Members(Field f)
    {
        Ensure();
        string faction=f.Section.Split('.')[0];
        return pages.Where(p=>p.Module=="AI" && p.Code.Split('.')[0]==faction)
            .SelectMany(p=>p.Fields).Where(IsRoster).SelectMany(x=>Tokens(x.Original))
            .Concat(Tokens(f.Value)).Distinct(Store.Eq)
            .Select(id=>new Choice(id,runtime.TryGetValue(id,out var actor)?actor.Display+"  ·  "+id:id))
            .OrderBy(x=>x.Label).ToArray();
    }
    public string Explain(Field f)
    {
        Ensure();
        return values.TryGetValue(f,out var list)?string.Join("、",list.Select(p=>p.Display)):"";
    }
    public string Shared(Page? p)
    {
        if(p==null||p.Group is not ("武器" or "弹头" or "弹体" or "超级武器" or "美术与动画"))return "";
        var uses=In(p).Where(e=>e.Via!=null && e.From.Group!="坠毁与死亡").Select(e=>e.From).Distinct().ToList();
        if(uses.Count<2)return "";
        return $"{p.Display} 由 {uses.Count} 个对象共用  ·  "+string.Join("、",uses.Take(5).Select(x=>x.Display))+(uses.Count>5?" 等":"");
    }
    public string Option(Field f,string id)
    {
        if(f.Boolean)return id.ToLowerInvariant() is "yes" or "true" or "on"?"开启":"关闭";
        if(Store.Link(f.Key) is {} g)return Get(g,id)?.Display??(id=="none"?"无":"");
        if(f.Key=="Sequence")return art.GetValueOrDefault(id)?.Display??"";
        if(f.Key=="Personality")return id switch{"Balanced"=>"均衡","Rush"=>"快攻","Fortress"=>"防守","Tech"=>"科技","Economy"=>"经济",_=>""};
        if(f.Key=="Armor")return id.ToLowerInvariant() switch{"none"=>"无装甲","flak"=>"防弹衣","plate"=>"板甲","light"=>"轻甲","medium"=>"中甲","heavy"=>"重甲","wood"=>"木质","steel"=>"钢铁","concrete"=>"混凝土","special_1"=>"特殊装甲一","special_2"=>"特殊装甲二",_=>""};
        return "";
    }
}
