#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class BoardingDrawTests
{
    internal static void Run(TestRunner t)
    {
        var sort = new SceneOrder();
        var order = new BoardingDraw();
        static SceneItem Layer(Unit actor)
        {
            var (x,y) = actor.RenderPosition(1);
            return new(x,y,0,0,null,actor,-1,DrawSlot: actor.Id);
        }
        void Arrange(List<SceneItem> items, float range = 3.2f, bool overlap = true)
        {
            foreach (var item in items)
                if (item.Unit?.BoardingHost is { } host) order.Track(host);
            sort.Sort(items);
            if (order.Pending) order.Apply(items, range, (_,_) => overlap);
        }

        var w = new GameWorld(32,32);
        var boat = w.Spawn("lcrf",0,10.5f,10.5f,2);
        var gi = w.Spawn("gi",0,10.75f,10.75f,1);
        var tank = w.Spawn("gtnk",0,11.5f,10.5f,2);
        var other = w.Spawn("gi",0,11.25f,10.25f,1);
        gi.BoardingTransport = tank.BoardingTransport = boat;
        var tree = SceneItem.Point(10.6f,10.5f,7);
        List<SceneItem> layer = [Layer(tank),tree,Layer(boat),Layer(gi),Layer(other)];
        Arrange(layer);
        t.Check(layer.SequenceEqual([Layer(gi),Layer(tank),Layer(boat),tree,Layer(other)]),
            "登艇步兵和坦克保持原顺序、位置和绘制槽，船和无关物件保持原顺序");
        var picks = new UnitPickFrame();
        picks.Begin(w);
        var pixel = new PixelCoverage(1,1,[255,255,255,255]);
        foreach (var item in layer)
            if (item.Unit is { } actor && actor != other)
                picks.Sprite(actor,pixel,actor == boat ? 2 : 0,0,10,10);
        t.Check(picks.Pick(w,0,3,3,0) == boat && picks.Pick(w,0,1,3,0) == tank,
            "相交处点到船，露出的部分仍能点到乘员");
        Arrange(layer,0);
        t.Check(layer[0].Unit == boat, "范围设为零时关闭登乘调序");
        Arrange(layer,overlap:false);
        t.Check(layer[0].Unit == boat, "屏幕投影分离时保持原顺序");
        Arrange(layer,.2f);
        t.Check(layer[0].Unit == boat, "远处候乘单位不跨过场景物件");
        layer.Remove(Layer(boat));
        Arrange(layer);
        t.Check(layer[0] == tree && !order.Pending, "载具离开视口不改变队列，不沿用上一帧的索引");

        foreach (var type in new[] { "fv", "shad" })
        {
            var host = w.Spawn(type,0,10.5f,10.5f,2);
            gi.BoardingTransport = host;
            layer = [Layer(host),Layer(gi)];
            Arrange(layer);
            t.Check(layer[1].Unit == host, $"{type} 登乘时载具盖住步兵");
            gi.BoardingTransport = null;
            Arrange(layer);
            t.Check(layer[1].Unit == gi, $"{type} 取消登乘后回到普通纵深");
        }

        var bus = w.Spawn("fv",0,20.5f,20.5f,2);
        bus.SetBodyAngle(-MathF.PI/2);
        var man = w.Spawn("gi",0,20.75f,21.75f,1);
        w.OrderLoad([man],bus);
        w.Update(.05f);
        layer = [Layer(man),Layer(bus)];
        Arrange(layer);
        t.Check(man.ShowingEntry && man.BoardingTransport == null && layer[1].Unit == bus,
            "入舱插值期间乘车命令已清除，模型仍在载具后方");
        for (int n = 0; n < 80 && man.ShowingEntry; n++) w.Update(.05f);
        t.Check(man.BoardingHost == null, "入舱结束后清除遮挡关系");

        var hull = new UnitProjection();
        var car = new UnitProjection();
        hull.Reset();
        car.Reset();
        hull.Include([new(0,0,.1f),new(5,5,.2f)], Matrix4x4.Identity);
        car.Include([new(0,0,.01f),new(3,3,.05f)], Matrix4x4.Identity);
        t.Check(car.Overlaps(hull) && car.OffsetBehind(hull) == 0, "车体已在船后不重复后移");
        car.Include([new(0,0,.25f)], Matrix4x4.CreateTranslation(1,1,.02f));
        float dz = car.OffsetBehind(hull);
        t.Check(.27f + dz < .1f && .27f + dz > .099f, "按最近炮塔和最远船体计算最小深度偏移");
        car.Sprite(5,1,8,4);
        t.Check(!car.Overlaps(hull) && car.OffsetBehind(hull) == 0, "仅边缘相接不算重叠，精灵不写深度");

        var limb = new VxlLimb("board",1,[0,0,0,1,1,1],4,1,1,1);
        limb.SetVoxel(0,0,0,9,0);
        var voxel = new VoxelSurface(limb, Palette.Load(new byte[768]), null, 1);
        var model = Matrix4x4.CreateScale(12) * Matrix4x4.CreateRotationZ(.75f);
        var projection = VoxelSurface.Projection(300,200,30,2500);
        hull.Reset();
        car.Reset();
        // 测量通道只读投影，不需要 GPU、也不登记拾取。
        new UnitPickSink(null,null,hull).DrawVoxels(null!,voxel,model,projection,1,0,default);
        new UnitPickSink(null,null,car).DrawVoxels(null!,voxel,model,projection,1,0,default);
        var shifted = projection;
        shifted.M43 += car.OffsetBehind(hull);
        var origin = Vector3.Transform(Vector3.Zero, model * projection);
        var next = Vector3.Transform(Vector3.Zero, model * shifted);
        float nearest = float.MinValue, farthest = float.MaxValue;
        foreach (var p in voxel.Extents)
        {
            nearest = MathF.Max(nearest, Vector3.Transform(p,model * shifted).Z);
            farthest = MathF.Min(farthest, Vector3.Transform(p,model * projection).Z);
        }
        t.Check(car.Overlaps(hull) && nearest < farthest && origin.X == next.X && origin.Y == next.Y,
            "同位置的旋转体素乘员完全退到船体后面，屏幕脚点不动");
    }
}
#endif
