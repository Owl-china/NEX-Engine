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
    internal readonly int ReliefKey,InspectModifier;
    internal readonly float Lock,CloudOpacity;
    internal readonly IniSection? CampaignSites;
    internal readonly bool StartInRelief;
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
        ReliefKey=(int)Value("Motion","ReliefKey",84,8,254);
        StartInRelief=ini.GetSection("Motion")?.ReadBool("StartInRelief")??false;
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
        g.R.FillTriangle(x*g.S,y*g.S,u*g.S,v*g.S,a*g.S,b*g.S,c.R/255f,c.G/255f,c.B/255f,alpha);
    internal static void Flare(OpsCanvas g,float x,float y,float w,float h,Ink c,float a)=>
        g.R.FillGlow(x*g.S,y*g.S,w*g.S,h*g.S,c.R/255f,c.G/255f,c.B/255f,a,40);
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
    internal static void Hex(OpsCanvas g,float x,float y,float r,Ink c,float a,bool fill=false)
    {
        float px=x+r,py=y;
        for(int i=1;i<=6;i++)
        {
            float u=x+r*Cos(i*PI/3),v=y+r*Sin(i*PI/3);
            if(fill)Tri(g,x,y,px,py,u,v,c,a);
            else g.Line(px,py,u,v,c,a);
            px=u;py=v;
        }
    }

    // The same spatial field covers the source and uncovers the destination.
    internal static void Transfer(OpsCanvas g,float progress,bool opening)
    {
        // On the first frame of a new page, keep the cover closed until the reveal starts.
        if(progress<0||progress>=1||progress==0&&!opening)return;
        const float radius=37, step=radius*1.7320508f;
        float cx=g.W*.58f,cy=g.H*.5f,limit=Sqrt(cx*cx+cy*cy);
        for(int i=0;i<g.W/(1.5f*radius)+1;i++)
        for(int j=-1;j<g.H/step+1;j++)
        {
            float x=i*1.5f*radius,y=(j+(i%2)*.5f)*step;
            float dx=x-cx,dy=y-cy;
            float d=Sqrt(dx*dx+dy*dy)/limit;
            float s=Sat((progress*1.42f-d)*2.38f);
            float opacity=opening?1-s:s;
            if(opacity<.003f)continue;
            Hex(g,x,y,radius+1,Black,opacity,true);
            if(opacity<1)Hex(g,x,y,radius-.8f,Cyan,4*s*(1-s)*.8f);
        }
    }
}
#endif
