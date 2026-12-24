#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 只取本帧绘制过的己方移动单位，不额外遍历世界。
    private readonly (float X,float Y,int Id,float Scale)[] _feet = new (float,float,int,float)[32];
    public float Daylight { get; set; } = 1f;
    private int _feetCount;
    private float _cursorX=-500, _cursorY=-500;

    public void GroundContact(float x,float y,int id,float zoom,bool infantry=false,bool leaveTracks=true)
    {
        if (_feetCount >= _feet.Length) return;
        _feet[_feetCount++] = (x,y,id,Math.Clamp(zoom,.6f,2f));
        if (leaveTracks && _cover >= .04f && WaterProbe?.Invoke(x,y) != true)
            RecordTrack(x, y, id, infantry);
    }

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

    private static (float R,float G,float B) Tint(WeatherType type) => type switch
    {
        WeatherType.Clear => (1,.89f,.62f),
        WeatherType.Wind => (.96f,.81f,.53f),
        WeatherType.Sandstorm => (1,.56f,.19f),
        WeatherType.Heat => (1,.69f,.28f),
        WeatherType.Aurora => (.24f,1,.81f),
        WeatherType.AcidRain => (.69f,1,.19f),
        WeatherType.Smog => (.78f,.76f,.64f),
        WeatherType.Hail => (.69f,.87f,1),
        WeatherType.Storm => (.52f,.57f,1),
        _ => WeatherRules.SnowLevel(type)>=0 ? (.84f,.94f,1) : (.54f,.78f,1)
    };

    private void DrawAir(SpriteRenderer r,int w,int h,WeatherType type)
    {
        var (red,g,b)=Tint(type);
        float power=type==WeatherType.Clear?1:_intensity;
        if(power<=.01f)return;

        bool sun=type is WeatherType.Clear or WeatherType.Heat;
        DrawBanks(r,w,h,type);
        float t=_time;
        if(sun)
        {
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
        }
        DrawContacts(r,type,power);
    }

    private void DrawContacts(SpriteRenderer r,WeatherType type,float power)
    {
        var (red,g,b)=Tint(type);
        int rain=WeatherRules.RainLevel(type), snow=WeatherRules.SnowLevel(type);
        for(int i=0;i<_feetCount;i++)
        {
            var (x,y,id,z)=_feet[i];
            float phase=Frac(_time*(rain>=0?3.6f:2.1f)+id*.317f);
            float a=power*MathF.Sin(phase*MathF.PI);
            float size=z*(6+phase*(12+Math.Max(0,Math.Max(snow,rain))*3));
            if(WaterProbe?.Invoke(x,y)==true)
            {
                r.BeginLineBatch();
                for(int k=0;k<12;k++)
                {
                    float angle=k*MathF.PI/6, next=(k+1)*MathF.PI/6;
                    r.AddLine(x+size*MathF.Cos(angle),y+size*.5f*MathF.Sin(angle),
                        x+size*MathF.Cos(next),y+size*.5f*MathF.Sin(next),z,red,g,b,a*.52f);
                }
                r.EndLineBatch();
            }
            else if(rain>=0 || type==WeatherType.Hail)
            {
                r.BeginLineBatch();
                for(int side=-1;side<=1;side+=2)
                {
                    float dx=side*size, dy=-9*z*phase*(1-phase)*4;
                    r.AddLine(x+dx*.68f,y+dy*.72f,x+dx,y+dy,1.5f*z,red,g,b,a*.72f);
                    r.AddLine(x+dx*.48f,y+2*z,x+dx,y,1.2f*z,red,g,b,a*.5f);
                }
                r.EndLineBatch();
                if(type==WeatherType.AcidRain)
                    r.FillGlow(x,y-18*phase*z,size,size,red,g,b,.32f*a);
            }
            else if(type==WeatherType.Aurora)
                r.FillGlow(x,y,size,size*.36f,red,g,b,a*.18f);
            else
            {
                float drift=type is WeatherType.Wind or WeatherType.Sandstorm or WeatherType.Blizzard?size:0;
                if(snow<0) a *= (1f-_wet*.87f) * (1f-_cover);
                float lift=type==WeatherType.Heat?size*1.6f:size*.34f;
                r.FillGlow(x+drift*_dirX,y+drift*_dirY-lift,size,size*.56f,red,g,b,
                    a*(snow>=0?.52f:type==WeatherType.Clear?.16f:.32f),14);
            }
        }
    }
}
#endif
