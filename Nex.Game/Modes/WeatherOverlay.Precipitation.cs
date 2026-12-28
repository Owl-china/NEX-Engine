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
        int rain = WeatherRules.RainLevel(type), snow = WeatherRules.SnowLevel(type);
        if (snow >= 0)
        {
            float speed = snow == 3 ? 233 : 29+snow*18;
            _fallVelocity = _airDirection*(speed*(.94f+.19f*MathF.Sin(_time*1.29f)));
            _fallVelocity.Y += 42+snow*11;
        }
        else if (rain >= 0 || type == WeatherType.Hail)
        {
            float speed = type == WeatherType.Hail ? 767 : 440+rain*164;
            _fallVelocity = new Vector2(SlantFor(type),1)*speed*(1+.24f*_dirY);
        }
        else
        {
            _fallVelocity = _fallTravel = default;
            return;
        }
        _fallTravel += dt*_fallVelocity;
    }

    private void DrawFall(SpriteRenderer r, int width, int height, WeatherType type)
    {
        int rain = WeatherRules.RainLevel(type), snow = WeatherRules.SnowLevel(type);
        bool hail = type == WeatherType.Hail;
        if ((rain < 0 && snow < 0 && !hail) || _intensity < .006f) return;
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
        float coverage = .50f+.5f*_intensity;
        float smear = snow == 3 ? 1.83f : .081f*level;
        r.WeatherQuad(Noise,WeatherEffect.Fall,new(0,0,Math.Min(_viewWidth,width),height),
            Settings(_intensity*strength),new(_originX,_originY,1/_zoom,snow >= 0 ? 1 : hail ? 2 : 0),
            new(_fallTravel,level,coverage),new(tint,slant),new(_fallVelocity,smear,_time*.052f));
    }
}
#endif
