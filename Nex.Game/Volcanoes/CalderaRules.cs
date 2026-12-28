#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

internal sealed record CalderaRules
{
    internal bool Enabled=true,Frontier=true,Arch=true,Columns=true,Shelf=true,Cascades=true,
        Obsidian=true,Sulphur=true,Caldera=true;
    internal float Detail=1,Crust=1,FreezeSeconds=14,Drift=1,Tide=8,TideSeconds=10,Bounce=1,Range=145,Scars=1;
    internal int Rafts=16,Patrol=1,Verge=62;
    internal bool Cycle=true;
    internal readonly record struct Site(int X,int Y,float Scale);
    internal Site Islands=new(-800,-670,.46f),Rift=new(-620,350,.75f);

    internal static CalderaRules Parse(string ini)
    {
        var data=UnitRules.ParseSections(ini);
        string section="Geology";
        string? Read(string name)=>data.TryGetValue(section,out var s)?s.GetValueOrDefault(name):null;
        int Get(string key,int old,int lo,int hi)=>int.TryParse(Read(key),out int n)?Math.Clamp(n,lo,hi):old;
        bool Flag(string key)=>Get(key,1,0,1)!=0;
        Site Location(string key,Site fallback)
        {
            string? v=Read(key);
            if(string.Equals(v?.Trim(),"off",StringComparison.OrdinalIgnoreCase))return default;
            var fields=v?.Split(',');
            if(fields?.Length!=3 || !int.TryParse(fields[0],out int x) || !int.TryParse(fields[1],out int y)
                || !int.TryParse(fields[2],out int scale))return fallback;
            return new(Math.Clamp(x,-1500,1500),Math.Clamp(y,-750,750),Math.Clamp(scale,25,100)/100f);
        }
        var r=new CalderaRules
        {
            Enabled=Flag("Enabled"), Arch=Flag("Arch"), Columns=Flag("Columns"), Shelf=Flag("Shelf"),
            Cascades=Flag("Cascades"), Obsidian=Flag("Obsidian"), Sulphur=Flag("Sulphur"),
            Caldera=Flag("Caldera"),Detail=Get("Detail",100,40,150)/100f
        };
        section="Melt";
        r.Crust=Get("Crust",100,0,150)/100f;
        r.FreezeSeconds=Get("FreezeSeconds",14,4,80);
        r.Rafts=Get("Rafts",16,0,36);
        r.Drift=Get("Drift",100,0,200)/100f;
        r.Tide=Get("Tide",8,0,12);
        r.TideSeconds=Get("TideSeconds",10,3,60);
        r.Bounce=Get("Bounce",100,0,180)/100f;
        r.Range=Get("Range",145,30,210);
        r.Scars=Get("Scars",100,0,160)/100f;
        section="Placement";
        r.Frontier=Flag("Frontier");
        r.Patrol=Get("Patrol",1,0,2);
        r.Verge=Get("Verge",62,0,150);
        r.Cycle=Flag("Cycle");
        r.Islands=Location("Islands",r.Islands);
        r.Rift=Location("Rift",r.Rift);
        return r;
    }

    internal static CalderaRules Load()
    {
        string path=Path.Combine(AppContext.BaseDirectory,"Volcanic","caldera.ini");
        try { if(File.Exists(path))return Parse(File.ReadAllText(path)); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or FormatException)
        {Console.Error.WriteLine("Caldera configuration unavailable: "+e.Message);}
        return new();
    }

    internal float Level(float t)
    {
        float phase=t*Tau/TideSeconds;
        return Tide*(.50f+.395f*Sin(phase)+.105f*Sin(2*phase-.87f));
    }

    // The wall shader uses the same two travelling waves as the vehicle lights.
    internal static float Pulse(float x,float y,float t)=>
        .76f+.29f*Sin(.039f*x+.055f*y+2.16f*t)+.19f*Sin(.081f*x-.026f*y-3.77f*t);
}

internal sealed partial class CalderaLandscape : IDisposable
{
    internal const int Width=1504,Height=752,Left=-752,Top=-234;
    internal readonly CalderaRules Settings;
    internal readonly CalderaRules.Site Anchor;
    readonly GraphicsQuality quality;
    readonly int seed;
    readonly float glow;
    readonly bool fixedLight;
    internal CalderaLandscape(CalderaRules rules,GraphicsQuality quality,int seed,CalderaRules.Site site,float glow,bool fixedLight=false)
    {
        Settings=rules;
        this.quality=quality;
        this.seed=seed;
        Anchor=site;
        this.glow=glow;
        this.fixedLight=fixedLight;
    }
    static float Sat(float t)=>Math.Clamp(t,0,1);
    static float Ease(float t){t=Sat(t);return t*t*(3-2*t);}
    static float Sq(float t)=>t*t;
    static byte Byte(float t)=>(byte)Math.Clamp((int)(t+.5f),0,255);
    static float Rand(int n)
    {
        uint k=unchecked((uint)n);
        k=unchecked((k^k>>16)*0x7feb352du);
        k=unchecked((k^k>>15)*0x846ca68bu);
        return ((k^k>>16)>>8)*(1f/16777216);
    }
    internal Vector2 Local(float x,float y)=>new((x-Anchor.X)/Anchor.Scale,(y-Anchor.Y)/Anchor.Scale);
}
#endif
