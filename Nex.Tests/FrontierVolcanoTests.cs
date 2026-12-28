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
    }
}
#endif
