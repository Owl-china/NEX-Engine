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
        internal int Next;
        internal float Transport;
        internal void MoveMaterial(float delta)
        {
            // Advance only for distance actually covered. Reconnecting to a new
            // field can move the path cursor upstream but never reverses the melt.
            Transport+=Max(0,delta);
            Channel.Transport=Max(Channel.Transport,Transport);
        }
        private readonly Vector2 _root=Local(channel.Bank[channel.Foot]);
        private readonly Vector2 _original=Local(channel.Bank[^1])-Local(channel.Bank[channel.Foot]);
        private Vector2 _along,_across,_mapAlong,_mapAcross;
        internal void SetFrame(Vector2 goal)
        {
            var axis=goal-_root;
            _along=Vector2.Normalize(axis);
            _across=new(-_along.Y,_along.X);
            _mapAlong=_original/axis.Length();
            _mapAcross=new Vector2(-_mapAlong.Y,_mapAlong.X)/Sqrt(_mapAlong.Length());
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
    private void Plan(Volcano v)
    {
        if(_planned==v.Id && _goals.Length==v.FrontCount)return;
        LoadChannels(v.Id);
        _planned=v.Id;_goals=new Vector2[v.FrontCount];
        _guides=new Vector2[v.FrontCount][];_lanes=new int[v.FrontCount];
        int longest=_ventRandom.Next(_goals.Length);
        for(int i=0;i<_goals.Length;i++)
        {
            // Every outlet keeps the same V2 bank across eruptions. A second
            // pioneer in that bank cannot leave it until the relief falls to 16.
            int lane=_lanes[i]=i%_channels.Length;
            var c=_channels[lane];
            var root=Local(c.Bank[c.Foot]);
            var delta=Local(c.Bank[^1])-root;
            int branches=1+(_goals.Length-1-lane)/_channels.Length;
            float spread=branches==1?0:(i/_channels.Length/(float)(branches-1)-.5f)*.89f;
            float heading=Atan2(delta.Y,delta.X)+spread+.24f*(v.Route-1);
            float rank=_goals.Length==1?_ventRandom.NextSingle():
                ((i+_goals.Length-longest)%_goals.Length)/(float)(_goals.Length-1);
            float reach=Min(612,delta.Length()*(1.17f-.68f*rank+.11f*_ventRandom.NextSingle()));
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
    private void LaunchPioneers(Volcano v)
    {
        Plan(v);_turned=_laid=_burnedBuildings=0;_singed.Clear();_fields.Clear();_runs.Clear();_redirects=0;
        for(int i=0;i<_goals.Length;i++)
        {
            var channel=_channels[_lanes[i]];
            var b=v.EmitLavaFront(channel.Bank[0].Pos,_goals[i],Warning+FlowStart+.13f*i);
            var field=_fields[b.Id]=new LavaFlowField(LocalToTile(v,Local(channel.Bank[channel.Foot])),
                LocalToTile(v,b.Goal),i%2==0?-1:1,b.Supply,_guides[i]);
            _runs[b.Id]=new Runoff(channel,field,.81f+.29f*_ventRandom.NextSingle());
            _runs[b.Id].SetFrame(b.Goal);
        }
        _planned=-1;
    }
    private static Vector2 LocalToTile(Volcano v,Vector2 uv)=>
        new(v.X+(uv.X+uv.Y)/60,v.Y+(uv.Y-uv.X)/60);
    private static Vector2 TileToLocal(Volcano v,Vector2 xy)=>
        new(30*(xy.X-v.X-xy.Y+v.Y),30*(xy.X-v.X+xy.Y-v.Y));

    private static float FlowLifetime(Volcano source,float reach)
    {
        float remaining=Volcano.FinishAt-source.Age;
        if(source.Id!=BrightVent)return Max(.01f,remaining);
        // Both the damage sensor and the renderer read this local expiry time.
        // Late reroutes get a short hot interval without outliving the eruption.
        return Max(.01f,remaining-Min(3.65f*reach,Max(0,remaining-1.7f)));
    }
    private void AdvancePioneer(VolcanoBody front,float dt)
    {
        var run=_runs[front.Id];
        var flow=run.Field;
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
            _world.GenerateOverlay(new("LAVA",radius,FlowLifetime(_active!,reach)),tile.X,tile.Y,flow.Supply);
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
        AdvanceField(run,Min(dt,front.Time-bank[channel.Foot].Eta)*3.6f,front);
        front.Velocity=(front.Position-from)/Max(.00001f,dt);
        front.Stopped=flow.Distance>=flow.Length || flow.Supply.Empty || front.Time>11.5f;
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
            float step=Min(Min(stride,.071f),flow.Length-flow.Distance);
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
            supply.Time=foot.Eta+flow.Distance/3.6f;
            run.MoveMaterial(step/3.6f);
            int sample=run.Channel.Foot+(int)((bank.Length-1-run.Channel.Foot)*progress);
            float radius=float.Lerp(foot.Radius,bank[sample].Radius*run.Width,SmoothPlume(flow.Distance/1.4f))/42.4264f;
            radius=Math.Clamp(radius*(1+.095f*Sin(flow.Distance*4.1f)),.2f,1.16f);
            if(front!=null)
            {
                front.Position=new(uv,h);front.Travel=foot.Distance/42.4264f+flow.Distance;
                front.Radius=radius*42.4264f;
            }
            _world.GenerateOverlay(new("LAVA",radius,FlowLifetime(source,.4f+.6f*progress)),pos.X,pos.Y,supply);
            TraceMelt(source.Id,prev,pos,supply.Time,radius,h,flow.Guided || source.Id==BrightVent?run:null);
            _laid++;
        }
    }
    private void UpdateFlowFields(float dt)
    {
        if(_age>=Volcano.FinishAt)return;
        foreach(var run in _runs.Values)
        {
            var flow=run.Field;
            if(!flow.Finished || flow.Supply.Empty)continue;
            if(flow.Refresh(_world))
            {
                flow.Reconnect(_world);
                if(flow.Redirecting)_redirects++;
            }
            if(!flow.Redirecting)continue;
            AdvanceField(run,dt*3.6f,null);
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
