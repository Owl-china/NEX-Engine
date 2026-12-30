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
    private float startLon,startLat,elapsed;
    private bool focusing;
    internal float Longitude{get;private set;}=initialLon??profile.Longitude;
    internal float Latitude{get;private set;}=initialLat??profile.Latitude;
    internal float Zoom{get;private set;}=1;
    internal void Orient(float lon,float lat)
    {
        Longitude=aimLon=lon;Latitude=aimLat=lat;focusing=false;
    }
    internal void Aim(float lon,float lat)
    {
        startLon=Longitude;startLat=Latitude;
        aimLon=lon;aimLat=lat;elapsed=0;focusing=true;
    }
    internal void NudgeZoom(int direction)=>targetZoom=Math.Clamp(targetZoom+direction*profile.ZoomStep,.72f,1.12f);
    internal void Reframe(bool snap=false)
    {
        dragging=false;
        targetZoom=1;
        if(snap)Zoom=1;
    }
    internal void Update(OpsCanvas g,InputState input,float dt,bool motion,bool over,float maxZoom,bool auto)
    {
        bool turn=input.RightDown&&(over||dragging);
        if(turn||auto)Orient(Longitude,Latitude);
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
        if(focusing&&motion)
        {
            // Ease along the short arc. A second selection starts at the actual
            // rendered orientation and a manual drag interrupts the motion.
            elapsed+=dt;
            float t=Smooth(elapsed/profile.Lock);
            Longitude=Wrap(startLon+Wrap(aimLon-startLon)*t);
            Latitude=startLat+(aimLat-startLat)*t;
            if(elapsed>=profile.Lock)focusing=false;
        }
        else Orient(Wrap(aimLon),aimLat);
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
    private float moonLon,moonLat=2;
    internal void Synchronize(OrbitPose pose)
    {
        view.Orient(pose.Lon,pose.Lat);
        moonLon=pose.MoonLon;moonLat=pose.MoonLat;
    }
    internal OrbitPose Pose(float time)=>new(view.Longitude,view.Latitude,moonLon,moonLat,time,view.Zoom);
    internal void Zoom(int sign)=>view.NudgeZoom(sign);
    internal void CenterOn(int id)
    {
        view.Reframe();
        if(id>=0&&sites[id]!=null)Focus(id);
        else view.Aim(config.Longitude,config.Latitude);
    }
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
    // Several missions can share the very same city. Repeated clicks cycle the
    // collocated pins inside the active faction without changing the projection.
    internal int PickNext(OpsCanvas g,IReadOnlyList<int> visible,int selected)
    {
        int hit=Pick(g,visible);
        if(hit<0 || selected<0 || selected>=visible.Count)return hit;
        var a=sites[visible[hit]];
        bool Same(int i)=>sites[visible[i]] is {} b && a is {} s &&
            b.Moon==s.Moon && b.Longitude==s.Longitude && b.Latitude==s.Latitude;
        if(!Same(selected))return hit;
        for(int n=1;n<visible.Count;n++)
        {
            int next=(selected+n)%visible.Count;
            if(Same(next))return next;
        }
        return hit;
    }
    internal void Draw(OpsCanvas g,float time,IReadOnlyList<int> visible,int index,string[] codes,
        float opacity=1,int preview=-1)
    {
        var area=new DeploymentLayout(g);
        var center=area.Center;
        float x=center.X,y=center.Y,r=Radius(area);
        const float MoonRadius=DeploymentLayout.MoonRadius;
        OrbitSky.Draw(g,center,time);
        var satellite=area.Moon;
        if(g.Labels==null)
        {
            CommandGlobe.Shared.Draw(g,x,y,r,view.Longitude,view.Latitude,time);
            CommandGlobe.Shared.Draw(g,satellite.X,satellite.Y,MoonRadius,moonLon,moonLat,time,true);
        }
        g=g with {Opacity=opacity};
        int hot=preview>=0?preview:Pick(g,visible);
        int top=hot>=0?hot:index;
        for(int j=0;j<=visible.Count&&visible.Count>0;j++)
        {
            if(j==top)continue;
            int i=j==visible.Count?top:j,id=visible[i];
            if(Marker(g,id) is not {} p)continue;
            bool moon=sites[id]!.Value.Moon;
            bool current=i==index;
            var col=current?Amber:hot==i?Cyan:Snow;
            if(moon)
            {
                var ink=i==top?col:Pale;
                float baseline=p.Y+MoonRadius+8;
                g.Text(i==top?codes[id]+"  "+Region(id):"月球",p.X,baseline,14,ink,1,.5f,118);
                if(i==top)g.Line(p.X-42,baseline+23,p.X+42,baseline+23,ink,1,1.5f);
                continue;
            }
            float size=current?10:hot==i?9:5;
            if(current || hot==i)
            {
                float beat=CommandSettings.Motion?.5f+.5f*Sin(4*time):.5f;
                g.Glow(p.X,p.Y,23,col,.19f+.12f*beat);
                g.Ring(p.X,p.Y,14+3*beat,14+3*beat,col,.69f-.38f*beat,32);
            }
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
