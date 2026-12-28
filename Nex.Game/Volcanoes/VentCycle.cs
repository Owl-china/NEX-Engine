#if NEX_BETA
using System;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

internal enum VentPhase { Off, Deep, Dormant, Active, Charge, Ready, Warning, Erupting, Decline, Recovery }

// Each site owns its clock and its own sequence. Only the active eruption uses
// the shared wave player. A queued site keeps its pressure, not its camera.
internal sealed class VentCycle(int site,EruptionClimate rules,int seed)
{
    private readonly Random _random=new(unchecked(seed+site*7919));
    internal VentPhase Phase {get;private set;}
    internal bool Enabled=>Phase!=VentPhase.Off;
    internal float Elapsed {get;private set;}
    internal float Duration {get;private set;}
    internal float Limit {get;private set;}
    internal float Pressure {get;private set;}
    internal float Cold {get;private set;}
    internal float Restless {get;private set;}
    internal float Progress=>Duration>0?Min(1,Elapsed/Duration):0;
    private float _length,_nextTremor;
    internal bool TremorDue {get;private set;}
    internal bool Waking {get;private set;}
    internal int Choose(Ra2Game.WaveTrain[] modes)=>rules.Select(site,modes,Pressure,_random.NextSingle());
    internal void Toggle(bool running)
    {
        if(!rules.Cycle)return;
        if(Enabled){Enter(VentPhase.Off,0);Pressure=0;return;}
        if(running){Enter(VentPhase.Warning,0);return;}
        NewPeriod();
    }
    private void Enter(VentPhase phase,float seconds)
    {
        Phase=phase;Elapsed=0;Duration=seconds;
        Waking=TremorDue=false;
    }
    private void NewPeriod()
    {
        var p=rules.Profiles[site%4];
        _length=p.Duration*(1+rules.Jitter*(_random.NextSingle()*2-1));
        Limit=float.Lerp(p.MinPressure,1,_random.NextSingle());
        Pressure=0;
        Enter(VentPhase.Deep,rules.Deep*_length);
    }
    internal void Recover()
    {
        if(!Enabled)return;
        Pressure=0;
        Enter(VentPhase.Recovery,rules.Recovery);
    }
    internal void Track(float age,float tail)
    {
        if(!Enabled)return;
        var phase=age<0?VentPhase.Warning:age<tail?VentPhase.Erupting:VentPhase.Decline;
        if(Phase!=phase)Enter(phase,0);
    }
    internal void Step(float dt)
    {
        Waking=TremorDue=false;
        Elapsed+=dt;
        switch(Phase)
        {
            case VentPhase.Deep:
                if(Elapsed>=Duration)Enter(VentPhase.Dormant,rules.Dormant*_length);
                break;
            case VentPhase.Dormant:
                if(Elapsed>=Duration)Enter(VentPhase.Active,rules.Active*_length);
                break;
            case VentPhase.Active:
                Pressure=rules.ChargeStart*Limit*Progress;
                if(Elapsed>=Duration)
                {
                    Enter(VentPhase.Charge,rules.Charge*_length*Limit);
                    Waking=true;_nextTremor=0;
                }
                break;
            case VentPhase.Charge:
                Pressure=Limit*float.Lerp(rules.ChargeStart,1,Progress);
                if(Elapsed>=Duration)Enter(VentPhase.Ready,0);
                else if(Elapsed>=_nextTremor)
                {
                    TremorDue=true;
                    _nextTremor=Elapsed+rules.TremorGap*(1-rules.TremorRamp*Progress);
                }
                break;
            case VentPhase.Recovery:
                if(Elapsed>=Duration)NewPeriod();
                break;
        }
        // Blend in simulation time. There is no abrupt crust swap on toggle,
        // when a manual eruption interrupts sleep, or when activity subsides.
        float cold=Phase==VentPhase.Deep?1:0;
        float stir=Phase switch
        {
            VentPhase.Active=>.46f*Progress,
            VentPhase.Charge=>.46f+.54f*Progress,
            VentPhase.Ready or VentPhase.Warning=>1,
            _=>0
        };
        Cold=Move(Cold,cold,dt*(Phase==VentPhase.Warning?.85f:.23f));
        Restless=Move(Restless,stir,dt*.74f);
        static float Move(float a,float b,float step)=>a+Math.Clamp(b-a,-step,step);
    }
}

public sealed partial class Ra2Game
{
    private EruptionClimate _climate=null!;
    private readonly VentCycle?[] _periods=new VentCycle?[LabRanges.Count];
    private int _manualPreset=-1;
    private float ColdCap(int site)=>_periods[site]?.Cold??0;
    private float Unrest(int site)=>_periods[site]?.Restless??0;
    private void BindClimate()
    {
        _climate=EruptionClimate.Open(VPath("eruption-climate.ini"));
        _commonPreset=_waveIndex;
        _manualPreset=-1;
        _airState=VentWeather.Clear;
        if(!_climate.Cycle)return;
        int seed=_climate.Seed==0?Random.Shared.Next():_climate.Seed;
        foreach(int site in _world.Volcanoes.Keys)_periods[site]=new VentCycle(site,_climate,seed);
        foreach(int site in _climate.AutoStart)_periods[site]!.Toggle(false);
    }
    private void StepCycles(float dt)
    {
        if(!_climate.Cycle)return;
        int first=-1;
        float wait=-1;
        for(int i=12;i<_periods.Length;i++)
        {
            if(_periods[i] is not {} cycle || !cycle.Enabled && cycle.Cold==0 && cycle.Restless==0)continue;
            if(i==_eventSite)cycle.Track(_age,_waves.Tail);
            cycle.Step(dt);
            if(cycle.Waking)
            {
                if(_climate.FleeRadius>0)_wildlife?.WakeHerd(i,_climate.FleeRadius);
                if(_queuedSite<0 && _flowShape!=i)QueueChannels(i);
            }
            if(cycle.TremorDue && _climate.Tremor>0 && _climate.TremorRadius>0)
            {
                var v=_world.Volcanoes[i];
                float gain=_climate.Tremor*(_climate.TremorBase+cycle.Pressure);
                ShakeScreen(v.X,v.Y,gain,_climate.TremorSeconds,_climate.TremorRadius,_climate.TremorHz);
                float volume=Min(1,VentAudibility(i,0)*gain*_climate.TremorVolume);
                if(volume>.01f)PlayFx("tremor",volume);
            }
            if(cycle.Phase!=VentPhase.Ready || cycle.Elapsed<=wait)continue;
            wait=cycle.Elapsed;first=i;
        }
        if(first<0)return;
        QueueChannels(first);
        if(_active!=null)return;
        _manualPreset=_waveIndex;
        _waveIndex=_periods[first]!.Choose(_waveModes);
        PrepareBeatSounds();
        BeginBurst(first);
        if(_active==null)RestoreManualPreset();
    }
    private void RestoreManualPreset()
    {
        if(_manualPreset<0)return;
        _waveIndex=_manualPreset;_manualPreset=-1;
        PrepareBeatSounds();
    }
    // Loose rim fragments use the existing swept DEM, bounce, shading and
    // contact shake. Secondary shards never draw from the 3:1 impact pool.
    private void RimSpalls(Volcano source)
    {
        int n=_climate.PreviewShards+_climate.TailShards;
        for(int i=0;i<n;i++)
        {
            bool early=i<_climate.PreviewShards;
            float f=early?(i+.5f)/_climate.PreviewShards:(i-_climate.PreviewShards+.5f)/_climate.TailShards;
            float at=early?-Warning*(1-f)*_climate.ShardPreview:float.Lerp(_waves.Tail,_waves.End,f*_climate.ShardTail);
            var v=source.Vents[i%source.Vents.Count];
            int seed=i+source.Id*71+source.Cycles*503;
            float angle=Tau*HashE(seed+13);
            float u=Cos(angle),w=Sin(angle);
            float x=v.X+u*v.R*_climate.ShardRim,y=v.Y+w*v.R*_climate.ShardRim;
            float height=Max(v.H,SurfaceHeight(x,y))+_climate.ShardHeight;
            float scale=_climate.ShardScale*(early?float.Lerp(_climate.ShardStart,1,f):float.Lerp(1,_climate.ShardEnd,f));
            float speed=_climate.ShardHorizontal.Sample(HashE(seed+32))*scale;
            source.EmitFragment(new(x,y,height),new(u*speed,w*speed,_climate.ShardVertical.Sample(HashE(seed+109))*scale),
                _climate.ShardRadius.Sample(HashE(seed+57))*scale,_climate.ShardSpin.Sample(HashE(seed)),
                _climate.ShardDrag,Warning+at,true);
        }
    }
}
#endif
