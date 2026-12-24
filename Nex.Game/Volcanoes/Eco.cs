#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using static System.MathF;
using V=System.Numerics.Vector2;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private sealed class Prop
    {
        internal int Key;
        internal float U,V,HitAt=-100;
        internal bool Tree,Ground,Ignited;
    }
    private readonly List<Prop> _affected=new();
    private int _treesLost,_rocksLost,_coverLost,_panics,_wildLoss,_heatLoss;
    private sealed partial class Wildlife
    {
        private readonly HashSet<int> _trialZones=new();
        private readonly List<Pack> _hazardPacks=new();
        internal void TrialHerd(int site)
        {
            if(!_trialZones.Add(site))return;
            string kind=RangeZone(site) switch {2=>"Reindeer",0=>"BactrianCamel",_=>"SikaStag"};
            var sample=_packs.Find(g=>g.Kind.Atlas==kind);
            if(sample==null)return;
            foreach(var loc in new[]{(-410,753),(210,804),(555,571)})
            {
                var (x,y)=AtFoot(site,loc.Item1,loc.Item2);
                V origin=new(x,y);
                Pack? herd=null;
                for(int j=0;j<55;j++)
                {
                    float a=j*2.39996f;
                    V p=origin+new V(Cos(a),Sin(a))*(.52f*Sqrt(j));
                    if(!Land(p,sample.Kind) || _world.HasVehicleAt((int)p.X,(int)p.Y))continue;
                    if(herd==null)
                    {
                        herd=new Pack(sample.Kind,p,sample.Close,sample.Far);
                        _packs.Add(herd);
                        (_sectors[(int)p.Y/Cell*_columns+(int)p.X/Cell]??=new()).Add(herd);
                    }
                    if(herd.Members.Exists(a=>V.DistanceSquared(a.Position,p)<1.4f))continue;
                    Join(herd,p);herd.Capacity=herd.Members.Count;
                    if(herd.Capacity>=Min(4,herd.Kind.Group))break;
                }
            }
        }
        internal void FindNearby(int site)
        {
            _hazardPacks.Clear();
            var (x,y)=LabRanges.Center(site);
            foreach(var g in _packs)
                if(V.DistanceSquared(g.Home,new V(x,y))<38*38)_hazardPacks.Add(g);
        }
        internal void React(int site,Channel[] streams,float u,float v,float radius)
        {
            bool impact=radius>0;
            var (cx,cy)=LabRanges.Center(site);
            foreach(var g in _hazardPacks)
            {
                if(g.Members.Count==0)continue;
                V? danger=null;
                float nearest=float.MaxValue;
                for(int k=g.Members.Count-1;k>=0;k--)
                {
                    var pos=g.Members[k].Position;
                    float x=(pos.X-cx-pos.Y+cy)*30,y=(pos.X-cx+pos.Y-cy)*30;
                    bool killed=false;
                    if(impact)
                    {
                        float d=SquareE(x-u)+SquareE(y-v);
                        killed=d<SquareE(radius*.71f);
                        if(d<nearest&&d<SquareE(radius+185))
                        {
                            var at=AtFoot(site,u,v);danger=new V(at.X,at.Y);nearest=d;
                        }
                    }
                    else if(_game._world.MoltenAt(pos.X,pos.Y,.09f))killed=true;
                    else foreach(var c in _game._active!.Fronts)
                    {
                        if(!c.Started)continue;
                        var q=c.Position;
                        float d=SquareE(x-q.X)+SquareE(y-q.Y);
                        if(d<nearest && d<152*152)
                        {
                            var at=AtFoot(site,q.X,q.Y);danger=new V(at.X,at.Y);nearest=d;
                        }
                    }
                    if(killed){Kill(g,k);_game._wildLoss++;if(!impact)_game._heatLoss++;}
                }
                if(danger is {} point && g.Members.Count>0 && g.BlastCooldown<=_clock)
                {
                    Flee(g,point,impact);g.BlastCooldown=_clock+.66f;
                    _game._panics++;
                }
            }
        }
    }
    private void PrepareEco(int site)
    {
        _affected.Clear();_wildlife?.FindNearby(site);
        _panics=_wildLoss=_heatLoss=_treesLost=_rocksLost=_coverLost=0;
        var (x,y)=LabRanges.Center(site);
        foreach(var obj in _decorations)
        {
            int tx=obj.CellX,ty=obj.CellY;
            if(Abs(tx-x)>30 || Abs(ty-y)>30 || !IsDecorationAlive(obj))continue;
            _affected.Add(new Prop{Key=ty*_world.Width+tx,Tree=IsTreeSprite(obj.Sprite),
                Ground=obj.Sprite.IsGroundCover,U=30*(tx-x-ty+y),V=30*(tx-x+ty-y+.6f)});
        }
    }
    private void DamageProp(Prop p,bool heat)
    {
        if(p.HitAt>0)return;
        p.HitAt=_age;
        p.Ignited=heat;
        int x=p.Key%_world.Width,y=p.Key/_world.Width;
        if(!p.Ground && _world.TerrainAt(x,y)!=TerrainType.Decoration)return;
        _scorched.Add(p.Key);
        if(!p.Ground)_world.ClearDecoration(x,y);
        if(p.Tree){_treesLost++;Cue("snap",.34f,.47f,p.U);}
        else if(p.Ground)_coverLost++;else _rocksLost++;
        if(heat)Cue("sizzle",.29f,.87f,p.U);
        AddExplosionScorch(x+.3f,y+.3f,p.Tree?1.6f:.65f);
    }
    private void StrikeEnvironment(float u,float v,float r)
    {
        _wildlife?.React(_eventSite,_channels,u,v,r);
        foreach(var p in _affected)
            if(p.HitAt<0 && SquareE(p.U-u)+SquareE(p.V-v)<SquareE(r*(p.Ground?.96f:.77f)))DamageProp(p,false);
    }
    private void BurnEnvironment()
    {
        _wildlife?.React(_eventSite,_channels,0,0,0);
        foreach(var p in _affected)
            if(p.HitAt<0)
            {
                var (x,y)=AtFoot(_eventSite,p.U,p.V);
                if(_world.MoltenAt(x,y,p.Tree?.26f:.12f))DamageProp(p,true);
            }
    }
    private void DrawBreaks(float x,float y,float z)
    {
        foreach(var p in _affected)
        {
            float t=_age-p.HitAt;if(t<0||t>3.7f)continue;
            float u=x+p.U*z,v=y+(.5f*p.V-SurfaceHeight(p.U,p.V)*.866f)*z;
            if(p.Tree)
            {
                float a=SmoothPlume(t*1.55f)*1.47f*(p.U<0?-1:1);
                float h=44*z*Max(0,1-.38f*t);
                Renderer.DrawLine(u,v,u+Sin(a)*h,v-Cos(a)*h,4*z,.21f,.113f,.059f,Max(0,1-t*.29f));
            }
            if(p.Ignited && (p.Tree||p.Ground))
            {
                float opacity=SmoothPlume((3.5f-t)*.65f);
                for(int j=0;j<15;j++)
                {
                    float k=(t*1.72f+HashE(j))%1;
                    float dx=Sin(j*4.1f+k*4)*11*z,dy=-k*(p.Tree?53:25)*z;
                    Renderer.FillGlow(u+dx,v+dy,11*z,19*z,1,.25f+.39f*(1-k),.025f,(1-k)*opacity);
                }
                DustPuff(u,v-18*z,24*z,t*.49f,opacity*.48f,p.Key,10);
            }
            for(int j=0;j<10;j++)
            {
                float k=t/(.4f+HashE(p.Key+j)*.42f);if(k>=1)continue;
                float d=HashE(j+p.Key+65)*Tau;
                float sx=u+Cos(d)*k*64*z,sy=v+Sin(d)*k*28*z-144*k*(1-k)*z;
                if(p.Tree||p.Ground)Renderer.DrawLine(sx,sy,sx+Sin(11*k+j)*6*z,sy+Cos(11*k+j)*6*z,1.9f*z,.26f,.13f,.07f,1-k*k);
                else Clast(sx,sy,4*z,k*4,j,1-k*k);
            }
        }
    }
}
#endif
