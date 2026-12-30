#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

// Shared by the simulation and the live probability preview in NEX Studio.
/// <summary>
/// 环境天气类型。晴天没有降水；雨与雪是两种降水；
/// 暴风雨在降雨之外再加闪电与整体压暗，但不造成伤害（伤害型落雷仍是天气控制机的超级武器）。
/// </summary>
public enum WeatherType
{
    /// <summary>晴天：无降水。</summary>
    Clear,

    /// <summary>刮风：扬起尘土的水平风，画面略微发黄。</summary>
    Wind,

    /// <summary>小雨：稀疏细雨，画面只是略微发灰。</summary>
    LightRain,

    /// <summary>中雨：常见雨势，斜向雨丝与偏冷压暗。</summary>
    Rain,

    /// <summary>大雨：更密更快的雨丝，画面明显压暗。</summary>
    HeavyRain,

    /// <summary>暴雨：近乎倾盆的密集雨幕，画面最暗最灰。</summary>
    Rainstorm,

    /// <summary>小雪：稀疏缓慢的雪花，画面只是略微发白。</summary>
    LightSnow,

    /// <summary>下雪：常见雪势，缓慢飘落的雪花，画面偏亮偏白。</summary>
    Snow,

    /// <summary>大雪：更密更大的雪片，飘落更快。</summary>
    HeavySnow,

    /// <summary>暴风雪：被风卷着横飞的密集雪幕，画面最白最糊。</summary>
    Blizzard,

    /// <summary>暴风雨：狂风暴雨 + 更斜的雨丝 + 密集闪电，画面最阴沉。</summary>
    Storm,

    /// <summary>沙尘暴：漫天土黄风沙，主要出现在沙漠，火山地形偶见。</summary>
    Sandstorm,

    /// <summary>雾霾：灰黄的悬浮尘雾，没有降水也没有风，厚度随地形高度变化。</summary>
    Smog,

    /// <summary>极热：烈日炙烤，沙漠白天和火山地形可见。</summary>
    Heat,

    /// <summary>极光：沿天际起伏的极光帘，随日照减弱，默认只在雪地自动出现。</summary>
    Aurora,

    /// <summary>冰雹：密集的白色冰粒斜砸下来，落地溅起碎冰，画面灰白压暗，温带与雪地都会出现。</summary>
    Hail,

    /// <summary>酸雨：黄绿色的雨丝与地面腐蚀气泡，空气泛绿，默认仅火山地形短暂出现。</summary>
    AcidRain,

    // 已发布的天气编号保持不变。新增项与 WeatherEvents.Defaults 同序。
    Tornado, DustDevil, FireWhirl, Waterspout, ElectromagneticStorm,
}

public static partial class WeatherRules
{
    /// <summary>
    /// 降雨强度分级：0 小雨、1 中雨、2 大雨、3 暴雨；不是降雨天气时返回 -1。
    /// 暴风雨按暴雨渲染，可视表现与音效都按这个级别取值。
    /// </summary>
    public static int RainLevel(WeatherType type) => type switch
    {
        WeatherType.LightRain => 0,
        WeatherType.Rain => 1,
        WeatherType.HeavyRain => 2,
        WeatherType.Rainstorm => 3,
        WeatherType.Storm => 3,
        // 酸雨借用中雨的粒子与水花，颜色另染成黄绿
        WeatherType.AcidRain => 1,
        _ => -1,
    };

    /// <summary>
    /// 降雪强度分级：0 小雪、1 中雪、2 大雪、3 暴雪；不是降雪天气时返回 -1。
    /// 雪花数量、大小、下落速度与环境提亮都按这个级别取值。
    /// </summary>
    public static int SnowLevel(WeatherType type) => type switch
    {
        WeatherType.LightSnow => 0,
        WeatherType.Snow => 1,
        WeatherType.HeavySnow => 2,
        WeatherType.Blizzard => 3,
        _ => -1,
    };
}

public sealed partial class WeatherState
{
    /// <summary>强度变化速率：每秒推进的比例，满强度约两秒爬到顶。</summary>
    private const float IntensityRate = 0.55f;
    internal static float FadeSeconds(float value)=>Math.Clamp(value,0,1)/IntensityRate;
}

// A climate is a gameplay property of a cell. It is independent of graphics packages,
// camera position, volcano entities, lava simulation, and graphic quality.
public enum WeatherClimate : byte { Temperate, Desert, Snow, Volcanic, Lunar, Urban }

public static class WeatherClimates
{
    public static string Code(this WeatherClimate climate)=>climate switch
    {
        WeatherClimate.Desert=>"DES", WeatherClimate.Snow=>"SNO", WeatherClimate.Volcanic=>"VOL",
        WeatherClimate.Lunar=>"LUN", WeatherClimate.Urban=>"URB", _=>"TEM"
    };

    public static WeatherClimate From(string? name)=>(name??"").Trim().TrimStart('.').ToUpperInvariant() switch
    {
        "DES" or "DESERT"=>WeatherClimate.Desert, "SNO" or "SNOW"=>WeatherClimate.Snow,
        "VOL" or "VOLCANIC" or "VOLCANO"=>WeatherClimate.Volcanic,
        "LUN" or "LUNAR" or "MOON"=>WeatherClimate.Lunar,
        "URB" or "URBAN" or "NEWURBAN" or "UBN"=>WeatherClimate.Urban, _=>WeatherClimate.Temperate
    };
}

public sealed record WeatherTiming(WeatherType Type,string Theaters,int Weight,bool Warn,
    float MinSeconds,float MaxSeconds,float MinIntensity,float MaxIntensity,int StartHour,int EndHour)
{
    public bool Enabled {get;init;}=true;
    public int DesertWeight {get;init;}=-1;
    public int SnowWeight {get;init;}=-1;
    public int VolcanicWeight {get;init;}=-1;
    public bool VolcanicAllDay {get;init;}
    public int SnowStartHour {get;init;}=-1;
    public int SnowEndHour {get;init;}=-1;
    public float CooldownSeconds {get;init;}
    internal int Regions {get;init;}
    internal bool Column {get;init;}
    internal bool Water {get;init;}
    public int Tickets(WeatherClimate site)
    {
        if(!Enabled || Weight<=0 || (Regions & (1<<(int)site))==0)return 0;
        int n=site switch
        {
            WeatherClimate.Desert=>DesertWeight,WeatherClimate.Snow=>SnowWeight,
            WeatherClimate.Volcanic=>VolcanicWeight,_=>-1
        };
        return n<0?Weight:n;
    }
    public int Start(WeatherClimate site)=>site==WeatherClimate.Snow && SnowStartHour>=0 ? SnowStartHour:StartHour;
    public int End(WeatherClimate site)=>site==WeatherClimate.Snow && SnowEndHour>=1 ? SnowEndHour:EndHour;
    public bool AllDay(WeatherClimate site)=>Start(site)==End(site) || Start(site)==0 && End(site)==24 ||
        site==WeatherClimate.Volcanic && VolcanicAllDay;
    public bool InWindow(WeatherClimate site,float hour)
    {
        if(AllDay(site))return true;
        int start=Start(site),end=End(site);
        hour=WeatherTimetable.Wrap(hour);
        return start<end ? hour>=start && hour<end : hour>=start || hour<end;
    }
    public float Remaining(WeatherClimate site,float hour,float hoursPerSecond)
    {
        if(AllDay(site))return float.PositiveInfinity;
        if(!InWindow(site,hour))return 0;
        return hoursPerSecond>0?WeatherTimetable.Wrap(End(site)-hour)/hoursPerSecond:float.PositiveInfinity;
    }
}

// Stable slots keep an existing companion's strength, expiry and simulation identity
// when a different member of the same storm disappears.
public readonly record struct WeatherMembers(WeatherType A,WeatherType B=WeatherType.Clear,WeatherType C=WeatherType.Clear)
{
    public const int Capacity=3;
    public WeatherType this[int index]=>index switch { 0=>A,1=>B,2=>C,_=>throw new ArgumentOutOfRangeException(nameof(index)) };
    public WeatherType First=>A!=WeatherType.Clear?A:B!=WeatherType.Clear?B:C;
    public bool Contains(WeatherType t)=>t!=WeatherType.Clear && (A==t || B==t || C==t);
    public WeatherMembers With(int index,WeatherType value)=>index switch
    {
        0=>this with { A=value },1=>this with { B=value },2=>this with { C=value },
        _=>throw new ArgumentOutOfRangeException(nameof(index))
    };
}

// A group has ONE roll. Its members are intersected with current terrain, hour,
// switches and available surfaces. No permutations or probability redistribution.
public readonly record struct WeatherGroup(WeatherType Main,WeatherClimate Climate,int Percent,WeatherMembers Members)
{
    public string Key=>"Mix."+Climate.Code();
    public string MembersKey=>"MixMembers."+Climate.Code();

    // The list is edited independently of the group's single chance. Keep a stable
    // order even when INI writers alphabetize CSV values or one member is disabled.
    public string[] Names()
    {
        var names=new List<string>(WeatherMembers.Capacity);
        for(int i=0;i<WeatherMembers.Capacity;i++)
            if(Members[i]!=WeatherType.Clear)names.Add(Members[i].ToString());
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names.ToArray();
    }
    public WeatherMembers SelectMembers(string csv)
    {
        var result=default(WeatherMembers);
        foreach(var key in csv.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        for(int i=0;i<WeatherMembers.Capacity;i++)
            if(Members[i]!=WeatherType.Clear && key.Equals(Members[i].ToString(),StringComparison.OrdinalIgnoreCase))
                result=result.With(i,Members[i]);
        return result;
    }
    public static readonly IReadOnlyList<WeatherGroup> Defaults=Array.AsReadOnly<WeatherGroup>(
    [
        new(WeatherType.LightSnow,WeatherClimate.Snow,25,new(WeatherType.Aurora)),
        new(WeatherType.Snow,WeatherClimate.Snow,12,new(WeatherType.Aurora)),
        new(WeatherType.Blizzard,WeatherClimate.Snow,20,new(WeatherType.ElectromagneticStorm)),
        new(WeatherType.Storm,WeatherClimate.Temperate,35,new(WeatherType.Tornado,WeatherType.Waterspout)),
        new(WeatherType.Sandstorm,WeatherClimate.Desert,30,new(WeatherType.Heat,WeatherType.FireWhirl,WeatherType.DustDevil)),
    ]);
}

public sealed record WeatherIntervals(bool Enabled=true,float FirstGapMin=15,float FirstGapMax=40,
    float GapMin=25,float GapMax=75,int WarningSeconds=15,bool VolcanicDry=true,int OpenWaterCells=9,bool Companions=true,bool VolcanicAcidRain=true);

// One immutable snapshot per INI layer. Only the active snapshot is consulted on battle ticks.
public sealed partial class WeatherTimetable
{
    public WeatherIntervals Settings {get;}
    readonly WeatherTiming[] rows;
    readonly WeatherGroup[] groups;
    public IReadOnlyList<WeatherGroup> Groups {get;}
    public WeatherTiming this[WeatherType t]=>rows[(int)t];
    public static float Wrap(float hour)=>hour-24*MathF.Floor(hour/24);

    static readonly WeatherClimate[] Sites=Enum.GetValues<WeatherClimate>();

    static WeatherTiming Compile(WeatherTiming row)
    {
        int mask=0;
        foreach(string name in row.Theaters.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            foreach(var site in Sites)
                if(name.TrimStart('.').Equals(site.Code(),StringComparison.OrdinalIgnoreCase))mask|=1<<(int)site;
        return row with {Regions=mask};
    }

    // Immutable settings supplied by the editor, including changes not yet written to disk.
    internal WeatherTimetable(WeatherIntervals intervals,WeatherTiming[] data,WeatherGroup[] companions)
    {
        Settings=intervals;
        rows=Array.ConvertAll(data,Compile);
        groups=(WeatherGroup[])companions.Clone();
        Groups=Array.AsReadOnly(groups);
    }

    public bool Permits(WeatherClimate climate,WeatherType type)
    {
        if(type==WeatherType.Clear)return true;
        if(climate==WeatherClimate.Lunar || !this[type].Enabled)return false;
        if(climate==WeatherClimate.Volcanic && type==WeatherType.AcidRain)return Settings.VolcanicAcidRain;
        return climate!=WeatherClimate.Volcanic || !Settings.VolcanicDry ||
               (WeatherRules.RainLevel(type)<0 && WeatherRules.SnowLevel(type)<0 &&
                type!=WeatherType.Hail && type!=WeatherType.Waterspout);
    }

    public int Weight(WeatherType type,WeatherClimate climate,bool land,bool water,float? hour=null,bool columns=true)
    {
        if(!Settings.Enabled || climate==WeatherClimate.Lunar || !Permits(climate,type))return 0;
        var row=this[type];
        if(row.Column && (!columns || !(row.Water?water:land)))return 0;
        return hour.HasValue && !row.InWindow(climate,hour.Value)?0:row.Tickets(climate);
    }

    // The game samples integer weights directly. The expanded list is only for tools and compatibility.
    readonly Dictionary<(WeatherClimate,bool,bool,int),IReadOnlyList<WeatherType>> inspection=new();
    public IReadOnlyList<WeatherType> Pool(WeatherClimate climate,bool land=true,bool water=true,float? hour=null)
    {
        var key=(climate,land,water,hour.HasValue?(int)Wrap(hour.Value):-1);
        if(inspection.TryGetValue(key,out var existing))return existing;
        var view=new List<WeatherType>();
        foreach(var row in rows)
            for(int n=Weight(row.Type,climate,land,water,hour);n>0;n--)view.Add(row.Type);
        return inspection[key]=view.AsReadOnly();
    }
    // Leave enough time for the effect to fade in and out before its window closes.
    int StartWeight(WeatherType type,WeatherClimate site,bool land,bool water,float hour,bool columns,float rate)
    {
        int n=Weight(type,site,land,water,hour,columns);
        var t=this[type];
        return n>0 && rate>0 && t.Remaining(site,hour,rate)<=2*WeatherState.FadeSeconds(t.MaxIntensity)?0:n;
    }
    public WeatherType Pick(Random random,WeatherClimate site,bool land,bool water,float hour,bool columns=true,float rate=0,
        ReadOnlySpan<double> ready=default,double clock=0)
    {
        Span<int> ends=stackalloc int[rows.Length];
        int sum=0;
        foreach(var row in rows)
        {
            int indexOfType=(int)row.Type;
            if(ready.IsEmpty || ready[indexOfType]<=clock)
                sum+=StartWeight(row.Type,site,land,water,hour,columns,rate);
            ends[indexOfType]=sum;
        }
        if(sum==0)return WeatherType.Clear;
        int index=random.Next(sum);
        for(int i=0;i<ends.Length;i++)if(index<ends[i])return (WeatherType)i;
        return WeatherType.Clear;
    }
    public WeatherGroup? GroupFor(WeatherType main,WeatherClimate site)
    {
        var region=site==WeatherClimate.Urban?WeatherClimate.Temperate:site;
        foreach(var group in groups)
            if(group.Main==main && group.Climate==region)return group;
        return null;
    }

    public WeatherMembers Accompany(WeatherType main,WeatherClimate site,bool land,bool water,float hour,
        int roll,bool columns=true,float rate=0,ReadOnlySpan<double> ready=default,double clock=0)
    {
        if(!Settings.Companions || GroupFor(main,site) is not {} group || (uint)roll>=group.Percent ||
           Weight(main,site,land,water,hour,columns)==0)return default;
        var result=group.Members;
        for(int i=0;i<WeatherMembers.Capacity;i++)
        {
            var child=result[i];
            if(child==WeatherType.Clear)continue;
            if((!ready.IsEmpty && ready[(int)child]>clock) || StartWeight(child,site,land,water,hour,columns,rate)==0)
                result=result.With(i,WeatherType.Clear);
        }
        return result;
    }
}
#endif
