#if NEX_BETA
using System;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine;

namespace Nex.Tests;

internal static class VehicleShadowTests
{
    private static readonly Vector2 Position = new(10.5f, 10.5f), Feet = new(230.5f, 151.75f);
    private static readonly Vector2 Size = new(96, 64), Pivot = new(51, 29);

    public static void Run(TestRunner t)
    {
        var rules = new CliffTerrainRules();
        t.Check(rules.ConformVehicleShadows && rules.VehicleShadowContact == .75f, "接地影默认随车身与地表");
        rules = rules.Apply(UnitRules.ParseSections("[CliffTerrain]\nConformVehicleShadows=no\nVehicleShadowContact=.2"));
        t.Check(!rules.ConformVehicleShadows && rules.VehicleShadowContact == .2f, "允许覆盖接地影开关和比例");
        float Read(string v) => rules.Apply(UnitRules.ParseSections("[CliffTerrain]\nVehicleShadowContact=" + v)).VehicleShadowContact;
        t.Check(Read("2") == 1 && Read("-1") == 0 && Read("NaN") == .2f && Read("inf") == .2f, "贴合比例仅接受有限数并限幅");

        var ground = new WeatherLabSlope(0, 0, 0, 0);
        var high = new WeatherLabSlope(4, 4, 4, 4);
        var patch = new VehicleShadowPatch((_, _) => high);
        t.Check(!patch.Prepare(Position, Size, Pivot, 30), "高台内部仍用平面贴图");
        patch = new VehicleShadowPatch((x, _) => x == 10 ? null : ground);
        t.Check(!patch.Prepare(Position, Size, Pivot, 30), "没有合法中心地面时回退");
        patch = new VehicleShadowPatch((x, y) => (x, y) switch
        {
            (10, 10) => high,
            (10, 9) or (9, 10) => ground,
            (11, 10) => new(4, 4, 4, 3),
            (9, 11) => high,
            _ => null
        });
        bool Draw(VehicleShadowPatch p) => p.Prepare(Position, Size, Pivot, 30) &&
            p.Project(Feet, 30, Size, Pivot, Matrix4x4.Identity, 0, .75f);
        t.Check(Draw(patch) && patch.Corners.Length == 4, "崖脚、单端不接的边、岩石和孤立对角均不接收崖顶影子");

        // 仅有四条完整共边。横跨两个标高，不能按整格标高排除连续坡口。
        patch = new VehicleShadowPatch((x, y) => (x, y) switch
        {
            (10, 10) or (10, 9) or (10, 11) => new(0, 1, 1, 0),
            (9, 10) => ground,
            (11, 10) => new(1, 1, 1, 1),
            _ => null
        });
        t.Check(Draw(patch) && patch.Corners.Length == 20, "坡口连续的四边保留");
        t.Check(Draw(patch) && patch.Corners.Length == 20, "复用缓存时清除上辆车的访问状态");
        t.Check(patch.Prepare(Position, Size, Pivot, 30) && !patch.Project(Feet, 30, Size, Pivot, default, 0, 1)
            && patch.Corners.IsEmpty, "奇异姿态不能带出上一辆车的影子");

        for (int type = 0; type <= 18; type++)
        {
            var slope = WeatherLabSlope.FromRamp(2, type);
            var surface = new VehicleShadowPatch((x, y) => (x, y) == (10, 10) ? slope : null);
            foreach (float zoom in new[] { .55f, 1f, 3.25f })
            foreach (float contact in new[] { 0f, .75f, 1f })
            {
                float sign = (type & 1) == 0 ? -1 : 1;
                var body = VehiclePose.Rotation(type * .7f, .23f * sign, -.18f * sign);
                var pose = Matrix4x4.Transpose(Matrix4x4.CreateRotationZ(type * .68f)) * body * Matrix4x4.CreateScale(zoom);
                bool ok = surface.Prepare(Position, Size, Pivot, 30) && surface.Project(Feet, 30 * zoom, Size, Pivot, pose, 0, contact);
                t.Check(ok && CheckCorners(surface.Corners, slope, pose, zoom, contact), $"接地投影 坡型 {type} 缩放 {zoom} 贴合 {contact}");
            }
        }
    }

    // 从 UV 反算车底点，独立通过模型的正向投影验证位置，捕获重复朝向、抬高两次和侧倾反向。
    private static bool CheckCorners(ReadOnlySpan<Vector4> corners, WeatherLabSlope slope, Matrix4x4 pose,
        float zoom, float contact)
    {
        if (2 + slope.Top <= slope.Bottom) return corners.IsEmpty;
        if (corners.Length != 4) return false;
        var projection = VoxelSurface.Projection(Feet.X, Feet.Y, 0, 1);
        for (int i = 0; i < 4; i++)
        {
            float x = i is 1 or 2 ? 1 : 0, y = i >= 2 ? 1 : 0;
            var v = corners[i];
            var texel = new Vector2(v.Z, v.W) * Size - Pivot;
            var support = new Vector3(texel.Y + texel.X * .5f, texel.Y - texel.X * .5f, 0);
            var p = Vector3.Transform(support, pose * projection);
            float terrain = Feet.Y + (x + y - 1 + slope.Height(.5f, .5f) - slope.Height(x, y)) * 15 * zoom;
            if (!(MathF.Abs(v.X - p.X) < .001f && MathF.Abs(v.X - (Feet.X + (x - y) * 30 * zoom)) < .001f &&
                  MathF.Abs(v.Y - float.Lerp(terrain, p.Y, contact)) < .001f)) return false;
        }
        return true;
    }
}
#endif
