#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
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

    private void Track(int i,int j,Site a,Site b)
    {
        if(cached==(i,j))return;
        var start=CommandGlobe.Geo(a.Longitude,a.Latitude);
        var end=CommandGlobe.Geo(b.Longitude,b.Latitude);
        for(int k=0;k<=Samples;k++)nodes[k]=Arc(start,end,k/(float)Samples,profile.FlightHeight);
        cached=(i,j);
    }

    internal void Draw(OpsCanvas g,DeploymentLayout layout,float r,Matrix4x4 basis,
        Site?[] sites,IReadOnlyList<int> visible,Group group,int focus,Ink ink)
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
        DrawLeg(g,new GlobeWindow(layout.View),path,route.To==focus?19:9,ink);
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

    private void DrawLeg(OpsCanvas g,GlobeWindow window,ReadOnlySpan<Vector3> track,float margin,Ink ink)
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
            if(n==0)
            {
                if(k!=Samples-1||!window.Contains(y,8)||b.Z<.025f)margin=12;
                points[n++]=y;
            }
            points[n++]=x;
            distance+=length;
        }
        if(distance<=margin+8)return;
        var curve=points[..n];
        float size=Min(profile.ArrowHead,(distance-margin)*.42f);
        var tip=Along(curve,margin);
        var tail=Along(curve,margin+size);
        var v=tip-tail;
        if(v.LengthSquared()<.01f)return;
        var direction=Vector2.Normalize(v);
        var side=new Vector2(-direction.Y,direction.X);
        float start=margin+.83f*size;
        float width=Min(profile.ArrowWidth,size*.41f);
        // One tapered shaft with a dark keyline for both snow and night terrain.
        for(int pass=0;pass<2;pass++)
        {
            float travelled=0;
            for(int i=1;i<n;i++)
            {
                var a=curve[i-1];var b=curve[i];
                float length=Vector2.Distance(a,b);
                travelled+=length;
                if(travelled<=start)continue;
                if(travelled-length<start)a=Along(curve,start);
                var mid=(b-a);
                if(mid.LengthSquared()<.0001f)continue;
                var overlap=Vector2.Normalize(mid)*.37f;
                float thickness=width*(1-.42f*travelled/distance);
                g.Line(a.X-overlap.X,a.Y-overlap.Y,b.X+overlap.X,b.Y+overlap.Y,
                    pass==0?Night:ink,1,thickness+(pass==0?1.9f:0));
            }
        }
        Arrowhead(g,tip+direction*1.9f,tail-direction,side*(size*.42f+1.6f),Night);
        Arrowhead(g,tip,tail,side*(size*.42f),ink);
    }
}
#endif
