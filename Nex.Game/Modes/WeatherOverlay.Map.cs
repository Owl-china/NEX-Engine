#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 地图投影坐标以 (0,0) 地砖左上角为原点，落点选定后不随镜头移动。
    private bool[]? _cells;
    public bool HasLand => _land.Count > 0;
    public bool HasWater => _sites.Count > _land.Count;
    private readonly List<int> _sites = new(), _land = new();
    private readonly Random _groundRandom = new();
    private int _fieldWidth = 1600, _fieldHeight = 900, _viewWidth, _viewHeight;
    private float _fieldLeft, _fieldTop, _fieldUnit = 1, _density = 1;
    private float FieldScale => _fieldUnit * _zoom;
    private float DetailScale => Math.Clamp(MathF.Sqrt(FieldScale), .65f, 2f);
    private float ScreenX(float x) => _originX + x * _zoom;
    private float ScreenY(float y) => _originY + y * _zoom;

    private void ConfigureField(GameWorld world, bool[]? cells)
    {
        _cells = cells;
        _sites.Clear();
        _land.Clear();
        float left = float.MaxValue, right = float.MinValue, top = left, bottom = right;
        for (int y = 0; y < world.Height; y++)
        for (int x = 0; x < world.Width; x++)
        {
            int index = y * world.Width + x;
            if (cells != null && !cells[index]) continue;
            _sites.Add(index);
            if (world.TerrainAt(x,y) != TerrainType.Water) _land.Add(index);
            float sx = 30 * (x-y), sy = 15 * (x+y-world.LevelAt(x,y));
            left = MathF.Min(left, sx);
            right = MathF.Max(right, sx + 60);
            top = MathF.Min(top, sy);
            bottom = MathF.Max(bottom, sy + 30);
        }

        if (_sites.Count == 0) return;
        _fieldLeft = left - 80;
        _fieldTop = top - 100;
        float w = right-left+160, h = bottom-top+200;
        // 大地图只降低空气粒子的采样密度。落雷和热浪仍按真实地格放置。
        _fieldUnit = MathF.Max(1, MathF.Sqrt(w*h / (1600f*900*32)));
        _fieldWidth = (int)MathF.Ceiling(w / _fieldUnit);
        _fieldHeight = (int)MathF.Ceiling(h / _fieldUnit);
        _density = Math.Clamp(_fieldWidth * (float)_fieldHeight / (1600f*900), .1f, 32);
        _activeFlakes = _activeGusts = _activeDebris = _activeLeaves = _activeStones = 0;
        _activePuffs = _activeSand = _activeGrit = 0;
        _activeHeatDust = 0;
        ResizeField();
    }

    private void ResizeField()
    {
        _drops = new Drop[Capacity(MaxDrops,18)];
        _hails = new Hail[Capacity(MaxHails)];
        _flakes = new Flake[Capacity(MaxFlakes,12)];
        _gusts = new Gust[Capacity(MaxGusts,17)];
        _debris = new Debris[Capacity(MaxDebris)];
        _leaves = new Leaf[Capacity(MaxLeaves)];
        _stones = new Stone[Capacity(MaxStones)];
        _puffs = new Puff[Capacity(MaxPuffs,15)];
        _sand = new Sand[Capacity(MaxSand,10)];
        _grit = new Grit[Capacity(MaxGrit)];
        ResetGlass();
        _splashes = new Splash[Capacity(MaxSplashes)];
        _ripples = new Ripple[Capacity(MaxRipples)];
        _heatDust = new HeatDust[Capacity(MaxHeatDust,14)];
    }

    // 远处降水走着色器，CPU 保留接地、弹跳和可交互的粒子。大图不重复承担整层远景。
    private int Capacity(int density,int areaLimit=32) =>
        Math.Max(1,(int)MathF.Ceiling(density*MathF.Min(areaLimit,_density)));

    private (float X,float Y) Site(List<int> sites, Random rng)
    {
        var world = _surfaceWorld!;
        int index = sites[rng.Next(sites.Count)];
        int x = index % world.Width, y = index / world.Width;
        float u = rng.NextSingle() * .86f + .07f, v = rng.NextSingle() * .86f + .07f;
        return (30 * (1 + x-y+u-v), 15 * (x+y+u+v-world.LevelAt(x,y)));
    }

    private bool FieldTerrain(float x, float y, out TerrainType terrain) =>
        MapTerrain(_fieldLeft + _fieldUnit*x, _fieldTop + _fieldUnit*y, out terrain,out _,true);

    // 与地形拾取一致，优先命中较高的地格，排除菱形地图外的空白。
    private bool MapTerrain(float x, float y, out TerrainType terrain) =>
        MapTerrain(x,y,out terrain,out _);

    private bool MapTerrain(float x, float y, out TerrainType terrain, out int level,bool local=false)
    {
        level=0;
        terrain = TerrainType.Clear;
        if (_surfaceWorld is not {} world) return true;
        float a = (x - 30) / 60;
        float b = y / 30;
        for (int h = _maxLevel; h >= 0; --h)
        {
            int tx = (int)MathF.Floor(b + a + .5f*h), ty = (int)MathF.Floor(b - a + .5f*h);
            if ((uint)tx >= world.Width || (uint)ty >= world.Height ||
                (_cells != null && !_cells[ty * world.Width + tx]) || world.LevelAt(tx,ty) != h) continue;
            if(local && !ObservedTile(tx,ty))return false;
            level=h;
            terrain = world.TerrainAt(tx,ty);
            return true;
        }
        return false;
    }

    private bool Project(ref float x, ref float y, float margin = 28)
    {
        float sx = ScreenX(_fieldLeft + x*_fieldUnit), sy = ScreenY(_fieldTop + y*_fieldUnit);
        if (sx < -margin || sx > _viewWidth+margin || sy < -margin || sy > _viewHeight+margin ||
            !FieldTerrain(x,y,out _)) return false;
        x = sx;
        y = sy;
        return true;
    }

    private const float ViewStrikeChance = .60f;

    // 同一组内落点之间保留实际地图距离，小地图没有足够空间时就减少道数。
    private bool PickStrike(int n, out float x, out float y, float viewChance)
    {
        x = y = 0;
        if (_sites.Count == 0) return false;

        // 每组只给第一道雷一次视口加权机会。预留上方空间展示下劈过程，
        // 视口落在地图边缘、采不到有效地格时，仍按全图随机选点。
        if (n == 0 && _viewWidth > 0 && _viewHeight > 0 && _zoom > 0 &&
            _stormRandom.NextSingle() < viewChance)
        {
            for (int attempt = 0; attempt < 16; ++attempt)
            {
                x = (_viewWidth * (.04f + .92f * _stormRandom.NextSingle()) - _originX) / _zoom;
                y = (_viewHeight * (.15f + .81f * _stormRandom.NextSingle()) - _originY) / _zoom;
                if (MapTerrain(x, y, out _,out _,true)) return true;
            }
        }

        for (int attempt = 0; attempt < 24; ++attempt)
        {
            (x,y) = Site(_sites, _stormRandom);
            if(_local!=null && !MapTerrain(x,y,out _,out _,true))continue;
            bool free = true;
            for (int j = 0; j < n; j++)
            {
                float dx = x - _bolts[j].X[^1], dy = 2 * (y - _bolts[j].Y[^1]);
                if (dx*dx + dy*dy < 720*720) { free = false; break; }
            }
            if (free) return true;
        }
        return false;
    }

    public float StrikeVolume
    {
        get
        {
            float gain = 0;
            for (int j = 0; j < _boltCount; ++j)
            {
                float x = ScreenX(_bolts[j].X[^1]), y = ScreenY(_bolts[j].Y[^1]);
                float dx = (x - Math.Clamp(x,0,_viewWidth)) / _zoom;
                float dy = (y - Math.Clamp(y,0,_viewHeight)) / _zoom;
                gain = MathF.Max(gain, 1 / (1 + (dx*dx + dy*dy)/1250000f));
            }
            return gain;
        }
    }
}
#endif
