#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
using static Nex.App.OrbitalArt;
using static Nex.App.OpsCanvas;

namespace Nex.App;

// Incline a circular orbit in 3D, then rotate its projected axes in the sky.
// Positive Z is toward the observer, as in CommandGlobe.
internal static class OrbitMotion
{
    internal static readonly Vector3 MapLight=Vector3.Normalize(new(-.55f,.44f,.79f));

    internal static Vector3 Position(float angle,float minor,float tilt)
    {
        var (s,c)=SinCos(angle);
        var (sin,cos)=SinCos(tilt);
        return new(c*cos+s*minor*sin,-c*sin+s*minor*cos,s*Sqrt(Max(0,1-minor*minor)));
    }

    internal static OrbitFrame Satellite(Vector2 origin,float radius,float lunarRadius,float width,float height,
        float time,ConsoleProfile profile)
    {
        float tilt=profile.MoonTilt,minor=profile.MoonFlatten;
        var p=Position(profile.MoonPhase+Tau*(time/profile.MoonPeriod%1),minor,tilt);
        float horizontal=Sqrt(Cos(tilt)*Cos(tilt)+minor*minor*Sin(tilt)*Sin(tilt));
        float vertical=Sqrt(Sin(tilt)*Sin(tilt)+minor*minor*Cos(tilt)*Cos(tilt));
        float reachX=Min(origin.X,width-origin.X)-lunarRadius*1.06f-4;
        float reachY=Min(origin.Y-99,height-origin.Y)-lunarRadius*1.08f-5;
        float a=Min(radius*profile.MoonOrbit,Min(reachX/horizontal,reachY/vertical));
        return new(origin,radius,origin+new Vector2(p.X,p.Y)*a,lunarRadius*(1+.145f*p.Z),p.Z);
    }

    // A camera that translates with the Earth. The direction to the Sun is
    // the negative heliocentric position of the Earth. When it is behind
    // the observer we retain its illumination but omit the visible disk.
    internal readonly record struct Solar(Vector3 EarthPosition,Vector3 Light,Vector2 Center,float Radius,bool Visible);
    internal static Solar Sun(float width,float height,Vector2 earth,float time,ConsoleProfile profile)
    {
        float focal=width*.45f;
        float phase=Tau*(time/profile.SunPeriod%1)-Atan((earth.X+profile.SunRadius+14)/focal);
        var (s,c)=SinCos(phase);
        float slope=(earth.Y-height*.178f)/focal;
        var toSun=Vector3.Normalize(new Vector3(s,slope*c,-c));
        // Keep shaded terrain legible while the disk crosses the far side of the sky.
        var key=Vector3.Normalize(new Vector3(toSun.X,.4f+toSun.Y*.55f,.56f+.34f*toSun.Z));
        float x=earth.X+focal*s/Max(.002f,c);
        // Rise below the campaign title, pass close to the northern limb,
        // then continue behind the translucent command panels.
        float rise=Smooth((earth.X-x)/Max(285,earth.X*.77f));
        float y=earth.Y-focal*slope+height*(.075f*(1-c)+.115f*rise);
        float r=profile.SunRadius*(1.04f-.04f*c);
        return new(-toSun,key,new(x,y),r,c>0&&x>-7*r&&x<width+7*r);
    }

    internal static void DrawSun(OpsCanvas g,Solar star,float opacity)
    {
        if(!star.Visible||opacity<.001f||g.Labels!=null)return;
        float x=star.Center.X,y=star.Center.Y,r=star.Radius;
        g=g with {Opacity=opacity};
        g.R.BeginAdditive();
        Flare(g,x,y,8.2f*r,7.8f*r,(255,137,50),.14f);
        Flare(g,x,y,4.3f*r,4.3f*r,(255,165,72),.41f);
        Flare(g,x,y,2.33f*r,2.33f*r,(255,196,105),.86f);
        Flare(g,x,y,8.5f*r,.12f*r,(255,226,157),.25f);
        g.R.EndAdditive();
        // Limb darkening across a photosphere. The disc lies behind both bodies.
        for(int i=0;i<11;i++)
        {
            float f=i/11f;
            var ink=Mix((255,182,65),(255,255,239),Sqrt(f));
            g.R.AddCircle(x*g.S,y*g.S,r*(1-f)*g.S,r*(1-f)*g.S,ink.R/255f,ink.G/255f,ink.B/255f,opacity,80);
        }
        g.Glow(x,y,r*1.18f,(255,248,216),.7f);
    }
}
#endif
