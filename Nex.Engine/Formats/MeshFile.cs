using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Nex.Engine.Formats;

/// <summary>
/// mesh 材质：基础色（0~1）与可选贴图。
/// 与原版调色板无关，颜色直接来自 glTF 的 baseColorFactor / baseColorTexture。
/// </summary>
public sealed class MeshMaterial
{
    public MeshMaterial(float r, float g, float b, DecodedImage? texture = null)
    {
        R = r;
        G = g;
        B = b;
        Texture = texture;
    }

    public float R { get; }

    public float G { get; }

    public float B { get; }

    public DecodedImage? Texture { get; }

    /// <summary>glTF 切线空间法线。RGB 是线性方向数据，不能按底色做伽马转换。</summary>
    public DecodedImage? NormalTexture { get; init; }
    public float NormalScale { get; init; } = 1f;

    public MeshMaterial WithBaseTexture(DecodedImage texture)
        => new(R, G, B, texture) { NormalTexture = NormalTexture, NormalScale = NormalScale };

    /// <summary>没有材质的图元按中性灰处理，和游戏里载具的整体明度接近。</summary>
    public static MeshMaterial Default { get; } = new(0.78f, 0.78f, 0.78f);
}

/// <summary>
/// 一块三角网格：顶点已经是引擎的地图坐标（x 向东、y 向南、z 向上），
/// 且已经套过 glTF 节点树的世界变换，调用方不需要再关心 glTF 的 Y-up 约定。
/// </summary>
public sealed class MeshPart
{
    public MeshPart(string name, float[] positions, float[] normals, float[] uvs,
        int[] indices, MeshMaterial material)
    {
        Name = name;
        Positions = positions;
        Normals = normals;
        Uvs = uvs;
        Indices = indices;
        Material = material;
    }

    /// <summary>节点名。车体 / 炮塔 / 炮管的拆分就按名字里的关键字判断。</summary>
    public string Name { get; }

    /// <summary>每顶点 3 个分量（x, y, z），单位是 glTF 模型自己的单位。</summary>
    public float[] Positions { get; }

    /// <summary>每顶点 3 个分量的单位法线；模型没导出法线时为空数组。</summary>
    public float[] Normals { get; }

    /// <summary>每顶点 2 个分量的 UV；没有贴图坐标时为空数组。</summary>
    public float[] Uvs { get; }

    /// <summary>三角形索引，每 3 个一组。</summary>
    public int[] Indices { get; }

    public MeshMaterial Material { get; }

    /// <summary>节点世界原点已转为地图坐标，静态网格展开层级后仍可找回旋转轴。</summary>
    public Vector3? NodeOrigin { get; init; }
    public float[] Tangents { get; init; } = Array.Empty<float>();
    public bool CanSampleNormal => Material.NormalTexture.HasValue && Material.NormalScale != 0f
        && Normals.Length == Positions.Length && Tangents.Length == VertexCount * 4
        && Uvs.Length == VertexCount * 2 && VertexCount > 0;

    public MeshPart WithMaterial(MeshMaterial material)
        => new(Name, Positions, Normals, Uvs, Indices, material) { Tangents = Tangents, NodeOrigin = NodeOrigin };

    public int VertexCount => Positions.Length / 3;
}

/// <summary>
/// 一个 glTF 2.0 / GLB 场景：若干块网格 + 材质。
/// 只解析静态几何：节点层级、TRS 变换、基础色以及可选的切线和法线贴图（PNG）。
/// 动画、骨骼、蒙皮都不支持——本引擎把模型烘焙成等距精灵，本来也不需要逐帧蒙皮。
/// </summary>
public sealed class MeshScene
{
    private readonly List<MeshPart> _parts = new();

    public IReadOnlyList<MeshPart> Parts => _parts;

    /// <summary>读取 .glb 或 .gltf；外部 .bin 与图片按 glTF 所在目录解析。</summary>
    public static MeshScene Load(string path) => Load(path, false);

    public static MeshScene Load(string path, bool readNormalMaps)
        => Parse(File.ReadAllBytes(path), Path.GetDirectoryName(path) ?? string.Empty, readNormalMaps);

    /// <summary>从内存解析（GLB 二进制或 .gltf 文本），便于单测与打包进内存的资源。</summary>
    public static MeshScene Parse(byte[] data, string baseDirectory) => Parse(data, baseDirectory, false);

    public static MeshScene Parse(byte[] data, string baseDirectory, bool readNormalMaps)
        => new GltfReader(baseDirectory, readNormalMaps).Read(data);

    /// <summary>0 为默认场景。仅按配置读取附加场景，复用同一份二进制缓冲和解码材质。</summary>
    public static Dictionary<int,MeshScene> ParseVariants(byte[] data, string baseDirectory,
        bool readNormalMaps, int last, Action<string>? warn = null)
    {
        var reader = new GltfReader(baseDirectory, readNormalMaps);
        var result = new Dictionary<int,MeshScene> { [0] = reader.Read(data) };
        for (int index = 1; index <= Math.Clamp(last, 0, 16); index++)
        {
            try
            {
                var scene = reader.ReadScene(index);
                if (scene.Parts.Count > 0) result.Add(index, scene);
                else warn?.Invoke($"场景 {index} 缺失或为空，沿用默认外观");
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or
                IndexOutOfRangeException or InvalidOperationException or KeyNotFoundException or
                FormatException or OverflowException or IOException)
            {
                warn?.Invoke($"场景 {index} 不可用，沿用默认外观。{error.Message}");
            }
        }
        return result;
    }

    /// <summary>追加一块网格。OBJ 转换器也用它逐块拼场景。</summary>
    public void Add(MeshPart part) => _parts.Add(part);

    /// <summary>
    /// 把场景导出成 GLB。主要用途是把程序拼出来的测试模型落成文件，
    /// 让游戏按真实的素材路径去加载它；贴图不导出（测试模型没有贴图）。
    /// </summary>
    public byte[] ToGlb()
    {
        var binary = new MemoryStream();
        var views = new List<string>();
        var accessors = new List<string>();
        var meshes = new List<string>();
        var nodes = new List<string>();
        var materials = new List<string>();
        var materialIndex = 0;

        foreach (var part in _parts)
        {
            // 顶点从地图坐标转回 glTF 的 Y-up 空间：gltfX = mapY、gltfY = mapZ、gltfZ = mapX
            var positions = new float[part.Positions.Length];
            var min = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
            var max = new[] { float.MinValue, float.MinValue, float.MinValue };
            for (var i = 0; i < positions.Length; i += 3)
            {
                var x = part.Positions[i + 1];
                var y = part.Positions[i + 2];
                var z = part.Positions[i];
                positions[i] = x;
                positions[i + 1] = y;
                positions[i + 2] = z;

                min[0] = MathF.Min(min[0], x);
                min[1] = MathF.Min(min[1], y);
                min[2] = MathF.Min(min[2], z);
                max[0] = MathF.Max(max[0], x);
                max[1] = MathF.Max(max[1], y);
                max[2] = MathF.Max(max[2], z);
            }

            var positionAccessor = AddAccessor(accessors, views, binary, FloatsToBytes(positions),
                "VEC3", 5126, part.VertexCount,
                $",\"min\":[{Number(min[0])},{Number(min[1])},{Number(min[2])}]"
                + $",\"max\":[{Number(max[0])},{Number(max[1])},{Number(max[2])}]");

            var attributes = $"\"POSITION\":{positionAccessor}";
            if (part.Normals.Length == part.Positions.Length)
            {
                var normals = new float[part.Normals.Length];
                for (var i = 0; i < normals.Length; i += 3)
                {
                    normals[i] = part.Normals[i + 1];
                    normals[i + 1] = part.Normals[i + 2];
                    normals[i + 2] = part.Normals[i];
                }

                attributes += $",\"NORMAL\":{AddAccessor(accessors, views, binary, FloatsToBytes(normals), "VEC3", 5126, part.VertexCount)}";
            }

            if (part.Uvs.Length >= part.VertexCount * 2)
            {
                attributes += $",\"TEXCOORD_0\":{AddAccessor(accessors, views, binary, FloatsToBytes(part.Uvs), "VEC2", 5126, part.VertexCount)}";
            }

            var useShort = part.VertexCount <= ushort.MaxValue;
            var indexBytes = useShort
                ? IndexToBytes(part.Indices, true)
                : IndexToBytes(part.Indices, false);
            var indexAccessor = AddAccessor(accessors, views, binary, indexBytes, "SCALAR",
                useShort ? 5123 : 5125, part.Indices.Length);

            materials.Add($"{{\"name\":\"mat{materialIndex}\",\"pbrMetallicRoughness\":{{"
                + $"\"baseColorFactor\":[{Number(part.Material.R)},{Number(part.Material.G)},{Number(part.Material.B)},1],"
                + "\"metallicFactor\":0,\"roughnessFactor\":0.9}}");

            meshes.Add("{\"primitives\":[{\"attributes\":{" + attributes + "},\"indices\":" + indexAccessor
                + ",\"material\":" + materialIndex + "}]}");
            nodes.Add("{\"mesh\":" + (meshes.Count - 1) + ",\"name\":\"" + Escape(part.Name) + "\"}");
            materialIndex++;
        }

        var nodeIndices = new StringBuilder();
        for (var i = 0; i < nodes.Count; i++)
        {
            if (i > 0)
                nodeIndices.Append(',');

            nodeIndices.Append(i);
        }

        var json = "{\"asset\":{\"version\":\"2.0\",\"generator\":\"Nex mesh exporter\"},"
            + "\"scene\":0,"
            + $"\"scenes\":[{{\"nodes\":[{nodeIndices}]}}],"
            + $"\"nodes\":[{string.Join(",", nodes)}],"
            + $"\"meshes\":[{string.Join(",", meshes)}],"
            + $"\"materials\":[{string.Join(",", materials)}],"
            + $"\"buffers\":[{{\"byteLength\":{binary.Length}}}],"
            + $"\"bufferViews\":[{string.Join(",", views)}],"
            + $"\"accessors\":[{string.Join(",", accessors)}]}}";

        return BuildGlb(json, binary.ToArray());
    }

    public void SaveGlb(string path) => File.WriteAllBytes(path, ToGlb());

    private static int AddAccessor(List<string> accessors, List<string> views, MemoryStream binary,
        byte[] data, string type, int componentType, int count, string bounds = "")
    {
        var offset = (int)binary.Position;
        binary.Write(data, 0, data.Length);
        while (binary.Position % 4 != 0)
            binary.WriteByte(0);

        views.Add($"{{\"buffer\":0,\"byteOffset\":{offset},\"byteLength\":{data.Length}}}");
        accessors.Add($"{{\"bufferView\":{views.Count - 1},\"componentType\":{componentType},"
            + $"\"count\":{count},\"type\":\"{type}\"{bounds}}}");
        return accessors.Count - 1;
    }

    private static byte[] FloatsToBytes(float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
            BitConverter.GetBytes(values[i]).CopyTo(bytes, i * 4);

        return bytes;
    }

    private static byte[] IndexToBytes(int[] indices, bool useShort)
    {
        var size = useShort ? 2 : 4;
        var bytes = new byte[indices.Length * size];
        for (var i = 0; i < indices.Length; i++)
        {
            if (useShort)
                BitConverter.GetBytes((ushort)indices[i]).CopyTo(bytes, i * size);
            else
                BitConverter.GetBytes((uint)indices[i]).CopyTo(bytes, i * size);
        }

        return bytes;
    }

    private static string Number(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>拼 GLB 容器：12 字节头 + JSON 块 + BIN 块，两个块都按 4 字节对齐。</summary>
    private static byte[] BuildGlb(string json, byte[] binary)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var jsonPadding = (4 - jsonBytes.Length % 4) % 4;
        var binaryPadding = (4 - binary.Length % 4) % 4;
        var total = 12 + 8 + jsonBytes.Length + jsonPadding + 8 + binary.Length + binaryPadding;
        var data = new byte[total];

        data[0] = (byte)'g';
        data[1] = (byte)'l';
        data[2] = (byte)'T';
        data[3] = (byte)'F';
        BitConverter.GetBytes(2u).CopyTo(data, 4);
        BitConverter.GetBytes((uint)total).CopyTo(data, 8);

        BitConverter.GetBytes((uint)(jsonBytes.Length + jsonPadding)).CopyTo(data, 12);
        Encoding.ASCII.GetBytes("JSON").CopyTo(data, 16);
        jsonBytes.CopyTo(data, 20);
        for (var i = 0; i < jsonPadding; i++)
            data[20 + jsonBytes.Length + i] = 0x20;

        var binaryStart = 20 + jsonBytes.Length + jsonPadding;
        BitConverter.GetBytes((uint)(binary.Length + binaryPadding)).CopyTo(data, binaryStart);
        Encoding.ASCII.GetBytes("BIN\0").CopyTo(data, binaryStart + 4);
        binary.CopyTo(data, binaryStart + 8);

        return data;
    }

    /// <summary>
    /// 用轴对齐立方体拼一个测试载具（车体 + 炮塔 + 炮管），
    /// 用来验证 mesh 烘焙管线；真实素材直接从 .glb 读。
    /// 坐标按 glTF 约定（+Y 向上、+Z 为车头方向），由解析器负责转成地图坐标。
    /// </summary>
    public static MeshScene CreateDemoTank()
    {
        var scene = new MeshScene();

        // 车体：长 3.6（沿 +Z）、宽 1.6、高 0.7，车轮底边贴地
        scene.Add(ToMapSpace(Box("hull", -0.8f, 0f, -1.8f, 0.8f, 0.7f, 1.8f,
            new MeshMaterial(0.42f, 0.47f, 0.33f))));

        // 炮塔：装在车顶，名字带 turret，游戏层据此拆成独立可转的部件
        scene.Add(ToMapSpace(Box("turret", -0.55f, 0.7f, -0.5f, 0.55f, 1.15f, 0.6f,
            new MeshMaterial(0.5f, 0.55f, 0.38f))));

        // 炮管：细长条，名字带 barrel，炮口闪光按它的最前端登记
        scene.Add(ToMapSpace(Box("barrel", -0.12f, 0.85f, 0.6f, 0.12f, 1.0f, 1.7f,
            new MeshMaterial(0.24f, 0.24f, 0.26f))));

        return scene;
    }

    /// <summary>构造一个轴对齐立方体（12 个三角形，法线朝外），坐标按 glTF 约定。</summary>
    public static MeshPart Box(string name, float minX, float minY, float minZ,
        float maxX, float maxY, float maxZ, MeshMaterial material)
    {
        var positions = new float[8 * 3]
        {
            minX, minY, minZ,
            maxX, minY, minZ,
            maxX, maxY, minZ,
            minX, maxY, minZ,
            minX, minY, maxZ,
            maxX, minY, maxZ,
            maxX, maxY, maxZ,
            minX, maxY, maxZ,
        };

        // 每面两个三角形；顶点法线直接是该面的轴向，烘焙时按面着色
        var faces = new (int A, int B, int C, int D, float Nx, float Ny, float Nz)[]
        {
            (0, 1, 2, 3, 0f, 0f, -1f),
            (4, 5, 6, 7, 0f, 0f, 1f),
            (0, 1, 5, 4, 0f, -1f, 0f),
            (3, 2, 6, 7, 0f, 1f, 0f),
            (0, 3, 7, 4, -1f, 0f, 0f),
            (1, 2, 6, 5, 1f, 0f, 0f),
        };

        var indices = new List<int>(36);
        var normals = new float[8 * 3];
        foreach (var face in faces)
        {
            indices.Add(face.A); indices.Add(face.B); indices.Add(face.C);
            indices.Add(face.A); indices.Add(face.C); indices.Add(face.D);

            foreach (var vertex in new[] { face.A, face.B, face.C, face.D })
            {
                normals[vertex * 3] = face.Nx;
                normals[vertex * 3 + 1] = face.Ny;
                normals[vertex * 3 + 2] = face.Nz;
            }
        }

        return new MeshPart(name, positions, normals, Array.Empty<float>(), indices.ToArray(), material);
    }

    /// <summary>把一块 glTF 空间（Y 向上、Z 向前）的网格转到地图坐标，供程序生成的模型使用。</summary>
    private static MeshPart ToMapSpace(MeshPart part)
    {
        var positions = new float[part.Positions.Length];
        for (var i = 0; i < positions.Length; i += 3)
        {
            positions[i] = part.Positions[i + 2];
            positions[i + 1] = part.Positions[i];
            positions[i + 2] = part.Positions[i + 1];
        }

        var normals = Array.Empty<float>();
        if (part.Normals.Length == part.Positions.Length)
        {
            normals = new float[part.Normals.Length];
            for (var i = 0; i < normals.Length; i += 3)
            {
                normals[i] = part.Normals[i + 2];
                normals[i + 1] = part.Normals[i];
                normals[i + 2] = part.Normals[i + 1];
            }
        }

        return new MeshPart(part.Name, positions, normals, part.Uvs, part.Indices, part.Material);
    }

    /// <summary>
    /// glTF 读取器。把节点树的世界变换烘焙进顶点，再统一转到引擎的地图坐标：
    /// 地图 X = glTF Z（车头朝 +X，正好是朝向 0），地图 Y = glTF X，地图 Z = glTF Y。
    /// 这个映射是纯旋转（行列式 +1），模型不会被镜像。
    /// </summary>
    private sealed class GltfReader
    {
        private readonly string _directory;
        private readonly List<byte[]> _buffers = new();
        private readonly List<MeshMaterial?> _materials = new();
        private JsonElement _root;
        private byte[]? _glbBinary;
        private MeshScene _scene = null!;

        private readonly bool _readNormalMaps;
        public GltfReader(string directory, bool readNormalMaps)
            => (_directory, _readNormalMaps) = (directory, readNormalMaps);

        public MeshScene Read(byte[] data)
        {
            if (IsGlb(data))
            {
                var json = ReadGlb(data);
                _root = json;
            }
            else
            {
                using var document = JsonDocument.Parse(data);
                _root = document.RootElement.Clone();
            }

            return ReadScene(null);
        }

        public MeshScene ReadScene(int? explicitIndex)
        {
            _scene = new MeshScene();
            TraverseNodes(explicitIndex);
            return _scene;
        }

        private static bool IsGlb(byte[] data)
            => data.Length >= 12 && data[0] == 0x67 && data[1] == 0x6C && data[2] == 0x54 && data[3] == 0x46;

        /// <summary>解析 GLB 容器：12 字节头 + JSON 块 + 可选 BIN 块。</summary>
        private JsonElement ReadGlb(byte[] data)
        {
            var version = BitConverter.ToUInt32(data, 4);
            if (version != 2)
                throw new InvalidDataException($"只支持 glTF 2.0 的 GLB，当前版本 {version}");

            JsonElement? json = null;
            var position = 12;
            var end = Math.Min((int)BitConverter.ToUInt32(data, 8), data.Length);

            while (position + 8 <= end)
            {
                var length = (int)BitConverter.ToUInt32(data, position);
                var type = Encoding.ASCII.GetString(data, position + 4, 4);
                var start = position + 8;

                if (start + length > data.Length)
                    break;

                if (type == "JSON")
                {
                    using var document = JsonDocument.Parse(new ReadOnlyMemory<byte>(data, start, length));
                    json = document.RootElement.Clone();
                }
                else if (type == "BIN\0")
                {
                    _glbBinary = new byte[length];
                    Array.Copy(data, start, _glbBinary, 0, length);
                }

                position = start + length;
            }

            return json ?? throw new InvalidDataException("GLB 缺少 JSON 块");
        }

        /// <summary>按 scene 根节点递归；没有 scenes 时把所有没被引用的节点当作根。</summary>
        private void TraverseNodes(int? explicitIndex)
        {
            if (!_root.TryGetProperty("nodes", out var nodes))
                return;

            var roots = new List<int>();
            if (_root.TryGetProperty("scenes", out var scenes) && scenes.GetArrayLength() > 0)
            {
                var index = explicitIndex ?? (_root.TryGetProperty("scene", out var scene) ? scene.GetInt32() : 0);
                if (explicitIndex.HasValue && (uint)index >= (uint)scenes.GetArrayLength()) return;
                var entry = scenes[(uint)index < (uint)scenes.GetArrayLength() ? index : 0];
                if (entry.TryGetProperty("nodes", out var sceneNodes))
                    foreach (var child in sceneNodes.EnumerateArray())
                        roots.Add(child.GetInt32());
            }
            else
            {
                if (explicitIndex.HasValue) return;
                var isChild = new bool[nodes.GetArrayLength()];
                foreach (var node in nodes.EnumerateArray())
                {
                    if (!node.TryGetProperty("children", out var children))
                        continue;

                    foreach (var child in children.EnumerateArray())
                        isChild[child.GetInt32()] = true;
                }

                for (var i = 0; i < isChild.Length; i++)
                    if (!isChild[i])
                        roots.Add(i);
            }

            var visited = new HashSet<int>();
            foreach (var root in roots)
                TraverseNode(root, Identity, visited);
        }

        private void TraverseNode(int index, float[] parent, HashSet<int> visited)
        {
            if (!visited.Add(index))
                return;

            var nodes = _root.GetProperty("nodes");
            if (index < 0 || index >= nodes.GetArrayLength())
                return;

            var node = nodes[index];
            var world = Multiply(parent, LocalMatrix(node));
            var name = node.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString() ?? $"node{index}"
                : $"node{index}";

            if (node.TryGetProperty("mesh", out var mesh))
                AppendMesh(mesh.GetInt32(), name, world);

            if (!node.TryGetProperty("children", out var children))
                return;

            foreach (var child in children.EnumerateArray())
                TraverseNode(child.GetInt32(), world, visited);
        }

        private void AppendMesh(int meshIndex, string nodeName, float[] world)
        {
            var meshes = _root.GetProperty("meshes");
            if (meshIndex < 0 || meshIndex >= meshes.GetArrayLength())
                return;

            var primitives = meshes[meshIndex].GetProperty("primitives");
            var primitiveIndex = 0;
            foreach (var primitive in primitives.EnumerateArray())
            {
                var attributes = primitive.GetProperty("attributes");
                if (!attributes.TryGetProperty("POSITION", out var positionIndex))
                    continue;

                var positions = ReadFloats(Accessor(positionIndex.GetInt32()), 3);
                var vertexCount = positions.Length / 3;
                if (vertexCount == 0)
                    continue;

                var normals = attributes.TryGetProperty("NORMAL", out var normalIndex)
                    ? ReadFloats(Accessor(normalIndex.GetInt32()), 3)
                    : Array.Empty<float>();
                var uvs = attributes.TryGetProperty("TEXCOORD_0", out var uvIndex)
                    ? ReadFloats(Accessor(uvIndex.GetInt32()), 2)
                    : Array.Empty<float>();
                var indices = primitive.TryGetProperty("indices", out var indexIndex)
                    ? ReadIndices(Accessor(indexIndex.GetInt32()))
                    : NonIndexedIndices(vertexCount);

                Transform(positions, normals, world, out var mapPositions, out var mapNormals);

                var name = primitiveIndex == 0 ? nodeName : $"{nodeName}#{primitiveIndex}";
                var material = primitive.TryGetProperty("material", out var materialElement)
                    ? Material(materialElement.GetInt32())
                    : MeshMaterial.Default;

                var tangents = Array.Empty<float>();
                if (material.NormalTexture.HasValue && mapNormals.Length == positions.Length && uvs.Length == vertexCount * 2)
                    tangents = ReadTangents(attributes, world, normals, mapNormals);
                _scene.Add(new MeshPart(name, mapPositions, mapNormals, uvs, indices, material)
                {
                    NodeOrigin = new Vector3(world[14], world[12], world[13]),
                    Tangents = tangents
                });
                primitiveIndex++;
            }
        }

        /// <summary>按索引取 accessors 数组里的项；图元 attributes 里存的是索引，不是对象本身。</summary>
        private JsonElement Accessor(int index) => _root.GetProperty("accessors")[index];

        private static int[] NonIndexedIndices(int vertexCount)
        {
            var indices = new int[vertexCount];
            for (var i = 0; i < indices.Length; i++)
                indices[i] = i;

            return indices;
        }

        /// <summary>套世界变换并转成地图坐标；法线只取线性部分，缩放后重新归一化。</summary>
        private static void Transform(float[] positions, float[] normals, float[] matrix,
            out float[] mapPositions, out float[] mapNormals)
        {
            mapPositions = new float[positions.Length];
            for (var i = 0; i < positions.Length; i += 3)
            {
                var (x, y, z) = TransformPoint(matrix, positions[i], positions[i + 1], positions[i + 2]);
                mapPositions[i] = z;      // 地图 X = glTF Z
                mapPositions[i + 1] = x;  // 地图 Y = glTF X
                mapPositions[i + 2] = y;  // 地图 Z = glTF Y
            }

            if (normals.Length != positions.Length)
            {
                mapNormals = Array.Empty<float>();
                return;
            }

            mapNormals = new float[normals.Length];
            for (var i = 0; i < normals.Length; i += 3)
            {
                var (x, y, z) = TransformVector(matrix, normals[i], normals[i + 1], normals[i + 2]);
                var nx = z;
                var ny = x;
                var nz = y;
                var length = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                if (length < 1e-5f)
                    continue;

                mapNormals[i] = nx / length;
                mapNormals[i + 1] = ny / length;
                mapNormals[i + 2] = nz / length;
            }
        }

        // 可选表面数据缺失或损坏时保留几何和基础色，仍用原有顶点光照。
        private static bool OptionalDataError(Exception e) => e is InvalidDataException or IOException
            or NotSupportedException or JsonException or FormatException or ArgumentException
            or InvalidOperationException or IndexOutOfRangeException or KeyNotFoundException or OverflowException;

        private float[] ReadTangents(JsonElement attributes, float[] m, float[] normals, float[] mapNormals)
        {
            if (!attributes.TryGetProperty("TANGENT", out var id)) return Array.Empty<float>();
            float[] result;
            try
            {
                var accessor = Accessor(id.GetInt32());
                if (accessor.GetProperty("type").GetString() != "VEC4"
                    || GetInt32(accessor, "count") != normals.Length / 3) return Array.Empty<float>();
                result = ReadFloats(accessor, 4);
            }
            catch (Exception ex) when (OptionalDataError(ex)) { return Array.Empty<float>(); }

            // glTF 列主序转为 System.Numerics 的行向量约定。非均匀缩放用逆转置，
            // 镜像节点反转副切线符号。地图坐标的 z,x,y 循环置换保持手性。
            var transform = new Matrix4x4(m[0],m[1],m[2],m[3], m[4],m[5],m[6],m[7],
                m[8],m[9],m[10],m[11], m[12],m[13],m[14],m[15]);
            if (!Matrix4x4.Invert(transform, out var inverse)) return Array.Empty<float>();
            var normalMatrix = Matrix4x4.Transpose(inverse);
            float sign = transform.GetDeterminant() < 0f ? -1f : 1f;
            // Validate the complete buffer before replacing any of the legacy normals.
            var corrected = new float[normals.Length];
            for (int i = 0, j = 0; i < normals.Length; i += 3, j += 4)
            {
                var n = Vector3.TransformNormal(new Vector3(normals[i], normals[i+1], normals[i+2]), normalMatrix);
                var t = Vector3.TransformNormal(new Vector3(result[j], result[j+1], result[j+2]), transform);
                if (!(n.LengthSquared() > 1e-14f) || !float.IsFinite(n.LengthSquared())) return Array.Empty<float>();
                n = Vector3.Normalize(n);
                t -= n * Vector3.Dot(n, t);
                if (!(t.LengthSquared() > 1e-14f) || !float.IsFinite(t.LengthSquared())
                    || MathF.Abs(result[j + 3]) != 1f) return Array.Empty<float>();
                t = Vector3.Normalize(t);
                corrected[i] = n.Z; corrected[i+1] = n.X; corrected[i+2] = n.Y;
                result[j] = t.Z; result[j+1] = t.X; result[j+2] = t.Y;
                result[j+3] *= sign;
            }
            corrected.CopyTo(mapNormals, 0);
            return result;
        }

        private (DecodedImage? Image, float Scale) NormalMap(JsonElement material)
        {
            if (!_readNormalMaps || !material.TryGetProperty("normalTexture", out var info))
                return (null, 0f);
            try
            {
                // Only UV0 is present on MeshPart. Do not sample a second or transformed UV set as UV0.
                if (GetInt32(info, "texCoord") != 0 || info.TryGetProperty("extensions", out var ext)
                    && ext.TryGetProperty("KHR_texture_transform", out _)) return (null, 0f);
                float scale = info.TryGetProperty("scale", out var s) ? s.GetSingle() : 1f;
                if (!float.IsFinite(scale) || scale == 0f) return (null, 0f);
                return (LoadTexture(info.GetProperty("index").GetInt32()), scale);
            }
            catch (Exception ex) when (OptionalDataError(ex)) { return (null, 0f); }
        }

        private MeshMaterial Material(int index)
        {
            while (_materials.Count <= index)
                _materials.Add(null);

            if (_materials[index] is { } cached)
                return cached;

            var result = MeshMaterial.Default;
            var materials = _root.GetProperty("materials");
            if (index >= 0 && index < materials.GetArrayLength())
            {
                var material = materials[index];
                var r = 1f;
                var g = 1f;
                var b = 1f;
                DecodedImage? texture = null;

                if (material.TryGetProperty("pbrMetallicRoughness", out var pbr))
                {
                    if (pbr.TryGetProperty("baseColorFactor", out var factor))
                    {
                        var values = factor.EnumerateArray();
                        if (values.MoveNext()) r = (float)values.Current.GetDouble();
                        if (values.MoveNext()) g = (float)values.Current.GetDouble();
                        if (values.MoveNext()) b = (float)values.Current.GetDouble();
                    }

                    if (pbr.TryGetProperty("baseColorTexture", out var textureInfo)
                        && textureInfo.TryGetProperty("index", out var textureIndex))
                    {
                        texture = LoadTexture(textureIndex.GetInt32());
                    }
                }

                var normal = NormalMap(material);
                result = new MeshMaterial(r, g, b, texture) { NormalTexture = normal.Image, NormalScale = normal.Scale };
            }

            _materials[index] = result;
            return result;
        }

        /// <summary>材质贴图：只支持 PNG（嵌入 bufferView 或 data URI / 相对路径都行）。</summary>
        private DecodedImage? LoadTexture(int index)
        {
            try
            {
                var textures = _root.GetProperty("textures");
                if (index < 0 || index >= textures.GetArrayLength())
                    return null;

                if (!textures[index].TryGetProperty("source", out var source))
                    return null;

                var images = _root.GetProperty("images");
                var imageIndex = source.GetInt32();
                if (imageIndex < 0 || imageIndex >= images.GetArrayLength())
                    return null;

                var bytes = ReadImageBytes(images[imageIndex]);
                return bytes is null ? null : PngDecoder.Decode(bytes);
            }
            catch (Exception exception) when (exception is InvalidDataException or NotSupportedException
                or IOException or JsonException or FormatException)
            {
                // 贴图坏掉不该让整个模型报废：退回基础色
                return null;
            }
        }

        private byte[]? ReadImageBytes(JsonElement image)
        {
            if (image.TryGetProperty("bufferView", out var bufferView))
                return ReadBufferSlice(bufferView.GetInt32());

            if (!image.TryGetProperty("uri", out var uriElement))
                return null;

            var uri = uriElement.GetString() ?? string.Empty;
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var comma = uri.IndexOf(',');
                return comma < 0 ? null : Convert.FromBase64String(uri[(comma + 1)..]);
            }

            var path = Path.Combine(_directory, Uri.UnescapeDataString(uri));
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        private byte[] ReadBufferSlice(int viewIndex)
        {
            var views = _root.GetProperty("bufferViews");
            var view = views[viewIndex];
            var buffer = Buffer(GetInt32(view, "buffer"));
            var offset = GetInt32(view, "byteOffset");
            var length = GetInt32(view, "byteLength");

            var slice = new byte[length];
            Array.Copy(buffer, offset, slice, 0, Math.Min(length, buffer.Length - offset));
            return slice;
        }

        private byte[] Buffer(int index)
        {
            while (_buffers.Count <= index)
                _buffers.Add(Array.Empty<byte>());

            if (_buffers[index].Length > 0)
                return _buffers[index];

            byte[] data;
            var buffers = _root.GetProperty("buffers");
            if (index >= buffers.GetArrayLength())
                return _buffers[index] = Array.Empty<byte>();

            var buffer = buffers[index];
            if (!buffer.TryGetProperty("uri", out var uriElement) && _glbBinary is not null)
            {
                data = _glbBinary;
            }
            else
            {
                var uri = uriElement.GetString() ?? string.Empty;
                data = uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                    ? Convert.FromBase64String(uri[(uri.IndexOf(',') + 1)..])
                    : File.ReadAllBytes(Path.Combine(_directory, Uri.UnescapeDataString(uri)));
            }

            _buffers[index] = data;
            return data;
        }

        private float[] ReadFloats(JsonElement accessor, int components)
        {
            var count = GetInt32(accessor, "count");
            var result = new float[count * components];
            if (!accessor.TryGetProperty("bufferView", out var viewElement))
                return result;

            var view = _root.GetProperty("bufferViews")[viewElement.GetInt32()];
            var buffer = Buffer(GetInt32(view, "buffer"));
            var componentType = GetInt32(accessor, "componentType");
            var normalized = accessor.TryGetProperty("normalized", out var normalizedElement)
                && normalizedElement.GetBoolean();
            var start = GetInt32(view, "byteOffset") + GetInt32(accessor, "byteOffset");
            var componentSize = ComponentSize(componentType);
            var stride = GetInt32(view, "byteStride");
            if (stride <= 0)
                stride = componentSize * components;

            for (var i = 0; i < count; i++)
            {
                for (var c = 0; c < components; c++)
                {
                    var offset = start + i * stride + c * componentSize;
                    result[i * components + c] = offset + componentSize <= buffer.Length
                        ? ReadComponent(buffer, offset, componentType, normalized)
                        : 0f;
                }
            }

            return result;
        }

        private int[] ReadIndices(JsonElement accessor)
        {
            var count = GetInt32(accessor, "count");
            var result = new int[count];
            if (!accessor.TryGetProperty("bufferView", out var viewElement))
                return result;

            var view = _root.GetProperty("bufferViews")[viewElement.GetInt32()];
            var buffer = Buffer(GetInt32(view, "buffer"));
            var componentType = GetInt32(accessor, "componentType");
            var componentSize = ComponentSize(componentType);
            var start = GetInt32(view, "byteOffset") + GetInt32(accessor, "byteOffset");
            var stride = GetInt32(view, "byteStride");
            if (stride <= 0)
                stride = componentSize;

            for (var i = 0; i < count; i++)
                result[i] = (int)ReadComponent(buffer, start + i * stride, componentType, false);

            return result;
        }

        private static float ReadComponent(byte[] data, int offset, int componentType, bool normalized)
        {
            switch (componentType)
            {
                case 5120: // BYTE
                    return normalized ? data[offset] / 127f : (sbyte)data[offset];
                case 5121: // UNSIGNED_BYTE
                    return normalized ? data[offset] / 255f : data[offset];
                case 5122: // SHORT
                    return normalized ? BitConverter.ToInt16(data, offset) / 32767f : BitConverter.ToInt16(data, offset);
                case 5123: // UNSIGNED_SHORT
                    return normalized ? BitConverter.ToUInt16(data, offset) / 65535f : BitConverter.ToUInt16(data, offset);
                case 5125: // UNSIGNED_INT
                    return BitConverter.ToUInt32(data, offset);
                case 5126: // FLOAT
                    return BitConverter.ToSingle(data, offset);
                default:
                    throw new InvalidDataException($"不支持的 glTF 分量类型 {componentType}");
            }
        }

        private static int ComponentSize(int componentType) => componentType switch
        {
            5120 or 5121 => 1,
            5122 or 5123 => 2,
            5125 or 5126 => 4,
            _ => throw new InvalidDataException($"不支持的 glTF 分量类型 {componentType}"),
        };

        private static int GetInt32(JsonElement element, string name, int fallback = 0)
            => element.TryGetProperty(name, out var value) ? value.GetInt32() : fallback;

        /// <summary>节点局部变换：优先 matrix，否则按 T × R × S 组合。</summary>
        private static float[] LocalMatrix(JsonElement node)
        {
            if (node.TryGetProperty("matrix", out var matrix))
            {
                var values = new float[16];
                var index = 0;
                foreach (var value in matrix.EnumerateArray())
                {
                    if (index >= values.Length)
                        break;

                    values[index++] = (float)value.GetDouble();
                }

                return values;
            }

            var result = Identity;
            if (node.TryGetProperty("translation", out var translation))
            {
                var values = ReadVec3(translation);
                result = Multiply(result, new float[16]
                {
                    1f, 0f, 0f, 0f,
                    0f, 1f, 0f, 0f,
                    0f, 0f, 1f, 0f,
                    values[0], values[1], values[2], 1f,
                });
            }

            if (node.TryGetProperty("rotation", out var rotation))
            {
                var values = ReadVec4(rotation);
                result = Multiply(result, FromQuaternion(values[0], values[1], values[2], values[3]));
            }

            if (node.TryGetProperty("scale", out var scale))
            {
                var values = ReadVec3(scale);
                result = Multiply(result, new float[16]
                {
                    values[0], 0f, 0f, 0f,
                    0f, values[1], 0f, 0f,
                    0f, 0f, values[2], 0f,
                    0f, 0f, 0f, 1f,
                });
            }

            return result;
        }

        private static float[] FromQuaternion(float x, float y, float z, float w)
        {
            var length = MathF.Sqrt(x * x + y * y + z * z + w * w);
            if (length < 1e-6f)
                return Identity;

            x /= length;
            y /= length;
            z /= length;
            w /= length;

            return new float[16]
            {
                1f - 2f * (y * y + z * z), 2f * (x * y + z * w), 2f * (x * z - y * w), 0f,
                2f * (x * y - z * w), 1f - 2f * (x * x + z * z), 2f * (y * z + x * w), 0f,
                2f * (x * z + y * w), 2f * (y * z - x * w), 1f - 2f * (x * x + y * y), 0f,
                0f, 0f, 0f, 1f,
            };
        }

        private static float[] ReadVec3(JsonElement element)
        {
            var values = new float[3];
            var index = 0;
            foreach (var value in element.EnumerateArray())
            {
                if (index >= 3)
                    break;

                values[index++] = (float)value.GetDouble();
            }

            return values;
        }

        private static float[] ReadVec4(JsonElement element)
        {
            var values = new float[4] { 0f, 0f, 0f, 1f };
            var index = 0;
            foreach (var value in element.EnumerateArray())
            {
                if (index >= 4)
                    break;

                values[index++] = (float)value.GetDouble();
            }

            return values;
        }

        private static float[] Identity => new float[16]
        {
            1f, 0f, 0f, 0f,
            0f, 1f, 0f, 0f,
            0f, 0f, 1f, 0f,
            0f, 0f, 0f, 1f,
        };

        /// <summary>列主序 4×4 相乘：结果 = a × b。</summary>
        private static float[] Multiply(float[] a, float[] b)
        {
            var result = new float[16];
            for (var column = 0; column < 4; column++)
            {
                for (var row = 0; row < 4; row++)
                {
                    var sum = 0f;
                    for (var k = 0; k < 4; k++)
                        sum += a[k * 4 + row] * b[column * 4 + k];

                    result[column * 4 + row] = sum;
                }
            }

            return result;
        }

        private static (float X, float Y, float Z) TransformPoint(float[] matrix, float x, float y, float z)
            => (matrix[0] * x + matrix[4] * y + matrix[8] * z + matrix[12],
                matrix[1] * x + matrix[5] * y + matrix[9] * z + matrix[13],
                matrix[2] * x + matrix[6] * y + matrix[10] * z + matrix[14]);

        private static (float X, float Y, float Z) TransformVector(float[] matrix, float x, float y, float z)
            => (matrix[0] * x + matrix[4] * y + matrix[8] * z,
                matrix[1] * x + matrix[5] * y + matrix[9] * z,
                matrix[2] * x + matrix[6] * y + matrix[10] * z);
    }
}
