#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private struct Pulse
    {
        public object? Owner;
        public float X,Y,Strength,Duration,Range,Age,Hz,Rise;
    }
    private readonly List<Pulse> _pulses=new();

    /// <summary>World tile coordinates, peak pixels at 1x, seconds, unzoomed pixel
    /// radius and frequency. Optional owner permits selective cancellation.</summary>
    public void ShakeScreen(float x,float y,float strength,float seconds,float range=1500,
        float hz=8,object? owner=null,float rise=0)
    {
        int capacity=_world.VolcanoRules.Shake.MaxPulses;
        if(capacity==0 || strength<=0 || seconds<=0 || range<=0)return;
        var p=new Pulse{X=x,Y=y,Strength=strength,Duration=seconds,Range=range,Hz=hz,
            Owner=owner,Rise=Math.Clamp(rise,0,seconds)};
        if(_pulses.Count<capacity){_pulses.Add(p);return;}
        int weakest=-1;float limit=strength;
        for(int i=0;i<_pulses.Count;i++)
        {
            var old=_pulses[i];float remaining=old.Strength*(1-old.Age/old.Duration);
            if(remaining<limit){weakest=i;limit=remaining;}
        }
        if(weakest>=0)_pulses[weakest]=p;
    }
    private void AdvanceShakes(float dt)
    {
        for(int i=_pulses.Count-1;i>=0;i--)
        {
            var p=_pulses[i];p.Age+=dt;
            if(p.Age>=p.Duration)_pulses.RemoveAt(i);
            else _pulses[i]=p;
        }
    }
    private Vector2 CameraShake()
    {
        // Nearby simultaneous impacts share a peak. A shower cannot add up to a quake.
        var offset=Vector2.Zero;float peak=0;
        foreach(var p in _pulses)
        {
            var (sx,sy)=TileToScreen(p.X,p.Y);
            float dx=(sx+TileWidth*Zoom/2-SidebarLeft*.5f)/Zoom;
            float dy=(sy+TileHeight*Zoom/2-Height*.5f)/Zoom;
            float d=Math.Clamp((Sqrt(dx*dx+dy*dy)/p.Range-.28f)/.72f,0,1);
            float env=p.Age<p.Rise ? .08f+.92f*Pow(p.Age/p.Rise,2) :
                Pow(1-(p.Age-p.Rise)/Max(.001f,p.Duration-p.Rise),3);
            float a=p.Strength*env*(1-d*d*(3-2*d))*Min(Zoom,1.25f);
            if(a<=peak)continue;
            peak=a;float t=p.Age*Tau*p.Hz;
            offset=new Vector2(.57f*Sin(.81f*t)+.29f*Sin(1.61f*t+.67f),.78f*Cos(t)+.21f*Sin(1.74f*t))*a;
        }
        return offset;
    }
}
#endif
