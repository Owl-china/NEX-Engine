#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static partial class FrontierAiTrials
{
    // Use the same generated terrain and depth map as the other Frontier tests.
    internal static void DriveCoast(TestRunner t)
    {
        if (Ra2AssetLibrary.FindGameDirectory() is not {} root)
        {
            Console.WriteLine("DriveCoast skipped: YR data unavailable.");
            return;
        }
        using var library = Ra2AssetLibrary.Open(root);
        var cfg = new FrontierRules();
        Ra2Game.LoadRules(library, sections => cfg = cfg.Apply(sections));
        var world = Terrain(library,root,cfg);
        var sea = world.Sea!;
        const int n = FrontierMap.Width;
        var finder = new Pathfinder(world);
        // Find a transect from land across the beach to unobstructed open water.
        (Vector2 dry, Vector2 shoal, Vector2 deep) route = default;
        foreach (var (dx,dy) in new[] {(1,0),(-1,0),(0,-1),(0,1)})
        {
            for (int y = 1; y < n - 1 && route == default; y++)
            for (int x = 1; x < n - 1 && route == default; x++)
            {
                if (world.TerrainAt(x,y) != TerrainType.Clear || sea.KindAt(x,y) != WaterKind.None ||
                    sea.KindAt(x+dx,y+dy) != WaterKind.Beach) continue;
                int first = 0;
                for (int k = 1; k <= 45; k++)
                {
                    int a = x+k*dx, b = y+k*dy;
                    if (!world.IsInside(a,b) || world.TerrainAt(a,b) == TerrainType.Rock) break;
                    var kind = sea.KindAt(a,b);
                    if (kind == WaterKind.Beach && first == 0) continue;
                    if (sea.Speed(a,b,MarineAccess.LargeShip) == 0 || kind == WaterKind.None) break;
                    if (kind == WaterKind.Shallow && first == 0) first = k;
                    if (first == 0 || k < first + 10 || kind is not (WaterKind.Deep or WaterKind.Ocean)) continue;
                    Vector2 shore = new(x+.5f,y+.5f);
                    route = (shore,shore + new Vector2(dx,dy)*first,new(a+.5f,b+.5f));
                    break;
                }
            }
            if (route != default) break;
        }
        t.Check(route != default,"五境前哨存在陆地、滩头、浅海至深水的连续路线");
        if (route == default) return;
        var (dry,shoal,deep) = route;
        Console.WriteLine($"Frontier drive: land {dry}, shallow {shoal}, deep {deep}");
        var ship = world.Spawn("dest",0,deep.X,deep.Y,0);
        bool Travel(Unit u, Vector2 end)
        {
            world.OrderMove(u,end.X,end.Y);
            bool valid = true;
            for (int i = 0; i < 2400 && u.State == UnitState.Moving; i++)
            {
                world.Update(1f/60);
                valid &= sea.Speed((int)u.X,(int)u.Y,GameWorld.AccessOf(u)) > 0;
            }
            return valid && u.State == UnitState.Idle && u.DriveSpeed == 0 &&
                Vector2.Distance(new(u.X,u.Y),end) < .01f;
        }
        t.Check(!finder.ClearFrom(ship,shoal.X,shoal.Y,dry.X,dry.Y) &&
            sea.Speed((int)shoal.X,(int)shoal.Y,GameWorld.AccessOf(ship)) == .64f,
            "驱逐舰保留浅海限速与滩头禁入");
        t.Check(Travel(ship,shoal) && Travel(ship,deep),
            $"驱逐舰岸前停车后反向驶离 {ship.X:F2},{ship.Y:F2} {ship.State}");
        Put(world,BuildingCatalog.PowerPlant,0,FrontierMap.Center-6,FrontierMap.Center);
        Put(world,BuildingCatalog.RobotControlCenter,0,FrontierMap.Center,FrontierMap.Center);
        var hover = world.Spawn("robo",0,dry.X,dry.Y,0);
        t.Check(Travel(hover,shoal) && Travel(hover,dry),
            $"悬浮坦克水陆往返，不套用舰船限速 {hover.X:F2},{hover.Y:F2} {hover.State} {hover.PositionOwner}");

        // Send an actual player order across the shore while under power. This
        // also exercises path smoothing and the world's traffic pass.
        const float dt = 1f/60;
        world.OrderMove(hover,shoal.X,shoal.Y);
        for (int i=0; i<180 && hover.DriveSpeed < .999f * hover.Speed; i++) world.Update(dt);
        var start = new Vector2(hover.X,hover.Y);
        var axis = Vector2.Normalize(shoal-dry);
        var across = MotionKinematics.Tangent(axis);
        if (Vector2.Dot(new Vector2(FrontierMap.Center)-dry,across)<0) across = -across;
        var next = dry + axis*10 + across*3;
        float speed = hover.DriveSpeed;
        world.OrderMoveGroup([hover],next.X,next.Y);
        int turning=0;
        for (;turning<40;turning++)
        {
            world.Update(dt);
            if (new Vector2(hover.X,hover.Y)!=start) break;
        }
        float resumed = Vector2.Distance(start,new(hover.X,hover.Y))/dt;
        Console.WriteLine($"Frontier redirect: {speed:F4} -> {resumed:F4} cells/s, pivot {turning} ticks");
        t.Check(turning is > 0 and < 40 && speed > 0 && MathF.Abs(speed-resumed)<.002f,
            "五境前哨实际改令后首步保持原行驶速度");
    }
}
#endif
