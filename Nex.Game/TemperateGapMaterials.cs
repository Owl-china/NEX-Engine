#if NEX_BETA
using System.Numerics;
using System.Collections.Generic;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        internal void TrackGround()=>src.TrackMaterialDepth(depth);

        internal void ResolveGround(List<(int X,int Y)>? holes)
        {
            // A raw foreground sample can replace HD asphalt, a ramp or cliff
            // at exactly the same depth. Drop every stale material channel.
            for(int k=0;k<depth.Length;k++)
            {
                if(src.Pixels[4*k+3]==0 || depth[k]==src.ZBuffer[k])continue;
                land[k]=detail[k]=default;
                slopeShade[k]=0;
                rock[k]=0;
                if(incline!=null)incline[k]=0;
                if(features!=null)features[k]=Feature.None;
                if(cliffTags!=null)cliffTags[k]=CliffTag.Skip;
                if(cliffZ!=null)cliffZ[k]=0;
            }
            if(holes!=null)foreach(var (x,y) in holes)
            {
                int u=x-left,v=y-top;
                if((uint)u>=w || (uint)v>=h)continue;
                int k=v*w+u;
                if(src.Pixels[k*4+3]!=0)continue;
                src.Pixels[k*4+3]=255;
                detail[k]=new Vector4(0,0,-1.6f,1);
                depth[k]=src.ZBuffer[k];
            }
            TerrainGaps.Close(src,(target,donor)=>{
                // Resample neutral soil via the world-space shader. Native
                // road, cliff and water colours stay underneath, with no new
                // occluder, foam, crossing, road marking or collision surface.
                if(detail[donor].W<=0 || detail[donor].Z>=-1 ||
                   rock[donor]!=0 || (features!=null && features[donor]!=Feature.None))return;
                land[target]=land[donor];
                detail[target]=new Vector4(0,0,-1.6f,1);
                depth[target]=src.ZBuffer[target];
            });
        }

    }
}
#endif
