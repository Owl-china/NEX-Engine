#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine.Rendering;

namespace Nex.App;

// Bounds in the original scaled canvas. Quantize first, then subtract the
// integer offset so fractional sampling never moves a shoreline or slope.
internal readonly record struct SurfaceWindow(int X, int Y, int Width, int Height)
{
    public static SurfaceWindow Fit(List<IsoTileSurface.TileDraw> draws, float scale, int width, int height)
    {
        int left=int.MaxValue, top=int.MaxValue, right=int.MinValue, bottom=int.MinValue;
        foreach (var t in draws)
        {
            var tmp=t.Template;
            if ((uint)t.Image >= (uint)tmp.Images.Count) continue;
            int x=t.X, y=t.Y-t.Level*tmp.BlockHeight/2;
            left=Math.Min(left,x);
            top=Math.Min(top,y);
            right=Math.Max(right,x+tmp.BlockWidth);
            bottom=Math.Max(bottom,y+tmp.BlockHeight);
            var image=tmp.Images[t.Image];
            if (!image.HasExtraData) continue;
            x+=image.ExtraX-image.X;
            y+=image.ExtraY-image.Y;
            left=Math.Min(left,x);
            top=Math.Min(top,y);
            right=Math.Max(right,x+Math.Abs(image.ExtraWidth));
            bottom=Math.Max(bottom,y+Math.Abs(image.ExtraHeight));
        }
        if (left>=right || top>=bottom) return new(0,0,width,height);
        float factor=scale<.999f ? scale : 1f;
        return Clip((int)MathF.Floor(left*factor),(int)MathF.Floor(top*factor),
            (int)MathF.Ceiling(right*factor),(int)MathF.Ceiling(bottom*factor),width,height);
    }

    public static SurfaceWindow Clip(int left,int top,int right,int bottom,int width,int height)
    {
        // Leave transparent padding for slope caps and rounding at the image edges.
        int x=Math.Max(0,left-32), y=Math.Max(0,top-32);
        int w=Math.Min(width,right+32)-x, h=Math.Min(height,bottom+32)-y;
        return w<=0 || h<=0 ? new(0,0,width,height) : new(x,y,w,h);
    }
}
#endif
