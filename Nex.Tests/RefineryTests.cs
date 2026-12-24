using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>矿场建成后附送矿车；四周堵死时改为退还矿车的钱。</summary>
internal static class RefineryTests
{
    public static void Run(TestRunner t)
    {
        CompletionGivesHarvester(t);
        BlockedRefineryRefundsHarvester(t);
    }

    private static Structure PlaceRefinery(GameWorld world, int x, int y)
    {
        var definition = BuildingCatalog.RefineryDef;
        return world.PlaceStructure(definition.Type, 0, x, y,
            definition.Width, definition.Height, 0, complete: false)
            ?? throw new InvalidOperationException("无法放置精炼厂");
    }

    private static void FinishConstruction(GameWorld world, Structure refinery)
    {
        for (var i = 0; i < 1000 && refinery.IsUnderConstruction; i++)
            world.Update(0.1f);
    }

    private static int CountHarvesters(GameWorld world)
    {
        var count = 0;
        foreach (var unit in world.Units)
            if (unit.Type == "harv")
                count++;

        return count;
    }

    private static void CompletionGivesHarvester(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var refinery = PlaceRefinery(world, 4, 4);

        t.Check(refinery.IsUnderConstruction, "刚放下的精炼厂处于施工中");
        t.Equal(0, CountHarvesters(world), "施工中还没有矿车");

        FinishConstruction(world, refinery);

        t.Check(!refinery.IsUnderConstruction, "精炼厂完工");
        t.Equal(1, CountHarvesters(world), "完工时附送一辆矿车");

        // 矿车应停在精炼厂占地外一圈的空地上
        foreach (var unit in world.Units)
        {
            if (unit.Type != "harv")
                continue;

            // 外圈格心范围：左侧格 X-1 → X-0.5，右侧格 X+Width → X+Width+0.5
            t.Check(unit.X >= refinery.X - 0.5f && unit.X <= refinery.X + refinery.Width + 0.5f,
                "矿车落在矿场左右两侧的一圈范围内");
            t.Check(unit.Y >= refinery.Y - 0.5f && unit.Y <= refinery.Y + refinery.Height + 0.5f,
                "矿车落在矿场上下两侧的一圈范围内");
        }
    }

    private static void BlockedRefineryRefundsHarvester(TestRunner t)
    {
        var world = new GameWorld(16, 16);

        // 把精炼厂占地外一圈全部砌上混凝土墙，完工时没有任何格子能放矿车
        var wall = BuildingCatalog.ConcreteWallDef;
        var minX = 4 - 1;
        var minY = 4 - 1;
        var maxX = 4 + BuildingCatalog.RefineryDef.Width;
        var maxY = 4 + BuildingCatalog.RefineryDef.Height;
        for (var y = minY; y <= maxY; y++)
            for (var x = minX; x <= maxX; x++)
            {
                if (x >= 4 && x < 4 + BuildingCatalog.RefineryDef.Width
                    && y >= 4 && y < 4 + BuildingCatalog.RefineryDef.Height)
                    continue;

                world.PlaceStructure(wall.Type, 0, x, y, wall.Width, wall.Height, 0);
            }

        var refinery = PlaceRefinery(world, 4, 4);
        var creditsBefore = world.Credits;

        FinishConstruction(world, refinery);

        t.Equal(0, CountHarvesters(world), "四周堵死时不会生成矿车");
        t.Equal(creditsBefore + GameWorld.HarvesterCost, world.Credits, "退还矿车的钱");

        // 完工后继续推进，不能反复退钱
        for (var i = 0; i < 10; i++)
            world.Update(0.1f);
        t.Equal(creditsBefore + GameWorld.HarvesterCost, world.Credits, "矿车退款只发生一次");
    }
}
