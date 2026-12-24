using System.Numerics;
using Nex.Engine;

namespace Nex.Tests;

internal static class UnitLightTests
{
    public static void Run(TestRunner t)
    {
        var field = new LightField();
        var rig = new UnitLighting();
        field.Begin((1,1,1));
        field.Add(3.9f, 3.9f, 2, 1, 1, .45f, .1f);
        rig.Begin(field, 1, .6f);
        var lit = rig.Sample(4.1f, 4.1f, 0);
        t.Check(lit.Radiance.X > lit.Radiance.Y && lit.Radiance.Y > lit.Radiance.Z, "跨桶采样保留火焰色");
        t.Check(lit.LocalDirection.X < 0 && lit.LocalDirection.Y < 0, "光向指回火点");
        t.Check(rig.Sample(5.8f, 3.9f, 0).Radiance.X < lit.Radiance.X, "半径边缘衰减");
        t.Check(rig.Sample(7, 3.9f, 0).Radiance == Vector3.Zero, "光照半径外不受光");
        t.Check(rig.Sample(4, 4, 3).Radiance == Vector3.Zero, "高空飞机不受地面小火点影响");
        t.EqualFloat(.6f, lit.Direct, "阴天降低直射");
        t.Check(lit.Sun == SceneLight.UnitSun, "单位朝向场景光源");
        rig.Begin(field, 0, 1);
        var fire = rig.Sample(4.1f, 4.1f, 0);
        t.Check(fire.Direct == 0 && fire.Radiance == lit.Radiance, "夜间保留局部火光");
        t.Check(fire.Sun == lit.Sun, "昼夜变化不改变建筑与单位的相对光向");
        field.Begin((.4f,.4f,.6f));
        rig.Begin(field, 0, 1);
        var night = rig.Sample(4,4,0);
        t.Check(night.Direct == 0 && night.Radiance == Vector3.Zero, "夜间无残留直射和上一帧火光");
    }
}

