#if NEX_BETA
using System;
using System.Globalization;
using System.IO;
using Nex.Engine.Formats;
using static System.MathF;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

internal sealed class ConsoleProfile
{
    internal static readonly ConsoleProfile Active=Load();
    internal readonly float Longitude,Latitude,Drift,Drag,ZoomStep,Hover,Transfer,CloudDrift;
    internal readonly int InspectModifier;
    internal readonly float MaxZoom,InspectZoom,PolarStart,PolarEnd,CloseClouds;
    internal readonly float MoonPeriod,MoonTilt,MoonOrbit,MoonFlatten,MoonPhase,SunPeriod,SunRadius;
    internal readonly float FlightHeight,ArrowWidth,ArrowHead,FlightDash,FlightGap;
    internal readonly Ink AlliedArrow,SovietArrow;
    internal readonly float SkyExposure,SunGlow,SolarExposure,SunSaturation,MoonScale;
    internal readonly float CoronaSeconds,CoronaIntensity,EclipseDistance;
    internal readonly bool ShowFlights,RouteNumbers;
    internal readonly IniSection? CampaignSides;
    internal readonly float Lock,CloudOpacity;
    internal readonly IniSection? CampaignSites,CampaignPhotos;
    internal readonly float TrailPause,PhotoTime,PhotoFade;
    internal readonly float BriefFade,PhotoPush,PhotoShift,MapPeriod,MapSweep,MapOpen,ReadyTime,FlyTime;
    internal readonly IniSection? ObjectiveLinks,FieldNotes,OperationNames;
    internal readonly string[] DifficultyHints=new string[4];
    internal readonly float Fold,ScanPeriod,ScanTime,TrailTime,Coast,Parallax;
    internal float ScanProgress(float seconds)
    {
        float phase=seconds%ScanPeriod;
        return ScanTime>0&&phase<ScanTime?phase/ScanTime:-1;
    }
    private static ConsoleProfile Load()
    {
        try {return new(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","CommandInterface.ini")));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return new("");}
    }
    internal ConsoleProfile(string text)
    {
        var ini=IniFile.ParseText(text);
        ObjectiveLinks=ini.GetSection("CampaignObjectives");
        FieldNotes=ini.GetSection("CampaignIntel");
        OperationNames=ini.GetSection("CampaignNames");
        for(int i=0;i<DifficultyHints.Length;i++)
            DifficultyHints[i]=ini.ReadString("CampaignPanel","Difficulty"+i)??"";
        float Value(string section,string key,float fallback,float min,float max)=>
            float.TryParse(ini.ReadString(section,key),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)
                && float.IsFinite(n) ? Math.Clamp(n,min,max) : fallback;
        CampaignPhotos=ini.GetSection("CampaignPhotos");
        float Panel(string key,float ms,float min=0,float max=3000)=>Value("CampaignPanel",key,ms,min,max)/1000;
        BriefFade=Panel("BriefFade",500);
        PhotoPush=Value("CampaignPanel","PhotoPush",4,0,12)/100;
        PhotoShift=Value("CampaignPanel","PhotoShift",5,0,14);
        MapPeriod=Panel("ScanPeriod",12000,2000,60000);
        MapSweep=Panel("ScanTime",1700,0,MapPeriod*500);
        MapOpen=Panel("MapOpen",420);
        ReadyTime=Panel("Prepare",720);
        FlyTime=Panel("Approach",1650,0,5000);
        Fold=Value("CampaignDeck","Fold",590,100,1200)/1000;
        ScanPeriod=Value("CampaignDeck","ScanPeriod",6000,2000,60000)/1000;
        ScanTime=Value("CampaignDeck","ScanTime",850,0,ScanPeriod*500)/1000;
        TrailTime=Value("CampaignDeck","Trail",1550,200,5000)/1000;
        TrailPause=Value("CampaignDeck","TrailPause",3500,500,60000)/1000;
        PhotoTime=Value("CampaignDeck","PhotoTime",5000,0,60000)/1000;
        if(PhotoTime>0)PhotoTime=Max(1,PhotoTime);
        PhotoFade=Value("CampaignDeck","PhotoFade",350,0,900)/1000;
        Coast=Value("CampaignDeck","Coast",180,0,600)/1000;
        Parallax=Value("CampaignDeck","Parallax",9,0,20);
        CampaignSites=ini.GetSection("CampaignSites");
        CampaignSides=ini.GetSection("CampaignSides");
        MaxZoom=Value("Orbit","CampaignZoom",3.4f,1,6);
        InspectZoom=Value("Orbit","InspectZoom",3,1,5);
        CloseClouds=Value("Orbit","CloseClouds",20,0,100)/100;
        PolarStart=Value("Orbit","PolarStart",55,49,70);
        PolarEnd=Value("Orbit","PolarEnd",75,PolarStart+5,84);
        MoonPeriod=Value("Orrery","MoonSeconds",32,10,600);
        MoonTilt=Value("Orrery","MoonTilt",38,-62,62)*OrbitalArt.Rad;
        MoonOrbit=Value("Orrery","MoonOrbit",1.34f,1.1f,1.9f);
        MoonFlatten=Value("Orrery","MoonMinor",36,15,85)/100;
        MoonPhase=Value("Orrery","MoonStart",0,-180,180)*OrbitalArt.Rad;
        SunPeriod=Value("Orrery","YearSeconds",68,25,1200);
        SunRadius=Value("Orrery","SunSize",19,14,66);
        SunSaturation=Value("Orrery","SunSaturation",36,0,100)/100;
        MoonScale=Value("Orrery","MoonScale",85,60,110)/100;
        EclipseDistance=Value("Orrery","EclipseDistance",2.4f,0,65);
        ShowFlights=ini.GetSection("FlightRoutes")?.ReadBool("Enabled")??true;
        RouteNumbers=ini.GetSection("FlightRoutes")?.ReadBool("RimNumbers")??true;
        FlightHeight=Value("FlightRoutes","Altitude",12,0,28)/100;
        Ink Color(string key,Ink fallback)
        {
            string? text=ini.ReadString("FlightRoutes",key);
            return text is {Length:6} && uint.TryParse(text,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var rgb)
                ? ((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb):fallback;
        }
        AlliedArrow=Color("AlliedColor",(66,163,255));SovietArrow=Color("SovietColor",(255,72,66));
        ArrowWidth=Value("FlightRoutes","Width",4,2,8);
        ArrowHead=Value("FlightRoutes","HeadLength",15,9,26);
        FlightDash=Value("FlightRoutes","DashLength",12,4,30);
        FlightGap=Value("FlightRoutes","DashGap",7,2,20);
        SkyExposure=Value("Orrery","SkyExposure",85,25,100)/100;
        SunGlow=Value("Orrery","SunGlow",40,0,100)/100;
        SolarExposure=Value("Orrery","SolarExposure",82,50,100)/100;
        CoronaSeconds=Value("Orrery","CoronaSeconds",5.6f,2,24);
        CoronaIntensity=Value("Orrery","CoronaIntensity",85,0,100)/100;
        Lock=Value("Orbit","Lock",720,100,2400)/1000;
        CloudOpacity=Value("Orbit","CloudOpacity",87,0,100)/100;
        Longitude=Value("Orbit","Longitude",110,-180,180);
        Latitude=Value("Orbit","Latitude",25,-75,75);
        Drift=Value("Orbit","Drift",1.65f,-10,10);
        Drag=Value("Orbit","Drag",26,1,100)/100;
        ZoomStep=Value("Orbit","ZoomStep",12,1,50)/100;
        Hover=Value("Motion","Hover",255,50,900)/1000;
        Transfer=Value("Motion","Transfer",640,180,1200)/1000;
        CloudDrift=Value("Orbit","CloudDrift",.33f,-4,4);
        InspectModifier=(int)Value("Orbit","InspectModifier",16,16,18);
    }
}

internal static class OrbitalArt
{
    internal static readonly Ink Black=(3,9,15), Cyan=(84,226,255), Aqua=(88,243,223), Pale=(189,218,232),
        Axis=(92,143,166), Slate=(10,25,37), Blue=(59,162,212);
    internal const float Rad=PI/180;
    internal static float Sat(float x)=>Math.Clamp(x,0,1);
    internal static float Smooth(float x){x=Sat(x);return x*x*(3-2*x);}
    internal static float Approach(float now,float end,float dt,float seconds) =>
        end+(now-end)*Exp(-4*dt/seconds);
    internal static Ink Mix(Ink a,Ink b,float p)=>((byte)(a.R+(b.R-a.R)*p),(byte)(a.G+(b.G-a.G)*p),(byte)(a.B+(b.B-a.B)*p));
    internal static void Tri(OpsCanvas g,float x,float y,float u,float v,float a,float b,Ink c,float alpha=1)=>
        g.R.FillTriangle(x*g.S,y*g.S,u*g.S,v*g.S,a*g.S,b*g.S,c.R/255f,c.G/255f,c.B/255f,alpha*g.Opacity);
    internal static void Flare(OpsCanvas g,float x,float y,float w,float h,Ink c,float a)=>
        g.R.FillGlow(x*g.S,y*g.S,w*g.S,h*g.S,c.R/255f,c.G/255f,c.B/255f,a*g.Opacity,40);
    internal static void Sweep(OpsCanvas g,float x,float y,float r,float angle,float length,Ink ink,float alpha,float thickness=1,float ratio=1)
    {
        int steps=Math.Max(2,(int)(length*r/6));
        float px=x+Cos(angle)*r,py=y+Sin(angle)*r*ratio;
        for(int i=1;i<=steps;i++)
        {
            float a=angle+i*length/steps,ux=x+Cos(a)*r,uy=y+Sin(a)*r*ratio;
            g.Line(px,py,ux,uy,ink,alpha,thickness);
            px=ux;py=uy;
        }
    }
    internal static void Scale(OpsCanvas g,float x,float y,float r,int count,Ink c,float alpha,float a=0,float ratio=1)
    {
        for(int i=0;i<count;i++)
        {
            float theta=i*Tau/count+a,dx=Cos(theta),dy=Sin(theta)*ratio;
            int len=i%10==0?9:i%5==0?5:2;
            g.Line(x+r*dx,y+r*dy,x+(r+len)*dx,y+(r+len)*dy,c,alpha*(i%5==0?1:.52f),i%10==0?1.5f:1);
        }
    }
    // For pages without a shared globe, dissolve the previous view and reveal the next.
    internal static void FadePage(OpsCanvas g,float progress,bool opening)
    {
        float shade=opening?1-Smooth(progress):Smooth(progress);
        if(shade>.001f)g.Box(0,0,g.W,g.H,Black,shade);
    }
}
#endif
