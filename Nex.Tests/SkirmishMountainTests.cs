#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class SkirmishMountainTests
{
    public static void Run(TestRunner t)
    {
        string NoAccess(string _) => throw new InvalidOperationException("关闭山纹后不应访问山脉资源");
        t.Check(SkirmishMountains.Load("tem",0,NoAccess)==null &&
                SkirmishMountains.Load("urb",75,NoAccess)==null,"山纹强度归零和非目标剧场均跳过加载");
        string Missing(string name) => LabRanges.Asset("missing-"+name);
        string Damaged(string name) => LabRanges.Asset(name.EndsWith(".small.dds",StringComparison.Ordinal) ? "0.mask" : name);
        t.Check(SkirmishMountains.Load("des",75,Missing)==null &&
                SkirmishMountains.Load("tem",75,Damaged)==null,"山体美术缺失或尺寸错误时保留原崖壁");

        foreach (string climate in new[]{"tem","des","sno"})
        {
            var atlas=SkirmishMountains.Load(climate,75,LabRanges.Asset,88);
            if (atlas==null) { t.Fail(climate+" 山脉素材未加载"); continue; }
            t.Check(atlas.Peaks.FindAll(p=>p.Width==88).Count==4 && atlas.Peaks.TrueForAll(p=>p.Footprints[0].Length>4),
                climate+" 四种完整山脉剪影覆盖多格岩壁");
            if (climate=="tem") CheckPeakSites(t,atlas);
            t.Check(Math.Abs(atlas.Strength-.75f)<1e-5f,climate+" 山纹强度生效");
            var sum=Vector4.Zero;
            bool stable=true;
            for (int y=-128;y<128;y+=5)
            for (int x=-256;x<256;x+=7)
            {
                var s=atlas.Sample(x+.5f,y+.5f);
                sum+=s;
                stable &= s==atlas.Sample(x+512.5f,y-255.5f) && s.W is >=0 and <=1;
            }
            t.Check(stable && sum.W>500,climate+" 山脊高度有效，负坐标、拼接和折返采样一致");
            t.Check(climate switch
            {
                "sno"=>sum.Z>sum.X,
                "des"=>sum.X>sum.Y*1.2f,
                _=>sum.X>sum.Z && sum.X<sum.Y*1.2f
            },climate+" 山脉色泽与剧场相符");
        }
    }

    private static void CheckPeakSites(TestRunner t,SkirmishMountains mountains)
    {
        var tiles=new MapTileEntry[81];
        for (short y=0;y<9;y++)
        for (short x=0;x<9;x++) tiles[9*y+x]=new MapTileEntry{X=x,Y=y};
        MapFile Map()=>MapFile.CreateTerrain("rock","TEMPERATE",5,9,tiles);
        var world=new GameWorld(9,9);
        var map=Map();
        int Count(MapFile m)=>SkirmishMountainSites.Find(world,m,mountains.Peaks,1).Count;
        world.FillTerrain(4,4,1,1,TerrainType.Rock);
        t.Equal(0,Count(map),"窄崖不挤入整座山峰");
        world.FillTerrain(2,2,5,5,TerrainType.Rock);
        t.Equal(1,Count(map),"足够宽的岩地能容纳山峰，遵守上限");
        for (int y=2;y<7;y++)
        for (int x=2;x<7;x++) map.SetRuntimeOverlay(x,y,"ore",new object());
        t.Equal(0,Count(map),"覆盖矿点的山峰候选全部剔除");
        // Project a higher walkable strip over the middle of the lower rock shelf.
        for (int i=0;i<5;i++) tiles[9*(2+i)+7]=new MapTileEntry{X=7,Y=(short)(2+i),Level=6};
        world.FillTerrain(0,0,9,9,TerrainType.Clear);
        world.FillTerrain(3,3,3,3,TerrainType.Rock);
        tiles[9*7+7]=new MapTileEntry{X=7,Y=7,Level=6};
        t.Equal(0,Count(Map()),"更高的可通行地块占用投影时不放山峰");
    }
}
#endif
