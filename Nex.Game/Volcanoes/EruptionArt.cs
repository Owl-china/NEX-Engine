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
        float a=SmoothPlume((Volcano.FinishAt-_age)/3),size=z*(.8f+HashE(seed)*.55f);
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
            float f=SmoothPlume(_age*1.7f)*SmoothPlume((8-_age)*.66f);
            if(f<=0)continue;
            float s=Math.Clamp(vent.R/105f,.52f,1.28f)*z;
            float jet=.36f+.64f*Max(0,Cos((_age-.82f)*Tau/1.63f));
            float r=s*135*(.97f+.22f*jet);
            Renderer.FillGlow(cx,cy,r*1.72f,r*1.34f,1,.14f,0,.62f*f);
            Renderer.FillGlow(cx,cy-r*.19f,r,r*.69f,1,.43f,.02f,.87f*f*jet);
            DustPuff(cx,cy-105*s,123*s,_age*.29f,.61f*f,12+j,16);
            bool strong=i==BrightVent;
            for(int k=0;k<(strong?355:255);k++)
            {
                float period=.55f+HashE(k)*.81f,t=_age/period+HashE(44+k);
                int cycle=(int)t; t-=cycle;
                float power=.28f+.72f*Max(0,Cos((_age-period*t-.72f)*Tau/1.63f));
                float m=HashE(k+12),d=(HashE(k+cycle+7)-.5f)*2;
                float h=(36+203*m*m)*(.48f+.52f*power)*f;
                if(strong)h*=1.38f+.24f*power;
                float w=(strong?82:38)*HashE(90+k)+t*(72+104*m);
                float px=cx+s*d*w,py=cy-s*(h*4*t*(1-t)-t*18*Sin(k));
                if(strong)py+=s*19*Sin(12.73f*k+cycle)*(1-t);
                float a=f*SmoothPlume((1-t)*5);
                float sz=(1.25f+3.8f*HashE(k+34))*s;
                Renderer.FillGlow(px,py,sz*2.65f,sz*2.65f,1,.18f,.005f,a*.76f,9);
                Renderer.DrawLine(px,py,px-d*5*s,py+(1-2*t)*s*(4+16*m),sz,1,.22f+.55f*m,.045f,a);
                if(k%12==0)Clast(px,py,sz*1.4f,t*8,k,a);
            }
        }
    }
    // A cloud has its own lifetime. Stopping the vent cuts the feed, while
    // suspended ash continues to travel and fall with the wind.
    private sealed class AshCloud(int site,int cycle)
    {
        internal readonly int Site=site,Seed=site*43+cycle*197;
        internal float Time,Feed=8.5f,WindX,WindY;
    }
    private readonly List<AshCloud> _ashClouds=new();
    private void StepAshClouds(float dt)
    {
        for(int i=_ashClouds.Count-1;i>=0;i--)
        {
            var cloud=_ashClouds[i];
            cloud.Time+=dt;
            cloud.WindX+=_ashWindX*dt;cloud.WindY+=_ashWindY*dt;
            if(cloud.Time>cloud.Feed+16)_ashClouds.RemoveAt(i);
        }
    }
    private void DrawAshClouds()
    {
        if(_smoke.Images is not {} smoke)return;
        float z=Zoom;
        foreach(var cloud in _ashClouds)
        {
            var (x,y)=RangeOrigin(cloud.Site);
            if(x+2100*z<0 || x-2100*z>Width || y+1000*z<0 || y-1450*z>Height)continue;
            float t=cloud.Time,windX=cloud.WindX/Max(.01f,t),windY=cloud.WindY/Max(.01f,t);
            var vents=_ranges[cloud.Site]!.Vents;
            for(int k=0;k<148;k++)
            {
                int seed=cloud.Seed+k;
                float birth=k*8.5f/148,age=t-birth;
                if(age<=0 || birth>cloud.Feed)break;
                float life=7+HashE(seed+7)*7,p=age/life;
                if(p>=1)continue;
                var v=vents[k%vents.Length];
                float spread=SmoothPlume(age/4.7f);
                float turn=seed*1.73f+age*.42f;
                float drift=age*(32+HashE(seed+36)*59);
                float dx=v.X+windX*drift+(HashE(seed+67)-.5f)*(58+spread*585)+32*Sin(turn);
                float dy=v.Y*.5f-v.H*.866f-windY*.5f*drift-
                    (250+HashE(seed+9)*256)*(1-Exp(-age*.74f))+p*p*174+37*Cos(turn);
                float r=(39+spread*147+age*6)*(1+.5f*HashE(seed+91));
                float alpha=.38f*SmoothPlume(age*1.4f)*SmoothPlume((1-p)*1.8f)*SmoothPlume((9-birth)*.42f);
                Renderer.Draw(smoke[seed%smoke.Length],x+(dx-r)*z,y+(dy-r*.8f)*z,
                    r*2*z,r*1.6f*z,alpha);
            }
            // Fine ash falls out of the drifting cap over the surrounding terrain.
            for(int k=0;k<1250;k++)
            {
                int seed=cloud.Seed+11*k;
                float birth=HashE(seed+8)*8.5f,age=t-birth-1.1f;
                if(age<=0 || birth>cloud.Feed)continue;
                float p=age/(5.6f+HashE(seed+31)*9);
                if(p>=1)continue;
                float lateral=HashE(seed+15)-.5f;
                float drift=(age+1)*(25+69*HashE(seed+11));
                float dx=windX*drift+lateral*(544+1090*p)+17*Sin(age*2.4f+seed);
                float dy=-531-218*HashE(seed+21)+p*(880+446*HashE(seed+7))-.5f*windY*drift;
                float px=x+dx*z,py=y+dy*z;
                if(px<0 || py<0 || px>=SidebarLeft || py>=Height)continue;
                float size=Max(.7f,(.52f+1.34f*HashE(seed+53))*z);
                float tone=.17f+.55f*HashE(seed+77);
                float alpha=.73f*SmoothPlume(p*5)*SmoothPlume((1-p)*4);
                Renderer.Fill(px,py,size,size*1.17f,tone,tone*.96f,tone*.9f,alpha);
            }
        }
    }
    private void DrawEruption()
    {
        if(!HasRanges)return;
        DrawAshClouds();
        RenderField();
        foreach(var u in _trialUnits)
        {
            if(u.IsDead || u.IsLoaded)continue;
            var (x,y)=FeetPosition(u);
            if(_eventSite>=0 && _age>FlowStart)
            {
                if(_world.MoltenAt(u.X,u.Y,.2f))
                {
                    float heat=SmoothPlume((15-_age)/3);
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
            float ratio=u.Hp/u.MaxHp;
            float w=Max(36,46*Zoom),top=y-36*Zoom;
            Renderer.Fill(x-w/2-1,top-1,w+2,7,.025f,.028f,.03f,.95f);
            Renderer.Fill(x-w/2,top,w*ratio,5,ratio<.6f?1:.36f,ratio<.28f?.21f:.84f,.21f,1);
        }
    }
}
#endif
