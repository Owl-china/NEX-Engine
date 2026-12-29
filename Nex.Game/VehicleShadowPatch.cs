#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private VehicleShadowPatch? _vehicleShadowPatch;

    private WeatherLabSlope? ShadowReceiver(int x, int y)
        => (uint)x < (uint)_mapSize && (uint)y < (uint)_mapSize && _world.TerrainAt(x, y) != TerrainType.Rock
            ? CellSurface(x, y) : null;

    private bool DrawSlopeShadow(Unit unit, VoxelUnitArt art, int slot, VoxelSprite footprint,
        (float X, float Y) feet, float alpha)
    {
        var patch = _vehicleShadowPatch ??= new VehicleShadowPatch(ShadowReceiver);
        var (x, y) = unit.RenderPosition(_battleClock.Fraction);
        var texture = footprint.Shadow;
        var size = new Vector2(texture.Width, texture.Height);
        var pivot = new Vector2(footprint.AnchorX, footprint.AnchorY);
        const float cell = TileWidth * .5f;
        if (!patch.Prepare(new(x, y), size, pivot, cell)) return false;

        Matrix4x4 model;
        if (slot == 0)
        {
            if (!TryVehiclePose(unit, FiringArt(unit, ArtKeyOf(unit)), out _, out model, out _)) return false;
        }
        else
        {
            if (_unitRows[slot].Prepared == null)
            {
                if (_framePoses.Length <= slot) Array.Resize(ref _framePoses, _unitRows.Length);
                if (!PrepareUnitPose(slot)) return false;
            }
            model = _framePoses[slot].Model;
        }

        // 顶视纹理已经转过离散朝向。先撤销它，再应用本帧的连续朝向、俯仰与侧倾。
        var pose = Matrix4x4.Transpose(art.FacingRotation(unit.Facing)) * model;
        var ground = new Vector2(feet.X + ShadowOffsetX, feet.Y + ShadowOffsetY);
        var z = art.LowestZ(VoxelFrameIndex(unit),Matrix4x4.Identity,PartLayout(unit));
        if (!patch.Project(ground, cell * Zoom, size, pivot, pose, z,
            CliffTerrainRules.Active.VehicleShadowContact))
            return false;
        Renderer.DrawTexturedQuads(texture, patch.Corners, alpha * ObjectShadowAt(feet.X, feet.Y));
        return true;
    }
}

// 一张顶视软影，按脚下地表的实际三角形取纹理。不在每个朝向、坡型和缩放级别另烘贴图。
// 只在渲染线程使用，DrawTexturedQuads 提交时拷贝顶点；后续单位复用全部暂存区。
internal sealed class VehicleShadowPatch(Func<int, int, WeatherLabSlope?> read)
{
    private WeatherLabSlope?[] _tiles = [];
    private (int Index, WeatherLabSlope Surface)[] _queue = [];
    private int _width, _height, _center;
    private Vector2 _local;
    private Vector4[] _corners = [];
    private int _count;
    internal ReadOnlySpan<Vector4> Corners => _corners.AsSpan(0, _count);

    // 顶视坐标 (s,t) = (x-y, (x+y)/2)，反算水平半径。使用四个角的外接圆覆盖连续朝向。
    internal bool Prepare(Vector2 position, Vector2 size, Vector2 pivot, float cell)
    {
        _count = 0;
        var edge = Vector2.Max(pivot, size - pivot);
        float radius = MathF.Sqrt(.5f * edge.X * edge.X + 2 * edge.Y * edge.Y) / cell;
        int x0 = (int)MathF.Floor(position.X - radius), y0 = (int)MathF.Floor(position.Y - radius);
        int x1 = (int)MathF.Floor(position.X + radius), y1 = (int)MathF.Floor(position.Y + radius);
        _width = x1 - x0 + 1;
        _height = y1 - y0 + 1;
        _local = position - new Vector2(x0, y0);
        _center = (int)_local.Y * _width + (int)_local.X;
        int cells = _width * _height;
        if (_tiles.Length < cells)
        {
            _tiles = new WeatherLabSlope?[cells];
            _queue = new (int, WeatherLabSlope)[cells];
            _corners = new Vector4[4 * cells];
        }
        int first = -1;
        bool relief = false;
        for (int y = y0, i = 0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            var value = _tiles[i++] = read(x, y);
            if (value is not { } s) { relief = true; continue; }
            if (first < 0) first = s.Top;
            relief |= s.Top != first || s.Right != first || s.Bottom != first || s.Left != first;
        }
        return relief && _tiles[_center].HasValue;
    }

    internal bool Project(Vector2 ground, float cell, Vector2 size, Vector2 pivot,
        Matrix4x4 pose, float supportZ, float contact)
    {
        if (_tiles[_center] is not { } origin || !float.IsFinite(supportZ)) return false;
        // 顶视图反解到履带支撑面。先求水平落点，垂直分量只在下面投影一次。
        var toGrid = new Matrix3x2((pose.M11 - pose.M21) * .5f, (pose.M12 - pose.M22) * .5f,
            pose.M11 + pose.M21, pose.M12 + pose.M22, supportZ * pose.M31, supportZ * pose.M32);
        if (!Matrix3x2.Invert(toGrid, out var inverse)) return false;
        var toUV = Matrix3x2.CreateScale(cell) * inverse * Matrix3x2.CreateTranslation(pivot)
            * Matrix3x2.CreateScale(Vector2.One / size);
        var level = origin.Height(_local.X - (int)_local.X, _local.Y - (int)_local.Y);
        // 车体在坡折处有倾角上限。用车底法线 n 求刚性支撑面上的 dz = -(nx*dx + ny*dy)/nz。
        // 与实际地形在同一锚点插值，避免把半条履带的阴影沿坡口压扁或拉长。
        if (pose.M33 <= 0) return false;
        var grade = new Vector2(pose.M31, pose.M32) * (cell * VoxelSurface.Vertical / pose.M33);
        var u = new Vector2(toUV.M11, toUV.M12);
        var v = new Vector2(toUV.M21, toUV.M22);
        var extMin = Vector2.Min(u, Vector2.Zero) + Vector2.Min(v, Vector2.Zero);
        var extMax = Vector2.Max(u, Vector2.Zero) + Vector2.Max(v, Vector2.Zero);

        // 只跨越两个端点都同高的公共边。不可从对角线越过岩壁或把崖顶与崖脚连成斜面。
        int head = 0, tail = 0;
        void Push(int index, WeatherLabSlope s)
        {
            _tiles[index] = null;
            _queue[tail++] = (index, s);
        }
        Push(_center, origin);
        while (head < tail)
        {
            var (i, s) = _queue[head++];
            int x = i % _width, y = i / _width;
            if (x > 0 && _tiles[i - 1] is { } w && w.Right == s.Top && w.Bottom == s.Left) Push(i - 1, w);
            if (x + 1 < _width && _tiles[i + 1] is { } e && e.Top == s.Right && e.Left == s.Bottom) Push(i + 1, e);
            if (y > 0 && _tiles[i - _width] is { } n && n.Left == s.Top && n.Bottom == s.Right) Push(i - _width, n);
            if (y + 1 < _height && _tiles[i + _width] is { } b && b.Top == s.Left && b.Right == s.Bottom) Push(i + _width, b);
            if (2 + s.Top <= s.Bottom) continue; // 沿视线的陡坡投影成线。
            var d = new Vector2(x, y) - _local;
            var uv = Vector2.Transform(d, toUV);
            var lo = uv + extMin;
            var hi = uv + extMax;
            if (lo.X >= 1 || lo.Y >= 1 || hi.X <= 0 || hi.Y <= 0) continue;
            // 软影纹理有全透明外圈，Clamp 采样使矩形外的三角形部分保持透明。
            float left = ground.X + (d.X - d.Y) * cell;
            float half = cell * .5f;
            float y0 = ground.Y + (d.X + d.Y) * half;
            var h = s.ProjectY(y0 + level * half, half);
            float top = y0 + Vector2.Dot(grade, d);
            Corner(left, float.Lerp(h.Top, top, contact), uv);
            Corner(left + cell, float.Lerp(h.Right, top + half + grade.X, contact), uv + u);
            Corner(left, float.Lerp(h.Bottom, top + cell + grade.X + grade.Y, contact), uv + u + v);
            Corner(left - cell, float.Lerp(h.Left, top + half + grade.Y, contact), uv + v);
        }
        return true;
    }

    private void Corner(float x, float y, Vector2 uv) => _corners[_count++] = new(x, y, uv.X, uv.Y);
}
#endif
