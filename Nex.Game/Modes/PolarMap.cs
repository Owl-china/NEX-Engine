#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

// North and south are side by side. The square of each stereographic image
// reaches latitude 45 at the centre of its edges. The extra border is mip padding.
internal static class PolarMap
{
    private const float Extent=.414213562373095f; // tan(22.5 degrees)
    internal static float Weight(float latitude,float start=55,float end=75)
    {
        float x=System.Math.Clamp((Abs(latitude)-start)/(end-start),0,1);
        return x*x*(3-2*x);
    }

    internal static Vector2 Atlas(Vector3 direction)
    {
        float scale=.5f/(Extent*(1+Abs(direction.Y)));
        return new((direction.Y>=0?.25f:.75f)+.5f*direction.X*scale,.5f+direction.Z*scale);
    }

    internal static Vector3 FromAtlas(float u,float v)
    {
        float x=(u-(u<.5f?.25f:.75f))*4*Extent;
        float z=(v-.5f)*2*Extent;
        float d=x*x+z*z;
        return new Vector3(2*x,(u<.5f?1:-1)*(1-d),2*z)/(1+d);
    }

    // Only the offline packer or a machine with no prebuilt cap uses this path.
    // Sample a footprint, wrapping longitude and clamping latitude independently.
    internal static byte[] Reproject(ReadOnlySpan<byte> src,int w,int h,int size,int samples=1)
    {
        if(src.Length!=checked(w*h*4) || size<=0 || samples<1)throw new ArgumentException();
        var dst=new byte[checked(2*size*size*4)];
        for(int j=0;j<size;j++)
        for(int i=0;i<2*size;i++)
        {
            var sum=Vector4.Zero;
            int count=samples;
            float dx=i%size+.5f-.5f*size,dy=j+.5f-.5f*size;
            if(dx*dx+dy*dy<16)count=8;
            for(int b=0;b<count;b++)
            for(int a=0;a<count;a++)
            {
                var p=FromAtlas((i+(a+.5f)/count)/(2*size),(j+(b+.5f)/count)/size);
                float x=(.5f+Atan2(p.X,p.Z)/Tau)*w-.5f;
                float y=Math.Clamp(Atan2(Sqrt(p.X*p.X+p.Z*p.Z),p.Y)/PI*h-.5f,0,h-1);
                int l=(int)Floor(x),t=(int)y;
                float fx=x-l,fy=y-t;
                if(l<0)l+=w;
                int r=(l+1)%w,bottom=Math.Min(t+1,h-1);
                sum+=Vector4.Lerp(
                    Vector4.Lerp(Read(src,t*w+l),Read(src,t*w+r),fx),
                    Vector4.Lerp(Read(src,bottom*w+l),Read(src,bottom*w+r),fx),fy);
            }
            var color=sum/(count*count)+new Vector4(.5f);
            int k=(j*size*2+i)*4;
            dst[k]=(byte)color.X;dst[k+1]=(byte)color.Y;dst[k+2]=(byte)color.Z;dst[k+3]=(byte)color.W;
        }
        return dst;
    }
    private static Vector4 Read(ReadOnlySpan<byte> data,int pixel)
    {
        int i=pixel*4;
        return new Vector4(data[i],data[i+1],data[i+2],data[i+3]);
    }
}
#endif
