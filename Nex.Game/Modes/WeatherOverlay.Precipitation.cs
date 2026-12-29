#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 近景有碰撞的雨雪仍由 CPU 更新。以固定世界格距在 GPU 补足远处的细雨和雪粉。
    private Vector2 _fallTravel, _fallVelocity;

    private void AdvanceFall(WeatherType type, float dt)
    {
        if(_areas==null)
            MoveFall(type,dt,ref _fallTravel,ref _fallVelocity);
        else foreach(var area in _areas)
            MoveFall(area.Region.Sky.Type,dt,ref area.Travel,ref area.Velocity);
    }
    private void MoveFall(WeatherType type,float dt,ref Vector2 travel,ref Vector2 velocity)
    {
        int rain = WeatherRules.RainLevel(type), snow = WeatherRules.SnowLevel(type);
        if (snow >= 0)
        {
            float speed = snow == 3 ? 233 : 29+snow*18;
            velocity = _airDirection*(speed*(.94f+.19f*MathF.Sin(_time*1.29f)));
            velocity.Y += 42+snow*11;
        }
        else if (rain >= 0 || type == WeatherType.Hail)
        {
            float speed = type == WeatherType.Hail ? 767 : 440+rain*164;
            velocity = new Vector2(SlantFor(type),1)*speed*(1+.24f*_dirY);
        }
        else
        {
            velocity = travel = default;
            return;
        }
        travel += dt*velocity;
    }

    private void DrawFall(SpriteRenderer r, int width, int height, WeatherType type)
    {
        float view=Math.Min(_viewWidth,width);
        if(_areas==null)
        {
            DrawRegionalFall(r,new(0,0,view,height),type,_intensity,_fallTravel,_fallVelocity,null,0);
            return;
        }
        foreach(var area in _areas)
        {
            var sky=area.Region.Sky;
            if(sky.Intensity<.006f || WeatherRules.RainLevel(sky.Type)<0 &&
                WeatherRules.SnowLevel(sky.Type)<0 && sky.Type!=WeatherType.Hail)continue;
            _climateMask??=BuildClimateMask(_surfaceWorld!);
            float left=Math.Max(0,ScreenX(area.Left)),right=Math.Min(view,ScreenX(area.Right));
            float top=Math.Max(0,ScreenY(area.Top)),bottom=Math.Min(height,ScreenY(area.Bottom));
            if(right<=left || bottom<=top)continue;
            DrawRegionalFall(r,new(left,top,right-left,bottom-top),sky.Type,sky.Intensity,
                area.Travel,area.Velocity,_climateMask,1+(int)area.Region.Climate);
        }
    }
    private void DrawRegionalFall(SpriteRenderer r,Vector4 clip,WeatherType type,float strengthHere,
        Vector2 travel,Vector2 velocity,Texture? climateMask,int tag)
    {
        int rain = WeatherRules.RainLevel(type), snow = WeatherRules.SnowLevel(type);
        bool hail = type == WeatherType.Hail;
        if ((rain < 0 && snow < 0 && !hail) || strengthHere < .006f) return;
        int level = hail ? 1 : Math.Max(snow,rain);
        Vector3 tint = type switch
        {
            WeatherType.AcidRain => new(.805f,.888f,.572f),
            WeatherType.Hail => new(.824f,.931f,.99f),
            _ when snow >= 0 => new(.94f,.972f,1),
            _ => new(.774f,.857f,.962f)
        };
        tint *= .56f+.44f*Daylight;
        float strength = snow >= 0 ? .93f : hail ? .86f : .79f+.07f*level;
        float slant = snow >= 0 ? 0 : SlantFor(type);
        float coverage = .50f+.5f*strengthHere;
        float smear = snow == 3 ? 1.83f : .081f*level;
        var parameters=Settings(strengthHere*strength);
        parameters.Z=tag; // Fall already bakes daylight into the tint.
        r.WeatherQuad(Noise,WeatherEffect.Fall,clip,
            parameters,new(_originX,_originY,1/_zoom,snow >= 0 ? 1 : hail ? 2 : 0),
            new(travel,level,coverage),new(tint,slant),new(velocity,smear,_time*.052f),climateMask);
    }
}
#endif
