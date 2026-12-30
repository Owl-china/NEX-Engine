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
    internal readonly float FlightHeight,ArrowWidth,ArrowHead;
    internal readonly Ink AlliedArrow,SovietArrow;
    internal readonly float SkyExposure,SunGlow,SolarExposure,SunSaturation,MoonScale;
    internal readonly bool ShowFlights;
    internal readonly IniSection? CampaignSides;
    internal readonly float Lock,CloudOpacity;
    internal readonly IniSection? CampaignSites;
    private static ConsoleProfile Load()
    {
        try {return new(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","CommandInterface.ini")));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return new("");}
    }
    internal ConsoleProfile(string text)
    {
        var ini=IniFile.ParseText(text);
        float Value(string section,string key,float fallback,float min,float max)=>
            float.TryParse(ini.ReadString(section,key),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)
                && float.IsFinite(n) ? Math.Clamp(n,min,max) : fallback;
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
        ShowFlights=ini.GetSection("FlightRoutes")?.ReadBool("Enabled")??true;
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
        SkyExposure=Value("Orrery","SkyExposure",85,25,100)/100;
        SunGlow=Value("Orrery","SunGlow",40,0,100)/100;
        SolarExposure=Value("Orrery","SolarExposure",82,50,100)/100;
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
