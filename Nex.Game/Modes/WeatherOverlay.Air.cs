#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    public float Daylight { get; set; } = 1f;
    private int _feetCount;
    private float _cursorX=-500, _cursorY=-500;

    public void Pointer(float x,float y)
    {
        _cursorX=x;
        _cursorY=y;
    }

    private float Proximity(float x,float y)
    {
        float dx=x-_cursorX, dy=y-_cursorY;
        return MathF.Max(0,1-(dx*dx+dy*dy)/6400);
    }

    private void DrawAir(SpriteRenderer r,int w,int h,WeatherType type)
    {
        float power=type==WeatherType.Clear?1:_intensity;
        if(power<=.01f)return;

        bool sun=type is WeatherType.Clear or WeatherType.Heat;
        // Daylight scattering and sunlit dust are lighting, unlike the
        // precipitation and gust particles that pass in front of the scene.
        if(sun)r.SetLightingPass(true);
        DrawBanks(r,w,h,type);
        float t=_time;
        if(sun)
        {
            var (g,b) = type == WeatherType.Heat ? (.69f,.28f) : (.89f,.62f);
            r.BeginDiamondBatch();
            for(int i=0;i<Capacity(52);i++)
            {
                float u=Frac(i*.618034f+t*20/_fieldWidth);
                float v=Frac(i*.34731f-t*(25+4*(i%5))/_fieldHeight);
                float a=MathF.Sin(v*MathF.PI)*(.12f+.11f*MathF.Sin(i+t*2));
                float px=u*_fieldWidth+10*MathF.Sin(t+i), py=v*_fieldHeight+4*MathF.Sin(i+t*.6f);
                if (!Project(ref px, ref py)) continue;
                float p=.34f*Proximity(px,py);
                r.AddDiamond(px+(px-_cursorX)*p,py-26*p,1.4f,2.2f,1,g,b,a*power*Daylight);
            }
            r.EndDiamondBatch();
            r.SetLightingPass(false);
        }
    }
}
#endif
