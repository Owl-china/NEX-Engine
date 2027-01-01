using System.Collections.Generic;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class SceneOrderTests
{
    public static void Run(TestRunner t)
    {
#if NEX_BETA
        // 原图 (149,92) 崖后格心深度 242，前方 (150,93) 的四级台地投到 239。
        t.Equal(239f, TerrainCover.Lip(0,243,4,242), "崖后低地按前面岩地的高度裁切");
        t.Equal(239.5f, TerrainCover.Lip(-.5f,243,4,242), "崖沿投影随横向位置变化");
        t.Check(float.IsPositiveInfinity(TerrainCover.Lip(1,243,4,242)), "投影列在菱形外");
        t.Check(float.IsPositiveInfinity(TerrainCover.Lip(0,243,4,245)), "已走出崖脚的单位不被回挡");
        // TRN01T 的 2×2 电厂 (48,93) 深度 143，左边缘与六级岩地 (49,96) 相交。
        var tops=new int[100];
        System.Array.Fill(tops, 90);
        TerrainCover.AddLip(tops,0,0,40,30,-138*15,145,6,143);
        t.Check(tops[40]==15 && tops[69]==30 && tops[70]==90,
            "电厂左侧按前景岩格轮廓裁切，菱形外的地基保留");
        TerrainCover.AddLip(tops,0,0,60,30,-138*15,147,6,143);
        t.Check(tops[40]==15 && tops[80]==55,
            "多重崖沿取最上缘，中心以下的地基、阴影及车体仍需遮挡");
        TerrainCover.AddLip(tops,0,0,90,30,-138*15,145,6,147);
        t.Check(tops[90]==90, "崖前单位的下缘不受后方岩格影响");
        // 同一岩格之外仍有崖脚。真实岩面优先，岩面间的空隙和页外保留。
        var rockBits=new byte[256*4/8];
        foreach(int xx in new[]{0,3,4,7,255})CliffPixels.Mark(rockBits,256,xx,2);
        var face=new CliffPixels(rockBits,256,4);
        var clips=new List<System.Numerics.Vector4>();
        face.Clip(clips,0,0,1,0,0,256,4);
        t.Check(clips.Count==4 && clips[1]==new System.Numerics.Vector4(3,2,2,1) &&
            clips[^1]==new System.Numerics.Vector4(255,2,1,1),
            "真实岩面跨菱形轮廓、页尾和空隙，不能用整格盖住地面");
        clips.Clear();
        face.Clip(clips,-1.5f,.25f,1.5f,4,0,8,6);
        t.Check(clips.Count==1 && clips[0]==new System.Numerics.Vector4(4,3,2,2),
            "岩面按像素中心随镜头移动和缩放，只在物件范围内生效");
        byte[] terrain=CliffPixels.Allocate(256,4,true);
        terrain[2*256+2]=CliffPixels.Face;
        terrain[2*256+3]=6;
        terrain[2*256+5]=CliffPixels.Face;
        var heights=CliffPixels.Heights(terrain,256*4);
        // The same upright at two adjacent rows has one camera depth.
        terrain[256+2]=CliffPixels.Face;
        heights[256+2]=32;
        heights[2*256+2]=31;
        var contour=new CliffPixels(terrain,256,4);
        bool Occludes(int px,int ground,float depth)
        {
            clips.Clear();
            contour.Clip(clips,0,0,1,px,2,px+1,3,ground,depth);
            return clips.Count>0;
        }
        t.Check(Occludes(2,6,100) && Occludes(5,2,94) && !Occludes(4,0,0),
            "建筑让出完整实体岩面，崖间空隙保持开通");
        t.Check(Occludes(3,2,92) && !Occludes(3,2,93) && !Occludes(3,6,90),
            "只在高台实际投影内遮住后面的低地物件，台面与前方可见");
        foreach(float zoom in new[]{.75f,1f,1.65f,3.2f})
        {
            // Align the one-row fallback sample with a pixel centre, even below 1x.
            float origin=15.5f;
            int Covered(float at,int x)
            {
                clips.Clear();
                contour.Clip(clips,-x*zoom,origin,zoom,0,0,(int)System.MathF.Ceiling(zoom-.5f),64,
                    0,origin+at*zoom,unit:true);
                return clips.Count;
            }
            t.Check(Covered(32,2)>0 && Covered(32.5f,2)==0 && Covered(33,2)==0,
                $"灰熊跨过崖脚后同一直立岩面整体让出，缩放 {zoom}");
            t.Check(Covered(100,5)>0,$"深度缺失时保留原有遮挡 {zoom}");
            if(zoom==.75f)
            {
                origin=15.25f;
                t.Check(Covered(100,5)==0,"缩小后未覆盖像素中心的单行不能遮住相邻像素");
            }
        }
        t.Check(Occludes(3,0,float.NegativeInfinity) && !Occludes(3,6,float.NegativeInfinity)
            && Occludes(2,0,float.NegativeInfinity),"车辙按落地高度让出崖顶，顶面同高的雪印保留");
        var dem = new byte[256*256*2];
        for(int i=127;i<=128;++i) dem[(130*256+i)*2+1]=32;
        var ridge = new TerrainCover.Ridge(dem);
        t.Check(ridge.Horizon(0,0)<-90 && ridge.Horizon(0,0)>-110, "山后沿视线采用前缘高度");
        t.Check(float.IsPositiveInfinity(ridge.Horizon(0,20)), "越过山峰后不再受后方山体遮挡");
        t.Check(float.IsPositiveInfinity(ridge.Horizon(100,0)), "山体旁边的空列保持开阔");
#endif
        var sorter = new SceneOrder();
        var random = new System.Random(250);
        foreach (int count in new[] { 4096, 255, 256, 1200 })
        {
            var sample = new List<SceneItem>();
            for (int i = 0; i < count; ++i)
            {
                int x = random.Next(16), y = random.Next(16);
                sample.Add(i % 3 == 0
                    ? new SceneItem(x, y, 0, 0, null, new Unit(i, "gtnk", 1, x, y, 1), -1, DrawSlot: i + 1)
                    : SceneItem.Point(x, y, i, i % 2 * .01f));
            }
            var expected = new List<SceneItem>(sample);
            expected.Sort(SceneItem.Compare);
            sorter.Sort(sample);
            t.Check(System.Linq.Enumerable.SequenceEqual(sample, expected),
                $"连续排序键和绘制槽与直接排序一致 {count}");
        }
        var items = new List<SceneItem>();
        SceneItem Building(int id, int x, int y, BuildingDefinition d) =>
            SceneItem.Building(new Structure(id, d.Type, 1, x, y, d.Width, d.Height, 100));
        void Before(SceneItem back, SceneItem front, string name)
        {
            items.Clear();
            items.Add(front);
            items.Add(back);
            sorter.Sort(items);
            t.Check(items.Count == 2 && items[0] == back && items[1] == front, name);
        }

#if NEX_BETA
        // 同一格内的四名步兵保留原始脚点，车辆来回经过时只改变遮挡次序。
        var squad = new GameWorld(120, 120);
        var tank = squad.Spawn("prism", 0, 92.625f, 89.5f, 2);
        SceneItem Layer(Unit u) => new(u.X, u.Y, 0, 0, null, u, -1);
        var ship=new Unit(500,"dest",0,92.625f,89.5f,2);
        foreach(bool alongX in new[]{true,false})
        {
            var bridge=new SceneItem(92,89,alongX?7:3,alongX?3:7,null,null,-1,0,DeckLevel:4);
            var over=Layer(tank) with { DeckLevel=4 };
            var under=Layer(ship) with { X=bridge.X+bridge.W-.1f, Y=bridge.Y+bridge.H-.1f };
            Before(bridge,over,"远端上桥的坦克压在桥面之上");
            Before(under,bridge,"近端舰艇进入桥下，不能反盖桥面");
            items.Clear();
            items.Add(over);
            items.Add(bridge);
            items.Add(Layer(ship));
            sorter.Sort(items);
            t.Check(items[0].Unit==ship && items[1]==bridge && items[2].Unit==tank,
                "同一格的绘制和选取顺序为舰艇、桥面、陆军");
            Before(bridge,under with { Y=bridge.Y+bridge.H+.1f },"驶出桥下后恢复地面纵深");
        }
        var behind = Layer(tank);
        for (int i = 0; i < 4; i++)
        {
            float x = 93.25f + (i % 2) * .5f, y = 90.25f + (i / 2) * .5f;
            var gi = squad.Spawn("gi", 0, x, y, 2);
            gi.ToggleDeploy();
        }
        for (int step = 0; step < 120; step++) squad.Update(1f/30);
        for (int i = 0; i < 4; i++)
        {
            var gi = squad.Units[i+1];
            t.Check(gi.IsDeployed && gi.X == 93.25f + (i % 2) * .5f && gi.Y == 90.25f + (i / 2) * .5f,
                $"同格展开保留步兵 {i} 的站位");
            t.EqualFloat(0, gi.RenderFootOffset(1), "步兵脚点保持在逻辑位置");
            Before(behind, Layer(gi), "后方光棱坦克先绘制");
            Before(Layer(gi), behind with { X = 94.5f, Y = 91.5f }, "光棱坦克开到前方后盖住后排");
        }
        foreach (var type in new[] { "prism", "gtnk", "htnk", "fv", "amcv" })
            t.EqualFloat(0, new Unit(100, type, 0, 2.5f, 2.5f, 1).RenderFootOffset(.5f),
                $"{type} 履带中心不重复下移半格");
#endif
        var factory = Building(2, 32, 32, BuildingCatalog.WarFactoryDef);
        // 建筑约束要求先画工厂。基地车和树错在工厂左前角，但树根仍比车更近。
        var mcv = new Unit(9, "amcv", 1, 32.02f, 35.16f, 1);
        var vehicle = new SceneItem(mcv.X, mcv.Y, 0, 0, null, mcv, -1);
        var pine = SceneItem.Point(31.8f, 35.8f, 77);
        Before(vehicle, pine, "空地上树根在车前");
        foreach (var permutation in new[] {
            new[] { pine, factory, vehicle }, new[] { vehicle, pine, factory },
            new[] { factory, vehicle, pine } })
        {
            items.Clear();
            items.AddRange(permutation);
            sorter.Sort(items);
            t.Check(items[0]==factory && items[1]==vehicle && items[2]==pine,
                "加入工厂不反转左前角的车与树");
        }
        // 左后锚点是工厂的真实前置条件。楼的优先级提升不能跳过这个条件。
        var rear = SceneItem.Point(31.7f, 34.8f, 78);
        items.Add(rear);
        sorter.Sort(items);
        t.Check(items[0]==rear && items[1]==factory && items[2]==vehicle && items[3]==pine,
            "建筑优先级调整保留楼后树木的遮挡约束");

        foreach (int x in new[] { 30, 31, 32, 33 })
            Before(factory, Building(1, x, 35, BuildingCatalog.BarracksDef), $"兵营位于工厂侧前方 x={x}");
        foreach (var d in BuildingCatalog.All)
        {
            var b = Building(1, 20, 20, d);
            var right = 20 + d.Width;
            var bottom = 20 + d.Height;
            Before(b, SceneItem.Point(20.1f, bottom, 1), d.Type + " 左前方树木");
            Before(b, SceneItem.Point(right, 20.1f, 2), d.Type + " 右前方树木");
            Before(SceneItem.Point(19.99f, bottom-.1f, 3), b, d.Type + " 左后方树木");
            Before(SceneItem.Point(right-.1f, 19.99f, 4), b, d.Type + " 右后方树木");
        }

        var dock = Building(3, 10, 10, BuildingCatalog.AirfieldDef);
        var jet = new Unit(5, "beag", 1, 11, 11, 1);
        jet.ConfigureAircraft(4, 2, 0);
        jet.SetHomeAirfield(3);
        t.Check(!SceneItem.OnPad(jet), "仅有母机场记录不沿用机场锚点");
        jet.SetParkedPad(0);
        t.Check(SceneItem.OnPad(jet), "真实停机位沿用机场锚点");
        jet.SetParkedPad(-1);
        var parked = SceneItem.Building(dock.Structure!, jet);
        var tree = SceneItem.Point(10.2f, 12.1f, 0);
        items.Clear();
        items.AddRange([tree, parked, dock]);
        sorter.Sort(items);
        t.Check(items[0] == dock && items[1] == parked && items[2] == tree, "停机坪、飞机、前景树的遮挡链");
        jet.MaintainCruiseAltitude();
        jet.Update(.2f);
        var flying = new SceneItem(11, 11, 0, 0, null, jet, -1);
        t.Check(flying.Air, "测试飞机已升空");
        Before(factory, flying, "空中飞机不被地面层遮住");
        var harv = new Unit(6, "harv", 1, 11, 11, 1);
        var mine = Building(4, 10, 10, BuildingCatalog.RefineryDef);
        Before(mine, SceneItem.Building(mine.Structure!, harv), "矿车停在卸矿槽上方");
        Before(SceneItem.Point(2, 2, 4), SceneItem.Point(2, 2, 5), "同深度同类按固定编号排序");
        Before(SceneItem.Point(11, 11, 4), new SceneItem(11,11,0,0,null,harv,-1), "同一落点单位压过装饰");
        foreach (var kind in new[] { EffectKind.Casing, EffectKind.WingShard })
        {
            var fragment = new Effect(kind, 10, 10, .1f, 1) { Altitude=.01f };
            t.Check(!Ra2Game.SettledDebris(fragment), $"{kind} 在飞行中保留特效层");
            fragment.Altitude=0;
            t.Check(Ra2Game.SettledDebris(fragment), $"{kind} 落地转入地面层");
        }
        t.Check(!Ra2Game.SettledDebris(new Effect(EffectKind.Impact, 10, 10, .1f, 1)),
            "地面命中特效不受残片排序影响");
    }
}
