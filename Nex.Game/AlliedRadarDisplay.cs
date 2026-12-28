#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

public sealed partial class Ra2Game
{
    private AlliedRadarSignal _signal=new();
    private bool UseAlliedSignal=>FlightUI&&AlliedRadarRules.Active.Enabled;
    private bool ReserveRadar=>UseAlliedSignal&&_signal.Feed==RadarFeed.Reserve;
    private int _lastRadarSample=-1;
    private readonly record struct RadarEcho(float X,float Y,float W,float H,float R,float G,float B,float Alpha);
    // Populated only after the regular fog, stealth and onboard checks in DrawMinimap.
    private readonly List<RadarEcho> _signalContacts=new();
    private void ResetAlliedSignal()
    {
        _signal=new();
        _signalContacts.Clear();
        _lastRadarSample=-1;
    }

    private void SampleAlliedSignal(float dt)
    {
        var grid=_powerMeter.Grid;
        _signal.Update(AlliedRadarRules.Active,dt,_radarPower,_sidebarRadarFrames.Length,
            grid.Powered,grid.Production,grid.Load,_world.Weather,_avJammed);
        _scopeReady=_signal.Online;
        if(!ReserveRadar)_lastRadarSample=-1;
        if(_scopeReady)return;
        if(_dxPress==PressKind.Radar)_dxPress=PressKind.Consumed;
        _scopeGrab=null;
        _scopeMoving=_avMapDrag=_minimapDragging=_lens=false;
        _lensX=_lensY=0;
    }

    private bool ShouldSampleContacts()
    {
        if(!ReserveRadar)return true;
        int slot=(int)(_signal.Ms/AlliedRadarRules.Active.RefreshMs);
        if(_lastRadarSample==slot)return false;
        _lastRadarSample=slot;
        return true;
    }

    private float SweepPhase
    {
        get
        {
            float ms=_elapsed*1000;
            if(ReserveRadar)ms-=_signal.Ms%AlliedRadarRules.Active.RefreshMs;
            return ms/Math.Max(1,DeckRules.SweepMs)%1;
        }
    }

    private void DrawRadarBeam(OpsCanvas g,float l,float t,float rw,float rh,float phase,bool mini)
    {
        int layers=DeckLayers;
        float cx=l+rw/2,cy=t+rh/2;
        (float X,float Y) Edge(float angle)
        {
            var (dy,dx)=MathF.SinCos(angle);
            float len=.5f*Math.Min(rw/Math.Max(.001f,Math.Abs(dx)),rh/Math.Max(.001f,Math.Abs(dy)));
            return (cx+len*dx,cy+len*dy);
        }
        float head=phase*MathF.Tau;
        var beam=Edge(head);
        if(layers>=2)
        {
            var last=beam;
            int steps=mini?12+layers*3:36;
            for(int i=1;i<=steps;i++)
            {
                float u=i/(float)steps;
                var p=Edge(head-u*(mini?1.3f:.44f));
                Renderer.FillTriangle(cx*g.S,cy*g.S,last.X*g.S,last.Y*g.S,p.X*g.S,p.Y*g.S,.4f,.97f,.94f,.23f*(1-u));
                last=p;
            }
            for(int i=2;i<rh;i+=4)g.Line(l,t+i,l+rw,t+i,Night,.11f);
        }
        g.Line(cx,cy,beam.X,beam.Y,(137,245,243),.78f,mini?1:1.35f);
    }

    private float BootFraction=>Math.Clamp(_signal.Ms/Math.Max(1,
        Math.Max(AlliedRadarRules.Active.BootMs,1000*SidebarRadarLayout.AnimationSeconds(_sidebarRadarFrames.Length))),0,1);
    private string RadarStatus=>_signal.Feed switch
    {
        RadarFeed.Blackout=>"供电中断",
        RadarFeed.Destroyed=>"雷达站损毁",
        RadarFeed.Standby=>"雷达待机",
        RadarFeed.Boot=>BootFraction switch {<.22f=>"电源检测",<.44f=>"天线同步",<.66f=>"载入地形",_=>"恢复目标"},
        RadarFeed.Storm=>"雷暴干扰",
        RadarFeed.Jammed=>"频段受扰",
        _=>"雷达离线"
    };
    private void DrawSignalMessage(OpsCanvas g,float cx,float cy)
    {
        g.Text(UseAlliedSignal?RadarStatus:"雷达离线",cx,cy-8,16,Amber,1,.5f);
    }

    private void DrawAlliedSignal(OpsCanvas g,float x,float y,float w,float h)
    {
        int layers=DeckLayers;
        float cx=x+w/2,cy=y+h/2;
        var feed=_signal.Feed;
        float sec=layers==0?0:_signal.Ms*.001f;
        var cfg=AlliedRadarRules.Active;
        if(!_signal.Online)
        {
            g.Box(x,y,w,h,(3,10,15));
            if(feed==RadarFeed.Blackout)
            {
                if(layers>0&&_signal.WasLive)
                {
                    float u=_signal.Ms/cfg.CollapseMs;
                    float scale=1-MathF.Pow(u/.425f,2);
                    if(scale>.01f)
                    {
                        DrawSignalTerrain(g,scale);
                        g.Box(x,y,w,h,Night,.26f+u);
                    }
                    if(u>.31f&&u<1)
                    {
                        float radius=w*.5f*(1-u)/.69f;
                        g.Box(cx-radius,cy-2,radius*2,4,Ice,.19f);
                        g.Line(cx-radius,cy,cx+radius,cy,(193,254,255),1,1.4f);
                        g.Glow(cx,cy,6,Ice,.56f);
                    }
                }
                g.Corners(x,y,w,h,Steel,7);
                g.Box(x+3,y+h-5,8,2,Amber,.8f);
                if(layers==0)g.Text(RadarStatus,cx,cy-7,12,Amber,1,.5f);
                return;
            }
            if(feed==RadarFeed.Boot)
            {
                float progress=BootFraction;
                if(layers>0&&progress>.45f)
                {
                    DrawSignalTerrain(g,1);
                    float cover=h*(1-progress)/.55f;
                    g.Box(x,y+h-cover,w,cover,Night);
                    g.Line(x,y+h-cover,x+w,y+h-cover,Online,.97f,1.4f);
                }
                SignalCard(g,cx,cy,Online,"BIT   /   "+(int)(progress*100)+" %");
                g.Box(cx-38,cy+18,76,2,Steel);
                g.Box(cx-38,cy+18,76*progress,2,Online);
            }
            else if(feed==RadarFeed.Destroyed||feed==RadarFeed.Standby)
            {
                SignalGrid(g,x,y,w,h,false);
                if(feed==RadarFeed.Destroyed)
                {
                    float radius=11+sec*13%36;
                    g.Ring(cx,cy,radius,radius,Red,.45f,32);
                    SignalCard(g,cx,cy,Red,"等待重建");
                }
                else g.Text(RadarStatus,cx,cy-7,12,Mist,1,.5f);
            }
            else
            {
                float jam=feed==RadarFeed.Jammed&&layers>0&&_signal.WasLive?
                    Math.Min(1,_signal.Ms/Math.Max(1,cfg.JamMs)):1;
                if(jam<1)
                {
                    DrawSignalTerrain(g,1);
                    g.Box(x,y,w,h,Night,.28f+.72f*jam);
                }
                SignalNoise(g,x,y,w,h,sec,jam);
                if(jam>=1)SignalCard(g,cx,cy,Amber,feed==RadarFeed.Storm?"信号丢失":_avJammed?"等待校准":"电磁干扰");
            }
        }
        else
        {
            bool scan=CommandSettings.Scan&&(!HasDrawer||Dx.ScopeSweep);
            if(scan&&layers>0)
            {
                SignalGrid(g,x,y,w,h,true);
                DrawRadarBeam(g,x,y,w,h,SweepPhase,true);
            }
            if(_lens||scan&&layers>=2)DrawSignalEchoes(g,cx,cy,scan&&layers>=2);
            if(feed==RadarFeed.Reserve)
            {
                float u=layers>0?_signal.Ms%cfg.RefreshMs/cfg.RefreshMs:.35f;
                g.Box(x,y,w,h,Night,.25f+.44f*(1-(1-u)*(1-u)));
                g.Box(x+15,y+h-19,w-30,16,Night,.9f);
                g.Text("低电量  /  间歇刷新",cx,y+h-18,10,Amber,1,.5f);
                g.Line(x+16,y+h-3,x+w-16,y+h-3,Amber,.76f);
            }
            else if(feed is RadarFeed.Rain or RadarFeed.Storm or RadarFeed.Sand)
                DrawSignalWeather(g,x,y,w,h,sec,layers);
        }
        g.Corners(x,y,w,h,Frost,8);
    }

    private void DrawSignalTerrain(OpsCanvas g,float factor)
    {
        float top=RadarY+(1-factor)*_radar.Height*g.S*.5f;
        Renderer.Draw(_minimapTerrain,RadarX,top,_radar.Width*g.S,_radar.Height*g.S*factor);
        if(!_weatherLab)DrawMinimapFog(RadarX,top,factor);
        g.Box(RadarX/g.S,top/g.S,_radar.Width,_radar.Height*factor,Lens,.37f);
    }

    private void SignalCard(OpsCanvas g,float cx,float cy,Ink color,string detail)
    {
        g.Box(cx-47,cy-18,94,36,Night,.93f);
        g.Line(cx-47,cy-18,cx+47,cy-18,color,.7f);
        g.Text(RadarStatus,cx,cy-16,13,color,1,.5f);
        g.Text(detail,cx,cy+1,10,AvPale,1,.5f);
    }

    private void SignalGrid(OpsCanvas g,float x,float y,float w,float h,bool range)
    {
        for(int i=1;i<12;i++)g.Line(x+w*i/12,y,x+w*i/12,y+h,Frost,.12f);
        for(int i=1;i<8;i++)g.Line(x,y+h*i/8,x+w,y+h*i/8,Frost,.12f);
        if(!range)return;
        for(int i=1;i<=3;i++)g.Ring(x+w/2,y+h/2,i*h*.15f,i*h*.15f,(130,202,210),.32f,32);
        if(DeckLayers<2)return;
        for(int i=0;i<36;i++)
        {
            var (sy,sx)=MathF.SinCos(i*MathF.Tau/36);
            float r=.45f*h,a=r-(i%3==0?3:1);
            g.Line(x+w/2+a*sx,y+h/2+a*sy,x+w/2+r*sx,y+h/2+r*sy,Frost,.54f);
        }
    }

    private void DrawSignalEchoes(OpsCanvas g,float cx,float cy,bool sweep)
    {
        float left=RadarX/g.S,top=RadarY/g.S;
        float phase=SweepPhase;
        foreach(var contact in _signalContacts)
        {
            var at=ScreenRadar(contact.X,contact.Y);
            float x=at.X/g.S,y=at.Y/g.S;
            float edge=Math.Min(Math.Min(x-left,left+_radar.Width-x),Math.Min(y-top,top+_radar.Height-y));
            if(edge<2)continue;
            var ink=contact.B>contact.R?Frost:Red;
            if(_lens)g.Box(x-2,y-2,4,4,ink);
            if(!sweep)continue;
            float age=(1+phase-MathF.Atan2(y-cy,x-cx)/MathF.Tau)%1;
            if(age>=.18f)continue;
            float radius=Math.Min(edge,2+age*28);
            g.Ring(x,y,radius,radius,ink,.84f*(1-age/.18f),12);
            g.Glow(x,y,Math.Min(6,edge),ink,.48f*(1-age/.18f));
        }
    }

    // Deterministic per-row noise. No screen readback or simulation random numbers.
    private static float SignalHash(int i)
    {
        uint a=unchecked((uint)i*2654435761u);
        a=unchecked((a^(a>>16))*2246822519u);
        a^=a>>13;
        return (a&65535)/65536f;
    }
    private void SignalNoise(OpsCanvas g,float x,float y,float w,float h,float sec,float strength)
    {
        int frame=(int)(sec*22),rows=24+DeckLayers*12;
        g.Box(x,y,w,h,(21,47,64),.48f*strength);
        for(int i=0;i<rows;i++)
        {
            float q=SignalHash(193*i+frame*31),z=SignalHash(533*i+frame*43);
            float start=Math.Clamp(.24f+.21f*MathF.Sin(i*.33f+sec*29)+.56f*(q-.5f),0,.67f);
            float a=y+h*i/rows;
            g.Box(x+w*start,a,w*(1-start)*(.32f+.66f*z),h/rows,AvPale,(.08f+.4f*q)*strength);
            // Fine carrier noise remains inside the glass, with no sampling of hidden terrain.
            for(int j=0;j<1+DeckLayers*2;j++)
            {
                float k=SignalHash(i*43+j*13+frame*1237);
                float size=1+3*SignalHash(i*131+j*19+frame*37);
                g.Box(x+(w-size)*k,a,size,1,j==0?Ice:AvPale,(.1f+.56f*z)*strength);
            }
        }
        g.Box(x,y+(h-3)*(sec*1.45f%1),w,3,Frost,.27f*strength);
    }

    private void DrawSignalWeather(OpsCanvas g,float x,float y,float w,float h,float sec,int layers)
    {
        var feed=_signal.Feed;
        bool sand=feed==RadarFeed.Sand,storm=feed==RadarFeed.Storm;
        float a=_signal.Intensity;
        int frame=(int)(sec*14);
        if(sand)
        {
            var (wx,wy)=MathF.SinCos(_world.WindDirection*MathF.PI/4);
            for(int i=0;i<24;i++)
            for(int j=0;j<8;j++)
            {
                float band=(wx*(i/24f-.5f)-wy*(j/8f-.5f))*7-sec*1.55f;
                float opacity=.08f+.44f*MathF.Pow(.5f+.5f*MathF.Cos(band+MathF.Sin(j*.6f+i*.4f)*.4f),2);
                g.Box(x+w*i/24,y+h*j/8,w/24,h/8,(217,155,82),opacity*a);
            }
            if(layers>0)
            for(int i=0;i<layers*36;i++)
            {
                float u=SignalHash(23*i)+sec*wx*.35f,v=SignalHash(83*i)-sec*wy*.48f;
                float px=x+3+(w-6)*(u-MathF.Floor(u));
                float py=y+3+(h-6)*(v-MathF.Floor(v));
                g.Line(px,py,px+wx*2,py-wy*2,Amber,a*.53f);
            }
        }
        else if(storm)
        {
            if(layers>0)
            {
                var cfg=AlliedRadarRules.Active;
                float warning=cfg.FirstAtMs-_signal.StormPhase;
                if(warning>0&&warning<170&&cfg.FirstForMs>0&&a*100>=cfg.DropPct)
                    g.Box(x,y,w,h,Frost,.28f*a);
                SignalNoise(g,x,y,w,h,sec,.27f*a);
            }
        }
        else
        {
            g.Box(x,y,w,h,(95,174,209),a*.15f);
            for(int i=0;i<layers*28;i++)
            {
                float q=(SignalHash(43*i)+sec*(.75f+.05f*(i%7)))%1;
                float px=x+2+(w-3)*((SignalHash(19*i)+1-q*.23f)%1);
                float py=y+(h-4)*q;
                g.Line(px,py,px-1,py+3,Frost,.47f*a);
                g.Box(x+SignalHash(73*i+frame*11)*(w-1),y+SignalHash(11*i+frame*31)*(h-1),1,1,Snow,.62f*a);
            }
            for(int i=0;i<layers*3;i++)
            {
                float u=(i*.28f+sec*1.8f)%1;
                g.Ring(x+5+(w-10)*SignalHash(i*17),y+10+(h*.32f)*SignalHash(i*47),1+3*u,1+2*u,Ice,(1-u)*.58f*a,10);
            }
        }
        g.Box(x+3,y+3,30,14,Night,.86f);
        g.Text(sand?"沙尘":storm?"雷暴":"雨衰",x+18,y+3,10,sand||storm?Amber:Frost,1,.5f);
    }
}
#endif
