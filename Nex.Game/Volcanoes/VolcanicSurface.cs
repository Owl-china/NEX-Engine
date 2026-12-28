#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;
using static Nex.Engine.SpriteRenderer;
using static Nex.App.TemperateHd.Chunk;

namespace Nex.App;

internal sealed partial class VolcanicTerrain
{
    Texture? joints;

    // Two strips share a cut profile. The left one is porous, cooled
    // rock and the right one its emissive core. A common edge at the ends
    // lets adjacent tapered sections meet, even around a sharp bend.
    internal static byte[] JointPixels()
    {
        const int half=64,rows=512;
        byte[] rgba=new byte[half*2*rows*4];
        for(int j=0;j<rows;j++)
        for(int i=0;i<half;i++)
        {
            float x=(i+.5f)/32-1,cap=Ease(Min(j%32,31-j%32)/5f);
            float coverage=Ease((.96f-Abs(x))*6);
            float flake=Noise3(i*.67f,j*.84f,771);
            float fracture=Noise3(i*.19f,j*.28f,254);
            float ridge=Noise3(i*.06f,j*.091f,447);
            float groove=Noise3(8,j*.155f,265)+.43f*Noise3(7,j*.51f,711);
            float offset=x+cap*(.136f*groove+.051f*fracture+.036f*flake);
            float span=Abs(offset);
            float channel=span-cap*(.071f*fracture+.049f*flake+.053f*ridge);
            float face=Ease((channel-.16f)*6)*Ease((.79f-channel)*3.2f);
            float crack=Ease((.201f-channel)*14);
            float fleck=Sat(.65f+.43f*fracture+.15f*flake+.18f*ridge);
            float plate=Sat(.053f+face*(.08f+.25f*fleck+.079f*offset)+.023f*flake);
            int a=(j*half*2+i)*4,b=a+half*4;
            rgba[a]=Pack(plate*255+face*7);
            rgba[a+1]=Pack(plate*201);
            rgba[a+2]=Pack(plate*202+6);
            rgba[a+3]=Pack(255*coverage*Ease((.84f-span+.106f*ridge)*2.4f)*(.63f+.31f*(1-face)));
            float heat=Sat(.34f+.37f*crack+.27f*fracture+.14f*flake+.21f*ridge+.12f*groove);
            float shell=Ease((.63f-channel)*2.2f);
            rgba[b]=Pack(162+93*Ease(heat*2));
            rgba[b+1]=Pack(12+177*heat*heat);
            rgba[b+2]=Pack(3+46*heat*heat*heat);
            rgba[b+3]=Pack(255*coverage*Sat(.55f*shell*shell+.77f*crack)*(.72f+.35f*fleck));
        }
        return rgba;
    }

    void MoltenJoint(GroundView g,FaultLine[] lines,float power,float phase,bool steep)
    {
        joints??=Texture.FromLinearPixels(128,512,JointPixels());
        float time=Activity.FlowTime;
        for(int pass=0;pass<2;pass++)
        foreach(ref readonly var line in lines.AsSpan())
        {
            V a=g.Project(line.A),b=g.Project(line.B);
            var axis=b-a;
            float length=axis.Length();
            if(length<.02f)continue;
            float w=line.Width*g.Z;
            float p=line.Progress;
            float k=steep?10.3f:4.82f;
            float m=phase+time*(steep?3.2f:1.43f);
            float pulse=.54f+.33f*Sin(m-k*p)+.13f*Sin(m*1.98f-1.81f*k*p);
            float next=.54f+.33f*Sin(m-k*line.End)+.13f*Sin(m*1.98f-1.81f*k*line.End);
            float local=steep?.56f+.35f*pulse+.19f*Activity.Surge:1-.62f*p;
            float gain=power*local*(.75f+.47f*Rand(line.Key+27));
            float width=Max(.54f*g.Z,w)*(steep?2.74f:2.37f)+.18f;
            V normal=new V(-axis.Y,axis.X)*(width/length);
            V head=normal*(.83f+.37f*Rand(line.Key+61));
            V tail=normal*(.74f+.47f*Rand(line.Key+9));
            a-=axis*.101f;
            b+=axis*.103f;
            uint Color(float f)
            {
                if(pass==0)return Tint(1,1,1,steep?.55f:.97f);
                float lit=gain*(.66f+f*.83f);
                return Tint(.78f+.38f*lit,.62f+.41f*lit,.47f+.32f*lit,lit*1.19f);
            }
            float v=((line.Key&15)*32+.5f)/512;
            if(pass==1 && quality.VolcanicScatter)
                g.R.FillGlow(a.X,a.Y,w*(steep?3.64f:4.71f),w*(steep?4.16f:2.42f),
                    1,.19f,.025f,(.056f+.17f*pulse)*gain,10);
            g.R.DrawGradientQuad(joints,.004f+.5f*pass,v,.496f+.5f*pass,v+31f/512,
                a-head,a+head,b+tail,b-tail,Color(pulse),Color(next));
        }
    }

    void DrawSurface(GroundView g)
    {
        float t=Activity.FlowTime,rest=1-.64f*Activity.Cold;
        float stress=rest*(.53f+.37f*Activity.Heat+.64f*Activity.Surge+.19f*Activity.BuildUp);
        foreach(var fissure in Fissures)
        {
            var root=fissure.Root;
            V p=g.Project(root.Position);
            if(!g.Sees(p,226,173))continue;
            float phase=Rand(root.Key)*Tau;
            float pulse=1+.26f*Sin(1.16f*t+phase)+.13f*Cos(3*t+phase);
            float r=root.Size*g.Z;
            if(Fx.Cracks>0)
            {
                float glow=Fx.Cracks*Luminosity*stress*pulse*(.52f+.63f*Rand(root.Key+45));
                g.R.FillGlow(p.X,p.Y,r*42,r*15,.97f,.19f,.012f,.28f*glow,15);
                MoltenJoint(g,fissure.Branches,glow,phase,false);
            }
            if(Fx.Steam<=0)continue;
            // A chipped lip stays visible even between puffs.
            g.R.FillGlow(p.X,p.Y,14*r,6.1f*r,.117f,.07f,.09f,.86f,12);
            g.R.AddCircle(p.X,p.Y,4.4f*r,1.98f*r,.08f,.041f,.033f,.89f,7);
            g.R.FillGlow(p.X,p.Y,5.6f*r,2.37f*r,1,.35f,.028f,stress*Luminosity);
            for(int i=0;i<13;i++)
            {
                int k=root.Key+i*101;
                float a=Rand(k+13)*Tau;
                float d=4.3f+6*Sq(Rand(k+53));
                var off=new V(Cos(a)*d,Sin(a)*d*.48f)*r;
                float shard=(.51f+1.83f*Sq(Rand(k+17)))*r;
                BasaltShard(g.R,p+off,shard,a,.39f*stress*Luminosity);
            }
        }
        foreach(var bank in Banks)
        {
            var p=g.Project(bank.Impact);
            if(!g.Sees(p,162,226))continue;
            float phase=Rand(bank.Key+6)*Tau;
            if(Fx.Seep>0)
            {
                V lip=g.Project(bank.Lip);
                float wave=Sat(.51f+.45f*Sin(.79f*t+phase)+.13f*Sin(2.7f*t+phase));
                float power=Fx.Seep*(.43f+wave*1.16f)*stress*Luminosity;
                MoltenJoint(g,bank.Stream,power,phase,true);
                float w=bank.Width*g.Z;
                g.R.FillGlow(lip.X,lip.Y,w*3.4f,w*2.1f,1,.19f,.02f,power*.32f,12);
                g.R.FillGlow(p.X,p.Y,w*6.2f,w*2.7f,1,.42f,.026f,power*.84f,16);
                // Alternating slugs follow the exact same polyline as the flow.
                for(int j=0;j<2;j++)
                {
                    float q=Unit(t*.71f+phase+j*.5f);
                    float pos=Sq(q)*bank.Stream.Length;
                    var line=bank.Stream[(int)pos];
                    var point=g.Project(V.Lerp(line.A,line.B,Unit(pos)));
                    g.R.FillGlow(point.X,point.Y,w*.76f,w*2.35f,1,.78f,.16f,power*Sin(q*PI),8);
                    if(q<.41f)Ripple(g,p,bank.Key,w*3.1f,q*2.44f,power*.66f*Fx.Spray);
                }
            }
            if(Fx.Stones>0)Rockfall(g,bank);
        }
    }

    static void BasaltShard(SpriteRenderer r,V p,float radius,float angle,float fire)
    {
        var (sn,cs)=SinCos(angle);
        V x=new V(cs,sn)*radius,y=new V(-sn,cs)*radius;
        V a=p-x*.98f-y*.35f,b=p+x*.12f-y*1.19f,c=p+x*.9f-y*.33f,
            d=p+x*.64f+y*.84f,e=p-x*.75f+y*.69f,o=p-x*.23f-y*.26f;
        void Face(V v,V u,float brightness)
        {
            float light=Sat(.17f+.37f*(v.Y+u.Y-2*p.Y)/radius)*fire;
            r.FillTriangle(v.X,v.Y,u.X,u.Y,o.X,o.Y,.32f*brightness+light,
                .28f*brightness+.23f*light,.31f*brightness+.052f*light,1);
        }
        Face(a,b,1.26f);Face(b,c,.92f);Face(c,d,.37f);Face(d,e,.49f);Face(e,a,.73f);
    }

    void Rockfall(GroundView g,Bank bank)
    {
        int key=bank.Key;
        float period=Fx.StonePeriod*(.78f+.50f*Rand(key+19));
        float cycles=Activity.FlowTime/period+Rand(key+40);
        DropCluster(Unit(cycles)*period,unchecked(key+973*(int)Floor(cycles)),1);
        if(Activity.Waveform is {} wave)
        {
            for(int i=wave.Beats.Count-1;i>=0;i--)
            {
                var beat=wave.Beats[i];
                float elapsed=Activity.Age-beat.Time;
                if(elapsed>3.5f)break;
                if(elapsed<0 || Rand(key+179*i+32)>beat.Intensity*.71f)continue;
                DropCluster(elapsed-.45f*Rand(key+5),key+257*i+13,1.25f);
            }
        }

        void DropCluster(float time,int seed,float scale)
        {
            if(time<0 || time>2.96f)return;
            for(int n=0;n<quality.WeatherCount(Fx.Stones);n++)
            {
                int s=seed+n*523;
                float age=time-.39f*Rand(s+11);
                if(age<0)continue;
                float dir=Rand(s+3)>.5f?1:-1;
                float x=dir*(6+12*Rand(s+51));
                V start=bank.Lip+new V(x,4*Rand(s+21)-4);
                V hit=bank.Impact+new V(x+dir*(6+17*Rand(s+17)),5+10*Rand(s+13));
                if(Distance(hit.X,hit.Y)>-19 || Distance(hit.X,hit.Y+rise)>-15)continue;
                float h=hit.Y-start.Y;
                float duration=Sqrt(h/165f)*(.86f+.23f*Rand(s+7));
                float q=age/duration;
                float radius=(2.9f+2.66f*Rand(s+23))*g.Z*scale*(n==0?1:.69f);
                V b=g.Project(hit);
                if(q>=1)
                {
                    Splash(g,b,s,radius*2.41f,age-duration,scale,11);
                    continue;
                }
                V pos=g.Project(new V(float.Lerp(start.X,hit.X,q),start.Y+(h+15)*q*q-15*q));
                float shadow=Ease((q-.56f)*2.4f);
                g.R.FillGlow(b.X,b.Y,radius*(3-shadow),radius*(1.4f-.5f*shadow),.15f,.038f,.019f,.83f*shadow,10);
                if(quality.VolcanicAshDetail)
                {
                    V src=g.Project(start);
                    Puff(g,src+new V(q*12,-q*14)*g.Z,radius*(1+q*2),s,.51f*(1-q),.22f,.06f,false);
                }
                BasaltShard(g.R,pos,radius,dir*q*(4+5*Rand(s+87)),q*q*.99f*Luminosity);
            }
        }
    }
}
#endif
