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
    private Vector2 velocity;
    private float startLon,startLat,elapsed;
    private bool focusing;
    internal bool Moving=>focusing||dragging||velocity.LengthSquared()>.01f;
    internal float Longitude{get;private set;}=initialLon??profile.Longitude;
    internal float Latitude{get;private set;}=initialLat??profile.Latitude;
    internal float Zoom{get;private set;}=1;
    internal void Orient(float lon,float lat)
    {
        Longitude=aimLon=lon;Latitude=aimLat=lat;focusing=false;
    }
    internal void Aim(float lon,float lat)
    {
        velocity=default;
        startLon=Longitude;startLat=Latitude;
        aimLon=lon;aimLat=lat;elapsed=0;focusing=true;
    }
    internal static float Detail(float zoom,float limit)=>Smooth((zoom-1)/Max(.01f,limit-1));
    private void ChangeZoom(float steps,float limit)=>
        targetZoom=Math.Clamp(targetZoom*Pow(1+profile.ZoomStep,steps),.72f,limit);
    internal void NudgeZoom(int direction)=>ChangeZoom(direction,profile.MaxZoom);
    internal void Reframe(bool snap=false)
    {
        velocity=default;
        dragging=false;
        targetZoom=1;
        if(snap)Zoom=1;
    }
    internal void Update(OpsCanvas g,InputState input,float dt,bool motion,bool over,float maxZoom,bool auto,bool campaign=false,Vector2? grab=null)
    {
        if(campaign&&(input.LeftPressed||input.RightPressed))dragging=false;
        if(grab is {} anchor)
        {
            dragging=true;
            prevX=anchor.X;prevY=anchor.Y;
        }
        float x=g.X,y=g.Y;
        bool release=auto&&dragging&&input.RightReleased&&!input.RightDown;
        if(release&&input.PointerEdge(BattleButton.RightUp) is {} up)
        {
            x=up.X/g.S;y=up.Y/g.S;
        }
        bool turn=campaign
            ? dragging&&(input.RightDown||input.LeftDown)||over&&(input.RightPressed||input.LeftPressed)
            : release||input.RightDown&&(dragging||over);
        bool shifted=turn&&dragging&&(x!=prevX||y!=prevY);
        if((campaign?shifted:turn)||auto)Orient(Longitude,Latitude);
        if(turn&&!shifted)velocity=default;
        if(turn&&dragging&&(!campaign||shifted))
        {
            aimLon=Longitude-(x-prevX)*profile.Drag/Zoom;
            aimLat=Math.Clamp(Latitude+(y-prevY)*profile.Drag/Zoom,-90,90);
            if(campaign&&motion&&dt>0)
                velocity=Vector2.Clamp(new Vector2(aimLon-Longitude,aimLat-Latitude)/dt,new(-150),new(150));
        }
        else if(campaign&&!turn&&!focusing&&motion&&profile.Coast>0&&velocity.LengthSquared()>.01f)
        {
            float decay=Exp(-dt/profile.Coast);
            var drift=velocity*(profile.Coast*(1-decay));
            aimLon=Longitude+drift.X;
            aimLat=Math.Clamp(Latitude+drift.Y,-90,90);
            velocity*=decay;
        }
        // The camera looks west as the surface spins east.
        else if(auto&&motion&&!turn)aimLon=Longitude-profile.Drift*dt;
        if(!motion||profile.Coast<=0)velocity=default;
        prevX=x;prevY=y;dragging=turn&&!release;
        if(over&&input.WheelDelta!=0)
            ChangeZoom(input.WheelDelta/120f,maxZoom);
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

internal sealed partial class CampaignOrbit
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
    private readonly CampaignFlights flights;
    internal void Synchronize(OrbitPose pose)=>view.Orient(pose.Lon,pose.Lat);
    internal OrbitPose Pose(float time)=>new(view.Longitude,view.Latitude,time,view.Zoom);
    internal void Zoom(int sign)=>view.NudgeZoom(sign);
    internal void CenterOn(int id)
    {
        view.Reframe();
        if(id>=0&&sites[id]!=null)Focus(id);
        else view.Aim(config.Longitude,config.Latitude);
    }
    private float Radius(DeploymentLayout layout)=>layout.Radius*Min(view.Zoom,config.MaxZoom);
    internal CampaignOrbit(IReadOnlyList<MapEntry> entries,ConsoleProfile config)
    {
        this.config=config;
        view=new(config);
        flights=new(config);
        tiles=new int[entries.Count];
        sites=new Site?[entries.Count];
        for(int i=0;i<entries.Count;i++)
        {
            var m=entries[i];
            tiles[i]=CampaignPictures.Tile(config,m.Mission?.Code??"");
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
        trailClock=-1;
        if(selected!=i)
        {
            selected=i;
            cardVisible=true;
            enlarged=false;
            gallery.Reset();
            flights.Clear();
        }
        if(sites[i] is {} site)
        {
            if(site.Moon){view.Reframe();view.Aim(config.Longitude,config.Latitude);}
            else view.Aim(site.Longitude,site.Latitude);
        }
    }
    internal static bool Over(OpsCanvas g)=>new DeploymentLayout(g).View.Hit(g);
    internal void Update(OpsCanvas g,InputState input,float dt,bool motion,bool editing)
    {
        view.Update(g,input,dt,motion,!editing&&Over(g),config.MaxZoom,false,true);
        if(motion)
        {
            trailClock=view.Moving?-1:trailClock<0?0:trailClock+dt;
            scanClock=(scanClock+dt)%config.ScanPeriod;
            var shift=Vector2.Clamp(new(1-2*g.X/g.W,1-2*g.Y/g.H),new(-1),new(1))*config.Parallax;
            parallax=Vector2.Lerp(parallax,shift,1-Exp(-dt/config.Hover));
        }
        else {parallax=default;trailClock=-1;gallery.Finish();}
    }
    internal Vector2? Marker(OpsCanvas g,int id)
    {
        if(sites[id] is not {} s)return null;
        var area=new DeploymentLayout(g);
        if(s.Moon)return area.SatelliteRadius(Radius(area))>6?area.Moon:null;
        Vector3 p=Vector3.TransformNormal(CommandGlobe.Geo(s.Longitude,s.Latitude),
            CommandGlobe.Basis(view.Longitude,view.Latitude));
        if(p.Z<=.025f)return null;
        var position=area.Center+new Vector2(p.X,-p.Y)*Radius(area);
        return new GlobeWindow(area.View).Contains(position,13)?position:null;
    }
    internal int Pick(OpsCanvas g,IReadOnlyList<int> visible,CampaignRoutes.Group? group=null)
    {
        if(!Over(g))return -1;
        var area=new DeploymentLayout(g);
        int nearest=-1;
        float best=float.MaxValue;
        for(int i=0;i<visible.Count;i++)
        {
            if(group is {} chapter&&!chapter.Contains(i))continue;
            int id=visible[i];
            if(Marker(g,id) is not {} p)continue;
            float d=Vector2.Distance(p,new(g.X,g.Y));
            if(d<best&&d<(sites[id]!.Value.Moon?area.SatelliteRadius(Radius(area)):23)){best=d;nearest=i;}
        }
        return nearest;
    }
    // Several missions can share the very same city. Repeated clicks cycle the
    // collocated pins inside the active faction without changing the projection.
    internal int PickNext(OpsCanvas g,IReadOnlyList<int> visible,int selected,CampaignRoutes.Group? group=null)
    {
        int hit=Pick(g,visible,group);
        if(hit<0 || selected<0 || selected>=visible.Count)return hit;
        var a=sites[visible[hit]];
        bool Same(int i)=>sites[visible[i]] is {} b && a is {} s &&
            b.Moon==s.Moon && b.Longitude==s.Longitude && b.Latitude==s.Latitude;
        if(!Same(selected))return hit;
        for(int n=1;n<visible.Count;n++)
        {
            int next=(selected+n)%visible.Count;
            if((group==null||group.Value.Contains(next))&&Same(next))return next;
        }
        return hit;
    }
    private static void LensEdge(OpsCanvas g,DeploymentLayout area,float radius)
    {
        var b=area.View;
        float edge=Min(b.W*.5f,b.Y+b.H-area.Center.Y);
        float strength=Smooth((radius-edge+10)/55);
        if(strength<=0||g.Labels!=null)return;
        for(int i=0;i<16;i++)
        {
            float inset=2*i;
            float x=b.X+inset,y=b.Y+inset,w=b.W-inset*2,h=b.H-inset*2;
            float dim=strength*.92f*Smooth(1-i/16f);
            g.Box(x,y,w,2,Night,dim);
            g.Box(x,y+h-2,w,2,Night,dim);
            g.Box(x,y+2,2,h-4,Night,dim);
            g.Box(x+w-2,y+2,2,h-4,Night,dim);
        }
        g.Corners(b.X+5,b.Y+5,b.W-10,b.H-10,Pale,14,.67f*strength);
    }

    internal void Draw(OpsCanvas g,float time,IReadOnlyList<int> visible,int index,string[] titles,
        float opacity=1,int preview=-1,IReadOnlyList<CampaignRoutes.Group>? groups=null,
        (byte R,byte G,byte B)? routeInk=null,float approach=0)
    {
        var area=new DeploymentLayout(g);
        var center=area.Center;
        float x=center.X,y=center.Y,r=Radius(area);
        float moonRadius=area.SatelliteRadius(r);
        if(approach>0 && selected>=0)
        {
            float t=Smooth(approach);
            var target=new Vector2(g.W*.5f,g.H*.5f);
            if(sites[selected] is {Moon:true})
                moonRadius=Max(moonRadius,DeploymentLayout.MoonRadius)*(1+8*t);
            else
            {
                x+=(target.X-x)*t;
                r*=1+(config.MaxZoom-1)*t;
                moonRadius=Min(moonRadius*(1-t),area.SatelliteRadius(r));
            }
        }
        OrbitSky.Draw(g,center,time,parallax);
        var satellite=area.Moon;
        if(g.Labels==null)
        {
            var lens=area.View;
            float open=Smooth(approach*2);
            CommandGlobe.Shared.Draw(g,x,y,r,view.Longitude,view.Latitude,time,false,OrbitMotion.MapLight,
                new GlobeWindow(new(lens.X*(1-open),lens.Y*(1-open),lens.W+(g.W-lens.W)*open,lens.H+(g.H-lens.H)*open)),
                OrbitCamera.Detail(view.Zoom,config.MaxZoom));
            if(approach>0&&selected>=0&&sites[selected] is {Moon:true})
                satellite=Vector2.Lerp(satellite,new(g.W*.5f,g.H*.5f),Smooth(approach));
            if(moonRadius>1)CommandGlobe.Shared.Draw(g,satellite.X,satellite.Y,moonRadius,0,0,time,true,
                attitude:OrbitMotion.MapFacing(area));
        }
        if(opacity<=0)return;
        g=g with {Opacity=opacity};
        var chapter=CampaignFlights.Chapter(groups,index,visible.Count);
        var inkRoute=routeInk??config.AlliedArrow;
        int hot=preview>=0?preview:OverCard(g)?-1:Pick(g,visible,chapter);
        int top=hot>=0&&hot<visible.Count&&Marker(g,visible[hot])!=null?hot:index;
        if(top<0||top>=visible.Count){LensEdge(g,area,r);return;}
        // Hover previews a label. Only a committed selection changes the route.
        if(g.Labels==null&&config.ShowFlights)
            flights.Draw(g,area,r,CommandGlobe.Basis(view.Longitude,view.Latitude),sites,visible,chapter,index,inkRoute,trailClock);
        LensEdge(g,area,r);
        for(int j=0;j<=visible.Count;j++)
        {
            if(j==top)continue;
            int i=j==visible.Count?top:j,id=visible[i];
            if(!chapter.Contains(i)||Marker(g,id) is not {} p)continue;
            bool moon=sites[id]!.Value.Moon;
            bool current=i==index;
            var col=current?(routeInk??config.AlliedArrow):hot==i?Cyan:Snow;
            if(moon)
            {
                var ink=i==top?col:Pale;
                float baseline=p.Y+moonRadius+8;
                g.Text(i==top?titles[id]:"月球",p.X,baseline,14,ink,1,.5f,118);
                if(i==top)g.Line(p.X-42,baseline+23,p.X+42,baseline+23,ink,1,1.5f);
                continue;
            }
            float size=current?10:hot==i?9:5;
            if(!current&&hot!=i)col=inkRoute;
            if(current || hot==i)
            {
                float beat=CommandSettings.Motion?.5f+.5f*Sin(4*time):.5f;
                g.Glow(p.X,p.Y,23,col,.19f+.12f*beat);
                g.Ring(p.X,p.Y,14+3*beat,14+3*beat,col,.69f-.38f*beat,32);
            }
            g.Dot(p.X,p.Y,size+1,Night,.92f);
            if(current)
            {
                CampaignPictures.Diamond(g,p.X,p.Y,10,col,1,false);
                CampaignPictures.Diamond(g,p.X,p.Y,6,col,1,true);
            }
            else
            {
                g.Dot(p.X,p.Y,2.6f,col);
                g.Ring(p.X,p.Y,size,size,col,.94f,28);
            }
        }
        DrawGallery(g,area,visible,index,hot,titles,inkRoute);
    }
}
#endif
