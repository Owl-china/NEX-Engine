#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static int BoltSeed(Effect e) => unchecked((int)(e.X*917+e.Y*1831));

    private Vector2 BoltOrigin(Effect e)
    {
        float side=ClassicPower?43:84;
        int seed=BoltSeed(e);
        var q=PowerPoint(e.X,e.Y);
        return q+new Vector2((PowerHash(seed)-.5f)*side,-PowerOptions.Lift*(.83f+PowerHash(seed+7)*.26f))*Zoom;
    }

    private float BoltEnergy(Effect e)
    {
        float u=e.Age/Math.Max(.01f,e.Duration);
        float t=Math.Min(1,u*2.05f);
        float flash=ClassicPower?((Math.Abs(BoltSeed(e))%3) switch {
            0=>PowerCurves.Bolt1(t),1=>PowerCurves.Bolt2(t),_=>PowerCurves.Bolt3(t)}) :
            .57f+.55f*MathF.Pow(MathF.Cos(t*6.34f),2);
        return (1-Gate(u,.27f,.92f))*flash;
    }

    private void DrawPowerBolt(Effect e)
    {
        var ground=PowerPoint(e.X,e.Y);
        var top=BoltOrigin(e);
        float z=Zoom;
        if(!InPowerView(ground,160*z,(PowerOptions.Lift+201)*z))return;
        float t=e.Age,u=t/Math.Max(.01f,e.Duration);
        float a=BoltEnergy(e)*PowerStrength;
        float after=ClassicPower?PowerCurves.Scorch(u)*(1-u):MathF.Exp(-u*2.54f);
        int seed=BoltSeed(e), anim=seed+187*(int)(u*(ClassicPower?3:6));
        Vector3 c=ClassicPower?new(.68f,.49f,1):ElectricBlue;
        Renderer.BeginAdditive();
        Aura(ground,105*z,52*z,c,(.46f*a+.42f*after));
        Aura(ground,44*z,21*z,Vector3.One,.64f*a);
        float r=(14+51*MathF.Sqrt(u))*z;
        Orbit(ground,r,.47f*r,2*z,c,after*.83f);
        float size=ClassicPower?2.24f:2.94f;
        if(a>.008f)
        {
            ElectricArc(top,ground,z*size,c,a*1.18f,ClassicPower?.086f:.147f,anim,
                PowerQuality.PowerBranches(PowerOptions.Branches),32);
            var mid=Vector2.Lerp(top,ground,.46f);
            Aura(mid,39*z,93*z,c,.23f*a);
            Aura(top,107*z,64*z,c,.59f*a);
            if(!ClassicPower && PowerQuality.PowerDetail>=2)
            {
                ElectricArc(top+new Vector2(z*45,-6*z),ground,z*1.25f,PolarWhite,a*.71f,.173f,anim+101,2,24);
                for(int j=0;j<3;j++)
                {
                    float angle=PowerHash(seed+j+399)*MathF.Tau;
                    var end=ground+new Vector2(53*MathF.Cos(angle),20*MathF.Sin(angle))*z;
                    ElectricArc(ground,end,.81f*z,c,a*.74f,.21f,anim+31*j,0,9);
                }
            }
            Aura(ground,21*z,15*z,PolarWhite,.94f*a);
        }
        PowerSparks(ground,t,seed,PowerOptions.Fragments/3,134,.43f,ClassicPower?IonGold:PolarWhite,1);
        Renderer.EndAdditive();
    }

    private void PowerCloud(WeatherStormState storm)
    {
        float t=storm.Elapsed,z=Zoom;
        float width=z*Math.Max(226,(GameWorld.CloudRadius+2.63f)*43)*PowerOptions.Radius;
        float h=width*.416f;
        Vector2 basePt=PowerPoint(storm.X,storm.Y);
        var center=basePt-new Vector2(0,PowerOptions.Lift*1.21f*z);
        if(!InPowerView(center,width*1.25f,h+PowerOptions.Lift*z))return;
        float gather=Gate(t,.03f,Math.Clamp(GameWorld.StormWarning,.7f,2.32f));
        float fade=Gate(storm.Duration-t,0,1.86f)*Gate(t,0,.73f);
        bool b=ClassicPower;
        float time=(t/storm.Duration);
        float spec=b?PowerCurves.Cloud(time):.74f;
        if(b)width*=.873f+.168f*PowerCurves.CloudSpan(time);
        Span<Vector2> origins=stackalloc Vector2[3];
        Span<float> lights=stackalloc float[3];
        origins.Clear();lights.Clear();
        foreach(var e in _world.Effects)
        {
            if(e.Kind!=EffectKind.Lightning)continue;
            var p=(BoltOrigin(e)-center)/new Vector2(width,-h*2/1.06f);
            if(MathF.Abs(p.X)>1.24f || MathF.Abs(p.Y)>.70f)continue;
            int k=lights[0]<lights[1]?0:1;
            if(lights[2]<lights[k])k=2;
            float energy=BoltEnergy(e);
            if(energy>lights[k]){lights[k]=energy;origins[k]=p;}
        }
        if(!b)
        {
            int count=PowerQuality.ParticleCount(PowerOptions.Rain);
            float length=PowerOptions.Lift*z*1.34f;
            for(int j=0;j<count;j++)
            {
                float p=PowerHash(j+27)+t*(1.59f+PowerHash(j)*.87f);
                float y=(p-MathF.Floor(p))*length;
                float x=(PowerHash(j*41)-.5f)*width*1.94f;
                Vector2 a=center+new Vector2(x-.21f*y,y+x*.09f);
                Ribbon(a,a+new Vector2(-3,14)*z,.71f*z,PolarWhite,.43f*fade*PowerHash(j+828));
            }
        }
        Renderer.BeginAdditive();
        var c=b?new Vector3(.75f,.55f,1):ElectricBlue;
        for(int j=0;j<3;j++)
            if(lights[j]>.01f)
                Aura(center+origins[j]*new Vector2(width,-h*2/1.06f),width*.44f,h*.72f,c,lights[j]*.43f);
        Renderer.EndAdditive();
        PowerQuad(PowerField.Cloud,center,new Vector2(width,h),t,fade*(b?.913f:.93f),
            new(gather,spec,lights[2],PowerStrength),new(origins[0],origins[1].X,origins[1].Y),
            new(origins[2],lights[0],lights[1]));
        // Coronae peek through the front of the cloud at the exact strike origins.
        Renderer.BeginAdditive();
        for(int j=0;j<3;j++)
        {
            float v=lights[j]*fade;
            if(v<.03f)continue;
            var p=center+origins[j]*new Vector2(width,-h*2/1.06f);
            Aura(p,66*z,45*z,c,v*.58f);
            if(PowerQuality.PowerDetail>0)
                ElectricArc(p-new Vector2(39,-5)*z,p+new Vector2(36,-19)*z,z,c,v*.62f,.22f,(int)(t*13)+j*301,1,15);
        }
        Renderer.EndAdditive();
    }

    private void SiloTrail(Vector2 head,float phase,bool up)
    {
        float z=Zoom,sign=up?1:-1;
        float age=up?phase:1-phase;
        float power=ClassicPower?PowerCurves.Jet(phase):1;
        Vector2 nozzle=head+new Vector2(0,sign*26*z);
        float a=Gate(age,0,.11f)*PowerStrength;
        float length=z*(up?68:111)*(.82f+.35f*power);
        if(!InPowerView(nozzle,97*z,length*2))return;
        Vector3 tint=ClassicPower?new(1,.24f,.047f):IonGold;
        for(int j=0;j<12+PowerQuality.PowerDetail*4;j++)
        {
            float k=age*2.61f+j*.107f;
            k-=MathF.Floor(k);
            float w=z*(7+22*k)*(ClassicPower?.57f+PowerCurves.Puff(k)*.74f:1);
            var p=nozzle+new Vector2(MathF.Sin(3.13f*j)*w*k*.51f,length*k*1.64f*sign);
            Aura(p,w,w*1.21f,new(.44f,.4f,.39f),(1-k)*.42f*a);
        }
        Renderer.BeginAdditive();
        Aura(nozzle,21*z,29*z,tint,.83f*a);
        Filament(nozzle,nozzle+new Vector2(0,length*sign),6.4f*z,tint,.76f*a);
        Ribbon(nozzle,nozzle+new Vector2(0,length*.45f*sign),3.2f*z,HotWhite,a);
        if(!up)Aura(head+new Vector2(0,19*z),32*z,30*z,tint,a);
        Renderer.EndAdditive();
    }

    private void DrawPayload(PowerSignal cue,float age)
    {
        float t=age*7.6f/PowerOptions.PlumeSeconds;
        float z=Zoom,ratio=Math.Clamp(cue.Radius/4f,.79f,1.37f);
        float s=23.3f*z*PowerOptions.PlumeScale*ratio;
        var p=PowerPoint(cue.X,cue.Y);
        if(!InPowerView(p,19*s,26*s))return;
        var white=new Vector3(1,.94f,.77f);
        var flame=new Vector3(1,.31f,.031f);
        var sunset=new Vector3(1,.63f,.16f);
        float fall=Gate(7.6f-t,0,2.08f);
        float intensity=PowerStrength;
        bool b=ClassicPower;
        float peak=Gate(t,0,.05f)*(1-Gate(t,.071f,.615f));
        float hit=1-Gate(t,.024f,1.45f);
        float front=1-MathF.Exp(-1.34f*t);
        float dist=s*(.42f+18.71f*front);
        float opacity=Gate(t,.0f,.087f)*(1-Gate(t,.54f,2.24f));
        if(opacity>.001f)
        {
            PowerQuad(PowerField.Lens,p,new Vector2(dist,dist*.5f),t,opacity*.93f,new(2,13*z,0,0),
                new(b?sunset:white,0),default,true);
            float r=dist*.831f;
            Orbit(p,r,.5f*r,MathF.Max(1,2*z),white,.65f*opacity);
        }
        for(int j=0;j<PowerQuality.ParticleCount(44);j++)
        {
            float theta=j*2.39996f;
            float f=(.47f+PowerHash(j+71)*.33f)*(.55f+.45f*Gate(t,0,1));
            float r=dist*f;
            float w=s*(.76f+1.39f*PowerHash(71*j))*Gate(t,0,.61f);
            var q=p+new Vector2(MathF.Cos(theta)*r,MathF.Sin(theta)*r*.49f-t*s*(.34f+PowerHash(122+j)*.69f));
            Aura(q,w,w*.73f,b?new(.55f,.287f,.1f):new(.427f,.393f,.36f),.65f*Gate(t,0,.23f)*(1-Gate(t,.68f,3.81f)));
        }
        float u=Math.Clamp(t/6.87f,0,1);
        float flux=b?PowerCurves.Fire(u):.84f;
        Renderer.BeginAdditive();
        Aura(p,s*13,s*6.84f,flame,(.51f*flux+.38f*hit)*fall);
        Aura(p,s*7,s*3.44f,sunset,.94f*hit);
        PowerSparks(p,t,471,PowerOptions.Fragments,321,2.17f,IonGold,1.13f);
        if(PowerQuality.PowerDetail>=2)PowerSparks(p,t-.26f,137,PowerOptions.Fragments/2,207,2.82f,HotWhite,.78f);
        Renderer.EndAdditive();
        var cap=p-new Vector2(0,8*s);
        PowerQuad(PowerField.Plume,cap,new Vector2(12*s,16*s),t,fall,
            new(PowerCurves.Ball(t/.442f),flux,PowerCurves.Rise(u),PowerCurves.Spread(u)),new(intensity,0,0,0));
        if(!b && t>.25f && t<2.82f)
        {
            for(int j=0;j<2;j++)
            {
                float local=t-.274f-j*.417f;
                float a=Gate(local,0,.34f)*(1-Gate(local,.68f,1.96f));
                if(a<.001f)continue;
                float r=s*(1.02f+8.93f*(1-MathF.Exp(-local*1.79f)));
                var center=p-new Vector2(0,s*(1.29f+2.95f*local+2.04f*j));
                PowerQuad(PowerField.Lens,center,new Vector2(r,.38f*r),t,a*(j==0?.76f:.53f),
                    new(3,0,0,0),new(.97f,.947f,.899f,0));
            }
        }
        float tail=Gate(t,2.56f,5.57f)*fall;
        Renderer.BeginAdditive();
        Aura(p,s*10,s*8,white,peak*.96f*intensity);
        Aura(p,s*3.54f,s*3.1f,white,hit);
        Aura(p-new Vector2(0,s*7),s*9,s*9,flame,hit*.43f);
        if(tail>.002f)
        {
            var acid=new Vector3(.41f,1,.16f);
            Aura(p,s*8.5f,s*4.3f,acid,(b?.44f:.28f)*tail);
            for(int j=0;j<PowerQuality.ParticleCount(64);j++)
            {
                float v=PowerHash(181+j)+t*(.64f+PowerHash(j+41)*.44f);
                v-=MathF.Floor(v);
                float r=PowerHash(69+j*17)*s*6.24f;
                Vector2 q=p+new Vector2(r*MathF.Cos(j*2.4f),r*MathF.Sin(j*2.4f)*.5f-v*v*3.92f*s);
                Aura(q,s*.093f,s*.172f,acid,MathF.Sin(v*MathF.PI)*tail);
            }
        }
        Renderer.EndAdditive();
        if(peak>.002f)
        {
            float proximity=1-Gate(Vector2.Distance(p,new(Width*.5f,Height*.5f)),Width*.25f,Width*.79f);
            Renderer.Fill(0,0,Width,Height,1,.925f,.73f,peak*PowerOptions.Flash*proximity);
        }
    }
}
#endif
