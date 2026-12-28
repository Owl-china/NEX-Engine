#if NEX_BETA
using System;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class SkirmishArtTests
{
    public static void Run(TestRunner t)
    {
        var rules=new SkirmishArtRules();
        static MapEntry Entry(string theater,bool campaign=false,int ordinal=42) =>
            new("test.mix",campaign,ordinal,new MapFile.Summary(16,16,theater,496,0,0),[]);
        foreach (string theater in new[]{"TEMPERATE","DESERT","SNOW"})
            t.Check(rules.Resolve(Entry(theater)).Enabled && !rules.Resolve(Entry(theater,true)).Enabled,
                "仅遭遇战套用三气候美术 "+theater);
        t.Check(!rules.Resolve(null).Enabled && !rules.Resolve(Entry("URBAN")).Enabled &&
            !rules.Resolve(Entry("NEWURBAN")).Enabled && !rules.Resolve(Entry("LUNAR")).Enabled,
            "不影响空场、城市、新城市与月面");
        rules.Merge(UnitRules.ParseSections("[SkirmishArt]\nOceanSites=2\nAnimals=no\nGroundStrength=100\n"));
        rules.Merge(UnitRules.ParseSections("[SkirmishArt]\nOceanSites=99\n[SkirmishArt.sno]\nAnimals=yes\nPeakWidth=72\n"+
            "[SkirmishArt.042]\nSeed=27\nGroundStrength=12\nOceanMinRadius=0\nPeakLimit=0\n"+
            "[SkirmishArt.007]\nEnabled=no"));
        var art=rules.Resolve(Entry("Snow"));
        t.Check(art is { Animals:true,GroundStrength:12,OceanSites:12,OceanMinRadius:2,PeakLimit:0,PeakWidth:72,Seed:27 } &&
            !rules.Resolve(Entry("TEMPERATE")).Animals && !rules.Resolve(Entry("SNOW",false,7)).Enabled,
            "INI 跨层合并、按剧场/图号覆盖、数值钳制和单图关闭");
        var tiles=new MapTileEntry[31*31];
        var world=new GameWorld(31,31);
        world.FillTerrain(0,0,31,31,TerrainType.Clear);
        world.FillTerrain(7,7,4,4,TerrainType.Water);
        world.FillTerrain(0,20,6,5,TerrainType.Water);
        for(short y=0;y<31;y++)
        for(short x=0;x<31;x++)
            tiles[y*31+x]=new MapTileEntry{X=x,Y=y};
        var map=MapFile.CreateTerrain("test","SNOW",16,31,tiles);
        var field=new SkirmishLandscape(map,world,art);
        t.Check(field.Inland(6,8) && !field.Inland(6,22) && world.TerrainAt(7,8)==TerrainType.Water &&
            world.TerrainAt(6,8)==TerrainType.Clear,"内湖和外海区分，不改水陆通行");
        var first=field.Sample(-120,300);
        var again=new SkirmishLandscape(map,world,art);
        t.Check(first==field.Cell(8,12) && first==again.Sample(-120,300) &&
                first!=new SkirmishLandscape(map,world,art with { Seed=13 }).Sample(-120,300),
                "负坐标对齐原图，折返时采样不变，种子可调整地表");
        t.Check((field.Sample(255.999f,451)-field.Sample(256.001f,451)).Length()<.001f,
            "生态场在高清块边缘连续");

        if (Ra2AssetLibrary.FindGameDirectory() is not {} path) return;
        using var catalog=MapCatalog.Load(path);
        var vanilla=new SkirmishArtRules();
        int count=0;
        foreach (var entry in catalog.SkirmishMaps)
        {
            var profile=vanilla.Resolve(entry);
            if(!profile.Enabled)continue;
            var m=entry.Map;
            t.Check(m.Tiles.Count>0 && m.Width==entry.Width && m.Height==entry.Height &&
                m.Theater.Equals(entry.Theater,StringComparison.OrdinalIgnoreCase) &&
                vanilla.Resolve(entry)==profile && m.Tiles.All(c=>c.X>=0 && c.Y>=0 &&
                c.X<=entry.WorldSize && c.Y<=entry.WorldSize), $"原图地块及气候可解析 {entry.Ordinal:D3}");
            count++;
        }
        Console.WriteLine($"遭遇战美术覆盖 {count}/{catalog.SkirmishMaps.Count}");
    }
}
#endif
