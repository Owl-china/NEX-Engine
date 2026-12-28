#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Nex.Core;

namespace Nex.App;

// Only scalar values flow into the fixed update. No lookup, parsing or random
// draw depends on the renderer, camera, quality level or frame cadence.
internal readonly record struct VentWeather(float Steam,float Rim,float Heat,float Wind,float Sand,float Arc)
{
    internal static readonly VentWeather Clear=new(0,0,1,0,0,0);
    internal VentWeather Towards(VentWeather next,float f)=>new(
        float.Lerp(Steam,next.Steam,f),float.Lerp(Rim,next.Rim,f),float.Lerp(Heat,next.Heat,f),
        float.Lerp(Wind,next.Wind,f),float.Lerp(Sand,next.Sand,f),float.Lerp(Arc,next.Arc,f));
    internal VentWeather Approach(VentWeather next,float f)
    {
        var v=Towards(next,f);
        // Exponential easing alone can leave residual wind indefinitely.
        return next==Clear && v.Steam<1e-5f && v.Rim<1e-5f && MathF.Abs(v.Heat-1)<.0001f &&
            v.Wind<1e-5f && v.Sand<1e-5f && v.Arc<1e-5f?Clear:v;
    }
}
internal sealed class EruptionClimate
{
    internal readonly record struct Profile(float Duration,float MinPressure,float[] Weight);
    internal readonly record struct Bounds(float Min,float Max)
    {
        internal float Sample(float fraction)=>Min+(Max-Min)*fraction;
    }
    internal readonly Profile[] Profiles=new Profile[4];
    internal readonly float[] Thresholds=[];
    internal readonly int[] AutoStart=[];
    internal readonly bool Thaw,Weather,Cycle;
    private readonly bool _showDirectPanel;
    internal bool ShowPanel(string? mode,int map,int focus)=>_showDirectPanel &&
        mode=="provingground" && focus is >=12 and <24 && map==200+focus;
    internal readonly float Melt,Residual,Rim,Bank,Fringe,Refill,ContactSteam;
    internal readonly float Response=1,DriftRadius,Acceleration,ArcMin,ArcMax,ArcSeconds=1;
    internal readonly int Seed,PreviewShards,TailShards;
    internal readonly float Deep,Dormant,Active,Charge,Recovery,Jitter,FleeRadius,
        TremorGap,Tremor,TremorRadius,ShardScale,SleepCrust,SleepVent=1;
    internal readonly float ChargeStart,TremorRamp,TremorSeconds,TremorHz,TremorBase,TremorVolume,
        ShardPreview,ShardTail,ShardRim,ShardHeight,ShardDrag,ShardStart,ShardEnd;
    internal readonly Bounds ShardHorizontal,ShardVertical,ShardRadius,ShardSpin;
    private readonly Dictionary<WeatherType,VentWeather> _weather=new();

    internal static EruptionClimate Open(string path)=>new(File.Exists(path)?File.ReadAllLines(path):null);
    internal EruptionClimate(string[]? lines)
    {
        if(lines==null)return; // Pre-climate installations.
        const string file="eruption-climate.ini";
        var table=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string section="";
        foreach(string raw in lines)
        {
            string line=raw.Split('#',';')[0].Trim();
            if(line.Length==0)continue;
            if(line.StartsWith('[') && line.EndsWith(']')){section=line[1..^1];continue;}
            int eq=line.IndexOf('=');
            if(eq<1)throw new InvalidDataException($"{file} {line}");
            table[section+"."+line[..eq].Trim()]=line[(eq+1)..].Trim();
        }
        string Read(string key)=>table.Remove(section+"."+key,out var v)?v:
            throw new InvalidDataException($"{file} [{section}] missing {key}");
        float Number(string key,string s,float min,float max)
        {
            if(!float.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out float f)
                || !float.IsFinite(f) || f<min || f>max)
                throw new InvalidDataException($"{file} [{section}] {key}={s} outside {min}..{max}");
            return f;
        }
        float F(string name,float min,float max)=>Number(name,Read(name),min,max);
        int I(string name,int min,int max)
        {
            if(int.TryParse(Read(name),out int n) && n>=min && n<=max)return n;
            throw new InvalidDataException($"{file} [{section}] {name} needs integer {min}..{max}");
        }
        float[] Row(string name,params (float Min,float Max)[] range)
        {
            string[] s=Read(name).Split(',',StringSplitOptions.TrimEntries);
            if(s.Length!=range.Length)throw new InvalidDataException($"{file} {name} needs {range.Length} values");
            float[] v=new float[s.Length];
            for(int i=0;i<s.Length;i++)v[i]=Number(name,s[i],range[i].Min,range[i].Max);
            return v;
        }
        section="Panel";
        _showDirectPanel=table.ContainsKey("Panel.OpenOnDirectLaunch") && I("OpenOnDirectLaunch",0,1)>0;
        section="Thaw";
        Thaw=I("Enabled",0,1)>0;
        Melt=F("MeltSeconds",.1f,30);Residual=F("ResidualSeconds",0,120);
        Rim=F("Rim",1,2.5f);Bank=F("Bank",1,5);Fringe=F("Fringe",0,80);
        Refill=F("Refill",0,5);ContactSteam=F("ContactSteam",0,2);
        section="Weather";
        Weather=I("Enabled",0,1)>0;
        Response=F("Response",.05f,15);DriftRadius=F("DriftRadius",0,30);Acceleration=F("DriftAcceleration",0,60);
        ArcMin=F("ArcMin",.6f,60);ArcMax=F("ArcMax",ArcMin,60);ArcSeconds=F("ArcSeconds",.05f,.5f);
        foreach(var type in Enum.GetValues<WeatherType>())
        {
            if(type==WeatherType.Clear || !table.ContainsKey(section+"."+type))continue;
            var r=Row(type.ToString(),(0,2),(0,5),(.6f,1.5f),(0,2),(0,1),(0,1));
            _weather.Add(type,new(r[0],r[1],r[2],r[3],r[4],r[5]));
        }
        section="Cycle";
        Cycle=I("Enabled",0,1)>0;
        AutoStart=Read("AutoStart").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Select(x=>int.TryParse(x,out var site) && site is >=12 and <24 ? site :
                throw new InvalidDataException($"{file} AutoStart {x}")).Distinct().ToArray();
        Seed=I("Seed",0,int.MaxValue);
        Deep=F("Deep",.25f,3600);Dormant=F("Dormant",.25f,3600);
        Active=F("Active",.25f,3600);Charge=F("Charge",.25f,3600);
        Recovery=F("Recovery",.25f,3600);Jitter=F("Jitter",0,.75f);
        ChargeStart=F("ChargeStart",0,1);
        FleeRadius=F("FleeRadius",0,100);TremorGap=F("TremorGap",.5f,60);
        Tremor=F("Tremor",0,5);TremorRadius=F("TremorRadius",0,4000);
        TremorRamp=F("TremorRamp",0,.95f);TremorSeconds=F("TremorSeconds",.05f,5);
        TremorHz=F("TremorHz",.1f,30);TremorBase=F("TremorBase",0,1);TremorVolume=F("TremorVolume",0,1);
        PreviewShards=I("PreviewShards",0,24);TailShards=I("TailShards",0,24);
        ShardScale=F("ShardScale",.25f,2);SleepCrust=F("SleepCrust",.7f,.995f);SleepVent=F("SleepVent",2,180);
        ShardPreview=F("ShardPreview",0,1);ShardTail=F("ShardTail",0,1);
        ShardRim=F("ShardRim",0,1);ShardHeight=F("ShardHeight",0,30);
        Bounds Pair(string key,float lo,float hi)
        {
            var pair=Row(key,(lo,hi),(lo,hi));
            if(pair[0]>pair[1])throw new InvalidDataException($"{file} {key} needs min,max");
            return new(pair[0],pair[1]);
        }
        ShardHorizontal=Pair("ShardHorizontal",0,500);ShardVertical=Pair("ShardVertical",0,500);
        ShardRadius=Pair("ShardRadius",1,16);ShardSpin=Pair("ShardSpin",0,20);
        ShardDrag=F("ShardDrag",0,2);ShardStart=F("ShardStart",.1f,1);ShardEnd=F("ShardEnd",.1f,1);
        Thresholds=Row("Thresholds",(0,0),(0,1),(0,1),(0,1),(0,1));
        for(int i=0;i<Profiles.Length;i++)
        {
            var a=Row($"Shape0{i+1}",(.2f,4),(.1f,1),(0,100),(0,100),(0,100),(0,100),(0,100));
            Profiles[i]=new(a[0],a[1],a[2..]);
            if(!a.Skip(2).Take(4).Where((w,k)=>w>0 && Thresholds[k]<=a[1]).Any())
                throw new InvalidDataException($"{file} Shape0{i+1} has no common preset at minimum pressure");
        }
        if(table.Count!=0)throw new InvalidDataException($"{file} unknown {table.Keys.First()}");
    }
    internal VentWeather Sample(WeatherType type,float intensity)=>
        Weather && _weather.TryGetValue(type,out var q)?VentWeather.Clear.Towards(q,Math.Clamp(intensity,0,1)):VentWeather.Clear;

    internal int Select(int site,Ra2Game.WaveTrain[] modes,float pressure,float sample)
    {
        var weight=Profiles[site%4].Weight;
        float total=0;
        int last=-1;
        for(int k=0;k<modes.Length;k++)
            if(weight[k]>0 && modes[k].Supports(site) && pressure>=Thresholds[k]){total+=weight[k];last=k;}
        float pick=sample*total;
        for(int k=0;k<modes.Length;k++)
            if(weight[k]>0 && modes[k].Supports(site) && pressure>=Thresholds[k] && (pick-=weight[k])<0)return k;
        return last;
    }
}
#endif
