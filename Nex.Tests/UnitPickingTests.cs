#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class UnitPickingTests
{
    public static void Run(TestRunner t)
    {
        const int owner = Scenario.PlayerOwner;
        var frame = new UnitPickFrame();
        var world = new GameWorld(100, 100);
        world.Fog.FullVisibility = true;
        var soldier = world.Spawn("gi", owner, 20.5f, 20.5f, 1);
        var hull = world.Spawn("gtnk", owner, 22.5f, 20.5f, 2);
        var plane = world.Spawn("orca", owner, 25.5f, 21.5f, 2);
        var sub = world.Spawn("sub", owner, 25.5f, 24.5f, 2);
        var hit = new HashSet<Unit>();
        Unit? At(float x, float y, int pad = 0) => frame.Pick(world, owner, x, y, pad);
        bool In(Unit u, int x, int y, int r, int b)
        {
            hit.Clear();
            frame.Collect(world, owner, owner, hit, x, y, r, b);
            return hit.Contains(u);
        }

        byte[] indexed =
        [
            0, 0,12, 0, 0,
            0, 4, 5, 0, 0,
            0, 3, 5,12,12,
           12,12,12,12, 0
        ];
        var colors = new byte[5 * 4 * 4];
        for (int j = 0; j < indexed.Length; ++j) if (indexed[j] != 0) colors[4 * j + 3] = 255;
        var shadow = new PixelCoverage(5, 4, colors);
        shadow.ExcludeFootShadow(indexed, 5, 0, 0, -1);
        t.Check(shadow.Hit(4, 2) && shadow.Hit(0, 3), "禁用脚影过滤保留原始覆盖");
        shadow.ExcludeFootShadow(indexed, 5, 0, 0, 12);
        t.Check(!shadow.Hit(0, 3) && !shadow.Hit(4, 2) && shadow.Hit(2, 0) && shadow.Hit(2, 2),
            "脚影按底行连通分量排除，保留同色部件与靴子");
        t.Check(indexed[15] == 12 && colors[63] == 255, "选区不改动原始 SHP 或渲染像素");
        var shadowRule = new UnitPickRules(3).Apply(UnitRules.ParseSections("[UnitPicking]\nFootShadowIndex=-1"));
        t.Check(shadowRule.FootShadowIndex == -1 && shadowRule.EdgePixels == 3, "脚影规则覆盖不重置容差");
        UnitArtRules.LoadFromIni("[HvaUnitsPerVoxel]\nProbe=12\nbad=0");
        t.Check(UnitArtRules.HvaUnitsFor("PROBE.vxl") == 12 && UnitArtRules.HvaUnitsFor("bad.vxl") == null,
            "动画比例按素材基名匹配，无效值回到自动判定");
        UnitArtRules.LoadFromIni("[InfantryFrames]\nEmptyFireUsesReady=no");
        t.Check(!UnitArtRules.EmptyFireUsesReady, "可按原始素材保留全透明的开火帧");
        UnitArtRules.LoadFromIni("[InfantryFrames]\nEmptyFireUsesReady=bad");
        t.Check(!UnitArtRules.EmptyFireUsesReady, "无效开火回退配置保留上层值");
        UnitArtRules.ResetPresentationOverrides();
        t.Check(UnitArtRules.EmptyFireUsesReady, "换局时缺失的开火帧默认沿用同朝向站姿");
        t.Check(UnitArtRules.HvaUnitsFor("probe") == null, "重新加载清除上一局的动画单位");

        // 相邻两个朝向。第二个单元有一个躯干像素和一个水线附近的像素。
        var rgba = new byte[8 * 4 * 4];
        void Mark(int x, int y, byte a = 255) => rgba[(y * 8 + x) * 4 + 3] = a;
        Mark(0, 0);
        Mark(5, 1);
        Mark(6, 3);
        Mark(7, 3, 12);
        var atlas = new PixelCoverage(8, 4, rgba);
        frame.Begin(world);
        frame.Sprite(soldier, atlas, 100, 30, 8, 8, 4, 0, 4, 4);
        t.Check(At(102, 32) == soldier && At(103, 33) == soldier, "步兵帧应按当前朝向和缩放命中");
        t.Check(At(100, 30) == null && At(106, 36) == null && At(108, 38) == null,
            "相邻朝向、透明像素和开区间外不命中");
        t.Check(!In(soldier, 97, 25, 101, 37) && In(soldier, 100, 29, 102, 32), "框选排除透明补边，包含可见边缘");
        t.Check(At(101, 32) == null && At(101, 32, 1) == soldier && At(101, 31, 1) == null,
            "点击容差依屏幕距离计算");
        frame.Sprite(plane, atlas, 99, 30, 8, 8, 4, 0, 4, 4);
        t.Check(At(102, 32) == plane && At(103, 32, 2) == soldier, "重叠时前景优先，容差不挤占实际像素");
        t.Check(At(104, 120) == null && !In(plane, 95, 80, 113, 149), "飞机投影的地面位置不可选");
        frame.Begin(world);
        frame.Sprite(soldier, atlas, 100, 30, 8, 4, 4, 0, 4, 2);
        t.Check(At(102, 32) == soldier && At(104, 36) == null, "涉水只命中水线以上实际提交的图块");
        frame.Begin(world);
        frame.Sprite(soldier, atlas, 100, 30, 8, 8, 4, 0, 4, 4, MathF.PI / 2, 100, 30);
        t.Check(At(97, 32) == soldier && At(102, 32) == null, "旋转步兵按同一枢轴取样");
        frame.Mesh(soldier, [50, 20, 60, 20, 50, 30], [0, 1, 2], 3);
        t.Check(At(51, 21) == soldier && At(59, 29) == null, "卷起的步兵只选可见三角面");
        frame.Begin(world);
        frame.Sprite(plane, atlas, 40, 20, 8, 8, 4, 0, 4, 4, shear: 8);
        t.Check(At(48, 22) == plane && At(42, 22) == null, "倾侧精灵的顶部剪切");
        frame.Sprite(sub, atlas, 100, 150, 8, 8, 4, 0, 4, 4, flip: true);
        t.Check(At(102, 155) == sub && At(102, 152) == null, "翻转精灵按绘制方向拾取");

        // 前景只遮住实际重叠的像素，且不能影响同帧稍后绘制的单位。
        var opaque = new PixelCoverage(1, 1, [255, 255, 255, 255]);
        frame.Begin(world);
        frame.Occlude(soldier, [new Vector4(20, 20, 3, 4)]);
        frame.Sprite(soldier, opaque, 20, 20, 4, 4);
        t.Check(At(21, 21, 1) == null && At(22, 21, 1) == null && !In(soldier, 20, 20, 22, 23) &&
                At(23, 21) == soldier && In(soldier, 20, 20, 23, 23), "悬崖裁切同步点选、容差和框选");
        var station = new Structure(51, BuildingCatalog.PowerPlant, owner, 48, 93, 2, 2, 600);
        var bank = new Vector4[] { new(23, 20, 2, 4), new(25, 22, 1, 2) };
        frame.Occlude(station,bank);
        bank[0] = default;
        t.Check(frame.TerrainSpans(station)[0]==new Vector4(23,20,2,4) &&
            frame.TerrainHidden(station,23.5f,21.5f) && !frame.TerrainHidden(station,25.5f,21.5f) &&
            !frame.TerrainHidden(station,24.5f,24f) && At(23,21)==soldier,
            "地基和楼体复用同一份裁切快照，地形遮挡不影响相邻单位");
        frame.CoverSprite(new(23, 20, 24, 24), opaque);
        t.Check(At(23, 21) == null && !In(soldier, 10, 10, 30, 30), "前景树干遮住最后可见的步兵边缘");
        frame.Sprite(plane, opaque, 20, 20, 4, 4);
        t.Check(At(23, 21) == plane, "高空单位不受之前提交的树冠影响");
        frame.Begin(world);
        frame.Sprite(soldier, opaque, 20, 20, 4, 4);
        t.Check(frame.TerrainSpans(station).IsEmpty,"相机换帧后不沿用上帧的建筑遮挡");
        frame.CoverMapProp(new(20, 20, 24, 24), [0, 0, 0, 255, 0, 0, 0, 0], 2, 1);
        t.Check(At(20, 22) == null && At(22, 22) == soldier && !In(soldier, 20, 20, 21, 23),
            "城市建筑不透明部分挡住后排，透明窗口仍能命中，上一帧裁切已清空");
        frame.Begin(world);
        frame.Sprite(sub, opaque, 40, 20, 4, 4);
        frame.Sprite(hull, opaque, 42, 20, 4, 4);
        frame.FinishUnderwater(0);
        t.Check(At(43, 20) == sub && At(44, 20) == hull && !In(hull, 42, 20, 43, 23),
            "水下模板先写入的艇身优先，框选不能穿透重叠区");
        frame.Sprite(plane, opaque, 42, 20, 4, 4);
        t.Check(At(43, 20) == plane, "水下命中顺序不影响后续空中单位");

        // 雾区、运输和世界切换都可能发生在显示帧和下一次输入之间。
        var foe = world.Spawn("cons", owner + 1, 88.5f, 88.5f, 1);
        frame.Begin(world);
        world.Fog.Recompute(world, owner);
        frame.Sprite(soldier, atlas, 40, 20, 8, 8, 4, 0, 4, 4);
        frame.Sprite(foe, atlas, 40, 20, 8, 8, 4, 0, 4, 4);
        t.Check(At(42, 22) == foe && !In(foe, 35, 17, 55, 31), "敌方可点选但不能加入我方框选");
        world.Fog.FullVisibility = false;
        world.Fog.Recompute(world, owner);
        t.Check(At(42, 22) == soldier, "失去视野的前景单位不会挡住下层单位");
        soldier.EnterTransport(hull);
        t.Check(At(42, 22) == null && !In(soldier, 35, 17, 55, 31), "登车后立即排除旧位置");

        // 两个分离的体素、中间的透明空隙与单独变换的炮管。
        var limb = new VxlLimb("pick", 1, [0, 0, 0, 5, 1, 1], 4, 5, 1, 1);
        limb.SetVoxel(0, 0, 0, 9, 0);
        limb.SetVoxel(4, 0, 0, 9, 0);
        var vox = new VoxelSurface(limb, Palette.Load(new byte[768]), null, 1);
        frame.Begin(world);
        frame.Occlude(hull, [new Vector4(0, 0, 200, 200)]);
        frame.Solid(hull, vox, Matrix4x4.CreateTranslation(80, 20, 0));
        t.Check(!In(hull, 0, 0, 199, 199), "全包围框选不会穿透山体选中体素车辆");
        foreach (float zoom in new[] { .5f, 1f, 1.7f, 4f })
        foreach (int height in new[] { 0, 1, 2, 3, 4, 8 })
        {
            frame.Begin(world);
            int y = 620 - (int)(15 * height * zoom);
            Matrix4x4 Pose(int x, int row) =>
                Matrix4x4.CreateScale(6 * zoom) * Matrix4x4.CreateTranslation(x, row, 0);
            frame.Solid(hull, vox, Pose(80, y));
            frame.Solid(hull, vox, Pose(220, y - 30));
            frame.Solid(sub, vox, Pose(350, y + 48));
            frame.Solid(plane, vox, Pose(490, y - 95));
            var sample = $"缩放 {zoom} 高度 {height}";
            t.Check(frame.TryAnchor(hull,out var body) && body.X<140 &&
                frame.TryAnchor(sub,out var dive) && Math.Abs(dive.Y-body.Y-48)<.01f &&
                frame.TryAnchor(plane,out var air) && Math.Abs(air.Y-body.Y+95)<.01f,
                sample+" 行动线取本帧主体，跟随潜深和飞行高度，忽略独立炮管");
            t.Check(At(80, y) == hull && At(220, y - 30) == hull && At(350, y + 48) == sub &&
                At(490, y - 95) == plane, sample + " 各层模型和独立武器命中");
            t.Check(At(80 + 12 * zoom, y) == null && !In(hull, 79 + (int)(12 * zoom), y - 1,
                81 + (int)(12 * zoom), y + 1), sample + " 透明体素间隙不能命中");
            t.Check(In(hull, 217, y - 35, 222, y - 29) && In(sub, 350, y + 48, 351, y + 52) &&
                In(plane, 487, y - 101, 490, y - 95), sample + " 局部框选同样跟随");
            t.Check(!In(sub, 340, y - 6, 375, y + 6) && !In(plane, 485, y - 5, 531, y + 7),
                sample + " 旧水面位置和飞机影子不命中");
            if (height > 0) t.Check(!In(hull, 79, 619, 83, 621), sample + " 旧地面框选失效");
        }
        var changed = new UnitPickRules().Apply(UnitRules.ParseSections("[UnitPicking]\nEdgePixels=3"));
        t.Check(At(80, 154, changed.EdgePixels) == hull && At(80, 154) == null, "INI 容差实际影响边缘拾取");
        t.Equal(4, changed.Apply(UnitRules.ParseSections("[UnitPicking]\nEdgePixels=9")).EdgePixels, "容差上限");
        t.Equal(0, changed.Apply(UnitRules.ParseSections("[UnitPicking]\nEdgePixels=-2")).EdgePixels, "容差下限");
        t.Equal(3, changed.Apply(UnitRules.ParseSections("[UnitPicking]\nEdgePixels=x")).EdgePixels, "无效覆盖保留上层");
        t.Check(frame.Pick(new GameWorld(100, 100), owner, 80, 140, 0) == null, "换局时不得复用旧单位");
        hull.TakeDamage(1_000_000);
        t.Check(At(80, 140) == null && !In(hull, 10, 10, 900, 800), "绘制后阵亡应立即失去目标");
        frame.Begin(world);
        t.Check(At(490, 45) == null && !In(plane, 0, 0, 900, 800), "新帧清空旧朝向和选取数据");
    }
}
#endif
