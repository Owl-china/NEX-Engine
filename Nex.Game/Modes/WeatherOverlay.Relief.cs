#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private Texture? _relief;
    // Shared by wind wakes and surface reflections, irrespective of which
    // weather effect first requests the terrain texture for this map.
    internal InlandField? ReliefBasins { get; set; }
    internal OceanMesh? DaylightSea { get; set; }
    internal OceanMesh? HeatGlintFilter { get; private set; }
    private Texture? _sunWater;

    internal void ReleaseWeatherTextures()
    {
        ReleaseClouds();
        ClearRegions();
        _weatherNoise?.Dispose();
        _weatherNoise = null;
        _relief?.Dispose();
        _relief = null;
        _sunWater?.Dispose();
        _sunWater = null;
        DaylightSea = null;
        _screenCopy?.Dispose();
        _screenCopy = null;
        _softFlake?.Dispose();
        _softFlake = null;
    }

    // 每个地格只需 4 字节。按地图缓存高程、水面、有效区和固定噪声，
    // 取样和风向都在世界坐标里。战争迷雾在它之后绘制，遮挡规则不变。
    private Texture BuildRelief(GameWorld world)
    {
        var field=ReliefBasins;
        int w=world.Width, h=world.Height;
        var data=new byte[checked(w*h*4)];
        var sea=DaylightSea;
        // Keep elevation, inland highlights, validity and noise intact. WakePS
        // and the other weather effects read those same four channels.
        var mirror=sea!=null && GraphicsQuality.Active.Allows(QualityLevel.Medium)
            ? new byte[data.Length] : null;
        var random=new Random(5089);
        for (int y=0; y<h; y++)
        for (int x=0; x<w; x++)
        {
            int cell=x+y*w;
            data[4*cell]=(byte)Math.Clamp((int)world.LevelAt(x,y),0,255);
            // A water mask above .74 is fully saturated in GroundAirPS. The remaining
            // headroom encodes local specular attenuation without a second texture.
            if(world.TerrainAt(x,y)==TerrainType.Water)
            {
                var reach=field?.Get(x,y) ?? default;
                float freshwater=(reach.A.W+reach.B.W+reach.C.W+reach.D.W)*.25f;
                data[4*cell+1]=(byte)(255-55*freshwater);
                if(mirror!=null)sea!.WriteMarineLight(mirror.AsSpan(cell*4,2),x,y,data[4*cell+1]);
            }
            data[4*cell+2]=_cells==null || _cells[cell] ? (byte)255 : (byte)0;
            data[4*cell+3]=(byte)random.Next(256);
        }
        _sunWater?.Dispose();
        _sunWater=mirror==null ? null : Texture.FromLinearGround(w,h,mirror);
        return Texture.FromTiledPixels(w,h,data);
    }

    // 同一批地表天气每帧只提交一次。极光的天空光幕和极热的空气折射仍在大气层。
    internal static bool SurfaceReflection(WeatherType type) =>
        type is WeatherType.Clear or WeatherType.Heat or WeatherType.Aurora;

    public void DrawGroundWeather(SpriteRenderer r, int width, int height, WeatherType type,
        bool showInland)
    {
        if (_surfaceWorld is not { } world || _zoom<=0 || height<=0) return;
        if (type == WeatherType.Heat && _intensity > .01f)
        {
            // The sea already reflects the sun. Keep the legacy crossed lines
            // outside the marine material only, without changing rain probes.
            HeatGlintFilter=DaylightSea;
            try { DrawSunGlints(r,width,height,_intensity * (.12f + .88f * Daylight)); }
            finally { HeatGlintFilter=null; }
        }
        var q=GraphicsQuality.Active;
        int snow=WeatherRules.SnowLevel(type);
        int kind=type switch
        {
            WeatherType.Smog => 1,
            WeatherType.Aurora => 2,
            WeatherType.Wind => 3,
            WeatherType.Sandstorm or WeatherType.DustDevil => 4,
            WeatherType.AcidRain => 5,
            WeatherType.Clear => 6,
            WeatherType.Heat => 7,
            WeatherType.ElectromagneticStorm => 8,
            _ when snow>0 => 9,
            _ => 0
        };
        if (kind==0 || (kind>1 && !q.Allows(QualityLevel.Medium))) return;
        float power=type==WeatherType.Clear ? 1 : _intensity;
        if (type==WeatherType.DustDevil) power*=.36f;
        if (power<=.004f || (kind is 6 or 7 && Daylight<.01f)) return;
        _relief ??= BuildRelief(world);
        float soften=showInland && ReliefBasins is {} field ? 1-field.Rules.Highlights : 0;
        float view=Math.Min(width,_viewWidth);
        var mirror=kind is 6 or 7 ? _sunWater : null;
        // Snow level and ion flash are unused by the daylight branch. The
        // positive offset distinguishes Reflection=0 from a missing mask.
        var optics=OceanOptics.Config;
        r.WeatherQuad(_relief, WeatherEffect.GroundAir, new(0,0,view,height),Settings(power),
            new(_originX,_originY,1/_zoom,kind),new(_airX,_airY,_airDirection.X,_airDirection.Y),
            new(1f/world.Width,1f/world.Height,world.Width,world.Height),
            new(view/height,mirror==null ? snow : 1+optics.Reflection,kind is 6 or 7 ? soften : _gale,
                mirror==null ? IonFlash : optics.SandTransmission),mirror);
    }
}
#endif
