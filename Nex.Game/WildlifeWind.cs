#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using V=System.Numerics.Vector2;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed partial class Wildlife
    {
        // 沿用动物群分区。只查询风眼附近和还未落地、熄灭的群，不依赖可见清单。
        private readonly HashSet<Pack> _windPacks=new();
        private readonly List<Pack> _quietPacks=new();
        private void GatherWindPacks(VortexField v)
        {
            var rule=v.HasForce && v.Profile is {Impact.Animals:true} p ? p.Impact : null;
            if (rule!=null)
            {
                float reach=Radius+Math.Max(rule.ForceRadius,rule.PanicRadius);
                int x0=Math.Max(0,(int)(v.Center.X-reach)/Cell),x1=Math.Min(_columns-1,(int)(v.Center.X+reach)/Cell);
                int y0=Math.Max(0,(int)(v.Center.Y-reach)/Cell),y1=Math.Min(_columns-1,(int)(v.Center.Y+reach)/Cell);
                for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
                {
                    var groups=_sectors[y*_columns+x];
                    if(groups==null)continue;
                    foreach(var g in groups)
                        if(g.Members.Count>0 && V.DistanceSquared(g.Home,v.Center)<=reach*reach)
                            _windPacks.Add(g);
                }
            }
        }
        internal void StepWind(VortexField first,float dt)
        {
            GatherWindPacks(first);
            if(_world.SecondVortex.HasForce)GatherWindPacks(_world.SecondVortex);
            if(_windPacks.Count==0)return;
            _quietPacks.Clear();
            foreach(var g in _windPacks)
            {
                bool panic=false,tracked=false;
                V panicOrigin=default;
                float panicDelay=0,panicRange=float.MaxValue;
                for(int k=g.Members.Count-1;k>=0;k--)
                {
                    var a=g.Members[k];
                    var v=a.Carried is {} old ? _world.VortexFor(old.Source):_world.VortexAt(a.Position);
                    var rule=v.HasForce && v.Profile is {Impact.Animals:true} p ? p.Impact:null;
                    float weight=rule!=null ? WeatherEvents.AnimalWeight(g.Kind.Atlas,rule,g.Kind.Type) : 1;
                    float distance=V.Distance(a.Position,v.Center);
                    float force=rule!=null?v.ForceAt(distance):0;
                    if(rule!=null && distance<rule.PanicRadius && distance<panicRange)
                    {
                        panic=true;panicOrigin=v.Center;panicRange=distance;panicDelay=rule.PanicInterval;
                    }
                    if(force>0 && rule!=null)
                    {
                        if(a.Carried==null && _world.MatchSeconds>=a.WindReady &&
                            VortexFlight.CanLift(v,distance,weight))
                        {
                            a.Slip=default;
                            a.Carried=new(v,a.Position,weight);
                            a.From=a.To=a.Position;
                            a.Due=a.Last=_clock;
                            Play(a,WildAct.Startle);
                        }
                    }
                    float burn=a.Heat.AdvanceLiving(v,force,dt,a.Carried);
                    if(burn>0)a.Body.TakeDamage(burn);
                    if(burn>0 && a.Heat.AshOnDeath && a.Body.IsDead)
                    {
                        Kill(g,k,true);
                        continue;
                    }
                    if(a.Carried is {} flight)
                    {
                        var wasFalling=flight.Falling;
                        bool landed=flight.Step(v,dt);
                        if (!wasFalling && flight.Falling)flight.LandAt(AnimalFooting(g,flight));
                        var pos=flight.Position;
                        if(v.OnMap(_world,pos))
                        {
                            V direction=pos-a.Position;
                            if(direction.LengthSquared()>.00001f)a.Facing=FacingOf(direction);
                            a.Position=a.From=a.To=pos;
                        }
                        if(landed || a.Body.IsDead)
                        {
                            a.Position=a.From=a.To=AnimalFooting(g,flight);
                            a.WindReady=_world.MatchSeconds+flight.Recovery;
                            if(landed && flight.Damage>0)a.Body.TakeDamage(flight.Damage);
                            a.Carried=null;
                            a.Last=a.Due=_clock;
                            Play(a,WildAct.Startle);
                        }
                    }
                    else if(force>0 || a.Slip.Moving)
                    {
                        var drift=a.Slip.Step(v,a.Position,dt,weight,force>0,WeatherEvents.WindLoad.AnimalDrift);
                        if(drift!=default)BlowAside(g,a,drift);
                    }
                    if(a.Body.IsDead)
                    {
                        Kill(g,k);
                        continue;
                    }
                    tracked|=a.Carried!=null || a.Heat.Active || a.Slip.Moving;
                }
                if(panic && g.Members.Count>0 && g.WindAlert<=_world.MatchSeconds)
                {
                    Flee(g,panicOrigin,true);
                    g.WindAlert=_world.MatchSeconds+panicDelay;
                }
                if(!tracked && !panic)_quietPacks.Add(g);
            }
            foreach(var g in _quietPacks)_windPacks.Remove(g);
        }

        // 保持正在插值的步态与当前位置同步，避免下一次动物更新把受风位移拉回。
        private void BlowAside(Pack g,Animal a,V by)
        {
            V next=a.Position+by;
            if(!Step(a.Position,next,g))
            {
                a.Slip=default;
                return;
            }
            a.Position=next;
            if(Step(next,a.To+by,g))
            {
                a.From+=by;
                a.To+=by;
            }
            else
            {
                a.From=a.To=next;
                a.Due=a.Last=_clock;
            }
        }

        private V AnimalFooting(Pack g,VortexFlight f)
        {
            bool Valid(V q)=>V.DistanceSquared(q,g.Home)<Radius*Radius && Land(q,g.Kind) &&
                !_world.HasVehicleAt((int)q.X,(int)q.Y);
            var near=f.Falling ? f.Target : f.Position;
            if(Valid(near))return near;
            for(int j=1;j<=64;j++)
            {
                var t=V.Lerp(near,f.Start,j/64f);
                if(Valid(t))return t;
            }
            return f.Start;
        }
    }
}
#endif
