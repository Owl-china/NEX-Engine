#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
namespace Nex.App;

internal sealed partial class Bathymetry
{
    internal static readonly Vector3[] WhiteVents=[
        new(-11.8f,-3.8f,4.16f),new(-13.35f,-2.47f,2.67f),new(-10.45f,-1.83f,2.31f),
        new(-12.75f,-5.12f,1.55f),new(9.72f,7.83f,2.73f),new(11.9f,6.7f,3.96f),
        new(13.25f,8.38f,2.28f),new(11.42f,9.93f,1.34f)];
    private static float BlendMin(float x,float y,float k)
    {
        float u=Sat(.5f+.5f*(y-x)/k);
        return float.Lerp(y,x,u)-k*u*(1-u);
    }
    private float Lagoon(float x,float y,float a,float b,float f)
    {
        float v=y+.43f*x+.97f*Sin(.45f*x+.62f);
        float u=x-.25f*y;
        float bay=Norm(.58f*u,v)-5.4f;
        float neck=Norm(.72f*(u+9),v-1.53f)-3.24f;
        float arm=Norm(.64f*(u-10.8f),v+2.51f)-3.68f;
        float d=BlendMin(BlendMin(bay,neck,1.95f),arm,2.24f);
        float spur=Norm(.83f*(u+4),v+4.68f)-3.28f;
        d=-BlendMin(-d,spur,1.87f);
        d=BlendMin(d,Norm((u+1)*.68f,v-8.12f)-1.91f,.55f);
        d=BlendMin(d,Norm((u+15.4f)*1.1f,v+1.81f)-1.28f,.36f);
        return d+.86f*a+.314f*b+.087f*f+.043f*N(4*x,4*y);
    }
    private Rock Rebuilt(float x,float y,int stage,float a,float b,float f,float n)
    {
        if(stage==11)return Gorge(x,y,a,b,f,n);
        float h,l,heat=0;
        byte mat=0;
        float grit=.36f*b+.124f*f+.045f*n;
        if(stage==8)
        {
            // 马蹄形的主塌陷带在前缘断开。将新喷口嵌入断层台地，保留深处的暗壁。
            float u=(x+1.4f)*.82f,v=y-1.2f+.28f*x;
            float phi=Atan2(v,u);
            float shear=.87f*a+.4f*b+.125f*f+.051f*n;
            float r=Norm(u,v)+shear+1.31f*Sin(3*phi+.62f)+.56f*Cos(5*phi-.37f);
            float fault=Abs(u+3.6f-.37f*v+.87f*a+.26f*b);
            float breach=S((5.42f-fault)*.28f)*S((v-2)*.21f);
            float crest=S((22-r)*.091f);
            float ridge=Abs(F(7*Cos(phi)+.13f*u,.16f*v+7*Sin(phi)));
            float split=Abs(F(.78f*x+.2f*y,.23f*y+.22f*a));
            float upper=S((r-8.77f)*.61f);
            h=-2.09f+crest*upper*(6.9f-1.64f*ridge-.71f*split-5.27f*breach);
            h-=1.5f*S((10.56f-r)*1.15f)+1.92f*S((8.29f-r)*1.24f)+2.57f*S((6.97f-r)*.75f);
            h+=.44f*a+.41f*b+.127f*f+.052f*n;
            float z=Norm((x+2.6f)*.88f,y+1.33f+.26f*x)+shear;
            float well=S((8.95f-z)*.41f);
            float wall=S((r-5.33f)*.165f);
            l=.13f+.59f*crest*wall+.06f*a;
            float veins=Abs((r-10.12f)+.6f*Sin(2*phi+.59f)-.8f*a-.14f*f);
            float radial=Abs(SinFault(phi,r,a,b));
            float glow=S((.24f+.13f*b-veins)*4.72f)*S(.52f+.75f*Sin(4*phi)+.47f*a);
            float vent=S((.091f-radial)*13)*S((5.9f-Abs(r-10.54f))*.26f)*S(.12f+.75f*b+.47f*a);
            heat=Max(glow,vent)*(.6f+.17f*n+.12f*f);
            float dim=S((11.51f-r)*.28f);
            l*=1-dim*(.67f+.31f*well);
            if(r<8.43f){mat=10;heat*=S((r-6.28f)*.49f);}
            h-=well*4.31f;
            float caldera=Norm((x-8.43f)*.91f,y-3.65f)+.35f*a+.21f*b+.074f*f;
            float shoulder=S((9.66f-caldera)*.145f);
            float lip=S((caldera-1.9f)*1.29f);
            h-=5.2f*S((8.74f-caldera)*.21f);
            float cone=-5.73f+shoulder*(12.12f-1.11f*Abs(F(.91f*x,.8f*y))-.54f*Abs(f));
            cone=float.Lerp(4.28f+.08f*b+.027f*n,cone,lip);
            if(cone>h && caldera<9.57f)
            {
                h=float.Lerp(h,cone,S((9.57f-caldera)*.37f));
                l=Max(l,.64f*shoulder);if(shoulder>.27f)mat=0;
                float weld=S((2.44f-caldera)*3.28f)*Lava(b,f,n);
                float cut=Abs(y+.67f*x-9.32f+.5f*a+.17f*b);
                float crust=S((Abs(b+.32f*f+.24f*n)-.36f)*2.14f);
                heat=Max(weld*(1-.71f*crust),S((.21f-cut)*5.6f)*S((6.35f-caldera)*.29f));
                h+=.122f*crust*S((2.23f-caldera)*2);
            }
        }
        else if(stage==9)
        {
            float d=Lagoon(x,y,a,b,f);
            float shelf=Abs(d+.3f);
            float t=S((d+.13f)*2.82f);
            float salt=Sat(.48f+.63f*a+.26f*b+.15f*f);
            float terrace=S((d-.91f+.31f*a+.16f*f)*3.4f)+salt*S((d-1.71f-.38f*b)*4)+S((d-2.94f+.53f*a)*2.7f);
            float exposed=S((d-2.64f)*.24f);
            float bank=Cells(x*1.27f+.46f*b,y*1.27f+.32f*a,out float block,false);
            float rocks=S((d-2)*.28f)*S(.83f+.55f*a+.34f*b);
            float geom=-.47f+terrace*.26f+grit*.48f+rocks*(.57f*block+.62f*bank)+exposed*(1.16f*a-.41f*Abs(f));
            h=float.Lerp(-.9f+.009f*f,geom,t);
            l=.46f+.08f*b+.14f*S((4-shelf)*.32f);
            if(d<.03f)
            {
                mat=11;
                heat=Sat(.05f+.93f*Exp(.63f*d)+.053f*b+.043f*f);
            }
            else
            {
                float crust=Abs(d-.08f)+.16f*n;
                float seam=Abs(Sin(3.86f*d+1.27f*a+.54f*f+.68f*b));
                heat=Sat((.52f+.38f*salt)*S((.84f-crust)*1.48f)+.51f*salt*S((.61f-seam)*1.95f)*S((3.53f-d)*.44f));
                mat=12;
            }
            foreach(var p in WhiteVents)
            {
                float dx=x-p.X,dy=y-p.Y;
                float dist=Norm(dx,dy)+.11f*f+.071f*n+.12f*b;
                if(dist>2.7f)continue;
                float spur=Norm(dx-.42f*Sin(p.Y),dy+.53f*Cos(p.X))+.09f*f+.035f*n;
                float stem=Max(Sat((.9f-dist)*1.55f),.68f*Sat((.42f-spur)*3.4f));
                h+=(.97f+.34f*b)*S((2.51f-dist)*.57f)+stem*p.Z;
                if(dist<.22f)h-=.44f;
                if(dist<1.21f){mat=13;heat=dist<.2f?0:Sat(.37f+stem*.48f+.24f*f+.14f*n);}
            }
        }
        else
        {
            // 一道细砂沟穿过不对称的岩礁，白骨附近散布暗色有机沉积和拾荒生物。
            float u=x*.94f-.34f*y,v=.34f*x+.94f*y;
            float channel=Abs(v+.7f*Sin(.4f*x)+1.32f*a+.48f*b);
            float rim=S((channel-5.74f)*.12f);
            float bed=S((5.71f-Abs(v+.65f*Sin(.41f*u))+.67f*b)*.36f)*S((16-Abs(u+.85f*a))*.22f);
            float ripple=Sin(8*v+.7f*u+.96f*a+.7f*b+.15f*f);
            float cobble=Cells(x*2.1f+.51f*a,y*2.1f+.42f*b,out float id,false);
            float pocket=S((a+.46f*b+.18f*f-.22f)*2)*bed;
            h=-.48f+.18f*a+.065f*b+.022f*f+.007f*n+.011f*ripple;
            h+=rim*(2.73f+1.27f*a-.58f*Abs(f)+.63f*b+.13f*n);
            h+=pocket*(.18f*cobble+.13f*id);
            l=.55f+.11f*a-.15f*bed+.11f*rim+.041f*ripple+.047f*cobble;
            if(pocket>.19f){mat=14;heat=Sat(.5f*id+cobble);}
        }
        return new Rock{Height=h,Light=l,Heat=Sat(heat),Metal=mat,Grain=.6f*f+.55f*n+.23f*b};
    }
    internal static float Thalweg(float x)=>.54f*x+2.61f*Sin(.34f*x-.4f)+1.01f*Sin(.68f*x);
    private Rock Gorge(float x,float y,float a,float b,float f,float n)
    {
        // 两组岩流沿断裂面错动。六边形冷却节理断续出露，谷底由坡积碎石过渡至深水。
        float axis=Thalweg(x),u=y-axis-.73f;
        float width=5.53f+1.46f*Cos(.48f*x+.6f)+.97f*Sin(.22f*x+.63f);
        float d=Abs(u+1.09f*a+.52f*b+.16f*f)-width;
        float spur=Norm((x+9.6f)*.84f,y+2.85f)-1.61f;
        float stack=Norm(x-10.83f,(y-.81f)*.94f)-1.84f;
        d=Max(d,Max(-spur,-stack)*1.93f+.22f*b+.11f*f);
        float intact=Sat(.6f+.65f*a-.25f*b);
        float cell=Cells(.81f*x+.14f*a+.052f*b+.022f*f,.82f*y+.17f*a+.051f*b,out float id,true);
        float slab=Cells(x*.45f+.18f*a,y*.48f+.19f*b,out float block,false);
        float joint=S((.098f-cell)*12);
        float top=S((d+1.6f+1.16f*id+.63f*block)*.186f);
        float cap=S((d-3.76f+.56f*block)*.13f);
        float toe=S((d+4.39f)*.25f);
        float talus=Cells(2.7f*x+.33f*b,2.7f*y+.19f*a,out float chips,false);
        float h=-5.7f+toe*(2.74f+.45f*chips+.47f*talus+.48f*b);
        float col=1.14f*id-.42f*joint+.48f*cell+.66f*block;
        float bench=Floor(2.53f*top+1.18f*block+.45f*a);
        h+=top*(4.45f+col*(.73f+.56f*intact)+.68f*bench+.48f*a);
        h+=cap*(1.77f*a-.7f*Abs(b)+.26f*block-1.28f);
        h+=.057f*f+.023f*n+.15f*b-.49f*S((.088f-slab)*15)*top;
        h-=S((Abs(y)-14)*.11f)*5.6f;
        float light=.052f+.31f*toe+.4f*top+.09f*a+.087f*id-.24f*joint*top;
        return new Rock{Height=h,Light=light,Metal=15,Grain=.41f*f+.36f*n+.15f*b,Heat=Sat(.61f*ChipColor(talus,cell,id)+.21f*f+.21f*a)};
    }
    private static float ChipColor(float talus,float cell,float id)=>Sat(.33f*talus+.38f*cell+.34f*id);
    private static float SinFault(float phi,float r,float a,float b)=>Sin(6*phi+.24f*r+.46f*a+.26f*b);
}
#endif
