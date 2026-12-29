using Nex.Tools.Weather;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nex.Tools;

// The original INI line remains the unit of persistence. A climate line has six
// separate controls but only one editor value, one backup entry and one write.
sealed class WeatherLine(WeatherBook owner,Field row,WeatherField[] parts,string inherited)
{
    public Field Row {get;}=row;
    public WeatherField[] Parts {get;}=parts;
    public string Inherited()=>inherited;
    public void Validate(string raw)=>owner.ValidateLine(this,raw);
    public string[] Tokens(string raw)
    {
        if(Parts.Length==1)return [raw];
        var values=raw.Split(',');
        if(values.Length!=Parts.Length)throw new InvalidDataException(Row.Address+" 需要六个气象分量。");
        return values;
    }
    public string Join(WeatherPanelData panel, WeatherPanelData initial)
    {
        var values=Tokens(Row.Original);
        foreach(var field in Parts)
        {
            var v=panel[field.Id].Value;
            if(!WeatherBook.Same(field,v,initial[field.Id].Value))
                values[field.Component??0]=WeatherBook.Encode(field,v);
        }
        return string.Join(',',values);
    }
}

sealed partial class WeatherBook
{
    public const string Module="Weather";
    public const string Configuration="docs/WeatherCatalog/weather-catalog.json";
    static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
    static readonly JsonSerializerOptions Pretty=new(){WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    readonly Dictionary<string,WeatherLine> lines=new(StringComparer.Ordinal);
    readonly Dictionary<string,Source> files;
    readonly List<WeatherLine> physical=[];
    readonly WeatherPanelData catalog;
    public readonly WeatherPanelData Initial;
    public WeatherPanelData Current {get;private set;}
    public readonly List<Page> Pages=[];
    public readonly Dictionary<string,WeatherField> Definitions;
    public readonly bool Embedded;
    public readonly string CatalogPath;
    public WeatherLine Line(string id)=>lines[id];
    public Field SourceOf(string id)=>lines[id].Row;
    public IEnumerable<string> PendingIds=>Definitions.Values.Where(f=>f.Writable &&
        !Same(f,Initial[f.Id].Value,Current[f.Id].Value)).Select(f=>f.Id);

    public WeatherBook(Store store)
    {
        CatalogPath=Path.Combine(store.Root,Configuration);
        string json;
        if(File.Exists(CatalogPath))json=File.ReadAllText(CatalogPath);
        else
        {
            using var stream=typeof(WeatherBook).Assembly.GetManifestResourceStream("Nex.weather-catalog.json")
                ??throw new FileNotFoundException("缺少天气目录。请在工程根目录运行 dotnet run -c Beta --project tools/WeatherCatalog -- --out");
            using var reader=new StreamReader(stream);
            json=reader.ReadToEnd();
            Embedded=true;
        }
        catalog=WeatherPanelData.Parse(json);
        Definitions=catalog.Root.GetProperty("settings").Deserialize<WeatherField[]>(Json)!.ToDictionary(f=>f.Id,StringComparer.Ordinal);
        files=store.Files.ToDictionary(f=>Path.GetRelativePath(store.Root,f.PathName).Replace('\\','/'),Store.Eq);
        var raw=new Dictionary<string,object?>();
        foreach(var fileGroup in Definitions.Values.GroupBy(d=>d.File,Store.Eq))
        {
            if(!files.TryGetValue(fileGroup.Key,out var src)||src.Json)
                throw new InvalidDataException("天气目录缺少数据文件 "+fileGroup.Key);
            var byKey=src.Fields.ToLookup(f=>f.Section+"\0"+f.Key,Store.Eq);
            foreach(var group in fileGroup.GroupBy(d=>d.Section+"\0"+d.Key,Store.Eq))
            {
                var fields=group.OrderBy(d=>d.Component).ToArray();
                var item=fields[0];
                if(!SafeName(item.Section)||!SafeName(item.Key) ||
                    (item.Codec=="csv6" ? fields.Length!=6 || fields.Where((d,i)=>d.Component!=i||d.Codec!="csv6").Any() :
                        fields.Length!=1 || item.Component!=null))
                    throw new InvalidDataException("天气字段的写入地址无效 "+item.Id);
                var found=byKey[group.Key].ToArray();
                if(found.Length>1)throw new InvalidDataException("天气配置中存在重复键 "+item.Id);
                var row=found.FirstOrDefault();
                string fallback=Fallback(fields);
                if(row==null)
                {
                    if(item.Reset=="required")throw new InvalidDataException("天气配置缺少必填键 "+item.Id);
                    row=new Field(src,item.Section,item.Key,fallback,src.Bytes.Length,0){Virtual=true};
                    src.Fields.Add(row);
                }
                var binding=new WeatherLine(this,row,fields,fallback);
                row.Weather=binding;
                physical.Add(binding);
                foreach(var d in fields)lines.Add(d.Id,binding);
                ReadLine(binding,row.Value,raw);
            }
        }
        Initial=Current=catalog.WithChanges(JsonSerializer.Serialize(raw));
        BuildPages();
    }
    static bool SafeName(string text)=>Regex.IsMatch(text,@"\A[A-Za-z0-9_.-]+\z");
    string Fallback(WeatherField[] fields)
    {
        var first=fields[0];
        if(first.Reset=="inherit" && files.TryGetValue("rules/rulesmd.beta.ini",out var beta))
        {
            var parent=beta.Fields.LastOrDefault(f=>Store.Eq.Equals(f.Section,first.Section)&&Store.Eq.Equals(f.Key,first.Key));
            if(parent!=null)return parent.Value;
        }
        if(first.File=="rules/rulesmd.beta.ini" && files.TryGetValue("rules/rulesmd.ini",out var common))
        {
            var parent=common.Fields.LastOrDefault(f=>Store.Eq.Equals(f.Section,first.Section)&&Store.Eq.Equals(f.Key,first.Key));
            if(parent!=null)return parent.Value;
        }
        return string.Join(',',fields.Select(f=>Encode(f,f.Reset=="required"?f.Value:f.Default)));
    }
    internal static bool Same(WeatherField f,JsonElement a,JsonElement b)
    {
        if(f.Kind=="list")
        {
            var ids=a.EnumerateArray().Select(v=>v.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return ids.SetEquals(b.EnumerateArray().Select(v=>v.GetString()));
        }
        if(a.ValueKind==JsonValueKind.Number && b.ValueKind==JsonValueKind.Number)
            return f.Kind=="integer"?a.GetInt32()==b.GetInt32():a.GetSingle()==b.GetSingle();
        return a.ValueKind==b.ValueKind && a.ToString()==b.ToString();
    }
    internal static string Encode(WeatherField d,JsonElement value)=>value.ValueKind switch
    {
        JsonValueKind.True=>"yes",JsonValueKind.False=>"no",
        JsonValueKind.Array=>string.Join(',',value.EnumerateArray().Select(v=>v.GetString())),
        JsonValueKind.Null=>"default",JsonValueKind.String=>value.GetString()!,
        JsonValueKind.Number when d.Kind=="integer"=>value.GetInt32().ToString(Culture),
        JsonValueKind.Number=>value.GetSingle().ToString("R",Culture),
        _=>throw new InvalidDataException("无法识别的天气数据 "+d.Id)
    };
    public string Text(WeatherField d)=>Encode(d,Current[d.Id].Value);
    static object? Decode(WeatherField f,string raw)
    {
        string s=raw.Trim();
        if(s.IndexOfAny(['\r','\n','\0',';','#','='])>=0)
            throw new ArgumentException(f.Label+" 不能包含换行或配置分隔符。");
        switch(f.Kind)
        {
            case "boolean":
                return s.ToLowerInvariant() switch{
                    "yes" or "true" or "1"=>true, "no" or "false" or "0"=>false,
                    _=>throw new ArgumentException(f.Label+" 只能选择开启或关闭。")};
            case "choice":
                return f.Options.FirstOrDefault(o=>o.Equals(s,StringComparison.OrdinalIgnoreCase))
                    ??throw new ArgumentException("请选择正确的"+f.Label+"。");
            case "integer":
                if(int.TryParse(s,NumberStyles.Integer,Culture,out int n))return n;
                throw new ArgumentException(f.Label+" 需要整数。");
            case "number":
                if(f.Codec=="weight" && s.Equals("default",StringComparison.OrdinalIgnoreCase))return null;
                if(float.TryParse(s,NumberStyles.Float,Culture,out float v)&&float.IsFinite(v))return v;
                throw new ArgumentException(f.Label+" 需要有效数字。");
            case "list":
                var list=s.Replace('，',',').Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                    .Select(x=>f.Key=="Theaters"?x.TrimStart('.').ToUpperInvariant():x).ToArray();
                if(list.Any(x=>!SafeName(x)) || list.Distinct(Store.Eq).Count()!=list.Length)
                    throw new ArgumentException(f.Label+" 含有无效或重复的代号。");
                return list;
            default:throw new InvalidDataException("未识别的天气数据类型 "+f.Kind);
        }
    }
    static void ReadLine(WeatherLine line,string input,Dictionary<string,object?> target)
    {
        var parts=line.Tokens(input);
        foreach(var d in line.Parts)
            if(d.Writable)target.Add(d.Id,Decode(d,parts[d.Component??0]));
    }
    public void ValidateLine(WeatherLine line,string input)
    {
        if(line.Parts.Any(d=>!d.Writable) && input!=line.Row.Original)throw new InvalidDataException("该参数仅供参考。");
        var batch=new Dictionary<string,object?>();
        ReadLine(line,input,batch);
        _=Current.WithChanges(JsonSerializer.Serialize(batch));
    }
    public void ValidateForSave()
    {
        // Re-validate from the actual shared INI rows, even for changes originating in a different module.
        var changed=physical.Where(x=>x.Row.Changed).ToArray();
        if(changed.Length==0)return;
        var raw=new Dictionary<string,object?>();
        foreach(var line in changed)
        {
            if(line.Parts.Any(d=>!d.Writable))throw new InvalidDataException("保留字段不可写 "+line.Row.Address);
            ReadLine(line,line.Row.Value,raw);
        }
        var verified=Initial.WithChanges(JsonSerializer.Serialize(raw));
        foreach(var id in raw.Keys)
            if(!Same(Definitions[id],verified[id].Value,Current[id].Value))
                throw new InvalidDataException("请重新载入并检查天气参数 "+id);
    }

    // Every input goes through the same typed validator. A failed batch never leaves
    // half of a preset or half of a six-component row in the pending changes.
    void Commit(WeatherPanelData next,IEnumerable<WeatherLine> touched)
    {
        var changes=touched.Distinct().Select(line=>(line.Row,Value:line.Join(next,Initial))).ToArray();
        if(changes.Any(item=>item.Row.Value!=item.Value || item.Row.RestorePresence!=null))undoPreset=null;
        foreach(var (field,value) in changes)
        {
            field.Value=value;
            field.RestorePresence=null;
        }
        Current=next;
    }
    public void Set(string id,string text)
    {
        var f=Definitions[id];
        var value=Decode(f,text);
        var patch=JsonSerializer.Serialize(new Dictionary<string,object?>{{id,value}});
        Commit(Current.WithChanges(patch),[Line(id)]);
    }
    public void Reset(string id)
    {
        var f=Definitions[id];
        Set(id,Encode(f,Initial[id].Value));
    }
    internal Action Checkpoint(Field? single)
    {
        var panel=Current;
        var prior=undoPreset;
        IEnumerable<Field> fields=single==null?physical.Select(p=>p.Row):[single];
        var values=fields.Select(f=>(f,f.Value,f.RestorePresence)).ToArray();
        return ()=>{
            foreach(var (f,v,r) in values){f.Value=v;f.RestorePresence=r;}
            Current=panel;undoPreset=prior;
        };
    }
    Action? undoPreset;
    public bool CanUndoPreset=>undoPreset!=null;
    public void UndoPreset()
    {
        undoPreset?.Invoke();
        undoPreset=null;
    }
    public int ImportForReview(string json)
    {
        // A preview can be cancelled without discarding earlier weather edits or other modules.
        var before=Current;
        var fields=physical.Select(line=>(line.Row,line.Row.Value,line.Row.RestorePresence)).ToArray();
        int count=Import(json);
        if(count>0)undoPreset=()=>{
            foreach(var (row,value,presence) in fields)
            {
                row.Value=value;
                row.RestorePresence=presence;
            }
            Current=before;
        };
        return count;
    }
    public int Import(string json)
    {
        var next=Current.WithChanges(json);
        var updates=Definitions.Values.Where(f=>f.Writable && !Same(f,Current[f.Id].Value,next[f.Id].Value)).ToList();
        Commit(next,updates.Select(f=>lines[f.Id]));
        return updates.Count;
    }
    public string Export()
    {
        ValidateForSave();
        return JsonSerializer.Serialize(JsonSerializer.Deserialize<JsonElement>(Current.ToPreset()),Pretty)+Environment.NewLine;
    }
    public void Restore(IEnumerable<RestoredField> edits)
    {
        var raw=new Dictionary<string,object?>();
        foreach(var item in edits)
            if(item.Field.Weather is {} line)
            {
                if(line.Parts.Any(f=>!f.Writable))
                    throw new InvalidDataException("备份含保留字段，未修改任何参数 "+item.Field.Address);
                ReadLine(line,item.Value,raw);
            }
        if(raw.Count>0){Current=Initial.WithChanges(JsonSerializer.Serialize(raw));undoPreset=null;}
    }
}
