#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Table=System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;

namespace Nex.Core;

public sealed partial class WeatherTimetable
{
    static WeatherTiming Event(WeatherType type,int start,int end)
    {
        var p=WeatherEvents.Find(type)!;
        return new(type,p.Theaters,p.Weight,p.Warn,p.MinSeconds,p.MaxSeconds,p.MinIntensity,p.MaxIntensity,start,end)
            {Enabled=p.Enabled,Column=p.Vortex,Water=p.Water};
    }
    static WeatherTiming[] Defaults()=>
    [
        new WeatherTiming(WeatherType.Clear,"TEM,URB,DES,SNO,VOL",25,false,25,60,0f,0f,0,24) with { DesertWeight=30, SnowWeight=15 },
        new WeatherTiming(WeatherType.Wind,"TEM,URB,DES,SNO,VOL",15,false,28,65,0.55f,1f,0,24) with { DesertWeight=20, SnowWeight=10 },
        new WeatherTiming(WeatherType.LightRain,"TEM,URB,DES,SNO",13,false,30,65,0.45f,0.7f,0,24) with { DesertWeight=1, SnowWeight=1, SnowStartHour=11, SnowEndHour=17 },
        new WeatherTiming(WeatherType.Rain,"TEM,URB,DES,SNO",8,false,25,52,0.6f,0.85f,0,24) with { DesertWeight=1, SnowWeight=1, SnowStartHour=12, SnowEndHour=16 },
        new WeatherTiming(WeatherType.HeavyRain,"TEM,URB,DES",5,false,20,42,0.75f,0.95f,12,22) with { DesertWeight=1 },
        new WeatherTiming(WeatherType.Rainstorm,"TEM,URB",4,false,18,36,0.85f,1f,13,23),
        new WeatherTiming(WeatherType.LightSnow,"TEM,URB,SNO",4,false,35,72,0.45f,0.7f,18,9) with { SnowWeight=25, SnowStartHour=0, SnowEndHour=24 },
        new WeatherTiming(WeatherType.Snow,"TEM,URB,SNO",3,false,30,60,0.55f,1f,19,8) with { SnowWeight=15, SnowStartHour=0, SnowEndHour=24 },
        new WeatherTiming(WeatherType.HeavySnow,"TEM,URB,SNO",2,false,24,48,0.75f,0.95f,20,7) with { SnowWeight=10, SnowStartHour=0, SnowEndHour=24 },
        new WeatherTiming(WeatherType.Blizzard,"TEM,URB,SNO",1,true,25,46,0.85f,1f,20,8) with { SnowWeight=5, SnowStartHour=0, SnowEndHour=24 },
        new WeatherTiming(WeatherType.Storm,"TEM,URB",3,true,26,48,0.85f,1f,13,23),
        new WeatherTiming(WeatherType.Sandstorm,"DES,VOL",10,true,26,50,0.8f,1f,10,20) with { VolcanicWeight=1 },
        new WeatherTiming(WeatherType.Smog,"TEM,URB,SNO,VOL",10,false,20,45,0.55f,0.9f,4,10) with { SnowWeight=1, VolcanicAllDay=true },
        new WeatherTiming(WeatherType.Heat,"DES,VOL",20,false,25,48,0.7f,1f,10,18) with { VolcanicWeight=30, VolcanicAllDay=true },
        new WeatherTiming(WeatherType.Aurora,"SNO",10,false,35,68,0.7f,1f,20,5),
        new WeatherTiming(WeatherType.Hail,"TEM,URB,SNO",1,true,12,24,0.55f,1f,12,20) with { SnowWeight=2 },
        new WeatherTiming(WeatherType.AcidRain,"VOL",5,true,8,14,0.55f,1f,0,24) with { VolcanicWeight=5, CooldownSeconds=240 },
        Event(WeatherType.Tornado,12,22) with { DesertWeight=2, SnowWeight=1 },
        Event(WeatherType.DustDevil,10,18),
        Event(WeatherType.FireWhirl,11,19) with { VolcanicWeight=10, VolcanicAllDay=true },
        Event(WeatherType.Waterspout,6,20) with { DesertWeight=1, SnowWeight=1 },
        Event(WeatherType.ElectromagneticStorm,0,24) with { VolcanicWeight=1 },
    ];

    sealed class Layer(Dictionary<string,string>? section)
    {
        public string Text(string name,string old)=>section?.GetValueOrDefault(name,old)??old;
        public bool Flag(string name,bool old)=>Text(name,"").Trim().ToLowerInvariant() switch
        {
            "true" or "yes" or "1"=>true, "false" or "no" or "0"=>false, _=>old
        };
        public float Number(string name,float old,float min,float max)=>
            float.TryParse(Text(name,""),NumberStyles.Float,CultureInfo.InvariantCulture,out float n)&&float.IsFinite(n)
                ?Math.Clamp(n,min,max):old;
        public int Int(string name,int old,int min,int max)=>
            int.TryParse(Text(name,""),NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?Math.Clamp(n,min,max):old;
    }

    internal WeatherTimetable(WeatherTimetable? previous=null,Table? sections=null)
    {
        var r=new Layer(sections?.GetValueOrDefault("Weather.Schedule"));
        var timing=previous?.Settings??new WeatherIntervals();
        float first=r.Number("FirstGapMin",timing.FirstGapMin,0,600), gap=r.Number("GapMin",timing.GapMin,0,600);
        Settings=new(r.Flag("Enabled",timing.Enabled),first,MathF.Max(first,r.Number("FirstGapMax",timing.FirstGapMax,0,600)),
            gap,MathF.Max(gap,r.Number("GapMax",timing.GapMax,0,600)),r.Int("WarningSeconds",timing.WarningSeconds,0,60),
            r.Flag("VolcanicDry",timing.VolcanicDry),r.Int("OpenWaterCells",timing.OpenWaterCells,1,9),
            r.Flag("Companions",timing.Companions),r.Flag("VolcanicAcidRain",timing.VolcanicAcidRain));
        rows=previous==null ? Defaults() : (WeatherTiming[])previous.rows.Clone();
        foreach(var old in rows)
        {
            var t=old.Type;
            var layer=new Layer(sections?.GetValueOrDefault("Weather."+t));
            if(rows[(int)t].Type!=t)throw new InvalidOperationException("Weather timing order "+t);
            var item=old;
            if(WeatherEvents.Find(t)!=null)
            {
                // Existing wind columns and EM storms keep their original profile as source.
                var p=Event(t,old.StartHour,old.EndHour);
                item=old with { Theaters=p.Theaters,Weight=p.Weight,Warn=p.Warn,Enabled=p.Enabled,
                    MinSeconds=p.MinSeconds,MaxSeconds=p.MaxSeconds,MinIntensity=p.MinIntensity,MaxIntensity=p.MaxIntensity };
            }
            else
            {
                float min=layer.Number("MinSeconds",old.MinSeconds,1,600);
                item=old with { Theaters=layer.Text("Theaters",old.Theaters),Weight=layer.Int("Weight",old.Weight,0,100),
                    MinSeconds=min,MaxSeconds=MathF.Max(min,layer.Number("MaxSeconds",old.MaxSeconds,1,600)) };
                if(t!=WeatherType.Clear)
                {
                    float low=layer.Number("MinIntensity",old.MinIntensity,.05f,1);
                    item=item with { Enabled=layer.Flag("Enabled",old.Enabled),Warn=layer.Flag("Warn",old.Warn),
                        MinIntensity=low,MaxIntensity=MathF.Max(low,layer.Number("MaxIntensity",old.MaxIntensity,.05f,1)) };
                }
            }
            rows[(int)t]=Compile(item with
            {
                StartHour=t==WeatherType.Clear?0:layer.Int("StartHour",old.StartHour,0,23),
                EndHour=t==WeatherType.Clear?24:layer.Int("EndHour",old.EndHour,1,24),
                SnowStartHour=t==WeatherType.Clear?-1:layer.Int("StartHour.SNO",old.SnowStartHour,-1,23),
                SnowEndHour=t==WeatherType.Clear?-1:layer.Int("EndHour.SNO",old.SnowEndHour,-1,24),
                CooldownSeconds=t==WeatherType.Clear?0:layer.Number("CooldownSeconds",old.CooldownSeconds,0,3600),
                DesertWeight=layer.Int("Weight.DES",old.DesertWeight,-1,100),
                SnowWeight=layer.Int("Weight.SNO",old.SnowWeight,-1,100),
                VolcanicWeight=layer.Int("Weight.VOL",old.VolcanicWeight,-1,100),
                VolcanicAllDay=layer.Flag("AllDay.VOL",old.VolcanicAllDay)
            });
        }
        groups=new WeatherGroup[WeatherGroup.Defaults.Count];
        for(int i=0;i<groups.Length;i++)
        {
            var group=previous==null?WeatherGroup.Defaults[i]:previous.groups[i];
            var layer=new Layer(sections?.GetValueOrDefault("Weather."+group.Main));
            var members=group.Members;
            if(sections?.GetValueOrDefault("Weather."+group.Main)?.TryGetValue(group.MembersKey,out var csv)==true)
                members=WeatherGroup.Defaults[i].SelectMembers(csv);
            groups[i]=group with {Percent=layer.Int(group.Key,group.Percent,0,100),Members=members};
        }
        Groups=Array.AsReadOnly(groups);
    }
    internal bool SameSchedule(WeatherTimetable other)=>Settings==other.Settings &&
        rows.AsSpan().SequenceEqual(other.rows) && groups.AsSpan().SequenceEqual(other.groups);

}
#endif
