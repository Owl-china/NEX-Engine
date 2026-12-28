namespace WeatherCatalog;

sealed record Edit(string File,string Section,string Key,string? Previous,string Next,string[] Ids);

// 这是离线回读及预览器，不对游戏文件执行写操作。整份补丁通过后才返回变更列表。
static class Validation
{
    static object? FromJson(Setting s,JsonElement input)
    {
        InvalidDataException Invalid()=>new($"参数 {s.Id} 需要 {s.Kind} 类型及合法范围。");
        if(!s.Writable)throw new InvalidDataException($"{s.Id} 为保留项。");
        switch(s.Kind)
        {
            case "boolean" when input.ValueKind is JsonValueKind.True or JsonValueKind.False:
                return input.GetBoolean();
            case "integer" when input.ValueKind==JsonValueKind.Number && input.TryGetInt32(out int n):
                return n;
            case "number" when input.ValueKind==JsonValueKind.Null && s.Codec=="weight":
                return null;
            case "number" when input.ValueKind==JsonValueKind.Number && input.TryGetSingle(out float f) && float.IsFinite(f):
                return f;
            case "choice" when input.ValueKind==JsonValueKind.String:
                return input.GetString();
            case "list" when input.ValueKind==JsonValueKind.Array:
                var a=input.EnumerateArray().Select(e=>e.ValueKind==JsonValueKind.String?e.GetString()!:throw Invalid()).ToArray();
                if(a.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=a.Length ||
                   a.Any(x=>!Regex.IsMatch(x,@"\A[A-Za-z0-9_.-]+\z")))throw Invalid();
                return Readers.Canonical(a);
            default:throw Invalid();
        }
    }

    public static void Check(IEnumerable<Setting> rows)
    {
        var entries=rows.ToDictionary(x=>x.Id,StringComparer.OrdinalIgnoreCase);
        foreach(var x in entries.Values)
        {
            void Fail(string msg) => throw new InvalidDataException($"{x.Id} {msg}");
            if(x.AppliesTo.Length==0||x.AppliesTo.Except(Settings.All).Any())Fail("适用天气无效。");
            if(x.Requires.Any(d=>!entries.ContainsKey(d)||d==x.Id))Fail("前置条件无效。");
            if(x.Value==null && x.Codec!="weight")Fail("缺少值。");
            if(x.Kind is "number" or "integer" && x.Value!=null)
            {
                double n=Convert.ToDouble(x.Value);
                double lo=x.Min==null?double.NegativeInfinity:Convert.ToDouble(x.Min);
                double hi=x.Max==null?double.PositiveInfinity:Convert.ToDouble(x.Max);
                if(x.MinId!=null)lo=Math.Max(lo,Convert.ToDouble(entries[x.MinId].Value));
                if(x.MaxId!=null)hi=Math.Min(hi,Convert.ToDouble(entries[x.MaxId].Value));
                if(!double.IsFinite(n)||n<lo||n>hi||(x.ExclusiveMin && n==lo))
                    Fail($"值 {n} 越界，有效范围 {(x.ExclusiveMin?"(":"[")}{lo}, {hi}]。");
            }
            if(x.Options.Length>0)
            {
                string[] tokens=x.Value is string[] list?list:[(string)x.Value!];
                if(tokens.Except(x.Options).Any())Fail($"可选值为 {string.Join(", ",x.Options)}。");
            }
            if(!File.Exists(x.Reader))Fail("未找到读取器 "+x.Reader);
        }
        foreach(var g in entries.Values.GroupBy(x=>(x.File,x.Section,x.Key)))
            if(g.First().Codec=="csv6"?!g.Select(r=>r.Component).Order().SequenceEqual(new int?[]{0,1,2,3,4,5}):g.Count()!=1)
                throw new InvalidDataException("地址发生冲突 "+g.Key);
    }

    public static Edit[] Changes(IEnumerable<Setting> rows,HashSet<string>? changed=null)
    {
        var edits=new List<Edit>();
        foreach(var g in rows.GroupBy(r=>(r.File,r.Section,r.Key)))
        {
            var altered=g.Where(r=>changed==null||changed.Contains(r.Id)).ToArray();
            if(altered.Length==0)continue;
            var first=g.First();
            string next;
            if(first.Codec=="csv6")
            {
                var ordered=g.OrderBy(x=>x.Component).ToArray();
                var parts=first.Raw?.Split(',')??ordered.Select(x=>x.Serialize(x.Default)).ToArray();
                foreach(var item in altered)parts[item.Component!.Value]=item.Serialize(item.Value);
                next=string.Join(',',parts);
            }
            else next=first.Serialize(first.Value);
            edits.Add(new(first.File,first.Section,first.Key,first.Raw,next,altered.Select(x=>x.Id).ToArray()));
        }
        return edits.ToArray();
    }

    // 模拟局部写回，保留文件其余字段。正式调试板应把变更应用到最新的原文，保留注释与换行。
    static string Merge(string source,IEnumerable<Edit> edits)
    {
        var parts=edits.GroupBy(x=>x.Section).ToDictionary(g=>g.Key,
            g=>g.ToDictionary(e=>e.Key,e=>e.Next,StringComparer.OrdinalIgnoreCase),StringComparer.OrdinalIgnoreCase);
        var result=new StringBuilder();
        string section="";
        void AppendMissing()
        {
            if(parts.Remove(section,out var pending))foreach(var kv in pending)result.AppendLine(kv.Key+"="+kv.Value);
        }
        foreach(var raw in source.Split('\n'))
        {
            var line=raw.Trim();
            if(line.StartsWith('[') && line.IndexOf(']')>1)
            {
                AppendMissing();
                section=line[1..line.IndexOf(']')].Trim();
            }
            int eq=line.IndexOf('=');
            if(eq>0 && parts.TryGetValue(section,out var p) && p.Remove(line[..eq].Trim(),out var value))
                result.AppendLine(line[..eq].Trim()+"="+value);
            else result.AppendLine(raw);
        }
        AppendMissing();
        foreach(var (absent,pairs) in parts)
        {
            result.AppendLine("["+absent+"]");
            foreach(var (k,v) in pairs)result.AppendLine(k+"="+v);
        }
        return result.ToString().Replace("\r\n","\n");
    }

    public static void RoundTrip(Inputs inputs,List<Setting> rows,Edit[] edits)
    {
        foreach(var group in edits.GroupBy(x=>x.File))
        {
            var file=group.Key;
            var simulated=Merge(inputs.Text(file),group);
            if(file==Inputs.Beta)
            {
                var merged=OriginalUnits.Compose(inputs.Text("rules/OriginalUnits.beta.ini")+"\n"+
                    inputs.Text("rules/OriginalBuildings.beta.ini"),simulated).Sections;
                Settings.VerifyGame(new Readers.Snapshot(inputs.Local,merged),rows);
            }
            else Related.Verify(file,simulated,rows);
        }
        _=new Readers.Snapshot(inputs.Local,inputs.Merged);
    }

    public static Edit[] Preview(Inputs inputs,List<Setting> source,string json)
    {
        using var file=JsonDocument.Parse(json);
        if(file.RootElement.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("预览输入需要一个以参数 ID 为键的 JSON 对象。");
        var index=source.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        HashSet<string> seen=[],changed=[];
        foreach(var prop in file.RootElement.EnumerateObject())
        {
            if(!seen.Add(prop.Name))throw new InvalidDataException("重复 ID "+prop.Name);
            if(!index.TryGetValue(prop.Name,out var original))throw new InvalidDataException("未知 ID "+prop.Name);
            var value=FromJson(original,prop.Value);
            if(Readers.Encode(original.Value)==Readers.Encode(value))continue;
            index[prop.Name]=original with{ Value=value };
            changed.Add(prop.Name);
        }
        var rows=index.Values.ToList();
        Check(rows);
        var edits=Changes(rows,changed);
        RoundTrip(inputs,rows,edits);
        return edits;
    }

    public static void CheckPanel(Dictionary<string,string> data)
    {
        var initial=Nex.Tools.Weather.WeatherPanelData.Parse(data[Export.Manifest],data[Export.Values]);
        var bound=initial.Weather.SelectMany(w=>initial.ForWeather(w.Id))
            .Select(c=>c.Field.Id).ToHashSet(StringComparer.Ordinal);
        var ids=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(data[Export.Values])!;
        if(!bound.SetEquals(ids.Keys))throw new InvalidDataException("调试板可见参数不完整。");
        var changed=initial.WithChanges(data[Export.Sample]);
        var modified=changed.WithChanges("""
            {
                "Weather.FireWhirl/AircraftCrash":false,
                "Weather.Tornado/ForceRadius":1.5,
                "Weather.Tornado/CoreRadius":1.3,
                "Weather.Tornado/MinSeconds":38,
                "Weather.Tornado/MaxSeconds":40,
                "Weather.Tornado/CrashTypes":[],
                "Weather.Tornado/Vehicles":false
            }
            """);
        var restored=initial.WithChanges(modified.ToPreset());
        if(restored["Weather.FireWhirl/HelicopterRecoveryChance"].Available ||
            restored["Weather.Tornado/NoseCrash"].Available ||
            restored["Weather.Tornado/CoreRadius"].Upper!=1.5 ||
            restored["Weather.Tornado/MaxSeconds"].Lower!=38 ||
            restored["Weather.Tornado/CrashTypes"].Value.GetArrayLength()!=0 ||
            restored["Weather.DustDevil/HelicopterRecoveryChance"].Value.GetDouble()!=65 ||
            restored["Weather.Tornado/AnimalHealth"].Available)
            throw new InvalidDataException("调试板依赖、范围或预设恢复验证失败。");
        foreach(var patch in new[]{
            "{\"Weather.Tornado/ForceRadius\":1,\"Weather.Tornado/CoreRadius\":2}",
            "{\"Weather.Tornado/AnimalHealth\":12}","{\"unknown\":false}",
            "{\"NexClouds/Enabled\":true}","{\"Weather.FireWhirl/Theaters\":[\"LUN\"]}"})
        {
            try{initial.WithChanges(patch);}
            catch(InvalidDataException){continue;}
            throw new InvalidDataException("调试板漏过无效输入 "+patch);
        }
        Console.WriteLine($"C# 调试板读取器核对通过，共 {initial.Weather.Count} 个天气页面、{bound.Count} 个可写 ID。");
    }

    // 在两个相反方向上试写每个可写 ID。只在显式的 --self-test 中执行。
    public static int ExerciseAll(Inputs inputs,List<Setting> rows)
    {
        var writable=rows.Where(r=>r.Writable).ToArray();
        var touched=new HashSet<string>();
        foreach(bool high in new[]{false,true})
        {
            object? Endpoint(Setting s) => s.Kind switch{
                "boolean"=>high, "choice"=>high?s.Options.Last():s.Options.First(),
                "list" when !high=>Array.Empty<string>(),
                "list"=>s.Options.Length==0?new[]{"gtnk","htnk"}:s.Options,
                _=>high?s.Max??35f:s.ExclusiveMin?.05f:s.Min
            };
            var patch=writable.ToDictionary(s=>s.Id,Endpoint);
            var edits=Preview(inputs,rows,JsonSerializer.Serialize(patch));
            foreach(var edit in edits)touched.UnionWith(edit.Ids);
        }
        var reset=writable.Where(r=>r.Codec=="weight").ToDictionary(r=>r.Id,r=>(float?)null);
        var fallback=Preview(inputs,rows,JsonSerializer.Serialize(reset));
        if(fallback.Any(edit=>edit.Next!="default"))throw new InvalidDataException("重量回退编码异常。");
        var uncovered=writable.Select(s=>s.Id).Except(touched).ToArray();
        if(uncovered.Length>0)throw new InvalidDataException("未触及预期键 "+string.Join(", ",uncovered));
        return touched.Count;
    }

    public static void SelfTest(Inputs inputs,List<Setting> rows)
    {
        Check(rows);
        foreach(var file in Related.Files)Related.Verify(file,inputs.Text(file),rows);
        RoundTrip(inputs,rows,Changes(rows));
        // 除正常读取外，验证六列合并、新增缺省行、空列表、关闭开关、复飞百分比与跨文件调整。
        string valid="""
        {
          "Weather.DustDevil/HelicopterRecoveryChance": 63.5,
          "Weather.Tornado/CrashTypes": [],
          "Weather.FireWhirl/AircraftCrash": false,
          "AlliedRadar/Aurora": "Sand",
          "Weather.Waterspout/Theaters": ["TEM","SNO"],
          "NexClouds/SunTrack": 0,
          "climate/Weather/Rain/Steam": 0.3,
          "climate/Weather/Rain/Arc": 0.4,
          "climate/Weather/Aurora/Wind": 0.2,
          "terrain/Air/Wind": -27,
          "pulses/Ash/Grains": 701,
          "ember/Ember/FollowAmbient": false,
          "death/Defaults/Fall.WindResponse": 1.25
        }
        """;
        var edits=Preview(inputs,rows,valid);
        var rain=edits.SingleOrDefault(x=>x.Section=="Weather"&&x.Key=="Rain");
        if(rain!=null && rain.Next.Split(',').Length!=6)throw new InvalidDataException("六列向量合并失败。");
        if(Preview(inputs,rows,"{}").Length!=0)throw new InvalidDataException("空补丁应没有变更。");
        string[] invalid=[
            "{\"Weather.Tornado/HelicopterRecoveryChance\":101}",
            "{\"Weather.Tornado/Enabled\":\"no\"}",
            "{\"Weather.Tornado/AnimalHealth\":1}",
            "{\"Weather.DustDevil/MinSeconds\":80,\"Weather.DustDevil/MaxSeconds\":10}",
            "{\"Weather.Waterspout/ForceRadius\":1,\"Weather.Waterspout/CoreRadius\":2}",
            "{\"Weather.Tornado/Theaters\":[\"LUN\"]}",
            "{\"Weather.Tornado/CrashTypes\":[\"a,b\"]}",
            "{\"NexClouds/Enabled\":0.5}",
            "{\"AlliedRadar/Rain\":\"fake\"}",
            "{\"climate/Weather/ArcMin\":31,\"climate/Weather/ArcMax\":30}",
            "{\"climate/Weather/Rain/Arc\":2}",
            "{\"death/Defaults/Fall.ReferenceMass\":0}",
            "{\"NexClouds/Seed\":0,\"NexClouds/Seed\":1}",
            "{\"Weather.Rain/Intensity\":0.5}"];
        foreach(var s in invalid)
        {
            try{Preview(inputs,rows,s);}
            catch(InvalidDataException){continue;}
            throw new InvalidDataException("意外允许了无效输入 "+s);
        }
    }
}
