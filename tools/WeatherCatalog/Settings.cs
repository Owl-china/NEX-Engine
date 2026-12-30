namespace WeatherCatalog;

// 稳定的写回地址由 file / section / key 和可选的零基 component 组成。
// value 与 default 保持引擎中的数值、布尔、集合类型。raw 保存整条 INI 赋值的右侧。
sealed record Setting(string Id, string Group, string Label, string Unit, string Description,
    string File, string Section, string Key, string[] AppliesTo, string Kind, string Codec,
    object? Value, object? Default, object? Min, object? Max, string? Raw, string? Origin,
    string Reader, string[] Requires, string[] Options, string? MinId=null, string? MaxId=null,
    int? Component=null, string? ComponentName=null, string Reset="engine", string? Reserved=null)
{
    public bool Writable => Reserved==null;
    public bool ExclusiveMin => Key=="Fall.ReferenceMass";
    public string ApplyMode => File==Inputs.Beta?"reloadRules":File==Related.Death?"reloadDeathTypes":"reloadScene";
    public bool Explicit => Raw!=null;
    public decimal? SuggestedStep
    {
        get
        {
            if(Kind=="integer")return 1m;
            if(Kind!="number")return null;
            decimal step=Unit=="%"?1m:Unit=="相对重量"||Max==null||Convert.ToSingle(Max)<=30f?.01m:
                Convert.ToSingle(Max)>=100f?1m:.1m;
            // UI 步长必须能表示已有值、默认值及端点。手动输入仍可给出任意合法单精度数。
            foreach(var item in new[]{Value,Default,Min,Max})
            {
                if(item==null)continue;
                if(!decimal.TryParse(Readers.Encode(item),NumberStyles.Float,CultureInfo.InvariantCulture,out decimal n))return null;
                while(n%step!=0 && step>.000001m)step/=10;
                if(n%step!=0)return null;
            }
            return step;
        }
    }
    public string Editor => !Writable ? "readOnly" : Kind switch
    {
        "boolean"=>"switch", "choice"=>"select", "list"=>Options.Length>0?"multiSelect":"tags",
        _ when Codec=="bit"=>"switch", _ when Min!=null && Max!=null && Convert.ToDouble(Max)<=5000=>"slider",
        _=>"number"
    };
    public string Serialize(object? value) => Codec=="yesNo" && value is bool b ? (b?"yes":"no") :
        Readers.Encode(value);
}

sealed record Def(string Family,string Group,string Key,string Label,string Unit,string Description,string[] Gates)
{
    public static Def Parse(string row)
    {
        var p=row[1..^1].Split('|').Select(s=>s.Trim()).ToArray();
        if(p.Length is <6 or >7 || p.Take(6).Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("字段表列数或内容有误 "+row);
        return new(p[0],p[1],p[2],p[3],p[4],p[5],p.Length==7?p[6].Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries):[]);
    }
}

sealed class Settings(Inputs inputs)
{
    public static readonly string[] All=Readers.Types.Select(t=>t.ToString()).ToArray();
    public static readonly string[] Active=All.Except(["Clear"]).ToArray();
    public static readonly string[] Theaters=["TEM","URB","SNO","DES","VOL"];
    public const string Electric="ElectromagneticStorm";
    public const string FieldFile="tools/WeatherCatalog/fields.md";
    public const string Climate="Nex.Game/Assets/Volcanic/eruption-climate.ini";
    public const string Config="Nex.Core/WeatherEvents.cs";
    public const string Wind="Nex.Core/WindLoad.cs";
    public const string Vortex="Nex.Core/VortexTuning.cs";
    public const string Radar="Nex.Game/AlliedRadarSignal.cs";
    public static readonly string[] RadarModes=["Online","Rain","Storm","Sand","Jammed"];
    readonly List<(Def Def,string Section,string[] Applies)> bindings=[];
    public readonly List<Setting> Items=[];

    static void EqualKeys(IEnumerable<string> expected,IEnumerable<string> actual,string group)
    {
        var a=expected.Order().ToArray();
        var b=actual.Order().ToArray();
        if(!a.SequenceEqual(b))
            throw new InvalidDataException($"{group} 字段不匹配。缺少 {string.Join(',',a.Except(b))}，多出 {string.Join(',',b.Except(a))}，请核对重复键。");
    }
    void Bind()
    {
        var defs=inputs.Text(FieldFile).Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Where(s=>s.StartsWith('|') && s.EndsWith('|')).Skip(2).Select(Def.Parse).ToArray();
        IEnumerable<string> Keys(params string[] families)=>defs.Where(d=>families.Contains(d.Family)).Select(d=>d.Key);
        EqualKeys(Readers.Keys(typeof(WeatherEventProfile)).Except(["Type","Impact","Thunder"]),
            Keys("Event","Vortex","Electric"),"WeatherEventProfile");
        EqualKeys(Readers.Keys(typeof(VortexTuning)),Keys("Impact"),"VortexTuning");
        EqualKeys(Readers.Keys(typeof(ThunderTuning)),Keys("Thunder"),"ThunderTuning");
        EqualKeys(Readers.Keys(typeof(WindLoadTuning)),Keys("Weather.WindLoad"),"WindLoadTuning");
        EqualKeys(Readers.Keys(typeof(TreeFallTuning)),Keys("Weather.TreeFall"),"TreeFallTuning");
        EqualKeys(Readers.Keys(Readers.ViewType("CloudSettings")),Keys("NexClouds"),"CloudSettings");
        foreach(var t in Readers.Types.Where(t=>WeatherEvents.Find(t)!=null))
        {
            string type=t.ToString();
            foreach(var d in defs.Where(d=>d.Family=="Event" || (type==Electric ?
                d.Family is "Electric" or "Thunder" : d.Family is "Vortex" or "Impact")))
                bindings.Add((d,"Weather."+type,[type]));
        }
        EqualKeys(Readers.Keys(typeof(WeatherIntervals)),Keys("Weather.Schedule"),"WeatherIntervals");
        foreach(var t in Readers.Types)
        {
            string type=t.ToString(),section="Weather."+type;
            bool clear=t==WeatherType.Clear;
            if(WeatherEvents.Find(t)==null)
                foreach(var d in defs.Where(d=>d.Family=="Event" && d.Group=="自动排程"))
                {
                    if(clear && d.Key is not ("Theaters" or "Weight" or "MinSeconds" or "MaxSeconds"))continue;
                    bindings.Add((d with { Family="Schedule", Gates=clear?[]:d.Gates },section,[type]));
                }
            foreach(var d in defs.Where(d=>d.Family=="Schedule"))
            {
                if(clear && !d.Key.StartsWith("Weight."))continue;
                bindings.Add((clear?d with { Gates=[] }:d,section,[type]));
            }
            foreach(var group in WeatherGroup.Defaults.Where(g=>g.Main==t))
            {
                string location=group.Climate switch {
                    WeatherClimate.Desert=>"沙漠",WeatherClimate.Snow=>"雪地",WeatherClimate.Volcanic=>"火山",_=>"常温与城市"};
                bindings.Add((new("Schedule","伴随天气",group.Key,location+" · 混合机会","%",
                    "主天气每场只抽一次。命中时整组同时启动，不满足条件的成员单独跳过。",
                    ["Enabled"]),section,[type]));
                bindings.Add((new("Schedule","伴随天气",group.MembersKey,location+" · 同场成员","",
                    "勾选可一起出现的天气。各自检查开启状态、票数、时段与落点，分别计时，最迟随主天气结束。",
                    ["Enabled"]),section,[type]));
            }
        }
        foreach(var d in defs.Where(d=>d.Family is not ("Event" or "Schedule" or "Vortex" or "Impact" or "Electric" or "Thunder")))
        {
            string[] applies=d.Family switch{
                "NexClouds"=>["Clear"],
                "Weather.TreeFall" or "Weather.WindLoad"=>Readers.Vortices,
                "Weather.View" when d.Key=="LensStrength"=>Readers.Types.Where(t=>
                    (float)Readers.Call(Readers.ViewType("WeatherOverlay"),"Moisture",t)>0 ||
                    WeatherRules.SnowLevel(t)>=0 || t is WeatherType.Sandstorm or WeatherType.DustDevil)
                    .Select(t=>t.ToString()).ToArray(),
                "AlliedRadar" or "AlliedConsole"=>Active,
                _=>All};
            bindings.Add((d,d.Family,applies));
        }
        foreach(var type in All)
            bindings.Add((new("AlliedRadar","雷达映射",type,"雷达信号模式","模式",
                "Online 正常，Rain 雨噪，Storm 周期断讯，Sand 沙扰，Jammed 持续干扰。",["Enabled"]),
                "AlliedRadar",[type]));
        var unitKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var (id,raw) in inputs.Rows)
        {
            var pair=id.Split('/',2);
            var section=Readers.WeightSections.FirstOrDefault(s=>s.Equals(pair[0],StringComparison.OrdinalIgnoreCase));
            if(section==null)continue;
            if(section!="Weather.Weight.Animal" && !unitKeys.Add(pair[1]))
                throw new InvalidDataException("步兵和载具表存在同名覆盖，请核对 "+id);
            string group=raw.Block.StartsWith("飞行单位")?"飞行单位与舰载机":raw.Block;
            string desc=section switch{
                "Weather.Weight.Animal"=>"按旧图集名覆盖。移除后优先回到型号重量，再回退到风柱动物重量。",
                "Weather.Weight.Vehicle"=>"按机体型号覆盖。移除后取单位自身 Weight，不改变常规碰撞质量。",
                _=>"按步兵或动物型号覆盖。移除后取各风柱的 InfantryWeight 或 AnimalWeight。"};
            bindings.Add((new("Weight",group==""?"抗风重量":group,pair[1],raw.Note==""?pair[1]:raw.Note,
                "相对重量",desc,[]),section,Readers.Vortices));
        }
        var known=bindings.Select(b=>b.Section+"/"+b.Def.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(known.Count!=bindings.Count)throw new InvalidDataException("字段表含重复注册项。");
        var unknown=inputs.Rows.Keys.Where(k=>(k.StartsWith("Weather.",StringComparison.OrdinalIgnoreCase)||
            k.StartsWith("NexClouds/",StringComparison.OrdinalIgnoreCase)) && !known.Contains(k)).ToArray();
        if(unknown.Length>0)throw new InvalidDataException("发现未收录的天气配置 "+string.Join(", ",unknown));
    }

    static string Reader(string family) => family switch
    {
        "Schedule" or "Weather.Schedule"=>"Nex.Core/WeatherTimetable.cs",
        "Impact" or "Thunder"=>Vortex,
        "Weight" or "Weather.TreeFall" or "Weather.WindLoad"=>Wind,
        "NexClouds"=>"Nex.Game/Modes/CloudSettings.cs",
        "Frontier"=>"Nex.Game/Frontier.cs",
        "AlliedConsole"=>"Nex.Game/AlliedConsoleRules.cs","AlliedRadar"=>Radar,
        "AlliedDrawer"=>"Nex.Core/DrawerRules.cs","AlliedAvionics"=>"Nex.Core/AvionicsRules.cs",
        "InlandWater" or "OceanOptics"=>"Nex.Game/WeatherOcean/"+family+".cs",
        _=>Config
    };
    static string[] Gates(string section,Def d)
    {
        List<string> deps=[..d.Gates];
        if(d.Family=="Impact")
        {
            deps.Insert(0,"Enabled");
            if(d.Key is not ("Interaction" or "LabPlacement"))deps.Insert(1,"Interaction");
        }
        if(d.Family is "NexClouds" or "AlliedRadar" && d.Key!="Enabled")deps.Insert(0,"Enabled");
        if(d.Family=="AlliedAvionics" && d.Key=="KeyWeather")deps.Add("TacticalKeys");
        return deps.Distinct().Select(s=>section+"/"+s).ToArray();
    }

    // 上下界取引擎在独立规则表中的真实夹取结果。双向试写还能发现未被读取的键。
    Readers.Snapshot Probe(Readers.Snapshot current,bool high)
    {
        var ini=new StringBuilder();
        foreach(var group in bindings.GroupBy(x=>x.Section))
        {
            ini.AppendLine("["+group.Key+"]");
            foreach(var (d,s,_) in group)
            {
                string v=current.Get(s,d.Key) switch
                {
                    bool=>high?"yes":"no",string[] when d.Key=="Theaters"=>high?"TEM":"SNO",
                    string[] when d.Key.StartsWith("MixMembers.")=>high?string.Join(',',MemberOptions(s,d.Key)):"",
                    string[]=>high?"id_b":"id_a",string=>high?"Jammed":"Online",
                    _=>high?"2147483647":"-2147483648"
                };
                ini.AppendLine(d.Key+"="+v);
            }
        }
        return new(UnitRules.ParseSections(ini.ToString()));
    }

    static string[] MemberOptions(string section,string key)=>
        WeatherGroup.Defaults.Single(g=>"Weather."+g.Main==section && g.MembersKey==key).Names();

    public void Build()
    {
        var defaults=new Readers.Snapshot();
        var current=new Readers.Snapshot(inputs.Local,inputs.Merged);
        Bind();
        var low=Probe(current,false);
        var high=Probe(current,true);
        foreach(var (d,s,applies) in bindings)
        {
            var key=d.Key;
            var id=s+"/"+key;
            var value=current.Get(s,key);
            var lo=low.Get(s,key);
            var hi=high.Get(s,key);
            if(Readers.Encode(lo)==Readers.Encode(hi))throw new InvalidDataException("边界探测异常 "+id);
            var kind=value switch{
                bool=>"boolean", int=>"integer", float=>"number", string[]=>"list",
                string=>"choice", null when d.Family=="Weight"=>"number",
                _=>throw new InvalidDataException($"无法识别类型 {id}")};
            string codec=kind switch{
                "boolean"=>"yesNo", "list"=>"csv", "choice"=>"enum",
                "integer" when d.Unit=="开关"=>"bit", _ when d.Family=="Weight"=>"weight", _=>"decimal"};
            bool numeric=kind is "integer" or "number";
            string? lower=key switch{
                "FirstGapMax"=>"FirstGapMin","GapMax"=>"GapMin",
                "MaxSeconds"=>"MinSeconds", "MaxIntensity"=>"MinIntensity", "LightningMax"=>"LightningMin", _=>null};
            string? upper=key=="CoreRadius"?"ForceRadius":null;
            string? reserved=key=="AnimalHealth"?"兼容字段。现有野生动物按单位生命值受伤。":
                id=="AlliedRadar/Clear"?"晴朗时 Weather.IsActive 为假，雷达跳过天气映射。":null;
            var row=inputs.Rows.GetValueOrDefault(id);
            if(d.Family=="Weight" && row!.Block=="飞行子体")reserved="飞弹未参与风柱飞行器捕获，保留原始型号重量。";
            Items.Add(new(id,d.Group,d.Label,d.Unit,d.Description,Inputs.Beta,s,key,applies,
                kind,codec,value,defaults.Get(s,key),numeric?lo:null,numeric?hi:null,
                row?.Value,row?.File,Reader(d.Family),Gates(s,d),
                kind=="choice"?RadarModes:key=="Theaters"?Theaters:key.StartsWith("MixMembers.")?MemberOptions(s,key):[],
                lower==null?null:s+"/"+lower,upper==null?null:s+"/"+upper,
                Reset:d.Family=="Weight"?"weightFallback":"engine",Reserved:reserved));
        }
        var test=RulesTable(Items);
        VerifyGame(new Readers.Snapshot(test),Items);
        // 恢复真实层叠状态，以便随后调用排程、海浪、环境光和音效函数。
        _=new Readers.Snapshot(inputs.Local,inputs.Merged);
    }
    public static Table RulesTable(IEnumerable<Setting> settings)
    {
        var ini=new StringBuilder();
        foreach(var section in settings.Where(x=>x.File==Inputs.Beta).GroupBy(x=>x.Section))
        {
            ini.AppendLine("["+section.Key+"]");
            foreach(var x in section)ini.AppendLine(x.Key+"="+x.Serialize(x.Value));
        }
        return UnitRules.ParseSections(ini.ToString());
    }
    public static void VerifyGame(Readers.Snapshot snapshot,IEnumerable<Setting> settings)
    {
        foreach(var x in settings.Where(x=>x.File==Inputs.Beta))
        {
            string actual=Readers.Encode(snapshot.Get(x.Section,x.Key)), expected=Readers.Encode(x.Value);
            if(actual!=expected) throw new InvalidDataException($"回读不一致 {x.Id} 预期 {expected}，实得 {actual}");
        }
    }
}
