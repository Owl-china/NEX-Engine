#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
using static Nex.App.OrbitalArt;

namespace Nex.App;

// Visible fraction of a circular emitter in a plane normal to its ray.
// Shared by camera glare (screen coordinates) and a point in a cast shadow.
internal static class DiscCoverage
{
    internal static float Uncovered(double distance,double source,double blocker)
    {
        if(blocker<=0||distance>=source+blocker)return 1;
        if(distance<=Math.Abs(blocker-source))
            return blocker>=source?0:(float)(1-blocker*blocker/(source*source));
        // At contact the two sectors almost cancel the chord area.
        double x=(distance*distance+source*source-blocker*blocker)/(2*distance);
        double y=distance-x;
        double area=source*source*Math.Acos(Math.Clamp(x/source,-1,1))+
            blocker*blocker*Math.Acos(Math.Clamp(y/blocker,-1,1))-
            distance*Math.Sqrt(Math.Max(0,source*source-x*x));
        return Sat((float)(1-area/(Math.PI*source*source)));
    }
}

// Parallel axis to a distant sun with a finite angular size. The default
// value transmits all light. All lengths share the orbit's design units.
internal readonly record struct OrbitalShadow
{
    private readonly Vector3 center,axis;
    private readonly float radius,target,slope,weight;
    private readonly bool total;

    private OrbitalShadow(Vector3 offset,Vector3 away,float planet,float satellite,float spread,
        float strength,bool covered)
    {
        center=offset;axis=away;radius=planet;target=satellite;
        slope=spread;weight=strength;total=covered;
    }

    internal static OrbitalShadow Cast(Vector3 offset,Vector3 away,float planet,float satellite,
        float spread,float strength=1)
    {
        if(strength<=0||planet<=0||away.LengthSquared()<1e-8f)return default;
        away=Vector3.Normalize(away);
        float along=Vector3.Dot(offset,away);
        if(along+satellite<=0)return default;
        float distance=(offset-away*along).Length();
        spread=Max(0,spread);
        // Conservative bounds for the entire target avoid per-vertex overlap
        // work away from the shadow boundary, including a fully dark Moon.
        float margin=satellite+(along+satellite)*spread;
        if(distance>=planet+margin)return default;
        return new(offset,away,planet,satellite,spread,Sat(strength),
            along>satellite&&distance+margin<=planet);
    }

    internal float Transmission(Vector3 normal)
    {
        if(weight==0)return 1;
        if(total)return 1-weight;
        var p=center+normal*target;
        float along=Vector3.Dot(p,axis);
        if(along<=0)return 1;
        float distance=(p-axis*along).Length();
        float visible=DiscCoverage.Uncovered(distance,along*slope,radius);
        return 1-weight*(1-visible);
    }
}
#endif
