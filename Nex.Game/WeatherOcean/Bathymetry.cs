#if NEX_BETA
using System;
using System.Numerics;

using static System.MathF;

namespace Nex.App;

// 正交投影的海底高度场。礁岩和沉船共用深度、遮蔽度与受光，水体在 OceanMesh 二次折射。
internal sealed partial class Bathymetry
{
    private readonly float[] noise=new float[65536];
    public Bathymetry()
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
    public float Wisp(float x,float y)=>F(4*x,4*y)+.38f*F(x*11,y*11);
    private struct Rock {public float Height,Light,Heat,Grain; public byte Metal;}
    private Rock Bed(float x,float y,int stage)
    {
        float a=F(x*.17f,y*.17f),b=F(x*.64f,y*.64f);
        float detail=F(x*2.3f,y*2.3f);
        float grain=N(x*12,y*12);
        if(stage>=12)return Frontier(x,y,stage,a,b,detail,grain);
        return Rebuilt(x,y,stage,a,b,detail,grain);
    }
}
#endif
