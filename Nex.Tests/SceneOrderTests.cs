using System.Collections.Generic;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class SceneOrderTests
{
    public static void Run(TestRunner t)
    {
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

        var factory = Building(2, 32, 32, BuildingCatalog.WarFactoryDef);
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
    }
}
