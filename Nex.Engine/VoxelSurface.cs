#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using ModelVertex = Nex.Engine.Native.DxRenderer.ModelVertex;
using Nex.Engine.Formats;
using Nex.Engine.Native;

namespace Nex.Engine;

/// <summary>原始 VXL 的外表面。顶点保持在模型空间，视角和海浪变化无需重建几何。</summary>
public sealed partial class VoxelSurface
{
    public const float Vertical = VoxelSprite.VerticalScale;
    private const int Levels = SceneLight.Sections;
    private readonly Vector3[] _vertices;
    private readonly (int Normal, int Color)[] _faces;
    private readonly Vector3[] _normals;
    private readonly uint[] _corners;
    private readonly VoxelFinish.Material[] _materials;
    private DxRenderer.Geometry? _boxMesh, _roundMesh;
    private DxRenderer? _owner;
    private readonly VxlLimb _limb;
    private readonly Palette _source;
    private readonly VplFile? _vpl;
    private readonly float _brightness;
    private VoxelSurface? _distant;

    // 缩小到一体素不足半个屏幕像素时才需要第二级模型，仍由三维面组成。
    public VoxelSurface Detail(float pixelsPerVoxel) => pixelsPerVoxel >= .55f || FaceCount < 950
        ? this : _distant ??= new VoxelSurface(_limb, _source, _vpl, _brightness, 2);
    private readonly uint[] _palette;
    private readonly int[] _starts = new int[7];
    private static readonly Vector3[] Axes = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };

    internal static bool UseContour(float scale) => scale >= .72f;

    public int FaceCount => _faces.Length;
    private readonly Vector3[] _extents = new Vector3[8];
    public ReadOnlySpan<Vector3> Extents => _extents;

    // Cold-path dimensions for a posed model. Transform the actual surface
    // corners so that empty corners of a rotated bounding box add no width.
    public void IncludeSurfaceBounds(Matrix4x4 pose, ref Vector3 low, ref Vector3 high)
    {
        foreach(var vertex in _vertices)
        {
            var v=Vector3.Transform(vertex,pose);
            low=Vector3.Min(low,v);
            high=Vector3.Max(high,v);
        }
    }

    public VoxelSurface(VxlLimb limb, Palette palette, VplFile? vpl, float brightness)
        : this(limb, palette, vpl, brightness, 1) { }

    private VoxelSurface(VxlLimb limb, Palette palette, VplFile? vpl, float brightness, int step)
    {
        _limb = limb;
        _source = palette;
        _vpl = vpl;
        _brightness = brightness;
        _materials = VoxelFinish.Materials(palette, vpl);
        var table = vpl?.ShadeTable(Levels, palette) ?? palette.ShadeTable(Levels);
        _palette = new uint[table.Length];
        uint Scale(byte value) => (uint)Math.Clamp(value * brightness, 0f, 255f);
        for (var i = 0; i < table.Length; i++)
        {
            var rgb = table[i];
            // 同一基色在所有 VPL 档位使用同一金属权重。透明度仍由单位姿态控制。
            uint steel = _materials[i / Levels].Steel;
            _palette[i] = Scale(rgb.R) | Scale(rgb.G) << 8 | Scale(rgb.B) << 16 | steel << 24;
        }

        var vertices = new List<Vector3>();
        var faces = new List<(int, int)>();
        var normals = new List<Vector3>();
        var corners = new List<uint>();
        var lookup = new Dictionary<int, int>();
        var origin = new Vector3(limb.Bounds[0], limb.Bounds[1], limb.Bounds[2]);
        var size = new[] { (int)limb.SizeX, (int)limb.SizeY, (int)limb.SizeZ };
        var count = Array.ConvertAll(size, n => (n + step - 1) / step);
        var stride = new[] { 1, count[0], count[0] * count[1] };
        var blocks = new int[stride[2] * count[2]];
        // 每个远景块取实际存在的表面颜色和法线，薄板、天线不因抽样丢失。
        for (int z = 0; z < size[2]; z++)
            for (int y = 0; y < size[1]; y++)
                for (int x = 0; x < size[0]; x++)
                {
                    if (!limb.IsSolid(x, y, z) || limb.GetColor(x, y, z) == 0) continue;
                    blocks[x / step + y / step * stride[1] + z / step * stride[2]] =
                        limb.GetColor(x, y, z) | (limb.GetNormal(x, y, z) << 8);
                }
        // 逐层合并同色、同法线、共面的矩形。保留浮雕、薄片和材质分界。
        for (int side = 0; side < 6; side++)
        {
            _starts[side] = faces.Count;
            int axis = side / 2, u = (axis + 1) % 3, v = (axis + 2) % 3, sign = (side & 1) == 0 ? 1 : -1;
            int width = count[u], height = count[v];
            var mask = new int[width * height];
            for (int plane = 0; plane < count[axis]; plane++)
            {
                bool edge = plane + sign < 0 || plane + sign >= count[axis];
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        var k = plane * stride[axis] + x * stride[u] + y * stride[v];
                        mask[y * width + x] = edge || blocks[k + sign * stride[axis]] == 0 ? blocks[k] : 0;
                    }
                float level = Math.Min(size[axis], (plane + (sign > 0 ? 1 : 0)) * step) - .5f;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int k = y * width + x, value = mask[k];
                        if (value == 0) continue;
                        int w = 1, h = 1;
                        while (x + w < width && mask[k + w] == value) w++;
                        while (y + h < height)
                        {
                            int j = 0;
                            while (j < w && mask[k + h * width + j] == value) j++;
                            if (j != w) break;
                            h++;
                        }
                        for (int j = 0; j < h; j++) Array.Clear(mask, k + j * width, w);
                        var corner = origin + Axes[axis] * level + Axes[u] * (x * step - .5f) + Axes[v] * (y * step - .5f);
                        var a = Axes[u] * (Math.Min(size[u], (x + w) * step) - x * step);
                        var b = Axes[v] * (Math.Min(size[v], (y + h) * step) - y * step);
                        vertices.Add(corner); vertices.Add(corner + a);
                        vertices.Add(corner + a + b); vertices.Add(corner + b);
                        int index = value >> 8;
                        var valid = VxlNormals.TryGet(limb.NormalType, index, out var nx, out var ny, out var nz);
                        int key = valid ? index : 256 + side;
                        if (!lookup.TryGetValue(key, out var id))
                        {
                            id = normals.Count;
                            lookup[key] = id;
                            var face = Axes[axis] * sign;
                            var normal = valid ? new Vector3(nx, ny, nz) : face;
                            normals.Add(normal);
                        }
                        faces.Add((id, (value & 255) * Levels));
                        int block = plane * stride[axis] + x * stride[u] + y * stride[v];
                        corners.Add(VoxelFinish.Corners(blocks, block, stride[u], stride[v],
                            sign * stride[axis], x, y, w, h, width, height, edge));
                        x += w - 1;
                    }
            }
        }
        _starts[6] = faces.Count;
        _vertices = vertices.ToArray();
        if (_vertices.Length > 0)
        {
            var min = _vertices[0];
            var max = min;
            foreach (var v in _vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
            for (var i = 0; i < 8; i++)
                _extents[i] = new Vector3((i & 1) == 0 ? min.X : max.X,
                    (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
        }
        _faces = faces.ToArray();
        _normals = normals.ToArray();
        _corners = corners.ToArray();
    }

    // 行向量约定。先执行 HVA，再统一缩放，最后由舰体的刚性姿态带动各部件。
    public static Matrix4x4 LimbMatrix(HvaTransform transform, float cellWidth)
    {
        var (tx, ty, tz) = transform.Translation3;
        var (ax, ay, az) = transform.Apply(1, 0, 0);
        var (bx, by, bz) = transform.Apply(0, 1, 0);
        var (cx, cy, cz) = transform.Apply(0, 0, 1);
        return new Matrix4x4(ax - tx, ay - ty, az - tz, 0, bx - tx, by - ty, bz - tz, 0,
            cx - tx, cy - ty, cz - tz, 0, tx, ty, tz, 1) * Matrix4x4.CreateScale(cellWidth / VoxelSprite.VoxelsPerCell);
    }

    // X、Y 为屏幕像素，Z 沿相机视线。船体、舰桥、甲板飞机共用深度缓冲。
    public static Matrix4x4 Projection(float x, float y, float depth, float range) => new(
        1, 0.5f, 0.5f / range, 0,
       -1, 0.5f, 0.5f / range, 0,
        0, -Vertical, 0.5f / (Vertical * range), 0,
        x, y, depth / range, 1);

    private ModelVertex Vertex(Vector3 point, Vector3 normal, int offset, uint ao, bool filtered = false)
    {
        int row = offset / Levels;
        // AO 的符号仅标记重建区域，顶点着色器在插值前取回绝对值。
        var paint = _materials[row];
        return new(point, normal, new Vector4(paint.Albedo, paint.Gloss), new Vector2(row, (ao + 1) / (filtered ? -256f : 256f)));
    }

    // 顶点和索引常驻显存，每个姿态只更新矩阵、光源和透明度。
    private DxRenderer.Geometry BuildBoxes(DxRenderer device)
    {
        var points = new ModelVertex[_vertices.Length];
        var indices = new int[6 * _faces.Length];
        for (int side = 0; side < 6; side++)
            for (int f = _starts[side]; f < _starts[side + 1]; f++)
            {
                int p = f * 4, k = f * 6;
                var face = _faces[f];
                var ao = _corners[f];
                for (int corner = 0; corner < 4; corner++)
                    points[p + corner] = Vertex(_vertices[p + corner], _normals[face.Normal], face.Color, (ao >> (8 * corner)) & 255);
                int b = p + ((side & 1) == 0 ? 3 : 1), d = p + ((side & 1) == 0 ? 1 : 3);
                indices[k] = p; indices[k + 1] = b; indices[k + 2] = p + 2;
                indices[k + 3] = p; indices[k + 4] = p + 2; indices[k + 5] = d;
            }
        return device.UploadModel(this, points, indices, _palette);
    }

    internal void Draw(Matrix4x4 model, Matrix4x4 projection, float alpha, float flash, bool rounded, in UnitLight lighting)
    {
        if (_faces.Length == 0 || !Matrix4x4.Invert(model, out var inverse)) return;
        var device = DxRenderer.Current;
        var mesh = GeometryFor(device, rounded);
        device.DrawModel(mesh, model, projection, inverse, _brightness, alpha, flash, lighting);
    }

    // 在地图载入时创建与实际绘制共用的网格，不提交模型绘制命令。
    public void PrepareGeometry()
    {
        var device = DxRenderer.Current;
        if (_faces.Length > 0) _ = GeometryFor(device, UseContour(1f));
        var far = Detail(.5f);
        if (far._faces.Length > 0) _ = far.GeometryFor(device, false);
    }

    private DxRenderer.Geometry GeometryFor(DxRenderer device, bool rounded)
    {
        if (_owner != device)
        {
            _owner = device;
            _boxMesh = _roundMesh = null;
        }
        return rounded && CanSmooth()
            ? _roundMesh ??= new Contour(this).Upload(this, device)
            : _boxMesh ??= BuildBoxes(device);
    }
}

public sealed partial class SpriteRenderer
{
    public void BeginWaterMask() => DrawList.WaterPass = 1;
#if NEX_BETA
    // Non-depth sprite mesh. SpriteDepth(0) selects the read-only water stencil (3 * 3).
    public void BeginWaterOverlay() => DrawList.WaterPass = 3;
#endif
    public void BeginUnderwater(float originX, float originY, float tileHeight, float time, bool wreck=false)
    {
        DrawList.Ocean = new Vector4(originX, originY, tileHeight, time);
        DrawList.SubmergedWreck = wreck;
        DrawList.WaterPass = 2;
    }
    public void EndWaterMask() => DrawList.WaterPass = 0;
    public void DrawVoxels(VoxelSurface surface, Matrix4x4 model, Matrix4x4 projection, float alpha, float flash, UnitLight lighting = default)
    {
        var scale = new Vector3(model.M11, model.M12, model.M13).Length();
        surface.Detail(scale).Draw(model, projection, alpha, flash, VoxelSurface.UseContour(scale), lighting);
    }
}
#endif
