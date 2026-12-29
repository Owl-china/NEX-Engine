using System;
using System.Numerics;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    internal readonly record struct Vertex(float X, float Y, float Z, float U, float V, uint Color);
    private readonly record struct Range(int Image, int Start, int Blend, int Depth);
    private Vertex[] _points = new Vertex[8192];
    private int[] _faces = new int[12288];
    private Range[] _ranges = new Range[256];
    private int _vertices, _indices, _calls;
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);

    private void Reserve(int id, int v, int i, int depth = 0)
    {
        if (_modelCount != 0) FlushModels();
        if (_glowCount != 0) FlushGlows();
        if (_vertices > 65536) Flush();
        depth = SpriteDepth(depth);
        if (_calls == 0 || _ranges[_calls - 1].Image != id || _ranges[_calls - 1].Blend != BlendMode || _ranges[_calls - 1].Depth != depth)
        {
            if (_calls == _ranges.Length) Array.Resize(ref _ranges, _calls * 2);
            _ranges[_calls++] = new Range(id, _indices, BlendMode, depth);
        }
        if (_vertices + v > _points.Length) Array.Resize(ref _points, Math.Max(_points.Length * 2, _vertices + v));
        if (_indices + i > _faces.Length) Array.Resize(ref _faces, Math.Max(_faces.Length * 2, _indices + i));
    }
    internal void Quad(int id, Vertex a, Vertex b, Vertex c, Vertex d)
    {
        // 包括倾斜、翻转和负宽高的四边形。只排除四角都在同一裁剪边以外的情况。
        if (a.X < 0 && b.X < 0 && c.X < 0 && d.X < 0 ||
            a.Y < 0 && b.Y < 0 && c.Y < 0 && d.Y < 0 ||
            a.X > _width && b.X > _width && c.X > _width && d.X > _width ||
            a.Y > _height && b.Y > _height && c.Y > _height && d.Y > _height) return;
#if NEX_BETA
        if (_windWriting || _windDebris)
        {
            // No depth test for ordinary sprite quads. Keep the existing vertex
            // stride and batching by carrying ground depth in the unused Z lane.
            float value = id == 0 ? WindSurfaceZ : .5f * WindZ;
            a = a with { Z = value }; b = b with { Z = value };
            c = c with { Z = value }; d = d with { Z = value };
        }
#endif
        Reserve(id, 4, 6);
        int p = _vertices;
        _points[p] = a; _points[p + 1] = b; _points[p + 2] = c; _points[p + 3] = d;
        _vertices += 4;
        _faces[_indices++] = p; _faces[_indices++] = p + 1; _faces[_indices++] = p + 2;
        _faces[_indices++] = p; _faces[_indices++] = p + 2; _faces[_indices++] = p + 3;
    }
    // 小粒子与光晕反复使用同一组分段角。保留末点在 2π 处的原始浮点舍入。
    private static readonly (float Sin, float Cos)[][] FanRings = BuildFanRings();
    private static readonly (float Sin, float Cos)[] GlowRing = FanRings[28];

    private static (float, float)[][] BuildFanRings()
    {
        var rings = new (float, float)[33][];
        for (int i = 1; i < rings.Length; i++) rings[i] = Ring(i);
        return rings;
    }

    internal static ReadOnlySpan<(float Sin, float Cos)> CachedFan(int segments) =>
        (uint)segments < (uint)FanRings.Length ? FanRings[segments] : default;

    private static (float, float)[] Ring(int segments)
    {
        var ring = new (float, float)[segments];
        for (int i = 1; i <= segments; i++)
            ring[i - 1] = MathF.SinCos(i * MathF.Tau / segments);
        return ring;
    }

    // 共享圆心与相邻边缘点。最后一点仍按原角度求值，保留浮点舍入与三角形顺序。
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    internal void Fan(float x, float y, float rx, float ry, uint center, uint rim, int segments)
    {
        if (x + MathF.Abs(rx) < 0 || x - MathF.Abs(rx) > _width ||
            y + MathF.Abs(ry) < 0 || y - MathF.Abs(ry) > _height) return;
        if (segments == 28 && _useGlow)
        {
            QueueGlow(new Glow(x, y, rx, ry, center, rim));
            return;
        }
        var ring = CachedFan(segments);
        Reserve(0, checked(segments + 2), checked(3 * segments));
        int origin = _vertices;
        _points[_vertices++] = new Vertex(x, y, 0, 0, 0, center);
        _points[_vertices++] = new Vertex(x + rx, y, 0, 0, 0, rim);
        for (int i = 1; i <= segments; i++)
        {
            var (sin, cos) = ring.IsEmpty ? MathF.SinCos(i * MathF.Tau / segments) : ring[i - 1];
            _faces[_indices++] = origin;
            _faces[_indices++] = _vertices - 1;
            _faces[_indices++] = _vertices;
            _points[_vertices++] = new Vertex(x + rx * cos, y + ry * sin, 0, 0, 0, rim);
        }
    }

    internal void Triangle(Vertex a, Vertex b, Vertex c)
    {
        Reserve(0, 3, 3);
        _faces[_indices++] = _vertices; _points[_vertices++] = a;
        _faces[_indices++] = _vertices; _points[_vertices++] = b;
        _faces[_indices++] = _vertices; _points[_vertices++] = c;
    }
    internal void Mesh(float[] xyz, uint[] colors, int[] indices, int count, int texture, float[]? uv, bool depth, bool equal, float surfaceZ = 0)
    {
        if (count <= 0) return;
        // 海面索引量大，批量找最大顶点。泡沫是稀疏子集，不能由三角形数反推。
        int max = -1, cursor = 0;
        if (Vector.IsHardwareAccelerated && count >= Vector<int>.Count)
        {
            var peaks = new Vector<int>(-1);
            for (; cursor <= count - Vector<int>.Count; cursor += Vector<int>.Count)
                peaks = Vector.Max(peaks, new Vector<int>(indices, cursor));
            for (int lane = 0; lane < Vector<int>.Count; lane++) max = Math.Max(max, peaks[lane]);
        }
        for (; cursor < count; cursor++) max = Math.Max(max, indices[cursor]);
        int n = max + 1;
        Reserve(texture, n, count, depth ? (equal ? 2 : 1) : 0);
        var batch = new MeshCopy(_points, _faces, xyz, colors, indices, uv, n, count, _vertices, _indices, depth, surfaceZ);
        if (n >= 16384 && Workers > 1) Parallel.For(0, Workers, batch.Part);
        else batch.Pack(0, 1);
        _vertices += n; _indices += count;
    }

    // 普通小网格直接在当前线程打包。只有大网格才需要为 Parallel.For 创建委托。
    // 两条路径在返回前都完成复制，调用者下一批可以立即复用输入数组。
    internal readonly struct MeshCopy(Vertex[] _points, int[] _faces, float[] xyz, uint[] colors, int[] indices,
        float[]? uv, int n, int count, int first, int start, bool depth, float surfaceZ)
    {
        internal void Part(int part) => Pack(part, Workers);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        internal void Pack(int part, int parts)
        {
            int stride = depth ? 3 : 2;
                int end = n * (part + 1) / parts;
                for (int i = n * part / parts; i < end; i++)
                    _points[first + i] = new Vertex(xyz[stride * i], xyz[stride * i + 1], depth ? xyz[stride * i + 2] : surfaceZ,
                        uv == null ? 0 : uv[i * 2], uv == null ? 0 : uv[i * 2 + 1], colors[i]);
                int limit = count * (part + 1) / parts;
                int index = count * part / parts;
                if (first == 0)
                {
                    Array.Copy(indices, index, _faces, start + index, limit - index);
                    return;
                }
                if (Vector.IsHardwareAccelerated)
                {
                    var offset = new Vector<int>(first);
                    for (; index <= limit - Vector<int>.Count; index += Vector<int>.Count)
                        (new Vector<int>(indices, index) + offset).CopyTo(_faces, start + index);
                }
                for (; index < limit; index++) _faces[start + index] = first + indices[index];
            }
    }

    private Page Stream<T>(T[] values, int count, out int offset, out uint length) where T : unmanaged
    {
        int size = checked(count * sizeof(T));
        var page = _frame.Allocate(size, 16, out offset);
        fixed (T* src = values) Buffer.MemoryCopy(src, page.Data + offset, size, size);
        length = (uint)size;
        return page;
    }

    private int SpriteDepth(int depth) => WaterPass == 2 ? 6 : depth + WaterPass * 3;

    private Pass BindSprite(int image, ref int sampler)
    {
        if (image == 0) return Pass.Solid;
#if NEX_BETA
        if (image == GroundBatch)
        {
            _cmd.SetGraphicsRootDescriptorTable(6, _srv.Gpu(0));
            if (sampler != 0) _cmd.SetGraphicsRootDescriptorTable(3, _samplers.Gpu(sampler = 0));
            return Pass.Ground;
        }
#endif
        var picture = _images[image];
#if NEX_BETA
        BindTone(picture.Tone);
#endif
        if (sampler != picture.Sampler)
            _cmd.SetGraphicsRootDescriptorTable(3, _samplers.Gpu(sampler = picture.Sampler));
        _cmd.SetGraphicsRootDescriptorTable(2, picture.View);
        if (image == picture.SilhouetteId) return Pass.Silhouette;
        return picture.IsScreen ? Pass.Screen : Pass.Surface;
    }

#if NEX_BETA
    private bool _fixedVisible, _markingLight, _testingLight, _lightActors;

    internal void FixedLight(int id, Vector4 rect, Vector4 uv)
    {
        float x=rect.X,y=rect.Y,r=x+rect.Z,b=y+rect.W;
        if (x>=_width || y>=_height || r<=0 || b<=0) return;
        Flush();
        _fixedVisible = _markingLight = true;
        _cmd.OMSetStencilRef(3);
        Quad(id,new(x,y,0,uv.X,uv.Y,uint.MaxValue),new(r,y,0,uv.Z,uv.Y,uint.MaxValue),
            new(r,b,0,uv.Z,uv.W,uint.MaxValue),new(x,b,0,uv.X,uv.W,uint.MaxValue));
        FlushBatches(Pass.Coverage);
        _cmd.OMSetStencilRef(1);
        _markingLight = false;
    }

    internal void SetLightingPass(bool lighting, bool foreground)
    {
        if (!_fixedVisible || (_testingLight == lighting && _lightActors == foreground)) return;
        Flush();
        _testingLight = lighting;
        _lightActors = foreground;
    }

    // Flush before changing pose constants. Each lighting draw owns one quad.
    internal void LightQuad(int id, bool terrain, Vector4 rect, Vector4 view, Vector4 cloud, Vector4 sun)
        => EffectQuad(id, terrain ? Pass.CliffLight : Pass.Sunlight, rect, view, cloud, sun);

    private void EffectQuad(int id, Pass pass, Vector4 rect, Vector4 view, Vector4 cloud, Vector4 sun, Vector4 surface = default, int auxiliary = 0)
    {
        Flush();
        if (auxiliary != 0) _cmd.SetGraphicsRootDescriptorTable(5, _images[auxiliary].View);
        var pose = new Pose(default,default,view,cloud,sun,surface,default);
        _cmd.SetGraphicsRoot32BitConstants(1,pose,0);
        float x=rect.X,y=rect.Y,r=x+rect.Z,b=y+rect.W;
        Quad(id,new(x,y,0,0,0,0),new(r,y,0,1,0,0),new(r,b,0,1,1,0),new(x,b,0,0,1,0));
        FlushBatches(pass);
    }
#endif
    internal void Flush() => FlushBatches(null);
    private void FlushBatches(Pass? lighting)
    {
        if (_modelCount != 0) FlushModels();
        if (_glowCount != 0) FlushGlows();
        if (_calls == 0) return;
#if NEX_BETA
        if (_windDebris)
        {
            _cmd.SetGraphicsRootDescriptorTable(5, _windSurface!.View);
            lighting = Pass.WindDebris;
        }
#endif
        var vb = Stream(_points, _vertices, out int v, out uint vbSize);
        var ib = Stream(_faces, _indices, out int x, out uint ibSize);
        _cmd.IASetVertexBuffers(0, new VertexBufferView(vb.Address + (ulong)v, vbSize, (uint)sizeof(Vertex)));
        _cmd.IASetIndexBuffer(ib.Address + (ulong)x, ibSize, Format.R32_UInt);
        int sampler = -1;
        for (int i = 0; i < _calls; i++)
        {
            var r = _ranges[i];
            int end = i + 1 == _calls ? _indices : _ranges[i + 1].Start;
            var pass = BindSprite(r.Image, ref sampler);
            Pipeline(lighting ?? pass, r.Blend, r.Depth);
            _cmd.DrawIndexedInstanced((uint)(end - r.Start), 1, (uint)r.Start, 0, 0);
#if NEX_BETA
            // Reuse the visible actor geometry and sampler, including the wind
            // target. Only solid parts of a sprite can cover the protected rock.
            if (_lightActors && lighting == null && pass == Pass.Surface && r.Blend == 0 && r.Depth == 0)
            {
                Pipeline(Pass.Coverage);
                _cmd.DrawIndexedInstanced((uint)(end - r.Start), 1, (uint)r.Start, 0, 0);
            }
#endif
        }
        _calls = _indices = _vertices = 0;
    }

    private ID3D12Resource Immutable<T>(T[] data, ResourceStates state) where T : unmanaged
    {
        LimitUploads();
        var page = Stream(data, data.Length, out int offset, out uint size);
        var gpu = _device.CreateCommittedResource(HeapType.Default, ResourceDescription.Buffer(size), ResourceStates.CopyDest);
        _cmd.CopyBufferRegion(gpu, 0, page.Buffer, (ulong)offset, size);
        _cmd.ResourceBarrierTransition(gpu, ResourceStates.CopyDest, state);
        return gpu;
    }

    internal readonly record struct ModelVertex(Vector3 Point, Vector3 Normal, Vector4 Paint, Vector2 Meta);
    // The normal transform uses three rows. Reuse the fourth register for water
    // coordinates so the root signature and the lighting pass keep their layout.
    internal Vector4 Ocean;
    internal bool SubmergedWreck;
    private readonly record struct NormalRows(Vector4 X, Vector4 Y, Vector4 Z, Vector4 Water);
    private readonly record struct Pose(Matrix4x4 Transform, NormalRows Normal, Vector4 Sun, Vector4 Parameters, Vector4 Flags,
        Vector4 LocalDirection, Vector4 Radiance);
    internal sealed class Geometry : IDisposable
    {
        internal readonly ID3D12Resource Vb, Ib;
        internal readonly VertexBufferView Vertices;
        internal readonly IndexBufferView Indices;
        internal readonly Picture Palette;
        internal readonly int Count;
        internal readonly Vector3 _center, _radius;
        internal readonly Format IndexFormat;

        // 用最终网格（含平滑轮廓）的局部包围盒计算各轴投影半径。
        // 不依赖单位脚点，炮塔、炮管、舰体和旋翼各用自己的完整姿态。
        internal bool Outside(in Matrix4x4 transform, int width, int height)
        {
            var center = Vector3.Transform(_center, transform);
            var dx = MathF.Abs(transform.M11) * _radius.X + MathF.Abs(transform.M21) * _radius.Y
                + MathF.Abs(transform.M31) * _radius.Z + 1;
            var dy = MathF.Abs(transform.M12) * _radius.X + MathF.Abs(transform.M22) * _radius.Y
                + MathF.Abs(transform.M32) * _radius.Z + 1;
            return center.X + dx < 0 || center.X - dx > width || center.Y + dy < 0 || center.Y - dy > height;
        }
        internal Geometry(DxRenderer owner, ModelVertex[] vertices, int[] indices, uint[] palette)
        {
            Vb = owner.Immutable(vertices, ResourceStates.VertexAndConstantBuffer);
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            foreach (ref readonly var vertex in vertices.AsSpan())
            {
                lo = Vector3.Min(lo, vertex.Point);
                hi = Vector3.Max(hi, vertex.Point);
            }
            _center = (lo + hi) * .5f;
            _radius = (hi - lo) * .5f;
            if (vertices.Length <= 65535)
            {
                var compact = new ushort[indices.Length];
                for (int i = 0; i < compact.Length; i++) compact[i] = checked((ushort)indices[i]);
                Ib = owner.Immutable(compact, ResourceStates.IndexBuffer);
                IndexFormat = Format.R16_UInt;
            }
            else
            {
                Ib = owner.Immutable(indices, ResourceStates.IndexBuffer);
                IndexFormat = Format.R32_UInt;
            }
            Count = indices.Length;
            Vertices = new(Vb.GPUVirtualAddress, (uint)(vertices.Length * sizeof(ModelVertex)), (uint)sizeof(ModelVertex));
            Indices = new(Ib.GPUVirtualAddress, (uint)(Count * (IndexFormat == Format.R16_UInt ? 2 : 4)), IndexFormat);
            fixed (uint* p = palette) Palette = owner.Image(32, 256, p);
        }
        public void Dispose() { Palette.Dispose(); Ib.Dispose(); Vb.Dispose(); }
    }

    private int _frameNumber;
    private readonly List<(WeakReference<object> Owner, Geometry Mesh)> _meshes = new();
    internal Geometry UploadModel(object owner, ModelVertex[] vertices, int[] indices, uint[] palette)
    {
        var mesh = new Geometry(this, vertices, indices, palette);
        _meshes.Add((new WeakReference<object>(owner), mesh));
        return mesh;
    }
    // 游戏切换地图后，美术资源可能失去引用。仅在渲染线程释放对应缓冲。
    private void CollectMeshes()
    {
        for (int i = _meshes.Count - 1; i >= 0; i--)
        {
            var entry = _meshes[i];
            if (entry.Owner.TryGetTarget(out _)) continue;
            _frame.Pending.Add(entry.Mesh);
            _meshes.RemoveAt(i);
        }
    }

    internal void DrawModel(Geometry mesh, Matrix4x4 model, Matrix4x4 projection, Matrix4x4 inverse,
        float brightness, float alpha, float flash, in UnitLight lighting)
    {
        var transform = model * projection;
#if NEX_BETA
        // Only defer bounds testing once a long contiguous run has formed.
        bool defer = _modelCount >= 63 && _modelMesh == mesh && !_windWriting && PrepareCompact();
        if (!defer && mesh.Outside(transform, _width, _height)) return;
#else
        if (mesh.Outside(transform, _width, _height)) return;
#endif
        if (_calls != 0 || _glowCount != 0) Flush();
        // 棋盘和素材预览没有战场光源，使用同一着色器的白昼光照。
        var light = lighting.Sun.Z > 0 ? lighting : new UnitLight(SceneLight.UnitSun, 1, Vector3.UnitZ, Vector3.Zero);
        var normal = new NormalRows(
            new(inverse.M11, inverse.M21, inverse.M31, 0),
            new(inverse.M12, inverse.M22, inverse.M32, 0),
            new(inverse.M13, inverse.M23, inverse.M33, 0),
#if NEX_BETA
            // Water projection and thermal reflection are mutually exclusive.
            // Keep wind depth, tint and the shared instance stride unchanged.
            WaterPass == 2 ? Ocean : new Vector4(light.Melt,0,0));
#else
            WaterPass == 2 ? Ocean : default);
#endif
        var pose = new Pose(transform, normal,
            new(light.Sun, SceneLight.Alpha),
            new(SceneLight.LevelScale, brightness, flash, MathF.Floor(Math.Clamp(alpha, 0f, 1f) * 255) / 255),
            new(WaterPass == 2 ? (SubmergedWreck ? 2 : 1) : 0, light.Direct, 0, 0),
#if NEX_BETA
            new(light.LocalDirection, 0), new(light.Radiance, light.ArmorTint));
#else
            new(light.LocalDirection, 0), new(light.Radiance, 0));
#endif
#if NEX_BETA
        if (_windWriting) pose = WithWindDepth(pose, projection);
#endif
        int depth = WaterPass == 2 ? 6 : WaterPass * 3 + 1;
        var cull = model.GetDeterminant() < 0 ? CullMode.Back : CullMode.Front;
        // 不重排透明物体，仅连续相同网格、材质、光照及深度状态可以共用一次提交。
        if (_modelCount != 0 && (_modelMesh != mesh || _modelBlend != BlendMode ||
            _modelDepth != depth || _modelCull != cull || _modelPose.Flags != pose.Flags ||
            _modelPose.Parameters != pose.Parameters || _modelPose.Sun != pose.Sun ||
            _modelPose.LocalDirection != pose.LocalDirection || _modelPose.Radiance != pose.Radiance ||
            _modelPose.Normal.Water != pose.Normal.Water))
            FlushModels();
#if NEX_BETA
        if (defer && _modelCount == 0 && mesh.Outside(transform, _width, _height)) return;
#endif
        if (_modelCount == 0)
        {
            _modelMesh = mesh;
            _modelPose = pose;
            _modelBlend = BlendMode;
            _modelDepth = depth;
            _modelCull = cull;
        }
        else
        {
            if (_modelCount == 1) _instances[0] = new(_modelPose);
            if (_modelCount == _instances.Length) Array.Resize(ref _instances, _modelCount * 2);
            _instances[_modelCount] = new(pose);
        }
        _modelCount++;
#if NEX_BETA
        if (_modelCount == BatchLanes && defer) FlushModels();
#endif
    }

    // VoxelGroup 按 7 个 float4 读取。单件仍走原根常量路径，无实例上传。
    private readonly record struct ModelInstance(Matrix4x4 Transform, Vector4 X, Vector4 Y, Vector4 Z)
    {
        internal ModelInstance(in Pose p) : this(p.Transform, p.Normal.X, p.Normal.Y, p.Normal.Z) { }
    }
    private ModelInstance[] _instances = new ModelInstance[16];
    private int _modelCount, _modelBlend, _modelDepth;
    private Geometry? _modelMesh;
    private Pose _modelPose;
    private CullMode _modelCull;

    private void FlushModels()
    {
        var mesh = _modelMesh!;
#if NEX_BETA
        bool indirect = _modelCount >= 64 && _modelCount <= BatchLanes && !_windWriting && PrepareCompact();
#endif
        if (_modelCount > 1)
        {
            var page = Stream(_instances, _modelCount, out int offset, out _);
            ulong address = page.Address + (ulong)offset;
#if NEX_BETA
            if (indirect)
            {
                Compact(_modelCompute!, address, address, address, new(mesh._center, 0),
                    new(mesh._radius, 0), new(_modelCount, mesh.Count, _width, _height), 1);
                address = _compactData!.GPUVirtualAddress;
            }
#endif
            _cmd.SetGraphicsRootShaderResourceView(4, address);
        }
        _cmd.SetGraphicsRoot32BitConstants(1, _modelPose, 0);
        _cmd.IASetVertexBuffers(0, mesh.Vertices);
        _cmd.IASetIndexBuffer(mesh.Indices);
        _cmd.SetGraphicsRootDescriptorTable(2, mesh.Palette.View);
        Pipeline(Pass.Voxel, _modelBlend, _modelDepth, _modelCull, instanced: _modelCount > 1);
#if NEX_BETA
        if (indirect) _cmd.ExecuteIndirect(_indexed!, 1, _compactArgs!, 0, null, 0);
        else
#endif
        {
            _cmd.DrawIndexedInstanced((uint)mesh.Count, (uint)_modelCount, 0, 0, 0);
        }
        _modelCount = 0;
        _modelMesh = null;
    }
}

