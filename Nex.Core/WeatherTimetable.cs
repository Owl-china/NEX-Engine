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
        new WeatherTiming(WeatherType.Clear,"TEM,URB,DES,SNO,VOL",22,false,25,75,0f,0f,0,24) with { DesertWeight=34, SnowWeight=23, VolcanicWeight=25 },
        new WeatherTiming(WeatherType.Wind,"TEM,URB,DES,SNO,VOL",16,false,35,85,0.55f,1f,0,24) with { DesertWeight=21, SnowWeight=14, VolcanicWeight=25 },
        new WeatherTiming(WeatherType.LightRain,"TEM,URB,DES",18,false,35,90,0.45f,0.7f,0,24) with { DesertWeight=2 },
        new WeatherTiming(WeatherType.Rain,"TEM,URB,DES",14,false,35,80,0.6f,0.85f,0,24) with { DesertWeight=1 },
        new WeatherTiming(WeatherType.HeavyRain,"TEM,URB",8,false,30,65,0.75f,0.95f,0,24),
        new WeatherTiming(WeatherType.Rainstorm,"TEM,URB",4,false,25,50,0.85f,1f,12,23),
        new WeatherTiming(WeatherType.LightSnow,"SNO",22,false,40,95,0.45f,0.7f,0,24),
        new WeatherTiming(WeatherType.Snow,"SNO",17,false,35,85,0.55f,1f,0,24),
        new WeatherTiming(WeatherType.HeavySnow,"SNO",9,false,30,65,0.75f,0.95f,0,24),
        new WeatherTiming(WeatherType.Blizzard,"SNO",5,true,30,70,0.85f,1f,0,24),
        new WeatherTiming(WeatherType.Storm,"TEM,URB",5,true,30,65,0.85f,1f,13,23),
        new WeatherTiming(WeatherType.Sandstorm,"DES",13,true,30,70,0.8f,1f,9,20),
        new WeatherTiming(WeatherType.Smog,"TEM,URB,VOL",5,false,25,55,0.55f,0.9f,4,10) with { VolcanicWeight=14, VolcanicAllDay=true },
        new WeatherTiming(WeatherType.Heat,"TEM,URB,DES,VOL",2,false,25,55,0.7f,1f,10,18) with { DesertWeight=20, VolcanicWeight=25, VolcanicAllDay=true },
        new WeatherTiming(WeatherType.Aurora,"SNO",7,false,40,85,0.7f,1f,20,5),
        new WeatherTiming(WeatherType.Hail,"TEM,URB,SNO",2,true,12,30,0.55f,1f,12,20) with { SnowWeight=1 },
        new WeatherTiming(WeatherType.AcidRain,"TEM,URB",1,true,20,45,0.55f,1f,0,24),
        Event(WeatherType.Tornado,13,22),
        Event(WeatherType.DustDevil,10,18) with { VolcanicWeight=5 },
        Event(WeatherType.FireWhirl,11,19) with { VolcanicWeight=4, VolcanicAllDay=true },
        Event(WeatherType.Waterspout,6,20),
        Event(WeatherType.ElectromagneticStorm,0,24) with { DesertWeight=2, VolcanicWeight=2 },
    ];
    static WeatherPair[] InitialPairs()=>
    [
        new(WeatherType.LightSnow,WeatherClimate.Snow,WeatherType.Aurora,25),
        new(WeatherType.Snow,WeatherClimate.Snow,WeatherType.Aurora,12),
        new(WeatherType.Heat,WeatherClimate.Desert,WeatherType.DustDevil,20),
        new(WeatherType.Heat,WeatherClimate.Desert,WeatherType.FireWhirl,5),
        new(WeatherType.Sandstorm,WeatherClimate.Desert,WeatherType.DustDevil,14),
        new(WeatherType.Sandstorm,WeatherClimate.Desert,WeatherType.FireWhirl,4),
        new(WeatherType.Heat,WeatherClimate.Volcanic,WeatherType.DustDevil,12),
        new(WeatherType.Heat,WeatherClimate.Volcanic,WeatherType.FireWhirl,20),
        new(WeatherType.Storm,WeatherClimate.Temperate,WeatherType.Tornado,8),
        new(WeatherType.Storm,WeatherClimate.Temperate,WeatherType.Waterspout,6),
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
            r.Flag("Companions",timing.Companions));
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
                DesertWeight=layer.Int("Weight.DES",old.DesertWeight,-1,100),
                SnowWeight=layer.Int("Weight.SNO",old.SnowWeight,-1,100),
                VolcanicWeight=layer.Int("Weight.VOL",old.VolcanicWeight,-1,100),
                VolcanicAllDay=layer.Flag("AllDay.VOL",old.VolcanicAllDay)
            });
        }
        pairs=previous==null?InitialPairs():(WeatherPair[])previous.pairs.Clone();
        for(int i=0;i<pairs.Length;i++)
        {
            var pair=pairs[i];
            var layer=new Layer(sections?.GetValueOrDefault("Weather."+pair.Main));
            pairs[i]=pair with {Percent=layer.Int(pair.Key,pair.Percent,0,100)};
        }
        Pairs=Array.AsReadOnly(pairs);
    }
    internal bool SameSchedule(WeatherTimetable other)=>Settings==other.Settings &&
        rows.AsSpan().SequenceEqual(other.rows) && pairs.AsSpan().SequenceEqual(other.pairs);

}
#endif
