#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class SwellTests
{
    // 对照原逐点算法，覆盖行首、列尾、跨周期和双线性插值。
    private static void CompareMovingGrid(TestRunner t)
    {
        var waves = new SeaWaves();
        const int size = SeaWaves.Grid;
        double elapsed = 0;
        foreach (var dt in new[] { 0f, .016f, .37f, 3.125f, 94f, 110.75f })
        {
            elapsed += dt;
            waves.Update(dt, WeatherType.Storm, 1);
            var source = waves.Surface;
            var actual = waves.MovingSurface;
            double a = elapsed * 2.731 % size, b = elapsed * 1.393 % size;
            float u = (float)(a - (int)a), v = (float)(b - (int)b);
            bool same = true;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int px = x + (int)a, py = y - (int)b;
                var top = float.Lerp(source[SeaWaves.Index(px, py)], source[SeaWaves.Index(px + 1, py)], u);
                var bottom = float.Lerp(source[SeaWaves.Index(px, py - 1)], source[SeaWaves.Index(px + 1, py - 1)], u);
                var expected = .94f * float.Lerp(top, bottom, v) + .11f * source[SeaWaves.Index(y + 97, 35 - x)];
                same &= actual[y * size + x] == expected;
            }
            t.Check(same, $"移动海面与逐点插值完全一致，时间 {elapsed:F3} 秒");
        }
    }

    private static void CheckContactAndHover(TestRunner t)
    {
        var world = new GameWorld(28,28);
        world.FillTerrain(0,0,28,28,TerrainType.Water);
        world.FillTerrain(0,13,28,1,TerrainType.Clear);
        var water = new WaterDepthMap(world);
        var sea = new SeaWaves();
        var field = sea.Wakes;
        var pos = new Vector2(10,10);
        var hull = new HullProfile(1.3f,.42f,1.25f);
        var pose = new ShipMotion(0,0,0,0,0,1,0);
        var wash = new HullWash(hull,5,3);
        var pressed = pose with { Heave=-.05f, Roll=.085f };
        field.Begin(0,water);
        var original = sea.SampleHull(pos,0,hull,water);
        wash.Advance(field,pos,pose,0,1,0,.05f);
        wash.Advance(field,pos,pose,0,1,.05f,.05f);
        field.Begin(.1f,water);
        t.Check(field.TileCount==0,"没有压水时不凭空刷新水纹");
        wash.Advance(field,pos,pressed,0,1,.1f,.05f);
        field.Begin(.35f,water);
        var a=field.At(10,9.25f);
        t.Check(a.Ripple>.2f && a.Ripple>field.At(10,10.75f).Ripple,"压水较深的一舷先起波");
        t.Check(a.Height==0 && a.Foam==0 && sea.SampleHull(pos,0,hull,water)==original,
            "待命水纹不产生推进尾流和浮力反馈");
        t.EqualFloat(field.Tile(9,9)!.Sample(1,.25f).Ripple,a.Ripple,"跨水格短波连续");
        var swimmer=new HullWash(HullProfile.FromDimensions(1.04f,.34f,0),7,2);
        var pool=new WakeField();
        pool.Begin(0,water);
        swimmer.Advance(pool,pos,pose,0,1,0,.05f,.4f);
        swimmer.Advance(pool,pos,pressed,0,1,.1f,.05f,.4f);
        pool.Begin(.35f,water);
        var side=pool.At(10,9.5f);
        t.Check(side.Foam>0 && side.Bubbles>0 && side.Height==0,"静止海豚下压时有水线微沫，不产生推进波高");
        pool.Begin(2.1f,water);
        t.Check(pool.TileCount==0,"海豚离水后短浪和泡沫自行消散");
        var control = new WakeField();
        var still = new HullWash(hull,5,3);
        control.Begin(0,water);
        still.Advance(control,pos,pose,0,1,0,.05f);
        still.Advance(control,pos,pressed,0,1,.1f,.05f);
        var turned = pressed with { Cos=0, Sin=1 };
        wash.Advance(field,pos+Vector2.UnitX,turned,0,1,.35f,.1f);
        still.Advance(control,pos,pressed,0,1,.35f,.1f);
        field.Begin(.75f,water);
        control.Begin(.75f,water);
        bool unchanged=true;
        for(int j=-24;j<=24;j++)
        for(int i=-24;i<=24;i++)
            unchanged &= field.At(10+i/8f,10+j/8f).Ripple==control.At(10+i/8f,10+j/8f).Ripple;
        t.Check(unchanged && field.At(10,8.875f).Ripple>.1f,
            "转向九十度并平移后，旧波在世界坐标中独立外扩，与未转向对照逐点相同");
        wash.Advance(field,pos+Vector2.UnitX,turned with {Heave=-.15f},0,1,.75f,.05f);
        field.Begin(1,water);
        t.Check(field.At(11.75f,10).Ripple>.2f,"转向后的新波从新位置按新舷侧法向传播");
        wash.Advance(field,pos,pose,1,1,1,.05f);
        field.Begin(1.1f,water);
        t.Check(field.At(11.875f,10).Ripple>.1f,"起航不抹除旧波");
        field.Begin(2.6f,water);
        t.Check(field.TileCount==0,"短波自然消退");
        wash.Advance(field,pos,pose,0,1,2.6f,.05f);
        wash.Advance(field,pos,pressed,1,1,2.65f,.05f);
        wash.Advance(field,pos,pose,0,1,2.7f,.05f);
        wash.Advance(field,pos,pressed,0,0,2.75f,.05f);
        wash.Advance(field,pos,pose,0,1,2.8f,.05f);
        wash.Reset();
        wash.Advance(field,pos,pressed,0,1,2.85f,.05f);
        field.Begin(3,water);
        t.Check(field.TileCount==0,"起航、下潜、重新定位不制造假波");
        wash.Advance(field,pos,pose,0,1,3,.05f);
        field.Reset();
        field.Begin(3.2f,water);
        t.Check(field.TileCount==0,"换图清除尚未消散的水纹");
        field.Begin(2,water);
        field.Hover(pos,0,hull,0,2,true);
        field.Hover(new Vector2(10,13.5f),0,hull with { Beam=.22f },3,2,true);
        t.Check(field.TileCount==0,"悬浮停车或完全上岸不产生新尾迹");
        field.Hover(pos,0,hull,2.6f,2,true);
        t.Check(field.At(10,10.5f).Foam>.4f && field.At(10,9.5f).Foam>.4f,
            "气垫艇两侧均有水沫");
        field.Begin(2.6f,water);
        t.Check(field.At(9,10.8f).Foam>.15f && field.At(9,9.2f).Foam>.15f,
            "悬浮单位驶离后双股尾迹继续扩散");
        field.Begin(5,water);
        t.Check(field.TileCount==0,"气垫余波自行消退");
        field.Hover(pos,0,hull,2.6f,5,true,true,new Vector2(0,2.6f));
        field.Begin(5.6f,water);
        float stern=pos.X-hull.Length*.82f;
        t.Check(field.At(stern-.8f,pos.Y).Foam>.15f && field.At(stern+.8f,pos.Y).Foam>.15f &&
            field.At(stern,pos.Y+.8f).Foam<.05f,"艇首仍朝前时，漂移尾迹按实际侧移方向向两侧扩散");
    }

    public static void Run(TestRunner t)
    {
        CheckContactAndHover(t);
        CompareMovingGrid(t);
        var sea = new SeaWaves();
        sea.SnapToTarget(WeatherType.Storm, 1);
        var start = sea.HeightAt(7, 3);
        t.EqualFloat(sea.LayerAt(112, 48, sea.MovingSurface[SeaWaves.Index(112,48)]).Height, start,
            "分层后的水面顶点与浮力采样相同");
        t.Check(MathF.Abs(start - sea.HeightAt(23, 3)) > .001f, "相隔16格不会复制相同涌浪");
        sea.Update(SeaWaves.Frames / (SeaWaves.Fps * 1.14f), WeatherType.Storm, 1);
        t.Check(MathF.Abs(start - sea.HeightAt(7, 3)) > .001f, "基础动画回环时涌浪仍继续传播");
        float lo = 2, hi = 0;
        for (int i = 0; i < 240; i++)
        {
            sea.Update(.1f, WeatherType.Storm, 1);
            var w = sea.LayerAt(12, 77, sea.MovingSurface[SeaWaves.Index(12, 77)]);
            lo = Math.Min(lo, w.Group);
            hi = Math.Max(hi, w.Group);
        }
        t.Check(hi - lo > .35f, "同一位置交替出现浪群和间歇");
        var f = sea.Wakes;
        var hull = new HullProfile(1.5f, .55f, 1.6f);
        var pos = new Vector2(8, 8);
        f.Begin(0);
        f.Displace(pos, 0, hull, 0, 0, 0, true);
        t.Check(f.TileCount == 0, "静止舰船不产生推进尾流");
        f.Displace(pos, 0, hull, 2, 0, 0, true);
        t.Check(f.At(9.56f, 8).Height > .1f && f.At(8, 8.55f).Height < 0, "舰艏排水与舷侧低压带");
        t.Check(f.At(6.625f, 8).Foam > .55f, "螺旋桨后方有气泡");
        t.Check(f.At(25.56f, 8).Height == 0, "航迹不随基础网格平铺");
        t.EqualFloat(f.Tile(7, 8)!.Sample(1, .5f).Height, f.Tile(8, 8)!.Sample(0, .5f).Height, "跨格尾浪连续");
        var neighbor = new Vector2(6.625f, 10);
        var small = new HullProfile(.48f, .22f, .75f);
        var before = sea.SampleHull(neighbor, 0, small);
        f.Begin(2);
        var after = sea.SampleHull(neighbor, 0, small);
        t.Check(f.At(6.625f, 9.81f).Height > .04f && f.At(6.625f, 6.19f).Height > .04f, "停车后尾浪继续向两侧扩散");
        t.Check(MathF.Abs(before.Roll - after.Roll) > .003f, "附近舰艇收到传播后的尾浪并产生横摇");
        f.Begin(6);
        t.Check(f.TileCount == 0 && sea.SampleHull(neighbor, 0, small) == before, "余波消退后恢复环境海况");
        f.Displace(pos, 0, hull, 2, 1, 6, true);
        f.Begin(7);
        t.Check(f.At(6.625f, 6.89f).Height > f.At(6.625f, 9.11f).Height, "转弯时外侧浪更强");
        f.Reset();
        t.Check(f.TileCount == 0, "切换地图清空航迹");
        var far = new WakeField.View(new Vector2(100, 100), 4, 4, false);
        f.Begin(0, null, far);
        f.Displace(pos, 0, hull, 2, 0, 0, true);
        t.Check(f.TileCount == 0, "视口以外的波包不构建顶点");
        f.Begin(1, null, new WakeField.View(pos, 4, 4, true));
        t.Check(f.At(6.625f, 9.1f).Height > 0, "镜头移入时低精度水面恢复仍在传播的尾浪");
        f.Reset();
        var world = new GameWorld(20, 20);
        world.FillTerrain(0, 0, 20, 20, TerrainType.Water);
        world.FillTerrain(0, 9, 20, 1, TerrainType.Clear);
        var depth = new WaterDepthMap(world);
        f.Begin(0, depth);
        f.Displace(pos, 0, hull, 2, 0, 0, true);
        for (int i = 1; i <= 80; i++) f.Begin(i * .05f, depth);
        t.Check(f.At(6.625f, 11.23f).Height == 0 && f.At(6.625f, 4.77f).Height > 0,
            "单侧尾浪在岸边终止，不穿透陆地");
        f.Reset();
        var other = pos + new Vector2(1, .45f);
        f.Begin(0);
        f.Displace(pos, 0, hull, 2, 0, 0, false);
        f.Displace(other, .1f, small, 2, 0, 0, false);
        var first = sea.SampleHull(pos, 0, small);
        f.Begin(0);
        f.Displace(other, .1f, small, 2, 0, 0, false);
        f.Displace(pos, 0, hull, 2, 0, 0, false);
        t.Check(first == sea.SampleHull(pos, 0, small), "船只遍历顺序不改变合成水面");
    }
}
#endif
