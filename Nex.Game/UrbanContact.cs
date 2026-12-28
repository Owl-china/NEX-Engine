#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.App;

internal sealed partial class UrbanSurface
{
    internal bool ScannedGround => Port!=null;
}

internal sealed partial class TemperateView
{
    // Ground receives fully baked objects and translucent projections through
    // the same registration API. Only the city shadow tint is a projection.
    // Never change the source buffer: it is also used by the base map renderer.
    readonly Dictionary<byte[],bool> urbanProjection=new();

    internal static bool IsGroundProjection(byte[] data,int w,int h)
    {
        if(w<3 || h<3 || data.LongLength!=4L*w*h)return false;
        bool any=false;
        for(int i=0;i<data.Length;i+=4)
        {
            if(data[i+3]==0)continue;
            if(data[i+3]>223 || data[i]!=17 || data[i+1]!=24 || data[i+2]!=34)return false;
            any=true;
        }
        return any;
    }

    internal static void ReceiveProjection(ReadOnlySpan<byte> mask,int w,int h,int ox,int oy,
        Span<byte> pixels,int factor,int x0,int y0,int x1,int y1)
    {
        // Bilinear coverage in native sprite coordinates works across chunk
        // boundaries. Only the dense part of a footprint gets extra occlusion.
        float step=1f/factor;
        int width=W*factor;
        int stride=w*4;
        for(int y=y0;y<y1;y++)
        {
            int sy=y-oy;
            for(int x=x0;x<x1;x++)
            {
                int sx=x-ox;
                int p=sy*stride+sx*4+3;
                int n=sy==0?0:-stride,b=sy==h-1?0:stride;
                int l=sx==0?0:-4,r=sx==w-1?0:4;
                int centre=mask[p];
                if(centre==0 && (mask[p+n]|mask[p+b]|mask[p+l]|mask[p+r]|mask[p+n+l]|
                    mask[p+n+r]|mask[p+b+l]|mask[p+b+r])==0)continue;
                for(int j=0;j<factor;j++)
                {
                    float dy=(j+.5f)*step-.5f;
                    int row=p+(dy<0?n:b);
                    dy=MathF.Abs(dy);
                    float mid=float.Lerp(centre,mask[row],dy);
                    float lo=float.Lerp(mask[p+l],mask[row+l],dy);
                    float hi=float.Lerp(mask[p+r],mask[row+r],dy);
                    int q=((y*factor+j)*width+x*factor)*4;
                    for(int i=0;i<factor;i++,q+=4)
                    {
                        if(pixels[q+3]==0)continue;
                        float dx=(i+.5f)*step-.5f;
                        float opacity=float.Lerp(mid,dx<0?lo:hi,MathF.Abs(dx));
                        if(opacity<.5f)continue;
                        float dense=Math.Clamp((opacity-80)*(1f/82f),0,1);
                        float amount=opacity*(1f/255)*(.97f+dense*.235f);
                        // Diffuse skylight remains on the shaded side. Preserve
                        // the material colour in the deepest contact shadows.
                        pixels[q]=(byte)(pixels[q]*(1-.93f*amount)+8*amount+.5f);
                        pixels[q+1]=(byte)(pixels[q+1]*(1-.89f*amount)+12*amount+.5f);
                        pixels[q+2]=(byte)(pixels[q+2]*(1-.82f*amount)+16*amount+.5f);
                    }
                }
            }
        }
    }
}
#endif
