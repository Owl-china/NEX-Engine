#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using static Nex.App.OpsCanvas;
using Site=Nex.App.CampaignOrbit.Site;
using Group=Nex.App.CampaignRoutes.Group;

namespace Nex.App;

// The chapter is already ordered by CampaignRoutes. Only its immediate neighbours
// can form a leg. Never infer a coordinate or connect across an edition boundary.
internal sealed class CampaignFlights(ConsoleProfile profile)
{
    private const int Samples=72;
    private readonly Vector3[] nodes=new Vector3[Samples+1];
    private (int,int) cached=(-1,-1);

    internal static Group Chapter(IReadOnlyList<Group>? groups,int active,int count)
    {
        if(groups==null)return new(default,0,count);
        for(int i=0;i<groups.Count;i++)if(groups[i].Contains(active))return groups[i];
        return default;
    }

    internal static (int From,int To)? Leg(Group chapter,int selected)
    {
        if(chapter.Count<2||!chapter.Contains(selected))return null;
        int to=Math.Min(selected+1,chapter.Start+chapter.Count-1);
        return (to-1,to);
    }

    // Follow the short great circle. A slight bank to the right separates
    // reversed tracks. The sine envelope returns both ends to the ground.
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

    private void Track(int i,int j,Site a,Site b)
    {
        if(cached==(i,j))return;
        var start=CommandGlobe.Geo(a.Longitude,a.Latitude);
        var end=CommandGlobe.Geo(b.Longitude,b.Latitude);
        for(int k=0;k<=Samples;k++)nodes[k]=Arc(start,end,k/(float)Samples,profile.FlightHeight);
        cached=(i,j);
    }

    internal void Draw(OpsCanvas g,DeploymentLayout layout,float r,Matrix4x4 basis,
        Site?[] sites,IReadOnlyList<int> visible,Group group,int focus)
    {
        if(Leg(group,focus) is not {} route)return;
        int i=visible[route.From],j=visible[route.To];
        if(sites[i] is not {} a||sites[j] is not {} b)return;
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
            Track(i,j,a,b);
            for(int k=0;k<=Samples;k++)
            {
                var n=Vector3.TransformNormal(nodes[k],basis);
                path[k]=new(layout.Center.X+n.X*r,layout.Center.Y-n.Y*r,n.Z);
            }
        }
        DrawLeg(g,new GlobeWindow(layout.View),path,route.To==focus?21:12);
    }

    private static void Stroke(OpsCanvas g,Vector2 x,Vector2 y,float fade)
    {
        g.Line(x.X,x.Y,y.X,y.Y,Night,fade*.72f,3.3f);
        g.Line(x.X,x.Y,y.X,y.Y,Amber,fade,1.75f);
    }

    private static void DrawLeg(OpsCanvas g,GlobeWindow window,ReadOnlySpan<Vector3> track,float margin)
    {
        // Walk backwards to put a single open arrow on the line just before the
        // destination. No moving symbols and no repeated arrows along a leg.
        float distance=0;
        Vector2 tip=default,direction=default;
        for(int k=Samples-1;k>=0;k--)
        {
            var p=track[k];var q=track[k+1];
            if(p.Z<=0&&q.Z<=0)continue;
            if(p.Z<0)p=Vector3.Lerp(p,q,p.Z/(p.Z-q.Z));
            else if(q.Z<0)q=Vector3.Lerp(p,q,p.Z/(p.Z-q.Z));
            var x=new Vector2(p.X,p.Y);var y=new Vector2(q.X,q.Y);
            if(!window.Clip(ref x,ref y))continue;
            float length=Vector2.Distance(x,y);
            if(length<.001f)continue;
            Stroke(g,x,y,Math.Clamp((p.Z+q.Z)*5,.12f,1));
            if(distance<=margin&&distance+length>margin)
            {
                direction=(y-x)/length;
                tip=y-direction*(margin-distance);
            }
            distance+=length;
        }
        if(distance<margin+16||!window.Contains(tip,8))return;
        var tail=tip-6*direction;
        var side=new Vector2(-direction.Y,direction.X)*3.7f;
        Stroke(g,tail+side,tip,1);
        Stroke(g,tail-side,tip,1);
    }
}
#endif
