using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>
/// 极简 OBJ 读取器：只取静态几何（v / vn / vt / f）和 MTL 里的漫反射色。
///
/// 用途是把 c4d 这类导不出 glTF 的建模软件素材先落成 obj + mtl，再在这里转成 GLB。
/// 贴图（TGA 等）不解析，缺贴图时按 MTL 的 Kd 颜色上色，观感仍然能对上模型本身。
///
/// 顶点坐标按 glTF 的 Y-up 约定换算成引擎的地图坐标：mapX = objZ、mapY = objX、mapZ = objY，
/// 和 GltfReader 的做法保持一致，之后烘焙、缩放、拆分部件的流程完全共用。
/// </summary>
public static class ObjFile
{
    /// <param name="path">OBJ 文件路径。</param>
    /// <param name="gltfAxis">
    /// true 按 glTF 的 Y-up 约定换算（默认，和 c4d 导出的 obj 配套）；
    /// false 则原样保留文件里的 X/Y/Z，交给调用方自己变换——逐帧烘焙时用这种，
    /// 方便先统一做一次朝向旋转再进光栅化。
    /// </param>
    public static MeshScene Load(string path, bool gltfAxis = true)
    {
        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var materials = new Dictionary<string, MeshMaterial>(StringComparer.OrdinalIgnoreCase);
        var vertices = new List<(float X, float Y, float Z)>();
        var normals = new List<(float X, float Y, float Z)>();
        var uvs = new List<(float U, float V)>();

        var scene = new MeshScene();
        var part = new PartBuilder("part", vertices, normals, uvs, gltfAxis);
        var material = MeshMaterial.Default;

        void Flush()
        {
            if (part.VertexCount > 0 && part.Indices.Count >= 3)
                scene.Add(part.Build(material));

            part = new PartBuilder(part.Name, vertices, normals, uvs, gltfAxis);
        }

        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            var fields = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0)
                continue;

            switch (fields[0])
            {
                case "v" when fields.Length >= 4:
                    vertices.Add((Parse(fields[1]), Parse(fields[2]), Parse(fields[3])));
                    break;

                case "vn" when fields.Length >= 4:
                    normals.Add((Parse(fields[1]), Parse(fields[2]), Parse(fields[3])));
                    break;

                case "vt" when fields.Length >= 3:
                    uvs.Add((Parse(fields[1]), Parse(fields[2])));
                    break;

                case "o":
                case "g":
                    Flush();
                    part.Name = fields.Length > 1 ? string.Join(" ", fields, 1, fields.Length - 1) : "part";
                    break;

                case "usemtl":
                    Flush();
                    if (fields.Length > 1)
                        material = materials.TryGetValue(fields[1], out var found) ? found : MeshMaterial.Default;
                    break;

                case "mtllib":
                    if (fields.Length > 1)
                        LoadMaterials(Path.Combine(directory, string.Join(" ", fields, 1, fields.Length - 1)), materials);
                    break;

                case "f":
                    if (fields.Length >= 4)
                        AddFace(part, fields, vertices.Count, normals.Count, uvs.Count);
                    break;
            }
        }

        Flush();
        return scene;
    }

    private static void AddFace(PartBuilder part, string[] fields, int vertexCount, int normalCount, int uvCount)
    {
        // OBJ 的顶点索引是 1 起算，负数表示相对当前列表末尾
        static int Resolve(string? text, int count)
        {
            if (string.IsNullOrEmpty(text))
                return -1;

            var value = int.Parse(text, CultureInfo.InvariantCulture);
            var index = value > 0 ? value - 1 : count + value;
            return index >= 0 && index < count ? index : -1;
        }

        var corners = new (int Vertex, int Normal, int Uv)[fields.Length - 1];
        for (var i = 1; i < fields.Length; i++)
        {
            var pieces = fields[i].Split('/');
            corners[i - 1] = (
                Resolve(pieces.Length > 0 ? pieces[0] : null, vertexCount),
                Resolve(pieces.Length > 1 ? pieces[1] : null, normalCount),
                Resolve(pieces.Length > 2 ? pieces[2] : null, uvCount));
        }

        // 凸多边形按扇形拆三角就够用了，模型的硬表面基本都是三角/四边面
        for (var i = 1; i + 1 < corners.Length; i++)
        {
            part.Add(corners[0]);
            part.Add(corners[i]);
            part.Add(corners[i + 1]);
        }
    }

    private static void LoadMaterials(string path, Dictionary<string, MeshMaterial> materials)
    {
        if (!File.Exists(path))
            return;

        string? current = null;
        var r = 0.78f;
        var g = 0.78f;
        var b = 0.78f;

        void Commit()
        {
            if (current is not null)
                materials[current] = new MeshMaterial(r, g, b);
        }

        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            var fields = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0)
                continue;

            if (fields[0] == "newmtl" && fields.Length > 1)
            {
                Commit();
                current = fields[1];
                r = g = b = 0.78f;
            }
            else if (fields[0] == "Kd" && fields.Length >= 4)
            {
                r = Math.Clamp(Parse(fields[1]), 0f, 1f);
                g = Math.Clamp(Parse(fields[2]), 0f, 1f);
                b = Math.Clamp(Parse(fields[3]), 0f, 1f);
            }
        }

        Commit();
    }

    private static float Parse(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>
    /// 逐块累积面：OBJ 的顶点表是全局的，这里按第一次用到的顺序把用到的顶点取进本块，
    /// MeshPart 只保存自己那几块网格的顶点，烘焙时不用带着整份模型跑。
    /// </summary>
    private sealed class PartBuilder
    {
        private readonly List<(float X, float Y, float Z)> _vertices;
        private readonly List<(float X, float Y, float Z)> _normals;
        private readonly List<(float U, float V)> _uvs;

        private readonly bool _gltfAxis;

        private readonly List<float> _positions = new();
        private readonly List<float> _normalsOut = new();
        private readonly List<float> _uvsOut = new();
        private readonly List<int> _indices = new();
        private readonly Dictionary<(int Vertex, int Normal, int Uv), int> _map = new();

        private bool _allCornersHaveNormals = true;

        public PartBuilder(string name,
            List<(float X, float Y, float Z)> vertices,
            List<(float X, float Y, float Z)> normals,
            List<(float U, float V)> uvs,
            bool gltfAxis)
        {
            Name = name;
            _vertices = vertices;
            _normals = normals;
            _uvs = uvs;
            _gltfAxis = gltfAxis;
        }

        public string Name { get; set; }

        public int VertexCount => _positions.Count / 3;

        public IReadOnlyList<int> Indices => _indices;

        public void Add((int Vertex, int Normal, int Uv) corner)
        {
            if (corner.Vertex < 0)
                return;

            var key = corner;
            if (_map.TryGetValue(key, out var existing))
            {
                _indices.Add(existing);
                return;
            }

            var index = VertexCount;
            _map[key] = index;
            _indices.Add(index);

            var vertex = _vertices[corner.Vertex];
            if (_gltfAxis)
            {
                _positions.Add(vertex.Z);
                _positions.Add(vertex.X);
                _positions.Add(vertex.Y);
            }
            else
            {
                _positions.Add(vertex.X);
                _positions.Add(vertex.Y);
                _positions.Add(vertex.Z);
            }

            if (corner.Normal >= 0 && corner.Normal < _normals.Count)
            {
                var normal = _normals[corner.Normal];
                if (_gltfAxis)
                {
                    _normalsOut.Add(normal.Z);
                    _normalsOut.Add(normal.X);
                    _normalsOut.Add(normal.Y);
                }
                else
                {
                    _normalsOut.Add(normal.X);
                    _normalsOut.Add(normal.Y);
                    _normalsOut.Add(normal.Z);
                }
            }
            else
            {
                _allCornersHaveNormals = false;
                _normalsOut.Add(0f);
                _normalsOut.Add(0f);
                _normalsOut.Add(1f);
            }

            if (corner.Uv >= 0 && corner.Uv < _uvs.Count)
            {
                var uv = _uvs[corner.Uv];
                _uvsOut.Add(uv.U);
                _uvsOut.Add(uv.V);
            }
            else
            {
                _uvsOut.Add(0f);
                _uvsOut.Add(0f);
            }
        }

        public MeshPart Build(MeshMaterial material)
        {
            // 只要有一个角点没带法线，整块就交给面法线着色，避免半边亮半边黑
            var normals = _allCornersHaveNormals ? _normalsOut.ToArray() : Array.Empty<float>();
            return new MeshPart(Name, _positions.ToArray(), normals, _uvsOut.ToArray(), _indices.ToArray(), material);
        }
    }
}
