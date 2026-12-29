#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

public sealed partial class GyreCycle
{
    // Separate streams make movement independent of the spawn timer and of combat.
    private Random? _driftRandom;
    private uint[] _safe=[];
    private Vector2 _from, _dir;
    private float _distance, _angle, _radius, _cos, _duration, _peak;
    private double _motionTime;
    private int _lastQuad, _buildings;
    private PolarSea? _ice;
    public bool Drifting=>_duration>0;
    public float Speed {get;private set;}
    public float DriftRemaining=>(float)System.Math.Max(0,_motionTime);
    public int Moves {get;private set;}

    private void ConfigureDrift(GameWorld world)
    {
        if(_rules.Drift is not {Enabled:true, Chance:>0, Range:>0})
        {
            _driftRandom=null;
            return;
        }
        _driftRandom??=new Random(Seed^0x5ea7261b);
        if(_safe.Length!=0 || _sites.Length==0)return;
        _safe=new uint[(world.Width*world.Height+31)>>5];
        foreach(int k in _sites)_safe[k>>5]|=1u<<(k&31);
    }

    internal void Rebind(GameWorld world,NavalRules naval,bool drift)
    {
        _rules=naval;
        if(!drift)return;
        ConfigureDrift(world);
        if(Phase is GyrePhase.Forming or GyrePhase.Active)Hold();
    }

    private float DriftRoll(float a,float b)=>a+(b-a)*_driftRandom!.NextSingle();
    private void StopDrift()
    {
        Speed=_duration=0;
        _motionTime=0;
    }
    private void Hold()
    {
        StopDrift();
        if(_driftRandom!=null)_motionTime=DriftRoll(_rules.Drift.HoldMin,_rules.Drift.HoldMax);
    }

    // Interpolate on a circular arc, including a stable straight-line limit.
    private Vector2 OnArc(float s)
    {
        if(s<=0)return _from;
        if(s>=1 || _radius==0)return _from+_dir*(_distance*s);
        var (sin,cos)=SinCos(_angle*(2*s-1));
        return _from+_dir*(_distance*.5f+_radius*sin)+new Vector2(-_dir.Y,_dir.X)*(_radius*(cos-_cos));
    }
    private bool Free(int i)=>(_safe[i>>5]&(1u<<(i&31)))!=0;

    // Each simulated point lies between four admissible centres. The same mask
    // protects the physical disk and the shifted water projection across a cell seam.
    private int Quad(GameWorld w,Vector2 origin,Vector2 point,float limit)
    {
        if(Vector2.DistanceSquared(point,origin)>limit*limit)return -1;
        int x=(int)Floor(point.X-.5f),y=(int)Floor(point.Y-.5f);
        if((uint)x>=w.Width-1 || (uint)y>=w.Height-1)return -1;
        int k=y*w.Width+x;
        return Free(k) && Free(k+1) && Free(k+w.Width) && Free(k+w.Width+1) ? k : -1;
    }
    private bool Chart(GameWorld w,SeaGyre site)
    {
        var r=_rules.Drift;
        float time=Remaining-_ramp;
        if(time<1.5f*r.DistanceMin/r.SpeedMax || DriftRoll(0,100)>=r.Chance)return false;
        _from=site.Center;
        for(int i=0;i<r.Attempts;i++)
        {
            _distance=DriftRoll(r.DistanceMin,r.DistanceMax);
            _peak=DriftRoll(r.SpeedMin,r.SpeedMax);
            if(1.5f*_distance/_peak>time)continue;
            float direction=DriftRoll(0,Tau);
            _dir=new(Cos(direction),Sin(direction));
            _angle=DriftRoll(-r.Bend,r.Bend)*(PI/180);
            _radius=Abs(_angle)<.001f ? 0 : _distance/(2*Sin(_angle));
            _cos=Cos(_angle);
            float length=_radius==0?_distance:2*_angle*_radius;
            float duration=1.5f*length/_peak;
            if(duration>time)continue;
            int samples=(int)Ceiling(length*4);
            bool valid=true;
            for(int j=samples;j>=1;j--)
                if(Quad(w,site.Origin,OnArc(j/(float)samples),r.Range)<0){valid=false;break;}
            if(!valid)continue;
            _lastQuad=-1;
            _motionTime=_duration=duration;
            return true;
        }
        return false;
    }

    private bool CheckQuad(GameWorld w,WaterDepthMap sea,int k)
    {
        if(k<0)return false;
        if(_lastQuad==k && _buildings==w.Structures.Count && _ice==sea.Ice)return true;
        var p=new Vector2(k%w.Width+.5f,k/w.Width+.5f);
        if(!ClearWater(w,sea,p) || !ClearWater(w,sea,p+Vector2.UnitX) ||
           !ClearWater(w,sea,p+Vector2.UnitY) || !ClearWater(w,sea,p+Vector2.One))return false;
        _lastQuad=k;
        _buildings=w.Structures.Count;
        _ice=sea.Ice;
        return true;
    }

    private void MoveEye(GameWorld w,WaterDepthMap sea,SeaGyre site,float dt)
    {
        _motionTime-=dt;
        if(!Drifting)
        {
            if(_motionTime<=0 && !Chart(w,site))Hold();
            return;
        }
        float t=Math.Clamp(1-(float)_motionTime/_duration,0,1);
        var p=OnArc(t*t*(3-2*t));
        if(!CheckQuad(w,sea,Quad(w,site.Origin,p,_rules.Drift.Range))){Hold();return;}
        site.Center=p;
        Speed=4*t*(1-t)*_peak;
        if(_motionTime<=0)
        {
            Moves++;
            Hold();
        }
    }
}
#endif
