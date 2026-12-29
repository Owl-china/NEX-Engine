#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

internal sealed partial class VolcanicTerrain
{
    readonly record struct GroundView(SpriteRenderer R,V Offset,float Z,int Width,int Height)
    {
        internal V Project(V p)=>Offset+p*Z;
        internal bool Sees(V p,float rx,float ry)=>p.X>=-rx*Z && p.X<=Width+rx*Z &&
            p.Y>=-ry*Z && p.Y<=Height+ry*Z;
    }
    float Luminosity=>Rules.Glow*.01f;
    readonly uint[] meltTones=new uint[256];
    readonly BubbleShape bubble;

    // 同一局气泡的分段、环带和三角形顺序固定。形变、热度、裂口和采样位置仍逐帧计算。
    internal sealed class BubbleShape
    {
        internal const int Levels=9;
        internal readonly record struct Sample(float Top,float Rim,float Light,float X,float Y,float Edge,float Fade);
        internal readonly Sample[] Profile;
        internal readonly float[] Angle,XY,UV;
        internal readonly uint[] Rgba;
        internal readonly int[] Triangles;

        internal BubbleShape(QualityLevel level)
        {
            int sides=8+4*(int)level, count=0;
            Angle=new float[sides];
            Profile=new Sample[sides*Levels];
            XY=new float[2*Profile.Length]; UV=new float[XY.Length];
            Rgba=new uint[Profile.Length];
            Triangles=new int[sides*(Levels-1)*6];
            for(int i=0;i<sides;i++)
            {
                float a=Angle[i]=PI+i*Tau/sides;
                (float sy,float cx)=SinCos(a);
                for(int j=0;j<Levels;j++)
                {
                    float u=j switch {0=>0,1=>.28f,2=>.51f,3=>.72f,4=>.87f,5=>.96f,6=>1.02f,7=>1.16f,_=>1.35f};
                    float top=Sqrt(Max(0,1-u*u)),w=Ease((u-.40f)*2.5f)*Ease((1.2f-u)*3);
                    float light=Max(0,-.49f*cx*u-.51f*sy*u+.69f*top);
                    Profile[i*Levels+j]=new(top,w,light,u*cx,u*sy,Ease((1-u)*3),j==8?0:j==7?.62f:1);
                    if(j==0)continue;
                    // 远侧环从外向内，近侧环从内向外，保留破裂时的遮挡关系。
                    int ring=i<sides/2?Levels-j:j;
                    int k=ring*sides+i, next=ring*sides+(i+1)%sides;
                    Triangles[count++]=k-sides; Triangles[count++]=k; Triangles[count++]=next;
                    Triangles[count++]=k-sides; Triangles[count++]=next; Triangles[count++]=next-sides;
                }
            }
        }
    }

    Texture? bubbleDetail;

    // A small linear mask from the actual basalt strip. It stretches with
    // the rising film, so the brittle plates break apart with the dome.
    internal static byte[] BubbleDetail(ReadOnlySpan<byte> skin)
    {
        byte[] pixels=new byte[256*256*4];
        for(int i=0;i<256*256;i++)
        {
            int k=i*4,m=k+256*4*41,n=4*((i*3+137)&255)+1024*(827+i/256*3);
            float fissure=(skin[m+1]+.26f*skin[n+1])/255f;
            float warmth=Ease((skin[m]*.49f+skin[n]*.21f+skin[m+3]*.22f)/122f-.11f+fissure*1.45f);
            float grain=skin[n+2]/255f;
            float red=Sat(.53f+.56f*warmth+.18f*grain+fissure*.31f);
            pixels[k]=Pack(255*red);
            pixels[k+1]=Pack(255*Sat(.32f+.60f*warmth+.24f*grain+fissure*.48f));
            pixels[k+2]=Pack(255*Sat(.59f+.29f*warmth+.39f*grain));
            pixels[k+3]=255;
        }
        return pixels;
    }

    // A dome rising from below the surface and a raised, broken annulus
    // after rupture. All shell vertices sample the map's calibrated tone LUT.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    void Dome(GroundView g,V p,int key,float radius,float age,float rise,float alpha)
    {
        if(radius<.44f || alpha<.012f)return;
        var crust=Ra2Game.BasaltSkin;
        if(quality.VolcanicScatter && bubbleDetail==null)
            bubbleDetail=Texture.FromLinearPixels(256,256,BubbleDetail(crust));
        float u0=.35f+.30f*Rand(key+31),v0=.36f+.28f*Rand(key+67);
        const int Levels=BubbleShape.Levels;
        int sides=bubble.Angle.Length;
        float[] shellXY=bubble.XY,shellUV=bubble.UV;
        var shellRGBA=bubble.Rgba;
        float phase=Rand(key)*Tau,opening=Ease((age-1)*5.1f),crown=Sin(PI*opening);
        for(int i=0;i<sides;i++)
        {
            float a=bubble.Angle[i];
            float grain=Rand(key+i*137);
            float jag=.94f+.045f*Sin(3*a+phase)+.046f*Sin(7*a+age*2)+.065f*grain;
            float rim=opening*(.34f+.6f*grain);
            for(int j=0;j<Levels;j++)
            {
                int k=j*sides+i;
                ref readonly var sample=ref bubble.Profile[i*Levels+j];
                float top=sample.Top,w=sample.Rim,light=sample.Light;
                float h=rise*top*(1-opening)+crown*w*(.26f+rim);
                float dx=sample.X*jag,dy=sample.Y*jag;
                int x=(int)(phase*79+dx*28),y=(int)(key%1737+dy*34+top*18+age*5);
                int m=((x&255)+256*(y&2047))*4;
                float rock=crust[m]/255f,crack=crust[m+1]/255f;
                float heat=.49f+.26f*light+.29f*rock+.38f*crack+.06f*Activity.Surge;
                heat-=.235f*Max(0,dy)*rise;
                if(j==5)heat-=.14f;
                if(j==6)heat=.74f+.32f*rock+.05f*Sin(phase+4*a);
                if(j==7)heat=.30f+.25f*rock;
                heat=float.Lerp(heat,.12f+.26f*rock,opening*(1-w)*sample.Edge);
                heat+=.32f*crown*w;
                float fade=sample.Fade;
                shellXY[k*2]=p.X+radius*(dx+.059f*h);
                shellXY[k*2+1]=p.Y+radius*(dy*.51f-h*.83f);
                shellUV[k*2]=u0+.168f*dx+.017f*h;
                shellUV[k*2+1]=v0+.157f*dy-.061f*h+.018f*age;
                shellRGBA[k]=(meltTones[(int)(255*Sat(heat))]&0xffffffu)|((uint)(255*Sat(alpha*fade))<<24);
            }
        }
        g.R.DrawColoredMesh(shellXY,shellRGBA,bubble.Triangles,bubble.Triangles.Length,bubbleDetail,bubbleDetail==null?null:shellUV);
    }

    static void Stroke(SpriteRenderer r,V a,V b,float width,float red,float green,float blue,float alpha)
    {
        if(alpha>.006f && width>.02f)r.DrawLine(a.X,a.Y,b.X,b.Y,width,red,green,blue,alpha);
    }

    void Ripple(GroundView g,V p,int key,float size,float progress,float gain)
    {
        if(progress<=0 || progress>=1)return;
        float r=size*(.68f+2.05f*progress);
        float a=gain*Ease(progress*9)*Sq(1-progress);
        int n=14+4*(int)quality.Level;
        V prev=default;
        for(int i=0;i<=n;i++)
        {
            float f=Tau*i/n,angle=key%71;
            float scale=r*(1+.046f*Sin(f*4+angle+progress*4)+.024f*Cos(f*9+angle));
            V b=p+new V(Cos(f)*scale,.5f*Sin(f)*scale);
            if(i>0)
            {
                float v=a*(.45f+.49f*Sin(f*3+angle)+.3f*Rand(key+21*i));
                Stroke(g.R,prev,b,Max(1.1f,size*.25f),.20f,.055f,.032f,v*.79f);
                Stroke(g.R,prev,b,Max(.65f,size*.104f),1,.82f,.19f,v);
            }
            prev=b;
        }
    }

    // A hot core, an orange wake and a cooling cap follow the velocity of
    // each individual ballistic clast. Only the halo uses soft translucency.
    static void Drop(GroundView g,V p,V tail,float width,float temp,float a)
    {
        if(a<=.012f || width<=.10f)return;
        width=Max(.5f,width);
        var r=g.R;
        float hot=Sat(temp);
        if(width>1.2f)r.FillGlow(p.X,p.Y,width*3.8f,width*3.8f,1,.31f,.01f,a*.48f*hot,9);
        Stroke(r,tail,p,width*1.23f,.87f,.15f,.015f,a*.79f*hot);
        Stroke(r,V.Lerp(tail,p,.31f),p,width*.67f,1,.58f,.045f,a*hot);
        r.AddCircle(p.X,p.Y,width,width*1.09f,.32f+.68f*hot,.075f+.26f*hot,.03f,a,7);
        r.FillGlow(p.X-width*.17f,p.Y-width*.19f,width*.88f,width*.9f,1,.68f+.32f*hot,.42f,a*hot,7);
    }

    void Splash(GroundView g,V p,int key,float size,float elapsed,float gain,int budget)
    {
        if(elapsed<0 || elapsed>1.5f || gain<=0)return;
        float amp=gain*Fx.Spray;
        Ripple(g,p,key,size,elapsed*.88f,Min(1,amp));
        if(amp<=0)return;
        float flash=Sat(1-elapsed*3.7f)*Min(1,amp);
        g.R.FillGlow(p.X,p.Y,2*size,size,1,.58f,.02f,flash*.85f,14);
        for(int i=0,n=quality.WeatherCount(budget);i<n;i++)
        {
            int s=key+i*971;
            float life=.31f+.54f*Rand(s+12),t=(elapsed-Rand(s)*.13f)/life;
            if(t<=0 || t>=1)continue;
            var (sn,cs)=SinCos(Tau*Rand(s+9));
            V dir=new V(cs,.47f*sn)*size*(.62f+2.12f*Rand(s+18));
            float h=size*(.65f+1.76f*Rand(s+6))*Min(1.6f,Sqrt(amp));
            float q=Max(0,t-.067f);
            V b=p+dir*(t+.26f)-new V(0,h*(4*t*(1-t)));
            V a=p+dir*(q+.26f)-new V(0,h*(4*q*(1-q)));
            Drop(g,b,a,size*(.045f+.108f*Rand(s+14)),1-.54f*t,Sat(amp)*Ease((1-t)*7));
        }
    }

    void DrawBoils(GroundView g)
    {
        if(Fx.Bubbles<=0)return;
        float flow=Activity.FlowTime;
        foreach(var vent in Boils)
        {
            V p=g.Project(vent.Position);
            if(!g.Sees(p,95,130))continue;
            int id=vent.Key;
            float span=Fx.SeaPeriod*(.66f+.64f*Rand(id+1));
            float cycle=flow/span+Rand(id+4);
            int key=unchecked(id+1567*(int)Floor(cycle));
            float f=Unit(cycle)*span;
            float inflate=Min(span*.39f,.74f+.63f*Rand(key+21));
            if(f>inflate+1.49f)continue;
            float age=f/inflate;
            float radius=vent.Size*g.Z*Fx.Bubbles*(.7f+.48f*Rand(key+15));
            float power=1-.66f*Activity.Cold;
            p+=new V((Rand(key+31)-.5f)*19+Rules.Drift.X*(f-.7f),.5f*Rules.Drift.Y*(f-.7f))*g.Z;
            float swell=Ease(age*1.53f),h=swell*(.75f+.27f*Rand(key+36))*(1+.36f*Activity.Surge);
            float fade=power*Ease(age*5)*Ease((1.45f-age)*4);
            if(fade>.01f)
            {
                g.R.FillGlow(p.X,p.Y,2*radius,radius,1,.31f,.015f,.47f*fade*Luminosity,14);
                Dome(g,p,key,radius*(.22f+.78f*swell),age,h,fade);
                if(quality.VolcanicScatter && vent.Size>10 && age<1.13f)
                    Dome(g,p+new V(-1.18f*radius,.25f*radius),key+65,.42f*radius*swell,age,1.01f*h,fade*.86f);
            }
            Splash(g,p,key,radius,f-inflate, power*(.84f+.45f*Activity.Surge),13);
        }
    }
}
#endif
