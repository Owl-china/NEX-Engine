#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

/// <summary>只用于地表绘制。雨量与排水共同决定水位，和模拟帧率无关。</summary>
public static partial class RainPools
{
    public static float Advance(float level, WeatherType type, float intensity, float dt, float daylight)
    {
        float rate = WeatherRules.RainLevel(type) switch
        {
            0 => .020f, 1 => .050f, 2 => .108f, 3 => .210f, _ => 0
        };
        float input = rate * Math.Clamp(intensity, 0, 1);
        if (input <= 0)
        {
            float loss = type == WeatherType.Heat ? .15f : .025f + .018f * daylight;
            return Math.Max(0, level - loss * dt);
        }
        float total = input + .022f;
        float equilibrium = input / total;
        return equilibrium + (level - equilibrium) * MathF.Exp(-total * dt);
    }

    // tx,ty 以格心为整数，在未压扁的地平面上计算到最近障碍格边缘的距离。
    public static float Clearance(GameWorld world, bool[]? cells, byte[,] corners, float tx, float ty)
    {
        int cx = (int)MathF.Floor(tx + .5f), cy = (int)MathF.Floor(ty + .5f);
        if (!world.IsInside(cx,cy)) return 0;
        int z = world.LevelAt(cx,cy);
        float best = 9;
        for (int y = cy-3; y <= cy+3; ++y)
        for (int x = cx-3; x <= cx+3; ++x)
        {
            float dx = Math.Max(0, MathF.Abs(x-tx) - .5f);
            float dy = Math.Max(0, MathF.Abs(y-ty) - .5f);
            float d = dx*dx + dy*dy;
            if (d >= best) continue;
            if (world.IsInside(x,y) && (cells == null || cells[y*world.Width+x]) &&
                world.TerrainAt(x,y) is not (TerrainType.Water or TerrainType.Rock) &&
                world.LevelAt(x,y) == z && corners[x,y] == z && corners[x+1,y] == z &&
                corners[x,y+1] == z && corners[x+1,y+1] == z) continue;
            if (d == 0) return 0;
            best = d;
        }
        return MathF.Sqrt(best * 1800);
    }
}

internal sealed partial class WeatherOverlay
{
    private const int PoolW = 224, PoolH = 112, PoolCols = 6, PoolRows = 4;
    private static readonly Lazy<Task<(byte[] Color, byte[] Mask)>> PoolPixels = new(() => Task.Run(BuildPoolPixels));
    private Texture? _poolAtlas;
    private float _poolLevel, _poolClock, _rainPower;
    private (int Left, int Top, int Right, int Bottom)? _poolBounds;
    private readonly record struct PoolSite(float X, float Y, float Size, float Threshold, int Shape, float Phase);
    private readonly List<PoolSite> _poolSites = new();

    // 同一片水由浅滩、泥边和天空反光组成。把轮廓扰动限制在半径内，避免图集串色。
    private static (byte[] Color, byte[] Mask) BuildPoolPixels()
    {
        int width = PoolW * PoolCols;
        byte[] mask = new byte[width * PoolH * PoolRows];
        byte[] pixels = new byte[mask.Length * 4];
        for (int k = 0; k < PoolCols*PoolRows; k++)
        {
            float angle = k * 2.4f, c = MathF.Cos(angle), s = MathF.Sin(angle);
            float aspect = 1.08f + .65f * Lattice(k,307);
            for (int y = 0; y < PoolH; y++)
            for (int x = 0; x < PoolW; x++)
            {
                float a = (x+.5f)*2/PoolW-1, b = (y+.5f)*2/PoolH-1;
                float dist = a*a+b*b;
                if (dist > .95f) continue;
                float u = a*.68f + k*.381f, v = b*.68f + k*.709f;
                float p = a*c+b*s, q = (b*c-a*s)*aspect;
                float bank = .48f*(Field(u,v,4)-.5f) + .27f*(Field(u,v,8)-.5f) +
                             .14f*(Field(u,v,16)-.5f) + .075f*(Field(u,v,32)-.5f);
                float depth = .65f - MathF.Sqrt(p*p+q*q) + bank;
                if (depth < -.075f) continue;
                float rim = Smooth((depth+.075f)*16) * Smooth((.95f-dist)*10);
                float water = Smooth((depth+.015f)*26);
                float sky = Field(u*.77f,v*1.16f,4);
                float shallows = Smooth(depth*3.6f);
                float reflection = Field(u,v*1.8f,8);
                float streak = Field(u*.6f,v*4,16);
                float glint = Smooth((streak-.60f)*3) * (.25f + .75f*sky);
                float lip = Smooth(1-MathF.Abs(depth-.026f)*42) * Smooth((b+.25f)*2);
                // 保留阴天的灰蓝色和泥底，压低天光与细碎高光。
                float shine = 40 + 50*sky + 23*reflection - 14*b + 16*glint + 18*lip + 10*shallows;
                int i = ((k/PoolCols*PoolH+y)*width + k%PoolCols*PoolW+x)*4;
                mask[i/4] = (byte)(255*water*rim);
                pixels[i]   = (byte)Math.Min(255, float.Lerp(29,shine-12,water));
                pixels[i+1] = (byte)Math.Min(255, float.Lerp(31,shine+5,water));
                pixels[i+2] = (byte)Math.Min(255, float.Lerp(31,shine+15,water));
                pixels[i+3] = (byte)(rim * (95 + 20*water + 56*shallows + 6*glint + 6*lip));
            }
        }
        return (pixels,mask);
    }

    private void LocatePools(GameWorld world, bool[]? cells, byte[,] corners, int x0,int y0,int x1,int y1)
    {
        var bounds = (x0/4,y0/4,x1/4,y1/4);
        if (_poolBounds == bounds) return;
        _poolBounds = bounds;
        _poolSites.Clear();
        // 地图坐标决定候选点。额外一圈保证水塘中心移出视口时边缘仍在。
        for (int y = Math.Max(0,y0/4*4-4); y <= y1/4*4+4; y+=4)
        for (int x = Math.Max(0,x0/4*4-4); x <= x1/4*4+4; x+=4)
        {
            float tx = x + 3.3f*Lattice(x+37,y+86);
            float ty = y + 3.3f*Lattice(x+83,y+29);
            int cx = (int)(tx+.5f), cy = (int)(ty+.5f);
            if (!world.IsInside(cx,cy) || !ObservedTile(cx,cy) || world.TerrainAt(cx,cy) == TerrainType.Decoration) continue;
            if (Banks != null && (Banks.HasChannel(cx,cy) ||
                WeatherSurfaceGrid.WaterInFront(world,WaterLevels,cx,cy,world.LevelAt(cx,cy),_maxLevel))) continue;
            float px = 30*(tx-ty+1), py = 15*(tx+ty+1-world.LevelAt(cx,cy));
            float max = RainPools.Clearance(world,cells,corners,tx,ty);
            if (max < 16 || world.IsOccupied(cx,cy)) continue;
            // 低频起伏把小水洼集中在同一带，邻近的点仍有不同的蓄水阈值。
            float catchment = Field(tx/512f,ty/512f,32);
            if (catchment < .23f) continue;
            float drainage = (.52f-catchment)*.26f;
            if (LabSurface != null)
            {
                var profile = LabSurface.Profile(px-30,py-15);
                var material = LabSurface.At(px-30,py-15);
                if (profile.Y > .24f || material.W > .25f) continue;
                drainage += Math.Clamp(profile.Y*.9f + profile.Z*.08f + material.X*.08f,-.08f,.28f);
            }
            float size = Lattice(x+116,y+217);
            float radius = Math.Min(max, (25 + 33*size + 76*MathF.Pow(size,6)) * (.77f + .47f*catchment));
            float onset = Math.Clamp(.025f + .43f*Lattice(x+45,y+119) + drainage, .024f,.72f);
            int shape = (int)(Lattice(x+201,y+308)*PoolCols*PoolRows);
            float phase = Lattice(x+103,y+7);
            _poolSites.Add(new(px,py,radius,onset,shape,phase));
            // 伴生的小洼随水位稍晚出现，共用主洼的安全半径。
            if (catchment > .48f && radius > 36 && phase > .35f)
            {
                float a = 6.283185f*Lattice(x+53,y+42);
                float offset = radius*.69f;
                _poolSites.Add(new(px+offset*MathF.Cos(a),py+.5f*offset*MathF.Sin(a),
                    radius*.30f,onset+.08f,(shape+7)%(PoolCols*PoolRows),1-phase));
            }
        }
    }

    private void DrawPools(SpriteRenderer r, GameWorld world, bool[]? cells, byte[,] corners,
        int x0,int y0,int x1,int y1,int width,int height)
    {
        _visiblePools.Clear();
        var atlas = PoolPixels.Value;
        if (!atlas.IsCompletedSuccessfully || _cover >= .995f) return;
        _poolAtlas ??= Texture.FromPixels(PoolCols*PoolW,PoolRows*PoolH,atlas.Result.Color);
        LocatePools(world,cells,corners,x0,y0,x1,y1);
        r.BeginSpriteBatch();
        foreach (var site in _poolSites)
        {
            var p = CurrentPatch(site);
            if (p.Opacity < .005f) continue;
            float size = p.Radius*_zoom;
            float x = ScreenX(site.X), y = ScreenY(site.Y);
            if (x+size<0 || x-size>width || y+size*.5f<0 || y-size*.5f>height) continue;
            _visiblePools.Add(p);
            FineRain(p);
            r.DrawRegion(_poolAtlas, site.Shape%PoolCols*PoolW, site.Shape/PoolCols*PoolH, PoolW, PoolH,
                x-size,y-size*.5f,size*2,size,p.Opacity);
        }
        r.EndSpriteBatch();
        DrawPoolWaves(r);
    }
}
#endif
