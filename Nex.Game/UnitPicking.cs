#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed record UnitPickRules(int EdgePixels = 0, int FootShadowIndex = 12,
    int WildlifeAlphaThreshold = 96, int WildlifeBlackThreshold = 8, bool WildlifeBoxSelect = true)
{
    internal static UnitPickRules Active { get; set; } = new();

    internal UnitPickRules Apply(Dictionary<string, Dictionary<string, string>> sections)
    {
        if (!sections.TryGetValue("UnitPicking", out var section)) return this;
        int Read(string key, int current, int min, int max) =>
            int.TryParse(section.GetValueOrDefault(key), out int v) ? Math.Clamp(v, min, max) : current;
        return new(Read(nameof(EdgePixels), EdgePixels, 0, 4),
            Read(nameof(FootShadowIndex), FootShadowIndex, -1, 255),
            Read(nameof(WildlifeAlphaThreshold), WildlifeAlphaThreshold, 0, 254),
            Read(nameof(WildlifeBlackThreshold), WildlifeBlackThreshold, 0, 254),
            section.GetValueOrDefault(nameof(WildlifeBoxSelect))?.ToLowerInvariant() switch
            {
                "yes" or "1" or "true" => true,
                "no" or "0" or "false" => false,
                _ => WildlifeBoxSelect
            });
    }
}

// 描述一次实际绘制。默认值用于残骸、图鉴和其他不能成为单位目标的绘制。
internal readonly struct UnitPickSink(UnitPickFrame? frame, Unit? actor, UnitProjection? measure = null)
{
    internal void DrawVoxels(SpriteRenderer renderer, VoxelSurface surface, Matrix4x4 model,
        Matrix4x4 projection, float alpha, float flash, UnitLight light)
    {
        if (measure != null)
        {
            measure.Include(surface.Extents, model * projection);
            return;
        }
        renderer.DrawVoxels(surface, model, projection, alpha, flash, light);
        if (frame != null && actor != null && alpha > 0)
            frame.Solid(actor, surface, model * projection);
    }
}

// 鼠标事件发生在下一次绘制之前。保存上一帧真正提交的姿态，避免输入阶段重做插值、
// 水线、炮塔、相机抖动和动画。只在渲染线程登记主体，不收集阴影、选框或特效。
internal sealed partial class UnitPickFrame
{
    private readonly List<Part> _parts = new(256);
    // 同一帧的行动线和锁定框共用主体投影。后画的炮管、旋翼等部件不能带走锚点。
    private readonly Dictionary<Unit,(float X,float Y)> _anchors = new();
    internal bool TryAnchor(Unit unit,out (float X,float Y) point) => _anchors.TryGetValue(unit,out point);
    internal void Anchor(Unit unit,float x,float y) => _anchors.TryAdd(unit,(x,y));
    private GameWorld? _world;

    internal void Begin(GameWorld world)
    {
        _parts.Clear();
        _anchors.Clear();
        ResetCovers();
        _world = world;
    }

    internal static bool Present(Unit unit)
        => !unit.IsDead && !unit.IsLoaded && !unit.IsDockedOnCarrier && !unit.IsMissileBody;

    internal UnitPickSink For(Unit unit) => Present(unit) ? new(this, unit) : default;

    // 屏幕范围的右、下边界为开区间，鼠标按像素中心取样。
    private readonly struct Part(Unit unit, Vector4 bounds, VoxelSurface? solid = null,
        Matrix4x4 model = default, PixelCoverage? mask = null, Matrix3x2 uv = default,
        Vector4 source = default)
    {
        internal readonly Unit Unit = unit;
        internal readonly Vector4 Bounds = bounds;

        internal bool Hit(int x, int y)
        {
            float px = x + .5f, py = y + .5f;
            if (px < Bounds.X || px >= Bounds.Z || py < Bounds.Y || py >= Bounds.W) return false;
            if (solid != null) return solid.HitPixel(model, x, y);
            var p = Vector2.Transform(new Vector2(px, py), uv);
            if (p.X < 0 || p.Y < 0 || p.X >= 1 || p.Y >= 1) return false;
            // 无贴图的面是卷起的步兵三角网格，p 为两个重心坐标。
            if (mask == null) return p.X + p.Y <= 1;
            return mask.Hit((int)(source.X + p.X * source.Z), (int)(source.Y + p.Y * source.W));
        }

        internal bool Intersects(UnitPickFrame frame, int index, int left, int top, int right, int bottom)
        {
            if (right + .5f < Bounds.X || bottom + .5f < Bounds.Y ||
                left + .5f >= Bounds.Z || top + .5f >= Bounds.W) return false;
            bool covered = frame.FindCovers(index, Bounds);
            if (solid != null && !covered)
            {
                if (left <= Bounds.X && top <= Bounds.Y && right + 1 >= Bounds.Z && bottom + 1 >= Bounds.W)
                    return true;
                if (left == right && top == bottom) return Hit(left, top);
                return solid.IntersectsBox(model, left, top, right + 1, bottom + 1);
            }
            // 只查交集。序列帧可能完全透明，不能把整个图集单元视作实体。
            int x0 = Math.Max(left, (int)MathF.Floor(Bounds.X)), x1 = Math.Min(right, (int)Bounds.Z);
            int y0 = Math.Max(top, (int)MathF.Floor(Bounds.Y)), y1 = Math.Min(bottom, (int)Bounds.W);
            int cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
            if (Hit(cx, cy) && (!covered || !frame.Hidden(index, cx, cy, true))) return true;
            for (int y = y0; y <= y1; ++y)
            for (int x = x0; x <= x1; ++x)
                if (Hit(x, y) && (!covered || !frame.Hidden(index, x, y, true))) return true;
            return false;
        }
    }

    internal void Solid(Unit unit, VoxelSurface surface, Matrix4x4 model)
    {
        if (surface.FaceCount == 0) return;
        var extents = surface.Extents;
        var half = (extents[7] - extents[0]) * .5f;
        var center = Vector3.Transform(extents[0] + half, model);
        Anchor(unit,center.X,center.Y);
        float dx = Vector3.Dot(half, Vector3.Abs(new(model.M11, model.M21, model.M31)));
        float dy = Vector3.Dot(half, Vector3.Abs(new(model.M12, model.M22, model.M32)));
        _parts.Add(new(unit, new(center.X - dx, center.Y - dy, center.X + dx, center.Y + dy), surface, model));
    }

    internal void Sprite(Unit unit, PixelCoverage? mask, float x, float y, float width, float height,
        float sx = 0, float sy = 0, float sw = 0, float sh = 0, float radians = 0,
        float pivotX = 0, float pivotY = 0, float shear = 0, bool flip = false)
    {
        if (mask == null || !Present(unit) || width <= 0 || height <= 0) return;
        if (sw == 0) sw = mask.Width;
        if (sh == 0) sh = mask.Height;
        // 从当前源帧的单位正方形映到已裁切/倾斜/翻转后的屏幕四边形。
        var m = new Matrix3x2(width, 0, -shear, height, x + shear, y);
        if (flip) m = new Matrix3x2(1, 0, 0, -1, 0, 1) * m;
        if (radians != 0) m *= Matrix3x2.CreateRotation(radians, new(pivotX, pivotY));
        if (!Matrix3x2.Invert(m, out var uv)) return;
        var a = new Vector2(m.M11, m.M12);
        var b = new Vector2(m.M21, m.M22);
        var min = m.Translation + Vector2.Min(a, Vector2.Zero) + Vector2.Min(b, Vector2.Zero);
        var max = m.Translation + Vector2.Max(a, Vector2.Zero) + Vector2.Max(b, Vector2.Zero);
        _parts.Add(new(unit, new(min, max.X, max.Y), mask: mask, uv: uv, source: new(sx, sy, sw, sh)));
    }

    internal void Mesh(Unit actor, float[] xy, int[] faces, int count)
    {
        if (!Present(actor)) return;
        Vector2 Vertex(int i) => new(xy[2 * faces[i]], xy[2 * faces[i] + 1]);
        for (int i = 0; i < count; i += 3)
        {
            var a = Vertex(i);
            var b = Vertex(i + 1);
            var c = Vertex(i + 2);
            var m = new Matrix3x2(b.X - a.X, b.Y - a.Y, c.X - a.X, c.Y - a.Y, a.X, a.Y);
            if (!Matrix3x2.Invert(m, out var uv)) continue;
            var min = Vector2.Min(a, Vector2.Min(b, c));
            var max = Vector2.Max(a, Vector2.Max(b, c));
            _parts.Add(new(actor, new(min, max.X, max.Y), uv: uv));
        }
    }

    private static bool Live(GameWorld world, Unit unit, int viewer)
        => Present(unit) && ReferenceEquals(world.GetUnit(unit.Id), unit) &&
           (unit.Owner == viewer || world.Fog.IsVisible(unit));

    internal Unit? Pick(GameWorld world, int viewer, float x, float y, int padding)
    {
        if (!ReferenceEquals(world, _world)) return null;
        int mx = (int)MathF.Floor(x), my = (int)MathF.Floor(y);
        // 从前向后。先找真正覆盖该像素的单位，容差不能抢走更深一层的直接命中。
        var parts = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_parts);
        for (int i = parts.Length - 1; i >= 0; --i)
        {
            ref readonly var part = ref parts[i];
            if (part.Hit(mx, my) && Live(world, part.Unit, viewer) && !Hidden(i, mx, my)) return part.Unit;
        }
        if (padding == 0) return null;
        int best = padding * padding + 1;
        Unit? near = null;
        for (int i = parts.Length - 1; i >= 0; --i)
        {
            ref readonly var part = ref parts[i];
            var b = part.Bounds;
            // 容差不能越过遮挡边缘，把落在建筑或崖面上的指针吸到旁边的可见像素。
            if (mx + padding + .5f < b.X || my + padding + .5f < b.Y ||
                mx - padding + .5f >= b.Z || my - padding + .5f >= b.W ||
                !Live(world, part.Unit, viewer) || Hidden(i, mx, my)) continue;
            for (int dy = -padding; dy <= padding; dy++)
            for (int dx = -padding; dx <= padding; dx++)
            {
                int d = dx * dx + dy * dy;
                if (d == 0 || d >= best || !part.Hit(mx + dx, my + dy) ||
                    Hidden(i, mx + dx, my + dy)) continue;
                if (d == 1) return part.Unit;
                best = d;
                near = part.Unit;
            }
        }
        return near;
    }

    // A mixed drag keeps friendly command groups free of neutral bystanders.
    internal IReadOnlyList<Unit> CollectBox(GameWorld world, int viewer, HashSet<Unit> hits,
        float left, float top, float right, float bottom)
    {
        hits.Clear();
        Collect(world, viewer, viewer, hits, left, top, right, bottom);
        if (hits.Count > 0 || !UnitPickRules.Active.WildlifeBoxSelect) return world.Units;
        Collect(world, viewer, GameWorld.NeutralOwner, hits, left, top, right, bottom);
        return world.NeutralInfantry;
    }

    internal void Collect(GameWorld world, int viewer, int owner, HashSet<Unit> result,
        float left, float top, float right, float bottom)
    {
        if (!ReferenceEquals(world, _world) || right < left || bottom < top) return;
        var parts = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_parts);
        for (int i = 0; i < parts.Length; ++i)
        {
            ref readonly var part = ref parts[i];
            var u = part.Unit;
            if (u.Owner == owner && u.Selectable && !result.Contains(u) && Live(world, u, viewer) &&
                part.Intersects(this, i, (int)left, (int)top, (int)right, (int)bottom))
                result.Add(u);
        }
    }
}

public sealed partial class Ra2Game
{
    private readonly UnitPickFrame _unitPicks = new();
    private readonly HashSet<Unit> _unitHits = new();

    private HashSet<Unit> UnitsOnTacticalScreen(int owner)
    {
        _unitHits.Clear();
        _unitPicks.Collect(_world, PlayerOwner, owner, _unitHits, 0, 0, SidebarLeft - 1, Height - 1);
        _unitPicks.Collect(_world, PlayerOwner, owner, _unitHits, SidebarLeft, SidebarUiBottom, Width - 1, Height - 1);
        return _unitHits;
    }
}
#endif
