#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly List<PortalPair> _portals=new();
    private record struct PortalPair(IDamageable? Building,float At,int Owner,Vector2 From,Vector2 To,int Count,float Spread);

    private void CollectPortal(PowerSignal cue)
    {
        // Group one command's neighbouring targets, not unrelated teleports. Once a
        // formation has left, both portals remain anchored to their two ground cells.
        Vector2 a=new(cue.X,cue.Y),b=new(cue.ToX,cue.ToY);
        for(int j=_portals.Count-1;j>=0;j--)
        {
            PortalPair item=_portals[j];
            if(item.At!=cue.Time || item.Building!=cue.Subject ||
                Vector2.DistanceSquared(item.From,a)>20 || Vector2.DistanceSquared(item.To,b)>20)continue;
            int n=item.Count+1;
            float r=MathF.Max(item.Spread,Vector2.Distance(a,item.From));
            _portals[j]=item with {From=Vector2.Lerp(item.From,a,1f/n),To=Vector2.Lerp(item.To,b,1f/n),Count=n,Spread=r};
            return;
        }
        _portals.Add(new(cue.Subject,cue.Time,cue.Owner,a,b,1,0));
    }

    private void PortalLock(Vector2 at,float t,float scale)
    {
        bool b=ClassicPower;
        float z=Zoom;
        float f=t-MathF.Floor(t);
        float pulse=b?PowerCurves.Lock(f):.77f+.23f*MathF.Sin(t*5.21f);
        Vector3 c=b?ElectricBlue:PhasePurple;
        float r=scale*z;
        var top=at-new Vector2(0,r*.95f);
        Renderer.BeginAdditive();
        Orbit(at,r,r*.5f,1.65f*z,c,.91f);
        for(int j=0;j<8;j++)
        {
            float a=t*1.89f+j*MathF.PI*.25f;
            var (s,h)=MathF.SinCos(a);
            var q=at+new Vector2(h*r,s*.5f*r);
            Aura(q,6*z,5*z,PolarWhite,.53f+.34f*pulse);
            if(b && j%2==0)
                ElectricArc(q,top,.85f*z,c,.67f*pulse,.128f,31*j+(int)(t*15),0,9);
            else if(!b)
                Orbit(at,r*.94f,r*.47f,z*2,PolarWhite,.92f,0,a,.44f,10);
        }
        Aura(top,39*z,39*z,c,pulse*.52f);
        Aura(top,11*z,11*z,PolarWhite,pulse*.91f);
        Renderer.EndAdditive();
    }

    private void DrawPortal(PortalPair pair)
    {
        float t=_world.MatchSeconds-pair.At;
        float u=t/PowerOptions.ShiftSeconds;
        float z=Zoom;
        bool b=ClassicPower;
        bool from=VisiblePower(pair.From.X,pair.From.Y,pair.Owner),to=VisiblePower(pair.To.X,pair.To.Y,pair.Owner);
        var start=PowerPoint(pair.From.X,pair.From.Y);
        var end=PowerPoint(pair.To.X,pair.To.Y);
        float r=z*(pair.Count==1?56:Math.Clamp(79+pair.Spread*15.5f,86,154));
        if(from)PortalSphere(start,t,u,false,r);
        if(to)PortalSphere(end,t,u,true,r);
        if(!from||!to||u>.80f)return;
        Vector2 d=end-start;
        if(d.LengthSquared()<r*r*.45f)return;
        // No line disclosing an off-screen enemy destination. The A version has a
        // visible trajectory while B is a pair of synchronized electric endpoints.
        float opacity=Gate(u,0,.083f)*(1-Gate(u,.335f,.727f));
        Renderer.BeginAdditive();
        Vector2 Trace(float k,float phase)
        {
            float arch=MathF.Sin(k*MathF.PI);
            return start+k*d-new Vector2(0,r*(.44f+arch*.758f))+
                new Vector2(MathF.Cos(phase+k*9.1f),MathF.Sin(phase+k*9.1f))*r*.119f*arch;
        }
        if(!b)
        {
            for(int j=0;j<3;j++)
            {
                float phase=j*2.095f+12*u;
                Vector3 c=j==1?PhasePurple:ElectricBlue;
                var prior=Trace(.0f,phase);
                for(int k=1;k<=55;k++)
                {
                    float f=k/55f;
                    var p=Trace(f,phase);
                    float beam=.14f+.89f*MathF.Exp(-MathF.Pow((f-u*2.31f+.07f)*5.7f,2));
                    Filament(prior,p,(.64f+beam)*z,c,opacity*beam);
                    prior=p;
                }
            }
            for(int j=0;j<PowerQuality.ParticleCount(37);j++)
            {
                float phase=u*2.83f+PowerHash(691+j);
                float k=phase-MathF.Floor(phase);
                var q=Trace(k,angle(j));
                Aura(q,11*z,5*z,PolarWhite,opacity*MathF.Sin(k*MathF.PI));
            }
        }
        else if(PowerQuality.PowerDetail>1)
        {
            for(int j=0;j<PowerQuality.ParticleCount(18);j++)
            {
                float k=PowerHash(j*67+(int)(u*17));
                var p=Trace(k,angle(j));
                Aura(p,3*z,3*z,PolarWhite,opacity*.72f);
            }
        }
        Renderer.EndAdditive();
        static float angle(int i) => i*2.39996f;
    }

    private void PortalSphere(Vector2 feet,float t,float u,bool arriving,float scale)
    {
        bool b=ClassicPower;
        float z=Zoom;
        float v=arriving?Math.Clamp((u-.068f)/.919f,0,1):Math.Clamp(u/.714f,0,1);
        float a=(1-Gate(v,.61f,1))*(arriving?Gate(v,0,.152f):1);
        if(a<=.002f || !InPowerView(feet,1.7f*scale,2.52f*scale))return;
        float intensity=b?(arriving?PowerCurves.In(v):PowerCurves.Out(v)):1;
        float flow=b?(arriving?PowerCurves.SpreadIn(v):PowerCurves.SpreadOut(v)):1;
        float r=scale*(.71f+.29f*flow)*(arriving?.24f+.76f*Gate(v,0,.38f):1-Gate(v,.49f,1)*.81f);
        var color=b?new Vector3(.105f,.656f,1):PhasePurple;
        var rim=b?PolarWhite:ElectricBlue;
        var p=feet-new Vector2(0,r*.43f);
        float amp=a*(.39f+.62f*intensity);
        float spin=(arriving?1:-1)*t;
        PowerQuad(PowerField.Lens,p,new Vector2(1.13f*r,r*.948f),t,amp,
            new(0,3,1,PowerStrength),new(color,(arriving?-1:1)*12*z),new(rim,1),true);
        Renderer.BeginAdditive();
        Aura(p,r*1.53f,r*1.26f,color,amp*.277f);
        Aura(feet,r,.5f*r,rim,amp*.38f);
        Orbit(feet,r,r*.5f,z*2.17f,color,amp);
        if(b)
        {
            int n=6+PowerQuality.PowerDetail;
            float ang=t*1.52f;
            for(int j=0;j<n;j++)
            {
                var (s,h)=MathF.SinCos(ang+j*MathF.Tau/n);
                var foot=feet+new Vector2(h*r,s*.5f*r);
                var crown=p+new Vector2(.12f*r*MathF.Sin(ang),-.73f*r);
                ElectricArc(foot,crown,1.22f*z,rim,amp*.94f,.177f,j*201+(int)(t*17),0,14);
                Aura(foot,8*z,6*z,Vector3.One,amp);
            }
            Aura(p-new Vector2(0,r*.73f),26*z,26*z,PolarWhite,amp);
        }
        else
        {
            for(int j=0;j<3;j++)
            {
                float part=spin*3.15f+j*2.09f;
                float angle=.72f*MathF.Sin(spin*1.39f+j*2.167f);
                Orbit(p,r*1.057f,r*.53f,z*2.14f,j==2?PhasePurple:PolarWhite,amp*.93f,
                    angle,part,5.05f);
                var (s,c)=MathF.SinCos(part);
                var (sa,ca)=MathF.SinCos(angle);
                var node=p+new Vector2(c*ca*1.057f-.53f*s*sa,c*sa*1.057f+.53f*s*ca)*r;
                Aura(node,13*z,12*z,PolarWhite,amp);
            }
            Aura(p,r*1.37f,4.33f*z,PolarWhite,amp*.59f);
        }
        for(int j=0;j<PowerQuality.ParticleCount(61);j++)
        {
            float f=PowerHash(2*j)+t*.93f;
            f-=MathF.Floor(f);
            float ang=j*2.39996f+spin*2;
            var q=feet+new Vector2(MathF.Cos(ang)*r*.926f,MathF.Sin(ang)*r*.49f-r*1.33f*f);
            Aura(q,z*2.71f,z*3.51f,PolarWhite,amp*MathF.Sin(f*MathF.PI));
        }
        Renderer.EndAdditive();
    }

    private void CurtainWave(PowerSignal cue,float age)
    {
        float z=Zoom,t=age/PowerOptions.WardSeconds;
        var feet=PowerPoint(cue.X,cue.Y);
        bool b=ClassicPower;
        float amp=b?.25f+.84f*PowerCurves.Curtain(t):1;
        float a=Gate(t,0,.091f)*(1-Gate(t,.481f,1))*amp;
        float r=Math.Clamp((cue.Radius+.85f)*54,76,201)*z*(.62f+.46f*Gate(t,0,.4f));
        var tint=b?CurtainRed:IonGold;
        var p=feet-new Vector2(0,r*.29f);
        PowerQuad(PowerField.Lens,p,new Vector2(1.13f*r,.871f*r),age,a*(b?.944f:.764f),
            new(1,6,.27f,PowerStrength),new(tint,0),new(b?IonGold:HotWhite,0));
        Renderer.BeginAdditive();
        for(int k=0;k<3;k++)
        {
            float f=t*1.87f-k*.196f;
            if(f<0||f>1)continue;
            float rad=(.73f+.69f*f)*r;
            Orbit(feet,rad,rad*.48f,3.1f*z,tint,(1-f)*a);
        }
        if(t<.657f)
        {
            for(int j=0;j<7;j++)
            {
                var (s,c)=MathF.SinCos(j*.8976f+age);
                Vector2 origin=feet+new Vector2(c*r,s*r*.456f);
                if(b)ElectricArc(origin,p+new Vector2(0,-r*.678f),z*1.55f,CurtainRed,a,.151f,
                    j*311+(int)(age*18),PowerQuality.PowerDetail>2?1:0,17);
                else Ribbon(origin,origin-new Vector2(0,.658f*r),3.1f*z,tint,.55f*a);
            }
        }
        Aura(feet,r*1.45f,.72f*r,tint,.531f*a);
        PowerSparks(feet,age,4924,PowerOptions.Fragments/2,142,1.31f,tint,a);
        Renderer.EndAdditive();
    }

    private void DrawCoat(IDamageable subject,PowerView.Coat coat)
    {
        var p=_power!;
        float age=p.Now-coat.Start;
        float end=coat.End-p.Now;
        float z=Zoom;
        Vector2 ground;
        float r;
        if(subject is Unit u)
        {
            var feet=RawFeetPosition(u);
            ground=new(feet.X,feet.Y);
            r=z*(u.IsNaval?65:u.IsVehicle?37:20);
        }
        else if(subject is Structure b)
        {
            ground=PowerPoint(b.CenterX,b.CenterY);
            r=(b.Width+b.Height)*16.7f*z;
        }
        else return;
        if(!InPowerView(ground,r*1.91f,r*2.17f))return;
        float a=Gate(age,0,.14f)*Gate(end,0,.36f);
        float impact=p.Now-coat.Hit;
        float span=PowerOptions.Feedback;
        bool hit=impact>=0 && impact<span;
        bool classic=p.B;
        float response=hit?(1-Gate(impact,0,span))*(classic?PowerCurves.Armor(impact/span):1):0;
        Vector3 color=classic?CurtainRed:IonGold;
        var c=ground-new Vector2(0,r*.456f);
        float pulse=.82f+.18f*MathF.Sin(age*4.26f+subject.Id);
        if(!classic || subject is Structure || hit)
            PowerQuad(PowerField.Lens,c,new Vector2(r*1.16f,r*.931f),age,
                a*(classic?.085f+.23f*response:.45f+.18f*pulse),
                new(1,3.17f,response,PowerStrength),new(color,0),new(classic?IonGold:HotWhite,0));
        Renderer.BeginAdditive();
        Orbit(ground,r,.46f*r,1.67f*z,color,a*(classic?.577f:.912f));
        if(!classic)
        {
            Orbit(c,r*1.1f,.54f*r,1.6f*z,HotWhite,.89f*a,.37f,age*3.63f,1.92f,23);
            Orbit(c,r*1.1f,.54f*r,1.6f*z,IonGold,.96f*a,.37f,age*3.63f+MathF.PI,1.92f,23);
        }
        Aura(ground,1.49f*r,r*.744f,color,a*(classic?.1f+.10f*response:.21f+.07f*pulse+.24f*response));
        if(hit)
        {
            var dir=PowerPoint(coat.From.X,coat.From.Y)-c;
            float l=dir.Length();
            if(l<.012f)dir=Vector2.UnitX;else dir/=l;
            Vector2 contact=c+dir*new Vector2(.88f*r,.731f*r);
            Aura(contact,24*z,22*z,HotWhite,response);
            Orbit(contact,r*impact*1.41f,r*impact,1.31f*z,color,response);
            PowerSparks(contact,impact,subject.Id*79,PowerOptions.Fragments/4,135,span,color,a);
        }
        if(end<.42f)PowerSparks(ground,.42f-end,subject.Id*53,18,55,.56f,color,a);
        Renderer.EndAdditive();
    }
}
#endif
