#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class MixedOreTests
{
    internal static void Run(TestRunner t)
    {
        RestoreMapOre(t);
        TrackPartialLoads(t);
    }

    private static void RestoreMapOre(TestRunner t)
    {
        var map = MapFile.CreateTerrain("ore", "TEMPERATE", 12, 12, new MapTileEntry[23 * 12]);
        map.SetRuntimeOverlay(7, 8, "gem01", new object());
        map.SetRuntimeOverlay(8, 8, "TIB02", new object());
        map.SetRuntimeOverlay(9, 8, "TIBTRE01", new object());
        var world = new GameWorld(24, 24);
        MapScenario.Build(world, map, Faction.Allied);
        t.Check(world.IsGemCell(7, 8), "地图 GEM 无需矿田贴图便可识别");
        t.Equal(GameWorld.OrePerCell * 2, world.OreAt(7, 8), "宝石矿格保留原有矿量");
        t.Check(!world.IsGemCell(8, 8) && world.OreAt(8, 8) == GameWorld.OrePerCell,
            "地图 TIB 仍为普通矿");
        t.Equal(0, world.OreAt(9, 8), "TIBTRE 矿树不生成可采矿格");
        world.ExtractOre(7, 8, 1);
        t.Check(world.IsGemCell(7, 8), "部分采集保留宝石类型");
        world.AddOreField(7, 8, 0, GameWorld.OrePerCell * 2);
        t.Check(!world.IsGemCell(7, 8), "同量普矿覆盖宝石时更新类型");
        world.AddGemField(7, 8, 1, 1);
        t.Check(world.IsGemCell(8, 8) && !world.IsGemCell(8, 9), "宝石矿田使用菱形范围");
        t.Check(!new GameWorld(24, 24).IsGemCell(7, 8), "新世界无旧矿种残留");
    }

    private static void TrackPartialLoads(TestRunner t)
    {
        var world = new GameWorld(24, 24);
        var truck = world.Spawn("harv", 0, 14.5f, 14.5f, 2f);
        t.Equal(0, world.HarvesterGemsOf(truck), "新矿车没有宝石");

        void WaitForCargo(int count)
        {
            for (int i = 0; i < 100 && world.HarvesterCargoOf(truck) != count; i++)
                world.Update(0.05f);
            t.Equal(count, world.HarvesterCargoOf(truck), $"混矿装卸总量应为 {count}");
        }

        // 每次仅补一份，确认最后一份入仓时仍能识别矿种，旧货不随地表覆盖改变。
        bool[] loads = [true, false, true, false];
        for (int i = 0; i < loads.Length; i++)
        {
            if (loads[i])
                world.AddGemField(14, 14, 0, 1);
            else
                world.AddOreField(14, 14, 0, 1);
            world.OrderHarvest(truck, 14, 14);
            WaitForCargo(i + 1);
            t.Equal(i / 2 + 1, world.HarvesterGemsOf(truck), $"第 {i + 1} 份入仓后宝石量");
            t.Check(world.OreAt(14, 14) == 0 && !world.IsGemCell(14, 14), "矿格耗尽后清除类型");
        }

        world.CancelHarvest(truck);
        world.Update(0.05f);
        t.Equal(2, world.HarvesterGemsOf(truck), "采矿中断保留已采组成");

        var def = BuildingCatalog.RefineryDef;
        var refinery = world.PlaceStructure(def.Type, 0, 1, 1, def.Width, def.Height, 0)
            ?? throw new InvalidOperationException("无法放置精炼厂");
        int initial = world.Credits;
        int value = world.OreValuePerUnit(0);
        t.Check(world.OrderDeliver(truck, refinery), "可以手动交付未满车的混矿");
        int[] remainingGems = [1, 1, 0, 0];
        for (int i = 0; i < remainingGems.Length; i++)
        {
            WaitForCargo(loads.Length - i - 1);
            t.Equal(remainingGems[i], world.HarvesterGemsOf(truck), $"按入仓顺序出售第 {i + 1} 份");
            t.Equal(initial + (i + 1) * value, world.Credits, "混矿按原每份价格逐次结算");
        }
    }
}
#endif
