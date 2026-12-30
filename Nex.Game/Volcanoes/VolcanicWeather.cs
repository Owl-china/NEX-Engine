#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private VentWeather _airState=VentWeather.Clear;
    private readonly ThawField?[] _exposedRock=new ThawField?[LabRanges.Count];
    private ThawField.Batch? _thawBatch;
    private float _snowfall;
    private readonly record struct SteamContact(float X,float Y,float Start,float Until,float Radius,int Seed);
    private readonly SteamContact[] _contacts=new SteamContact[128];
    private int _cursor;
    private float _arcTimer,_arcLife,_arcX,_arcY;
    private int _arcSite=-1,_arcSeed;
    private void ClearClimate()
    {
        _airState=VentWeather.Clear;_arcSite=-1;_arcLife=_arcTimer=_snowfall=0;_arcSeed=0;
        Array.Clear(_exposedRock);_thawBatch=null;
        Array.Clear(_contacts);_cursor=0;
    }
    private float SnowCover(int site)=>RangeZone(site)==2?1:Min(1,SnowAmount(site));
    private ThawField ExposedRock(int site)
    {
        var art=_ranges[site]!;
        return _exposedRock[site]??=new ThawField(art.Left,art.Top,art.Width,art.Height);
    }
    private void HeatPath(Runoff run,float x,float y,float radius,float life)
    {
        if(!_climate.Thaw && !_climate.Weather)return;
        var p=new Vector2(x,y);
        if(run.LastHeat is {} last && Vector2.DistanceSquared(last,p)<64)return;
        run.LastHeat=p;
        HeatContact(_eventSite,x,y,radius,life);
    }
    private void HeatContact(int site,float x,float y,float radius,float life)
    {
        float t=_world.SurfaceClock;
        if(_climate.Thaw)
        {
            float span=radius*_climate.Bank+_climate.Fringe;
            ExposedRock(site).Touch(x,y,span,.79f*span,t,t+life+_climate.Residual);
        }
        // A bounded set of world-space sources. Steam can start half-way
        // through a stream's life if the weather changes to rain.
        if(!_climate.Weather && !_climate.Thaw)return;
        int seed=((int)Floor(x/36)*103+(int)Floor(y/27)*739)&65535;
        int slot=(seed*79)&(_contacts.Length-1);
        ref var c=ref _contacts[slot];
        if(c.Seed==seed && c.Until>t)
        {
            c=c with{Until=Max(c.Until,t+life)};
            return;
        }
        c=new(x,y,t,t+life,radius,seed);
        _cursor++;
    }
    private void CoolThermalBanks(int site)
    {
        _exposedRock[site]?.Stop(_world.SurfaceClock+_climate.Residual);
        Array.Clear(_contacts);_cursor=0;
    }
    private void HeatRims(Volcano source)
    {
        // One stamp at warning onset. The field itself drives continuous
        // melting and holds the rim hot through the last pulse.
        if(!_climate.Thaw)return;
        var field=ExposedRock(source.Id);
        float t=_world.SurfaceClock;
        foreach(var v in source.Vents)
        {
            float span=_climate.Rim*v.R;
            field.Touch(v.X,.5f*v.Y-.8660254f*v.H,span,.57f*span,t,
                t+_waves.End-source.Age+_climate.Residual);
        }
    }
    private void AdvanceClimate(float dt)
    {
        var sky=_world.Weather;
        var target=_climate.Sample(sky.Type,sky.Intensity);
        if(_airState!=target)
        {
            float f=1-Exp(-dt/_climate.Response);
            _airState=_airState.Approach(target,f);
        }
        if(_active is {} source)
        {
            var (wx,wy)=WindForces.Direction(_world.WindDirection);
            source.WindAcceleration=new Vector2(wx,wy)*(_airState.Wind*_climate.Acceleration);
            source.DriftRadius=_climate.DriftRadius;
        }
        if(_climate.Thaw)
        for(int site=12;site<_exposedRock.Length;site++)
        {
            if(_exposedRock[site] is not {} field)continue;
            float refill=_snowfall*dt*_climate.Refill*(RangeZone(site)==0?_world.VolcanoRules.Snow.DesertRateScale:1);
            field.Step(_world.SurfaceClock,dt,_climate.Melt,refill);
            if(field.Count==0)_exposedRock[site]=null;
        }
        StepArc(dt);
    }
    private void QueueRock(int site,RangeArt art)
    {
        if(!_climate.Thaw || SnowCover(site)<=0 || _exposedRock[site]==null && _eventSite!=site)return;
        if(RangeZone(site)!=2 && (art.Body.Level==0 || art.Transition.Level==0))return;
        // The unlayered winter art already has snow baked in. Its temperate
        // sibling has the same DEM/rectangle and provides the matching bare rock.
        var dry=RangeZone(site)==2?_ranges[12+site%4]!:art;
        StartStream(art.Bare,0,dry.Surfaces);
    }
    private void DrawThaw(int site,RangeArt art,float left,float top,float z,float east)
    {
        if(_exposedRock[site] is not {} field || SnowCover(site)<=0)return;
        var images=art.Bare.Images;
        if(RangeZone(site)!=2 && images==null)
            images=art.Body.Level==0?art.Body.Images:art.Transition.Level==0?art.Transition.Images:null;
        if(images==null || art.Body.Images==null)return;
        (_thawBatch??=new()).Draw(field,Renderer,images,left,top,z,east,SnowCover(site));
    }
    private void DrawContactSteam(int site,float x,float y,float z)
    {
        if(_waves.Steam<=0)return;
        float cold=ColdCap(site),clock=_world.SurfaceClock;
        if(cold>0)
        {
            var vent=_ranges[site]!.Vents[0];
            float age=(clock+site*1.7f)%_climate.SleepVent;
            if(age<3.5f)Wisp(vent.X+vent.R*.51f,.5f*vent.Y-.866f*vent.H,age/3.5f,1.06f,site,.53f*cold);
        }
        if(_eventSite!=site || _cursor==0)return;
        float snow=_climate.Thaw?_climate.ContactSteam*SnowCover(site):0;
        float rain=_airState.Steam;
        if(rain+snow<.01f)return;
        var quality=GraphicsQuality.Active;
        int share=quality.VentSteamPercent;
        foreach(ref readonly var c in _contacts.AsSpan())
        {
            if(c.Until<=clock || c.Seed%100>=share)continue;
            float age=clock-c.Start;
            float touch=snow*SmoothPlume(1-age/3.9f);
            float alpha=Min(1,rain*.58f+touch)*SmoothPlume(age*4)*SmoothPlume(c.Until-clock);
            if(alpha<.015f)continue;
            float edge=(c.Seed%2==0?1:-1)*c.Radius*.91f;
            float size=Math.Clamp(.52f+c.Radius*.019f,.67f,1.36f);
            float t=(age/(1.9f+.86f*HashE(c.Seed+13))+HashE(c.Seed+45))%1;
            Wisp(c.X+edge,c.Y,t,size,c.Seed,.58f*alpha);
        }
        void Wisp(float dx,float dy,float t,float scale,int seed,float opacity)
        {
            float wind=_ashWindX*(1+_airState.Wind);
            float px=dx+(t*t*52*wind+t*13*Sin(seed+t*3))*scale;
            float py=dy-(49+47*HashE(seed))*t*scale;
            float r=(8+42*t)*scale;
            float a=SmoothPlume(6*t)*SmoothPlume((1-t)*1.6f)*opacity*_waves.Steam;
            var tex=_steamPatches[seed%6]??=VapourPatch(seed%6);
            Renderer.Draw(tex,x+(px-r)*z,y+(py-r*1.24f)*z,2*z*r,2.48f*z*r,Min(1,a));
        }
    }

    private void StepArc(float dt)
    {
        _arcLife=Max(0,_arcLife-dt);
        if(_airState.Arc<.04f || _ashClouds.Count==0){_arcTimer=0;return;}
        _arcTimer-=dt*_airState.Arc;
        if(_arcTimer>0)return;
        // Branches are anchored to an existing airborne ash band. No world
        // lightning event, screen flash or extra damage is dispatched.
        for(int k=_ashClouds.Count-1;k>=0;k--)
        {
            var c=_ashClouds[k];
            if(c.Settings.Column<=0 || c.Emitted==0 || c.Time<.64f || c.Time>c.Feed+1.8f)continue;
            int seed=++_arcSeed+c.Seed;
            var v=_ranges[c.Site]!.Vents[c.Outlet[0]];
            var wind=c.Advection-c.Offset[0];
            _arcSite=c.Site;
            _arcX=v.X+.5f*wind.X+(HashE(seed)-.5f)*116;
            _arcY=v.Y*.5f-v.H*.866f+.5f*wind.Y-134-79*HashE(seed+22);
            _arcLife=_climate.ArcSeconds;
            _arcTimer=float.Lerp(_climate.ArcMin,_climate.ArcMax,HashE(seed+9));
            return;
        }
    }
    private void DrawCloudArc()
    {
        if(_arcLife<=0 || _arcSite<0)return;
        var (x,y)=RangeOrigin(_arcSite);
        float z=Zoom,px=x+_arcX*z,py=y+_arcY*z;
        if(px+244*z<0 || px-244*z>Width || py+198*z<0 || py-198*z>Height)return;
        float t=1-_arcLife/_climate.ArcSeconds;
        float intensity=_airState.Arc*(.79f*Exp(-t*6)+.51f*Exp(-Abs(t-.51f)*19));
        if(intensity<.008f)return;
        Renderer.FillGlow(px,py,148*z,104*z,.67f,.76f,1,intensity*.45f);
        int arms=GraphicsQuality.Active.AshArcBranches;
        for(int j=0;j<arms;j++)
        {
            int seed=89*j+_arcSeed*13;
            float start=px,top=py;
            float u=(j==0?1:-1)*(68+HashE(seed+5)*89)*z,v=(HashE(seed+17)-.42f)*131*z;
            for(int i=1;i<=9;i++)
            {
                float f=i/9f;
                float end=px+u*f+z*(HashE(seed+2*i)-.5f)*21;
                float bottom=py+v*f+z*(HashE(seed+2*i+1)-.5f)*35;
                Renderer.DrawLine(start,top,end,bottom,Max(.77f,1.9f*z*(1-f)),.86f,.89f,1,intensity*(1-.73f*f));
                start=end;top=bottom;
            }
        }
    }
}
#endif
