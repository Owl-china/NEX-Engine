#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private const int FirstWindContact=-3000000;
    private sealed class WindRemnant(VortexImpact hit,float at,VortexTuning rule)
    {
        internal readonly VortexImpact Hit=hit;
        internal readonly float Start=at;
        internal readonly VortexTuning Rule=rule;
        internal readonly bool Ash=hit.Kind==VortexContact.Ash ||
            (hit.Kind is VortexContact.Tree or VortexContact.Cover && rule.BurnToAsh);
        internal V Screen,Flow,Track;
        internal PlantShape? Shape;
        internal Windfall? Fall;
        internal int Generation;
        internal float Spin,Life,Fade=.32f;
        internal PlantFlight? Air;
    }
    private readonly List<WindRemnant> _windRemnants=new(64);
    private readonly Dictionary<DecorationSprite,PlantShape> _windShapes=new();

    private void IndexWindPlants()
    {
        _windShapes.Clear();
        _windRemnants.Clear();
        _windTraces.Clear();
        _traceIndex=0;
        for (int i=0;i<_decorations.Count;i++)
        {
            var d=_decorations[i];
            if(d.Sprite.IsGroundCover)
            {
                if(d.Sprite.WindLoose || d.Sprite.Sways) _world.RegisterWindPlant(d.CellX,d.CellY,i,false);
            }
            else if(IsTreeSprite(d.Sprite) || d.Sprite.Sways) _world.RegisterWindPlant(d.CellX,d.CellY,i,true);
        }
    }

    private void StepWindScene(float dt)
    {
        float now=_world.MatchSeconds;
        MarkWindTrail(_world.Vortex,now);
        if(_world.SecondVortex.Active)MarkWindTrail(_world.SecondVortex,now);
        for(int i=_windRemnants.Count-1;i>=0;i--)
        {
            var a=_windRemnants[i];
            var field=_world.VortexFor(a.Hit.Source);
            if(a.Air is {} air)
            {
                if(air.Step(field,dt))_windRemnants.RemoveAt(i);
                continue;
            }
            if(a.Fall is { Still:false } tree)
            {
                float distance=V.Distance(a.Hit.Point,field.Center);
                bool same=a.Hit.Source==field.Type && a.Generation==field.Generation;
                float force=same ? field.ForceAt(distance) : 0;
                float load=a.Rule.LiftWeight*WeatherEvents.TreeFall.TreeLoad;
                float lift=same && VortexFlight.CanLift(field,distance,load,out float up) ? up : 0;
                tree.Step(dt,force,lift);
                if(tree.PullAt>=0)
                    a.Air=new(field,a.Hit.Point,true);
                else if(tree.Still)
                    RestPlant(a,now-a.Start);
            }
            if(now-a.Start>=a.Life)_windRemnants.RemoveAt(i);
        }
        _wildlife?.StepWind(_world.Vortex,dt);
        foreach(var hit in _world.VortexImpacts)AddWindContact(hit,now);
    }

    private static void RestPlant(WindRemnant a,float elapsed)
    {
        a.Fade=WeatherEvents.TreeFall.FadeSeconds;
        a.Life=elapsed+WeatherEvents.TreeFall.RestSeconds+a.Fade;
    }

    private void AddWindContact(VortexImpact hit,float now)
    {
        // 空中卷吸和甩出没有地面撞击。真正的坠毁由飞行器系统绘制一次。
        if(hit.Kind==VortexContact.Eject || hit.Kind==VortexContact.Lift && hit.Height>0)return;
        if(WeatherEvents.Find(hit.Source) is not {Impact:var rule})return;
        var a=new WindRemnant(hit,now,rule);
        var field=_world.VortexFor(hit.Source);
        a.Generation=field.Generation;
        a.Life=.82f;
        a.Flow=field.Heading;
        a.Spin=field.Handedness;
        if(hit.Landing!=VortexLanding.None)
        {
            // 抛起的尘土留在第一次触地的地方，不跟随回正或开走的车辆。
            a.Track.Y=TileHeight*.5f;
            if(FindUnit(hit.Object) is {} unit)
                a.Track+=WindGroundOffset(unit,unit.RenderVortexPose(1));
        }
        if(hit.Kind is VortexContact.Tree or VortexContact.Cover)
        {
            if((uint)hit.Object>=(uint)_decorations.Count)return;
            var sprite=_decorations[hit.Object].Sprite;
            var shape=a.Shape=ShapeOf(sprite);
            bool timber=hit.Kind==VortexContact.Tree && shape.Timber;
            if((!timber || a.Ash) && field.HasForce && rule.LiftHeight>0 && rule.LiftWeight>0)
                a.Air=new(field,hit.Point,timber);
            else if(timber && !a.Ash)
            {
                var flow=field.GroundFlow(hit.Point,1);
                V dir=new(flow.X-flow.Y,flow.X+flow.Y);
                if(dir.LengthSquared()<.0001f)dir=field.Heading;
                a.Flow=dir.LengthSquared()<.0001f ? V.UnitX : V.Normalize(dir);
                float length=shape.Length;
                float rise=0;
                V tip=VortexField.Tiles(a.Flow*length);
                V p=hit.Point;
                float baseLevel=GroundLevel(p.X,p.Y);
                for(int i=1;i<=5;i++)
                {
                    float part=i*.2f;
                    V q=p+tip*part;
                    if(!field.OnMap(_world,q))break;
                    float support=(GroundLevel(q.X,q.Y)-baseLevel)*TileHeight*.5f/part;
                    rise=i==1 ? support : Max(rise,support);
                }
                float crown=Min(.23f*length,.19f*shape.Width);
                a.Fall=new(a.Flow,length,rise+crown,field.ForceAt(V.Distance(p,field.Center)),rule);
                a.Life=float.PositiveInfinity;
            }
        }
        if(a.Ash)
        {
            a.Life=rule.AshSeconds+(hit.Height>0 ? 0 : rule.AshMarkSeconds);
            a.Fade=Min(2,a.Life);
        }
        if((a.Ash && hit.Height<=0 && a.Air==null) || hit.Kind==VortexContact.Burn)
        {
            if(_world.TerrainAt((int)hit.Point.X,(int)hit.Point.Y)!=TerrainType.Water &&
                (_weatherLab || _world.Fog.StateAt((int)hit.Point.X,(int)hit.Point.Y)==FogState.Visible))
                AddExplosionScorch(hit.Point.X,hit.Point.Y,hit.Kind==VortexContact.Tree ? 1.2f : hit.Kind==VortexContact.Burn ? 1 : .45f);
            if(!a.Ash)
            {
                if(hit.Life<=0 || hit.Power<=0)return;
                a.Life=a.Fade=hit.Life;
            }
        }
        if(_windRemnants.Count>=192)_windRemnants.RemoveAt(0);
        _windRemnants.Add(a);
    }

    // 以装饰实例的实际锚点接续原树，包含植被格内的抖动、坡面与图集留白。
    private void QueueWindContacts()
    {
        float z=Zoom;
        var (left,top,_)=DecorationOrigin();
        for(int i=0;i<_windRemnants.Count;i++)
        {
            var a=_windRemnants[i];
            V p=a.Air?.Flight.Position??a.Hit.Point;
            if(!_world.Vortex.OnMap(_world,p))continue;
            if(!_weatherLab && _world.Fog.StateAt((int)p.X,(int)p.Y)!=FogState.Visible)continue;
            if(a.Shape is {} shape)
            {
                var d=_decorations[a.Hit.Object];
                a.Screen=new(left+(d.X+shape.Root.X)*z,top+(d.Y+shape.Root.Y)*z);
                if(a.Air is {} air)
                {
                    V shift=p-a.Hit.Point;
                    a.Screen+=z*new V(30*(shift.X-shift.Y),15*(shift.X+shift.Y-
                        GroundLevel(p.X,p.Y)+GroundLevel(a.Hit.Point.X,a.Hit.Point.Y)));
                }
            }
            else
            {
                var q=TileToScreen(p.X,p.Y);
                a.Screen=new V(q.X+30*z,q.Y-GroundLift(p.X,p.Y))+a.Track*z;
            }
            float x=a.Screen.X,y=a.Screen.Y;
            float h=a.Air?.Flight.Height??a.Hit.Height;
            if(x< -210*z || y< -155*z || x>Width+210*z || y>Height+z*(290+h))continue;
            float age=_world.MatchSeconds-a.Start;
            float fade=VortexField.Ease((a.Life-age)/a.Fade);
            if(a.Shape is {Timber:true} roots)
            {
                var d=_decorations[a.Hit.Object];
                float groundAlpha=a.Air is {} up ? up.Alpha : fade;
                DrawRootPlate(d.Sprite,roots,left+d.X*z,top+d.Y*z,z,groundAlpha);
            }
            if(a.Air is {} airborne)
            {
                float radius=Min(32,a.Shape!.Width*.45f)*z;
                Renderer.FillGlow(x,y,radius,radius*.4f,.06f,.041f,.022f,.42f*airborne.Alpha/(1+h*.09f),12);
            }
            else if(a.Ash)
            {
                if(h<=0)DrawAshBed(a,age,fade);
            }
            else if(a.Fall is {} tree)
            {
                DrawPlantContact(a,alpha:fade);
                p+=VortexField.Tiles(tree.Ground*.5f);
            }
            _drawOrder.Add(SceneItem.Point(p.X,p.Y,FirstWindContact-i,h/TileHeight));
        }
        // 同一帧中把通用人物排在接触特效的索引之后，按实际世界坐标参与前后遮挡。
        float f=_battleClock.Fraction;
        for(int i=0;i<_world.WindLosses.Count;i++)
        {
            var loss=_world.WindLosses[i];
            var p=loss.RenderPosition(f);
            if(!_world.Vortex.OnMap(_world,p))continue;
            if(!_weatherLab && _world.Fog.StateAt((int)p.X,(int)p.Y)!=FogState.Visible)continue;
            _drawOrder.Add(SceneItem.Point(p.X,p.Y,FirstWindContact-_windRemnants.Count-i,loss.RenderHeight(f)/TileHeight));
        }
    }

    private void DrawWindContact(int index)
    {
        if(index>=_windRemnants.Count)
        {
            DrawLostSoldier(_world.WindLosses[index-_windRemnants.Count]);
            return;
        }
        var a=_windRemnants[index];
        var hit=a.Hit;
        float age=_world.MatchSeconds-a.Start;
        float alpha=VortexField.Ease((a.Life-age)/a.Fade);
        if(a.Air is {} air)DrawCarriedPlant(a,air);
        else if(a.Ash)DrawWindAsh(a,a.Screen-new V(0,hit.Height*Zoom),age/a.Rule.AshSeconds,1);
        else if(a.Shape!=null)DrawWindPlant(a,age,alpha);
        else if(hit.Kind==VortexContact.Burn)
            DrawWindFire(a.Screen.X,a.Screen.Y-Zoom*hit.Height,Zoom*1.4f,alpha*hit.Power,hit.Object);
        else if(hit.Landing!=VortexLanding.None)DrawTankLanding(a,age);
        else DrawWindPuff(a.Screen.X,a.Screen.Y,age,hit.Object,hit.Source==WeatherType.Waterspout);
    }


    private void DrawTankLanding(WindRemnant a,float age)
    {
        float t=Math.Clamp(age/a.Life,0,1),z=Zoom,fade=(1-t)*(1-t);
        int count=6+GraphicsQuality.Active.ParticleCount(19);
        float spread=Sqrt(t);
        for(int i=0;i<count;i++)
        {
            var (s,c)=SinCos(a.Hit.Object*.425f+i*2.4f);
            float v=.5f+.5f*Sin(i*18.4f+a.Hit.Object);
            float radius=z*(7+(20+v*32)*spread);
            float x=a.Screen.X+c*radius+a.Flow.X*15*z*t,y=a.Screen.Y+s*radius*.46f;
            float w=z*(3+3*v+11*t),lift=(3+6*v)*z*4*t*(1-t);
            Renderer.FillGlow(x,y-lift,1.65f*w,w*.75f,.51f,.43f,.32f,.48f*fade);
            // 独立土粒先于浮尘落下，落点始终位于地表。
            float arc=t*(2.6f+v);
            if(arc>=1)continue;
            float size=Max(1,z*(.44f+.6f*v));
            Renderer.Fill(x,y-4*arc*(1-arc)*(5+6*v)*z,size,size*.7f,.27f,.21f,.13f,.85f*(1-arc));
        }
    }

    private void DrawWindPuff(float x,float y,float age,int seed,bool water)
    {
        if(age<0 || age>=.82f)return;
        float t=age/.82f,z=Zoom,fade=(1-t)*(1-t);
        int count=6+GraphicsQuality.Active.ParticleCount(19);
        for (int i=0;i<count;i++)
        {
            float a=seed*.425f+i*2.4f;
            var (s,c)=SinCos(a);
            float r=z*(5+(26+15*Sin(i*18.4f))*Sqrt(t)),w=z*(5+10*t);
            float lift=(water?28:12)*z*4*t*(1-t);
            Renderer.FillGlow(x+c*r,y+s*r*.48f-lift,w*1.5f,w,water?.78f:.46f,water?.9f:.36f,
                water?1:.238f,.48f*fade);
        }
    }

    private void DrawWindFire(float x,float y,float z,float heat,int seed)
    {
        if (heat<=.002f||z<=0)return;
        float t=_elapsed,phase=seed*.741f,z0=z;
        z*=.34f+.66f*heat;
        var wind=_weatherOverlay.WindVelocity;
        float flicker=.82f+.13f*Sin(19*t+phase)+.06f*Cos(31*t-phase);
        Renderer.FillGlow(x,y,46*z,19*z,1,.33f,.035f,.51f*heat*flicker);
        int count=7+GraphicsQuality.Active.ParticleCount(16);
        for(int i=0;i<count;i++)
        {
            float q=t*(.72f+.22f*Sin(i*54.2f)) + .618f*i+phase;
            float age=q-Floor(q);
            float dx=z*(Sin(phase+i*83.1f)*11*(1-age)+wind.X*age*22+Sin(11*t+i)*2.6f);
            float dy=z*(age*(25+11*Sin(i*71.3f)) - wind.Y*age*4);
            float life=(1-age)*heat;
            if(i%3==0)
            {
                float size=(10+age*14)*z0;
                Renderer.FillGlow(x+dx*1.7f,y-dy-15*z0-17*z0*age,size,size*.93f,.095f,.075f,.06f,life*.42f);
            }
            float width=(3+5*life)*z;
            Renderer.FillGlow(x+dx,y-dy,width,width*1.86f,1,.21f+.54f*life,.039f,.99f*life);
            if(i%4==0)
                Renderer.FillGlow(x+dx*1.3f,y-dy*1.72f,1.45f*z,2.4f*z,1,.68f,.21f,life);
        }
    }
}
#endif
