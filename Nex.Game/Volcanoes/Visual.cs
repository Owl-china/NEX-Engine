#if NEX_BETA
using System;
using System.IO;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private Texture? _bombSheet;
    private readonly Dictionary<string,SoundClip> _fxBank=new();
    private readonly Dictionary<string,float> _soundsAt=new();
    private void Cue(string name,float gain,float interval=0,float lateral=0)
    {
        if(_soundsAt.TryGetValue(name,out float last) && _age-last<interval)return;
        _soundsAt[name]=_age;
        if(name!="siren")gain*=VentAudibility(_eventSite,lateral);
        if(gain<.008f)return;
        PlayFx(name,gain);
    }
    private float VentAudibility(int site,float lateral)
    {
        var (x,y)=RangeOrigin(site);
        float distance=Max(Abs(x+lateral*Zoom-SidebarLeft*.5f)-SidebarLeft*.5f,Abs(y-Height*.5f)-Height*.5f);
        return 1-SmoothPlume(distance/Max(1,900*Zoom));
    }
    private SoundClip VolcanicClip(string name)
    {
        if(!_fxBank.TryGetValue(name,out var clip))
        {
            var raw=File.ReadAllBytes(VPath(name+".s16"));
            var samples=new short[raw.Length/2];Buffer.BlockCopy(raw,0,samples,0,raw.Length);
            _fxBank[name]=clip=new SoundClip(samples,22050);
        }
        return clip;
    }
    private void PlayFx(string name,float gain)
    {
        int handle=_sound?.PlayVolcanic(VolcanicClip(name),gain)??0;
        if(handle!=0 && _active!=null)_burstSounds.Add(handle);
    }
    private void DrawVolcanoWarning()
    {
        if(_eventSite<0 || _age>=.6f || !HasRanges)return;
        float t=_age+Warning,flash=.5f+.5f*Cos(t*Tau*1.6f);
        float x=SidebarLeft*.5f-171,y=40;
        if(!_labHidden)x=Max(x,LabPanelLeft+LabPanelWidth+12);
        Renderer.Fill(x,y,342,56,.075f,.043f,.037f,.94f);
        Renderer.Fill(x,y,5,56,1,.18f+flash*.28f,.07f,1);
        Renderer.Fill(x+5,y+53,337*Min(1,t/Warning),3,1,.43f,.10f,1);
        Renderer.FillTriangle(x+23,y+37,x+36,y+12,x+49,y+37,1,.46f+flash*.22f,.10f,1);
        Renderer.Fill(x+35,y+21,3,8,.15f,.09f,.04f,1);Renderer.Fill(x+35,y+31,3,3,.15f,.09f,.04f,1);
        UiText.Draw(Renderer,_age<0?"喷发预警  请撤离山脚":"火山喷发  注意飞石",x+62,y+14,18,(255,231,202));
        UiText.Draw(Renderer,_age<0?$"{Ceiling(-_age):0} 秒":"",x+281,y+11,22,(255,173,70));
    }
    private Texture? _spallSheet;
    private void GroundFragment(float x,float y,float r,int key,float a,float altitude=0)
    {
        if(_spallSheet==null || a<=0)return;
        int page=(int)(HashE(key+67)*32)&31;
        float w=r*(2.1f+.86f*HashE(key+2)),h=r*(1.31f+.88f*HashE(key+17));
        Renderer.FillGlow(x+.23f*r,y+.07f*r,1.78f*r,.68f*r,.046f,.032f,.031f,
            .79f*a*(1-SmoothPlume(altitude/Max(.01f,8*r))),12);
        Renderer.DrawRegion(_spallSheet,page%8*48,page/8*48,48,48,
            x-.5f*w,y-.71f*h-altitude,w,h,a);
    }
    private void DrawSpalls(float x,float y,float t,float z,int seed,float opacity)
    {
        for(int k=0;k<23;k++)
        {
            int id=97*seed+29*k;
            float d=HashE(id)*Tau,weight=HashE(id+23);
            float size=(.66f+4.1f*weight*weight)*z;
            float span=(.23f+.38f*HashE(id+46)),u=Min(t/span,1);
            float dist=(13+HashE(id+11)*61)*(1.09f-.29f*weight)*z;
            float bounce=SmoothPlume((t-span)*6.6f);
            float height=(z*(17+53*HashE(id+30))*4*u*(1-u)+z*29*bounce*(1-bounce));
            float tx=x+Cos(d)*dist*(u*.91f+bounce*.09f),ty=y+.5f*Sin(d)*dist*(u*.91f+bounce*.09f);
            GroundFragment(tx,ty,size,id,opacity,height);
            if(k%3==0)Renderer.FillGlow(tx,ty-height,size*3.1f,size*2.5f,1,.24f,.03f,Max(0,.77f-t*.63f));
        }
    }
    private void Overflow(int i,float x,float y)
    {
        LakeAt(i).Draw(this,i,x,y,Zoom);
        if(_eventSite!=i || _age<FlowStart)return;
        float z=Zoom;
        foreach(var front in _active!.Fronts)
        {
            if(!front.Started)continue;
            var p=front.Position;
            float px=x+p.X*z,py=y+(.5f*p.Y-.866f*p.Z)*z,r=front.Radius*z;
            Renderer.FillGlow(px,py,r*1.8f,r,1,.22f,.025f,.14f);
            DustPuff(px,py,26*z,_age*.73f,.20f,front.Id,7);
            for(int k=0;k<13;k++)
            {
                float t=(_age*1.79f+HashE(k))%1;
                float sx=px+r*(HashE(k+6)-.5f)*1.4f,sy=py-t*z*18;
                Renderer.AddCircle(sx,sy,1.33f*z,1.7f*z,1,.37f+.52f*t,.031f,1-t);
            }
        }
    }
    private void Clast(float x,float y,float r,float turn,int seed,float alpha)
    {
        if(_bombSheet==null)return;
        int frame=(int)Floor(turn*48)%48;if(frame<0)frame+=48;
        int row=seed%6*6+frame/8;
        Renderer.DrawRegion(_bombSheet,frame%8*72,row*72,72,72,x-r*1.35f,y-r*1.35f,2.7f*r,2.7f*r,alpha);
    }
    private void RenderField()
    {
        if(_eventSite<0)return;
        var (x,y)=RangeOrigin(_eventSite);float z=Zoom;
        if(_age<0){Precursor(_eventSite,x,y,z);DrawShards(x,y,z);return;}
        Fountain(_eventSite,x,y,z);
        DrawBreaks(x,y,z);
        foreach(var b in _ejecta)
        {
            if(!b.Started)continue;
            var p=b.Position;
            float bx=x+p.X*z,by=y+(.5f*p.Y-.866f*p.Z)*z;
            if(b.Stopped){Explosion(bx,by,_age-b.LandedAt,b.Id,z);continue;}
            float r=b.Radius*z,alt=Max(0,p.Z-SurfaceHeight(p.X,p.Y)),fade=1-SmoothPlume(alt/400);
            float shadow=by+alt*z*.866f;
            Renderer.FillGlow(bx+alt*.06f*z,shadow,r*1.67f,r*.79f,.042f,.027f,.018f,.9f*fade);
            Renderer.FillGlow(bx,shadow,r*3.6f,r*1.9f,1,.26f,.045f,.33f*fade*fade);
            for(int k=17;k>=1;k--){
                float dt=k*.018f;if(b.Time<dt)continue;
                var q=b.At(b.Time-dt);
                float a=x+q.X*z+dt*z*(47*_ashWindX+Sin(b.Id+dt*26)*21),
                    c=y+(.5f*q.Y-.866f*q.Z-dt*(52+_ashWindY*29))*z;
                float span=r*(.69f+dt*4.2f);
                if(_smoke.Images is {} smoke)Renderer.Draw(smoke[(b.Id+k/4)%12],a-span,c-span,2*span,2*span,.31f*(1-k/18f));
                if(k<6)Renderer.FillGlow(a,c,span*1.49f,span*1.21f,1,.21f,.01f,.52f*Exp(-.31f*k));
            }
            for(int j=0;j<18;j++)
            {
                float t=(b.Time*3.5f+HashE(j+b.Id))%1,delay=t*.19f;
                if(b.Time<delay)continue;
                var q=b.At(b.Time-delay);
                float sx=x+(q.X+t*43*(HashE(j)-.5f))*z,sy=y+(.5f*q.Y-.866f*q.Z+t*35*Sin(j))*z;
                Renderer.DrawLine(sx,sy,sx-z*b.Velocity.X*.008f,sy+z*b.Velocity.Z*.006f,1.41f*z,1,.47f+.34f*t,.061f,1-t);
            }
            Renderer.FillGlow(bx,by,2.1f*r,2.1f*r,1,.26f,.015f,.46f);
            Clast(bx,by,r,b.Spin*b.Time,b.Id,1);
        }
        DrawShards(x,y,z);
    }
    private void DrawShards(float x,float y,float z)
    {
        foreach(var b in _active!.Shards)
        {
            float born=b.Born;
            if(!b.Started || _age-born>3)continue;
            var p=b.Position;
            float px=x+p.X*z,py=y+(.5f*p.Y-.866f*p.Z)*z;
            if(b.Stopped)GroundFragment(px,py,b.Radius*z,b.Id,SmoothPlume(3-_age+born));
            else Clast(px,py,b.Radius*z,b.Time*b.Spin,b.Id,SmoothPlume(3-_age+born));
        }
    }
}
#endif
