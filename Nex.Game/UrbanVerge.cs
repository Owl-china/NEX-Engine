#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

internal sealed partial class UrbanSurface
{
    static bool Natural(Kind id)=>id is Kind.Lawn or Kind.Scrub or Kind.Soil or Kind.Sand or
        Kind.GrassRamp or Kind.Beach or Kind.Dirt;

    // Original LAT specks mark changing substrate, not independent one-pixel stones.
    // Store only weights and slope exposure, leaving scanned colour detail unfiltered.
    static Vector4[]? LandWeights(Kind[] kinds,byte[] raw,byte[] table,int w)
    {
        int count=kinds.Length;
        Vector4[]? blend=null;
        for(int k=0;k<count;k++)
        {
            var id=kinds[k];
            if(id==Kind.Lawn || !Natural(id))continue;
            blend??=new Vector4[count];
            int at=raw[4*k+1]*4;
            float red=table[at],green=table[at+1],blue=table[at+2];
            float warm=red-green;
            blend[k]=id switch
            {
                Kind.Soil=>new(1,0,0,0),
                Kind.Sand=>new(0,1,0,0),
                Kind.Beach=>new(0,Smooth(2,33,warm),0,0),
                Kind.Scrub=>new(Smooth(-3,29,warm)*.57f,0,.88f,0),
                Kind.GrassRamp=>new(Smooth(1,33,warm)*.18f,0,.12f,Math.Clamp((green-150)*.20f,-17,14)),
                Kind.Dirt=>new(Smooth(-9,13,warm),0,.32f,Smooth(-12,18,warm)*11-7),
                _=>default
            };
        }
        if(blend==null)return null;
        // Normalized separable tent kernels of equal projected width on the ground.
        var scratch=new Vector4[count];
        for(int k=5;k<count-5;k++)
        {
            var s=blend[k]*6;
            for(int j=1;j<=5;j++)s+=(blend[k-j]+blend[k+j])*(6-j);
            scratch[k]=s*(1f/36);
        }
        for(int k=2*w;k<count-2*w;k++)
            blend[k]=(3*scratch[k]+2*(scratch[k-w]+scratch[k+w])+scratch[k-2*w]+scratch[k+2*w])*(1f/9);
        // A narrow sandy mark can be a planting pit. Use the unfiltered
        // neighbourhood for this test so that a small pit cannot grow into a
        // pale beach at its centre. The furthest read stays inside Pad (10).
        for(int k=4*w+8;k<count-4*w-8;k++)
        {
            ref var ws=ref blend[k];
            if(ws.Y<=0 || k%w<8 || k%w>=w-8)continue;
            int support=0;
            for(int dy=-4;dy<=4;dy+=2)
            for(int dx=-8;dx<=8;dx+=4)
            {
                int n=k+dy*w+dx;
                if(kinds[n] is not (Kind.Sand or Kind.Beach))continue;
                int a=4*raw[n*4+1];
                if(table[a]-table[a+1]>11)support++;
            }
            float contiguous=Smooth(10,19,support);
            ws.X+=ws.Y*(1-contiguous)*.57f;
            ws.Y*=contiguous;
        }
        return blend;
    }

    static Vector4 LandAt(Vector4[]? land,int k,int w,float dx,float dy)
    {
        if(land==null)return default;
        int k1=k+(dx<0?-1:1),v=dy<0?-w:w;
        return Vector4.Lerp(Vector4.Lerp(land[k],land[k1],Abs(dx)),
            Vector4.Lerp(land[k+v],land[k1+v],Abs(dx)),Abs(dy));
    }

    // A shore template is only a distance source. The urban material pass
    // stays completely transparent on it and on water, including along walls.
    // 8 horizontal / 4 vertical taps + neighbour test + subpixel interpolation
    // fit within the 10 native-pixel halo. Store a buffer only along a beach.
    static float[]? BeachDistance(byte[] raw,int w)
    {
        float[]? field=null;
        int count=raw.Length/4,h=count/w;
        const byte coast=(byte)Kind.Strand;
        for(int k=w+1;k<count-w-1;k++)
        {
            if(raw[k*4]!=coast || (raw[(k-1)*4]==coast && raw[(k+1)*4]==coast &&
                raw[(k-w)*4]==coast && raw[(k+w)*4]==coast))continue;
            int x=k%w,y=k/w;
            if(x==0 || x==w-1)continue;
            if(field==null)
            {
                field=new float[count];
                Array.Fill(field,6f);
            }
            for(int j=Math.Max(-4,-y);j<=Math.Min(4,h-1-y);j++)
            for(int i=Math.Max(-8,-x);i<=Math.Min(8,w-1-x);i++)
            {
                int p=k+j*w+i;
                float r2=i*i*.5f+j*j*2;
                if(r2<field[p]*field[p])field[p]=Sqrt(r2);
            }
        }
        return field;
    }

    static Vector3 Dune(HarborAtlas atlas,Vector3 grass,float inland,float u,float v,
        float grain,float wear,int mip)
    {
        float wave=Noise(u*.095f+19,v*.113f);
        float chips=Noise(u*.47f,v*.38f);
        float edge=inland+Smooth(.91f,2.43f,inland)*(wave*6.92f+chips*3.54f+wear*1.82f+grain*.106f);
        float bare=Smooth(5.81f,1.42f,edge)*Smooth(6,4.72f,inland);
        if(bare<.002f)return grass;
        var grit=atlas.Scree.At(u,v,mip);
        float drift=Noise(u*.22f,v*.23f+31);
        // Match dry shore sand toward the seam. Stronger local relief and
        // material variation emerge only on the inland side of the transition.
        float relief=Math.Clamp(grit.Y-113,-29,26)*(.06f+.52f*Smooth(1.12f,4.55f,inland));
        var sand=new Vector3(194,173,131)+new Vector3(relief+grain*1.42f+drift*15+wave*5+wear*3);
        sand-=new Vector3(32,29,23)*Smooth(1.34f,4.56f,edge);
        float tufts=Smooth(1.35f,3.61f,inland)*Smooth(.16f,.5f,chips+.6f*wave+.021f*grain);
        return Vector3.Lerp(grass,sand,bare*(1-.78f*tufts));
    }

    // Estimate a continuous cut through the low-resolution material mask. On a
    // diagonal street, two samples along x cover the same distance as one along y.
    static bool CutLine(Kind[] types,int k,int w,Kind id,ref float verge,ref float nx,ref float ny)
    {
        int group=Natural(id)?3:id==Kind.Brick?2:1;
        float sum=0,horizontal=0,vertical=0;
        for(int j=-1;j<=1;j++)
        for(int i=-2;i<=2;i++)
        {
            var other=types[k+i+j*w];
            int layer=other switch
            {
                Kind.Brick=>2,
                Kind.Road or Kind.Paving or Kind.Lot or Kind.Slope=>1,
                _=>Natural(other)?3:0
            };
            if(layer==0)return false;
            if(group!=layer)continue;
            sum++;
            horizontal+=i;
            vertical+=j;
        }
        if(sum<4 || sum>14)return false;
        float gx=horizontal/30f,gy=vertical/10f;
        float scale=Sqrt(2*gx*gx+.5f*gy*gy);
        if(scale<.095f)return false;
        nx=gx/scale;
        ny=gy/scale;
        verge=Math.Clamp((sum-7.5f)/15f/scale,-.52f,2.7f);
        return true;
    }
}
#endif
