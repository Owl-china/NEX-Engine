global using System.Globalization;
global using System.Reflection;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using System.Text.RegularExpressions;
global using Nex.Core;
global using Table = System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;

namespace WeatherCatalog;

// 只在这个进程内装载规则。内部表现类使用其原有 Apply / Read，不初始化窗口、地图和音频。
static class Readers
{
    public static readonly WeatherType[] Types = Enum.GetValues<WeatherType>();
    public static readonly Type Game = typeof(Nex.App.Ra2Game);
    public const BindingFlags Any = BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    public static object Value(object instance,string key) =>
        instance.GetType().GetProperty(key,Any)?.GetValue(instance) ??
        throw new InvalidDataException($"缺少读取入口 {instance.GetType().Name}.{key}");
    public static object Static(Type type,string key) =>
        type.GetField(key,Any)?.GetValue(null) ?? type.GetProperty(key,Any)?.GetValue(null) ??
        throw new InvalidDataException($"缺少静态入口 {type.Name}.{key}");
    public static object Call(object target,string method,params object[] args)
    {
        var type=target as Type ?? target.GetType();
        var source=type.GetMethod(method,Any) ?? throw new InvalidDataException($"缺少读取入口 {type.Name}.{method}");
        var parameters=source.GetParameters();
        if(args.Length!=parameters.Length)
        {
            if(args.Length>parameters.Length || parameters.Skip(args.Length).Any(p=>!p.HasDefaultValue))
                throw new InvalidDataException($"读取入口参数不匹配 {type.Name}.{method}");
            args=[..args,..parameters.Skip(args.Length).Select(p=>p.DefaultValue!)];
        }
        return source.Invoke(target is Type ? null : target,args)
            ?? throw new InvalidDataException($"无法读取 {type.Name}.{method}");
    }
    public static Type ViewType(string name) => Game.Assembly.GetType("Nex.App."+name,true)!;
    public static string[] Keys(Type t) => t.GetProperties(BindingFlags.Public|BindingFlags.Instance)
        .Where(x=>x.SetMethod!=null).Select(x=>x.Name).ToArray();
    public static readonly string[] Aux = ["NexClouds","AlliedRadar","AlliedAvionics","AlliedConsole","AlliedDrawer","OceanOptics","InlandWater","Frontier"];
    public static object Component(string section,Table[] layers)
    {
        var cls=section switch{
            "Frontier"=>ViewType("FrontierRules"),
            "NexClouds"=>ViewType("CloudSettings"), "AlliedRadar"=>ViewType("AlliedRadarRules"),
            "AlliedConsole"=>ViewType("AlliedConsoleRules"), "AlliedDrawer"=>typeof(DrawerRules),
            "AlliedAvionics"=>typeof(AvionicsRules), _=>ViewType(section)};
        object obj=section=="OceanOptics"? Static(cls,"Default") : Activator.CreateInstance(cls,true)!;
        foreach(var table in layers)
            obj=Call(obj,section is "OceanOptics" or "InlandWater"?"Read":"Apply",table);
        return obj;
    }
    public static readonly string[] WeightSections=["Weather.Weight.Infantry","Weather.Weight.Vehicle","Weather.Weight.Animal"];
    public static readonly string[] Vortices=Types.Where(t=>WeatherEvents.Find(t)?.Vortex==true).Select(t=>t.ToString()).ToArray();

    public static object Canonical(object value) => value switch
    {
        IEnumerable<string> list => list.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray(),
        Enum e=>e.ToString(), _=>value
    };
    public static string Encode(object? value) => value switch
    {
        null=>"default", bool b=>b?"yes":"no", string[] a=>string.Join(',',a),
        float f=>f.ToString("R",CultureInfo.InvariantCulture),
        _=>Convert.ToString(value,CultureInfo.InvariantCulture)!
    };

    internal sealed class Snapshot
    {
        readonly Dictionary<string,object> loaded = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,float> units,animals;
        readonly WeatherTimetable timetable;
        public Snapshot(params Table[] layers)
        {
            WeatherEvents.Reset();
            foreach(var table in layers)WeatherEvents.Apply(table);
            timetable=WeatherEvents.Schedule;
            loaded["Weather.Schedule"]=timetable.Settings;
            foreach(var t in Types)
                loaded["Weather."+t]=WeatherEvents.Find(t) is {} p?p:timetable[t];
            loaded["Weather.TreeFall"]=WeatherEvents.TreeFall;
            loaded["Weather.WindLoad"]=WeatherEvents.WindLoad;
            loaded["Weather.View"]=new { WeatherEvents.WindResponseSeconds,WeatherEvents.LensStrength };
            foreach(var section in Aux)loaded[section]=Component(section,layers);
            // 复制动态字典，以免下一轮 Reset 改变本轮快照。
            units=new((Dictionary<string,float>)Static(typeof(WeatherEvents),"UnitLoads"),StringComparer.OrdinalIgnoreCase);
            animals=new((Dictionary<string,float>)Static(typeof(WeatherEvents),"AnimalLoads"),StringComparer.OrdinalIgnoreCase);
        }
        public object? Get(string section,string key)
        {
            if(section.StartsWith("Weather.Weight.",StringComparison.Ordinal))
                return (section=="Weather.Weight.Animal"?animals:units).TryGetValue(key,out float v)?v:null;
            object obj=loaded[section];
            if(section=="AlliedRadar" && Enum.TryParse<WeatherType>(key,out var type))
                return Call(obj,"Weather",type).ToString();
            if(obj is WeatherTiming or WeatherEventProfile)
            {
                var t=timetable[obj is WeatherTiming entry?entry.Type:((WeatherEventProfile)obj).Type];
                if(key=="Theaters")return t.Theaters.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                    .Select(x=>x.TrimStart('.').ToUpperInvariant()).Distinct().Order().ToArray();
                if(key.StartsWith("Mix.",StringComparison.Ordinal))
                    return timetable.Groups.Single(p=>p.Main==t.Type && p.Key==key).Percent;
                if(key.StartsWith("MixMembers.",StringComparison.Ordinal))
                    return timetable.Groups.Single(p=>p.Main==t.Type && p.MembersKey==key).Names();
                string member=key switch{
                    "StartHour.SNO"=>nameof(t.SnowStartHour),"EndHour.SNO"=>nameof(t.SnowEndHour),
                    "Weight.DES"=>nameof(t.DesertWeight),"Weight.SNO"=>nameof(t.SnowWeight),
                    "Weight.VOL"=>nameof(t.VolcanicWeight),"AllDay.VOL"=>nameof(t.VolcanicAllDay),_=>key};
                if(typeof(WeatherTiming).GetProperty(member)!=null)return Canonical(Value(t,member));
            }
            if(obj is WeatherEventProfile profile && typeof(WeatherEventProfile).GetProperty(key)==null)
                obj=profile.Vortex?(object)profile.Impact:profile.Thunder;
            return Canonical(Value(obj,key));
        }
    }
}

sealed record Raw(string File,int Line,string Value,string Note,string Block);
sealed class Inputs
{
    public const string Beta="rules/rulesmd.beta.ini";
    public readonly Table Local,Merged;
    public readonly Dictionary<string,Raw> Rows=new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string,int> CatalogLines=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> source=new();
    public string Text(string file)
    {
        if(!source.TryGetValue(file,out var str))
            source[file]=str=File.ReadAllText(file).Replace("\r\n","\n");
        return str;
    }
    public int Locate(string file,string mark)
    {
        string s=Text(file);
        int start=s.IndexOf(mark,StringComparison.Ordinal);
        if(start<0)throw new InvalidDataException($"{file} 中未找到 {mark}");
        return 1+s.AsSpan(0,start).Count('\n');
    }
    public Inputs()
    {
        Local=UnitRules.ParseSections(Text("rules/rulesmd.ini"));
        Merged=OriginalUnits.Compose(Text("rules/OriginalUnits.beta.ini")+"\n"+Text("rules/OriginalBuildings.beta.ini"),Text(Beta)).Sections;
        foreach(string file in new[]{"rules/rulesmd.ini",Beta})
        {
            string scope="",block="";
            int n=0;
            foreach(var raw in Text(file).Split('\n'))
            {
                n++;
                var line=raw.Trim();
                if(line.StartsWith('[') && line.IndexOf(']')>1)
                {
                    scope=line[1..line.IndexOf(']')].Trim();block="";continue;
                }
                if(line.StartsWith(';')){block=line[1..].Trim().Split('，')[0];continue;}
                int eq=line.IndexOf('=');
                if(eq<1||line.StartsWith('#'))continue;
                string id=scope+"/"+line[..eq].Trim();
                var parts=line[(eq+1)..].Split(';',2);
                if(Rows.TryGetValue(id,out var old) && old.File==file &&
                    (scope.StartsWith("Weather.",StringComparison.OrdinalIgnoreCase) || scope=="NexClouds"))
                    throw new InvalidDataException($"请核对重复天气项 {id} @ {old.Line}/{n}");
                Rows[id]=new(file,n,parts[0].Trim(),parts.ElementAtOrDefault(1)?.Trim()??"",block);
            }
        }
    }
    public void CheckSource()
    {
        foreach(var (file,s) in source)
            if(File.ReadAllText(file).Replace("\r\n","\n")!=s)
                throw new InvalidOperationException($"导出期间 {file} 发生变化，请重新生成。");
    }
}
