using Nex.Core;
using System.Text.Json;

namespace Nex.Tools;

static class VolcanoPanel
{
    // SeaAtlas consumes these frame coordinates together with the corresponding PNG.
    // Only exclude atlas metadata. Other JSON rule documents still belong in Studio.
    public static bool IsAtlas(string path)
    {
        if(!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))return false;
        using var stream=File.OpenRead(path);
        using var json=JsonDocument.Parse(stream);
        var root=json.RootElement;
        return root.ValueKind==JsonValueKind.Object &&
            root.TryGetProperty("file",out var file) && file.ValueKind==JsonValueKind.String &&
            Store.Eq.Equals(file.GetString(),Path.GetFileNameWithoutExtension(path)+".png") &&
            root.TryGetProperty("sourceSize",out var size) && size.ValueKind==JsonValueKind.Array &&
            root.TryGetProperty("frames",out var frames) && frames.ValueKind==JsonValueKind.Array;
    }

    // Keep the six related pages together in the same order as the tuning definitions.
    static readonly string[] Sections=VolcanoTuning.Settings.Select(s=>s.Section).Distinct().ToArray();
    public static int Order(string section) =>
        Array.IndexOf(Sections,section) is int index && index>=0 ? index-Sections.Length : 0;

    public static string Group(Field f) => f.Section switch
    {
        "LavaDamage"=>"持续灼烧",
        "LavaTracks"=>f.Key is "PickupThreshold" or "PickupAmount" or "CarryLimit"?"拾取与携带":"释放与冷却",
        "LavaFlow" when f.Key.StartsWith("Reconnect")=>"障碍移除后重连",
        "LavaFlow" when f.Key.StartsWith("Pioneer")=>"先锋推进",
        "LavaFlow"=>f.Key is "SamplesPerTile" or "Margin"?"流场范围与精度":"绕障与分流",
        "VolcanicRocks" when f.Key is "Gravity" or "DragFactor" or "FragmentDrag"=>"重力与阻力",
        "VolcanicRocks" when f.Key is "MaxBounces" or "MinBounceSpeed" or "HorizontalRetention" or "VerticalRetention"=>"碎片反弹",
        "VolcanicRocks"=>"撞击伤害与碎片",
        "SummitSnow" when f.Key.StartsWith("Initial")=>"各气候初始积雪",
        "SummitSnow" when f.Key.EndsWith("Limit")=>"降雪积累上限",
        "SummitSnow" when f.Key.EndsWith("Melt")=>"停雪与高温融化",
        "SummitSnow"=>"降雪积累速度",
        "ImpactShake" when f.Key=="MaxPulses"=>"公共震动队列",
        "ImpactShake"=>f.Key.StartsWith("Rock")?"主飞石落地":"次级碎片落地",
        _=>"其他参数"
    };
}
