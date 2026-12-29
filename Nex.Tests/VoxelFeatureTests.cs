using System;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

/// <summary>
/// 原版 VXL 能力的纯数据部分：art.ini 的 Image 映射、炮口长度登记，
/// 以及 HVA 的 3×4 变换矩阵是否保留了旋转。
/// </summary>
internal static class VoxelFeatureTests
{
    public static void Run(TestRunner t)
    {
        ArtDefaults(t);
        ArtOverrides(t);
        CarrierDeckPadsFromArt(t);
        MuzzleRegistry(t);
        HvaTransformMath(t);
    }

    /// <summary>内置美术表要和当前引擎硬编码的模型文件一一对应。</summary>
    private static void ArtDefaults(TestRunner t)
    {
        UnitArtRules.Reset();

        t.Equal("cmin", UnitArtRules.ImageFor("harv"), "矿车的 art Image 是 cmin");
        t.Equal("cmin.vxl", UnitArtRules.VoxelNameFor("harv"), "矿车车体实际读 cmin.vxl");
        t.Equal("cmin.hva", UnitArtRules.HvaNameFor("harv"), "HVA 跟模型基名同名，而不是逻辑类型名");

        t.Equal("gtnk.vxl", UnitArtRules.VoxelNameFor("gtnk"), "灰熊车体 gtnk.vxl");
        t.Equal("gtnktur.vxl", UnitArtRules.TurretVoxelNameFor("gtnk"), "灰熊炮塔 gtnktur.vxl");
        t.Equal("gtnkbarl.vxl", UnitArtRules.BarrelVoxelNameFor("gtnk"), "灰熊炮管 gtnkbarl.vxl");

        t.Check(UnitArtRules.HasTurret("gtnk"), "灰熊有独立炮塔");
        t.Check(UnitArtRules.HasBarrel("gtnk"), "灰熊有独立炮管");
        t.Check(UnitArtRules.HasTurret("fv"), "多功能步兵车有炮塔");
        t.Check(!UnitArtRules.HasBarrel("fv"), "多功能步兵车没有单列炮管体素");
        t.Check(UnitArtRules.HasTurret("mtnk"), "天启有独立炮塔");
        t.Check(UnitArtRules.HasBarrel("mtnk"), "天启有独立炮管");
        t.Check(UnitArtRules.HasTurret("htnk"), "犀牛有独立炮塔");
        t.Check(UnitArtRules.HasTurret("ttnk"), "磁能有独立炮塔");
        t.Check(!UnitArtRules.HasTurret("harv"), "矿车没有炮塔");
        t.Check(!UnitArtRules.HasBarrel("harv"), "矿车没有炮管");

        t.Equal("unknown", UnitArtRules.ImageFor("unknown"), "未登记类型退回类型名");
        t.Check(!UnitArtRules.HasTurret("unknown"), "未登记类型默认没有炮塔");
    }

    /// <summary>art.ini 覆盖：Image 改名、Turret/Barrel/Remapable 开关都能生效。</summary>
    /// <summary>
    /// 航母甲板机位写在 art 段里（DeckPad0/1/2=前进,横向），方便手动微调；
    /// 只写其中一项时，其余位置保持内置默认值。
    /// </summary>
    private static void CarrierDeckPadsFromArt(TestRunner t)
    {
        UnitArtRules.Reset();

        var defaults = UnitArtRules.DeckPadsFor("carrier");
        t.Equal(3, defaults.Length, "默认就是三个甲板机位");

        const string art = """
            [CARRIER]
            DeckPad1=0.5,0.25
            """;

        UnitArtRules.LoadFromIni(art);

        var pads = UnitArtRules.DeckPadsFor("carrier");
        t.Equal(3, pads.Length, "只写一个机位时仍然保留三个");
        t.Check(MathF.Abs(pads[1].Forward - 0.5f) < 0.001f, "DeckPad1 的前进量被覆盖");
        t.Check(MathF.Abs(pads[1].Lateral - 0.25f) < 0.001f, "DeckPad1 的横向量被覆盖");
        t.Check(MathF.Abs(pads[0].Forward - defaults[0].Forward) < 0.001f, "没写的 DeckPad0 保持默认");

        // 第三个值是甲板高度；省略时用默认高度
        t.Check(MathF.Abs(pads[1].Height - defaults[1].Height) < 0.001f, "省略高度时用默认甲板高度");

        UnitArtRules.Reset();
        UnitArtRules.LoadFromIni("[CARRIER]\nDeckPad0=0.8,0.1,1.2\n");
        t.Check(MathF.Abs(UnitArtRules.DeckPadsFor("carrier")[0].Height - 1.2f) < 0.001f, "第三个值是甲板高度");

        UnitArtRules.Reset();
    }

    private static void ArtOverrides(TestRunner t)
    {
        UnitArtRules.Reset();

#if NEX_BETA
        const string harvesterSection = "CMIN";
#else
        const string harvesterSection = "HARV";
#endif
        const string art = $"""
            [GTNK]
            Image=MYTANK
            Turret=no
            Barrel=no
            Remapable=no

            [{harvesterSection}]
            Image=CARV
            ; 行内注释也要被裁掉
            Voxel=yes
            """;

        UnitArtRules.LoadFromIni(art);

        t.Equal("mytank", UnitArtRules.ImageFor("gtnk"), "Image= 覆盖了灰熊的模型基名");
        t.Equal("mytank.vxl", UnitArtRules.VoxelNameFor("gtnk"), "模型文件名跟着 Image 走");
        t.Check(!UnitArtRules.HasTurret("gtnk"), "Turret=no 关掉了独立炮塔");
        t.Check(!UnitArtRules.HasBarrel("gtnk"), "Barrel=no 关掉了独立炮管");
        t.Check(!UnitArtRules.Remapable("gtnk"), "Remapable=no 关掉了阵营色重映射");

        t.Equal("carv", UnitArtRules.ImageFor("harv"), "矿车也可以改成别的模型");

        UnitArtRules.Reset();
        t.Equal("gtnk", UnitArtRules.ImageFor("gtnk"), "Reset 恢复内置美术表");
        t.Check(UnitArtRules.HasTurret("gtnk"), "Reset 恢复灰熊炮塔");
    }

    /// <summary>炮口长度登记：没登记返回 0，登记后按格返回。</summary>
    private static void MuzzleRegistry(TestRunner t)
    {
        t.EqualFloat(0f, UnitCatalog.MuzzleLengthFor("muzzle-test"), "未登记的炮口长度为 0");

        UnitCatalog.RegisterMuzzleLength("muzzle-test", 0.35f);
        t.EqualFloat(0.35f, UnitCatalog.MuzzleLengthFor("muzzle-test"), "登记后返回 0.35 格");

        // 非法值不应该覆盖已有登记
        UnitCatalog.RegisterMuzzleLength("muzzle-test", 0f);
        t.EqualFloat(0.35f, UnitCatalog.MuzzleLengthFor("muzzle-test"), "非正值登记被忽略");
        UnitCatalog.RegisterMuzzleLength("muzzle-test", -1f);
        t.EqualFloat(0.35f, UnitCatalog.MuzzleLengthFor("muzzle-test"), "负值登记被忽略");
    }

    /// <summary>HVA 不是只有平移：3×4 矩阵里的旋转必须能算出来，且单位矩阵能被识别。</summary>
    private static void HvaTransformMath(TestRunner t)
    {
        var identity = HvaTransform.Identity;
        t.Check(identity.IsIdentity, "单位矩阵被识别为恒等变换");
        t.EqualFloat(5f, identity.Apply(5f, 6f, 7f).X, "恒等变换保持 X");
        t.EqualFloat(7f, identity.Apply(5f, 6f, 7f).Z, "恒等变换保持 Z");

        var translation = HvaTransform.Translation(1f, 2f, 3f);
        t.Check(translation.IsIdentityLinear, "纯平移的线性部分仍是单位矩阵");
        t.Check(!translation.IsIdentity, "纯平移不是恒等变换");
        t.EqualFloat(1f, translation.Apply(0f, 0f, 0f).X, "平移量 X");
        t.EqualFloat(2f, translation.Apply(0f, 0f, 0f).Y, "平移量 Y");
        t.EqualFloat(3f, translation.Apply(0f, 0f, 0f).Z, "平移量 Z");

        // 绕 Z 轴 90 度：行优先 (0,-1,0, 1,0,0, 0,0,1)
        var rotate = new HvaTransform(0f, -1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f, 1f, 0f);
        t.Check(!rotate.IsIdentityLinear, "带旋转的矩阵不再走快速平移路径");
        var rotated = rotate.Apply(1f, 0f, 0f);
        t.EqualFloat(0f, rotated.X, "旋转 90 度后 X 分量归零");
        t.EqualFloat(1f, rotated.Y, "原 +x 方向转到 +y");
    }
}
