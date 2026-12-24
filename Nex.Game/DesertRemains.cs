#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 13A–O 是同一套步兵比例的双倍采样图，每张左侧是本体，右侧是投影。
    // 场景加载时只使用已烘焙的图，不需要加载棘龙的编辑模型。
    private void ScatterRemains(PlantingMap zones)
    {
        int dryCells = 0;
        var rareSites = new List<(float Order,int X,int Y)>();
        for (int y = 1; y < _mapSize-1; y++)
        for (int x = 1; x < _mapSize-1; x++)
        {
            if (!zones.CanScatterRemains(x,y) || _zoneTheaters[TerrainZoneAt(x,y)] != TheaterProfile.Desert) continue;
            bool near = zones.NearShore(x,y);
            float roll = Hash01(83*x+831,107*y+263);
            if (!near)
            {
                dryCells++;
                // 先按坐标采样候选地，再按面积分配少见骨骸。所有判定均不使用战斗随机数。
                if (roll >= .012f && roll < .052f) rareSites.Add((roll,x,y));
            }
            if (roll >= .012f) continue;
            char kind = PlantingMap.PickRemains(near,roll,Hash01(x*31+591,y*89+327));
            if (kind != '\0') Place(kind,x,y);
        }

        // 从需要最大平地的种类开始，避免先放小物件把仅有的完整空地占掉。
        // 小地图只抽取部分种类，大地图每轮各取一处。
        int count = (dryCells+1600)/3200;
        if (count==0) return;
        rareSites.Sort();
        const string rare = "LMONJ";
        int offset = (int)(Hash01(_mapSize, dryCells)*rare.Length);
        foreach (char kind in rare)
        {
            int needed = count/rare.Length;
            if ((rare.IndexOf(kind)+rare.Length-offset)%rare.Length < count%rare.Length) needed++;
            if (needed==0) continue;
            foreach (var site in rareSites)
                if (Place(kind,site.X,site.Y) && --needed==0) break;
        }

        bool Place(char kind,int x,int y)
        {
            int radius = PlantingMap.RemainsRadius(kind);
            if (!RemainsFit(zones,x,y,radius)) return false;
            if (NatureSprite($"13{kind}",radius) is not { } sprite) return false;
            AddGroundDetail(sprite,x,y,.5f,.5f);
            zones.ReserveRemains(x,y,radius);
            return true;
        }
    }

    // 留足背棘、颅骨和长尾的空间。整个范围都要处在同一高度的无障碍干地上。
    private bool RemainsFit(PlantingMap zones, int x, int y, int radius)
    {
        if (x<=radius || y<=radius || x+radius>=_mapSize-1 || y+radius>=_mapSize-1) return false;
        float level = GroundLevel(x+.5f,y+.5f);
        for (int j=y-radius; j<=y+radius; j++)
        for (int i=x-radius; i<=x+radius; i++)
        {
            if (!zones.CanScatterRemains(i,j) || _world.TerrainAt(i,j) != TerrainType.Clear ||
                _zoneTheaters[TerrainZoneAt(i,j)] != TheaterProfile.Desert ||
                (_weatherLab && Math.Abs(i-WeatherLabMap.Center)<=7 && Math.Abs(j-WeatherLabMap.Center)<=9) ||
                (_labCorners is { } h && WeatherLabSlope.At(h,i,j).Mask!=0) ||
                GroundLevel(i+.5f,j+.5f) != level || !CanDecorate(i,j)) return false;
            if (_world.OreAt(i-1,j)>0 || _world.OreAt(i+1,j)>0 ||
                _world.OreAt(i,j-1)>0 || _world.OreAt(i,j+1)>0) return false;
        }
        return true;
    }

    // 后续建造或生矿覆盖大型骨骸的任一格时，同时隐藏整张本体和投影。
    private bool GroundDetailVisible(int x, int y, int radius)
    {
        if (radius==0) return !_world.IsOccupied(x,y) && _world.OreAt(x,y)==0;
        for (int j=y-radius; j<=y+radius; j++)
        for (int i=x-radius; i<=x+radius; i++)
            if (_world.IsOccupied(i,j) || _world.OreAt(i,j)>0) return false;
        return true;
    }
}
#endif

