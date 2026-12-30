#if NEX_BETA
using System;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private readonly Dictionary<int,LavaFlowField> _fields=new();
    private int _redirects;
    private readonly List<Structure> _testBuildings=new();
    private readonly HashSet<int> _singed=new();
    private int _turned,_laid,_burnedBuildings;
    private int _planned=-1;
    private Vector2[] _goals=[];
    private readonly Random _ventRandom=new(Random.Shared.Next());
    private sealed class Runoff(Channel channel, LavaFlowField field, float width)
    {
        internal readonly Channel Channel=channel;
        internal readonly LavaFlowField Field=field;
        internal readonly float Width=width;
        internal int Next,Mouth;
        internal float PressureAt;
        internal float Transport,FeedTime;
        internal Vector2? LastHeat;
        internal bool First,Started;
        private float _offset;
        internal float Phase=>_offset+Transport;
        internal void MoveMaterial(float delta)
        {
            // Advance only for distance actually covered. Reconnecting to a new
            // field can move the path cursor upstream but never reverses the melt.
            if(delta<=0)return;
            if(Transport==0)_offset=Channel.Transport;
            Transport+=delta;
            Channel.Transport=Max(Channel.Transport,Phase);
        }
        private readonly Vector2 _root=Local(channel.Bank[channel.Foot]);
        private readonly Vector2 _original=Local(channel.Bank[^1])-Local(channel.Bank[channel.Foot]);
        private Vector2 _along,_across,_mapAlong,_mapAcross;
        internal void SetFrame(Vector2 goal,float widening)
        {
            var axis=goal-_root;
            _along=Vector2.Normalize(axis);
            _across=new(-_along.Y,_along.X);
            _mapAlong=_original/axis.Length();
            // Compensate for shortening the plain, so a wider simulated
            // cross-section samples the whole V2 ribbon instead of a thin core.
            float scale=Sqrt(_mapAlong.Length());
            _mapAcross=new Vector2(-_mapAlong.Y,_mapAlong.X)/(scale*widening);
        }
        internal bool SampleGround(float x,float y,out Channel.Pixel point)
        {
            // Project back into the authored river frame on unobstructed ground.
            var d=new Vector2(x,2*y)-_root;
            var uv=_root+_mapAlong*Vector2.Dot(d,_along)+_mapAcross*Vector2.Dot(d,_across);
            return Channel.SamplePixel(uv.X,uv.Y*.5f,out point,false);
        }
    }
    private readonly Dictionary<int,Runoff> _runs=new();
    private Vector2[][] _guides=[];
    private int[] _lanes=[];
    private static Vector2 Local(Channel.Point p)=>new(p.U,p.V);
    private int _plannedMode=-1,_plannedCycle=-1;
    private float[] _delays=[];
    private void Plan(Volcano v,int beat=0)
    {
        var sequence=v==_active?_sequence:new VentSequence(_waves,v);
        int count=sequence.Fronts[beat];
        if(beat==0 && _planned==v.Id && _goals.Length==count &&
            _plannedMode==_waveIndex && _plannedCycle==v.Cycles)return;
        LoadChannels(v.Id);
        _planned=v.Id;_plannedMode=_waveIndex;_plannedCycle=v.Cycles;
        _goals=new Vector2[count];_guides=new Vector2[count][];_lanes=new int[count];
        _delays=new float[count];
        var slots=sequence.Beats[beat];
        var profile=sequence.Profile;
        // Associate each authored gully with the lip it actually starts on.
        // Interleave mouths before reusing an outlet, even on small INI budgets.
        Span<int> owners=stackalloc int[_channels.Length],joined=stackalloc int[_channels.Length];
        for(int c=0;c<_channels.Length;c++){
            var head=Local(_channels[c].Bank[0]);
            owners[c]=VentSequence.ClosestMouth(v.Vents,head.X,head.Y);
        }
        int lanes=0;
        Span<int> order=stackalloc int[_channels.Length];
        Span<float> lag=stackalloc float[_channels.Length];
        for(int round=0;round<_channels.Length;round++)
        foreach(var slot in slots){
            int seen=0;
            for(int c=0;c<_channels.Length;c++){
                if(owners[c]!=slot.Mouth || seen++!=round)continue;
                order[lanes]=c;lag[lanes++]=slot.At-_waves.Beats[beat].Time;
                break;
            }
        }
        if(lanes==0)throw new System.IO.InvalidDataException("No channel at active volcanic outlet");
        joined.Clear();
        int longest=_ventRandom.Next(_goals.Length);
        for(int i=0;i<_goals.Length;i++)
        {
            // Every outlet keeps the same V2 bank across eruptions. A second
            // pioneer in that bank cannot leave it until the relief falls to 16.
            int lane=_lanes[i]=order[i%lanes];
            _delays[i]=lag[i%lanes]+_waves.FrontSpacing*(profile.Mode==VentMode.Relay?joined[lane]:i);
            int branch=joined[lane]++;
            var c=_channels[lane];
            var root=Local(c.Bank[c.Foot]);
            var delta=Local(c.Bank[^1])-root;
            int branches=1+(_goals.Length-1-i%lanes)/lanes;
            float spread=branches==1?0:(branch/(float)(branches-1)-.5f)*profile.Fan;
            float heading=Atan2(delta.Y,delta.X)+spread+.24f*(v.Route-1);
            float rank=_goals.Length==1?_ventRandom.NextSingle():
                ((i+_goals.Length-longest)%_goals.Length)/(float)(_goals.Length-1);
            float reach=Min(612,delta.Length()*(1.17f-.68f*rank+.11f*_ventRandom.NextSingle())*profile.Runout);
            Vector2 axis=default;
            for(int attempt=0;attempt<32;attempt++)
            {
                float angle=heading+(_ventRandom.NextSingle()-.5f)*(.16f+.025f*attempt);
                axis=new Vector2(Cos(angle),Sin(angle));
                var p=root+axis*reach;
                var (x,y)=AtFoot(v.Id,p.X,p.Y);
                if(_world.IsInside(x,y) && _world.TerrainAt((int)x,(int)y)!=TerrainType.Water
                    && p.Length()<1135 && p.Y<1030 && p.Length()>root.Length()+85)break;
                if(attempt%4==3)reach*=.88f;
            }
            _goals[i]=root+axis*reach;
            // Carry the original winding river onto the plain in its new frame.
            // Stretch only the section past the foot, tapering the sideways bends.
            Vector2 across=new(-axis.Y,axis.X);
            Vector2 oldAxis=Vector2.Normalize(delta),oldAcross=new(-oldAxis.Y,oldAxis.X);
            float scale=reach/delta.Length();
            var guide=new List<Vector2>();
            for(int k=c.Foot+4;k<c.Bank.Length-1;k+=4)
            {
                var off=Local(c.Bank[k])-root;
                float along=Vector2.Dot(off,oldAxis)*scale;
                float bend=Vector2.Dot(off,oldAcross)*Sqrt(scale);
                var pt=root+axis*along+across*bend;
                guide.Add(LocalToTile(v,pt));
            }
            _guides[i]=guide.ToArray();
        }
    }
    private void LaunchPioneers(Volcano v,int beat=0)
    {
        bool refill=beat!=0;
        Plan(v,beat);
        var profile=_sequence.Profile;
        if(!refill){
            _turned=_laid=_burnedBuildings=0;_singed.Clear();_fields.Clear();_runs.Clear();_redirects=0;
        }
        if(!refill)foreach(var c in _channels)c.Transport=0;
        float feed=Max(0,v.Age);
        for(int i=0;i<_goals.Length;i++)
        {
            var channel=_channels[_lanes[i]];
            var b=v.EmitLavaFront(channel.Bank[0].Pos,_goals[i],(refill?0:Warning)+FlowStart+_delays[i]);
            var field=_fields[b.Id]=new LavaFlowField(LocalToTile(v,Local(channel.Bank[channel.Foot])),
                LocalToTile(v,b.Goal),i%2==0?-1:1,b.Supply,_guides[i],_world.VolcanoRules.Flow);
            _runs[b.Id]=new Runoff(channel,field,(.81f+.29f*_ventRandom.NextSingle())*profile.Width);
            _runs[b.Id].FeedTime=feed;
            var head=channel.Bank[0];
            int mouth=_runs[b.Id].Mouth=VentSequence.ClosestMouth(v.Vents,head.U,head.V);
            foreach(var slot in _sequence.Beats[beat])
                if(slot.Mouth==mouth)_runs[b.Id].PressureAt=feed+slot.At-_waves.Beats[beat].Time;
            _runs[b.Id].First=i==0;
            _runs[b.Id].SetFrame(b.Goal,profile.Width);
        }
        _planned=-1;
    }
    private static Vector2 LocalToTile(Volcano v,Vector2 uv)=>LocalToTile(new Vector2(v.X,v.Y),uv);
    internal static Vector2 LocalToTile(Vector2 center,Vector2 uv)=>
        new(center.X+(uv.X+uv.Y)/60,center.Y+(uv.Y-uv.X)/60);
    private static Vector2 TileToLocal(Volcano v,Vector2 xy)=>
        new(30*(xy.X-v.X-xy.Y+v.Y),30*(xy.X-v.X+xy.Y-v.Y));

    private float FlowLifetime(Volcano source,float reach,Runoff run)
    {
        float remaining=Min(_waves.End,run.FeedTime+_waves.HeatWindow*_airState.Heat)-source.Age;
        // Both the damage sensor and the renderer read this local expiry time.
        // Late reroutes get a short hot interval without outliving the eruption.
        float life=Max(.01f,remaining-Min(_waves.EndCoolingLead*reach,Max(0,remaining-_waves.MinHot)));
        run.Field.Supply.RimCooling=Min(_airState.Rim,Max(0,life-_waves.MinHot));
        return life;
    }
    private void AdvancePioneer(VolcanoBody front,float dt)
    {
        var run=_runs[front.Id];
        var flow=run.Field;
        if(!run.Started){
            run.Started=true;
            if(run.First){
                Cue("current",run.FeedTime==0?.59f:.41f);
            }
        }
        // A short jet can end before the pioneer arrives. Propagate its pressure
        // from that pioneer's actual release, independent of the texture offset.
        float phase=_age-front.Born+run.PressureAt-.29f*run.Transport;
        float boost=_waves.BaseSpeed+_waves.Boost*_sequence.Power(run.Mouth,phase);
        front.Time+=(boost-1)*dt;dt*=boost;
        var from=front.Position;
        var channel=run.Channel;
        var bank=channel.Bank;
        while(run.Next<=channel.Foot && bank[run.Next].Eta<=front.Time && !flow.Supply.Empty)
        {
            int k=run.Next++;
            var p=bank[k];
            var prev=Local(bank[Math.Max(0,k-1)]);
            var dir=Local(p)-prev;
            if(dir.LengthSquared()>1e-7f)flow.Supply.GoalDirection=new(Vector2.Normalize(dir),0);
            flow.Supply.Time=p.Eta;
            run.MoveMaterial(p.Eta-run.Transport);
            var tile=LocalToTile(_active!,Local(p));
            float radius=Math.Clamp(p.Radius/42.4264f,.16f,1.16f);
            float reach=.4f*p.Distance/Max(1,bank[channel.Foot].Distance);
            float life=FlowLifetime(_active!,reach,run);
            _world.GenerateOverlay(new("LAVA",radius,life),tile.X,tile.Y,flow.Supply);
            HeatPath(run,p.U,p.Y,p.Radius,life);
            front.Position=p.Pos;front.Radius=p.Radius;front.Travel=p.Distance/42.4264f;
            _laid++;
        }
        if(run.Next<=channel.Foot || flow.Supply.Empty)
        {
            front.Velocity=(front.Position-from)/Max(.00001f,dt);
            front.Stopped=flow.Supply.Empty;
            if(front.Stopped)flow.Finished=true;
            return;
        }
        if(flow.Refresh(_world))
        {
            if(flow.Departed)
            {
                flow.Reconnect(_world);
                if(flow.Redirecting)_redirects++;
            }
            else if(flow.Bends>0)_turned++;
        }
        flow.Departed=true;
        AdvanceField(run,Min(dt,front.Time-bank[channel.Foot].Eta)*flow.Rules.PioneerSpeed,front);
        front.Velocity=(front.Position-from)/Max(.00001f,dt);
        front.Stopped=flow.Distance>=flow.Length || flow.Supply.Empty || front.Time>flow.Rules.PioneerLifetime;
        if(front.Stopped){flow.Finished=true;flow.Redirecting=false;}
    }
    private void AdvanceField(Runoff run,float stride,VolcanoBody? front)
    {
        var source=_active!;
        var flow=run.Field;
        var supply=flow.Supply;
        var bank=run.Channel.Bank;
        var foot=bank[run.Channel.Foot];
        while(stride>0 && flow.Distance<flow.Length && !supply.Empty)
        {
            float step=Min(Min(stride,flow.Rules.PioneerMaxStep),flow.Length-flow.Distance);
            var prev=flow.At(flow.Distance);
            flow.Distance=Min(flow.Length,flow.Distance+step);
            var pos=flow.At(flow.Distance);
            var d=pos-prev;stride-=step;
            if(d.LengthSquared()<1e-10f)continue;
            var uv=TileToLocal(source,pos);
            float h=SurfaceHeight(uv.X,uv.Y);
            var dir=Vector2.Normalize(new Vector2(d.X-d.Y,d.X+d.Y));
            supply.GoalDirection=new(dir,0);
            float progress=flow.Distance/Max(.001f,flow.Length);
            supply.Time=foot.Eta+flow.Distance/flow.Rules.PioneerSpeed;
            run.MoveMaterial(step/flow.Rules.PioneerSpeed);
            int sample=run.Channel.Foot+(int)((bank.Length-1-run.Channel.Foot)*progress);
            float radius=float.Lerp(foot.Radius,bank[sample].Radius*run.Width,SmoothPlume(flow.Distance/1.4f))/42.4264f;
            radius=Math.Clamp(radius*(1+.095f*Sin(flow.Distance*4.1f)),.2f,_waves.MaxRadius);
            if(front!=null)
            {
                front.Position=new(uv,h);front.Travel=foot.Distance/42.4264f+flow.Distance;
                front.Radius=radius*42.4264f;
            }
            float life=FlowLifetime(source,.4f+.6f*progress,run);
            _world.GenerateOverlay(new("LAVA",radius,life),pos.X,pos.Y,supply);
            HeatPath(run,uv.X,uv.Y*.5f-h*.8660254f,radius*42.4264f,life);
            TraceMelt(source.Id,prev,pos,supply.Time,radius,h,run);
            _laid++;
        }
    }
    private void UpdateFlowFields(float dt)
    {
        if(_age>=_waves.End)return;
        foreach(var run in _runs.Values)
        {
            var flow=run.Field;
            if(!flow.Finished || flow.Supply.Empty || _age>=run.FeedTime+_waves.HeatWindow*_airState.Heat)continue;
            if(flow.Refresh(_world))
            {
                flow.Reconnect(_world);
                if(flow.Redirecting)_redirects++;
            }
            if(!flow.Redirecting)continue;
            AdvanceField(run,dt*flow.Rules.PioneerSpeed,null);
            if(flow.Distance>=flow.Length || flow.Supply.Empty)flow.Redirecting=false;
        }
    }
    private void TestBuildings(int site)
    {
        if(_active!=null)return;
        var v=_world.Volcanoes[site];Plan(v);
        _testBuildings.RemoveAll(b=>b.IsDead);
        for(int i=0;i<_goals.Length;i+=2)
        {
            var channel=_channels[_lanes[i]];
            var a=LocalToTile(v,Local(channel.Bank[channel.Foot]));var b=LocalToTile(v,_goals[i]);
            if(_testBuildings.Exists(s=>Vector2.Distance(new(s.CenterX,s.CenterY),b)<9))continue;
            foreach(var def in new[]{i==2?BuildingCatalog.BarracksDef:BuildingCatalog.PowerPlantDef,
                BuildingCatalog.PowerPlantDef,BuildingCatalog.PillboxDef})
            {
                bool placed=false;
                for(float f=.43f;f<.98f;f+=.02f)
                {
                    var p=Vector2.Lerp(a,b,f);
                    int x=(int)Round(p.X-def.Width*.5f),y=(int)Round(p.Y-def.Height*.5f);
                    if(_world.Units.Any(u=>!u.IsDead && u.X>=x&&u.X<x+def.Width && u.Y>=y&&u.Y<y+def.Height))continue;
                    var s=_world.PlaceStructure(def.Type,Scenario.PlayerOwner,x,y,def.Width,def.Height,0);
                    if(s==null)continue;
                    _testBuildings.Add(s);placed=true;break;
                }
                if(placed)break;
            }
        }
    }
    private void OnBuildingHeat(Structure s)
    {
        if(_active==null)return;
        if(_singed.Add(s.Id))Cue("sizzle",.32f,.3f);
        if(!s.IsDead)return;
        _burnedBuildings++;
        ShakeScreen(s.CenterX,s.CenterY,3,.3f,1200,8,_active);
        Cue("impact",.37f,.12f);
    }
}
#endif
