#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class MarineBreakTests
{
    internal static void Run(TestRunner t)
    {
        var config = OceanOptics.Default;
        var changed = config.Read(UnitRules.ParseSections(
            "[OceanOptics]\nBowBreak=0\nBowSpray=NaN\nWakeFoam=0\nWhitecaps=2\nFoamDrift=-1"));
        t.Check(changed.BowBreak==0 && changed.BowSpray==1 && changed.WakeFoam==0 &&
            changed.Whitecaps==1.5f && changed.FoamDrift==0,"破浪规则逐层覆盖、限制范围并忽略非有限值");
        t.Check(Ra2Game.BowPressure(0,1,0,0,0,0)==0,"静水待命不生成航行飞沫");
        float calm=Ra2Game.BowPressure(1,1,.02f,0,0,0);
        t.Check(Ra2Game.BowPressure(1,1,-.16f,-.28f,0,0)<calm*.6f,"同一航速下越过浪峰后艏尖减压");
        t.Check(Ra2Game.BowPressure(1,1,.13f,.24f,1,0)>calm &&
            Ra2Game.BowPressure(1,1,.02f,0,-1,0)<calm,"迎浪拍击增强，顺风减轻");
        t.Check(Ra2Game.BowPressure(1,1,0,0,0,1)>Ra2Game.BowPressure(1,1,0,0,0,-1),
            "转弯外舷破浪强于内舷");
        var drop=new Ra2Game.SprayDrop(new(3,4),new(1,0),new(0,1),0,1.52f,0,1,1,Vector2.UnitX);
        t.Check(drop.At(.2f).Y>4 && drop.At(.2f).X>3 && drop.Z(.2f)>drop.Z(.1f) &&
            MathF.Abs(drop.Z(.4f))<.0001f,"离船后飞沫按发射方向、横风及重力运行");

        var water = new WakeField();
        var control = new WakeField();
        var center = new Vector2(10,10);
        var hull = new HullProfile(1.42f,.5f,1.4f);
        var same = new WakeField.View(center,12,12,false);
        var away = same with {Center=new Vector2(100,100)};
        water.Begin(0,view:same);
        control.Begin(0,view:same);
        water.Displace(center,0,hull,2.4f,0,0,true,config.WakeFoam,Vector2.UnitY);
        control.Displace(center,0,hull,2.4f,0,0,true,changed.WakeFoam,Vector2.UnitY);
        var front=new WakeField.BowFront(center,Vector2.UnitX,hull);
        water.BreakBow(front,config.BowBreak,1,1);
        water.ReleaseBow(front,1,config.BowBreak,0);
        control.BreakBow(front,changed.BowBreak,0,0);
        control.ReleaseBow(front,1,changed.BowBreak,0);
        WakeField.Water At(Vector2 p) => water.At(p.X,p.Y);
        var nose=front.Point(0);
        var a=At(nose);
        var off=control.At(nose.X,nose.Y);
        t.Check(a.Bow.Z>.23f && a.Bow.X>.05f && MathF.Abs(a.Bow.Y)<.001f &&
            off.Bow==Vector3.Zero && a.Height==off.Height,"艏尖前方的水体隆起、前推且不回写浮力");
        t.Check(a.Foam>.3f && a.Bubbles>.2f && off.Foam==0,"艏尖卷白和含气层响应开关");
        t.Check(At(nose-new Vector2(.36f,0)).Bow.Z<0,"浪脊背后形成回落的波谷");
        bool connected=true;
        for (int i=-12;i<=12;i++)
        {
            var v=At(front.Point(i*front.Shoulder*.055f));
            connected &= v.Bow.Z>.08f && v.Bow.Y*i>=0;
        }
        t.Check(connected,"从艏尖到两舷连续分流");
        var seam=water.Tile(11,9)!.Sample(.5f,1);
        t.Check(seam.Bow==water.Tile(11,10)!.Sample(.5f,0).Bow && seam.Bow.Z>0,"相邻水格共用同一浪面位置");
        water.Begin(.7f,view:away);
        t.Equal(0,water.TileCount,"镜头移开不展开破浪网格");
        water.Begin(.7f,view:same);
        control.Begin(.7f,view:same);
        float before=0,after=0;
        bool physics=true;
        for(int j=-22;j<=22;j++)
        for(int i=-24;i<=24;i++)
        {
            float x=10+i/8f,y=10+j/8f;
            var w=water.At(x,y);
            var b=control.At(x,y);
            physics &= b.Height==w.Height && b.Foam==0 && b.Bubbles==0;
            if(i>0)before+=w.Foam;
            else after+=w.Bubbles;
        }
        t.Check(physics,"视觉层不改变邻船浮力或浮冰受力");
        t.Check(before>.1f && after>1,"驶离后艏浪与尾桨气泡同时保留");
        var previous=front.Point(.65f*front.Shoulder)+Vector2.Normalize(new Vector2(.19f,1))*.63f;
        float old=At(previous).Foam;
        water.BreakBow(new(new(14,14),Vector2.UnitY,hull),1,1,1);
        t.Check(old>.02f && At(previous).Foam==old && At(nose).Bow==Vector3.Zero,"转向后新破浪不会转走旧波峰");
        water.Begin(6);
        t.Equal(0,water.TileCount,"尾流和飞沫全部消散");

        var drift = new WakeField();
        drift.Begin(0);
        drift.Displace(center,0,hull,.92f,0,0,true,1,Vector2.UnitY);
        control.Reset();
        control.Begin(0);
        control.Displace(center,0,hull,.92f,0,0,true);
        drift.Begin(2);
        control.Begin(2);
        float crossWind = 0, stillAir = 0;
        for (int j=-12;j<=12;j++)
        {
            float y=10+j/8f;
            crossWind+=j*drift.At(8.125f,y).Bubbles;
            stillAir+=j*control.At(8.125f,y).Bubbles;
        }
        t.Check(crossWind>stillAir+1,"巡航时横风使旧气泡沿风向偏移");
        water.Begin(6.1f);
        water.Reentry(center,Vector2.UnitY,.9f,6.1f);
        water.Begin(6.4f);
        var landing=water.At(10,10.125f);
        t.Check(landing.Foam>0 && landing.Ripple>0 && landing.Height==0,"飞沫落水会扩散，但不改变舰体浮力");
        water.Reset();

        var world=new GameWorld(24,24);
        world.FillTerrain(0,0,24,24,TerrainType.Water);
        world.FillTerrain(0,11,24,2,TerrainType.Clear);
        var depth=new WaterDepthMap(world);
        water.Begin(7,depth);
        var dry=new WakeField.BowFront(new(10,11.5f),Vector2.UnitX,hull);
        water.BreakBow(dry,1,1,1);
        t.Equal(0,water.TileCount,"干岸不产生艏尖隆起");
        water.Reentry(new(10,11.5f),Vector2.UnitY,1,7);
        water.Begin(7.3f,depth);
        t.Equal(0,water.TileCount,"干岸不产生破浪和落水二次波");

        foreach(var (level,limit) in new[]{(QualityLevel.VeryLow,20),(QualityLevel.Low,20),
            (QualityLevel.Medium,44),(QualityLevel.High,64),(QualityLevel.Ultra,80)})
        {
            var q=GraphicsQuality.Resolve(level,0,1920,1080);
            t.Check(q.WeatherCount(80)==limit && q.HullWashSamples>=2,
                "各画质保留基础破浪和飞沫 "+level);
        }
    }
}
#endif
