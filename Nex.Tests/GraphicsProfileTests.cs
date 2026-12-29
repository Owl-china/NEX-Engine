#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine;

namespace Nex.Tests;

internal static class GraphicsProfileTests
{
    internal static void Run(TestRunner t)
    {
        var defaults = GraphicsQuality.Settings.Default;
        var warnings = new List<string>();
        string path = Path.Combine(AppContext.BaseDirectory, "rules", GraphicsQuality.FileName);
        t.Check(File.Exists(path), "Beta 输出目录包含独立画质配置");
        var settings = new GraphicsQuality.Settings(File.ReadAllText(path), warnings.Add);
        t.Equal(0, warnings.Count, "发布的画质表可通过校验");
        int[] ground = [1,1,2,2,4], root = [64,128,128,256,256], cache = [48,96,192,320,640];
        for (int i=0; i<5; i++)
        {
            var level=(QualityLevel)(i+1);
            var q=settings.Resolve(level, 0,3840,2160);
            t.Equal(defaults.Resolve(level,0,1,1), q, "默认配置与随包备份一致 "+level);
            t.Check(q.TerrainFactor==ground[i] && q.RootSide==root[i] && q.CacheMiB==cache[i] &&
                    q.RootBudgetMultiplier==(i==4?4:2), "地表预算 "+level);
            t.Check(q.LensRefraction==(i>=3) && q.WeatherBlur==(i>=3) && q.HeatDistortion==(i>=3),
                "默认普通天气屏幕取样从高档开始 "+level);
            var stream=new LunarStreaming().Resolve(q);
            t.Equal(ground[i],stream.MaxFactor,"月面继承地表倍率 "+level);
            foreach (float zoom in new[]{.84f,.91f,1.30f,1.949f,1.95f,2.6f,4f,1.30f,.84f})
                t.Equal(Math.Min(ground[i], LunarDetail.ScaleAt(zoom)),stream.ScaleAt(zoom),
                    $"月面临界缩放、跟车与折返 {level} {zoom}");
            t.Check(!stream.CanPreload(1) && !stream.CanPreload(3) && stream.CanPreload(2)==(i>=2) &&
                stream.CanPreload(4)==(i==4),"预热队列只接收本档允许的 2× 和 4× "+level);
            t.Equal(Math.Min(3,ground[i]),ReliefFactor(q),"火山岩壁遵守地表上限 "+level);
        }
        foreach(var (width,height,extra) in new[]{(1920,1080,0),(2500,1000,0),(2501,1000,1024),
                                                   (2500,2000,1024),(2501,2000,2048),(3840,2160,2048)})
        {
            int[] starts=[0,1024,3072,6144+extra,12288+extra];
            for(int i=1;i<5;i++)
            {
                QualityLevel At(int n)=>settings.Resolve(QualityLevel.Auto,n,width,height).Level;
                t.Equal((QualityLevel)i,At(starts[i]-1),$"自动档阈值前 {width}×{height} {i}");
                t.Equal((QualityLevel)(i+1),At(starts[i]),$"自动档阈值 {width}×{height} {i}");
            }
        }
        CheckOverrides(t);
        CheckPicking(t);
    }

    private static int ReliefFactor(GraphicsQuality q)
    {
        using var land=new CalderaLandscape(new CalderaRules(),q,1,new(0,0,1),1);
        return land.Factor;
    }

    private static void CheckOverrides(TestRunner t)
    {
        var before=GraphicsQuality.Active;
        var warnings=new List<string>();
        var reduced=new GraphicsQuality.Settings("[GraphicsQuality]\nTerrainFactor=1,1,2,2,2",warnings.Add);
        var expanded=new GraphicsQuality.Settings("[GraphicsQuality]\nTerrainFactor=1,1,2,4,4",warnings.Add);
        t.Equal(2,ReliefFactor(reduced.Resolve(QualityLevel.Ultra,0,1,1)),"超高档降低地表倍率时岩壁不越级");
        t.Equal(3,ReliefFactor(expanded.Resolve(QualityLevel.High,0,1,1)),"高档提高地表倍率时岩壁保留 3× 上限");
        var changed=new GraphicsQuality.Settings("""
            [graphicsquality]
            TerrainFactor=1,1,1,2,4
            CacheMiB=48,96,224,320,640
            RootSide=64,64,128,256,256
            ParticlePercent=0,25,60,80,100
            [GraphicsQuality] ; 同名段与行内注释
            LensDropLimit=20,30,40,50,60 ; 每视口
            [GraphicsQuality.Minimum]
            FieldDetail=3
            LensRefraction=3
            WeatherBlur=6
            HeatDistortion=5
            CloudShadows=5
            [GraphicsQuality.Auto]
            DedicatedMiB=0,512,2048,4096,8192
            LargePixels=2000000
            LargeReserveMiB=256
            VeryLargePixels=4000000
            VeryLargeReserveMiB=768
            """,warnings.Add);
        GraphicsQuality At(QualityLevel q)=>changed.Resolve(q,0,1920,1080);
        var medium=At(QualityLevel.Medium);
        t.Check(warnings.Count==0 && medium.CacheMiB==224 && medium.LensDropLimit==40 &&
            medium.ParticleCount(100)==60 && medium.TerrainFactor==1 && medium.CoverPercent==65,
            "画质 INI 支持大小写、注释、同名段、逐项覆盖及缺项回退");
        t.Equal(1,new LunarStreaming().Resolve(medium).ScaleAt(3),"自定义地表倍率也约束月面");
        t.Equal(64,GroundPageTable.RootSide(At(QualityLevel.Low),10),"常驻页读取配置");
        t.Check(medium.LensRefraction && !medium.WeatherBlur && !medium.HeatDistortion &&
            !At(QualityLevel.Ultra).WeatherBlur && At(QualityLevel.Ultra).HeatDistortion,
            "水珠、模糊与热浪起始档可以单独设置或禁用");
        t.Check(!At(QualityLevel.High).CloudShadows && !At(QualityLevel.High).CloudRelief &&
            !At(QualityLevel.High).LightShafts,"关闭云影后不分配依赖的光照效果");
        var tried=new List<QualityLevel>();
        int? DetailOnly(QualityLevel l){tried.Add(l);return l==QualityLevel.High?1:null;}
        t.Check(medium.FieldVariant<int>(DetailOnly)==1 && tried.SequenceEqual(new[]{QualityLevel.High}),
            "下调增强图门槛仍复用 Detail 层");
        tried.Clear();
        t.Check(At(QualityLevel.Ultra).FieldVariant<int>(DetailOnly)==1 &&
            tried.SequenceEqual(new[]{QualityLevel.Ultra,QualityLevel.High}),"缺少 Ultra 时回落至 Detail");
        tried.Clear();
        t.Check(At(QualityLevel.Low).FieldVariant<int>(DetailOnly)==null && tried.Count==0 &&
            medium.FieldVariant<int>(_=>null)==null, "基础档不访问增强图，缺图则交给原始图层");
        t.Equal(QualityLevel.High,changed.Resolve(QualityLevel.Auto,4352,1920,1080).Level,"覆盖自动档与窗口预留");
        t.Equal(QualityLevel.Medium,changed.Resolve(QualityLevel.Auto,4352,3840,2160).Level,"大窗口应用第二段预留");
        t.Equal(QualityLevel.Ultra,changed.Resolve(QualityLevel.Ultra,0,3840,2160).Level,"手动档优先");
        t.Check(ReferenceEquals(before,GraphicsQuality.Active),"解析配置不污染本局快照");

        var bad=new GraphicsQuality.Settings("""
            [GraphicsQuality]
            TerrainFactor=1,1,3,4,4
            CacheMiB=48,96,192,320,999999999
            PrefetchRings=1,1,1,2
            ParticlePercent=0,25,85,80,100
            LensDropLimit=18,38,92,156,257
            [GraphicsQuality.Minimum]
            LensRefraction=bad
            [GraphicsQuality.Auto]
            DedicatedMiB=0,1024,3072,3072,12288
            LargePixels=6000000
            """,warnings.Add);
        t.Equal(8,warnings.Count,"非法画质值每行只报告一次");
        foreach(QualityLevel tier in Enum.GetValues<QualityLevel>())
        {
            var fallback=GraphicsQuality.Settings.Load(null);
            t.Equal(fallback.Resolve(tier,6144,2560,1440),bad.Resolve(tier,6144,2560,1440),
                "非法行回退到随包表 "+tier);
        }
    }

    private static void CheckPicking(TestRunner t)
    {
        // 人工造一枚低透明度子像素，缩小后会跌破选取阈值。没有外部美术也能回归。
        byte[] rgba=new byte[832*512*4];
        rgba[(392*832+393)*4+3]=16;
        var art=new DecodedImage(832,512,rgba);
        var shade=new DecodedImage(416,256,new byte[416*256*4]);
        var reduced=Ra2Game.DecodeFieldSprite(art,shade,false,SceneMaterial.Foliage,new LandscapeRules(),true,false)!;
        t.Check(reduced.DisguiseMask.Width==reduced.Width*4 && reduced.Body.All(v=>v<=4) &&
            Enumerable.Range(0,reduced.DisguiseMask.Height).Any(y=>
                Enumerable.Range(0,reduced.DisguiseMask.Width).Any(x=>reduced.DisguiseMask.Hit(x,y))),
            "缩图前保留完整源树选取轮廓");
        if(Environment.GetEnvironmentVariable("NEX_FIELD_ART")=="0" ||
            !Directory.Exists(Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3","FieldArt")))return;
        var world=new GameWorld(100,100);
        int owner=Scenario.PlayerOwner;
        var unit=world.Spawn("mirage",owner,50.5f,50.5f,1.8f);
        foreach(bool natural in new[]{true,false})
        {
            var trees=Enumerable.Range(1,5).Select(i=>
            {
                var q=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
                bool detail=Ra2Game.UseFieldDetail(q);
                var layers=Ra2Game.FieldLayers("tem","tree23",416,256,natural,detail)
                    ?? throw new InvalidDataException("缺少温带 tree23 测试图");
                return Ra2Game.DecodeFieldSprite(layers.Body,layers.Shadow,false,SceneMaterial.Foliage,
                    new LandscapeRules(),natural,detail)!;
            }).ToArray();
            var full=trees[^1];
            t.Check(trees.All(a=>a.Width==full.Width && a.Height==full.Height && a.BaseRow==full.BaseRow &&
                a.DisguiseMask.Width==full.DisguiseMask.Width && a.DisguiseMask.Height==full.DisguiseMask.Height),
                "五档树的显示范围、锚点与选取精度一致 "+natural);
            foreach(float z in new[]{1f,1.3677441f,2f,4f})
            {
                var frames=trees.Select(tree=>{
                    var frame=new UnitPickFrame();
                    frame.Begin(world);
                    frame.Sprite(unit,tree.DisguiseMask,0,0,tree.Width*z,tree.Height*z);
                    return frame;
                }).ToArray();
                int hits=0, differences=0;
                int w=(int)MathF.Floor(full.Width*z+.5f),h=(int)MathF.Floor(full.Height*z+.5f);
                for(int y=0;y<h;y++)
                for(int x=0;x<w;x++)
                {
                    var expected=frames[^1].Pick(world,owner,x,y,0);
                    if(expected!=null)hits++;
                    for(int k=0;k<frames.Length-1;k++)
                        if(!ReferenceEquals(expected,frames[k].Pick(world,owner,x,y,0))) differences++;
                }
                t.Check(hits>0 && hits<w*h && differences==0,$"tree23 自然={natural} 缩放={z} 选取分歧={differences}");
            }
        }
    }
}
#endif
