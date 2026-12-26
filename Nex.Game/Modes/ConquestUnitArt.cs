using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 征服模式的单位美术：盟军的 GI / 灰熊 / 光棱，苏军的动员兵 / 犀牛 / V3，
/// 直接取原版 SHP 与 VXL 素材，按阵营换成蓝 / 红两套色带。
/// 素材缺失时整体返回 null，棋盘会退回原来的矢量棋子，
/// 所以没有 RA2 安装目录也能正常进入征服模式。
/// </summary>
internal sealed class ConquestUnitArt
{
    /// <summary>载具与脚下影子共用 16 个朝向。</summary>
    private const int VehicleFacings = 16;

    /// <summary>步兵 SHP 只有 8 个朝向。</summary>
    private const int InfantryFacings = 8;

    /// <summary>烘焙时一格地形的像素宽度。取得比屏幕格子大，缩小时边缘才不会糊。</summary>
    private const float CellWidth = 96f;

    /// <summary>和测试模式一致的体素亮度系数。</summary>
    private const float Brightness = 1.5f;

    private sealed class Vehicle
    {
#if NEX_BETA
        public required VoxelUnitArt Body;
        public VoxelUnitArt? Turret;
#else
        public VoxelSprite?[] Body = Array.Empty<VoxelSprite?>();
        public VoxelSprite?[] Turret = Array.Empty<VoxelSprite?>();
#endif
    }

    private sealed class InfantrySet
    {
        public UnitArt Art = null!;
        public InfantrySequences Sequences = null!;
    }

    private readonly Dictionary<(ConquestSide Side, ConquestUnitKind Kind), Vehicle> _vehicles = new();
    private readonly Dictionary<ConquestSide, InfantrySet> _infantry = new();

    private ConquestUnitArt()
    {
    }

    /// <summary>读取单位素材；一份都读不到时返回 null，由调用方回退到矢量棋子。</summary>
    public static ConquestUnitArt? Load(Ra2AssetLibrary library, Palette playerPalette,
        Palette enemyPalette, VplFile? vpl)
    {
        var art = new ConquestUnitArt();

        // 坦克与步兵是苏军 / 盟军的标志性单位；炮兵借用光棱坦克与 V3 发射车
        art.TryAddVehicle(library, playerPalette, vpl, ConquestSide.Player, ConquestUnitKind.Tank,
            "gtnk.vxl", "gtnktur.vxl");
        art.TryAddVehicle(library, enemyPalette, vpl, ConquestSide.Enemy, ConquestUnitKind.Tank,
            "htnk.vxl", "htnktur.vxl");
        art.TryAddVehicle(library, playerPalette, vpl, ConquestSide.Player, ConquestUnitKind.Artillery,
            "sref.vxl", "sreftur.vxl");
        art.TryAddVehicle(library, enemyPalette, vpl, ConquestSide.Enemy, ConquestUnitKind.Artillery,
            "v3.vxl", null);

        art.TryAddInfantry(library, playerPalette, ConquestSide.Player, "gi");
        art.TryAddInfantry(library, enemyPalette, ConquestSide.Enemy, "cons");

        return art._vehicles.Count == 0 && art._infantry.Count == 0 ? null : art;
    }

    /// <summary>按世界朝向画一个单位；该兵种没有素材时返回 false。</summary>
    public bool Draw(SpriteRenderer renderer, ConquestSide side, ConquestUnitKind kind,
        float cx, float cy, float angle, bool moving, float time, float hexRadius, float alpha)
    {
        if (kind == ConquestUnitKind.Infantry)
            return DrawInfantry(renderer, side, cx, cy, angle, moving, time, hexRadius, alpha);

        return DrawVehicle(renderer, side, kind, cx, cy, angle, hexRadius, alpha);
    }

    private bool DrawVehicle(SpriteRenderer renderer, ConquestSide side, ConquestUnitKind kind,
        float cx, float cy, float angle, float hexRadius, float alpha)
    {
        if (!_vehicles.TryGetValue((side, kind), out var vehicle))
            return false;

        var index = FacingIndex(angle, VehicleFacings);
#if NEX_BETA
        var body = vehicle.Body;
        var rotation = body.FacingRotation(index);
        var bounds = body.SolidBounds(0, rotation * VoxelSurface.Projection(0, 0, 0, 1));
        float width = bounds.Right - bounds.Left;
        if (width <= 0 || hexRadius <= 0) return false;
        float scale = hexRadius * 1.7f / width;
        if (body.GetGroundShadow(0, index) is { } shadow)
            renderer.Draw(shadow.Shadow,
                MathF.Round(cx - shadow.AnchorX * scale + 1f),
                MathF.Round(cy - shadow.AnchorY * scale + 2f),
                shadow.Shadow.Width * scale, shadow.Shadow.Height * scale, alpha);
        var model = rotation * Matrix4x4.CreateScale(scale);
        var projection = VoxelSurface.Projection(cx, cy, 0, 2048f);
        body.DrawSolid(renderer, 0, model, projection, alpha, 0);
        vehicle.Turret?.DrawSolid(renderer, 0, model, projection, alpha, 0);
#else
        var body = vehicle.Body[index];
        if (body is null)
            return false;

        // 车体宽度大约占 1.7 个格宽，缩得太小就看不出朝向
        var scale = hexRadius * 1.7f / body.Texture.Width;

        renderer.Draw(body.Shadow,
            MathF.Round(cx - body.AnchorX * scale + 1f),
            MathF.Round(cy - body.AnchorY * scale + 2f),
            body.Shadow.Width * scale, body.Shadow.Height * scale, alpha);
        renderer.Draw(body.Texture,
            MathF.Round(cx - body.AnchorX * scale),
            MathF.Round(cy - body.AnchorY * scale),
            body.Texture.Width * scale, body.Texture.Height * scale, alpha);

        if (index < vehicle.Turret.Length && vehicle.Turret[index] is { } turret)
        {
            renderer.Draw(turret.Texture,
                MathF.Round(cx - turret.AnchorX * scale),
                MathF.Round(cy - turret.AnchorY * scale),
                turret.Texture.Width * scale, turret.Texture.Height * scale, alpha);
        }

#endif
        return true;
    }

    private bool DrawInfantry(SpriteRenderer renderer, ConquestSide side, float cx, float cy,
        float angle, bool moving, float time, float hexRadius, float alpha)
    {
        if (!_infantry.TryGetValue(side, out var set))
            return false;

        var facing = ScreenFacingIndex(angle);
        var sequence = moving ? set.Sequences.Walk : set.Sequences.Ready;

        // 行走段有 6 帧，按时间循环；站立只有 1 帧
        var frame = sequence.FramesPerDirection > 1
            ? (int)(time * 8f) % sequence.FramesPerDirection
            : 0;

        var texture = set.Art.GetFrame(sequence.Index(facing, frame));
        if (texture is null)
            return false;

        // 画布底部留着站立时的空白，按动作段首帧回推，脚底才踩在格心
        var inset = set.Art.BaseInset(sequence.Index(facing, 0));
        var scale = hexRadius * 2.1f / texture.Height;

        renderer.Draw(texture,
            MathF.Round(cx - texture.Width * scale * 0.5f),
            MathF.Round(cy - (texture.Height - inset) * scale),
            texture.Width * scale, texture.Height * scale, alpha);

        return true;
    }

    private void TryAddVehicle(Ra2AssetLibrary library, Palette palette, VplFile? vpl,
        ConquestSide side, ConquestUnitKind kind, string bodyName, string? turretName)
    {
        try
        {
            var body = VoxelUnitArt.Load(library, bodyName, HvaSidecar(bodyName), palette, vpl,
                VehicleFacings, Brightness, _ => CellWidth);
            if (body is null)
                return;

#if NEX_BETA
            var vehicle = new Vehicle { Body = body };
            body.PrebakeGroundShadow();
#else
            var vehicle = new Vehicle { Body = BakeFacing(body) };
#endif

            if (turretName is not null)
            {
                var turret = VoxelUnitArt.Load(library, turretName, HvaSidecar(turretName), palette,
                    vpl, VehicleFacings, Brightness, _ => CellWidth);
#if NEX_BETA
                vehicle.Turret = turret;
#else
                if (turret is not null)
                    vehicle.Turret = BakeFacing(turret);
#endif
            }

            _vehicles[(side, kind)] = vehicle;
        }
        catch (Exception)
        {
            // 素材损坏只影响这一个兵种，其余单位照常加载
        }
    }

    private void TryAddInfantry(Ra2AssetLibrary library, Palette palette, ConquestSide side, string type)
    {
        var name = InfantryArtRules.ImageFor(type) + ".shp";
        var shp = library.LoadShp(name);
        if (shp is null)
            return;

        var set = new InfantrySet
        {
            Art = new UnitArt(shp, palette),
            Sequences = InfantryArtRules.SequencesFor(type),
        };

        // 预烘站立与行走帧：留到第一次绘制才建纹理会让第一步移动卡一下
        for (var facing = 0; facing < InfantryFacings; facing++)
        {
            set.Art.GetFrame(set.Sequences.Ready.Index(facing, 0));
            for (var frame = 0; frame < set.Sequences.Walk.FramesPerDirection; frame++)
                set.Art.GetFrame(set.Sequences.Walk.Index(facing, frame));
        }

        _infantry[side] = set;
    }

#if !NEX_BETA
    private static VoxelSprite?[] BakeFacing(VoxelUnitArt art)
    {
        var sprites = new VoxelSprite?[VehicleFacings];
        for (var facing = 0; facing < sprites.Length; facing++)
            sprites[facing] = art.GetSprite(0, facing);

        return sprites;
    }

#endif
    private static string HvaSidecar(string fileName) => Path.ChangeExtension(fileName, ".hva");

    /// <summary>世界方向角折算成精灵朝向序号：0 为 +x，随后每张转 360/directions 度。</summary>
    private static int FacingIndex(float angle, int directions)
    {
        var index = (int)MathF.Round(angle / (MathF.PI * 2f) * directions);
        return ((index % directions) + directions) % directions;
    }

    /// <summary>
    /// 步兵 SHP 第 0 帧是背视（朝屏幕上方），之后每帧逆时针 45°。
    /// 先把世界方向投到屏幕上再取最近的 45° 档，斜着走时精灵才不会明显偏出行进方向。
    /// </summary>
    private static int ScreenFacingIndex(float angle)
    {
        var dx = MathF.Cos(angle);
        var dy = MathF.Sin(angle);

        // 等距投影：屏幕横轴正比于 dx-dy，纵轴（向下）正比于 dx+dy
        var screenAngle = MathF.Atan2(-(dx + dy), dx - dy);
        var index = (int)MathF.Round((screenAngle - MathF.PI / 2f) / (MathF.PI / 4f));
        return ((index % InfantryFacings) + InfantryFacings) % InfantryFacings;
    }
}
