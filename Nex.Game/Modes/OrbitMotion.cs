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

    // Orbit positions use screen Y down, positive Z toward the viewer.
    // The equatorial meridian (body +Z) is the selenographic near side.
    internal static Quaternion Locked(Vector2 earth,Vector2 satellite,float depth,Vector3 pole)
    {
        Vector3 toward=new(earth.X-satellite.X,satellite.Y-earth.Y,-depth);
        if(toward.LengthSquared()<.000001f)return Quaternion.Identity;
        var z=Vector3.Normalize(toward);
        var x=Vector3.Cross(pole,z);
        if(x.LengthSquared()<.000001f)
            x=Vector3.Cross(Abs(z.Y)<.95f?Vector3.UnitY:Vector3.UnitX,z);
        x=Vector3.Normalize(x);
        var y=Vector3.Cross(z,x);
        var basis=new Matrix4x4(x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis));
    }

    internal static Quaternion MapFacing(DeploymentLayout area)=>
        Locked(area.Center,area.Moon,0,Vector3.UnitY);

    internal static OrbitFrame Satellite(Vector2 origin,float radius,float lunarRadius,float width,float height,
        float time,ConsoleProfile profile)
    {
        float tilt=profile.MoonTilt,minor=profile.MoonFlatten;
        var p=Position(profile.MoonPhase+Tau*(time/profile.MoonPeriod%1),minor,tilt);
        float horizontal=Sqrt(Cos(tilt)*Cos(tilt)+minor*minor*Sin(tilt)*Sin(tilt));
        float vertical=Sqrt(Sin(tilt)*Sin(tilt)+minor*minor*Cos(tilt)*Cos(tilt));
        float margin=lunarRadius*Max(1,profile.MoonScale);
        float reachX=Min(origin.X,width-origin.X)-margin*1.06f-4;
        float reachY=Min(origin.Y-99,height-origin.Y)-margin*1.08f-5;
        float a=Min(radius*profile.MoonOrbit,Min(reachX/horizontal,reachY/vertical));
        float inclination=Sqrt(Max(0,1-minor*minor));
        var north=new Vector3(-Sin(tilt)*inclination,Cos(tilt)*inclination,minor);
        return new(origin,radius,origin+new Vector2(p.X,p.Y)*a,lunarRadius*profile.MoonScale*(1+.145f*p.Z),p.Z*a,north);
    }

    // A camera that translates with the Earth. The direction to the Sun is
    // the negative heliocentric position of the Earth. When it is behind
    // the observer we retain its illumination but omit the visible disk.
    internal readonly record struct Solar(Vector3 EarthPosition,Vector3 Light,Vector2 Center,float Radius,bool Visible);
    private static float Focal(float width)=>width*.45f;

    // Evaluate sunlight in the orbit frame before any pan, zoom or scene transfer.
    // Negative camera depth only affects drawing order, not the eclipse test.
    internal static OrbitalShadow Eclipse(OrbitFrame frame,Solar star,float width,float weight=1,float distance=0)
    {
        var offset=new Vector3(frame.Moon.X-frame.Earth.X,frame.Earth.Y-frame.Moon.Y,frame.Depth);
        // The on-screen ellipse is squeezed to avoid the menu, and includes a
        // perspective size cue. A separate 3D orbital radius keeps the duration
        // of an eclipse independent of the space available beside the panels.
        if(distance>0&&offset.LengthSquared()>1e-6f)
            offset=Vector3.Normalize(offset)*(frame.Radius*distance);
        return OrbitalShadow.Cast(offset,star.EarthPosition,frame.Radius,frame.LunarRadius,
            star.Radius/Focal(width),weight);
    }

    internal static Solar Sun(float width,float height,Vector2 earth,float time,ConsoleProfile profile)
    {
        float focal=Focal(width);
        float phase=Tau*(time/profile.SunPeriod%1)-Atan((earth.X+profile.SunRadius+14)/focal);
        var (s,c)=SinCos(phase);
        float slope=(earth.Y-height*.178f)/focal;
        float x=earth.X+focal*s/Max(.002f,c);
        // Rise below the campaign title, pass close to the northern limb,
        // then continue behind the translucent command panels.
        float rise=Smooth((earth.X-x)/Max(285,earth.X*.77f));
        float y=earth.Y-focal*slope+height*(.075f*(1-c)+.115f*rise);
        // Use the actual projected disk direction for shadow geometry, even
        // while the disk is outside the screen. Keep a separate terrain fill.
        var toSun=Vector3.Normalize(new Vector3(s,(earth.Y-y)*c/focal,-c));
        var key=Vector3.Normalize(new Vector3(toSun.X,.4f+toSun.Y*.55f,.56f+.34f*toSun.Z));
        float r=profile.SunRadius*(1.04f-.04f*c);
        return new(-toSun,key,new(x,y),r,c>0&&x>-7*r&&x<width+7*r);
    }

    internal static void DrawSun(OpsCanvas g,Solar star,float opacity,float phase)
    {
        if(star.Visible&&opacity>.001f&&g.Labels==null)
            CelestialTextures.DrawSun(g,star,opacity,phase);
    }
}
#endif
