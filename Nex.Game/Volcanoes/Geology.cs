#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private Volcano? _active;
    private int _eventSite=>_active?.Id??-1;
    private float _age=>_active?.Age??0;
    private IReadOnlyList<VolcanoBody> _ejecta=>_active?.Bombs??Array.Empty<VolcanoBody>();
    private readonly List<int> _burstSounds=new();
    // Scars belong to this match. Keep them until ReleaseRanges unloads the map.
    private readonly HashSet<int> _scorched=new();
    private readonly HashSet<int> _flying=new();
    private float _ventBed;
    private int _pools;
    private int _wetPerFour=3,_drawsLeft,_wetLeft;
    private float _impactBase=.29f,_impactScale=.022f,_depthSmall=.20f,_depthLarge=.39f;
    private bool DrawWetImpact()
    {
        // Draw without replacement. Water, buildings and secondary chips never consume a draw.
        if(_drawsLeft==0){_drawsLeft=4;_wetLeft=_wetPerFour;}
        bool wet=_ventRandom.Next(_drawsLeft--)<_wetLeft;
        if(wet)_wetLeft--;
        return wet;
    }
    private float Warning=>_waves.Warning;
    internal static VolcanoTuning ReadVolcanoTuning(string path) => File.Exists(path)
        ? new VolcanoTuning(UnitRules.ParseSections(File.ReadAllText(path))) : VolcanoTuning.Default;
    private void BindVolcanoTuning()
    {
        _world.VolcanoRules=ReadVolcanoTuning(VPath(VolcanoTuning.FileName));
        ResetSummitSnow();
        _pulses.Clear();
    }
    private void ClearVents()
    {
        foreach(var lake in _lakes)lake?.Drop();
        _ventBed=0;_vapourTime=0;_echoes.Clear();_waveModes=[];_waveIndex=0;
        Array.Clear(_lakes);Array.Clear(_lakeShapes);Array.Clear(_lakeHeatUntil);
        _pools=0;_pitLightUntil=0;
        _active?.Stop();_active=null;_pulses.Clear();_burstSounds.Clear();
        _world?.ClearVolcanoes();
        _planned=-1;_testBuildings.Clear();_fields.Clear();_runs.Clear();_ashClouds.Clear();
        foreach(var chunk in _lavaChunks.Values)chunk.Dispose();
        _cuts.Clear();_lavaChunks.Clear();_coldSlopes.Clear();
        ReleaseOptics();
        _registeredLava.Clear();_paintLava.Clear();_visibleLava.Clear();
        _scorched.Clear();_affected.Clear();
        _queuedChannels=null;_queuedSite=-1;Array.Clear(_rasterLanes);
        _channels=[];_flowShape=-1;_trialSite=-1;_trialUnits.Clear();
        Array.Clear(_snowMass);
        Array.Clear(_periods);_manualPreset=-1;ClearClimate();
        _bombSheet?.Dispose();_bombSheet=null;_spallSheet?.Dispose();_spallSheet=null;
    }
    private int _queuedSite=-1;
    private System.Threading.Tasks.Task<(Channel[] Channels,Dictionary<(int,int),uint[]> Slopes)>? _queuedChannels;
    private static (Channel[],Dictionary<(int,int),uint[]>) ReadChannels(int site)
    {
        var channels=new Channel[site%2==0?2:4];
        var blocks=new Dictionary<(int,int),uint[]>();
        for(int j=0;j<channels.Length;j++)
        {
            channels[j]=new Channel(site,j);
            channels[j].BakeSlope(blocks);
        }
        return (channels,blocks);
    }
    private void LoadChannels(int site)
    {
        if(_flowShape==site)return;
        // Workers decode only private CPU buffers. Publish the completed data
        // atomically on the game thread, including for a burst without focus.
        var (channels,blocks)=_queuedSite==site && _queuedChannels!=null
            ?_queuedChannels.GetAwaiter().GetResult():ReadChannels(site);
        _queuedChannels=null;_queuedSite=-1;
        _channels=channels;_coldSlopes[site]=blocks;_flowShape=site;
    }
    private readonly Dictionary<int,Dictionary<(int,int),uint[]>> _coldSlopes=new();
    private float SurfaceHeight(float u,float v)
    {
        if(_eventSite<0)return 0;
        var (x,y)=AtFoot(_eventSite,u,v);
        float ground=(GroundLevel(x,y)-2)*17.320508f;
        int a=(int)(128+u/8.125f),b=(int)(128+v/8.125f);
        if((uint)a>=256 || (uint)b>=256)return ground;
        var h=_ranges[_eventSite]!.Heights;
        return ground+BitConverter.ToUInt16(h,(a+256*b)*2)/64f;
    }
    private void BeginBurst(int site)
    {
        if(site<12 || _eventSite>=0)return;
        EnsurePreset(site);
        var source=_world.Volcanoes[site];
        _sequence=new VentSequence(_waves,source);
        source.WarningTime=Warning;
        source.CoolingTime=_waves.Tail+_waves.CoolingDelay;
        if(!source.Begin(SurfaceHeight))return;
        _active=source;
        HeatRims(source);
        _periods[site]?.Track(source.Age,_waves.Tail);
        _echoes.RemoveAll(e=>e.Site==site);
        _nextBurn=FlowStart;_burns=_hits=_pools=_drawsLeft=0;_lavaDamage=_rockDamage=0;
        _flying.Clear();_burstSounds.Clear();
        source.GroundContact+=HitGround;
        source.AdvanceFront+=AdvancePioneer;
        ShakeScreen(source.X,source.Y,1.85f,Warning,1560,6,source,Warning);
        LaunchPioneers(source);
        EmitVolley(source);
        if(_manualPreset>=0)RimSpalls(source);
        PrepareEco(site);
        if(_waves.Radius>0)_wildlife?.WakeHerd(site,_waves.Radius);
        _soundsAt.Clear(); Cue("siren",.26f);Cue("tremor",.60f);Cue("boil",.35f);
    }
    private void EmitVolley(Volcano source)
    {
        var vents=source.Vents;int site=source.Id;
        var profile=_sequence.Profile;
        for(int beat=0,k=0;beat<_waves.Beats.Count;beat++)
        for(int j=0;j<_waves.Beats[beat].Count;j++,k++)
        {
            var wave=_waves.Beats[beat];
            var slots=_sequence.Beats[beat];
            var slot=slots[j%slots.Length];
            int seed=k+source.Cycles*173;
            float angle=_sequence.Bearing(slot,HashE(seed*9));
            float reach=profile.Nearest+HashE(seed+100)*(profile.Farthest-profile.Nearest);
            int mouth=slot.Mouth;var vent=vents[mouth];
            float u=Cos(angle)*reach,v=Sin(angle)*reach;
            var (x,y)=AtFoot(site,u,v);
            if(!_world.IsInside(x,y)||_world.TerrainAt((int)x,(int)y)==TerrainType.Water)continue;
            float radius=(8+12*HashE(43+seed))*_waves.StoneScale;
            var launch=LakeAt(site).LaunchPoint(_ventRandom,mouth,vent,radius,_waves.LaunchSpread);
            float span=(_waves.FlightBase+_waves.FlightPower*wave.Intensity+
                HashE(23+seed)*_waves.FlightJitter*profile.Jitter)*profile.Flight;
            // Derive the velocity from the chosen flight time so a lower arc
            // still reaches the indicated sector instead of hitting the rim.
            var shot=source.Rocks.Launch(radius,launch.Z,span,profile.RiseMargin);
            float release=_waves.Release(slot,profile,j,wave.Count,HashE(99+seed));
            // Launch velocity and gravity determine where a rock actually touches the DEM.
            source.EmitFragment(launch,
                new((u-launch.X)*shot.Scale,(v-launch.Y)*shot.Scale,shot.Vertical),
                radius,(HashE(17+seed)-.5f)*6.2f,shot.Drag,Warning+release);
        }
    }
    private static bool Exposed(Unit u)=>!u.IsDead && !u.IsLoaded && !u.IsAircraft && !u.IsNaval && !u.IsSubmarine;
    private void HitGround(VolcanoBody b)
    {
        var p=b.Position;
        var (x,y)=AtFoot(b.SourceId,p.X,p.Y);
        bool shard=b.Kind==VolcanoBodyType.Shard;
        float strikeSpeed=Math.Clamp(-b.Velocity.Z/(shard?220:550),.3f,1.25f);
        var shake=_world.VolcanoRules.Shake;
        if(shard)
        {
            ShakeScreen(x,y,shake.FragmentStrength*b.Radius*strikeSpeed,shake.FragmentSeconds,shake.FragmentRange,shake.FragmentHz,_active);
            return;
        }
        ShakeScreen(x,y,shake.RockStrength*b.Radius*strikeSpeed,shake.RockSeconds,shake.RockRange,shake.RockHz,_active);
        var rocks=_active!.Rocks;
        // The same emitter handles direct pool deposition, trails and scripted events.
        // Only primary impacts can excavate a pit and deposit melt.
        if(_world.IsInside(x,y) && _world.TerrainAt((int)x,(int)y)!=TerrainType.Water
            && !_world.IsOccupied((int)x,(int)y))
        {
            bool wet=DrawWetImpact();
            float size=_impactBase+_impactScale*b.Radius;
            float life=wet?Min(_waves.End-_age,(_waves.PoolBase+_waves.PoolScale*b.Radius)*_airState.Heat):0;
            if(wet)
            {
                HeatContact(b.SourceId,p.X,p.Y*.5f-p.Z*.8660254f,size*42.4264f,life);
                _pitLightUntil=Max(_pitLightUntil,_world.SurfaceClock+life+_waves.PitTail);
                _world.GenerateOverlay(new("LAVA",size,life),x,y,origin:b.SourceId,impact:true);
                for(int k=0;k<3;k++)
                {
                    float a=HashE(b.Id*13+k)*Tau;
                    _world.GenerateOverlay(new("LAVA",size*(.33f+.3f*HashE(b.Id+7*k)),life*.84f),
                        x+.67f*size*Cos(a),y+.67f*size*Sin(a),density:.77f,origin:b.SourceId,impact:true);
                }
                _pools++;
            }
            float large=Math.Clamp((b.Radius-8)/12,0,1);
            float depth=float.Lerp(_depthSmall,Max(_depthSmall,_depthLarge),large);
            Excavate(b.SourceId,x,y,size,depth,strikeSpeed,b.Id,wet,life);
        }
        Cue("impact",.22f+b.Radius*.011f,.19f,p.X);
        AddExplosionScorch(x,y,b.Radius>18?2.4f:1f);
        float r=rocks.Blast(b.Radius);
        foreach(var unit in _world.Units)
        {
            if(!Exposed(unit))continue;
            var (u,v)=RelativeTo(_eventSite,unit);
            float falloff=1-(SquareE(u-p.X)+SquareE(v-p.Y))/(r*r);
            if(falloff<=0)continue;
            float damage=rocks.Damage(b.Radius,falloff);
            if(damage<=0)continue;
            float hp=unit.Hp;
            unit.TakeDamage(damage);
            _rockDamage+=hp-Max(unit.Hp,0);if(hp>unit.Hp)_hits++;
        }
        StrikeEnvironment(p.X,p.Y,r);
        for(int j=0;j<rocks.FragmentsPerImpact;j++)
        {
            float a=HashE(b.Id*29+j)*Tau,speed=58+HashE(b.Id*13+j)*139;
            _active.EmitFragment(p+new Vector3(0,0,5),
                new(Cos(a)*speed,Sin(a)*speed,75+HashE(b.Id*17+j)*177),
                2+HashE(j*33+b.Id)*4,2+HashE(j*11)*5,rocks.FragmentDrag,secondary:true);
        }
    }
    private void StepVolcano(float dt)
    {
        if(!HasRanges)return;
        AdvanceSnow(dt);
        AdvanceClimate(dt);
        StepCycles(dt);
        StepAshClouds(dt);EchoStep(dt);StepVapourSound(dt);
        if(_eventSite<0 && (_ventBed-=dt)<=0)
        {
            _ventBed=2.8f;
            for(int i=12;i<24;i++){
                if(_ranges[i] is not {} art)continue;
                var (x,y)=RangeOrigin(i);
                float distance=Max(Abs(x-SidebarLeft/2),Abs(y-260*Zoom-Height/2));
                float near=1-SmoothPlume(distance/(800*Zoom));
                near*=1-ColdCap(i);
                if(near>.04f){PlayFx("boil",near*.074f);PlayFx("current",near*.064f);break;}
            }
        }
        if(_eventSite<0)return;
        var prev=_active!.PreviousAge;
        if(prev< -2.75f && _age>=-2.75f){Cue("churn",.54f);Cue("boil",.65f);}
        if(prev< -1.55f && _age>=-1.55f)Cue("siren",.17f);
        if(_age<0)return;
        PressureStep(prev);

        if(prev<_waves.End-4 && _age>=_waves.End-4){Cue("steam",.35f);Cue("current",.18f);}
        foreach(var b in _ejecta)
            if(b.Started&&!b.Stopped && b.Velocity.Z< -220 && _flying.Add(b.Id))Cue("whiz",.16f,.48f,b.Position.X);
        UpdateFlowFields(dt);
        if(_age>=_nextBurn && _age<_waves.End)
        {
            _nextBurn+=.2f;
            BurnEnvironment();
        }
        if(!_active.Committed && _active.Fronts.Count==0 && _laid>0)
        {
            _active.Commit();
        }
        if(_age>=_waves.End)EndBurst(false);
    }
    private void EndBurst(bool manual)
    {
        if(_active is not {} source)return;
        foreach(var cloud in _ashClouds)
            if(cloud.Site==source.Id)cloud.Feed=Min(cloud.Time,cloud.Feed);
        if(_age>=0)_lakeHeatUntil[source.Id]=_world.SurfaceClock+_waves.Afterheat;
        if(!manual && _waves.Echoes.Count!=0)_echoes.Add(new Aftershock(source.Id,_waves,_channels));
        _world.CoolSource(source.Id);
        CoolThermalBanks(source.Id);
        _periods[source.Id]?.Recover();
        foreach(var entry in _lavaChunks)
            if(entry.Key.Site==source.Id)entry.Value.ReleaseStream();
        if(_laid>0)source.Commit();
        if(manual)
        {
            foreach(int h in _burstSounds)_sound?.StopLocal(h);
        }
        _burstSounds.Clear();
        foreach(var c in _channels)c.Transport=0;
        _runs.Clear();
        _pulses.RemoveAll(p=>ReferenceEquals(p.Owner,source));
        _fields.Clear();source.Stop();_active=null;
        RestoreManualPreset();
        EnsurePreset(_rangeIndex);
    }
}
#endif
