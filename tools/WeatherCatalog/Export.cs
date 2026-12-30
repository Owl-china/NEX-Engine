using System.Text.Encodings.Web;

namespace WeatherCatalog;

static class Export
{
    public const string Output="docs/WeatherCatalog";
    public const string Manifest="weather-catalog.json";
    public const string Values="weather-values.json";
    public const string Schema="weather-values.schema.json";
    public const string Sample="changes.example.json";
    public const string Flat="weather-parameters.csv";
    public static readonly JsonSerializerOptions Json=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented=true,
        NewLine="\n"
    };
    static string Stringify(object value)=>JsonSerializer.Serialize(value,Json)+"\n";
    static string Csv(List<Setting> rows)
    {
        static string Cell(string? s)=>"\""+(s??"").Replace("\"","\"\"")+"\"";
        static string Value(object? value)=>value==null?"":Readers.Encode(value);
        var result=new StringBuilder("\uFEFF");
        void Line(params string?[] cells)=>result.Append(string.Join(',',cells.Select(Cell))).Append("\r\n");
        Line("参数ID","适用天气","分组","显示名","生效值","单位","最小值","最大值","默认值","控件","数据类型",
            "可写","原始值","原文件","目标文件","分节","键","分量序号","分量","编码","前置项","选项","动态下限",
            "动态上限","建议步长","重置方式","说明","保留原因","读取器");
        foreach(var x in rows)
            Line(x.Id,string.Join(',',x.AppliesTo),x.Group,x.Label,Value(x.Value),x.Unit,Value(x.Min),Value(x.Max),
                Value(x.Default),x.Editor,x.Kind,x.Writable?"是":"否",x.Raw,x.Origin,x.File,x.Section,x.Key,x.Component?.ToString(),
                x.ComponentName,x.Codec,string.Join(',',x.Requires),string.Join(',',x.Options),x.MinId,x.MaxId,
                Value(x.SuggestedStep),x.Reset,x.Description,x.Reserved,x.Reader);
        return result.ToString();
    }

    static JsonObject ValueSchema(List<Setting> rows, List<WeatherInfo> weather)
    {
        var names=weather.ToDictionary(x=>x.Id,x=>x.Label);
        var properties=new JsonObject();
        foreach(var x in rows.Where(x=>x.Writable))
        {
            var rule=new JsonObject
            {
                ["title"]=x.AppliesTo.Length==1 ? names[x.AppliesTo[0]]+" · "+x.Label:x.Label,
                ["description"]=x.Description,
                ["type"]=x.Kind switch{"list"=>"array","choice"=>"string",_=>x.Kind},
                ["x-group"]=x.Group,["x-unit"]=x.Unit,["x-editor"]=x.Editor
            };
            if(x.Default!=null||x.Codec=="weight")rule["default"]=JsonSerializer.SerializeToNode(x.Default);
            if(x.SuggestedStep!=null)rule["x-step"]=x.SuggestedStep;
            if(x.Requires.Length>0)rule["x-requires"]=JsonSerializer.SerializeToNode(x.Requires);
            if(x.Codec=="weight")rule["type"]=new JsonArray("number","null");
            if(x.Kind=="list")
            {
                var item=new JsonObject{["type"]="string",["pattern"]="^[A-Za-z0-9_.-]+$"};
                if(x.Options.Length>0)item["enum"]=JsonSerializer.SerializeToNode(x.Options);
                rule["items"]=item;
                rule["uniqueItems"]=true;
            }
            else if(x.Options.Length>0)rule["enum"]=JsonSerializer.SerializeToNode(x.Options);
            if(x.Min!=null)rule[x.ExclusiveMin?"exclusiveMinimum":"minimum"]=JsonSerializer.SerializeToNode(x.Min);
            if(x.Max!=null)rule["maximum"]=JsonSerializer.SerializeToNode(x.Max);
            if(x.MinId!=null)rule["x-minId"]=x.MinId;
            if(x.MaxId!=null)rule["x-maxId"]=x.MaxId;
            properties.Add(x.Id,rule);
        }
        return new JsonObject
        {
            ["$schema"]="https://json-schema.org/draft/2020-12/schema",
            ["title"]="NEX Beta 天气参数预设与局部补丁 v1",
            ["description"]="可省略未改字段。跨字段范围和不区分大小写的重复型号另用 --preview 验证。",
            ["type"]="object",["additionalProperties"]=false,["properties"]=properties
        };
    }

    public static Dictionary<string,string> Generate(Inputs inputs,List<Setting> settings)
    {
        var weather=Profiles.Read(inputs,settings);
        var runtime=Profiles.Runtime();
        var constants=Profiles.Code(inputs);
        var quality=Profiles.Quality();
        var pools=Profiles.Pools();
        var allowed=settings.Where(r=>r.Writable).ToList();
        var values=allowed.ToDictionary(x=>x.Id,x=>x.Value,StringComparer.Ordinal);
        var counts=new{
            weather=weather.Count,settings=settings.Count,writable=allowed.Count,reserved=settings.Count-allowed.Count,
            addresses=settings.Select(x=>(x.File,x.Section,x.Key)).Distinct().Count(),
            explicitSettings=settings.Count(x=>x.Explicit),inherited=settings.Count(x=>!x.Explicit),
            weights=settings.Count(x=>x.Codec=="weight"),runtime=runtime.Length,codeReferences=constants.Count,
            quality=quality.Length,pools=pools.Length};
        var catalogue=new{
            version=1,engine="NEX Engine",configuration="Beta",locale="zh-CN",counts,
            presets=new{values=Values,schema=Schema,example=Sample},
            optionLabels=new{
                theaters=new Dictionary<string,string>{{"TEM","常温"},{"URB","城市"},{"SNO","雪地"},{"DES","沙漠"},{"VOL","火山"},{"LUN","月面"}},
                radar=new Dictionary<string,string>{{"Online","正常"},{"Rain","雨噪"},{"Storm","周期断讯"},{"Sand","沙尘干扰"},{"Jammed","持续干扰"}},
                quality=new Dictionary<string,string>{{"VeryLow","极低"},{"Low","低"},{"Medium","中"},{"High","高"},{"Ultra","超高"}},
                surface=new{any="不限",land="陆地",water="水面"}
            },
            weather,
            settings,
            runtime,
            surfaceSamples=Profiles.SurfaceData(),
            pools,
            quality,
            codeReferences=constants,
            weightTemplates=Readers.WeightSections.Select(section=>new{
                file=Inputs.Beta,section,key=section.EndsWith("Animal")?"atlas":"ProfileType",
                legacy=section.EndsWith("Animal"),min=.01f,max=128f,reset="default"
            }),
            notes=new[]{
                "按 settings[].id 关联值和控件。仅 writable=true 的记录可加入预设。",
                "requires 列出前置开关或正值条件，供界面提示。禁用时保留当前值。",
                "同一 file、section、key 的 csv6 项需合并成一行，component 从 0 开始。",
                "runtime 属于当前场景控制。weather、pools、quality、surfaceSamples、codeReferences 为只读快照。",
                "surfaceSamples 记录满强度下独立计算的 1 秒地表变化及白天从干地开始 10、30、60 秒后的水洼水位。",
                "tickets 为全天有陆有水基础票数。实时按时段、地表和风柱占用归一化。月面无抽选。",
                "Mix.地形 为主天气的单次混合概率。MixMembers.地形 指定整组成员，满足各自条件的成员可同时生效。",
                "CooldownSeconds 为淡出后的区域冷却。火山地形普通降水和酸雨使用独立开关。"
            }
        };
        // 全量预设也是合法补丁。若完全相同，不应产生任何写回。
        string preset=Stringify(values);
        if(Validation.Preview(inputs,settings,preset).Length!=0)
            throw new InvalidDataException("预设序列化丢失了信息。");
        var manifest=Stringify(catalogue);
        using var doc=JsonDocument.Parse(manifest);
        var back=doc.RootElement.GetProperty("settings").EnumerateArray().Select(x=>x.GetProperty("id").GetString());
        if(!back.SequenceEqual(settings.Select(x=>x.Id)))throw new InvalidDataException("目录顺序或 ID 不一致。");
        var hint=Stringify(new Dictionary<string,object>
        {
            ["Weather.DustDevil/HelicopterRecoveryChance"]=65,
            ["Weather.View/LensStrength"]=.92f,
            ["climate/Weather/Rain/Steam"]=.65f
        });
        _=Validation.Preview(inputs,settings,hint);
        Console.WriteLine(JsonSerializer.Serialize(counts));
        return new(){
            [Manifest]=manifest,[Values]=preset,[Schema]=Stringify(ValueSchema(settings,weather)),
            [Sample]=hint,[Flat]=Csv(settings)
        };
    }

    public static int Publish(string path,Dictionary<string,string> data,bool check)
    {
        string folder=Path.GetFullPath(path);
        if(!check)Directory.CreateDirectory(folder);
        int mismatches=0;
        foreach(var (file,content) in data)
        {
            string dest=Path.Combine(folder,file);
            byte[] bytes=Encoding.UTF8.GetBytes(content);
            bool same=File.Exists(dest) && File.ReadAllBytes(dest).AsSpan().SequenceEqual(bytes);
            if(same)continue;
            if(check)
            {
                Console.Error.WriteLine($"需更新 {file}");
                mismatches++;
                continue;
            }
            var temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllBytes(temp,bytes);
                File.Move(temp,dest,true);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
            Console.WriteLine($"已输出 {file}");
        }
        if(mismatches>0)return 2;
        Console.WriteLine(check?"已核对全部数据文件。":"已生成并回读天气参数。");
        return 0;
    }
}
