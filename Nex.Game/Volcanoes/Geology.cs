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
    private const float Warning=Volcano.WarningSeconds;
    private void ClearVents()
    {
        foreach(var lake in _lakes)lake?.Drop();
        _ventBed=0;_lakeHeatUntil=0;
        _active?.Stop();_active=null;_pulses.Clear();_burstSounds.Clear();
        _world?.ClearVolcanoes();
        _planned=-1;_testBuildings.Clear();_fields.Clear();_runs.Clear();_ashClouds.Clear();
        foreach(var chunk in _lavaChunks.Values)chunk.Dispose();
        _lavaChunks.Clear();_coldSlopes.Clear();
        _scorched.Clear();_affected.Clear();
        _channels=[];_flowShape=-1;_trialSite=-1;_trialUnits.Clear();
        _snowMass[0]=_snowMass[1]=0;_snowMass[2]=2;
        _bombSheet?.Dispose();_bombSheet=null;_spallSheet?.Dispose();_spallSheet=null;
    }
    private void LoadChannels(int site)
    {
        if(_flowShape==site)return;
        _flowShape=site;
        _channels=new Channel[site%2==0?2:4];
        for(int j=0;j<_channels.Length;j++)_channels[j]=new Channel(site,j);
        if(!_coldSlopes.ContainsKey(site))
        {
            var blocks=_coldSlopes[site]=new();
            foreach(var channel in _channels)channel.BakeSlope(blocks);
        }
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
        var source=_world.Volcanoes[site];
        if(!source.Begin(SurfaceHeight))return;
        _active=source;
        _nextBurn=FlowStart;_burns=_hits=_pools=_drawsLeft=0;_lavaDamage=_rockDamage=0;
        _flying.Clear();_burstSounds.Clear();
        source.GroundContact+=HitGround;
        source.AdvanceFront+=AdvancePioneer;
        ShakeScreen(source.X,source.Y,1.85f,Warning,1560,6,source,Warning);
        LaunchPioneers(source);
        EmitVolley(source);
        _bombSheet??=Texture.FromGround(576,2592,File.ReadAllBytes(VPath("bombs.raw")));
        _spallSheet??=Texture.FromGround(384,192,File.ReadAllBytes(VPath("spalls.raw")));
        PrepareEco(site);
        _soundsAt.Clear(); Cue("siren",.26f);Cue("tremor",.60f);Cue("boil",.35f);
    }
    private void EmitVolley(Volcano source)
    {
        var vents=source.Vents;int site=source.Id;
        for(int k=0;k<24;k++)
        {
            int seed=k+source.Cycles*173;
            float angle=.48f+HashE(seed*9)*2.24f,reach=794+HashE(seed+100)*193;
            var vent=vents[k%vents.Count];
            float u=Cos(angle)*reach,v=Sin(angle)*reach;
            var (x,y)=AtFoot(site,u,v);
            if(!_world.IsInside(x,y)||_world.TerrainAt((int)x,(int)y)==TerrainType.Water)continue;
            float radius=8+12*HashE(43+seed),drag=1.8f/radius;
            var launch=site==BrightVent?LakeAt(site).LaunchPoint(_ventRandom,vent,radius)
                :new Vector3(vent.X,vent.Y,vent.H);
            float span=(site==BrightVent?2.12f:1.75f)+HashE(23+seed)*.52f;
            float factor=drag/(1-Exp(-drag*span));
            // Launch velocity and gravity determine where a rock actually touches the DEM.
            source.EmitFragment(launch,
                new((u-launch.X)*factor,(v-launch.Y)*factor,330*span-launch.Z/span),
                radius,(HashE(17+seed)-.5f)*6.2f,drag,Warning+.4f+(k/6)*1.63f+.66f*HashE(99+seed));
        }
    }
    private static bool Exposed(Unit u)=>!u.IsDead && !u.IsLoaded && !u.IsAircraft && !u.IsNaval && !u.IsSubmarine;
    private void HitGround(VolcanoBody b)
    {
        var p=b.Position;
        var (x,y)=AtFoot(b.SourceId,p.X,p.Y);
        bool shard=b.Kind==VolcanoBodyType.Shard;
        float strikeSpeed=Math.Clamp(-b.Velocity.Z/(shard?220:550),.3f,1.25f);
        if(b.Kind==VolcanoBodyType.Shard)
        {
            ShakeScreen(x,y,.23f*b.Radius*strikeSpeed,.16f,930,11,_active);
            return;
        }
        ShakeScreen(x,y,.24f*b.Radius*strikeSpeed,.34f,1230,10,_active);
        // The same emitter handles direct pool deposition, trails and scripted events.
        // Only primary impacts can excavate a pit and deposit melt.
        if(_world.IsInside(x,y) && _world.TerrainAt((int)x,(int)y)!=TerrainType.Water
            && !_world.IsOccupied((int)x,(int)y))
        {
            bool pilot=b.SourceId==BrightVent;
            bool wet=!pilot || DrawWetImpact();
            float size=pilot?_impactBase+_impactScale*b.Radius:.29f+.022f*b.Radius;
            if(wet)
            {
                float life=Min(Volcano.FinishAt-_age,3.8f+.17f*b.Radius);
                _world.GenerateOverlay(new("LAVA",size,life),x,y,origin:b.SourceId);
                for(int k=0;k<3;k++)
                {
                    float a=HashE(b.Id*13+k)*Tau;
                    _world.GenerateOverlay(new("LAVA",size*(.33f+.3f*HashE(b.Id+7*k)),life*.84f),
                        x+.67f*size*Cos(a),y+.67f*size*Sin(a),density:.77f,origin:b.SourceId);
                }
                _pools++;
            }
            if(pilot)
            {
                float large=Math.Clamp((b.Radius-8)/12,0,1);
                float depth=float.Lerp(_depthSmall,Max(_depthSmall,_depthLarge),large);
                Excavate(x,y,size,depth,strikeSpeed,b.Id,wet);
            }
        }
        Cue("impact",.22f+b.Radius*.011f,.19f,p.X);
        AddImpactCrater(x,y,b.Radius>14?1.5f:1f);
        AddExplosionScorch(x,y,b.Radius>18?2.4f:1f);
        float r=64+b.Radius*2.6f;
        foreach(var unit in _world.Units)
        {
            if(!Exposed(unit))continue;
            var (u,v)=RelativeTo(_eventSite,unit);
            float falloff=1-(SquareE(u-p.X)+SquareE(v-p.Y))/(r*r);
            if(falloff<=0)continue;
            float hp=unit.Hp;
            unit.TakeDamage((86+3*b.Radius)*falloff);
            _rockDamage+=hp-Max(unit.Hp,0);if(hp>unit.Hp)_hits++;
        }
        StrikeEnvironment(p.X,p.Y,r);
        for(int j=0;j<9;j++)
        {
            float a=HashE(b.Id*29+j)*Tau,speed=58+HashE(b.Id*13+j)*139;
            _active!.EmitFragment(p+new Vector3(0,0,5),
                new(Cos(a)*speed,Sin(a)*speed,75+HashE(b.Id*17+j)*177),
                2+HashE(j*33+b.Id)*4,2+HashE(j*11)*5,.45f,secondary:true);
        }
    }
    private void StepVolcano(float dt)
    {
        if(!HasRanges)return;
        AdvanceSnow(dt);
        StepAshClouds(dt);
        if(_eventSite<0 && (_ventBed-=dt)<=0)
        {
            _ventBed=2.8f;
            for(int i=12;i<24;i++){
                if(_ranges[i] is not {} art)continue;
                var (x,y)=RangeOrigin(i);
                float distance=Max(Abs(x-SidebarLeft/2),Abs(y-260*Zoom-Height/2));
                float near=1-SmoothPlume(distance/(800*Zoom));
                if(near>.04f){PlayFx("boil",near*.074f);PlayFx("current",near*.064f);break;}
            }
        }
        if(_eventSite<0)return;
        var prev=_active!.PreviousAge;
        if(prev< -2.75f && _age>=-2.75f){Cue("churn",.54f);Cue("boil",.65f);}
        if(prev< -1.55f && _age>=-1.55f)Cue("siren",.17f);
        if(_age<0)return;
        if(prev<0)
        {
            _ashClouds.Add(new AshCloud(_eventSite,_active.Cycles));
            ShakeScreen(_active.X,_active.Y,10.7f,2.65f,1560,7.6f,_active);
            ShakeScreen(_active.X,_active.Y,2.3f,10,1560,5.8f,_active);
            Cue("burst",.72f);
        }
        if(prev<2 && _age>=2 ||prev<6.9f && _age>=6.9f)Cue("current",.59f);
        if(prev<11 && _age>=11){Cue("steam",.35f);Cue("current",.18f);}
        foreach(var b in _ejecta)
            if(b.Started&&!b.Stopped && b.Velocity.Z< -220 && _flying.Add(b.Id))Cue("whiz",.16f,.48f,b.Position.X);
        UpdateFlowFields(dt);
        if(_age>=_nextBurn && _age<15)
        {
            _nextBurn+=.2f;
            BurnEnvironment();
        }
        if(!_active.Committed && _active.Fronts.Count==0 && _laid>0)
        {
            _active.Commit();
        }
        if(_age>=Volcano.FinishAt)EndBurst(false);
    }
    private void EndBurst(bool manual)
    {
        if(_active is not {} source)return;
        foreach(var cloud in _ashClouds)
            if(cloud.Site==source.Id)cloud.Feed=Min(cloud.Time,cloud.Feed);
        if(source.Id==BrightVent && _age>=0)_lakeHeatUntil=_world.SurfaceClock+24;
        _world.CoolSource(source.Id);
        foreach(var chunk in _lavaChunks.Values)chunk.ReleaseStream();
        if(_laid>0)source.Commit();
        if(manual)
        {
            foreach(int h in _burstSounds)_sound?.StopLocal(h);
        }
        _burstSounds.Clear();
        _channels=[];_flowShape=-1;_runs.Clear();
        _pulses.RemoveAll(p=>ReferenceEquals(p.Owner,source));
        _fields.Clear();source.Stop();_active=null;
    }
}
#endif
