#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Globalization;
using static System.MathF;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);
using Site=Nex.App.CampaignOrbit.Site;
using Group=Nex.App.CampaignRoutes.Group;

namespace Nex.App;

// The chapter is already ordered by CampaignRoutes. Only its immediate neighbours
// can form a leg. Never infer a coordinate or connect across an edition boundary.
internal sealed class CampaignFlights(ConsoleProfile profile)
{
    private const int Samples=72;
    private readonly Vector2[][] hitPaths=[new Vector2[Samples+1],new Vector2[Samples+1]];
    private readonly int[] lengths=new int[2];
    private float pulse;
    internal void Clear()=>lengths[0]=lengths[1]=0;

    internal int? Hit(OpsCanvas g,int selected)
    {
        var cursor=new Vector2(g.X,g.Y);
        float best=10*10;
        int? result=null;
        for(int n=0;n<2;n++)
        {
            var path=hitPaths[n];
            for(int j=1;j<lengths[n];j++)
            {
                var a=path[j-1];var d=path[j]-a;
                float t=Math.Clamp(Vector2.Dot(cursor-a,d)/Max(.00001f,d.LengthSquared()),0,1);
                float delta=Vector2.DistanceSquared(cursor,a+d*t);
                if(delta<best){best=delta;result=selected+(n==0?-1:1);}
            }
        }
        return result;
    }
    internal static int Distance(Site a,Site b)
    {
        float dot=Vector3.Dot(CommandGlobe.Geo(a.Longitude,a.Latitude),CommandGlobe.Geo(b.Longitude,b.Latitude));
        return (int)Round(6371*Acos(Math.Clamp(dot,-1,1)));
    }
    private readonly Track incoming=new(),outgoing=new();

    internal readonly record struct Leg(int From,int To,bool Dashed);
    internal static (Leg? Arrival,Leg? Departure) Neighbours(Group chapter,int selected)
    {
        if(!chapter.Contains(selected))return default;
        Leg? arrival=chapter.Contains(selected-1)?new(selected-1,selected,false):null;
        Leg? departure=chapter.Contains(selected+1)?new(selected,selected+1,true):null;
        return (arrival,departure);
    }

    internal static Group Chapter(IReadOnlyList<Group>? groups,int active,int count)
    {
        if(groups==null)return new(default,0,count);
        for(int i=0;i<groups.Count;i++)if(groups[i].Contains(active))return groups[i];
        return default;
    }

    // The arc rises above the ground along the short great circle.
    // A small lateral offset keeps the shaft legible when viewed head-on.
    internal static Vector3 Arc(Vector3 from,Vector3 to,float t,float height)
    {
        if(t<=0)return from;
        if(t>=1)return to;
        float dot=Math.Clamp(Vector3.Dot(from,to),-1,1);
        var axis=Vector3.Cross(from,to);
        float length=axis.Length();
        if(length<.00001f)
        {
            if(dot>=0)return from;
            axis=Vector3.Normalize(Vector3.Cross(from,Abs(from.Y)<.95f?Vector3.UnitY:Vector3.UnitX));
        }
        else axis/=length;
        float angle=Atan2(length,dot);
        var (s,c)=SinCos(t*angle);
        float envelope=Sin(PI*t);
        var bank=axis*(.115f*Min(1,angle)*envelope);
        var radial=Vector3.Normalize(from*c+Vector3.Cross(axis,from)*s+bank);
        return radial*(1+Min(height,angle*.16f)*envelope);
    }

    // Cache each side of the current stop independently. Moving the camera
    // reprojects the two tracks without rebuilding either great circle.
    private sealed class Track
    {
        private readonly Vector3[] nodes=new Vector3[Samples+1];
        private (int,int) cached=(-1,-1);
        internal ReadOnlySpan<Vector3> Points(int i,int j,Site a,Site b,float height)
        {
            if(cached!=(i,j))
            {
                var start=CommandGlobe.Geo(a.Longitude,a.Latitude);
                var end=CommandGlobe.Geo(b.Longitude,b.Latitude);
                for(int k=0;k<=Samples;k++)nodes[k]=Arc(start,end,k/(float)Samples,height);
                cached=(i,j);
            }
            return nodes;
        }
    }

    // A number at the rim is a continuation of the route, never a geographic
    // pin. Secret locations stay out of the pickable site table.
    private static readonly string[] numbers=CreateNumbers();
    private static string[] CreateNumbers()
    {
        var result=new string[100];
        for(int i=0;i<result.Length;i++)result[i]=i.ToString("D2",CultureInfo.InvariantCulture);
        return result;
    }

    private static void Number(OpsCanvas g,Vector2 point,int ordinal,Ink ink)
    {
        string text=ordinal<numbers.Length?numbers[ordinal]:ordinal.ToString(CultureInfo.InvariantCulture);
        float x=point.X,y=point.Y;
        g.Box(x-16,y-12,32,24,Night,.97f);
        g.Line(x-15,y+11,x+15,y+11,ink,.95f,1.5f);
        g.Text(text,x,y-9,14,ink,1,.5f);
    }

    // Exactly one travelling light. Traverse the inbound leg first, then the
    // outbound leg, and leave the entire route still during the pause.
    internal static float Phase(ConsoleProfile config,float elapsed,bool hasArrival,bool hasDeparture,bool dashed)
    {
        if(elapsed<0||!(dashed?hasDeparture:hasArrival))return -1;
        float period=config.TrailTime*(hasArrival&&hasDeparture?2:1)+config.TrailPause;
        float t=(elapsed%period)/config.TrailTime-(dashed&&hasArrival?1:0);
        return t is >=0 and <1?t:-1;
    }

    internal void Draw(OpsCanvas g,DeploymentLayout layout,float r,Matrix4x4 basis,
        Site?[] sites,IReadOnlyList<int> visible,Group group,int focus,Ink ink,float elapsed=0)
    {
        Clear();
        var (arrival,departure)=Neighbours(group,focus);
        pulse=Phase(profile,elapsed,arrival.HasValue,departure.HasValue,false);
        if(arrival is {} a)ProjectLeg(g,layout,r,basis,sites,visible,group,a,incoming,ink);
        pulse=Phase(profile,elapsed,arrival.HasValue,departure.HasValue,true);
        if(departure is {} b)ProjectLeg(g,layout,r,basis,sites,visible,group,b,outgoing,ink);
    }

    private void ProjectLeg(OpsCanvas g,DeploymentLayout layout,float r,Matrix4x4 basis,
        Site?[] sites,IReadOnlyList<int> visible,Group group,Leg route,Track track,Ink ink)
    {
        int i=visible[route.From],j=visible[route.To];
        int from=route.From-group.Start+1,to=route.To-group.Start+1;
        if(sites[i] is not {} a||sites[j] is not {} b)
        {
            DrawUnplaced(g,layout,r,sites[i],sites[j],from,to,route.Dashed,ink);
            return;
        }
        Span<Vector3> path=stackalloc Vector3[Samples+1];
        if(a.Moon||b.Moon)
        {
            float mr=layout.SatelliteRadius(r);
            if(a.Moon&&b.Moon||mr<6)return;
            var site=a.Moon?b:a;
            var dir=Vector3.TransformNormal(CommandGlobe.Geo(site.Longitude,site.Latitude),basis);
            if(dir.Z<=0)return;
            Vector2 point=layout.Center+new Vector2(dir.X,-dir.Y)*r;
            var origin=layout.Moon+Vector2.Normalize(point-layout.Moon)*mr;
            for(int k=0;k<=Samples;k++)
            {
                float t=(a.Moon?k:Samples-k)/(float)Samples;
                path[k]=new(Vector2.Lerp(origin,point,t)+new Vector2(48,-59)*Sin(t*PI),1);
            }
        }
        else
        {
            if(a.Longitude==b.Longitude&&a.Latitude==b.Latitude)return;
            var nodes=track.Points(i,j,a,b,profile.FlightHeight);
            for(int k=0;k<=Samples;k++)
            {
                var n=Vector3.TransformNormal(nodes[k],basis);
                path[k]=new(layout.Center.X+n.X*r,layout.Center.Y-n.Y*r,n.Z);
            }
        }
        float stop=b.Moon?5:route.Dashed?9:19;
        float start=a.Moon?4:route.Dashed?17:7;
        DrawLeg(g,new GlobeWindow(layout.View),path,stop,start,route.Dashed,ink,from,to);
    }

    private void DrawUnplaced(OpsCanvas g,DeploymentLayout area,float radius,Site? a,Site? b,
        int from,int to,bool dashed,Ink ink)
    {
        // With no coordinates use only the space above the globe. A known
        // lunar stop still has a real, visible silhouette to connect to.
        float y=area.View.Y+23;
        var center=new Vector2(area.Center.X,y);
        var step=new Vector2(122,0);
        var start=dashed?center:center-step;
        var end=dashed?center+step:center;
        float moonSize=area.SatelliteRadius(radius);
        bool fromMoon=dashed&&a is {Moon:true}&&moonSize>=6;
        bool toMoon=!dashed&&b is {Moon:true}&&moonSize>=6;
        if(fromMoon||toMoon)
        {
            var tag=new Vector2(area.Moon.X+126,y);
            var rim=area.Moon+Vector2.Normalize(tag-area.Moon)*moonSize;
            start=fromMoon?rim:tag;
            end=fromMoon?tag:rim;
        }
        Span<Vector3> link=stackalloc Vector3[Samples+1];
        for(int k=0;k<=Samples;k++)link[k]=new(Vector2.Lerp(start,end,k/(float)Samples),1);
        DrawLeg(g,new GlobeWindow(area.View),link,toMoon?5:21,fromMoon?5:18,dashed,ink,from,to);
        if(!fromMoon)Number(g,start,from,ink);
        if(!toMoon)Number(g,end,to,ink);
    }

    private static Vector2 Along(ReadOnlySpan<Vector2> points,float distance)
    {
        for(int i=1;i<points.Length;i++)
        {
            float length=Vector2.Distance(points[i-1],points[i]);
            if(distance<=length&&length>.0001f)return Vector2.Lerp(points[i-1],points[i],distance/length);
            distance-=length;
        }
        return points[^1];
    }

    private static void Arrowhead(OpsCanvas g,Vector2 tip,Vector2 basePoint,Vector2 offset,Ink color)
    {
        var left=basePoint+offset;var right=basePoint-offset;
        OrbitalArt.Tri(g,tip.X,tip.Y,left.X,left.Y,right.X,right.Y,color,1);
    }

    // Measure in projected design pixels, not in longitude or sample count.
    // Short legs still fit two dashes separated by a gap. Long legs have a
    // fixed pitch and stay anchored to the tip as the camera turns.
    internal static (float Dash,float Gap) Pattern(float length,float dash,float gap)
    {
        if(gap<=0||dash<=0)return (length,0);
        float scale=Min(1,length/(2*dash+gap));
        return (dash*scale,gap*scale);
    }

    private static void Shaft(OpsCanvas g,ReadOnlySpan<Vector2> curve,float start,float end,
        float width,(float Dash,float Gap) pattern,Ink ink)
    {
        if(end<=start)return;
        float pitch=pattern.Dash+pattern.Gap;
        for(int pass=0;pass<2;pass++)
        {
            float station=0;
            for(int i=1;i<curve.Length&&station<end;i++)
            {
                var a=curve[i-1];var vector=curve[i]-a;
                float length=vector.Length();
                if(length<.001f)continue;
                float previous=station;
                station+=length;
                if(station<=start)continue;
                var dir=vector/length;
                float stop=Min(end,station);
                float first=Max(start,previous);
                int slot=(int)Floor((first-start)/pitch);
                for(float row=start+slot*pitch;row<stop;row+=pitch)
                {
                    float lo=Max(first,row),hi=Min(stop,row+pattern.Dash);
                    if(hi-lo<.001f)continue;
                    var p=a+dir*(lo-previous-.32f);
                    var q=a+dir*(hi-previous+.32f);
                    float thickness=width*(1-.32f*(lo-start)/(end-start));
                    g.Line(p.X,p.Y,q.X,q.Y,pass==0?Night:ink,1,thickness+(pass==0?1.9f:0));
                }
            }
        }
    }

    private void DrawLeg(OpsCanvas g,GlobeWindow window,ReadOnlySpan<Vector3> track,
        float margin,float originGap,bool dashed,Ink ink,int from,int to)
    {
        // Start at the destination. Clip in 3D first, then in screen space.
        // Keep the point of the arrow on screen even when the next stop is beyond the limb.
        Span<Vector2> points=stackalloc Vector2[Samples+1];
        int n=0;
        float distance=0;
        for(int k=Samples-1;k>=0;k--)
        {
            var a=track[k];var b=track[k+1];
            if(a.Z<=0&&b.Z<=0){if(n>0)break;continue;}
            if(a.Z<0)a=Vector3.Lerp(a,b,a.Z/(a.Z-b.Z));
            else if(b.Z<0)b=Vector3.Lerp(a,b,a.Z/(a.Z-b.Z));
            var x=new Vector2(a.X,a.Y);var y=new Vector2(b.X,b.Y);
            if(!window.Clip(ref x,ref y)){if(n>0)break;continue;}
            float length=Vector2.Distance(x,y);
            if(length<.001f)continue;
            if(n==0)points[n++]=y;
            points[n++]=x;
            distance+=length;
        }
        if(n<2||distance<10)return;
        bool showFrom=track[0].Z<.025f||!window.Contains(new(track[0].X,track[0].Y),14);
        bool showTo=track[^1].Z<.025f||!window.Contains(new(track[^1].X,track[^1].Y),14);
        bool tag=profile.RouteNumbers&&distance>72;
        float insetFrom=window.Contains(points[n-1],19)?0:19;
        float insetTo=window.Contains(points[0],19)?0:19;
        if(showFrom)originGap=tag?insetFrom+19:0;
        if(showTo)margin=tag?insetTo+23:12;
        float fit=Min(1,distance*.48f/Max(1,margin+originGap));
        margin*=fit;
        float end=distance-originGap*fit;
        var curve=points[..n];
        float size=Min(profile.ArrowHead,(end-margin)*(dashed?.32f:.42f));
        var tip=Along(curve,margin);
        var tail=Along(curve,margin+size);
        var v=tip-tail;
        if(v.LengthSquared()<.01f)return;
        var direction=Vector2.Normalize(v);
        var side=new Vector2(-direction.Y,direction.X);
        float start=margin+.83f*size;
        float width=Min(profile.ArrowWidth,size*.41f);
        var pattern=Pattern(end-start,profile.FlightDash,dashed?profile.FlightGap:0);
        Shaft(g,curve,start,end,width,pattern,ink);
        int slot=dashed?1:0;
        curve.CopyTo(hitPaths[slot]);
        lengths[slot]=curve.Length;
        if(CommandSettings.Motion&&pulse is >=0 and <1)
        {
            var dot=Along(curve,end+(start-end)*pulse);
            g.Glow(dot.X,dot.Y,10,ink,.67f);
            g.Dot(dot.X,dot.Y,2.4f,Snow);
        }
        Arrowhead(g,tip+direction*1.9f,tail-direction,side*(size*.42f+1.6f),Night);
        Arrowhead(g,tip,tail,side*(size*.42f),ink);
        if(tag&&showFrom)Number(g,Along(curve,distance-insetFrom),from,ink);
        if(tag&&showTo)Number(g,Along(curve,insetTo),to,ink);
    }
}
#endif
