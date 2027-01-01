#if NEX_BETA
using System;
using System.Numerics;
using static Nex.App.OrbitalArt;
using static Nex.App.OpsCanvas;

namespace Nex.App;

// Camera values shared at the scene boundary. Logical screen positions are
// recalculated on each frame, so a resize mid-travel never leaves a stale endpoint.
internal readonly record struct OrbitPose(float Lon,float Lat,float Time,float Zoom=1);
internal readonly record struct OrbitFrame(Vector2 Earth,float Radius,Vector2 Moon,float LunarRadius,
    float Depth,Vector3 Pole)
{
    internal Quaternion Attitude=>OrbitMotion.Locked(Earth,Moon,Depth,Pole);
    internal OrbitFrame Travel(DeploymentLayout area,float progress,float destinationZoom=1)
    {
        float t=Smooth(progress);
        float target=Math.Min(area.MaxRadius,area.Radius*destinationZoom);
        var satellite=Vector2.Lerp(Moon,area.Moon,t);
        float moonSize=LunarRadius+(area.SatelliteRadius(target)-LunarRadius)*t;
        satellite.Y=Math.Max(moonSize+6,satellite.Y-Math.Min(Moon.Y,area.Moon.Y)*2.2f*t*(1-t));
        return new(Vector2.Lerp(Earth,area.Center,t),Radius+(target-Radius)*t,
            satellite,moonSize,Depth*(1-t),Vector3.Lerp(Pole,Vector3.UnitY,t));
    }
}

internal static class OrbitSky
{
    internal static void Draw(OpsCanvas g,Vector2 center,float phase,Vector2 shift=default)
    {
        if(g.Labels!=null)return;
        g.Box(0,0,g.W,g.H,Black);
        CelestialTextures.DrawSky(g,center,shift);
    }
}
#endif
