#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // RG 对应相邻两张深度切片，同一次双线性采样就可以做三线性体噪声。
    // 固定数据，和模拟的随机源无关，进图后首次使用时仅上传 256 KiB。
    private Texture? _weatherNoise;
    private Texture Noise => _weatherNoise ??= Texture.FromTiledPixels(256, 256, BuildNoise());

    private static byte[] BuildNoise()
    {
        var table = new byte[256 * 256 * 4];
        new Random(14219).NextBytes(table);
        for (int y = 0; y < 256; ++y)
        for (int x = 0; x < 256; ++x)
            table[(y * 256 + x) * 4 + 1] = table[(((y + 17) & 255) * 256 + ((x + 37) & 255)) * 4];
        return table;
    }

    private Vector4 Settings(float strength) =>
        new(_time, strength, Daylight, (int)GraphicsQuality.Active.Level);

    // 以米色、冷灰和青灰区分悬尘、水汽和冰晶。只在风暴中顺风拉伸雾带。
    private void DrawBanks(SpriteRenderer r, int w, int h, WeatherType type)
    {
        if (type == WeatherType.Aurora) return;
        float power = type == WeatherType.Clear ? 1f : _intensity;
        if (power <= .005f || _zoom <= 0) return;
        int rain = WeatherRules.RainLevel(type), snow = WeatherRules.SnowLevel(type);
        if (type==WeatherType.ElectromagneticStorm)
        {
            r.WeatherQuad(Noise,WeatherEffect.Air,new(0,0,Math.Min(w,_viewWidth),h),Settings(power),
                new(_originX,_originY,1/_zoom,2),new(_airX,_airY,_dirX,_dirY),new(_gale,_arc,0,0),
                new(ScreenX(_ionCenter.X),ScreenY(_ionCenter.Y),IonFlash,0));
            return;
        }
        Vector4 medium = type switch
        {
            WeatherType.Clear => new(1,.956f,.846f,.057f*Daylight),
            WeatherType.Heat => new(1,.894f,.666f,.159f*Daylight),
            WeatherType.Smog => new(.88f,.861f,.766f,.22f),
            WeatherType.Wind => new(.86f,.814f,.714f,.113f),
            WeatherType.Sandstorm => new(.924f,.688f,.40f,.44f),
            WeatherType.Storm => new(.603f,.683f,.746f,.324f),
            WeatherType.Hail => new(.71f,.788f,.823f,.201f),
            WeatherType.Blizzard => new(.874f,.935f,.99f,.435f),
            WeatherType.AcidRain => new(.755f,.809f,.546f,.182f),
            WeatherType.Tornado => new(.47f,.527f,.493f,.329f),
            WeatherType.DustDevil => new(.97f,.787f,.531f,.175f),
            WeatherType.FireWhirl => new(.418f,.283f,.19f,.248f),
            WeatherType.Waterspout => new(.65f,.78f,.841f,.285f),
            _ when snow >= 0 => new(.87f,.913f,.965f,.094f+.063f*snow),
            _ => new(.74f,.806f,.87f,.08f+.051f*rain)
        };
        if (medium.W < .001f) return;
        float daylight = .30f+.70f*Daylight;
        medium *= new Vector4(daylight,daylight,daylight,1);
        bool gale = type is WeatherType.Storm or WeatherType.Sandstorm or WeatherType.Blizzard
            or WeatherType.Tornado or WeatherType.Waterspout or WeatherType.Wind;
        float streak = gale ? .48f : rain >= 0 ? .22f : 0;
        float speed = type == WeatherType.Smog ? .86f : gale ? 1.55f : 1.16f;
        Vector4 rim = type switch
        {
            WeatherType.Sandstorm or WeatherType.DustDevil => new(.98f,.77f,.44f,streak),
            WeatherType.Blizzard => new(.953f,.98f,1,streak),
            _ => new(0,0,0,streak)
        };
        rim *= new Vector4(daylight,daylight,daylight,1);
        r.WeatherQuad(Noise, WeatherEffect.Air, new(0,0,Math.Min(w,_viewWidth),h),
            Settings(power), new(_originX,_originY,1/_zoom,gale?.78f:0),
            new(_airX*speed,_airY*speed,_airDirection.X,_airDirection.Y),medium,rim);
    }

    private Vector2 _airDirection = -Vector2.UnitX, _windAcceleration;
    private bool _windReady;
    private Vector2 _spawnHeading = -Vector2.UnitX;
    internal Vector2 WindVelocity => _airDirection;
    internal Vector2 WindTravel => new(_airX, _airY);

    private void UpdateAirDirection(float dt)
    {
        WindResponse.Step(_windDirection,dt,ref _windReady,ref _airDirection,ref _windAcceleration);
        _spawnHeading=_airDirection.LengthSquared()>.0025f ? Vector2.Normalize(_airDirection) :
            new Vector2(WindForces.Direction(_windDirection).X,WindForces.Direction(_windDirection).Y);
    }

    private void DrawAurora(SpriteRenderer r, int width, int height,float intensity)
    {
        if (intensity <= .005f || width <= 0 || height <= 0) return;
        float w = Math.Min(width,_viewWidth), sky = .457f * height;
        // 极光只照亮天际和雪地，不再发生近地放电。日照使光弧逐渐隐入天色。
        float gain = intensity * (1 - .57f*Daylight);
        r.SetLightingPass(true);
        r.Fill(0,0,w,height,.017f,.046f,.095f,gain*.23f);
        int samples = GraphicsQuality.Active.AuroraSamples;
        r.WeatherQuad(Noise,WeatherEffect.Aurora,new(0,0,w,sky),Settings(gain),
            new(w/Math.Max(1,height),w,sky,_time),new(samples,0,0,0),default,default);
        r.SetLightingPass(false);
    }
}
#endif
