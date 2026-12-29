using Nex.Tools.Weather;
using System.Text.Json;
namespace Nex.Tools;

sealed partial class WeatherBook
{
    public const string ByType="按天气",Shared="共用设置",Weights="抗风重量",Linked="环境联动";
    public string[] Categories=>["全部天气与设置",ByType,Shared,Weights,Linked];
    public const string All="全部相关参数",Direct="本天气";
    public readonly Dictionary<string,JsonElement> Profiles=new(StringComparer.Ordinal);
    public readonly Dictionary<string,JsonElement> Surfaces=new(StringComparer.Ordinal);

    public bool IsDirect(string code,WeatherField d)=>d.AppliesTo.Length==1 && d.AppliesTo[0]==code || d.Section=="Weather.View";
    public static string Group(WeatherField f)=>f.Codec=="weight"?"重量 · "+f.Group:f.Group;
    static int Rank(WeatherField d,string id)
    {
        if(d.Section=="Weather."+id||d.Section=="NexClouds")return 0;
        if(d.Section=="Weather.View")return 1;
        if(d.Section=="AlliedRadar"&&d.Key==id)return 2;
        if(d.Codec=="csv6")return 3;
        if(d.Codec=="weight")return 10;
        return 5;
    }
    readonly Dictionary<string,List<WeatherField>> watchers=new(StringComparer.Ordinal);
    public WeatherControl Control(string id)
    {
        var c=Current[id];
        // The catalogue gives one side of each constraint. Limit the other slider too.
        if(!watchers.TryGetValue(id,out var dependents))return c;
        double? lower=c.Lower,upper=c.Upper;
        foreach(var other in dependents)
        {
            if(other.MinId==id)upper=Math.Min(upper??double.PositiveInfinity,Current[other.Id].Value.GetDouble());
            if(other.MaxId==id)lower=Math.Max(lower??double.NegativeInfinity,Current[other.Id].Value.GetDouble());
        }
        return c with {Lower=lower,Upper=upper};
    }
    public IEnumerable<string> Affected(string id)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var pending=new Queue<string>();
        foreach(var d in Line(id).Parts)pending.Enqueue(d.Id);
        while(pending.TryDequeue(out var item))
        {
            if(!seen.Add(item))continue;
            yield return item;
            if(watchers.TryGetValue(item,out var children))foreach(var child in children)pending.Enqueue(child.Id);
            var field=Definitions[item];
            if(field.MinId!=null)pending.Enqueue(field.MinId);
            if(field.MaxId!=null)pending.Enqueue(field.MaxId);
        }
    }
    void BuildPages()
    {
        foreach(var d in Definitions.Values)
            foreach(var key in d.Requires.Cast<string?>().Append(d.MinId).Append(d.MaxId).OfType<string>())
            {
                if(!watchers.TryGetValue(key,out var list))watchers[key]=list=[];
                list.Add(d);
            }
        foreach(var info in Current.Root.GetProperty("weather").EnumerateArray())
            Profiles.Add(info.GetProperty("id").GetString()!,info);
        foreach(var info in Current.Root.GetProperty("surfaceSamples").EnumerateArray())
            Surfaces.Add(info.GetProperty("id").GetString()!,info);
        void Add(string group,string display,string code,IEnumerable<WeatherField> descriptors)
        {
            var fields=descriptors.Select(f=>SourceOf(f.Id)).Distinct().ToList();
            if(fields.Count>0)Pages.Add(new Page(group,display+"   ·   "+code,code,fields){WeatherPage=true});
        }
        var defs=Definitions.Values;
        foreach(var w in Current.Weather)
            Add(ByType,w.Label,w.Id,defs.Where(d=>d.AppliesTo.Contains(w.Id))
                .OrderBy(d=>Rank(d,w.Id)));
        Add(Shared,"自动排程与地形","Schedule",defs.Where(d=>d.Section=="Weather.Schedule"));
        Add(Shared,"风向与镜头","View",defs.Where(d=>d.Section=="Weather.View"));
        Add(Shared,"云影与穿云光","Clouds",defs.Where(d=>d.Section=="NexClouds"));
        Add(Shared,"风柱惯性与植被","WindLoad",defs.Where(d=>d.Section is "Weather.WindLoad" or "Weather.TreeFall"));
        Add(Shared,"海面与内陆水面","Water",defs.Where(d=>d.Section is "OceanOptics" or "InlandWater"));
        Add(Shared,"雷达干扰","Radar",defs.Where(d=>d.Section=="AlliedRadar"));
        Add(Shared,"气象界面","Console",defs.Where(d=>d.Section is "AlliedAvionics" or "AlliedConsole" or "AlliedDrawer"));
        Add(Weights,"步兵与动物","Infantry",defs.Where(d=>d.Section is "Weather.Weight.Infantry" or "Weather.Weight.Animal"));
        Add(Weights,"载具与飞行器","Vehicle",defs.Where(d=>d.Section=="Weather.Weight.Vehicle"));
        Add(Linked,"火山与融雪","Climate",defs.Where(d=>d.Id.StartsWith("climate/") && d.Codec!="csv6"));
        Add(Linked,"分天气火山响应","Volcanic",defs.Where(d=>d.Codec=="csv6"));
        Add(Linked,"灰云与局部风","Ash",defs.Where(d=>d.Id.StartsWith("terrain/") || d.Id.StartsWith("pulses/") ||
            d.Id.StartsWith("ember/") || d.Section=="Frontier"));
        Add(Linked,"坠机与碎片","Crash",defs.Where(d=>d.Id.StartsWith("death/")));
        if(!Pages.SelectMany(p=>p.Fields).ToHashSet().SetEquals(physical.Select(x=>x.Row)))
            throw new InvalidDataException("发现未能归类的天气数据。");
    }
    public string Label(WeatherField d)
    {
        if(d.Section=="AlliedRadar" && Profiles.TryGetValue(d.Key,out var p))
            return p.GetProperty("label").GetString()+" · 雷达模式";
        return d.Label;
    }
    public string WeatherName(string id)=>Profiles.TryGetValue(id,out var p)?p.GetProperty("label").GetString()!:id;
    public string Category(WeatherField d,Page? page,bool review)
    {
        if(d.Codec=="csv6")return WeatherName(d.Key)+" · 火山响应";
        if(review)return WeatherName(d.AppliesTo.Length==1?d.AppliesTo[0]:d.Group)+"  /  "+d.Section;
        if(page?.Group==ByType && d.AppliesTo.Length>1)return "共用 · "+Group(d);
        return Group(d);
    }
    public string Option(string area,string value)
    {
        if(Current.Root.TryGetProperty("optionLabels",out var labels) &&
            labels.TryGetProperty(area,out var options) && options.TryGetProperty(value,out var name))
            return name.GetString()!;
        return value;
    }
    public IEnumerable<WeatherField> For(Page page)=>page.Fields.SelectMany(f=>f.Weather!.Parts);
    public bool Match(WeatherField d,string q)
    {
        bool Has(string s)=>s.Contains(q,StringComparison.OrdinalIgnoreCase);
        return q.Length==0 || Has(d.Id)||Has(Label(d))||Has(d.Description)||Has(Group(d))||Has(d.Unit)||
            (d.Codec=="weight" && Has("抗风重量")) ||
            Has(Text(d)) || (d.Codec=="csv6" && (Has(WeatherName(d.Key))||Has("火山响应")));
    }
    public string Gates(WeatherField f)
    {
        var blockers=new List<string>();
        foreach(var id in f.Requires)
        {
            var gate=Current[id];
            if(!gate.Available || gate.Value.ValueKind==JsonValueKind.False ||
                gate.Value.ValueKind==JsonValueKind.Number&&gate.Value.GetDouble()<=0)
                blockers.Add(gate.Field.Label);
        }
        return string.Join("、",blockers);
    }
}
