#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using static System.MathF;

namespace Nex.App;

// 正交投影的海底高度场。礁岩和沉船共用深度、遮蔽度与受光，水体在 OceanMesh 二次折射。
internal sealed partial class Hydrothermal
{
    private readonly float[] noise=new float[65536];
    public Hydrothermal()
    {
        var rng=new Random(59842);
        for(int i=0;i<noise.Length;i++)noise[i]=rng.NextSingle()*2-1;
    }
    private static float Sat(float a)=>Math.Clamp(a,0,1);
    private static float S(float a){a=Sat(a);return a*a*(3-2*a);}
    private static float Sq(float a)=>a*a;
    private static float Norm(float a,float b)=>Sqrt(a*a+b*b);
    private float N(float x,float y)
    {
        int i=(int)Floor(x),j=(int)Floor(y);
        float a=S(x-i),b=S(y-j);
        int k=(j&255)*256,l=((j+1)&255)*256;
        int p=i&255,q=(i+1)&255;
        return float.Lerp(float.Lerp(noise[k+p],noise[k+q],a),float.Lerp(noise[l+p],noise[l+q],a),b);
    }
    private float F(float x,float y)=>N(x,y)+.52f*N(1.7f*x+y,1.7f*y-x)+.26f*N(3*x-3*y,3*y+3*x)+
        .126f*N(8*x+y,8*y-x)+.067f*N(13*x-11*y,13*y+11*x);
    private static float Hull(float x,float y,float n,float grain,out byte material)
    {
        material=0;
        float a=.88f*(x+4)-.475f*(y-7),b=.475f*(x+4)+.88f*(y-7);
        bool aft=a< -1.2f;
        if(aft){b+=.28f*(a+1.2f)+.59f;a+=.62f;}
        float torn=aft?-a-.83f+.48f*b+.38f*n:a+.62f-.48f*b-.51f*n;
        float width=1.77f*(1-.22f*Sq(a/8)-.77f*Pow(Sat((a-4.66f)/3.4f),1.48f));
        if(a< -5.93f)width-=.48f*Sq(a+5.93f);
        float dist=width-Abs(b);
        float h=0;
        float rib=Abs(a*1.97f-Round(a*1.97f));
        if(dist>0 && torn>0 && a<8.1f)
        {
            h=1.09f+.123f*b+.06f*n+.05f*grain;
            material=1;
            if(torn<1.45f+.18f*n || (a>1.5f && a<4.28f && Abs(b)<1.22f))
            {
                h=.22f+.075f*n;
                material=2;
                if(Abs(b)<.13f || rib<.095f){h+=.32f;material=3;}
                if(dist<.255f){h+=.61f+.2f*n;material=1;}
            }
            if(dist<.125f && n>-.65f){h+=.245f;material=3;}
            if(a>1.35f && a<4.44f && Abs(b)<1.32f &&
                (Abs(b)>1.18f||a<1.52f||a>4.29f)){h=1.33f+.13f*b;material=3;}
            if(a>5.56f){h+=.42f;material=3;}
            if(aft && a> -5.72f && a< -2.45f && Abs(b)<1.09f)
            {
                h=1.95f+.17f*b+.043f*grain;material=4;
                if(a> -3.7f && Abs(b)<.95f){h+=.55f;material=3;}
                float f=Norm(a+4.67f,b+.12f);
                if(f<.49f){h=f<.32f?1.63f:3.05f+.19f*n;material=(byte)(f<.32f?2:1);}
                if(Abs(a+3.05f)<.17f && Abs(b)<.18f)h+=1.42f;
            }
            if(Abs(a-4.94f)<.14f && Abs(b)<.17f){h=2.65f;material=1;}
            if(Abs(a-6.48f)<.52f && Abs(b)<.34f){h+=.23f;material=1;}
        }
        if(a>1 && a<5 && Abs(b-.09f*(5-a))<.069f){h=Max(h,1.73f+.23f*(a-1));material=3;}
        if(aft && a> -5.7f && a< -2.6f && Abs(b-1.1f*(a+5.7f))<.084f)
        {h=Max(h,2.54f-.72f*(a+5.7f));material=1;}
        if(dist<0 && dist> -2.1f && Abs(a)<5 && grain+.4f*n>.82f)
        {h=.17f+.14f*grain;material=1;}
        return h;
    }
    public static readonly Vector3[] Chimneys=[new(9,-4,2.75f),new(10.5f,-3,1.72f),new(12.2f,-5.7f,2.22f),
        new(8.1f,-2,1.1f),new(13f,-2.8f,1.18f),new(11.4f,-6.8f,.84f)];
    public float Wisp(float x,float y)=>F(4*x,4*y)+.38f*F(x*11,y*11);
    public static readonly float[] Mouths=FindMouths();
    private static float[] FindMouths()
    {
        var b=new Hydrothermal();
        var tips=new float[Chimneys.Length];
        for(int i=0;i<tips.Length;i++){
            var p=Chimneys[i];
            tips[i]=p.Y-1.56f*(b.Bed(p.X,p.Y,5).Height+.15f);
        }
        return tips;
    }
    private struct Rock {public float Height,Light,Heat,Grain; public byte Metal;}
    private Rock Bed(float x,float y,int stage)
    {
        float a=F(x*.17f,y*.17f),b=F(x*.64f,y*.64f);
        float detail=F(x*2.3f,y*2.3f);
        float grain=N(x*12,y*12);
        if(stage>=6)return DeepBed(x,y,stage,a,b,detail,grain);
        float h,light,heat=0;
        byte metal=0;
        float rock=Abs(b)+.26f*Abs(detail)+.12f*Abs(grain);
        if(stage==3)
        {
            float wall=x+.48f*y-5+1.48f*a+.53f*b+.11f*detail;
            float ledge=S((2.05f-wall)*.50f);
            float ridge=Abs(y+12-.36f*x+2.53f*a+.51f*b);
            float fault=Abs(y-14+.84f*x+1.53f*a+.37f*b-18);
            float peaks=Max(S(1-ridge*.089f),S(1-fault*.13f));
            float spine=1-Abs(F(x*.35f+.11f*y,.41f*y));
            float shoulder=S(1-Abs(wall+.9f)*.27f);
            h=-4.21f+4.34f*ledge+(.34f+.46f*shoulder)*a+.15f*b+.048f*detail;
            h+=(3.72f+1.77f*spine-.65f*rock)*peaks+shoulder*(.42f-.57f*rock);
            h+=.013f*grain+.14f*rock*(1-ledge);
            light=.038f+.45f*ledge+.31f*peaks+.22f*shoulder+.044f*a;
            if(Abs(x+4)<12 && Abs(y-7)<11)
            {
                float ship=Hull(x,y,b,detail,out metal);
                h+=ship*.85f;
            }
        }
        else
        {
            float dx=x+5.6f,dy=y-3.9f;
            float d=Norm(dx,dy),angle=Atan2(dy,dx);
            float r=d+.57f*a+.29f*b+.091f*detail+.32f*Sin(3*angle)+.21f*Cos(7*angle);
            float range=S((16.8f-r)*.071f),lip=S((r-1.16f)*.41f);
            float flutes=Abs(F(dx*.19f+Cos(angle)*5.32f,dy*.19f+Sin(angle)*5.32f));
            h=-2.05f+range*lip*(6.1f-1.16f*flutes-.71f*rock)+.35f*a+.19f*b+.084f*detail+.044f*grain;
            // 火口底由低坡度的熔岩湖覆盖，凝结的黑色硬壳之间露出热裂隙。
            float bowl=S((3.78f-r)*1.28f);
            h=float.Lerp(h,.74f+.12f*a+.087f*b+.025f*grain,bowl);
            float line=Abs(Sin(6*angle+.28f*a+.29f*d+.11f*b))*(d*.42f+.24f);
            float lava=S((11-r+.88f*b)*.23f);
            float streams=S((.17f+.12f*a+.061f*detail-line)*7)*lava;
            float pool=S((3.14f-r)*3.7f)*Sat(.28f+.34f*b+.16f*detail+.11f*grain);
            float fracture=S((.22f+.074f*grain-Abs(b+.21f*detail))*6)*S((3.04f-r)*1.2f);
            heat=Max(streams,Max(pool,fracture))+.13f*S((5-r)*.41f);
            light=.13f+.62f*range*lip+.08f*a;
            if(x>3 && x<18 && y> -11 && y<4)
            {
                float shelf=S((8-Norm(x-10.6f,y+4))*.20f);
                h+=(1.71f+.38f*rock)*shelf;
                light+=.4f*shelf;
                foreach(var tube in Chimneys)
                {
                    float t=Norm(x-tube.X,y-tube.Y)+detail*.074f+grain*.032f;
                    if(t>1.2f)continue;
                    float neck=Sat((.65f-t+.035f*grain)*2.76f);
                    h+=tube.Z*neck+.34f*S(1.0f-t);
                    if(t<.58f){metal=(byte)(t<.17f?2:5);if(t<.16f)h-=.27f;}
                }
            }
        }
        return new Rock{Height=h,Light=light,Grain=grain+.69f*detail,Metal=metal,Heat=heat};
    }
}
#endif
#if NEX_BETA
internal sealed partial class Hydrothermal
{
    internal readonly record struct Cone(float X,float Y,float Radius,float Summit,float Heat);
    internal static readonly Cone[] Arc=[
        new(-4.8f,2,2.72f,5.2f,1),new(8.35f,-6,1.92f,3.81f,.83f),
        new(10.3f,9.8f,2.32f,3.25f,.24f),new(-14.1f,-9.2f,1.51f,2.3f,0),
        new(-12,11.3f,1.11f,1.91f,.62f)];
    internal static float Axis(float x)=>1.2f-.52f*x+1.47f*Sin(.47f*x+.24f)+.45f*Sin(1.36f*x);
    internal float ProjectHeight(float x,float y,int stage)=>y-1.56f*Bed(x,y,stage).Height;
    // 断裂带的枕状岩块和冷却后的柱状节理共享细胞边界，尺度与材质不同。
    private float Cells(float x,float y,out float sample,bool angular)
    {
        float best=9,next=9;sample=0;
        int iy=(int)Floor(y/.863f),ix=(int)Floor(x);
        for(int j=iy-1;j<=iy+1;j++)
        for(int i=ix-1;i<=ix+1;i++)
        {
            int k=(i&255)+(j&255)*256;
            float rand=noise[k];
            float dx=x-i-(j&1)*.5f+rand*(angular?.096f:.28f);
            float dy=y-j*.863f+noise[(k+379)&65535]*(angular?.086f:.27f);
            float d=dx*dx+dy*dy;
            if(d<best){next=best;best=d;sample=rand;}else next=Min(next,d);
        }
        return Sqrt(next)-Sqrt(best);
    }
    private static float Lava(float b,float f,float n)
    {
        float crust=Abs(b+.18f*f+.08f*n);
        return Sat(.28f+.26f*b+.19f*f+.15f*n+.65f*S((.27f-crust)*5));
    }
    private Rock DeepBed(float x,float y,int stage,float a,float b,float f,float n)
    {
        float chips=Abs(b)*.65f+Abs(f)*.36f+.2f*Abs(n);
        float h=-1.53f+.42f*a+.16f*b+.053f*f+.024f*n;
        float l=.22f+.075f*a,heat=0;
        byte mat=0;
        if(stage==6)
        {
            float ridge=S((15-Abs(y+.45f*x+.9f*a))*.07f);
            h+=ridge*(.78f-.6f*chips);l+=.15f*ridge;
            foreach(var cone in Arc)
            {
                float u=x-cone.X,v=y-cone.Y;
                u+=.23f*v*Cos(cone.X);
                v*=.98f+.21f*Sin(cone.X+.6f);
                float r=Norm(u,v);
                float R=cone.Radius;
                if(r>R*5.1f)continue;
                float phi=Atan2(v,u);
                float rr=(r+.26f*b+.10f*f+.28f*a)/R+.054f*Sin(phi*4)+.045f*Cos(phi*9);
                float flank=S((4.65f-rr)/3.71f);
                float ridges=Abs(F(4.7f*Cos(phi)+u*.31f,4.7f*Sin(phi)+v*.22f));
                float peak=-1.85f+flank*(cone.Summit+2.16f-1.18f*ridges-.54f*chips)+.33f*a+.14f*f+.03f*n;
                float pool=cone.Summit-.98f+.071f*b+.03f*f+.016f*n;
                float bowl=S((1.06f-rr)*3.6f);
                peak=float.Lerp(peak,pool-(1-cone.Heat)*.99f,bowl);
                if(peak<h-.35f)continue;
                h=Max(h,peak);
                float radial=Abs(Sin(4*phi+.37f*r+.49f*b+.11f*f));
                float slot=Max(0,.66f+.44f*Sin(2*phi+cone.X)+.33f*a);
                float stream=S((.122f+.06f*f-radial)*8)*S((3.37f-rr)*.81f)*slot*S(.53f+.4f*b+.39f*a);
                heat=Max(heat,cone.Heat*Max(S((.92f-rr)*5)*Lava(b,f,n),stream));
                l=Max(l,.28f+.47f*flank-.22f*bowl+.06f*b);
                if(bowl>.74f && cone.Heat<.3f)mat=1;
            }
        }
        else if(stage==7)
        {
            float delta=y-Axis(x)+.93f*a+.24f*b+.073f*f;
            float w=1.52f+.52f*Cos(.69f*x)+.25f*Sin(1.41f*x)+.21f*b;
            float d=Abs(delta),spread=S((17-d)/12);
            float fault=S((w+1.52f-d)*.58f);
            float slab=Cells(x*1.82f+.39f*b,y*1.77f+.33f*a,out float id,false);
            float plates=Sat(1-slab*2.5f);
            h+=(2.46f+.37f*id-.47f*plates+.36f*Abs(b))*spread;
            h+=.66f*Sin(d*.74f+.91f*a+.16f*b)*S((d-1.6f)*.62f)+.57f*a+.21f*f;
            h=float.Lerp(h,-.46f+.08f*f+.07f*b+.015f*n,fault);
            float side=Abs(delta-4.22f*Sin(x*.34f+.62f)+.28f*b);
            float arc=S((.152f+.053f*f-side)*9);
            float edge=S((.085f+.039f*n-slab)*16)*S((6-d)*.27f)*S(.34f+.68f*a);
            heat=Max(S((w+.35f-d)*2.5f)*Lava(b,f,n),Max(.65f*arc,edge)) * S((21-Abs(x))*.21f);
            l=.31f+.28f*spread-.125f*plates+.06f*id;
            mat=2;
        }
        return new Rock{Height=h,Light=l,Heat=Sat(heat),Metal=mat,Grain=.62f*f+.52f*n};
    }
}
#endif
