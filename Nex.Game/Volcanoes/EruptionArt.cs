#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private void DustPuff(float x,float y,float size,float t,float opacity,int seed,int count)
    {
        if(_smoke.Images is not {} smoke)return;
        for(int k=0;k<count;k++)
        {
            float a=(t+k*1f/count)%1, b=(HashE(k+seed)-.5f)*1.6f;
            float r=size*(.48f+a*.8f);
            Renderer.Draw(smoke[(k+seed)%smoke.Length],x+size*(b*a+_ashWindX*a*a)-r,
                y-r-size*a*(1.3f+HashE(k+53)),r*2,r*2,opacity*Sin(PI*a));
        }
    }
    private void Explosion(float x,float y,float t,int seed,float z)
    {
        if(t>2.4f)return;
        float a=SmoothPlume((2.4f-t)*1.5f),size=z*(.8f+HashE(seed)*.55f);
        Renderer.FillGlow(x,y,48*size,23*size,.115f,.052f,.027f,.59f*a,19);
        DrawSpalls(x,y,t,size,seed,a);
        if(t>2)return;
        float flash=Exp(-9.7f*t),r=size*(42+65*SmoothPlume(t*5));
        Renderer.FillGlow(x,y,r*1.38f,r*.99f,1,.21f,.003f,Min(1,flash*2.7f));
        Renderer.FillGlow(x,y,r,r*.9f,1,.86f,.38f,Min(1,flash*3.5f));
        if(_smoke.Images is {} smoke)
        for(int k=0;k<11;k++)
        {
            float d=HashE(k+seed)*Tau,m=HashE(31+k)*.57f+.54f;
            float span=(1-Exp(-3*t))*m*size;
            float px=x+Cos(d)*span*78,py=y+Sin(d)*span*32-span*22-t*36*size;
            float s=(26+38*Sqrt(t))*m*size;
            Renderer.Draw(smoke[(k+seed)%smoke.Length],px-s,py-s,s*2,s*2,.73f*SmoothPlume(9*t)*SmoothPlume(1-t*.5f));
            Renderer.FillGlow(px,py,s*.9f,s*.85f,1,.31f,.048f,flash*.99f);
        }
        for(int k=0;k<38;k++)
        {
            float d=HashE(k+seed)*Tau,dur=.35f+.63f*HashE(53+k);
            float f=t/dur;if(f>1)continue;
            float dist=f*(55+115*HashE(k+63+seed))*size;
            float px=x+Cos(d)*dist,py=y+Sin(d)*dist*.5f-size*(45+95*HashE(12+k))*4*f*(1-f);
            if(k%4==1)Clast(px,py,size*4.3f,t*11,k,1-f*f);
            else Renderer.DrawLine(px,py,px-Cos(d)*5*size,py+size*(1-2*f)*11,1.8f*size,1,.59f,.095f,1-f*f);
        }
    }
    private void Fountain(int i,float x,float y,float z)
    {
        var vents=_ranges[i]!.Vents;
        for(int j=0;j<vents.Length;j++)
        {
            var vent=vents[j];
            float cx=x+vent.X*z,cy=y+(vent.Y*.5f-vent.H*.866f)*z;
            float f=SmoothPlume(_age*10)*SmoothPlume((_waves.Tail+1.65f-_age)*.92f);
            if(f<=0)continue;
            float s=Math.Clamp(vent.R/105f,.52f,1.28f)*z;
            float jet=.025f+.975f*_sequence.Power(j,_age);
            float lift=_sequence.Profile.Jet;
            float r=s*135*(.97f+.22f*jet);
            Renderer.FillGlow(cx,cy,r*1.72f,r*1.34f,1,.14f,0,.56f*f*jet);
            Renderer.FillGlow(cx,cy-r*.19f,r,r*.69f,1,.43f,.02f,.87f*f*jet);
            DustPuff(cx,cy-105*s,123*s,_age*.29f,.31f*f*(.21f+jet),12+j,16);
            // Split the optional sparks between mouths and keep each jet distinct.
            int count=GraphicsQuality.Active.VentSparks(vents.Length);
            for(int n=0;n<count;n++)
            {
                int k=n+379*j;
                float period=.55f+HashE(k)*.81f,t=_age/period+HashE(44+k);
                int cycle=(int)t; t-=cycle;
                float power=_sequence.Power(j,_age-period*t);
                if(power<.018f||HashE(k+72)>.22f+power*1.19f)continue;
                float m=HashE(k+12),d=(HashE(k+cycle+7)-.5f)*2;
                float h=(24+224*m*m)*(.17f+.83f*power)*f;
                h*=(1.38f+.24f*power)*lift;
                float w=67*HashE(90+k)+t*(68+113*m)*(.55f+power*.54f);
                float px=cx+s*d*w,py=cy-s*(h*4*t*(1-t)-t*18*Sin(k));
                py+=s*19*Sin(12.73f*k+cycle)*(1-t);
                float a=f*SmoothPlume((1-t)*5)*SmoothPlume(t*13)*Min(1,2.1f*power);
                float sz=(1.05f+3.4f*HashE(k+34))*s;
                Renderer.FillGlow(px,py,sz*2.65f,sz*2.65f,1,.18f,.005f,a*.76f,9);
                Renderer.DrawLine(px,py,px-d*5*s,py+(1-2*t)*s*(1.5f+7.5f*m),sz,1,.22f+.55f*m,.045f,a);
                if(k%12==0)Clast(px,py,sz*1.4f,t*8,k,a);
            }
        }
    }
    private void DrawEruption()
    {
        if(!HasRanges)return;
        DrawAshClouds();
        DrawCloudArc();
        DrawLateRocks();
        RenderField();
        foreach(var u in _trialUnits)
        {
            if(u.IsDead || u.IsLoaded)continue;
            var (x,y)=FeetPosition(u);
            if(_eventSite>=0 && _age>FlowStart)
            {
                if(_world.MoltenAt(u.X,u.Y,.2f))
                {
                    float heat=SmoothPlume((_waves.End-_age)/3);
                    Renderer.FillGlow(x,y,44*Zoom,26*Zoom,1,.19f,.025f,.54f*heat);
                    DustPuff(x,y-9*Zoom,27*Zoom,_age*.94f,.39f*heat,u.Id,6);
                    for(int k=0;k<17;k++)
                    {
                        float t=(_age*1.42f+HashE(k))%1;
                        float px=x+(HashE(k+34)-.5f)*52*Zoom,py=y-t*(9+HashE(k+4)*22)*Zoom;
                        Renderer.FillGlow(px,py,5*Zoom,9*Zoom,1,.35f,.08f,heat*(1-t));
                    }
                }
            }
        }
    }
}
#endif
