#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 风柱经过后留在原坐标上的痕迹。只记走过的距离，风向变化不会重绘以前的轨迹。
    private readonly record struct WindTrace(WeatherType Kind,V Point,float Power,float Spin,
        float Start,float Life,int Seed);
    private readonly List<WindTrace> _windTraces=new(96);
    private int _traceGeneration,_traceIndex;

    private void MarkWindTrail(VortexField v,float now)
    {
        for(int i=_windTraces.Count-1;i>=0;i--)
            if(now-_windTraces[i].Start>=_windTraces[i].Life)_windTraces.RemoveAt(i);
        if(!v.HasForce || v.Profile is not {Impact.TrailSeconds:>0} p) return;
        if(_traceGeneration==v.Generation && _windTraces.Count!=0 &&
            V.DistanceSquared(_windTraces[^1].Point,v.Center)<.33f*.33f)
        {
            // 原地停留时刷新最后一段，避免叠加大量相同的印记。
            var last=_windTraces[^1];
            _windTraces[^1]=last with { Start=now, Power=Max(v.Strength,last.Power) };
            return;
        }
        _traceGeneration=v.Generation;
        if(_windTraces.Count>=96)_windTraces.RemoveAt(0);
        _windTraces.Add(new(v.Type,v.Center,v.Strength,v.Spin*Tau,now,p.Impact.TrailSeconds,++_traceIndex));
    }

    private void DrawWindTrail()
    {
        if(_windTraces.Count==0)return;
        float z=Zoom,now=_world.MatchSeconds;
        int detail=GraphicsQuality.Active.WindTrailDetail;
        foreach(var mark in _windTraces)
        {
            V point=mark.Point;
            bool water=mark.Kind==WeatherType.Waterspout;
            bool fire=mark.Kind==WeatherType.FireWhirl;
            bool sand=mark.Kind==WeatherType.DustDevil;
            if(!Visible(point,water))continue;
            var origin=TileToScreen(point.X,point.Y);
            float x=origin.X+30*z,y=origin.Y-GroundLift(point.X,point.Y);
            if(x< -104*z || y< -80*z || x>Width+104*z || y>Height+92*z)continue;
            float age=now-mark.Start,t=age/mark.Life;
            float a=mark.Power*VortexField.Ease((1-t)*1.37f);
            float r=(water?41+39*t : fire?33 : sand?23 : 37)*(.81f+.31f*Hash01(mark.Seed,53));
            // 中心的湿暗水面、松动的表土或炭化地面在前景下方，前景物体自然遮挡。
            Renderer.FillGlow(x,y,r*z,r*.48f*z,water?.035f:sand?.53f:.075f,
                water?.23f:sand?.32f:.051f,water?.25f:sand?.119f:.036f,
                a*(fire?.72f:water?.14f:sand?.11f:.23f),14);
            for(int k=0;k<detail;k++)
            {
                float grain=Hash01(mark.Seed,k+15),q=Hash01(k+13,mark.Seed);
                float angle=mark.Spin+2.4f*k+q+(water?1.05f*t:0);
                var (s,c)=SinCos(angle);
                float radius=r*(water?.55f+.41f*q:.14f+grain*.79f);
                V at=point+VortexField.Tiles(new(c*radius,s*radius));
                if(!Visible(at,water))continue;
                var screen=TileToScreen(at.X,at.Y);
                float sx=screen.X+30*z,sy=screen.Y-GroundLift(at.X,at.Y);
                float w=z*(2.5f+grain*8.5f);
                if(water)
                {
                    float glint=a*(.56f+.34f*Sin(age*3+11*k+mark.Spin));
                    Renderer.FillGlow(sx,sy,w*1.62f,w*.54f,.57f,.86f,.87f,glint*.29f,9);
                    Renderer.DrawLine(sx,sy,sx-s*w*1.32f,sy+c*w*.66f,Max(.6f,z*.78f),
                        .76f,.94f,.95f,.61f*glint);
                }
                else if(fire)
                {
                    Renderer.FillGlow(sx,sy,w*1.9f,w,.045f,.029f,.024f,.52f*a,9);
                    float heat=Max(0,1-age/(2.2f+grain*4.3f));
                    if(heat>0)
                    {
                        float glow=a*heat*(.77f+.23f*Sin(now*9+17*k));
                        Renderer.FillGlow(sx,sy,w*.91f,w*.54f,.97f,.17f,.014f,.52f*glow,8);
                        Renderer.DrawLine(sx,sy,sx-s*w*.45f,sy+c*w*.22f,Max(.73f,z*.87f),
                            1,.36f+grain*.35f,.027f,glow);
                    }
                }
                else
                {
                    float shade=grain>.55f ? .67f : .16f;
                    float contrast=(sand?.29f:.42f)*a;
                    Renderer.FillGlow(sx,sy,w,w*.58f,shade,shade*.75f,shade*.43f,contrast,8);
                    Renderer.DrawLine(sx,sy,sx-s*w,sy+c*w*.5f,Max(.63f,z*1.12f),
                        shade,shade*.74f,shade*.43f,contrast);
                }
            }
        }
        bool Visible(V at,bool water) => _world.Vortex.Suitable(_world,at,water) &&
            (_weatherLab || _world.Fog.StateAt((int)at.X,(int)at.Y)==FogState.Visible);
    }
}
#endif
