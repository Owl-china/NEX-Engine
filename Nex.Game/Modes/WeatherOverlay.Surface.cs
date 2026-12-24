#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private Texture? _wetAtlas, _vapour, _dustBank, _softFlake;
    private float _wet, _cover, _airX, _airY, _originX, _originY, _zoom = 1;
    private GameWorld? _surfaceWorld;
    private int _maxLevel;
    private byte[,]? _derivedCorners, _viewCorners;
    private byte[]? _surfaceLevels;
    private (float X, float Y, float Zoom, int Width, int Height)? _surfaceView;
    private float _flowX, _flowY;
    public (float X, float Y) FogOffset => (_airX / SpanX + _airY / SpanY, _airY / SpanY - _airX / SpanX);

    // Anchor ground events to the same projected origin as the terrain, even during zoom.
    public void SetView(GameWorld world, float originX, float originY, float zoom, int maxLevel = 0,
        bool[]? cells = null, int viewWidth = 0, int viewHeight = 0)
    {
        _maxLevel = maxLevel;
        _viewWidth = Math.Max(0, viewWidth);
        _viewHeight = Math.Max(0, viewHeight);
        if (!ReferenceEquals(_surfaceWorld, world) || !ReferenceEquals(_cells, cells))
        {
            _surfaceView = null;
            _landBlocks = null;
            _derivedCorners = _viewCorners = null;
            _surfaceLevels = null;
            _surfaceWorld = world;
            ConfigureField(world, cells);
            _ = SnowPixels;
            ResetClouds();
            ResetTracks();
            _feetCount = 0;
            _flowX = _flowY = _airX = _airY = 0;
            _wet = _cover = 0;
            _poolLevel = _poolClock = _rainPower = 0;
            _poolSites.Clear();
            ResetPoolContacts();
            _poolBounds = null;
            _activeSplashes = _activeRipples = _activeHails = _activeDrops = 0;
            _impactBudget = _waterBudget = _pulseTime = _pulseWait = 0;
            _nextStrike = 2.2f;
            _activeHeatPatches = _iceCount = _boltCount = 0;
        }
        _originX = originX;
        _originY = originY;
        _zoom = zoom;
    }

    private void AdvanceSurface(float dt, WeatherType type)
    {
        int snow = WeatherRules.SnowLevel(type), rain = WeatherRules.RainLevel(type);
        float deposition = snow < 0 ? 0 : (snow switch { 0 => .012f, 1 => .024f, 2 => .043f, _ => .066f }) * _intensity;
        float water = rain >= 0 ? (.08f + rain * .095f) * _intensity :
            type == WeatherType.Hail ? .13f * _intensity : 0f;
        float melt = snow >= 0 ? 0f : MathF.Min(_cover, dt * (type == WeatherType.Heat ? .22f : .043f + .16f * water));
        _cover = Math.Clamp(_cover + dt * deposition - melt, 0, 1);
        // 新雪会更快填平脚印。没有积雪时清除本局留下的痕迹。
        if (_cover < .04f) ResetTracks();
        else _trackClock += dt * (1f + 32f * deposition);
        float drying = type == WeatherType.Heat ? .24f : .018f + .026f * Daylight;
        // Exposed meltwater evaporates more slowly while the ground is still cold.
        if (melt > 0 && type != WeatherType.Heat) drying *= .16f;
        _wet = Math.Clamp(_wet + .7f * melt + dt * (water - (water > 0 ? 0 : drying)), 0, 1);
        _poolLevel = RainPools.Advance(_poolLevel,type,_intensity,dt,Daylight);
        _rainPower = (rain+1)*.25f*_intensity;
        _poolClock += dt*2.4f*_rainPower;
        if (_poolLevel <= .02f || _cover >= .995f)
        {
            if (_waves.Count != 0 || _visiblePools.Count != 0 || _strides.Count != 0) ResetPoolContacts();
        }

        float flow = type switch
        {
            WeatherType.Storm or WeatherType.Sandstorm or WeatherType.Blizzard => 102,
            WeatherType.Wind => 67,
            WeatherType.Smog => 6,
            _ => 19
        };
        float gust = 1f + .24f * MathF.Sin(_time * 1.27f) + .12f * MathF.Sin(_time * 2.37f);
        _flowX += (_dirX * flow * gust - _flowX) * (1 - MathF.Exp(-dt * 3));
        _flowY += (_dirY * flow * gust - _flowY) * (1 - MathF.Exp(-dt * 3));
        _airX += _flowX * dt;
        _airY += _flowY * dt;
        AdvanceClouds(dt, type);
    }

    // Periodic value noise keeps the sample continuous on both sides of every tile.
    // All noise layers share the same integer lattice. Keep the original interpolation.
    private static readonly float[] FieldSeeds = BuildSeeds();
    private static float[] BuildSeeds()
    {
        var seeds = new float[64 * 64];
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            seeds[y * 64 + x] = Lattice(x, y);
        return seeds;
    }

    private static float Lattice(int x, int y)
    {
        uint h = unchecked((uint)(x * 374761393 + y * 668265263));
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        return (h >> 8) / 16777216f;
    }

    private static float Field(float u, float v, int period)
    {
        static float Hash(int x, int y, int mask) => mask < 64
            ? FieldSeeds[(y & mask) * 64 + (x & mask)]
            : Lattice(x & mask, y & mask);
        float x = u * period, y = v * period;
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), m = period - 1;
        x -= ix; y -= iy;
        x *= x * (3 - 2 * x);
        y *= y * (3 - 2 * y);
        float a = Hash(ix, iy, m) * (1-x) + Hash(ix+1, iy, m) * x;
        float b = Hash(ix, iy+1, m) * (1-x) + Hash(ix+1, iy+1, m) * x;
        return a + (b-a)*y;
    }

    private const int SpanX = 60, SpanY = 30, Tiles = 8, Samples = 32;

    private static Texture WetAtlas()
    {
        const int w = Samples * Tiles, h = w;
        byte[] data = new byte[w*h*4];
        for (int y = 0; y < h; ++y)
        for (int x = 0; x < w; ++x)
        {
            float u = (x + .5f) / w, v = (y + .5f) / h;
            float n = Field(u,v,4)*.46f + Field(u,v,16)*.31f + Field(u,v,32)*.14f + Field(u,v,128)*.09f;
            float glass = Math.Clamp((.43f - n) * 11, 0, 1);
            float sheen = glass * (.33f + .48f * Field(u + .17f, v + .39f, 32));
            int j = (y*w+x)*4;
            data[j] = (byte)(9 + 143*sheen);
            data[j+1] = (byte)(21 + 154*sheen);
            data[j+2] = (byte)(34 + 167*sheen);
            data[j+3] = (byte)(49 + 32*glass);
        }
        return Texture.FromTiledPixels(w,h,data);
    }

    // Called after terrain and before units, world lighting and fog of war.
    public void DrawSurface(SpriteRenderer r, int width, int height, bool[]? mapCells, byte[,]? corners)
    {
        var world = _surfaceWorld;
        if (world is null || (_wet < .005f && _cover < .005f && _poolLevel < .02f)) return;
        float w = SpanX * _zoom, h = SpanY * _zoom;
        float left = -_originX/w, top = -_originY/h, right = left+width/w, bottom = top+height/h+.5f*_maxLevel;
        int x0 = Math.Max(0,(int)MathF.Floor(top+left)-2), y0 = Math.Max(0,(int)MathF.Floor(top-right)-2);
        int x1 = Math.Min(world.Width,(int)MathF.Ceiling(bottom+right)+2);
        int y1 = Math.Min(world.Height,(int)MathF.Ceiling(bottom-left)+2);
        if (_wet >= .005f) _wetAtlas ??= WetAtlas();

        if (x1 <= x0 || y1 <= y0) return;
        // 优先使用地图自身的坡面角点。普通地图和沙盘也必须共用边，不能逐格平移雪层。
        if (corners == null)
        {
            if (_derivedCorners == null || !ReferenceEquals(_surfaceLevels,world.TileLevels))
            {
                _derivedCorners = WeatherSurfaceGrid.FromLevels(world,mapCells,WaterLevels);
                _surfaceLevels = world.TileLevels;
            }
            corners = _derivedCorners;
        }
        // 镜头和地形不变时只更新透明度。
        var view = (_originX, _originY, _zoom, width, height);
        if (!ReferenceEquals(_viewCorners,corners) || _surfaceView != view)
        {
            BuildSurface(world, mapCells, corners, x0, y0, x1, y1, width, height, w*.5f, h*.5f);
            if (!ReferenceEquals(_viewCorners,corners)) _poolBounds = null;
            _surfaceRevision = System.Threading.Interlocked.Increment(ref _nextSurface);
            _viewCorners = corners;
            _surfaceView = view;
        }
        if (_wetAtlas != null && _wet*(1-_cover) >= .001f)
            DrawLayer(r,_wetAtlas,_wet*(1-_cover),true);
        if (_poolLevel > .02f)
            DrawPools(r,world,mapCells,corners,x0,y0,x1,y1,width,height);
        if (_surfaceIndices != 0 && _cover >= .005f && SnowPixels.IsCompletedSuccessfully)
        {
            var phases = SnowMaterial.Phases(_cover);
            if (r.PackedSnow)
            {
                const int size=Samples*SnowTiles;
                _snowAtlas ??= Texture.FromTiledPixels(size,size,SnowPixels.Result);
                r.DrawSnow(_snowAtlas,_surfaceRevision,_surfaceXY,_snowUV,_surfaceColor,_snowWeight,
                    _surfaceVertices,_surfaceFaces,_surfaceIndices,phases);
            }
            else
            {
                _snowLayers ??= SnowLayers();
                for (int pass=0;pass<SnowPasses;pass++)
                    if (phases[pass]>0) DrawLayer(r,_snowLayers[pass],phases[pass],false);
            }
        }
        DrawTracks(r, width, height);
    }

    private static Texture Cloud(byte red, byte green, byte blue)
    {
        const int size = 256;
        byte[] data = new byte[size*size*4];
        for (int i = 0; i < size*size; ++i)
        {
            float u = (i%size)/256f, v = (i/size)/256f;
            float n = Field(u,v,4)*.50f+Field(u,v,8)*.24f+Field(u,v,16)*.14f+Field(u,v,32)*.08f+Field(u,v,64)*.04f;
            data[i*4] = red; data[i*4+1] = green; data[i*4+2] = blue;
            data[i*4+3] = (byte)(255 * Math.Clamp((n-.29f)*2.4f,0,1));
        }
        return Texture.FromPixels(size,size,data);
    }

    private void Drift(SpriteRenderer r, Texture tex, int width, int height, float scale, float aspect,
        float speed, float strength)
    {
        float w = scale * _zoom, h = w * aspect;
        float x0 = (Frac((_originX + _airX * speed * _zoom)/w) - 1) * w;
        float y0 = (Frac((_originY + _airY * speed * _zoom)/h) - 1) * h;
        r.BeginSpriteBatch();
        for (float y = y0; y < height; y += h)
        for (float x = x0; x < width; x += w)
            r.Draw(tex,x,y,w,h,strength);
        r.EndSpriteBatch();
    }

    private void DrawBanks(SpriteRenderer r, int w, int h, WeatherType type)
    {
        float sun = .34f + .66f * Daylight;
        float power = type == WeatherType.Clear ? 1 : _intensity;
        if (type == WeatherType.Aurora || power < .01f) return;
        bool dust = type == WeatherType.Sandstorm;
        int rain = WeatherRules.RainLevel(type), snow = WeatherRules.SnowLevel(type);
        if (type is WeatherType.Clear or WeatherType.Heat) return;
        float mist = type switch {
            WeatherType.Wind => .05f, WeatherType.Sandstorm => .35f, WeatherType.Smog => .105f,
            WeatherType.Hail => .16f, WeatherType.Blizzard => .32f,
            _ => snow >= 0 ? .09f + .052f*snow : .06f + .036f*rain
        };
        Texture bank = dust ? _dustBank ??= Cloud(232,182,111) : _vapour ??= Cloud(210,222,234);
        Drift(r,bank,w,h,977,dust || type == WeatherType.Blizzard ? .38f : .64f,1.37f,mist*power*sun);
    }
}
#endif

