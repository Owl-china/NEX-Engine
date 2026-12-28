#if NEX_BETA
using System;
using Nex.Engine;
using Nex.Core;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private void DrawLightning(SpriteRenderer r, int height)
    {
        for (int i = 0; i < _boltCount; i++)
        {
            var b = _bolts[i];
            if (b.Age < 0 || b.Age >= b.Travel + b.Tail) continue;
            float sx = ScreenX(b.X[^1]), sy = ScreenY(b.Y[^1]);
            float range = 540 * _zoom;
            if (sx < -range || sx > _viewWidth + range || sy < -range ||
                ScreenY(b.Y[0]) > height + range) continue;
            float t = MathF.Min(1, b.Age / b.Travel);
            float head = t * (.58f + .42f*t) * (BoltPoints-1);
            float after = MathF.Max(0, b.Age-b.Travel);
            float fade = 1-Smooth(after/b.Tail);
            // 先导通道偏暗，接地的回击瞬间变亮，残光逐渐消散。
            float power = b.Brightness * (t < 1 ? .42f + .28f*t : fade * (.41f + .59f*MathF.Exp(-after*17)));
            r.SetLightingPass(true);
            if (_lightningType==WeatherType.ElectromagneticStorm && t>=1)
            {
                // 回击沿同一通道复亮，光晕留在雷道附近，避免整屏白闪。
                float echo=MathF.Exp(-43*MathF.Abs(after-.092f))*fade*b.Brightness;
                power+=.69f*echo;
                float bloom=.17f*power;
                r.FillGlow(sx,sy-215*_zoom,670*_zoom,445*_zoom,.62f,.75f,1,bloom);
                r.FillGlow(sx,sy,87*_zoom,39*_zoom,.88f,.93f,1,power*.65f);
            }
            r.FillGlow(ScreenX(b.X[0]),ScreenY(b.Y[0]),range,300*_zoom,.63f,.73f,1,.23f*power);
            if (t >= 1)
                r.FillGlow(sx, sy, 230*_zoom,140*_zoom,.52f,.71f,1,.52f*power);
            else
            {
                int k = Math.Min((int)head, BoltPoints-2);
                float x = b.X[k] + (b.X[k+1]-b.X[k])*(head-k);
                float y = b.Y[k] + (b.Y[k+1]-b.Y[k])*(head-k);
                r.FillGlow(ScreenX(x),ScreenY(y),27*DetailScale,36*DetailScale,.62f,.78f,1,.52f*b.Brightness);
            }
            r.SetLightingPass(false);
            r.BeginAdditive();
            r.BeginLineBatch();
            DrawChannel(r,b.X,b.Y,head,power,false);
            if (head > b.Root)
                DrawChannel(r,b.BranchX,b.BranchY,(head-b.Root)*.94f,power*.78f,true);
            r.EndLineBatch();
            r.EndAdditive();
        }
    }

    // 末段也按帧内进度截取，分叉要等主干经过分岔点才开始生长。
    private void DrawChannel(SpriteRenderer r,float[] x,float[] y,float head,float power,bool fork)
    {
        for (int k=0; k<x.Length-1 && k<head; ++k)
        {
            float f = MathF.Min(1, head-k);
            float ex=x[k]+f*(x[k+1]-x[k]), ey=y[k]+f*(y[k+1]-y[k]);
            float a=power*(fork ? 1-k/(float)x.Length : 1);
            float width=fork ? 1.05f : 1.87f;
            if (GraphicsQuality.Active.Allows(QualityLevel.Medium))
                r.ArcLight(ScreenX(x[k]),ScreenY(y[k]),ScreenX(ex),ScreenY(ey),12*width,.31f,.53f,1,.16f*a);
            r.ArcLight(ScreenX(x[k]),ScreenY(y[k]),ScreenX(ex),ScreenY(ey),3.8f*width,.59f,.76f,1,.46f*a);
            r.AddLine(ScreenX(x[k]),ScreenY(y[k]),ScreenX(ex),ScreenY(ey),fork ? 1.25f : 2.45f,.87f,.94f,1,a);
        }
    }

}
#endif
