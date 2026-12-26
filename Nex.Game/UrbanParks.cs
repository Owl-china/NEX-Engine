#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    // A read-only view of the same material planes and world-space period as the adjoining
    // temperate terrain. No second copy or separate low-resolution approximation for parks.
    internal readonly struct ParkSampler
    {
        readonly byte[][]? planes;
        readonly V4Atlas? detail;
        readonly int factor, width,coarse;
        public ParkSampler(TemperateHd? land,int scale)
        {
            factor=scale;
            width=512*scale;
            coarse=scale==1?512:1024;
            planes=land?.AtlasAt(scale);
            detail=land?.detailSet;
        }
        public Vector3 At(int family,int x,int y,float patch,Vector3 fallback)
        {
            if(planes==null)return fallback;
            int k=4*((x&(width-1))+width*(y&(width/2-1)));
            var p=planes[family];
            Vector3 a=new(p[k],p[k+1],p[k+2]);
            if(detail==null || family==6)return a;
            int shift=factor==4?1:0;
            int offset=4*(((x>>shift)&(coarse-1))+coarse*((y>>shift)&(coarse/2-1)));
            return Vector3.Lerp(a,detail.Read(family,offset,patch,factor>1),family==5?.65f:.48f);
        }
    }
}
#endif
