#if NEX_BETA
using System.Numerics;
using Nex.Core;

namespace Nex.Tests;

internal static class VolcanoTests
{
    public static void Run(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        var plant = world.PlaceStructure(BuildingCatalog.PowerPlant, 0, 14, 14, 2, 2, 0)!;
        var source = new LavaSupply(12, 80);
        var start = new Vector2(5.5f, 15);
        var goal = new Vector2(24.5f, 15);
        var flow = new LavaFlowField(start, goal, 1, source);
        t.Check(flow.Refresh(world) && flow.Bends > 0, "流场沿发电厂外缘分流");
        t.Check(!flow.Refresh(world), "障碍未变化时复用流场");
        var lava = new OverlayRule("LAVA", .6f, 30);
        for(float d = 0; d < flow.Length; d += .08f)
        {
            var p = flow.At(d);
            world.GenerateOverlay(lava, p.X, p.Y, source);
        }
        world.GenerateOverlay(lava, 13.9f, 15, source);
        bool clear = true;
        for(int y = 14; y < 16; y++)
            for(int x = 14; x < 16; x++)
                clear &= !world.SurfaceOverlays.ContainsKey(y * world.Width + x);
        t.Check(clear, "存活建筑的地基内无熔体");
        for(int n = 0; n < 600 && !plant.IsDead; n++)world.Update(1f / 30);
        t.Check(plant.IsDead && world.CharredFoundations == 1, "边缘接触持续灼烧建筑");
        t.Check(flow.Refresh(world) && flow.Bends == 0, "建筑消失后流场恢复直通");
        int count = source.Laid.Count;
        flow.Reconnect(world);
        t.Check(flow.Redirecting && flow.Distance > 0 && flow.Distance < 9, "从连续热流末端继续推进");
        t.Equal(count, source.Laid.Count, "改道保留消耗记录");
        t.Check(!world.MoltenAt(15, 15), "地基焦痕本身不产生岩浆");
        for(float d = flow.Distance; d < flow.Length; d += .08f)
        {
            var p = flow.At(d);
            world.GenerateOverlay(lava, p.X, p.Y, source);
        }
        t.Check(world.MoltenAt(15, 15), "改道后熔体流过空出的地基");
        world.CoolSource(12);
        t.Check(!world.MoltenAt(15, 15) && world.BasaltCells.Contains(15 * world.Width + 15),
            "停止喷发后固化为岩床");
        var guided = new LavaFlowField(start, goal, 1, new LavaSupply(14, 80),
            [new Vector2(9, 17),new Vector2(14, 16),new Vector2(20, 14)]);
        t.Check(guided.Refresh(world) && guided.Guided && guided.Bends == 3, "开阔地面沿第二版弯曲河床流动");
        world.PlaceStructure(BuildingCatalog.PowerPlant, 0, 13, 15, 2, 2, 0);
        t.Check(guided.Refresh(world) && !guided.Guided, "河道受阻时转入实时分流");
        bool dry = true;
        for(float d = 0; d < guided.Length; d += .04f)
        {
            var p = guided.At(d);
            if(p.X >= 13 && p.X < 15 && p.Y >= 15 && p.Y < 17)dry=false;
        }
        t.Check(dry && guided.Length > 0, "改道避开存活建筑占地");
        world.ClearStructures(0);
        t.Check(guided.Refresh(world) && guided.Guided, "障碍移除后恢复原河道");
        var bedCount = world.BasaltCells.Count;
        for (int tick = 0; tick < 3600; tick++)world.Update(1f/60);
        t.Check(bedCount > 0 && world.BasaltCells.Count == bedCount
            && world.SurfaceOverlays[15 * world.Width + 15].Name == "BASALT", "本局岩床不会随时间消失");
        var nextMatch = new GameWorld(32,32);
        t.Check(nextMatch.SurfaceOverlays.Count == 0 && nextMatch.BasaltCells.Count == 0,
            "新对局不继承岩床和烧痕");
        var limited = new LavaSupply(13, 3);
        for(int x = 2; x < 12; x++)world.GenerateOverlay(lava, x, 6, limited);
        t.Check(limited.Empty && limited.Laid.Count == 3, "单个先锋不超出覆盖格数上限");
    }
}
#endif
