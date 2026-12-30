#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using static Nex.App.OrbitalArt;
using static System.MathF;

namespace Nex.App;

internal sealed class OrbitCamera(ConsoleProfile profile,float? initialLon=null,float? initialLat=null)
{
    private float aimLon=initialLon??profile.Longitude,aimLat=initialLat??profile.Latitude,targetZoom=1,prevX,prevY;
    private bool dragging;
    internal float Longitude{get;private set;}=initialLon??profile.Longitude;
    internal float Latitude{get;private set;}=initialLat??profile.Latitude;
    internal float Zoom{get;private set;}=1;
    internal void Orient(float lon,float lat)
    {
        Longitude=aimLon=lon;Latitude=aimLat=lat;
    }
    internal void Aim(float lon,float lat){aimLon=lon;aimLat=lat;}
    internal void Reframe(bool snap=false)
    {
        dragging=false;
        targetZoom=1;
        if(snap)Zoom=1;
    }
    internal void Update(OpsCanvas g,InputState input,float dt,bool motion,bool over,float maxZoom,bool auto)
    {
        bool turn=input.RightDown&&(over||dragging);
        if(turn&&dragging)
        {
            aimLon=Longitude-(g.X-prevX)*profile.Drag/Zoom;
            aimLat=Math.Clamp(Latitude+(g.Y-prevY)*profile.Drag/Zoom,-85,85);
        }
        else if(auto&&motion&&!turn)aimLon=Longitude+profile.Drift*dt;
        prevX=g.X;prevY=g.Y;dragging=turn;
        if(over&&input.WheelDelta!=0)
            targetZoom=Math.Clamp(targetZoom+profile.ZoomStep*input.WheelDelta/120f,.72f,maxZoom);
        Zoom=motion?Approach(Zoom,targetZoom,dt,.45f):targetZoom;
        float rate=motion&&!turn&&!auto?1-Exp(-5*dt/profile.Lock):1;
        Longitude=Wrap(Longitude+Wrap(aimLon-Longitude)*rate);
        Latitude+=(aimLat-Latitude)*rate;
    }
    internal static float Wrap(float angle)=>angle-360*Floor((angle+180)/360);
}

internal sealed class CampaignOrbit
{
    internal readonly record struct Site(string Region,float Longitude,float Latitude,bool Moon=false)
    {
        internal static Site? Read(string? row)
        {
            if(row==null)return null;
            var cols=row.Split(',',StringSplitOptions.TrimEntries);
            if(cols[0].Length==0)return null;
            if(cols.Length==2&&cols[1].Equals("Moon",StringComparison.OrdinalIgnoreCase))
                return new(cols[0],0,0,true);
            if(cols.Length!=3 || !float.TryParse(cols[1],NumberStyles.Float,CultureInfo.InvariantCulture,out float lon) ||
                !float.TryParse(cols[2],NumberStyles.Float,CultureInfo.InvariantCulture,out float lat) ||
                !(Abs(lon)<=180&&Abs(lat)<=90))return null;
            return new(cols[0],lon,lat);
        }
    }
    private readonly Site?[] sites;
    private readonly ConsoleProfile config;
    private readonly OrbitCamera view;
    private readonly (float X,float Y,float S)[] stars=new (float,float,float)[460];
    private float Radius(DeploymentLayout layout)=>Min(layout.Radius*view.Zoom,layout.MaxRadius);
    internal CampaignOrbit(IReadOnlyList<MapEntry> entries,ConsoleProfile config)
    {
        this.config=config;
        view=new(config);
        sites=new Site?[entries.Count];
        for(int i=0;i<entries.Count;i++)
        {
            var m=entries[i];
            sites[i]=m.Mission is {} mission ? Site.Read(mission.Site)
                : Site.Read(config.CampaignSites?.ReadString(m.Source+"."+m.Ordinal));
        }
        var random=new Random(9284);
        for(int i=0;i<stars.Length;i++)stars[i]=(random.NextSingle(),random.NextSingle(),random.NextSingle());
    }
    internal string Region(int i)=>sites[i]?.Region??"未标注区域";
    internal int Nearest(CommandGlobe.SurfacePick point,IReadOnlyList<int> visible)
    {
        // Dot product orders the geodesic distances, even across the date line.
        int nearest=-1;
        float best=float.NegativeInfinity;
        for(int i=0;i<visible.Count;i++)
        {
            if(sites[visible[i]] is not {Moon:false} s)continue;
            float score=Vector3.Dot(point.Position,CommandGlobe.Geo(s.Longitude,s.Latitude));
            if(score>best){best=score;nearest=i;}
        }
        if(nearest>=0)view.Orient(point.Longitude,point.Latitude);
        return nearest;
    }
    internal void Focus(int i)
    {
        if(sites[i] is {} site)
        {
            if(site.Moon)view.Aim(config.Longitude,config.Latitude);
            else view.Aim(site.Longitude,site.Latitude);
        }
    }
    internal static bool Over(OpsCanvas g)=>new DeploymentLayout(g).View.Hit(g);
    internal void Update(OpsCanvas g,InputState input,float dt,bool motion,bool editing)
    {
        view.Update(g,input,dt,motion,!editing&&Over(g),1.12f,false);
    }
    internal Vector2? Marker(OpsCanvas g,int id)
    {
        if(sites[id] is not {} s)return null;
        var area=new DeploymentLayout(g);
        if(s.Moon)return area.Moon;
        Vector3 p=Vector3.TransformNormal(CommandGlobe.Geo(s.Longitude,s.Latitude),
            CommandGlobe.Basis(view.Longitude,view.Latitude));
        if(p.Z<=.025f)return null;
        return area.Center+new Vector2(p.X,-p.Y)*Radius(area);
    }
    internal int Pick(OpsCanvas g,IReadOnlyList<int> visible)
    {
        if(!Over(g))return -1;
        int nearest=-1;
        float best=float.MaxValue;
        for(int i=0;i<visible.Count;i++)
        {
            int id=visible[i];
            if(Marker(g,id) is not {} p)continue;
            float d=Vector2.Distance(p,new(g.X,g.Y));
            if(d<best&&d<(sites[id]!.Value.Moon?DeploymentLayout.MoonRadius:23)){best=d;nearest=i;}
        }
        return nearest;
    }
    internal void Draw(OpsCanvas g,float time,IReadOnlyList<int> visible,int index,string[] codes)
    {
        var area=new DeploymentLayout(g);
        var center=area.Center;
        float x=center.X,y=center.Y,r=Radius(area);
        const float MoonRadius=DeploymentLayout.MoonRadius;
        g.Box(0,0,g.W,g.H,Black);
        foreach(var a in stars)g.Box(g.W*a.X,g.H*a.Y,1+a.S,1+a.S,Pale,.13f+.4f*a.S);
        var satellite=area.Moon;
        if(g.Labels==null)
        {
            CommandGlobe.Shared.Draw(g,x,y,r,view.Longitude,view.Latitude,time);
            CommandGlobe.Shared.Draw(g,satellite.X,satellite.Y,MoonRadius,0,2,time,true);
        }
        int hot=Pick(g,visible);
        int top=hot>=0?hot:index;
        for(int j=0;j<=visible.Count&&visible.Count>0;j++)
        {
            if(j==top)continue;
            int i=j==visible.Count?top:j,id=visible[i];
            if(Marker(g,id) is not {} p)continue;
            bool moon=sites[id]!.Value.Moon;
            bool current=i==index;
            var col=current?Amber:Snow;
            if(moon)
            {
                var ink=i==top?col:Pale;
                float baseline=p.Y+MoonRadius+8;
                g.Text(i==top?codes[id]+"  "+Region(id):"月球",p.X,baseline,14,ink,1,.5f,118);
                if(i==top)g.Line(p.X-42,baseline+23,p.X+42,baseline+23,ink,1,1.5f);
                continue;
            }
            float size=current?10:hot==i?9:5;
            g.Dot(p.X,p.Y,size+1,Night,.92f);
            g.Dot(p.X,p.Y,current?4:2.6f,col);
            g.Ring(p.X,p.Y,size,size,col,.95f,28);
            if(i!=top)continue;
            const float badge=173;
            bool toLeft=p.X+badge+36>area.Brief.X;
            float left=Math.Clamp(toLeft?p.X-30-badge:p.X+30,area.View.X+6,area.Brief.X-badge-6);
            float ty=p.Y<area.View.Y+76?p.Y+38:p.Y-62;
            g.Line(p.X+(toLeft?-size:size),p.Y,toLeft?left+badge:left,ty+15,col,.88f);
            g.Box(left,ty,badge,30,Night,.96f);
            g.Line(left,ty,left+badge,ty,col);
            g.Text(codes[id]+"  "+Region(id),left+6,ty+4,14,col,max:badge-12);
        }
    }
}
#endif
