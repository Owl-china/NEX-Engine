using System.Collections;
namespace WeatherCatalog;

// 这里仅登记与天气相连的配置段。喷发节奏、武器、非气象的死亡动作不属于调试范围。
static class Related
{
    public const string Death="rules/DeathTypes.ini";
    const string Asset="Nex.Game/Assets/Volcanic/";
    const string Air=Asset+"terrain-activity.ini", Ash=Asset+"eruption-pulses.ini";
    const string Frontier=Asset+"frontier-volcano.ini";
    const string Climate=Settings.Climate;
    const string Volcano="Nex.Game/Volcanoes/";
    public static readonly string[] Files=[Climate,Air,Ash,Frontier,Death];
    static readonly string[] windy=Readers.Types.Where(t=>WindForces.Strength(t,1)>0).Select(t=>t.ToString()).ToArray();
    static readonly string[] snow=Readers.Types.Where(t=>WeatherRules.SnowLevel(t)>=0).Select(t=>t.ToString()).ToArray();
    sealed record Slot(string Name,string Label,string Unit,float Min,float Max,string Help);
    static readonly Slot[] Slots=[
        new("Steam","接触蒸汽","倍率",0,2,"雨雪等接触熔岩时的蒸汽响应。"),
        new("Rim","薄边提前结壳","秒",0,5,"薄层熔岩的边缘提前结壳时间。"),
        new("Heat","熔岩保温","倍率",.6f,1.5f,"1 维持原有保温表现。"),
        new("Wind","风力附加量","倍率",0,2,"影响飞石风偏和火山灰平流。"),
        new("Sand","沙尘混色","比例",0,1,"对火山灰施加沙尘色。"),
        new("Arc","云内闪光强度","比例",0,1,"仅影响火山云局部闪光。")];

    // 原文件中的 # 注释不属于值。按文件、节名和键名定位，忽略行号变化。
    public static Table Parse(string text) =>
        UnitRules.ParseSections(string.Join('\n',text.Split('\n').Select(s=>s.Split('#',2)[0])));
    static object Create(string type,params object[] args)
    {
        var ctor=Readers.ViewType(type).GetConstructors(Readers.Any).Single(x=>{
            var p=x.GetParameters();
            return p.Length>=args.Length && p.Take(args.Length).Select((a,i)=>a.ParameterType.IsInstanceOfType(args[i])).All(v=>v)
                && p.Skip(args.Length).All(a=>a.HasDefaultValue);
        });
        return ctor.Invoke([..args,..ctor.GetParameters().Skip(args.Length).Select(v=>v.DefaultValue)]);
    }
    static object Field(object o,string name)=>o.GetType().GetField(name,Readers.Any)?.GetValue(o)
        ?? throw new InvalidDataException("缺少字段 "+o.GetType().Name+"."+name);
    static object? Normalize(object? v)
    {
        if(v is bool b)return b?1:0;
        return v;
    }

    public static void Add(Inputs inputs,List<Setting> rows)
    {
        var all=Settings.All;
        string file=Climate,reader=Volcano+"EruptionClimate.cs",section="Thaw",prefix="climate",group="融雪和回填";
        var tables=Files.ToDictionary(f=>f,f=>Parse(inputs.Text(f)));
        var climate=Create("EruptionClimate",(object)inputs.Text(Climate).Split('\n'));
        void Add(string key,string name,string unit,object? min,object? max,string desc,object? fallback=null,
            string[]? applies=null,string[]? gates=null,string? minId=null,string? mapsTo=null)
        {
            var raw=tables[file][section].GetValueOrDefault(key);
            var id=prefix+"/"+section+"/"+key;
            string kind=unit=="开关" && file==Frontier?"boolean":min is int?"integer":"number";
            string codec=kind=="boolean"?"yesNo":unit=="开关"?"bit":"decimal";
            object? value=raw==null?fallback:kind switch{
                "boolean"=>raw.ToLowerInvariant() is "yes" or "true" or "1",
                "integer"=>int.Parse(raw,CultureInfo.InvariantCulture),
                _=>float.Parse(raw,CultureInfo.InvariantCulture)};
            if(file==Climate && !Equals(value,Normalize(Field(climate,mapsTo??key))))
                throw new InvalidDataException("气象读取器不匹配 "+id);
            rows.Add(new(id,group,name,unit,desc,file,section,key,applies??all,kind,codec,value,fallback,
                min,max,raw,raw==null?null:file,reader,gates??(file==Climate && key!="Enabled"?
                ["climate/"+section+"/Enabled"]:[]),[],minId,Reset:fallback==null?"required":
                file==Frontier&&key=="AshDensity"?"inherit":"engine"));
        }
        Add("Enabled","熔岩融雪开关","开关",0,1,"关闭时不模拟供热融雪和回填。",mapsTo:"Thaw");
        Add("MeltSeconds","融雪耗时","秒",.1f,30f,"受热积雪完全融化所需的时间。",mapsTo:"Melt");
        Add("ResidualSeconds","余热持续时间","秒",0f,120f,"停止供热后仍阻止回填的时长。",mapsTo:"Residual");
        Add("Rim","火口受热半径","倍率",1f,2.5f,"相对于熔池半径的倍率。");
        Add("Bank","熔岩流道受热半宽","倍率",1f,5f,"相对于流道半宽的倍率。");
        Add("Fringe","额外融雪半宽","投影像素",0f,80f,"额外向两侧融雪的距离。");
        Add("Refill","降雪回填速率","倍率",0f,5f,"结合实时降雪等级和强度回填。",applies:snow);
        Add("ContactSteam","初次接触蒸汽","倍率",0f,2f,"熔岩接触到新积雪时的蒸汽强度。");
        section="Weather";group="火山气象";
        Add("Enabled","火山气象联动","开关",0,1,"控制天气对火山的局部作用。",mapsTo:"Weather");
        Add("Response","气象响应时间","秒",.05f,15f,"天气改变后向新参数平滑过渡。");
        Add("DriftRadius","飞石最大风偏","投影像素",0f,30f,"受风飞石的最大水平位移。");
        Add("DriftAcceleration","飞石最大风加速度","投影像素/秒²",0f,60f,"飞石风偏的基础加速度。",mapsTo:"Acceleration");
        Add("ArcMin","云内闪光最短间隔","秒",.6f,60f,"间隔仅对启用闪光的天气有意义。");
        Add("ArcMax","云内闪光最长间隔","秒",.6f,60f,"不得小于最短间隔。",minId:"climate/Weather/ArcMin");
        Add("ArcSeconds","单次云内闪光时长","秒",.05f,.5f,"只作用于火山灰云内的局部光照。");
        var baseline=Readers.Static(Readers.ViewType("VentWeather"),"Clear");
        var effects=(IDictionary)Field(climate,"_weather");
        foreach(var name in Settings.Active)
        {
            var state=effects[Enum.Parse<WeatherType>(name)]??baseline;
            var raw=tables[file][section].GetValueOrDefault(name);
            for(int i=0;i<Slots.Length;i++)
            {
                var slot=Slots[i];
                rows.Add(new("climate/Weather/"+name+"/"+slot.Name,"分天气火山响应",slot.Label,slot.Unit,slot.Help,
                    file,section,name,[name],"number","csv6",Readers.Value(state,slot.Name),Readers.Value(baseline,slot.Name),
                    slot.Min,slot.Max,raw,raw==null?null:file,reader,["climate/Weather/Enabled"],[],
                    Component:i,ComponentName:slot.Name,Reset:"clearComponent"));
            }
        }
        section="Air";group="火山局部大气";prefix="terrain";file=Air;reader=Volcano+"TerrainActivity.cs";
        Add("Ash","局部降灰预算","粒/区",0,100,"每 256 × 256 原比例像素区域的降灰数量。",26);
        Add("Embers","局部余烬预算","粒/区",0,100,"每 256 × 256 原比例像素区域的余烬数量。",17);
        Add("Wind","局部横风速度","投影像素/秒",-120,120,"正负值表示相反方向，仅作用于火山区。",21);
        Add("Refraction","空气热折射","%",0,200,"高和超高画质的局部热折射。",110);
        section="Ash";group="喷发灰云";prefix="pulses";file=Ash;reader=Volcano+"PulseTrain.cs";
        Add("Column","灰柱密度","倍率",0f,2f,"火山喷发灰柱强度。",1f);
        Add("Fallout","落灰强度","倍率",0f,2f,"火山灰回落强度。",1f);
        Add("Veil","灰幕密度","倍率",0f,2f,"火山灰幕的强度。",1f);
        Add("EmberLight","灰云夜间受光","比例",0f,1f,"中档以上由熔岩照亮灰云。",.72f);
        Add("AshWind","灰云顺风速度","投影像素/秒",0f,150f,"实际速度乘以 1 加火山气象风力附加量。",69f);
        Add("Suspension","细灰悬浮时长","秒",6f,24f,"悬浮时间基准。",16f);
        Add("Grains","标准脉冲细灰上限","粒",0,1400,"按画质档位调整可见数量。",820);
        section="Frontier";group="前哨火山布局";prefix="ember";file=Frontier;reader="Nex.Game/Frontier.cs";
        Add("AshDensity","烬冠喷灰密度覆盖","%",0,150,"仅限烬冠布局，覆盖前哨基础喷灰密度。",
            rows.Single(x=>x.Id=="Frontier/AshDensity").Value);
        section="Ember";reader=Volcano+"FrontierVolcano.cs";
        Add("FixedLight","固定山体光照","开关",null,null,"开启后山体不接收动态直射、云影、点光和闪电。",true);
        Add("FollowAmbient","山体跟随环境色","开关",null,null,"固定山体随环境光变化，熔岩仍自发光。",true,
            gates:["ember/Ember/FixedLight"]);
        file=Death;reader="Nex.Core/DeathTypes/DeathTypes.cs";prefix="death";group="失控坠机风力";
        foreach(string part in tables[file].Keys.Where(s=>s=="Defaults"||s.StartsWith("Type.")))
        {
            section=part;
            bool Present(string k)=>part=="Defaults"||tables[Death][part].ContainsKey(k);
            if(Present("Fall.Mass"))Add("Fall.Mass","坠机质量覆盖","相对重量",0f,null,
                "0 读取机体自身重量。会同时影响非天气坠机的惯性。",0f,windy);
            if(Present("Fall.ReferenceMass"))Add("Fall.ReferenceMass","坠机参考质量","相对重量",0f,null,
                "必须大于 0。用于计算坠机风偏与冲击视觉。",3.5f,windy);
            if(Present("Fall.WindResponse"))Add("Fall.WindResponse","失控机体受风","系数",0f,null,
                "机体失控后的全局风响应。独立于风柱卷吸。",0f,windy);
            if(Present("Fragments.WindResponse"))Add("Fragments.WindResponse","坠机碎片受风","系数",0f,null,
                "空中解体碎片对全局风的响应。",0f,windy);
        }
        foreach(var (source,sec) in new[]{(Climate,"Thaw"),(Climate,"Weather"),(Air,"Air"),(Ash,"Ash")})
        {
            var unknown=tables[source][sec].Keys.Except(rows.Where(x=>x.File==source && x.Section==sec)
                .Select(x=>x.Key),StringComparer.OrdinalIgnoreCase);
            if(unknown.Any())throw new InvalidDataException("发现新联动项 "+string.Join(',',unknown));
        }
    }
    public static void Verify(string file,string text,IEnumerable<Setting> items)
    {
        void Check(Setting row,object? actual)
        {
            if(Readers.Encode(row.Value)!=Readers.Encode(actual))
                throw new InvalidDataException($"联动配置回读不一致 {row.Id} {row.Value} / {actual}");
        }
        var subset=items.Where(x=>x.File==file).ToList();
        switch(file)
        {
            case Climate:
                var obj=Create("EruptionClimate",(object)text.Split('\n'));
                var map=(IDictionary)Field(obj,"_weather");
                foreach(var x in subset)
                {
                    if(x.ComponentName is {} slot)
                    {
                        var vector=map[Enum.Parse<WeatherType>(x.Key)]??Readers.Static(Readers.ViewType("VentWeather"),"Clear");
                        Check(x,Readers.Value(vector,slot));
                    }
                    else Check(x,Normalize(Field(obj,x.Key switch{
                        "Enabled"=>x.Section,"MeltSeconds"=>"Melt","ResidualSeconds"=>"Residual",
                        "DriftAcceleration"=>"Acceleration",_=>x.Key})));
                }
                break;
            case Air:
                var fx=Readers.Call(Readers.ViewType("TerrainActivityRules"),"Parse",text);
                foreach(var x in subset)
                {
                    object v=Field(fx,x.Key);
                    Check(x,x.Key=="Refraction"?(int)MathF.Round((float)v*100):v);
                }
                break;
            case Ash:
                var modes=(Array)Readers.Call(Readers.ViewType("Ra2Game+WaveTrain"),"Load",text.Split('\n'),0);
                foreach(var mode in modes)foreach(var x in subset)Check(x,Field(mode!,x.Key));
                break;
            case Frontier:
                var mountain=Create("FrontierVolcano",text);
                var scene=Readers.Component("Frontier",[Parse(text)]);
                foreach(var x in subset)Check(x,x.Section=="Ember"?Field(mountain,x.Key):Readers.Value(scene,x.Key));
                break;
            case Death:
                typeof(DeathTypes).GetMethod("LoadIni",Readers.Any)!.Invoke(null,[text]);
                var types=(IDictionary)Readers.Value(Readers.Static(typeof(DeathTypes),"Active"),"Types");
                var table=Parse(text);
                foreach(var x in subset)
                    foreach(var (name,values) in table.Where(p=>p.Key.StartsWith("Type.")))
                    {
                        if(x.Section!=name && (x.Section!="Defaults"||values.ContainsKey("Base")||values.ContainsKey(x.Key)))continue;
                        var path=x.Key.Split('.');
                        Check(x,Readers.Value(Readers.Value(types[name[5..]]!,path[0]),path[1]));
                    }
                break;
            default:throw new InvalidDataException(file);
        }
    }
}
