#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Nex.Core;
using static System.MathF;
using Wave=Nex.App.Ra2Game.WaveTrain;

namespace Nex.App;

internal sealed record SeaEruptionRules
{
    internal sealed record Group(SeaPlume Id,EffectRange Period,List<(SeaPlume Kind,int Weight)> Variants);
    internal List<Group> Groups { get; init; }=new();
    internal SeaAudioRules Audio { get; init; }=new();
    internal bool Enabled=true;
    internal int Region=1500,Limit=12,Attempts=18,Clearance=26,Separation=92,Mirror=50;
    internal EffectRange Scale=new(.8f,1.17f);
    internal float LeadIn=1.2f,Heat=1;

    internal bool Runs(bool activity,int flow)=>activity && Enabled && flow>0 && Limit>0 && Groups.Count>0;
}

internal sealed record TerrainActivityRules
{
    internal bool Enabled=true,Cycle=true,Manual=true,QuickPreview=true;
    internal SeaEruptionRules Eruptions { get; init; }=new();
    internal bool Shore=true;
    internal int AshWidth=52,CrustWidth=19;
    internal float Scree=1;
    internal int Shape=3,StartCharge=26,Drops=104,SeaSpacing=106,BankSpacing=215,
        Stones=3,CrackSpacing=245,Clearance=50,Ash=26,Embers=17,Wind=21;
    internal float Travel=.75f,Jet=1,Smoke=1,Surge=.74f,Bubbles=1.05f,Roll=1,Spray=1,
        Seep=1,Cracks=1,Steam=1,Refraction=1.1f,SeaPeriod=4.2f,StonePeriod=8.7f,PuffPeriod=7;

    internal static TerrainActivityRules Parse(string ini)
    {
        var values=UnitRules.ParseSections(ini);
        var r=new TerrainActivityRules();
        string section="Activity";
        string? Read(string name)=>values.TryGetValue(section,out var s)?s.GetValueOrDefault(name):null;
        int I(string key,int fallback,int lo,int hi)=>int.TryParse(Read(key),out int n)?Math.Clamp(n,lo,hi):fallback;
        float F(string key,float fallback,float lo,float hi)=>
            float.TryParse(Read(key),NumberStyles.Float,CultureInfo.InvariantCulture,out float f) && float.IsFinite(f)
            ?Math.Clamp(f,lo,hi):fallback;
        float Percent(string key,float baseline,int hi=200)=>I(key,(int)Round(baseline*100),0,hi)/100f;
        r.Enabled=I("Enabled",1,0,1)!=0;
        r.Cycle=I("Cycle",1,0,1)!=0;
        r.Manual=I("Manual",1,0,1)!=0;
        r.QuickPreview=I("QuickPreview",1,0,1)!=0;
        r.Shape=I("Shape",r.Shape,1,4);
        r.StartCharge=I("StartCharge",r.StartCharge,-1,100);
        r.Drops=I("Drops",r.Drops,0,120);
        r.Travel=F("Travel",r.Travel,0,2);
        r.Jet=Percent("Jet",r.Jet);
        r.Smoke=Percent("Smoke",r.Smoke);
        r.Surge=Percent("Surge",r.Surge);
        section="Sea";
        r.SeaSpacing=I("Spacing",r.SeaSpacing,55,260);
        r.SeaPeriod=F("Period",r.SeaPeriod,1.5f,18);
        r.Bubbles=Percent("Bubbles",r.Bubbles,160);
        r.Roll=Percent("Roll",r.Roll);
        r.Spray=Percent("Spray",r.Spray);
        section="SeaEruptions";
        var p=r.Eruptions;
        p.Enabled=I("Enabled",1,0,1)!=0;
        p.Region=I("Region",p.Region,640,6000);
        p.Limit=I("Limit",p.Limit,0,48);
        p.Attempts=I("Attempts",p.Attempts,1,64);
        p.Clearance=I("Clearance",p.Clearance,18,110);
        p.Separation=I("Separation",p.Separation,0,800);
        p.Mirror=I("Mirror",p.Mirror,0,100);
        p.LeadIn=F("LeadIn",p.LeadIn,0,120);
        float scale=F("ScaleMin",p.Scale.Min,.4f,2);
        p.Scale=new(scale,F("ScaleMax",MathF.Max(scale,p.Scale.Max),scale,2));
        p.Heat=Percent("Heat",p.Heat);
        // Each section supplies one independent timer and its weighted playlist.
        // Iterate timers in stable order, regardless of the order of INI sections.
        foreach(var id in Enum.GetValues<SeaPlume>())
        {
            section="SeaEruptions."+id;
            if(!values.TryGetValue(section,out var group))continue;
            float min=F("Min",0,0,600);
            if(min==0)continue;
            min=MathF.Max(1,min);
            var variants=new List<(SeaPlume,int)>();
            foreach(string key in group.Keys)
            {
                if(!Enum.TryParse<SeaPlume>(key,true,out var kind) ||
                    !key.Equals(kind.ToString(),StringComparison.OrdinalIgnoreCase) || !Enum.IsDefined(kind))continue;
                int weight=I(key,0,0,100);
                if(weight>0)variants.Add((kind,weight));
            }
            if(variants.Count>0)p.Groups.Add(new(id,new(min,F("Max",min,min,600)),variants));
        }
        section="SeaEruptionAudio";
        var sound=p.Audio;
        sound.Enabled=I("Enabled",1,0,1)!=0;
        sound.Master=Percent("Master",sound.Master,100);
        sound.MaxShots=I("MaxShots",sound.MaxShots,0,8);
        sound.RepeatSeconds=F("RepeatSeconds",sound.RepeatSeconds,0,5);
        sound.FadeSeconds=F("FadeSeconds",sound.FadeSeconds,0,1);
        sound.LateSeconds=F("LateSeconds",sound.LateSeconds,0,1);
        sound.Pitch=Percent("Pitch",sound.Pitch,12);
        foreach(var kind in Enum.GetValues<SeaPlume>())
            if(values.TryGetValue(section+"."+kind,out var tracks))sound.Read(kind,tracks);
        section="Rock";
        r.BankSpacing=I("Spacing",r.BankSpacing,80,640);
        r.Seep=Percent("Seep",r.Seep);
        r.Stones=I("Stones",r.Stones,0,8);
        r.StonePeriod=F("Period",r.StonePeriod,2,90);
        r.CrackSpacing=I("CrackSpacing",r.CrackSpacing,100,540);
        r.Clearance=I("Clearance",r.Clearance,0,160);
        r.Cracks=Percent("Cracks",r.Cracks);
        r.Steam=Percent("Steam",r.Steam);
        r.PuffPeriod=F("PuffPeriod",r.PuffPeriod,2,60);
        section="Shore";
        r.Shore=I("Enabled",1,0,1)!=0;
        r.AshWidth=I("AshWidth",r.AshWidth,0,80);
        r.CrustWidth=I("CrustWidth",r.CrustWidth,0,28);
        r.Scree=Percent("Scree",r.Scree,180);
        section="Air";
        r.Ash=I("Ash",r.Ash,0,100);
        r.Embers=I("Embers",r.Embers,0,100);
        r.Wind=I("Wind",r.Wind,-120,120);
        r.Refraction=Percent("Refraction",r.Refraction);
        return r;
    }
}

public sealed partial class Ra2Game
{
    internal static TerrainActivity ReadTerrainActivity(int seed)
        =>TerrainActivity.Open(VPath("terrain-activity.ini"),VPath("eruption-climate.ini"),
            VPath("eruption-pulses.ini"),seed);
}

// Run the game's own period selector and pulse player on an isolated visual
// clock. World RNG, collisions, units and the proving ground remain untouched.
internal sealed class TerrainActivity
{
    internal readonly TerrainActivityRules Config;
    readonly EruptionClimate climate;
    readonly Wave[] modes;
    readonly int selected,seed;
    VentCycle? period;
    Wave? current;
    const int Hz=60;
    long ticks,ignition;
    double advection;
    bool keyHeld;
    internal VentPhase Phase=>period?.Phase??VentPhase.Off;
    internal Wave? Waveform=>current;
    internal Wave? Style=>current??(modes.Length!=0?modes[selected]:null);
    internal float CrustShare=>modes.Length!=0?modes[selected].CrustShare:Wave.DefaultCrustShare;
    internal float Age {get;private set;}
    internal float Time {get;private set;}
    // Integrate the unfinished fraction too. Cold periods must not step
    // backwards on displays running faster than the 60 Hz visual clock.
    double ExtraSpeed=>Config.Surge*Surge-.38*Cold;
    internal float FlowTime=>(float)(Time+advection+(Time-ticks/(double)Hz)*ExtraSpeed);
    internal float Pressure {get;private set;}
    internal float BuildUp {get;private set;}
    internal float Heat {get;private set;}
    internal float Surge {get;private set;}
    internal float Cold=>period?.Cold??0;
    internal float SleepCrust=>Cold*climate.SleepCrust;
    internal float Unrest=>period?.Restless??0;
    internal float Warning=>current==null || Age>=0?0:Max(0,1+Age/current.Warning);
    internal int Events {get;private set;}

    internal static TerrainActivity Open(string path,string calendar,string pulses,int seed)
    {
        var settings=new TerrainActivityRules();
        EruptionClimate climate=new(null);
        Wave[] modes=[];
        int selected=0;
        static bool Unavailable(Exception ex)=>ex is IOException or InvalidDataException or UnauthorizedAccessException
            or FormatException or OverflowException;
        try { if(File.Exists(path))settings=TerrainActivityRules.Parse(File.ReadAllText(path)); }
        catch(Exception e) when(Unavailable(e)){Console.Error.WriteLine("Using default terrain effects: "+e.Message);}
        try { climate=EruptionClimate.Open(calendar); }
        catch(Exception e) when(Unavailable(e)){Console.Error.WriteLine("Terrain cycle disabled: "+e.Message);}
        try { modes=Wave.Load(File.ReadAllLines(pulses),out selected); }
        catch(Exception e) when(Unavailable(e)){Console.Error.WriteLine("Using ambient lava: "+e.Message);}
        return new(settings,climate,modes,selected,seed);
    }

    internal TerrainActivity(TerrainActivityRules config,EruptionClimate climate,Wave[] modes,int selected,int seed)
    {
        Config=config;
        this.climate=climate;
        this.modes=modes;
        this.selected=selected;
        this.seed=climate.Seed!=0?climate.Seed:seed;
        Reset();
    }

    void Reset()
    {
        ticks=Events=0;
        advection=0;
        keyHeld=false;
        current=null;
        Age=Time=Pressure=BuildUp=Heat=Surge=0;
        if(!Config.Enabled || !Config.Cycle || !climate.Cycle || modes.Length==0)return;
        period=new VentCycle(11+Config.Shape,climate,seed);
        period.Toggle(false);
        if(Config.StartCharge<0)return;
        // Open on the lead-in to the first eruption. Future periods are complete.
        for(int i=0;i<3;i++)period.Step(period.Duration);
        period.Step(period.Duration*Config.StartCharge*.01f);
    }

    internal void Input(bool down)
    {
        if(down && !keyHeld && Config.Manual)Begin(false);
        keyHeld=down;
    }
    internal void Preview()
    {
        if(Config.QuickPreview)Begin(false);
    }
    void Begin(bool natural)
    {
        if(period==null || current!=null)return;
        int index=natural?period.Choose(modes):selected;
        current=modes[(uint)index<modes.Length?index:selected];
        ignition=ticks;
        Age=-current.Warning;
        period.Track(Age,current.Tail);
        Events++;
    }

    internal void Advance(float seconds)
    {
        if(!float.IsFinite(seconds))return;
        seconds=Max(0,seconds);
        if(seconds<Time)Reset();
        Time=seconds;
        if(period==null)return;
        long target=(long)((double)seconds*Hz+1e-5);
        const float dt=1f/Hz;
        while(ticks<target)
        {
            advection+=ExtraSpeed/Hz;
            ticks++;
            if(current!=null)
            {
                Age=(ticks-ignition)/(float)Hz-current.Warning;
                period.Track(Age,current.Tail);
                if(Age>=current.End)
                {
                    current=null;
                    period.Recover();
                }
            }
            period.Step(dt);
            if(period.Phase==VentPhase.Ready)Begin(true);
            Pressure=current?.Pressure(Age)??0;
            BuildUp=current?.BuildUp(Age)??0;
            float load=Min(1,.32f*Unrest+.23f*Warning+.30f*BuildUp+.88f*Pressure);
            Surge+=(load-Surge)*(load>Surge?.105f:.025f);
            float targetHeat=Max(load,Pressure);
            Heat+=(targetHeat-Heat)*(targetHeat>Heat?.050f:.006f);
        }
    }
}
#endif
