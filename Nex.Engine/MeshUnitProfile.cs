using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using Nex.Engine.Formats;

namespace Nex.Engine;

/// <summary>静态网格的美术参数。只查已选中模型旁的同名 .mesh.ini，不跨资产目录拼接。</summary>
public sealed record MeshUnitProfile
{
    public bool BetaOnly { get; init; }
    public bool VoxelFootprint { get; init; }
    public int TurretScenes { get; init; }
    public int UnloadScene { get; init; }
    public bool FitBody { get; init; }
    public bool CenterBody { get; init; }
    public bool TurretPivot { get; init; }
    public bool MeasureTip { get; init; }
    public float VisualScale { get; init; } = 1f;
    public float NormalStrength { get; init; }
    public bool DetailTexture { get; init; }
    /// <summary>增强显示帧每轴采样数。1 复用原始缓冲，2 独立生成抗锯齿显示帧。</summary>
    public int DetailSamples { get; init; } = 1;
    public int BakeWorkers { get; init; } = 1;
    public bool DepthMount { get; init; }
    public int RecoilSteps { get; init; } = 6;
    public bool SurfaceMap { get; init; }
    public bool NaturalLight { get; init; }
    public float GearFill { get; init; }
    public float SelfShadow { get; init; }
    public float SkyContrast { get; init; } = .25f;
    public float OcclusionStrength { get; init; } = .25f;
    public bool BuildingLight { get; init; }
    /// <summary>单位独立光向。留空时跟随建筑，使用地图坐标。</summary>
    public Vector3? LightDirection { get; init; }
    public bool GroundShadow { get; init; }
    public bool TeamMask { get; init; }
    public bool UnlitMask { get; init; }
    public float FillLight { get; init; } = .46f;
    public float KeyLight { get; init; } = .86f;
    public float Gloss { get; init; } = .16f;
    public float ShadowLength { get; init; } = .45f;
    public static MeshUnitProfile Legacy { get; } = new();

    public static MeshUnitProfile Load(string asset, Action<string>? warn = null)
    {
        var file = Path.ChangeExtension(asset, ".mesh.ini");
        if (!File.Exists(file)) return Legacy;
        try { return Parse(IniFile.Parse(File.ReadAllBytes(file))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warn?.Invoke($"无法读取 {file}，使用默认投影。{e.Message}");
            return Legacy;
        }
    }

    public static MeshUnitProfile Parse(IniFile ini)
    {
        if (ini.GetSection("Mesh") is not { } section) return Legacy;
        float Number(string name, float fallback, float min, float max)
            => float.TryParse(section.ReadString(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
                && float.IsFinite(f) && f >= min && f <= max ? f : fallback;
        Vector3? ReadDirection()
        {
            var values = section.ReadString("LightDirection")?.Split(',');
            if (values?.Length != 3) return null;
            static bool Value(string value, out float f)
                => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out f) && float.IsFinite(f);
            if (!Value(values[0], out var x) || !Value(values[1], out var y) || !Value(values[2], out var z))
                return null;
            var v = new Vector3(x, y, z);
            if (!(z > 0f) || !float.IsFinite(v.LengthSquared()) || v.LengthSquared() < 1e-10f) return null;
            // 限制贴地光，避免接触阴影与光源深度图投射到过远位置。
            return Vector3.Normalize(v).Z >= .32f ? v : null;
        }
        int Scene(string name) => int.TryParse(section.ReadString(name), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) && value is >= 1 and <= 16 ? value : 0;
        return new MeshUnitProfile
        {
            BetaOnly = section.ReadBool("BetaOnly"),
            VoxelFootprint = section.ReadBool("VoxelFootprint"),
            TurretScenes = Scene("TurretScenes"),
            UnloadScene = Scene("UnloadScene"),
            FitBody = section.ReadBool("FitBody"),
            CenterBody = section.ReadBool("CenterBody"),
            TurretPivot = section.ReadBool("TurretPivot"),
            MeasureTip = section.ReadBool("MeasureTip"),
            VisualScale = Number("VisualScale", 1f, .25f, 4f),
            NormalStrength = Number("NormalStrength", 0f, 0f, 2f),
            DetailTexture = section.ReadBool("DetailTexture"),
            DetailSamples = int.TryParse(section.ReadString("DetailSamples"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var samples) && samples == 2 ? 2 : 1,
            BakeWorkers = int.TryParse(section.ReadString("BakeWorkers"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var workers) && workers is >= 1 and <= 16 ? workers : 1,
            DepthMount = section.ReadBool("DepthMount"),
            RecoilSteps = int.TryParse(section.ReadString("RecoilSteps"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var steps) && steps is >= 1 and <= 8 ? steps : 6,
            SurfaceMap = section.ReadBool("SurfaceMap"),
            NaturalLight = section.ReadBool("NaturalLight"),
            GearFill = Number("GearFill", 0f, 0f, 1f),
            SelfShadow = Number("SelfShadow", 0, 0, 1),
            SkyContrast = Number("SkyContrast", .25f, 0f, 1f),
            OcclusionStrength = Number("OcclusionStrength", .25f, 0f, 1f),
            BuildingLight = section.ReadBool("BuildingLight"),
            LightDirection = ReadDirection(),
            GroundShadow = section.ReadBool("GroundShadow"),
            TeamMask = section.ReadBool("TeamMask"),
            UnlitMask = section.ReadBool("UnlitMask"),
            FillLight = Number("FillLight", .46f, 0f, 1f),
            KeyLight = Number("KeyLight", .86f, 0f, 2f),
            Gloss = Number("Gloss", .16f, 0f, 1f),
            ShadowLength = Number("ShadowLength", .45f, 0f, 1f)
        };
    }

    /// <summary>由游戏层传入已有主光与调色板。烘焙一次后，帧循环无需读取贴图或全局配置。</summary>
    public MeshShading Shading(Vector3 sun, DecodedImage? mask = null, Palette? palette = null,
        int start = 0, int count = 0, DecodedImage? surface = null)
    {
        sun = LightDirection ?? sun;
        Vector3 direction = default, half = default;
        Vector2 cast = default;
        if (BuildingLight && sun.Z > 0 && float.IsFinite(sun.LengthSquared()) && sun.LengthSquared() > 1e-10f)
        {
            direction = Vector3.Normalize(sun);
            half = Vector3.Normalize(direction + MeshModel.ViewDirection);
            if (GroundShadow && direction.Z > .1f)
            {
                // 地图空间投射到 Z=0。阴影长度只影响水平分量，光向不随车身转动。
                var shift = new Vector2(-direction.X, -direction.Y) * (ShadowLength / direction.Z);
                cast = new Vector2(shift.X - shift.Y, (shift.X + shift.Y) * .5f);
            }
        }
        Vector3[]? ramp = null;
        if (TeamMask && mask.HasValue && palette is not null && start >= 0 && count > 0 && count <= palette.Count - start)
        {
            ramp = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                var (r,g,b) = palette.GetColor(start+i);
                ramp[i] = new Vector3(r,g,b) / 255f;
            }
        }
        bool gear = NaturalLight && GearFill > 0f && SurfaceMap && surface.HasValue && direction.Z > 0f && mask.HasValue;
        return new MeshShading(direction, half, FillLight, KeyLight, Gloss, cast,
            (ramp != null || UnlitMask || gear) ? mask : null, ramp, UnlitMask)
        {
            NaturalLight = NaturalLight,
            GearFill = gear ? GearFill : 0f,
            Surface = SurfaceMap && direction.Z > 0f ? surface : null,
            SelfShadow = SelfShadow, SkyContrast = SkyContrast,
            OcclusionStrength = OcclusionStrength
        };
    }

    public static bool IsTurret(MeshPart p) => p.Name.Contains("turret", StringComparison.OrdinalIgnoreCase);
    public static bool IsBarrel(MeshPart p)
        => !IsTurret(p) && (p.Name.Contains("barrel", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("gun", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("muzzle", StringComparison.OrdinalIgnoreCase));
    public static bool IsMount(MeshPart p) => IsTurret(p) || IsBarrel(p);
    public static bool IsBody(MeshPart p) => !IsTurret(p) && !IsBarrel(p);

    /// <summary>统一解析基准，正常帧与残骸共用同一投影。碰撞继续取旧整车口径的车体尺寸。</summary>
    public MeshUnitProjection Prepare(IReadOnlyList<MeshPart> parts, float cells = 1f)
        => Prepare(parts, cells, default);

    public MeshUnitProjection Prepare(IReadOnlyList<MeshPart> parts, float cells, MeshShading shading)
    {
        var body = new List<MeshPart>();
        MeshPart? turret = null;
        bool barrel = false;
        int mapped = 0;
        foreach (var part in parts)
        {
            if (IsTurret(part)) turret ??= part;
            else if (IsBarrel(part)) barrel = true;
            else body.Add(part);
            if (NormalStrength > 0f && part.CanSampleNormal) mapped++;
        }
        Predicate<MeshPart> filter = body.Count > 0 ? IsBody : static _ => true;
        var all = MeshBounds.FromParts(parts);
        var bounds = all;
        var hull = body.Count > 0 && (FitBody || CenterBody) ? MeshBounds.FromParts(body) : all;
        if (FitBody && body.Count > 0)
        {
            // 防止空车体或异常细小部件把炮管画布无限放大。
            if (hull.ExtentXy > .0001f && hull.ExtentXy >= all.ExtentXy / 8f)
                bounds = bounds with { ExtentXy = hull.ExtentXy };
        }
        if (TurretPivot && turret?.NodeOrigin is { } pivot
            && MathF.Abs(pivot.X - all.CenterX) <= all.ExtentXy
            && MathF.Abs(pivot.Y - all.CenterY) <= all.ExtentXy)
            bounds = bounds with { CenterX = pivot.X, CenterY = pivot.Y };

        var legacy = new MeshModel(parts, cells, all);
        var (length, width) = legacy.FootprintCells(filter);
        // 座圈保留模型坐标。部件合成后统一补偿车身中心，不能把炮塔单独搬到几何中心。
        var delta = CenterBody && body.Count > 0
            ? new Vector2(bounds.CenterX - hull.CenterX, bounds.CenterY - hull.CenterY)
                * (cells * VisualScale / bounds.ExtentXy) : Vector2.Zero;
        var model = CreateModel(parts, cells, bounds, new MeshPlacement(delta), shading);
        Vector3? tip = MeasureTip && barrel ? FrontCap(parts, bounds, cells * VisualScale) : null;
        return new MeshUnitProjection(model, bounds, filter, turret != null, barrel, mapped,
            length, width, legacy.MaxTipCells(IsBarrel), tip);
    }

    private MeshModel CreateModel(IReadOnlyList<MeshPart> parts, float cells, MeshBounds bounds,
        MeshPlacement placement, MeshShading shading) => new MeshModel(parts, cells * VisualScale, bounds)
    {
        AlignCanvas = true, Placement = placement, NormalStrength = NormalStrength, Shading = shading,
        DetailTexture = DetailTexture, DetailSamples = DetailSamples, BakeWorkers = BakeWorkers
    };

    /// <summary>同一台车的替换部件、卸载姿态共用首场景的落点、比例和座圈，绝不按新外轮廓再归一化。</summary>
    public MeshModel VariantModel(MeshUnitProjection reference, IReadOnlyList<MeshPart> parts, float cells = 1f)
        => CreateModel(parts, cells, reference.Bounds, reference.Model.Placement, reference.Model.Shading);

    // 取最前端封口环的几何中心。用横向及高度极值，避免重复顶点和 UV 接缝影响均值。
    private static Vector3? FrontCap(IReadOnlyList<MeshPart> parts, MeshBounds bounds, float cells)
    {
        float front = float.NegativeInfinity;
        foreach (var part in parts)
            if (IsBarrel(part))
                for (int i = 0; i + 2 < part.Positions.Length; i += 3)
                    front = MathF.Max(front, part.Positions[i]);
        if (!(front > bounds.CenterX)) return null;
        var min = new Vector2(float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity);
        foreach (var part in parts)
        {
            if (!IsBarrel(part)) continue;
            var p = part.Positions;
            for (int i = 0; i + 2 < p.Length; i += 3)
            {
                if (front - p[i] > bounds.ExtentXy * 1e-5f) continue;
                var yz = new Vector2(p[i + 1], p[i + 2]);
                min = Vector2.Min(min, yz);
                max = Vector2.Max(max, yz);
            }
        }
        var center = (min + max) * .5f;
        return new Vector3(front - bounds.CenterX, center.X - bounds.CenterY,
            center.Y - bounds.GroundZ) * (cells / bounds.ExtentXy);
    }
}

public sealed record MeshUnitProjection(MeshModel Model, MeshBounds Bounds, Predicate<MeshPart> Body,
    bool HasTurret, bool HasBarrel, int NormalParts, float Length, float Width,
    float LegacyMuzzleLength, Vector3? Tip)
{
    /// <summary>前、侧为地图格，抬升为缩放前像素。方向帧按单格水平投影步长换算。</summary>
    public Vector3? ProjectTip(float cellWidth, float worldStep)
        => Tip is { } p && worldStep > 0f
            ? new Vector3(p.X * cellWidth / worldStep, p.Y * cellWidth / worldStep, p.Z * cellWidth * VoxelSprite.VerticalScale)
            : null;
}

/// <summary>单份方向帧的光照和材质输入。默认值保持旧版光照和贴图。</summary>
public readonly record struct MeshShading(Vector3 Sun, Vector3 Half, float FillLight, float KeyLight,
    float Gloss, Vector2 ShadowShift, DecodedImage? Mask, Vector3[]? TeamRamp, bool UnlitMask)
{
    public DecodedImage? Surface { get; init; }
    public bool NaturalLight { get; init; }
    public float GearFill { get; init; }
    public float SelfShadow { get; init; }
    public float SkyContrast { get; init; }
    public float OcclusionStrength { get; init; }
}
