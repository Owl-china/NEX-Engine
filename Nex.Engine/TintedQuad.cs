#if NEX_BETA
using System;
using System.Numerics;
namespace Nex.Engine;
public sealed partial class SpriteRenderer
{
    // Submit through the normal shared sprite batch, avoiding a mesh allocation
    // for transient particles. Input positions are clockwise from the upper left.
    public void DrawGradientQuad(Texture? atlas, float u,float v,float u2,float v2,
        Vector2 tl,Vector2 tr,Vector2 br,Vector2 bl,uint top,uint bottom)
        =>DrawList.Quad(atlas?.Id??0, new(tl.X,tl.Y,0,u,v,top),new(tr.X,tr.Y,0,u2,v,top),
            new(br.X,br.Y,0,u2,v2,bottom),new(bl.X,bl.Y,0,u,v2,bottom));
    public static uint Tint(float r,float g,float b,float a)=>Color(r,g,b,a);
    // The caller culls before it writes the span. No per-quad state or UV changes.
    public readonly record struct SolidQuad(Vector2 TL,Vector2 TR,Vector2 BR,Vector2 BL,uint Top,uint Bottom);
    public void DrawSolidQuads(ReadOnlySpan<SolidQuad> batch)=>DrawList.SolidQuads(batch);
}
#endif
