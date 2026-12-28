#if NEX_BETA
using System;
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class FrontierVolcanoTests
{
    internal static void Run(TestRunner t)
    {
        var layout=FrontierVolcano.Load();
        t.Check(layout!=null,"烬冠火山地图已随游戏部署");
        if(layout==null)return;
        var file=System.IO.Path.Combine(AppContext.BaseDirectory,"Volcanic","frontier-volcano.ini");
        string source=System.IO.File.ReadAllText(file);
        var alt=new FrontierVolcano(source
            .Replace("FixedLight=yes","FixedLight=no").Replace("StoneValue=71","StoneValue=8"));
        t.Check(layout.FixedLight && layout.StoneValue==71 && !alt.FixedLight && alt.StoneValue==35 &&
            layout.Peak==alt.Peak && layout.Looks.SequenceEqual(alt.Looks),"烬冠固定光照开关与材质亮度只控制本局外观");
        var unlit=new FrontierVolcano(source.Replace("FollowAmbient=yes","FollowAmbient=no"));
        var legacy=new FrontierVolcano(source.Replace("FollowAmbient=yes",""));
        t.Check(layout.TintFixedRock && legacy.TintFixedRock && unlit.FixedLight && !unlit.TintFixedRock &&
            !alt.TintFixedRock && layout.Peak==unlit.Peak && layout.Looks.SequenceEqual(unlit.Looks),
            "烬冠固定岩面默认随全图昼夜变色，关闭环境色不启用动态光或改变镜头");
        byte[] src=[172,148,92,255,198,51,17,212,0,0,0,0];
        var basalt=FrontierVolcano.Basalt(new(3,1,src),new(3,1,(byte[])src.Clone()),71).Rgba;
        t.Check(basalt[0]<145 && Math.Abs(basalt[0]-basalt[2])<23 && basalt[3]==255 &&
            basalt[4]==198 && basalt[5]==51 && basalt[6]==17 && basalt[7]==212 && basalt[11]==0,
            "固定山体保留透明轮廓与熔裂色，压低黄白岩层");
        var deployment=new FrontierRules().Apply(layout.Sections);
        var rules=layout.Material(new VolcanicRules());
        t.Check(layout.Peak!=FrontierMap.Volcano && layout.Camp!=layout.Peak &&
            layout.Looks.Length==9 && layout.Looks[4].Label=="主峰" &&
            layout.Looks[5].Label=="哨站" && layout.Looks.All(v=>v.Span is >=420 and <=6000),
            "烬冠火山有独立主山、营地和九个镜头，原前哨坐标不变");
        using var land=new VolcanicTerrain(rules,GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080),layout,deployment);
        using var hi=new VolcanicTerrain(rules,GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080),layout,deployment);
        var tiles=land.Map.Tiles;
        t.Check(land.Map.Width==100 && land.Map.Height==100 && tiles.Count==19900 &&
            tiles.Select(c=>(c.X,c.Y)).Distinct().Count()==19900 &&
            land.HalfSpan==3000 && land.Origin==2970 && land.SecondarySite==null,"烬冠火山覆盖完整的前哨格网");
        int dry=0,banks=0,lava=0;
        bool levels=true;
        var world=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        world.FillTerrain(0,0,world.Width,world.Height,TerrainType.Rock);
        var heights=new byte[world.Width*world.Height];
        foreach(var c in tiles)
        {
            var p=FrontierVolcano.Offset(c.X,c.Y);
            var kind=land.At(c.X,c.Y);
            levels&=c.Level==(land.Distance(p.X,p.Y)<0?0:rules.Relief)
                && kind==hi.At(c.X,c.Y) && land.TerrainAt(c.X,c.Y)==hi.TerrainAt(c.X,c.Y);
            heights[c.Y*world.Width+c.X]=c.Level;
            world.FillTerrain(c.X,c.Y,1,1,land.TerrainAt(c.X,c.Y));
            if(kind==VolcanicTile.Ash)dry++;
            else if(kind==VolcanicTile.Lava)lava++;
            else banks++;
        }
        world.SetTileLevels(heights);
        t.Check(levels && dry>5000 && lava>4000 && banks>500,$"主峰高程、岸线和禁行范围不随画质改变 {dry}/{banks}/{lava}");
        t.Check(land.Distance(layout.Summit.X,layout.Summit.Y)>rules.Margin &&
            land.At(layout.Camp.X,layout.Camp.Y)==VolcanicTile.Ash && !world.IsPassable(FrontierMap.Center,FrontierMap.Center),
            "山体与基地在陆台上，中央熔河禁行");
        FrontierMap.Deploy(world,Faction.Allied,deployment,null,layout.Camp);
        t.Check(world.Units.Where(u=>u.IsVehicle && !u.IsAircraft).All(u=>
            world.TerrainAt((int)u.X,(int)u.Y)==TerrainType.Clear) &&
            world.EnemyAi==null && !world.TrackOutcome,"哨站单位只在可通行的火山灰地上部署");
        CheckBattle(t,source,land);
    }

    private static void CheckBattle(TestRunner t,string source,VolcanicTerrain demo)
    {
        var layout=new FrontierVolcano(source,true);
        var disabled=new FrontierVolcano(source.Replace("Enabled=yes","Enabled=no"),true);
        var alternate=new FrontierVolcano(source.Replace("Player=123,123","Player=124,123")
            .Replace("SeaSeed=0","SeaSeed=31415"),true);
        t.Check(demo.Layout?.Battle==null && demo.Map.Waypoints.Count==0 && disabled.Battle==null &&
            layout.Battle!=null && alternate.Battle?.Starts[0].X==124,
            "遭遇战开关和出生点只作用于对战版，展示版不生成对战数据");
        if(layout.Battle==null)return;
        var settings=new FrontierRules().Apply(layout.Sections);
        var rules=layout.Material(new VolcanicRules());
        int seed=alternate.Material(new VolcanicRules()).SeaSeed;
        using var a=new VolcanicTerrain(rules with {SeaSeed=seed},GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080),layout,settings);
        using var b=new VolcanicTerrain(rules with {SeaSeed=seed+1},GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080),layout,settings);
        t.Check(rules.SeaSeed==0 && demo.SeaSeed>0 && a.SeaSeed==31415 && b.SeaSeed==31416 &&
            a.Map.Tiles.SequenceEqual(b.Map.Tiles),"海面随局选种，指定种子与画质均不改变地形格");
        const int row=Nex.Engine.LavaSeaAtlas.Width*4, flow=Nex.Engine.LavaSeaAtlas.Flow*row,
            coast=Nex.Engine.LavaSeaAtlas.Coast*row;
        byte[] first=a.LavaPixels(),second=b.LavaPixels();
        t.Check(first.AsSpan().SequenceEqual(a.LavaPixels()) &&
            !first.AsSpan(flow,coast-flow).SequenceEqual(second.AsSpan(flow,coast-flow)) &&
            first.AsSpan(coast).SequenceEqual(second.AsSpan(coast)),
            "同局重建材质可复现，跨种子只改变海面流场，岸线与热色表固定");
        var map=a.Map;
        var start=map.Waypoints[0];
        var end=map.Waypoints[1];
        t.Check(map.Width==100 && map.Height==100 && map.Waypoints.Count==2 &&
            map.Overlays.Count==190 && map.Overlays.All(p=>a.TerrainAt(p.X,p.Y)==TerrainType.Clear),
            "烬冠火山两座基地和六片可达矿区共用地图格");
        var world=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        world.FillTerrain(0,0,world.Width,world.Height,TerrainType.Rock);
        byte[] heights=new byte[world.Width*world.Height];
        foreach(var c in map.Tiles)heights[c.Y*world.Width+c.X]=c.Level;
        world.SetTileLevels(heights);
        foreach(int blocked in new[]{-1,1,0})
        {
            foreach(var c in map.Tiles)
            {
                bool close=blocked*(c.X-c.Y)>0 && Math.Abs(c.X+c.Y-2*FrontierMap.Center)<=7;
                world.FillTerrain(c.X,c.Y,1,1,close?TerrainType.Rock:a.TerrainAt(c.X,c.Y));
            }
            var finder=new Pathfinder(world);
            t.Check(finder.FindPath(start.X,start.Y,end.X,end.Y) is {Count:>0},
                $"东西陆桥均可独立到达另一方基地，封路侧 {blocked}");
        }
        MapScenario.Build(world,map,Faction.Soviet);
        t.Check(world.PlayerFaction==Faction.Soviet && !world.Fog.FullVisibility && world.Structures.Count==0 &&
            world.Units.Count==2 && world.Units.All(u=>(int)u.X==map.Waypoints[u.Owner].X &&
                (int)u.Y==map.Waypoints[u.Owner].Y && u.Type==(u.Owner==0?"smcv":"amcv")),
            "双方各自出生在配置点，保留战争迷雾，不混入展示部队");
        t.Check(world.OreCells().Count()==190 && world.OreCells().Count(p=>world.IsGemCell(p.X,p.Y))==26 &&
            map.Overlays.All(p=>world.OreAt(p.X,p.Y)>0),"四片金矿与两片宝石完整交给遭遇战经济系统");
    }
}
#endif
