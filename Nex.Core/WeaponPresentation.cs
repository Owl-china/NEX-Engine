#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Table = System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;
namespace Nex.Core;

/// <summary>A projection anchor in cells and unzoomed pixels. Sample terrain under the platform,
/// not the next cliff tile into which a long barrel extends.</summary>
public readonly record struct FirePoint(float X, float Y, float Lift = 0, float PixelX = 0,
    float? GroundX = null, float? GroundY = null)
{
    // 地面车的模型原点在实际落点。保留原始挂点高度与弹道坐标，只改变屏幕投影。
    public bool GroundVehicleAnchor { get; init; }

    public FirePoint Extend(float angle, FireOffset port)
    {
        var (sin,cos) = MathF.SinCos(angle);
        return this with
        {
            X = X + cos*port.Forward - sin*port.Lateral,
            Y = Y + sin*port.Forward + cos*port.Lateral,
            Lift = Lift + port.Height, GroundX = GroundX ?? X, GroundY = GroundY ?? Y
        };
    }
}

public readonly record struct FireOffset(float Forward, float Lateral, float Height);
public enum WeaponBeam { None, Laser, Electric, Radiation, Sonic }

public sealed record WeaponStyle(string? Id, string? Warhead, string[] Flashes, string[] Occupant,
    WeaponBeam Beam, bool Hidden, bool SilentHit, float BeamLife, float? DamageStep, string? Projectile=null)
{
    public string? Flash(float dx, float dy, bool occupied = false)
    {
        var names = occupied && Occupant.Length != 0 ? Occupant : Flashes;
        if (names.Length == 0) return null;
        // The animation list is clockwise from screen north. Project map deltas before quantizing.
        float angle = MathF.Atan2(dx-dy, -.5f*(dx+dy));
        return names[((int)MathF.Round(angle*names.Length/MathF.Tau)+names.Length)%names.Length];
    }
}

public readonly record struct WeaponPath(FirePoint From, FirePoint To, WeaponStyle Style, bool Air, float MissileArc=0, bool Hull=false)
{
    // Only the drop component accelerates. The two distinct supports, including terrain,
    // are interpolated in the renderer. Never reapply the simulation's launch altitude.
    public float HeightFraction(ProjectileKind? kind, float t) => kind==ProjectileKind.Bomb ? t*t : t;
    public float Arch(ProjectileRule? projectile, float t) => projectile is { Kind:ProjectileKind.Arcing }
        ? MathF.Sin(MathF.PI*t)*projectile.ArcHeight : MissileArc>0 ? MathF.Sin(MathF.PI*t)*MissileArc : 0;
}

/// <summary>Presentation metadata only. This shares the media layer with audio and never
/// loads the reference game's damage, reload, or targeting rules into the simulation.</summary>
public sealed partial class AlliedPresentation
{
    private const string Config = "WeaponPresentation";
    private readonly Table weaponArt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,WeaponStyle> styles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string[]> impacts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,float> clipLengths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,FireOffset[]> barrels = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> voxelTips = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> silent = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> hidden = new(StringComparer.OrdinalIgnoreCase);
    private static bool IsWeaponField(string name, string key) =>
        name.StartsWith("Weapon",StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("Weapon",StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("EliteWeapon",StringComparison.OrdinalIgnoreCase) ||
        key.EndsWith("FLH",StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("AlternateFLH",StringComparison.OrdinalIgnoreCase) ||
        key.EndsWith("FirePixelOffset",StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("MuzzleFlash",StringComparison.OrdinalIgnoreCase) ||
        key.ToLowerInvariant() is "image" or "primary" or "secondary" or "elitesecondary" or "warhead"
            or "projectile" or "issonic" or "nuketakeoff" or "lightningwarhead" or "occupantanim" or "iselectricbolt" or "islaser" or "isradbeam" or "invisible"
            or "turretanim" or "turretanimisvoxel" or "turretoffset" or "impactlift" or "fireheight" or "visualwarhead" or "visualweapon" or "damagestep"
            or "impactsilent" or "hideprojectile" or "barreltip" or "mountangle" or "flashanim";
    public IEnumerable<string> MountTypes(string section) =>
        values.TryGetValue(section,out var row)?row.Keys:Array.Empty<string>();
    public IEnumerable<string> ProjectileOverrides => values.TryGetValue("WeaponProjectiles",out var row)
        ? row.Keys : Array.Empty<string>();
    public string? WeaponSetting(string key) => Field(Config,key);
    public float ClipScale(string id) =>
        Math.Clamp(Scalar(Field("WeaponClipScale",id))??1,.01f,10);
    public float ProjectileScale(string id,float fallback=1) =>
        Math.Clamp(Scalar(Field("WeaponProjectileScale",id))??fallback,.01f,10);
    public float MissileArc(string? projectile) => WeaponEffects && projectile!=null
        ? Math.Clamp(Scalar(Field("WeaponMissileArcs",projectile))??0,0,16):0;
    public bool WeaponEffects { get; private set; }
    public bool HullHit(IDamageable? target) => WeaponEffects && Flag(Config,"ShipHitAnimation") &&
        target is Unit {IsNaval:true,IsSubmerged:false} or Structure;
    public float CellPixels { get; private set; } = 30;
    public bool Flag(string? id,string key,bool fallback=false) => Bool(Field(id,key),fallback);
    private static bool Bool(string? s,bool fallback=false) => s?.Trim().ToLowerInvariant() switch
    {
        "yes" or "true" or "1" => true,
        "no" or "false" or "0" => false,
        _ => fallback
    };
    private static float? Scalar(string? s) => float.TryParse(s,NumberStyles.Float,
        CultureInfo.InvariantCulture,out var v) && float.IsFinite(v) ? v : null;
    public float SettingNumber(string key,float fallback,float min=0,float max=2048) =>
        Math.Clamp(Scalar(Field(Config,key))??fallback,min,max);
    private static string[] Options(string? value)
    {
        if(string.IsNullOrWhiteSpace(value) || value.Equals("none",StringComparison.OrdinalIgnoreCase))
            return Array.Empty<string>();
        var items=Split(value);
        for(int i=0;i<items.Length;i++)
        {
            // Some original entries include an editor note after the identifier (CRNUKEWH).
            int note=items[i].IndexOf(" - ",StringComparison.Ordinal);
            if(note>0)items[i]=items[i][..note].TrimEnd();
        }
        return items;
    }
    public void ApplyWeaponArt(Table layer)
    {
        foreach(var (id,fields) in layer)
        foreach(var (key,value) in fields)
        {
            if(!IsWeaponField(id,key) && key.ToLowerInvariant() is not
                ("rate" or "frameseconds" or "translucent" or "translucency" or "altpalette" or "start" or "end" or "frames"
                or "rotates" or "facings" or "crater" or "useunitpalette" or "uselinetrail"
                or "shadow" or "loopstart" or "loopend" or "loopcount" or "normalized" or "report" or "startsound" or "xoffset" or "yoffset")) continue;
            if(!weaponArt.TryGetValue(id,out var row))weaponArt[id]=row=new(StringComparer.OrdinalIgnoreCase);
            row[key]=value;
        }
        mounts.Clear();
        slots.Clear();
        pivots.Clear();
    }
    public string? ArtField(string? id,string key) => id!=null && weaponArt.TryGetValue(id,out var row)
        ? row.GetValueOrDefault(key) : null;
    public float ArtNumber(string id,string key,float fallback,float min,float max) =>
        Math.Clamp(Scalar(ArtField(id,key))??fallback,min,max);
    public bool ArtFlag(string id,string key,bool fallback=false) => Bool(ArtField(id,key),fallback);
    public float ClipOpacity(string id)
    {
        float fallback=ArtFlag(id,"Translucent") ? SettingNumber("DefaultTranslucency",25,0,100):0;
        return 1-ArtNumber(id,"Translucency",fallback,0,100)*.01f;
    }
    private void RefreshWeapons()
    {
        WeaponEffects=Flag(Config,"Enabled");
        styles.Clear(); impacts.Clear(); slots.Clear(); mounts.Clear(); pivots.Clear(); clipLengths.Clear();
        voxelTips.Clear(); silent.Clear(); hidden.Clear();
        voxelTips.UnionWith(Split(Field(Config,"BarrelTypes")));
        silent.UnionWith(Split(Field(Config,"NoImpactWeapons")));
        hidden.UnionWith(Split(Field(Config,"HiddenWeapons")));
        CellPixels=SettingNumber("CellHeight",30,1,256);
    }
    public void RegisterBarrels(string type, params FireOffset[] tips)
    {
        if(tips.Length>0)barrels[type]=tips;
    }
    public bool UseBarrel(string type) => Flag(type,"BarrelTip",voxelTips.Contains(type));
    public void RegisterClip(string name,float seconds)
    {
        if(float.IsFinite(seconds)&&seconds>0)clipLengths[name]=seconds;
    }
    public bool HasClip(string name) => clipLengths.ContainsKey(name);
    internal float ClipLife(string? anim,float fallback) => anim!=null && clipLengths.TryGetValue(anim,out float life)
        ? life : fallback;
    public string ArtId(string type)
    {
        string actor=Field("WeaponActors",type) ?? Field("AlliedActors",type)
            ?? InfantryRules.ActorSection(type) ?? UnitRules.ActorSection(type) ?? type;
        return Field("WeaponArt",type) ?? Field(actor,"Image") ?? actor;
    }
    public string? DefenseWeapon(string type) => BattleRules.Active is {WeaponDefenses:true} rules &&
        rules.Site(type) is {} site ? site.Primary : Field("WeaponDefenses",type) ?? Field(type,"Primary");
    public WeaponStyle Weapon(string? id)
    {
        string key=id??"";
        if(styles.TryGetValue(key,out var known))return known;
        string alias=Field(id,"VisualWeapon")??Field("WeaponAliases",key)??key;
        string? Get(string k)=>Field(id,k)??Field(alias,k);
        var beam=Bool(Get("IsSonic")) ? WeaponBeam.Sonic : Bool(Get("IsElectricBolt")) ? WeaponBeam.Electric : Bool(Get("IsRadBeam")) ? WeaponBeam.Radiation :
            Bool(Get("IsLaser"),Has("BeamWeapons",id)) ? WeaponBeam.Laser : WeaponBeam.None;
        float life=beam switch
        {
            WeaponBeam.Electric=>SettingNumber("BoltSeconds",.24f,0,5),
            WeaponBeam.Sonic=>SettingNumber("SonicSeconds",.4f,0,5),
            WeaponBeam.Radiation=>SettingNumber("RadiationSeconds",.26f,0,5),
            _=>Math.Clamp(Scalar(Get("LaserDuration"))??15,0,90)/Math.Max(1,Number("BeamTicksPerSecond",15,60))
        };
        if(!WeaponEffects)
        {
            bool allied=Has("BeamWeapons",id);
            return styles[key]=new(id,null,Options(Field(id,"Anim")),Array.Empty<string>(),
                allied?WeaponBeam.Laser:WeaponBeam.None,allied,false,life,null);
        }
        return styles[key]=new(id,Get("VisualWarhead")??Field("WeaponWarheads",key)??Get("Warhead"),
            Options(Get("FlashAnim")??Get("Anim")),Options(Get("OccupantAnim")),beam,
            Bool(Get("HideProjectile"),beam!=WeaponBeam.None||hidden.Contains(key)),
            Bool(Get("ImpactSilent"),silent.Contains(key)),life,Scalar(Get("DamageStep")),Get("Projectile"));
    }
    public IEnumerable<(string Name,bool Muzzle)> Animations()
    {
        if(Field("General","NukeTakeOff") is {Length:>0} takeoff)yield return (takeoff,true);
        if(values.TryGetValue("WeaponDefaultImpacts",out var defaults))
            foreach(var entry in defaults.Values)
                foreach(var anim in Options(entry))yield return (anim,false);
        foreach(var (id,row) in values)
        {
            if(row.TryGetValue("AnimList",out var list))
                foreach(var anim in Options(list))yield return (anim,false);
            if(!row.ContainsKey("Warhead")&&!row.ContainsKey("OccupantAnim")&&!row.ContainsKey("FlashAnim")
                && !row.ContainsKey("VisualWeapon")&&!Has("Names",id) && WeaponRules.Get(id)==null)continue;
            var profile=Weapon(id);
            foreach(var anim in profile.Flashes)yield return (anim,true);
            foreach(var anim in profile.Occupant)yield return (anim,true);
        }
        foreach(var name in WarheadRules.Names)
            if(WarheadRules.Get(name)?.Anim is {Length:>0} a)yield return (a,false);
    }
    public string? Impact(WeaponStyle style,WarheadRule? rule,float damage,string? visualWarhead=null)
    {
        if(style.SilentHit)return null;
        if(rule?.Anim is {Length:>0} custom)return custom;
        // The visual INI uses the engine's section parser. Do not let an unrelated combat
        // row with an inline header comment (e.g. Nukebomb) replace its selected art.
        string? id=visualWarhead??style.Warhead??rule?.Name;
        if(id==null)return null;
        if(!impacts.TryGetValue(id,out var list))
            impacts[id]=list=Options(Field(id,"AnimList")??Field(id,"Anim")??Field("WeaponDefaultImpacts",id));
        if(list.Length==0)return null;
        float step=Math.Clamp(style.DamageStep??Scalar(Field(id,"DamageStep"))??SettingNumber("DamageStep",25),.01f,100000);
        int index=(int)Math.Clamp(MathF.Abs(damage)/step,0,list.Length-1);
        // Missing assets must not renumber the damage bands. Prefer the next smaller available effect.
        if(clipLengths.Count>0&&!clipLengths.ContainsKey(list[index]))
        {
            for(int d=1;d<list.Length;d++)
            {
                if(index>=d && clipLengths.ContainsKey(list[index-d]))return list[index-d];
                if(index+d<list.Length && clipLengths.ContainsKey(list[index+d]))return list[index+d];
            }
        }
        return list[index];
    }
}
#endif
