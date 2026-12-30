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
    public bool FitBody { get; init; }
    public bool TurretPivot { get; init; }
    public bool MeasureTip { get; init; }
    public float VisualScale { get; init; } = 1f;
    public float NormalStrength { get; init; }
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
        return new MeshUnitProfile
        {
            FitBody = section.ReadBool("FitBody"),
            TurretPivot = section.ReadBool("TurretPivot"),
            MeasureTip = section.ReadBool("MeasureTip"),
            VisualScale = Number("VisualScale", 1f, .25f, 4f),
            NormalStrength = Number("NormalStrength", 0f, 0f, 2f)
        };
    }

    public static bool IsTurret(MeshPart p) => p.Name.Contains("turret", StringComparison.OrdinalIgnoreCase);
    public static bool IsBarrel(MeshPart p)
        => !IsTurret(p) && (p.Name.Contains("barrel", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("gun", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("muzzle", StringComparison.OrdinalIgnoreCase));
    public static bool IsBody(MeshPart p) => !IsTurret(p) && !IsBarrel(p);

    /// <summary>统一解析基准，正常帧与残骸共用同一投影。碰撞继续取旧整车口径的车体尺寸。</summary>
    public MeshUnitProjection Prepare(IReadOnlyList<MeshPart> parts, float cells = 1f)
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
        if (FitBody && body.Count > 0)
        {
            var hull = MeshBounds.FromParts(body);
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
        var model = new MeshModel(parts, cells * VisualScale, bounds) { NormalStrength = NormalStrength };
        Vector3? tip = MeasureTip && barrel ? FrontCap(parts, bounds, cells * VisualScale) : null;
        return new MeshUnitProjection(model, bounds, filter, turret != null, barrel, mapped,
            length, width, legacy.MaxTipCells(IsBarrel), tip);
    }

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
            ? new Vector3(p.X * cellWidth / worldStep, p.Y * cellWidth / worldStep, p.Z * cellWidth)
            : null;
}
