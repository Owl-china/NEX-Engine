using System;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

/// <summary>天气控制机：科技树、通电充能、释放条件与大范围雷暴伤害。</summary>
internal static class SuperWeaponTests
{
    public static void Run(TestRunner t)
    {
        Catalog(t);
        ChargeNeedsPower(t);
        FireRequiresChargeAndHurtsOnlyEnemies(t);
    }

    private static GameWorld NewWorld() => new(32, 32);

    private static Structure Place(GameWorld world, string type, int x, int y, bool complete = true)
    {
        var definition = BuildingCatalog.Get(type);
        return world.PlaceStructure(type, 0, x, y, definition.Width, definition.Height, 0, complete)
            ?? throw new InvalidOperationException($"无法放置 {type}");
    }

    private static void Catalog(TestRunner t)
    {
        t.Equal(BuildingCatalog.BattleLab, BuildingCatalog.WeatherControlDef.Requires,
            "天气控制机前置作战实验室");
        t.Equal(3, BuildingCatalog.WeatherControlDef.Width, "天气控制机占地 3 格宽");
        t.Equal(3, BuildingCatalog.WeatherControlDef.Height, "天气控制机占地 3 格高");
        t.Equal(5000, BuildingCatalog.WeatherControlDef.Cost, "天气控制机造价 5000");
        t.Equal(-200, BuildingCatalog.WeatherControlDef.Power, "天气控制机耗电 200");
        t.Check(BuildingCatalog.All.Contains(BuildingCatalog.WeatherControlDef),
            "天气控制机在建筑总清单里，能进入建造页签");
    }

    private static void ChargeNeedsPower(TestRunner t)
    {
        var world = NewWorld();
        var weather = Place(world, BuildingCatalog.WeatherControl, 4, 4);

        t.Check(!world.HasPower(0), "只有耗电 200 的天气控制机时电力为负");
        for (var i = 0; i < 100; i++)
            world.Update(0.1f);
        t.EqualFloat(0f, weather.SuperWeaponCharge, "断电时不充能");

        // 两座电厂合计 +300，扣掉天气控制机的 200 后仍有盈余
        Place(world, BuildingCatalog.PowerPlant, 12, 4);
        Place(world, BuildingCatalog.PowerPlant, 18, 4);
        t.Check(world.HasPower(0), "补足电力后恢复供电");

        var halfChargeSteps = (int)(GameWorld.WeatherStormChargeSeconds / 2f / 0.1f);
        for (var i = 0; i < halfChargeSteps; i++)
            world.Update(0.1f);
        t.Check(weather.SuperWeaponCharge > 0.45f && weather.SuperWeaponCharge < 0.55f,
            "通电后按总时长稳定充能到一半左右");

        // 施工中的天气控制机不参与充能
        var building = Place(world, BuildingCatalog.WeatherControl, 24, 4, complete: false);
        for (var i = 0; i < 100; i++)
            world.Update(0.1f);
        t.EqualFloat(0f, building.SuperWeaponCharge, "施工中的天气控制机不充能");
    }

    private static void FireRequiresChargeAndHurtsOnlyEnemies(TestRunner t)
    {
        var world = NewWorld();
        var weather = Place(world, BuildingCatalog.WeatherControl, 4, 4);

        // 用不会还击的敌方电厂当目标，避免敌方步兵在雷暴前先把友军打掉
        var enemy = world.PlaceStructure(BuildingCatalog.PowerPlant, 1, 13, 13, 2, 2, 0, true)
            ?? throw new InvalidOperationException("无法放置敌方电厂");
        var friendly = world.Spawn("gi", 0, 10f, 14f, 0f);
        var enemyHp = enemy.Hp;
        var friendlyHp = friendly.Hp;

        t.Check(!world.FireWeatherStorm(weather, 14f, 14f), "未充能完毕时不能释放");

        weather.AdvanceSuperWeapon(5f);
        t.Check(weather.IsSuperWeaponReady, "充能进度到 1 后进入就绪");

        t.Check(world.FireWeatherStorm(weather, 14f, 14f), "就绪后可以释放天气风暴");
        t.EqualFloat(0f, weather.SuperWeaponCharge, "释放后充能清零");
        t.Check(!weather.IsSuperWeaponReady, "释放后重新进入充能状态");
        t.Equal(1, world.WeatherStorms.Count, "释放后生成一场持续天气风暴");

        // 前 1.2 秒只压暗天空、生成乌云，不落雷
        for (var i = 0; i < 8; i++)
            world.Update(0.1f);
        t.EqualFloat(enemyHp, enemy.Hp, "前奏压暗阶段不落雷");

        // 之后开始持续落雷
        for (var i = 0; i < 25; i++)
            world.Update(0.1f);
        t.Check(enemy.IsDead || enemy.Hp < enemyHp, "风暴期间敌方建筑受到雷暴伤害");
        t.EqualFloat(friendlyHp, friendly.Hp, "同范围内的友军不受雷暴伤害");
        t.Check(world.Effects.Any(effect => effect.Kind == EffectKind.Lightning),
            "风暴期间生成闪电特效");
        t.Check(world.WeatherStrikeVersion > 0, "落雷会推进闪光计数");

        t.Check(!world.FireWeatherStorm(weather, 14f, 14f), "刚释放完不能立刻再放一次");

        // 持续时间结束后风暴自动消失
        for (var i = 0; i < 120; i++)
            world.Update(0.1f);
        t.Equal(0, world.WeatherStorms.Count, "持续时间结束后天气风暴自动消失");
    }
}
