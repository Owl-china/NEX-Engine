using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>矿车的手动采矿、自动往返交货、打断后恢复与手动交货。</summary>
internal static class HarvesterTests
{
    public static void Run(TestRunner t)
    {
        ClickedOreCellIsMined(t);
        FullLoadReturnsAndDelivers(t);
        WaitInPlaceUntilRefineryBuilt(t);
        InterruptedHarvestResumes(t);
        ManualDeliverPartialCargo(t);
        EmptyManualDeliverPaysNothing(t);
        DeliversOnDoorCell(t);
        HarvesterCannotAttack(t);
    }

    private static Structure PlaceFinishedRefinery(GameWorld world, int x, int y)
    {
        var definition = BuildingCatalog.RefineryDef;
        return world.PlaceStructure(definition.Type, 0, x, y,
            definition.Width, definition.Height, 0)
            ?? throw new InvalidOperationException("无法放置精炼厂");
    }

    private static Unit SpawnHarvester(GameWorld world, float x, float y)
        => world.Spawn("harv", 0, x, y, 2f);

    private static void Advance(GameWorld world, float seconds)
    {
        var steps = (int)(seconds / 0.05f);
        for (var i = 0; i < steps; i++)
            world.Update(0.05f);
    }

    /// <summary>点指定矿格：矿车开到那一格并开始采矿，而不是就近找别的矿。</summary>
    private static void ClickedOreCellIsMined(TestRunner t)
    {
        var world = new GameWorld(20, 20);
        world.AddOreField(15, 15, 1, GameWorld.OrePerCell * 5);

        var harvester = SpawnHarvester(world, 2f, 2f);
        t.Check(world.OreAt(15, 15) > 0, "指定矿格一开始有矿");

        world.OrderHarvest(harvester, 15, 15);
        Advance(world, 25f);

        t.Check(world.OreAt(15, 15) < GameWorld.OrePerCell * 5, "点中的那格矿被采走");
        t.Check(MathF.Abs(harvester.X - 15.5f) <= 1.5f && MathF.Abs(harvester.Y - 15.5f) <= 1.5f,
            "矿车停在点选的那格附近采矿");
    }

    /// <summary>采满一车后自动回矿场交货，资金增加。</summary>
    private static void FullLoadReturnsAndDelivers(TestRunner t)
    {
        var world = new GameWorld(20, 20);
        PlaceFinishedRefinery(world, 1, 1);
        world.AddOreField(14, 14, 1, GameWorld.OrePerCell * 5);

        var harvester = SpawnHarvester(world, 2f, 8f);
        var creditsBefore = world.Credits;

        world.OrderHarvest(harvester, 14, 14);
        Advance(world, 90f);

        t.Check(world.Credits > creditsBefore, "采满后自动回矿场交货，资金增加");
    }

    /// <summary>场上没有建好的矿场时，满载后停在原地等；矿场建好后自己过去交货。</summary>
    private static void WaitInPlaceUntilRefineryBuilt(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        world.AddOreField(16, 16, 1, GameWorld.OrePerCell * 10);

        var harvester = SpawnHarvester(world, 3f, 3f);
        var creditsBefore = world.Credits;

        world.OrderHarvest(harvester, 16, 16);

        // 开过去加上装满一车（100 单位 × 0.25 秒）留足时间
        Advance(world, 50f);
        t.Equal(GameWorld.HarvesterCargo, world.HarvesterCargoOf(harvester), "没有矿场时也能把车采满");

        var waitingX = harvester.X;
        var waitingY = harvester.Y;
        Advance(world, 10f);

        t.Check(MathF.Abs(harvester.X - waitingX) < 0.1f && MathF.Abs(harvester.Y - waitingY) < 0.1f,
            "没有矿场时满载后停在原地");
        t.Equal(creditsBefore, world.Credits, "没有矿场时不会凭空进账");

        PlaceFinishedRefinery(world, 1, 1);
        Advance(world, 60f);

        t.Check(world.Credits >= creditsBefore + GameWorld.HarvesterCargo * GameWorld.CreditsPerOre,
            "矿场建好后矿车自动去交货，一车卖 500 资金");
    }

    /// <summary>采矿被移动指令打断，倒计时结束后自动回去接着采。</summary>
    private static void InterruptedHarvestResumes(TestRunner t)
    {
        var world = new GameWorld(20, 20);
        world.AddOreField(10, 10, 1, GameWorld.OrePerCell * 10);

        var harvester = SpawnHarvester(world, 2f, 2f);
        world.OrderHarvest(harvester, 10, 10);
        Advance(world, 6f);

        var oreBeforeInterrupt = world.OreAt(10, 10);

        // 玩家把矿车拖去别处：采矿任务被标记为打断，但不会丢弃
        world.OrderMove(harvester, 5f, 12f);
        world.CancelHarvest(harvester);
        Advance(world, 25f);

        t.Check(world.OreAt(10, 10) < oreBeforeInterrupt,
            "打断后等倒计时走完，矿车自己回到矿格继续采");
    }

    /// <summary>选中矿车后点自己的矿场：不必采满也能立刻交货。</summary>
    private static void ManualDeliverPartialCargo(TestRunner t)
    {
        var world = new GameWorld(20, 20);
        var refinery = PlaceFinishedRefinery(world, 1, 1);
        world.AddOreField(4, 8, 1, GameWorld.OrePerCell * 5);

        var harvester = SpawnHarvester(world, 5f, 8f);
        var creditsBefore = world.Credits;

        world.OrderHarvest(harvester, 4, 8);
        Advance(world, 3f);

        t.Check(world.Credits == creditsBefore, "还没交货时资金没变");
        t.Check(world.OrderDeliver(harvester, refinery), "矿车可以手动指定自己的矿场交货");

        Advance(world, 30f);
        t.Check(world.Credits > creditsBefore, "手动点矿场后卸掉车上已有的矿，资金增加");
    }

    /// <summary>空车被叫去矿场不会白给钱，随后回去采矿。</summary>
    private static void EmptyManualDeliverPaysNothing(TestRunner t)
    {
        var world = new GameWorld(20, 20);
        var refinery = PlaceFinishedRefinery(world, 1, 1);

        var harvester = SpawnHarvester(world, 6f, 2f);
        var creditsBefore = world.Credits;

        world.OrderDeliver(harvester, refinery);
        Advance(world, 20f);

        t.Check(world.Credits == creditsBefore, "空车交货不产生资金");
    }

    /// <summary>矿车超时空返矿后停在原版 DockOffset 的卸矿平台（最右列、自下往上第二格）上卸货。</summary>
    private static void DeliversOnDoorCell(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var refinery = PlaceFinishedRefinery(world, 4, 4);
        world.AddOreField(16, 16, 1, GameWorld.OrePerCell * 5);

        var harvester = SpawnHarvester(world, 6f, 12f);
        var creditsBefore = world.Credits;
        // 卸矿平台：最右列的格心、自下往上第二排的上沿
        var dockX = refinery.DoorX + 0.5f;
        var dockY = refinery.DoorY - 1f;

        world.OrderHarvest(harvester, 16, 16);

        var sawUnloading = false;
        var sawWarpOut = false;
        var sawWarpIn = false;
        for (var i = 0; i < 2000; i++)
        {
            world.Update(0.05f);

            if (!sawUnloading && world.IsUnloadingAt(refinery))
            {
                sawUnloading = true;
                t.Check(MathF.Abs(harvester.X - dockX) < 0.6f
                    && MathF.Abs(harvester.Y - dockY) < 0.6f,
                    "矿车瞬移进矿场卸矿平台卸货");
                t.Check(harvester.Facing == 0, "矿车停靠时车尾朝钻井（车头朝 +X）");
            }

            // 瞬移那一刻，出发位置与到达位置各留一团原版超时空特效
            foreach (var effect in world.Effects)
            {
                if (effect.Kind == EffectKind.ChronoOut)
                    sawWarpOut = true;
                if (effect.Kind == EffectKind.ChronoIn)
                    sawWarpIn = true;
            }

            if (world.Credits > creditsBefore)
                break;
        }

        // 卸完最后的矿后，矿车要自己从平台上开下来，不能一瞬间挪到建筑外侧
        var maxStep = 0f;
        for (var i = 0; i < 400 && world.IsUnloadingAt(refinery); i++)
        {
            var fromX = harvester.X;
            var fromY = harvester.Y;
            world.Update(0.05f);
            var stepX = harvester.X - fromX;
            var stepY = harvester.Y - fromY;
            maxStep = MathF.Max(maxStep, MathF.Sqrt(stepX * stepX + stepY * stepY));
        }

        t.Check(sawUnloading, "矿车进入卸货状态");
        t.Check(world.Credits > creditsBefore, "矿场内部卸货后资金增加");
        t.Check(sawWarpOut && sawWarpIn, "超时空返矿在出发与到达位置各播一次特效");
        t.Check(maxStep < 0.5f, "卸完矿从原位开下平台，不再瞬移出矿场");
    }

    /// <summary>矿车没有武器：攻击指令与强制攻击都不接受，敌人不掉血。</summary>
    private static void HarvesterCannotAttack(TestRunner t)
    {
        var world = new GameWorld(20, 20);
        var harvester = SpawnHarvester(world, 4.5f, 8.5f);
        var enemy = world.Spawn("e1", 1, 8.5f, 8.5f, 1.5f);
        enemy.CanRetreat = false;

        t.Check(harvester.AttackDamage <= 0f, "矿车没有武器伤害");

        var hpBefore = enemy.Hp;
        world.OrderAttack(new[] { harvester }, enemy);

#if NEX_BETA
        // Ctrl 强制攻击空地走的是 OrderAttackGround，同样不能接受
        world.OrderAttackGround(new[] { harvester }, enemy.X, enemy.Y);
#endif

        for (var i = 0; i < 100; i++)
            world.Update(0.05f);

        t.Check(enemy.Hp >= hpBefore, "矿车无法攻击敌人");
        t.Check(harvester.State != UnitState.Attacking, "矿车不会进入攻击状态");
    }
}
