using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Nex.Core;

public static partial class DeathTypes
{
    // INI 和旧 JSON 共用同一个继承、校验和发布过程。加载失败不替换在用表。
    internal static void LoadIni(string text)
    {
        var rows = UnitRules.ParseSections(text);
        var bindings = new JsonObject();
        var types = new JsonObject();
        foreach (var (section,fields) in rows)
        {
            if (section.Equals("Bindings", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (key,pool) in fields)
                    bindings[key] = new JsonArray(pool.Split(',',StringSplitOptions.TrimEntries)
                        .Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                continue;
            }
            if (section.Equals("Defaults",StringComparison.OrdinalIgnoreCase)) continue;
            if (!section.StartsWith("Type.",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"DeathTypes.ini [{section}] 未识别");
            var type = new JsonObject();
            types[section[5..]]=type;
            if (!fields.ContainsKey("Base") && rows.TryGetValue("Defaults",out var defaults))
                foreach(var (key,value) in defaults) SetTag(type,key,value);
            foreach(var (key,value) in fields) SetTag(type,key,value);
        }
        LoadText(new JsonObject { ["Bindings"]=bindings, ["Types"]=types }.ToJsonString());
    }

    private static void SetTag(JsonObject row,string key,string value)
    {
        var path=key.Split('.');
        if (key.Equals("Base",StringComparison.OrdinalIgnoreCase)) { row["Base"]=value; return; }
        InvalidDataException Invalid() => new($"DeathTypes.ini 无效标签 {key}={value}");
        PropertyInfo Field(Type type,string name) =>
            type.GetProperty(name,BindingFlags.Public|BindingFlags.Instance|BindingFlags.IgnoreCase)
            ?? throw Invalid();
        var field=Field(typeof(DeathType),path[0]);
        if (field.PropertyType.IsArray)
        {
            var list=(row[field.Name] ??=new JsonArray()).AsArray();
            if (path.Length==1 && value=="[]") { list.Clear(); return; }
            if (path.Length!=3 || !int.TryParse(path[1],out int index) || index<1 || index>list.Count+1)
                throw Invalid();
            if (index>list.Count) list.Add(new JsonObject());
            row=list[index-1]!.AsObject();
            field=Field(field.PropertyType.GetElementType()!,path[2]);
        }
        else if (path.Length==2 && field.Name is "Fall" or "Fragments")
        {
            row=(row[field.Name] ??=new JsonObject()).AsObject();
            field=Field(field.PropertyType,path[1]);
        }
        else if (path.Length!=1 || field.Name!="Vxl") throw Invalid();

        var kind=Nullable.GetUnderlyingType(field.PropertyType) ?? field.PropertyType;
        float Number(string number) =>
            float.TryParse(number,NumberStyles.Float,CultureInfo.InvariantCulture,out float f) && float.IsFinite(f)
                ? f : throw Invalid();
        if (value.Equals("null",StringComparison.OrdinalIgnoreCase) && Nullable.GetUnderlyingType(field.PropertyType)!=null)
            row[field.Name]=null;
        else if (kind==typeof(float)) row[field.Name]=Number(value);
        else if (kind==typeof(int)) row[field.Name]=int.TryParse(value,out var i)?i:throw Invalid();
        else if (kind==typeof(float[])) row[field.Name]=value=="[]" ? new JsonArray() :
            new JsonArray(value.Split(',').Select(x=>(JsonNode?)JsonValue.Create(Number(x))).ToArray());
        else row[field.Name]=value;
    }
}
