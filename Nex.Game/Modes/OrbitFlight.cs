#if NEX_BETA
using System;
using System.Numerics;
using static Nex.App.OrbitalArt;
using static Nex.App.OpsCanvas;

namespace Nex.App;

// Camera values shared at the scene boundary. Logical screen positions are
// recalculated on each frame, so a resize mid-travel never leaves a stale endpoint.
internal readonly record struct OrbitPose(float Lon,float Lat,float MoonLon,float MoonLat,float Time,float Zoom=1);
internal readonly record struct OrbitFrame(Vector2 Earth,float Radius,Vector2 Moon,float LunarRadius,float Depth=1)
{
    internal OrbitFrame Travel(DeploymentLayout area,float progress,float destinationZoom=1)
    {
        float t=Smooth(progress);
        float target=Math.Min(area.MaxRadius,area.Radius*destinationZoom);
        var satellite=Vector2.Lerp(Moon,area.Moon,t);
        float moonSize=LunarRadius+(area.SatelliteRadius(target)-LunarRadius)*t;
        satellite.Y=Math.Max(moonSize+6,satellite.Y-Math.Min(Moon.Y,area.Moon.Y)*2.2f*t*(1-t));
        return new(Vector2.Lerp(Earth,area.Center,t),Radius+(target-Radius)*t,
            satellite,moonSize,Depth);
    }
}

internal static class OrbitSky
{
    private static readonly (float X,float Y,float Phase)[] stars=MakeStars();
    private static (float,float,float)[] MakeStars()
    {
        var sky=new (float,float,float)[420];
        var random=new Random(1917);
        for(int i=0;i<sky.Length;i++)sky[i]=(random.NextSingle(),random.NextSingle(),random.NextSingle());
        return sky;
    }

    internal static void Draw(OpsCanvas g,Vector2 center,float phase)
    {
        if(g.Labels!=null)return;
        g.Box(0,0,g.W,g.H,Black);
        Flare(g,center.X,center.Y,g.W*.59f,g.H*.86f,(14,32,51),.34f);
        Flare(g,g.W*.79f,g.H*.04f,g.W*.7f,g.H*.57f,(17,54,70),.38f);
        foreach(var star in stars)
        {
            float s=star.Phase;
            float x=(star.X+phase*.00038f*(1+s))%1*g.W;
            float brightness=.35f+.2f*MathF.Sin(phase*.81f+s*29);
            float size=s>.955f?1.65f:.92f;
            g.Box(x,star.Y*g.H,size,size,Pale,brightness);
            if(s>.977f)g.Glow(x,star.Y*g.H,5,Ice,.28f);
        }
    }
}
#endif
