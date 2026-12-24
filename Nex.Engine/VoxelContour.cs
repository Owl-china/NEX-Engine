#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Nex.Engine.Native;
using Nex.VxlGeometry;

namespace Nex.Engine;

public sealed partial class VoxelSurface
{
    private static readonly bool Smooth = VoxelFinish.Enabled &&
        Environment.GetEnvironmentVariable("NEX_VOXEL_SMOOTH") != "0";
    private static readonly bool AdaptivePanels = Environment.GetEnvironmentVariable("NEX_VXL_PANELS") != "0";
    private static readonly bool Slopes = Environment.GetEnvironmentVariable("NEX_VXL_SLOPES") != "0";
    // 只在近景重建细网格。按实际外表面积限制超大型 MOD 的临时内存。
    private bool? _canSmooth;
    private bool CanSmooth()
    {
        if (_canSmooth is bool cached) return cached;
        int cells = 0;
        for (int f = 0; f < _faces.Length && cells <= 160000; f++)
        {
            var span = Vector3.Round(_vertices[4 * f + 2] - _vertices[4 * f]);
            cells += (int)(span.X * span.Y + span.Y * span.Z + span.Z * span.X);
        }
        _canSmooth = cells is > 0 and <= 160000;
        return _canSmooth.Value;
    }

    // 复用原始外表面。先把长边还原到整数网格，避免合并矩形的 T 形接点在松弛后裂开。
    // 同一位置只有一个几何点，不同涂装可用各自的颜色。HVA、炮口和包围盒仍取自原始模型。
    private sealed class Contour
    {

        private readonly DxRenderer.ModelVertex[] _vertices;
        private readonly int[] _indices;

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal Contour(VoxelSurface source)
        {
            const int yStep = 256, zStep = 65536;
            var bounds = source._limb.Bounds;
            var origin = new Vector3(bounds[0], bounds[1], bounds[2]) - new Vector3(.5f);
            var ids = new Dictionary<int, int>();
            var points = new List<Vector3>();
            var authored = new List<Vector3>();
            var quads = new List<Quad>();
            int Point(int key, Vector3 normal)
            {
                if (!ids.TryGetValue(key, out int i))
                {
                    ids.Add(key, i = points.Count);
                    points.Add(new Vector3(key & 255, key >> 8 & 255, key >> 16));
                    authored.Add(Vector3.Zero);
                }
                authored[i] += normal;
                return i;
            }

            int[] strides = { 1, yStep, zStep };
            for (int side = 0; side < 6; side++)
            {
                int u = (side / 2 + 1) % 3, v = (side / 2 + 2) % 3;
                int du = strides[u], dv = strides[v];
                for (int f = source._starts[side]; f < source._starts[side + 1]; f++)
                {
                    var corner = source._vertices[f * 4];
                    var p = Vector3.Round(corner - origin);
                    int start = (int)p.X + (int)p.Y * yStep + (int)p.Z * zStep;
                    var span = Vector3.Round(source._vertices[f * 4 + 2] - corner);
                    var face = source._faces[f];
                    var normal = source._normals[face.Normal];
                    for (int y = 0; y < (int)span[v]; y++)
                        for (int x = 0; x < (int)span[u]; x++)
                        {
                            int k = start + x * du + y * dv;
                            int a = Point(k, normal), b = Point(k + du, normal);
                            int c = Point(k + du + dv, normal), d = Point(k + dv, normal);
                            quads.Add((side & 1) == 0 ? new(a, b, c, d, face.Color) : new(a, d, c, b, face.Color));
                        }
                }
            }

            var grid = points.ToArray();
            var position = (Vector3[])grid.Clone();
            var sum = new Vector3[grid.Length];
            var degree = new int[grid.Length];
            var limit = new Vector3[grid.Length];
            var faces = quads.ToArray();
            foreach (var q in faces)
            {
                var n = Vector3.Cross(grid[q.B] - grid[q.A], grid[q.D] - grid[q.A]);
                sum[q.A] += n; sum[q.B] += n; sum[q.C] += n; sum[q.D] += n;
                degree[q.A] += 2; degree[q.B] += 2; degree[q.C] += 2; degree[q.D] += 2;
            }
            // 轴向一步就碰到相反表面的部位多为天线、旋翼或薄片，限制该方向收缩。
            foreach (var pair in ids)
            {
                int i = pair.Value;
                limit[i] = new Vector3(.39f);
                for (int axis = 0; axis < 3; axis++)
                {
                    int sign = Math.Sign(sum[i][axis]);
                    if (sign == 0 || grid[i][axis] - sign is < 0 or > 255) continue;
                    if (ids.TryGetValue(pair.Key - sign * strides[axis], out int other)
                        && sign * sum[other][axis] < 0) limit[i][axis] = .095f;
                }
            }

            // 有界的拉普拉斯松弛。每次只用上一轮的坐标，防止遍历方向影响左右对称性。
            for (int pass = 0; pass < 3; pass++)
            {
                Array.Clear(sum);
                foreach (var q in faces)
                {
                    var ac = position[q.A] + position[q.C];
                    var bd = position[q.B] + position[q.D];
                    sum[q.A] += bd; sum[q.C] += bd; sum[q.B] += ac; sum[q.D] += ac;
                }
                for (int i = 0; i < position.Length; i++)
                {
                    var next = Vector3.Lerp(position[i], sum[i] / degree[i], .59f);
                    position[i] = grid[i] + Vector3.Clamp(next - grid[i], -limit[i], limit[i]);
                }
            }

            // 在原始边界上检测连续台阶。只替换已拟合坐标，材质分界、HVA 原点不动。
            var ramps = Slopes ? Staircase.Reconstruct(grid, faces, position, limit) : null;
            PanelRefinement? panels = null;
            if (ramps != null && AdaptivePanels && faces.Length >= 96)
            {
                var metals = new Vector3[256];
                for (int row = 0; row < source._materials.Length; row++)
                {
                    var paint = source._materials[row];
                    if (paint.Steel > 100) metals[row] = paint.Albedo;
                }
                panels = PanelRefinement.Build(faces, position.Length, metals, Levels);
                panels?.Align(faces, grid, position, limit);
            }

            // 用松弛后的面面积加权求共享法线，再混入素材的原始法线，保留装甲纹理。
            Array.Clear(sum);
            foreach (var q in faces)
            {
                var n = Vector3.Cross(position[q.C] - position[q.A], position[q.D] - position[q.B]);
                sum[q.A] += n; sum[q.B] += n; sum[q.C] += n; sum[q.D] += n;
            }
            // 斜面交界的法线只在相近的方向之间过渡，保留大角度的装甲折线。
            var region = ramps == null ? null : SurfaceFairing.ShadingRegion(faces, ramps);
            if (region != null) Staircase.FilterNormals(faces, region, sum);
            var normals = new Vector3[grid.Length];
            var ao = new uint[grid.Length];
            // 共享面已累加完毕，各分区独立生成法线与遮蔽，薄小部件直接在当前线程计算。
            int jobs = Math.Clamp(grid.Length / 4096, 1, Math.Clamp(Environment.ProcessorCount - 1, 1, 8));
            void Finish(int part)
            {
                for (int i = grid.Length * part / jobs; i < grid.Length * (part + 1) / jobs; i++)
                {
                    bool ramp = ramps != null && ramps[i];
                    bool continuous = region != null && region[i];
                    var n = continuous ? sum[i] : sum[i] + .68f * authored[i];
                    n = n.LengthSquared() < .00001f ? Vector3.UnitZ : Vector3.Normalize(n);
                    // 用八面体坐标量化方向。保持上版材质反光的量化精度。
                    var oct = n / (MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z));
                    if (oct.Z < 0)
                        oct = new(MathF.CopySign(1 - MathF.Abs(oct.Y), oct.X),
                                  MathF.CopySign(1 - MathF.Abs(oct.X), oct.Y), oct.Z);
                    const int steps = 8;
                    int sx = (int)MathF.Round(oct.X * steps), sy = (int)MathF.Round(oct.Y * steps);
                    var snapped = new Vector3(sx, sy, steps - Math.Abs(sx) - Math.Abs(sy));
                    if (snapped.Z < 0)
                        snapped = new(MathF.CopySign(steps - Math.Abs(sy), sx), MathF.CopySign(steps - Math.Abs(sx), sy), snapped.Z);
                    normals[i] = continuous ? n : Vector3.Normalize(snapped);
                    // 拟合位移不是凹槽，不能把它当成遮蔽，否则会重新出现逐级暗纹。
                    float bend = ramp ? 0 : Vector3.Dot(n, position[i] - grid[i]);
                    ao[i] = (uint)Math.Clamp(215 - bend * (bend > 0 ? 225 : 23), 112, 233);
                }
            }
            if (jobs == 1) Finish(0);
            else System.Threading.Tasks.Parallel.For(0, jobs, Finish);
            panels?.Filter(faces, position, normals);
            var vertices = new List<DxRenderer.ModelVertex>(grid.Length);
            var seams = new Dictionary<long, int>();
            int Vertex(int i, int color)
            {
                long key = ((long)i << 16) | (uint)color;
                if (seams.TryGetValue(key, out int index)) return index;
                seams.Add(key, index = vertices.Count);
                uint light = ao[i];
                panels?.Shade(i, ref color, ref light);
                vertices.Add(source.Vertex(position[i] + origin, normals[i], color, light, region != null && region[i]));
                return index;
            }
            _indices = new int[faces.Length * 6];
            int offset = 0;
            foreach (var q in faces)
            {
                int a = Vertex(q.A, q.Color), b = Vertex(q.B, q.Color);
                int c = Vertex(q.C, q.Color), d = Vertex(q.D, q.Color);
                // 取较短的对角线，处理松弛后不再共面的四边形。窗口 Y 翻转，反转绕序。
                if (Vector3.DistanceSquared(position[q.A], position[q.C]) >
                    Vector3.DistanceSquared(position[q.B], position[q.D])) (a, b, c, d) = (b, c, d, a);
                _indices[offset++] = a; _indices[offset++] = c; _indices[offset++] = b;
                _indices[offset++] = a; _indices[offset++] = d; _indices[offset++] = c;
            }
            _vertices = vertices.ToArray();
        }
        internal DxRenderer.Geometry Upload(VoxelSurface source, DxRenderer device)
            => device.UploadModel(source, _vertices, _indices, source._palette);
    }
}
#endif
