#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Table=System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;
namespace Nex.Core;

// Merge only presentation metadata. Do not feed YR balance values back into the simulation.
public sealed partial class AlliedPresentation
{
    public static AlliedPresentation Active {get;set;}=new();
    private readonly Table values=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,HashSet<string>> lists=new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string>? SwimTypes {get;private set;}
    public bool Enabled {get;private set;}
    public readonly bool[] Ripple=new bool[256];
    public void Apply(Table layer)
    {
        foreach(var (name,fields) in layer)
        {
            foreach(var (key,value) in fields)
            {
                if(!IsWeaponField(name,key) && !name.StartsWith("Allied",StringComparison.OrdinalIgnoreCase) &&
                    !key.EndsWith("Sound",StringComparison.OrdinalIgnoreCase) && !key.StartsWith("Voice",StringComparison.OrdinalIgnoreCase)
                    && !key.Equals("Report",StringComparison.OrdinalIgnoreCase) && !key.Equals("Anim",StringComparison.OrdinalIgnoreCase)
                    && !key.Equals("LaserDuration",StringComparison.OrdinalIgnoreCase) && !key.Equals("Inviso",StringComparison.OrdinalIgnoreCase)
                    && !key.Equals("Invisible",StringComparison.OrdinalIgnoreCase) && !key.Equals("AnimList",StringComparison.OrdinalIgnoreCase))continue;
                if(!values.TryGetValue(name,out var row))values[name]=row=new(StringComparer.OrdinalIgnoreCase);
                row[key]=value;
                if(key.Equals("Invisible",StringComparison.OrdinalIgnoreCase))row["Inviso"]=value;
            }
        }
        Enabled=Field("AlliedPresentation","Enabled")?.ToLowerInvariant() is "yes" or "true" or "1";
        lists.Clear();SwimTypes=null;RefreshWeapons();
        Array.Clear(Ripple);
        if(!Enabled)return;
        foreach(string c in Split(Setting("RippleColors")))if(byte.TryParse(c,out var n))Ripple[n]=true;
        foreach(string k in new[]{"SwimTypes","FlightTypes","ProneTypes","BeamWeapons","SpecialOrders","Names"})
            lists[k]=new(Split(Field(k=="Names"?"AlliedWeaponMedia":"AlliedPresentation",k)),StringComparer.OrdinalIgnoreCase);
        SwimTypes=lists["SwimTypes"];
    }
    private static string[] Split(string? s)=>s?.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)??Array.Empty<string>();
    public string? Field(string? section,string key)=>section!=null&&values.TryGetValue(section,out var row)?row.GetValueOrDefault(key):null;
    public string? Setting(string key)=>Enabled?Field("AlliedPresentation",key):null;
    public float Number(string key,float fallback,float max=120)=>NumberAt("AlliedPresentation",key,fallback,max);
    public float NumberAt(string? section,string key,float fallback,float max)=>
        Enabled&&float.TryParse(Field(section,key),NumberStyles.Float,CultureInfo.InvariantCulture,out float n)&&float.IsFinite(n)
        ?Math.Clamp(n,0,max):fallback;
    public bool Has(string key,string? id)=>id!=null&&lists.TryGetValue(key,out var set)&&set.Contains(id);
    public string? Cue(string type,string key,string? fallback=null)
    {
        string? name=Enabled?Field(Field("AlliedActors",type),key):null;
        return string.IsNullOrWhiteSpace(name)?fallback:name.Equals("none",StringComparison.OrdinalIgnoreCase)?null:name;
    }
    public string? Report(string? weapon,string? fallback)
    {
        var name=Has("Names",weapon)?Field(weapon,"Report"):null;
        return string.IsNullOrWhiteSpace(name)?fallback:name.Equals("none",StringComparison.OrdinalIgnoreCase)?null:name;
    }
    public string? Flash(string? weapon,float dx,float dy) => Weapon(weapon).Flash(dx,dy);
    public bool Hidden(string? projectile)=>Enabled && Field(projectile,"Inviso")?.ToLowerInvariant() is "yes" or "true" or "1";
}
public sealed partial class Unit
{
    // Type 固定，规则重载时 Apply 替换整组集合，下一次采样自动刷新。
    private HashSet<string>? _swimGroup;
    private bool _hasSwimCue;
    internal bool HasSwimCue(HashSet<string>? group)
    {
        if (_swimGroup != group)
        {
            _swimGroup = group;
            _hasSwimCue = group?.Contains(Type) == true;
        }
        return _hasSwimCue;
    }

    public bool CarrierStrike=>IsStrikeCraft;
    public bool Swimming {get;internal set;}
    internal bool WaterSampled;
    public float SuppressedUntil {get;internal set;}
    public float HitAt {get;internal set;}=float.NegativeInfinity;
    internal float FearReady,RepairAudioReady;
    public IDamageable? EraseTarget {get;internal set;}
}
public sealed partial class GameWorld
{
    private static AlliedPresentation Media=>AlliedPresentation.Active;
    public float WonAt {get;private set;}=float.PositiveInfinity;

    // 播放端只提交一次回应。原版声音使用实际单位资料，同一操作缺少专属事件时沿用普通回应。
    public string? SelectionVoice(Unit unit)
    {
        var voice=VoiceTypeOf(unit);
        var select=UnitSounds.Select(voice);
        return unit.Disabled ? Media.Cue(voice,"VoiceSelectDeactivated",select) : select;
    }

    public string? HarvestVoice(Unit unit,bool delivery)
    {
        var voice=VoiceTypeOf(unit);
        return Media.Cue(voice,delivery ? "VoiceEnter" : "VoiceHarvest",UnitSounds.Move(voice));
    }

    public string? AttackVoice(Unit unit,bool building=false)
    {
        var voice=VoiceTypeOf(unit);
        var command=UnitSounds.Attack(voice);
        if (unit.IsLandedArtillery)
            return Media.Cue(voice,"VoiceSecondaryWeaponAttack",command);
        if (!building) return command;
        if (Media.Has("SpecialOrders",voice) || unit.CanRepairBuilding)
            command=Media.Cue(voice,"VoiceSpecialAttack",command);
        return unit.CanRepairBuilding ? Media.Cue(voice,"VoiceCapture",command) : command;
    }

    private void TrackWater(Unit unit)
    {
        if(!unit.HasSwimCue(Media.SwimTypes)||unit.IsDead)return;
        if(unit.IsLoaded){unit.WaterSampled=false;unit.Swimming=false;return;}
        bool wet=TerrainAt((int)unit.X,(int)unit.Y)==TerrainType.Water && !IsBeach((int)unit.X,(int)unit.Y);
        if(unit.WaterSampled && wet!=unit.Swimming)
            PushSound(Media.Cue(unit.Type,wet?"EnterWaterSound":"LeaveWaterSound"),(unit.X,unit.Y));
        unit.Swimming=wet;
        unit.WaterSampled=true;
    }
    private void Feedback(Unit u)
    {
        if(!Media.Enabled||u.IsVehicle||u.IsDead||u.IsLoaded||u.IsDeployed||u.Swimming||u.IsHovering)return;
        float duration=Media.Number("SuppressionSeconds",1.45f,10);
        if(duration>0 && Media.Has("ProneTypes",u.Type))
        {
            if(MatchSeconds>=u.SuppressedUntil)u.HitAt=MatchSeconds;
            u.SuppressedUntil=MatchSeconds+duration;
        }
        float interval=Media.Number("FearInterval",3);
        if(interval>0&&MatchSeconds>=u.FearReady)
        {
            u.FearReady=MatchSeconds+interval;
            PushSound(Media.Cue(VoiceTypeOf(u),"VoiceFeedback"),(u.X,u.Y));
        }
    }
    private void RepairCue(Unit u)
    {
        float interval=Media.Number("RepairInterval",1.2f);
        if(interval<=0||MatchSeconds<u.RepairAudioReady)return;
        u.RepairAudioReady=MatchSeconds+interval;
        PushSound(Media.Report(u.WeaponName,null),(u.X,u.Y));
    }
}
#endif

