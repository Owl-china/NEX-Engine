#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 风对飞行单位的作用：风向与飞行方向垂直时完全不受影响；不垂直才分顺风与逆风，
/// 夹角越小效果越强——顺风最多 200%，逆风最多 20%，倍率再按天气强度缩放。
/// </summary>
internal static class WindTests
{
    public static void Run(TestRunner t)
    {
        DirectionVectors(t);
        FactorByAngle(t);
        StrengthByWeather(t);
        WorldWindDirectionClamp(t);
        AircraftSpeedFollowsWind(t);
        GroundUnitsIgnoreWind(t);
    }

    /// <summary>8 向罗盘换成屏幕单位向量：0=上，2=右，4=下，6=左。</summary>
    private static void DirectionVectors(TestRunner t)
    {
        var (upX, upY) = WindForces.Direction(0);
        t.EqualFloat(0f, upX, "风向上的 X 分量");
        t.EqualFloat(-1f, upY, "风向上的 Y 分量（屏幕 Y 向下）");

        var (rightX, rightY) = WindForces.Direction(2);
        t.EqualFloat(1f, rightX, "风向右的 X 分量");
        t.EqualFloat(0f, rightY, "风向右的 Y 分量");

        var (downX, downY) = WindForces.Direction(4);
        t.EqualFloat(0f, downX, "风向下的 X 分量");
        t.EqualFloat(1f, downY, "风向下的 Y 分量");

        var (leftX, leftY) = WindForces.Direction(6);
        t.EqualFloat(-1f, leftX, "风向左的 X 分量");
        t.EqualFloat(0f, leftY, "风向左的 Y 分量");

        // 斜向：右上 = 45 度，X 与 Y 分量大小相等
        var (neX, neY) = WindForces.Direction(1);
        t.Check(neX > 0.7f && neX < 0.71f && neY < -0.7f && neY > -0.71f, "风向右上是 45 度斜向");

        t.Equal(2, WindForces.Normalize(10), "风向 10 折回 2");
        t.Equal(7, WindForces.Normalize(-1), "风向 -1 折回 7");
    }

    /// <summary>夹角 → 倍率：0 度 200%、90 度 100%、180 度 20%，两侧线性过渡。</summary>
    private static void FactorByAngle(TestRunner t)
    {
        const int wind = 2; // 风往右

        t.EqualFloat(WindForces.TailwindSpeedFactor, WindForces.SpeedFactor(0f, wind, 1f), "顺风满力 200%");
        t.EqualFloat(1f, WindForces.SpeedFactor(MathF.PI / 2f, wind, 1f), "垂直风向不受影响");
        t.EqualFloat(1f, WindForces.SpeedFactor(-MathF.PI / 2f, wind, 1f), "另一侧垂直风向同样不受影响");
        t.EqualFloat(WindForces.HeadwindSpeedFactor, WindForces.SpeedFactor(MathF.PI, wind, 1f), "逆风满力 20%");

        t.EqualFloat(1.5f, WindForces.SpeedFactor(MathF.PI / 4f, wind, 1f), "顺风 45 度约 150%");
        t.EqualFloat(0.6f, WindForces.SpeedFactor(MathF.PI * 0.75f, wind, 1f), "逆风 135 度约 60%");

        // 夹角越大倍率越低，且始终落在 20%~200% 之间
        var previous = WindForces.SpeedFactor(0f, wind, 1f);
        var monotonic = true;
        for (var degree = 5; degree <= 180; degree += 5)
        {
            var factor = WindForces.SpeedFactor(degree * MathF.PI / 180f, wind, 1f);
            if (factor > previous + 1e-4f || factor < 0.2f - 1e-4f || factor > 2f + 1e-4f)
                monotonic = false;

            previous = factor;
        }

        t.Check(monotonic, "夹角越大倍率单调下降且不越界");

        // 没风时任何夹角都是 1 倍
        t.EqualFloat(1f, WindForces.SpeedFactor(0f, wind, 0f), "无风不加速");
        t.EqualFloat(1f, WindForces.SpeedFactor(MathF.PI, wind, 0f), "无风不减速");

        // 半强度：加速与减速都只走一半
        t.EqualFloat(1.5f, WindForces.SpeedFactor(0f, wind, 0.5f), "半强度顺风只加一半");
        t.EqualFloat(0.6f, WindForces.SpeedFactor(MathF.PI, wind, 0.5f), "半强度逆风只减一半");

        // 风向与飞行方向互换不影响结论：风往左时向右飞就是逆风
        t.EqualFloat(WindForces.HeadwindSpeedFactor, WindForces.SpeedFactor(0f, 6, 1f), "风往左、向右飞是逆风");
        t.EqualFloat(WindForces.TailwindSpeedFactor, WindForces.SpeedFactor(0f, 2, 1f), "风往右、向右飞是顺风");
    }

    /// <summary>只有刮风类天气有风，暴风雨 / 沙尘暴 / 暴风雪按各自系数放大。</summary>
    private static void StrengthByWeather(TestRunner t)
    {
        t.EqualFloat(0.6f, WindForces.Strength(WeatherType.Wind, 0.6f), "刮风按强度给风");
        t.EqualFloat(1f, WindForces.Strength(WeatherType.Storm, 1f), "暴风雨封顶 1");
        t.EqualFloat(0.6f, WindForces.Strength(WeatherType.Storm, 0.5f), "暴风雨比刮风更强");
        t.EqualFloat(0.675f, WindForces.Strength(WeatherType.Sandstorm, 0.5f), "沙尘暴风力最猛");
        t.EqualFloat(0.5f, WindForces.Strength(WeatherType.Blizzard, 0.4f), "暴风雪风力放大后封顶");
        t.EqualFloat(0f, WindForces.Strength(WeatherType.Rain, 1f), "下雨不刮风");
        t.EqualFloat(0f, WindForces.Strength(WeatherType.Heat, 1f), "极热没有风");
        t.EqualFloat(0f, WindForces.Strength(WeatherType.Clear, 1f), "晴天没有风");
    }

    /// <summary>世界层的风向：默认向左，任意整数都能折回 0~7，并同步给表现层。</summary>
    private static void WorldWindDirectionClamp(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        t.Equal(6, world.WindDirection, "默认风向向左");

        world.WindDirection = 9;
        t.Equal(1, world.WindDirection, "越界风向折回 1");
        world.WindDirection = -1;
        t.Equal(7, world.WindDirection, "负风向折回 7");
    }

    /// <summary>
    /// 同一个机场起飞、同一时间窗内向右直飞：顺风最远、逆风最近，
    /// 风向与航向垂直时和不刮风的距离完全一致。
    /// </summary>
    private static void AircraftSpeedFollowsWind(TestRunner t)
    {
        var calm = FlyRight(t, WeatherType.Clear, 0f, 2, out var calmSpeed);
        var tailwind = FlyRight(t, WeatherType.Wind, 1f, 2, out var tailSpeed);
        var crosswind = FlyRight(t, WeatherType.Wind, 1f, 0, out var crossSpeed);
        var headwind = FlyRight(t, WeatherType.Wind, 1f, 6, out var headSpeed);

        t.EqualFloat(calmSpeed, crossSpeed, "垂直风向时速度与无风一致");
        t.EqualFloat(calm, crosswind, "垂直风向时飞行距离与无风一致");
        t.Check(tailSpeed > calmSpeed * 1.9f, "顺风速度接近 200%");
        t.Check(headSpeed < calmSpeed * 0.3f, "逆风速度接近 20%");
        t.Check(tailwind > calm * 1.7f, "顺风飞得更远");
        t.Check(headwind < calm * 0.4f, "逆风飞得更近");
    }

    /// <summary>地面单位不吃风：同一段直行距离与无风时一致。</summary>
    private static void GroundUnitsIgnoreWind(TestRunner t)
    {
        float DriveRight(WeatherType type, float intensity, int windDirection)
        {
            var world = new GameWorld(48, 24);
            var tank = world.Spawn(ProductCatalog.GrizzlyType, Scenario.PlayerOwner, 6.5f, 12.5f, 4f);
            var startX = tank.X;
            var baseSpeed = tank.Speed;

            world.SetWeather(type, intensity);
            world.Weather.SnapToTarget();
            world.WindDirection = windDirection;

            world.OrderMove(tank, 40.5f, 12.5f);
            for (var i = 0; i < 40; i++)
                world.Update(0.05f);

            t.Equal(baseSpeed, tank.Speed, "地面单位速度不受风影响");
            return tank.X - startX;
        }

        var calm = DriveRight(WeatherType.Clear, 0f, 2);
        var tailwind = DriveRight(WeatherType.Wind, 1f, 2);
        var headwind = DriveRight(WeatherType.Wind, 1f, 6);
        t.EqualFloat(calm, tailwind, "顺风不改变坦克行程");
        t.EqualFloat(calm, headwind, "逆风不改变坦克行程");
    }

    /// <summary>
    /// 让一架入侵者战机在指定风向下向右直飞一段时间，返回它沿 X 前进的距离。
    /// 机头先摆正到正右方，飞行过程不需要转弯，位移只由速度决定。
    /// </summary>
    private static float FlyRight(TestRunner t, WeatherType type, float intensity, int windDirection,
        out float speed)
    {
        var world = new GameWorld(128, 48);
        var plane = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, 12.5f, 24.5f, 4f);

        world.SetWeather(type, intensity);
        world.Weather.SnapToTarget();
        world.WindDirection = windDirection;

        plane.TakeOff();
        for (var i = 0; i < 20; i++)
            world.Update(0.05f);

        t.Check(plane.IsAirborne, "飞机已经离地");

        plane.SetBodyAngle(0f);
        // 目标点按当前位置往正右方延伸：航向与目标方位都是 0 度，整段飞行不需要转弯
        world.OrderMove(plane, plane.X + 100f, plane.Y);
        var startX = plane.X;
        for (var i = 0; i < 30; i++)
            world.Update(0.05f);

        speed = plane.Speed;
        return plane.X - startX;
    }
}
#endif
