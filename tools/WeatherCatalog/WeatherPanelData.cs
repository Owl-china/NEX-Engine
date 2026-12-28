// 独立的调试板读取端。可单独加入使用 .NET 10 的面板工程，只依赖标准库。
// 每次加载或应用一批改动时创建一个快照。逐帧显示时复用 ForWeather 的结果。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nex.Tools.Weather;

public sealed record WeatherChoice(string Id, string Label, int EnumValue, int MenuIndex, bool Enabled);

public sealed record WeatherField(
    string Id, string Group, string Label, string Description, string Unit, string[] AppliesTo,
    string File, string Section, string Key, int? Component, string? ComponentName,
    string Kind, string Codec, string Editor, JsonElement Value, JsonElement Default,
    double? Min, double? Max, bool ExclusiveMin, string? MinId, string? MaxId, double? SuggestedStep,
    string[] Options, string[] Requires, bool Writable, string? Reserved, string Reset,
    string? Raw, string? Origin, string ApplyMode, string Reader);

public sealed record WeatherControl(
    WeatherField Field, JsonElement Value, bool Available, double? Lower, double? Upper);

public sealed class WeatherPanelData
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    readonly Dictionary<string, WeatherField> fields;
    readonly Dictionary<string, JsonElement> values;
    readonly Dictionary<string, IReadOnlyList<WeatherControl>> pages = new(StringComparer.Ordinal);

    // Root 中另有 runtime、pools、quality、surfaceSamples、codeReferences 和 optionLabels。
    public JsonElement Root { get; }
    public IReadOnlyList<WeatherChoice> Weather { get; }
    public WeatherControl this[string id] => controls[id];
    readonly Dictionary<string, WeatherControl> controls = new(StringComparer.Ordinal);

    public static WeatherPanelData Load(string folder, string? presetFile = null) =>
        Parse(File.ReadAllText(Path.Combine(folder, "weather-catalog.json")),
            presetFile == null ? null : File.ReadAllText(presetFile));

    public static WeatherPanelData Parse(string catalogJson, string? presetJson = null) =>
        new(JsonSerializer.Deserialize<JsonElement>(catalogJson), presetJson, null);

    public WeatherPanelData WithChanges(string patchJson) => new(Root, patchJson, this);

    public IReadOnlyList<WeatherControl> ForWeather(string weatherId) => pages[weatherId];

    public string ToPreset() => JsonSerializer.Serialize(
        controls.Values.Where(c => c.Field.Writable).ToDictionary(c => c.Field.Id, c => c.Value));

    WeatherPanelData(JsonElement root, string? preset, WeatherPanelData? previous)
    {
        Root = root;
        if (root.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("不支持的天气目录版本。");
        Weather = previous?.Weather ?? root.GetProperty("weather").Deserialize<WeatherChoice[]>(Json)!
            .OrderBy(w => w.MenuIndex).ToArray();
        fields = previous?.fields ?? root.GetProperty("settings").Deserialize<WeatherField[]>(Json)!
            .ToDictionary(f => f.Id, StringComparer.Ordinal);
        values = previous == null
            ? fields.ToDictionary(kv => kv.Key, kv => kv.Value.Value, StringComparer.Ordinal)
            : new Dictionary<string, JsonElement>(previous.values, StringComparer.Ordinal);
        if (preset != null)
        {
            var changes = JsonSerializer.Deserialize<JsonElement>(preset);
            if (changes.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("预设必须是以参数 ID 为键的对象。");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in changes.EnumerateObject())
            {
                if (!seen.Add(pair.Name) || !fields.TryGetValue(pair.Name, out var field) || !field.Writable)
                    throw new InvalidDataException("重复、未知或只读的参数 " + pair.Name);
                values[pair.Name] = pair.Value;
            }
        }
        foreach (var item in fields.Values) Validate(item, values[item.Id]);

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        WeatherControl Resolve(string id)
        {
            if (controls.TryGetValue(id, out var c)) return c;
            if (!visiting.Add(id) || !fields.TryGetValue(id, out var f))
                throw new InvalidDataException("前置条件循环或缺失 " + id);
            bool available = f.Writable;
            foreach (var gate in f.Requires)
            {
                var parent = Resolve(gate);
                available &= parent.Available && IsOn(parent.Value);
            }
            visiting.Remove(id);
            double? low = f.Min, high = f.Max;
            if (f.MinId != null) low = Math.Max(low ?? double.NegativeInfinity, values[f.MinId].GetDouble());
            if (f.MaxId != null) high = Math.Min(high ?? double.PositiveInfinity, values[f.MaxId].GetDouble());
            var v = values[id];
            if (v.ValueKind == JsonValueKind.Number)
            {
                double n = v.GetDouble();
                if (n < low || n > high || (f.ExclusiveMin && n == low))
                    throw new InvalidDataException($"参数 {id} 的值 {n} 超出有效范围。");
            }
            return controls[id] = new WeatherControl(f, v, available, low, high);
        }
        var order = fields.Keys.Select(Resolve).Where(c => c.Field.Writable).ToArray();
        foreach (var w in Weather)
            pages.Add(w.Id, order.Where(c => c.Field.AppliesTo.Contains(w.Id)).ToArray());
    }

    static bool IsOn(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.Number => v.GetDouble() > 0,
        JsonValueKind.Array => v.GetArrayLength() > 0,
        JsonValueKind.String => !string.IsNullOrEmpty(v.GetString()),
        _ => false
    };

    static void Validate(WeatherField f, JsonElement v)
    {
        bool ValidList()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in v.EnumerateArray())
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not string key ||
                    !Regex.IsMatch(key, @"\A[A-Za-z0-9_.-]+\z") || !seen.Add(key) ||
                    (f.Options.Length > 0 && !f.Options.Contains(key))) return false;
            return true;
        }
        bool valid = f.Kind switch
        {
            "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out _),
            "number" => (f.Codec == "weight" && v.ValueKind == JsonValueKind.Null) ||
                (v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var number) && float.IsFinite(number)),
            "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "choice" => v.ValueKind == JsonValueKind.String && f.Options.Contains(v.GetString()),
            "list" => v.ValueKind == JsonValueKind.Array && ValidList(),
            _ => false
        };
        if (!valid) throw new InvalidDataException("数据类型或可选值错误 " + f.Id);
    }
}
