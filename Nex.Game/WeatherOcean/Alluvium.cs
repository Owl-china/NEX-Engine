#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Engine;
using static System.MathF;

namespace Nex.App;

// Generate once at load, in the background. Each channel wraps without borders.
// R: sediment and stone luminance. G: exposed relief. B: refracted ridges. A: fine current.
internal static class Alluvium
{
    internal const int Side=512;
    private const int Mask=Side-1;
    private static int Id(int x,int y) => (x&Mask)+Side*(y&Mask);
    private static byte Byte(float f) => (byte)Math.Clamp((int)(255*f+.5f),0,255);
    internal static byte[] Build(Waterfront? banks=null,bool urban=false)
    {
        // On urban maps only the rock bed uses the procedural stone generator.
        // The other channels are reserved for static light at the water's edge.
        urban |= banks!=null;
        var rng=new Random(15397);
        var rand=new float[Side*Side];
        for(int i=0;i<rand.Length;i++)rand[i]=rng.NextSingle();
        float N(float x,float y,int pitch)
        {
            float u=x/pitch,v=y/pitch;
            int i=(int)Floor(u),j=(int)Floor(v);
            float a=ForestDrainage.Ease(u-i),b=ForestDrainage.Ease(v-j);
            i*=pitch;j*=pitch;
            return float.Lerp(float.Lerp(rand[Id(i,j)],rand[Id(i+pitch,j)],a),
                float.Lerp(rand[Id(i,j+pitch)],rand[Id(i+pitch,j+pitch)],a),b);
        }
        var rgba=new byte[Side*Side*4];
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
        {
            int i=Id(x,y), k=i*4;
            float fine=rand[i]-.5f;
            float a=N(x,y,32)-.5f,b=N(y,x,16)-.5f;
            float silt=N(x+9*b,y+7*a,8)-.5f;
            rgba[k]=Byte(.48f+.26f*fine+.19f*a+.21f*b+.27f*silt);
            if(urban)continue;
            float q=N(x+29*b+7*silt,y+28*a+6*silt,32);
            float r=N(y+11*silt,x-18*a,16);
            float line=1-Min(1,11*Abs(q-.49f));
            float line2=1-Min(1,14*Abs(r-.53f));
            rgba[k+2]=Byte(.65f*line*line+.56f*line2*line2+.12f*Abs(a-b));
            rgba[k+3]=Byte(.5f+.43f*(N(x+2.7f*b,y+1.8f*a,4)-.5f)+.32f*silt+.34f*b+.14f*fine);
        }
        // Shingles, river cobbles and occasional larger worn blocks share one light direction.
        // Paint the shadow before the stone. Their separation stays fixed during advection.
        void Pebbles(int count,float lo,float hi,int bed)
        {
            for(int k=0;k<count;k++)
            {
                int cx=rng.Next(Side),cy=rng.Next(Side);
                float fac=N(cx,cy,64)*.72f+.28f*N(cx,cy,16);
                if(fac<rng.NextSingle()*.85f)continue;
                float radius=float.Lerp(lo,hi,rng.NextSingle());
                float shortAxis=radius*(.51f+.47f*rng.NextSingle());
                float spin=rng.NextSingle()*Tau;
                var (sn,cs)=SinCos(spin);
                float light=.32f+.39f*rng.NextSingle()+.065f*(fac-.5f);
                float crest=(bed+1)*.19f+.09f*rng.NextSingle();
                int bound=(int)Ceiling(radius*1.7f);
                for(int y=-bound;y<=bound;y++)
                for(int x=-bound;x<=bound;x++)
                {
                    int i=Id(cx+x,cy+y),idx=i*4;
                    float jag=rand[i]-.5f;
                    float a=(x*cs+y*sn)/radius;
                    float b=(y*cs-x*sn)/shortAxis;
                    float s=Sin((a*7+b*3)+spin)+.65f*Sin((b*9-a*2)+spin);
                    float q=a*a+b*b+.075f*s+.09f*jag;
                    if(q>1.06f)
                    {
                        float shadow=(a-.18f)*(a-.18f)+(b-.23f)*(b-.23f);
                        if(shadow<1.55f)rgba[idx]=(byte)(rgba[idx]*(.6f+.4f*ForestDrainage.Ease((shadow-.45f)/1.1f)));
                        continue;
                    }
                    float top=Sqrt(Max(0,1-q));
                    float normal=(.42f*x+.72f*y)/radius;
                    float value=light+.23f*(top-.65f)-.27f*normal+.127f*jag+.042f*s;
                    float fade=ForestDrainage.Ease((1.06f-q)*4);
                    rgba[idx]=Byte(float.Lerp(rgba[idx]/255f,value,fade));
                    if(!urban)rgba[idx+1]=Byte(float.Lerp(rgba[idx+1]/255f,crest*(.33f+.67f*top),fade));
                }
            }
        }
        Pebbles(17900,1.05f,2.9f,0);
        Pebbles(2740,2.55f,5.4f,1);
        Pebbles(480,5.1f,10.8f,2);
        Pebbles(68,10f,19f,3);
        banks?.Bake(rgba);
        banks?.BakeReflection(rgba);
        return rgba;
    }
}

internal sealed partial class InlandField
{
    internal Texture? GravelMap;
    internal static Task<byte[]>? BeginGravel(InlandWater rules,GraphicsQuality q,Waterfront? banks=null,bool urban=false) =>
        rules.Enabled && q.Allows(QualityLevel.Low) ? Task.Run(()=>Alluvium.Build(banks,urban)) : null;

    internal void PrepareGravel(Task<byte[]>? job)
    {
        if(job==null) return;
        try
        {
            var pixels=job.GetAwaiter().GetResult();
            GravelMap=Texture.FromTiledPixels(Alluvium.Side,Alluvium.Side,pixels);
        }
        catch(Exception error) when(error is InvalidOperationException or ArgumentException)
        {
            Console.WriteLine($"河湖增强材质不可用，保留基础水流。{error.Message}");
        }
    }
}
#endif
