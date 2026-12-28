#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;
using static Nex.Engine.SpriteRenderer;

namespace Nex.App;

internal sealed partial class VolcanicTerrain
{
    // The sub-vents share the incoming pressure wave. A small fixed delay
    // gives them independent launch times without forking the eruption clock.
    void DrawJet(GroundView g,Hotspot vent)
    {
        V root=g.Project(vent.Position);
        int key=vent.Key;
        float r=vent.Size*g.Z;
        float delay=Fx.Travel*(.81f*Rand(key+83)+.19f*Rand(key+13));
        float time=Activity.Time;
        float warning=Activity.Warning;
        float pulse=.58f+.42f*Sin(time*10+key%113);
        float pre=.23f*Activity.Unrest+warning*(.48f+.5f*pulse)+Activity.BuildUp*.91f;
        float after=Activity.Heat*.52f;
        float light=Luminosity*(pre+after+.85f*Activity.Pressure);
        if(light>.01f)
        {
            g.R.BeginAdditive();
            g.R.FillGlow(root.X,root.Y,r*2.65f,r*1.51f,1,.24f,.015f,light*.26f);
            g.R.FillGlow(root.X,root.Y,r*.76f,r*.39f,1,.52f,.035f,light*.71f);
            g.R.EndAdditive();
        }
        if(Activity.Waveform is not {} program)return;
        float age=Activity.Age-delay;
        if(Fx.Jet>0 && pre>.15f)
        {
            float factor=Unit(time*1.62f+Rand(key+1));
            Splash(g,root,key,r*.27f,factor*.81f,pre*.87f,17);
        }
        if(age<0)return;
        for(int i=program.Beats.Count-1;i>=0;i--)
        {
            var beat=program.Beats[i];
            float elapsed=age-beat.Time;
            if(elapsed<0)continue;
            if(elapsed>beat.Span+6.5f)continue;
            int id=unchecked(key+76543*i+837*Activity.Events);
            float strength=beat.Intensity*(.62f+.57f*Rand(key+99));
            float unit=r*(.69f+.31f*strength);
            if(Fx.Smoke>0 && program.Column>0)
                AshColumn(g,root,id,unit,elapsed,beat.Span,strength,program.Column);
            if(Fx.Jet<=0 || elapsed>beat.Span+3.21f)continue;
            float head=Ra2Game.WaveTrain.PressureAt(elapsed,beat.Span,strength);
            float height=unit*Fx.Jet*(2.06f+1.37f*strength);
            if(head>.005f)
            {
                // Projected bounce light stays on the surrounding slope.
                g.R.BeginAdditive();
                g.R.FillGlow(root.X,root.Y-unit*.44f,unit*2.13f,unit*1.86f,1,.22f,.008f,head*.52f*Luminosity,24);
                g.R.FillGlow(root.X,root.Y-height*.34f,unit*1.13f,height*.82f,1,.19f,.018f,head*.60f*Luminosity,22);
                g.R.EndAdditive();
            }
            Fountain(g,root,id,unit,height,elapsed,beat.Span);
            if(Fx.Drops>0)Ejecta(g,root,id,unit,height,elapsed,beat.Span,strength,beat.Count);
        }
    }

    void AshColumn(GroundView g,V root,int key,float radius,float elapsed,float span,float strength,float column)
    {
        int count=8+quality.ParticleCount(18);
        float gain=Fx.Smoke*column;
        for(int i=0;i<count;i++)
        {
            int seed=unchecked(key+i*103);
            float life=2.83f+2.06f*Rand(seed+21);
            float age=elapsed-(span+.71f)*(i+.52f*Rand(seed))/count;
            if(age<=0 || age>=life)continue;
            float t=age/life;
            float swirl=Rand(seed+8)*Tau;
            float spread=Rand(seed+4)-.5f;
            float angle=swirl+t*4.3f;
            float dx=radius*((.51f+2.36f*t)*spread+(.13f+.71f*t)*Sin(angle))+Fx.Wind*age*g.Z*.83f;
            float dy=radius*(.14f+t*(6.2f+3.5f*Rand(seed+7))*(1.48f-.48f*t));
            float width=radius*(.30f+1.66f*t+.63f*Sin(t*PI))*(.65f+.56f*Rand(seed+13));
            float fade=Ease(t*6.4f)*Ease((1-t)*1.45f);
            float glow=Ease(1-t*2.6f)*(.63f+.54f*Activity.Pressure)*Luminosity;
            float opacity=Min(.88f,gain*fade*(.26f+.41f*strength)*(.71f+.41f*Rand(seed+3)));
            float shade=.57f+.31f*Rand(seed+34)+.17f*t;
            Puff(g,root+new V(dx,-dy),width,seed,opacity,shade,glow,true);
        }
    }

    Texture? flowingLava; // Borrowed from DrawSea. Owned by the scene.
    void Fountain(GroundView g,V root,int key,float radius,float height,float elapsed,float span)
    {
        if(elapsed>span+.61f || height<1)return;
        float Pressure(float delay)=>Ra2Game.WaveTrain.PressureAt(elapsed-delay,span,1);
        var wave=new Vector4(Pressure(0),Pressure(.18f),Pressure(.36f),Pressure(.54f));
        float half=radius*(1.16f+.27f*Rand(key+54));
        float lean=.4f*(Rand(key+31)-.5f);
        var rect=new Vector4(root.X-half,root.Y-height*.946f,half*2,height);
        if(flowingLava!=null && g.R.DrawLavaJet(flowingLava,rect,80+173*Rand(key),elapsed,lean,wave))return;
        // Basic render path with no shader dependency, using the same delay.
        int n=28+quality.ParticleCount(34);
        for(int i=0;i<n;i++)
        {
            int id=key+i*31;
            float q=Unit(elapsed*1.85f+Rand(id));
            float push=Pressure(q*.54f);
            float lift=(2*q-q*q)*(.47f+.53f*Rand(id+11));
            float side=(Rand(id+51)-.5f)*(.51f+.88f*q)+lift*lean;
            V p=root+new V(side*radius,-lift*height);
            float w=radius*(.095f+.15f*Rand(id+3))*(1-.79f*q);
            float alpha=push*Ease((1-q)*3.4f);
            g.R.FillGlow(p.X,p.Y,w*1.65f,w*3.12f,1,.42f,.07f,alpha,10);
            g.R.FillGlow(p.X,p.Y,w*.84f,w*1.91f,1,.94f,.36f,alpha*(1-.41f*q),9);
        }
    }

    void Ejecta(GroundView g,V root,int key,float radius,float height,float elapsed,float span,float force,int bombs)
    {
        int count=quality.WeatherCount(Math.Min(Fx.Drops,Math.Max(9,bombs*18)));
        float speed=Sqrt(Fx.Jet);
        for(int i=0;i<count;i++)
        {
            int seed=unchecked(key+3511*i);
            float launch=(i+.99f*Rand(seed+32))/count*.86f*span;
            float age=elapsed-launch;
            if(age<=0)continue;
            float scale=.25f+1.12f*Rand(seed+13);
            float life=Min(2.79f,(.68f+.92f*scale)*speed);
            float t=age/life;
            if(t>=1)continue;
            float v=4*t*(1-t);
            var (sn,cs)=SinCos(Tau*Rand(seed+23));
            float distance=(.57f+3.33f*Rand(seed+8))*radius*speed;
            V dir=new V(cs,.39f*sn)*distance+new V(.26f*Fx.Wind*g.Z*life,0);
            float maxHeight=height*scale*(.49f+.79f*Rand(seed+9));
            float previous=Max(0,t-.033f);
            V p=root+dir*t-new V(0,v*maxHeight);
            V tail=root+dir*previous-new V(0,previous*(1-previous)*4*maxHeight);
            float w=radius*(.010f+.046f*Sq(Rand(seed+29)))*(.71f+.43f*force);
            float glow=Sat(1.25f-.97f*t+.21f*Rand(seed+11));
            float alpha=Ease((1-t)*6);
            Drop(g,p,tail,w,glow,alpha);
            if(w>g.Z*1.35f && t>.19f && quality.VolcanicScatter)
                BasaltShard(g.R,p,w*.54f*Ease((t-.19f)*4)*alpha,t*14,glow);
        }
    }
}
#endif
