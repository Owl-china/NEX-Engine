#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class FrontierTests
{
    internal static void Run(TestRunner t)
    {
        FrontierVolcanoTests.Run(t);
        MountainBindingTests.Run(t);
        var defaults=new FrontierRules();
        var tuned=defaults.Apply(UnitRules.ParseSections("[Frontier]\nBase=no\nTanks=0\nFleet=0\nCredits=12345\nVolcanoScale=400\n"))
            .Apply(UnitRules.ParseSections("[Frontier]\nReveal=no\nLavaRate=-9\n"));
        t.Check(tuned is {Base:false,Fleet:false,Tanks:0,Credits:12345,Reveal:false,VolcanoScale:70,LavaRate:0} &&
            defaults.Base && defaults.Reveal,"五境前哨配置合并、边界与独立默认值");
        var viewer=new GameWorld(12,12);
        viewer.Fog.FullVisibility=true;
        viewer.Fog.Recompute(viewer,Scenario.PlayerOwner);
        t.Check(viewer.Fog.IsVisible(11,11) && !new GameWorld(12,12).Fog.FullVisibility,"前哨观测仅在本局生效");
        if(Ra2AssetLibrary.FindGameDirectory() is not {} dir)return;
        using var library=Ra2AssetLibrary.Open(dir);
        TileSetCatalog Load(string ini,string ext)=>TileSetCatalog.Load(library,ini,ext)??TileSetCatalog.Load(library,"temperat.ini",ext)!;
        TileSetCatalog[] sets=[Load("desert.ini",".des"),Load("temperat.ini",".tem"),Load("snow.ini",".sno")];
        var city=new FrontierCity(sets[1]);
        var sites=new List<CliffPlateau>();
        var map=FrontierMap.Generate(sets,city,defaults,out var corners,sites);
        const int n=FrontierMap.Width;
        t.Check(map.Width==100 && map.Height==100 && map.Tiles.Count==19900 && n==199 &&
            map.Tiles.Select(c=>(c.X,c.Y)).Distinct().Count()==19900 && WeatherLabMap.Size==500,"两张地图尺寸和有效格数独立");
        var world=new GameWorld(n,n);
        world.FillTerrain(0,0,n,n,TerrainType.Rock);
        var height=new byte[n*n];
        int ramps=0,water=0,walls=0,roads=0;
        bool valid=true,levelSea=true;
        foreach(var c in map.Tiles)
        {
            int x=c.X,y=c.Y;
            var catalog=sets[FrontierMap.Zone(x,y)];
            if(!world.IsInside(x,y)||!catalog.TryResolveTile(c.TileIndex,out int set,out int variant)
                ||catalog.GetTileVariant(set,variant,0) is not {} tmp||c.SubTileIndex>=tmp.Images.Count||tmp.Images[c.SubTileIndex].IsEmpty)
            {valid=false;continue;}
            var terrain=TerrainType.Clear;
            var slope=WeatherLabSlope.At(corners,x,y);
            if(set==catalog.WaterSet)
            {
                water++;terrain=TerrainType.Water;
                if(slope.Level!=0||slope.Mask!=0)levelSea=false;
            }
            if(set==catalog.CliffSet){walls++;terrain=TerrainType.Rock;}
            if(set==catalog.RampBase)ramps++;
            if(city.TryTile(x,y,out int road,out var sub))
            {
                roads++;
                if(road!=c.TileIndex||sub!=c.SubTileIndex||c.Level!=0||slope.Mask!=0)valid=false;
            }
            height[y*n+x]=c.Level;
            world.FillTerrain(x,y,1,1,terrain);
        }
        world.SetTileLevels(height);
        t.Check(valid && levelSea && water>2500 && ramps>100 && roads>200 && walls>0 && sites.Count==1 &&
            height.Max()==TerrainHeight.CliffRise,$"剧场地块、岸线、斜坡、道路、崖壁 {valid} {levelSea} {water} {ramps} {roads} {walls}");
        city.Block(world);
        var (cx,cy)=FrontierMap.City;
        t.Check(Enumerable.Range(-FrontierCity.Radius,2*FrontierCity.Radius+1).All(i=>
            world.TerrainAt(cx+i,cy)==TerrainType.Clear && world.TerrainAt(cx,cy+i)==TerrainType.Clear) &&
            city.Sites.Count(s=>s.Plan.Style!="Street")>=10,"城区主路四向连通，街区占地避开主路");
        FrontierMap.Deploy(world,Faction.Allied,defaults);
        var cells=new bool[n*n];
        foreach(var c in map.Tiles)cells[c.Y*n+c.X]=true;
        var sea=world.PrepareSea(cells);
        var views=FrontierMap.PrepareViews(world,defaults);
        var ocean=views.Skip(FrontierMap.LandViews.Length).ToArray();
        float[] depths=ocean.Select(v=>sea.DepthAt(v.X+.5f,v.Y+.5f)).ToArray();
        t.Check(ocean.Select(v=>sea.KindAt(v.X,v.Y)).SequenceEqual(new[]{WaterKind.Shallow,WaterKind.Coastal,WaterKind.Ocean}) &&
            depths[0]<depths[1] && depths[1]<depths[2] && depths[2]>=12 &&
            ocean.All(v=>!sea[v.X,v.Y].Pond && sea.Speed(v.X,v.Y,MarineAccess.LargeShip)>0 &&
                world.Units.Any(u=>(int)u.X==v.X && (int)u.Y==v.Y)), "三处海景的水深递增，船位均可通航");
        t.Check(world.EnemyAi==null&&!world.TrackOutcome && world.Structures.Count>=5 && world.Units.Count>=7 &&
            world.Credits==defaults.Credits,"前哨可直接操控，无对手与胜负判定");
        t.Check(world.Units.All(u=>u.IsAircraft || world.TerrainAt((int)u.X,(int)u.Y)==(u.X+u.Y<156?TerrainType.Water:TerrainType.Clear)),
            "舰队与装甲车各在对应地表");
        var pathfinder=new Pathfinder(world);
        for(int i=1;i<ocean.Length;i++)
        {
            var a=ocean[i-1];
            var b=ocean[i];
            t.Check(pathfinder.FindPath(a.X,a.Y,b.X,b.Y,waterOnly:true) is {Count:>0},a.Label+"可航行至"+b.Label);
        }
        foreach(var (x,y) in new[]{(73,121),(119,79),(cx,cy),(85,137),FrontierMap.Plateau})
            t.Check(pathfinder.FindPath(99,100,x,y) is {Count:>0},$"从中央空地可走到 {x},{y}");
        FrontierMovementTests.Run(t,world);
        var empty=new GameWorld(n,n);
        FrontierMap.Deploy(empty,Faction.Soviet,tuned);
        t.Check(empty.Credits==12345 && empty.Structures.Count==0 && empty.Units.Count==0,"可通过配置留空测试图");
    }
}
#endif
