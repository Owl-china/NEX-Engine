#if NEX_BETA
using System;
using System.Runtime.CompilerServices;
namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    // All the vertices belong to the same untextured sprite range. Preserve the
    // winding, transparency order, depth and blend mode of consecutive Quad calls.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void SolidQuads(ReadOnlySpan<SpriteRenderer.SolidQuad> batch)
    {
        while(!batch.IsEmpty){
            int count=Math.Min(batch.Length,1024);
            if(_vertices+4*count>65536)Flush();
            Reserve(0,4*count,6*count);
            int p=_vertices,k=_indices;
            var v=_points;
            var f=_faces;
            foreach(ref readonly var q in batch[..count]){
                v[p]=new(q.TL.X,q.TL.Y,0,0,0,q.Top);
                v[p+1]=new(q.TR.X,q.TR.Y,0,0,0,q.Top);
                v[p+2]=new(q.BR.X,q.BR.Y,0,0,0,q.Bottom);
                v[p+3]=new(q.BL.X,q.BL.Y,0,0,0,q.Bottom);
                f[k]=p;f[k+1]=p+1;f[k+2]=p+2;
                f[k+3]=p;f[k+4]=p+2;f[k+5]=p+3;
                p+=4;k+=6;
            }
            _vertices=p;_indices=k;
            batch=batch[count..];
        }
    }
}
#endif
