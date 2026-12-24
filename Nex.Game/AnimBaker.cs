using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 离线动作烘焙：把 Blender 从 Alembic 导出的逐帧 OBJ，用引擎自己的等距光栅化器
/// 烘成「8 方向 × N 帧」的动作图集，并写一份 JSON 清单给游戏运行时读取。
///
/// 之所以要离线做：一帧 8 个方向就是 8 次 2 万三角形的 CPU 光栅化，
/// 几十帧叠起来，进游戏时现算要等好几秒；提前烘成 PNG，运行时只剩贴图上传。
/// 光栅化复用 MeshModel，所以和静态 mesh 单位用的是同一套投影、光照、超采样，
/// 换动作不会出现明暗或比例跳变。
/// </summary>
internal static class AnimBaker
{
    /// <summary>动作精灵的朝向数，沿用 SHP 的 8 向（32 向逐帧会让贴图体积翻四倍）。</summary>
    private const int Directions = 8;

    /// <summary>每格在屏幕上的宽度：TileWidth(60) × VoxelScale(0.6)，和载具烘焙一致。</summary>
    private const float CellWidth = 36f;

    /// <summary>剪影影子的透明度，与 VoxelSprite 的剪影一致（110/255）。</summary>
    private const byte ShadowAlpha = 110;

    /// <summary>动作表：目录名 → 游戏里播放的帧率。帧数取目录里的 obj 数量。</summary>
    private static readonly (string Name, float Fps)[] Actions =
    {
        ("ready", 8f),
        ("walk", 8f),
        ("fire", 8f),
        ("die1", 10f),
    };

    public static string Run(string animRoot, string outputDir, string type, float yawDegrees,
        string? texturePath, float targetCells)
    {
        var log = new StringBuilder();
        Directory.CreateDirectory(outputDir);

        var yaw = yawDegrees * MathF.PI / 180f;
        var cosYaw = MathF.Cos(yaw);
        var sinYaw = MathF.Sin(yaw);

        var skin = new SkinTextures(texturePath);

        log.AppendLine($"动作根目录：{animRoot}");
        log.AppendLine(skin.Describe(texturePath));
        log.AppendLine($"偏航：{yawDegrees}°");

        // 再用站立动作的全部帧算一份统一包围盒：所有动作共用它，
        // 模型在每一帧里的大小、中心、贴地高度都固定，动画才不会整体呼吸式缩放。
        var readyFrames = LoadFrames(Path.Combine(animRoot, "ready"), cosYaw, sinYaw, skin);
        if (readyFrames.Count == 0)
            throw new InvalidDataException($"缺少站立动作帧：{Path.Combine(animRoot, "ready")}");

        // 这些动作都是带根位移的：走路会整体前移、倒地会整只甩出去。
        // 每帧按顶点质心对回站立第 0 帧的位置，画面上就变成原地动作/原地倒下，
        // 单位在格子里不会一边播动画一边漂走。
        var reference = Centroid(readyFrames[0]);
        foreach (var frame in readyFrames)
            Recenter(frame, reference);

        var bounds = UnionBounds(readyFrames);
        log.AppendLine($"包围盒：中心=({bounds.CenterX:0.#},{bounds.CenterY:0.#}) 贴地={bounds.GroundZ:0.#} 尺寸={bounds.ExtentXy:0.#}");

        var actionEntries = new List<(string Name, float Fps, int Frames, int CellW, int CellH, int ShadowCellW,
            int ShadowCellH, float[,] Anchors, string Atlas, string Shadow)>();

        foreach (var (name, fps) in Actions)
        {
            List<MeshPart[]> frames;
            if (name == "ready")
            {
                frames = readyFrames;
            }
            else
            {
                var directory = Path.Combine(animRoot, name);
                if (!Directory.Exists(directory))
                {
                    log.AppendLine($"{name}：目录不存在，跳过");
                    continue;
                }

                frames = LoadFrames(directory, cosYaw, sinYaw, skin);
                foreach (var frame in frames)
                    Recenter(frame, reference);
            }

            if (frames.Count == 0)
            {
                log.AppendLine($"{name}：没有帧，跳过");
                continue;
            }

            var rasters = new VoxelRaster[frames.Count, Directions];
            var cellW = 0;
            var cellH = 0;

            for (var f = 0; f < frames.Count; f++)
            {
                var model = new MeshModel(frames[f], targetCells, bounds);
                for (var d = 0; d < Directions; d++)
                {
                    var raster = model.Render(_ => true, MathF.PI * 2f * d / Directions, CellWidth);
                    rasters[f, d] = raster;
                    cellW = Math.Max(cellW, raster.Width);
                    cellH = Math.Max(cellH, raster.Height);
                }
            }

            var atlas = new byte[cellW * Directions * cellH * frames.Count * 4];
            var anchors = new float[frames.Count, Directions * 2];

            for (var f = 0; f < frames.Count; f++)
            {
                for (var d = 0; d < Directions; d++)
                {
                    var raster = rasters[f, d];
                    var offsetX = (cellW - raster.Width) / 2;
                    var offsetY = (cellH - raster.Height) / 2;
                    Blit(atlas, cellW * Directions, cellH * frames.Count,
                        d * cellW + offsetX, f * cellH + offsetY, raster);
                    anchors[f, d * 2] = offsetX + raster.AnchorX;
                    anchors[f, d * 2 + 1] = offsetY + raster.AnchorY;
                }
            }

            var atlasName = $"{type}_{name}.png";
            var atlasPath = Path.Combine(outputDir, atlasName);
            PngWriter.Save(atlasPath, cellW * Directions, cellH * frames.Count, atlas);

            // 影子只取该动作第 0 帧：走路时脚在地面上的落点变化很小，
            // 每帧都做影子等于把显存翻倍，收益看不出来。按半分辨率存，绘制时放大一倍。
            var shadowCellW = Math.Max(1, (cellW + 1) / 2);
            var shadowCellH = Math.Max(1, (cellH + 1) / 2);
            var shadowAtlas = new byte[shadowCellW * Directions * shadowCellH * 4];
            for (var d = 0; d < Directions; d++)
            {
                BlitShadow(shadowAtlas, shadowCellW * Directions, shadowCellW, shadowCellH,
                    d * shadowCellW, 0,
                    atlas, cellW * Directions, cellH * frames.Count, d * cellW, 0, cellW, cellH);
            }

            var shadowName = $"{type}_{name}_sh.png";
            PngWriter.Save(Path.Combine(outputDir, shadowName), shadowCellW * Directions, shadowCellH, shadowAtlas);

            log.AppendLine($"{name}：{frames.Count} 帧 × {Directions} 向，单元 {cellW}×{cellH}，" +
                $"图集 {cellW * Directions}×{cellH * frames.Count}，影子 {shadowCellW}×{shadowCellH}");

            actionEntries.Add((name, fps, frames.Count, cellW, cellH, shadowCellW, shadowCellH,
                anchors, atlasName, shadowName));
        }

        WriteManifest(Path.Combine(outputDir, $"{type}.seq.json"), type, targetCells, actionEntries);
        WritePreview(Path.Combine(outputDir, $"{type}_preview.png"), actionEntries, outputDir);

        log.AppendLine($"完成：{outputDir}");
        return log.ToString();
    }

    /// <summary>
    /// 皮肤贴图集合。传入的既可以是单张 PNG（所有部件共用），也可以是一个目录：
    /// 目录里按部件名放 {部件}.png，default.png 作为没有对应贴图时的兜底。
    /// 巨龙兽的身体、四肢和武器用的是三张不同的贴图，单张必然张冠李戴。
    /// </summary>
    private sealed class SkinTextures
    {
        /// <summary>没有任何贴图时的中性灰，至少不偏色。</summary>
        private static readonly MeshMaterial Grey = new MeshMaterial(0.78f, 0.78f, 0.78f);

        private readonly Dictionary<string, DecodedImage> _parts = new(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<DecodedImage, MeshMaterial> _materials = new();

        private readonly DecodedImage? _fallback;

        public SkinTextures(string? path)
        {
            if (path is null)
                return;

            if (Directory.Exists(path))
            {
                foreach (var file in Directory.GetFiles(path, "*.png"))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    var image = PngDecoder.Decode(file);
                    if (name.Equals("default", StringComparison.OrdinalIgnoreCase))
                        _fallback = image;
                    else
                        _parts[name] = image;
                }

                return;
            }

            if (File.Exists(path))
                _fallback = PngDecoder.Decode(path);
        }

        public MeshMaterial Material(string partName)
        {
            if (Get(partName) is not { } image)
                return Grey;

            if (_materials.TryGetValue(image, out var cached))
                return cached;

            var material = new MeshMaterial(1f, 1f, 1f, image);
            _materials[image] = material;
            return material;
        }

        public string Describe(string? path)
        {
            if (_parts.Count == 0 && _fallback is null)
                return "贴图：(无)";

            if (_parts.Count == 0)
            {
                var single = _fallback.GetValueOrDefault();
                return $"贴图：{path}（{single.Width}×{single.Height}）";
            }

            var fallback = _fallback is { } defaultImage
                ? $"{defaultImage.Width}×{defaultImage.Height}"
                : "无";
            return $"贴图：{path}（部件 {_parts.Count} 张，默认 {fallback}）";
        }

        private DecodedImage? Get(string partName) =>
            _parts.TryGetValue(partName, out var image) ? image : _fallback;
    }

    /// <summary>读一个动作目录下的全部 f###.obj，按文件名排序，逐帧转成引擎地图坐标。</summary>
    private static List<MeshPart[]> LoadFrames(string directory, float cos, float sin, SkinTextures skin)
    {
        var frames = new List<MeshPart[]>();
        if (!Directory.Exists(directory))
            return frames;

        var files = Directory.GetFiles(directory, "*.obj");
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var scene = ObjFile.Load(file, gltfAxis: false);
            frames.Add(Transform(scene, cos, sin, skin));
        }

        return frames;
    }

    /// <summary>
    /// Blender 的 Z-up 世界坐标 → 引擎地图坐标，再按固定偏航绕 Z 转一次：
    /// 东 = blender X、南 = −blender Y、上 = blender Z。
    /// </summary>
    private static MeshPart[] Transform(MeshScene scene, float cos, float sin, SkinTextures skin)
    {
        var parts = new MeshPart[scene.Parts.Count];
        for (var index = 0; index < parts.Length; index++)
        {
            var part = scene.Parts[index];
            var positions = part.Positions;
            var normals = part.Normals;

            var mappedPositions = new float[positions.Length];
            for (var i = 0; i + 2 < positions.Length; i += 3)
            {
                var east = positions[i];
                var south = -positions[i + 1];
                var up = positions[i + 2];

                mappedPositions[i] = east * cos - south * sin;
                mappedPositions[i + 1] = east * sin + south * cos;
                mappedPositions[i + 2] = up;
            }

            float[] mappedNormals;
            if (normals.Length == positions.Length)
            {
                mappedNormals = new float[normals.Length];
                for (var i = 0; i + 2 < normals.Length; i += 3)
                {
                    var east = normals[i];
                    var south = -normals[i + 1];
                    var up = normals[i + 2];

                    mappedNormals[i] = east * cos - south * sin;
                    mappedNormals[i + 1] = east * sin + south * cos;
                    mappedNormals[i + 2] = up;
                }
            }
            else
            {
                mappedNormals = Array.Empty<float>();
            }

            parts[index] = new MeshPart(part.Name, mappedPositions, mappedNormals,
                part.Uvs, part.Indices, skin.Material(part.Name));
        }

        return parts;
    }

    /// <summary>一帧里所有部件的顶点质心（只看水平面，高度不动）。</summary>
    private static (float X, float Y) Centroid(MeshPart[] frame)
    {
        var sumX = 0.0;
        var sumY = 0.0;
        var count = 0;

        foreach (var part in frame)
        {
            var positions = part.Positions;
            for (var i = 0; i + 2 < positions.Length; i += 3)
            {
                sumX += positions[i];
                sumY += positions[i + 1];
                count++;
            }
        }

        return count == 0 ? (0f, 0f) : ((float)(sumX / count), (float)(sumY / count));
    }

    /// <summary>把整帧水平平移到参考质心上，抵消动画自带的根位移。</summary>
    private static void Recenter(MeshPart[] frame, (float X, float Y) reference)
    {
        var (x, y) = Centroid(frame);
        var dx = x - reference.X;
        var dy = y - reference.Y;

        foreach (var part in frame)
        {
            var positions = part.Positions;
            for (var i = 0; i + 2 < positions.Length; i += 3)
            {
                positions[i] -= dx;
                positions[i + 1] -= dy;
            }
        }
    }

    /// <summary>把所有帧的顶点算成一份并集包围盒，动画全程共用。</summary>
    private static MeshBounds UnionBounds(IReadOnlyList<MeshPart[]> frames)
    {
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var minZ = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;

        foreach (var frame in frames)
        {
            foreach (var part in frame)
            {
                var positions = part.Positions;
                for (var i = 0; i + 2 < positions.Length; i += 3)
                {
                    minX = MathF.Min(minX, positions[i]);
                    maxX = MathF.Max(maxX, positions[i]);
                    minY = MathF.Min(minY, positions[i + 1]);
                    maxY = MathF.Max(maxY, positions[i + 1]);
                    minZ = MathF.Min(minZ, positions[i + 2]);
                }
            }
        }

        if (minX == float.MaxValue)
            return new MeshBounds(0f, 0f, 0f, 1f);

        return new MeshBounds(
            (minX + maxX) * 0.5f,
            (minY + maxY) * 0.5f,
            minZ,
            MathF.Max(0.0001f, MathF.Max(maxX - minX, maxY - minY)));
    }

    private static void Blit(byte[] atlas, int atlasWidth, int atlasHeight, int cellX, int cellY,
        VoxelRaster raster)
    {
        for (var y = 0; y < raster.Height; y++)
        {
            var target = ((cellY + y) * atlasWidth + cellX) * 4;
            var source = (y * raster.Width) * 4;

            if (target < 0 || cellY + y >= atlasHeight)
                continue;

            Array.Copy(raster.Pixels, source, atlas, target, raster.Width * 4);
        }
    }

    /// <summary>把图集里的一块按 2×2 取最大透明度压成半尺寸剪影。</summary>
    private static void BlitShadow(byte[] target, int targetWidth, int cellWidth, int cellHeight, int cellX,
        int cellY, byte[] source, int sourceWidth, int sourceHeight, int sourceX, int sourceY, int sourceCellW,
        int sourceCellH)
    {
        for (var y = 0; y < cellHeight; y++)
        {
            var sourceRow0 = sourceY + y * 2;
            var sourceRow1 = Math.Min(sourceRow0 + 1, sourceY + sourceCellH - 1);

            for (var x = 0; x < cellWidth; x++)
            {
                var covered = false;
                for (var sy = 0; sy < 2 && !covered; sy++)
                {
                    var row = sy == 0 ? sourceRow0 : sourceRow1;
                    if (row < 0 || row >= sourceHeight)
                        continue;

                    for (var sx = 0; sx < 2 && !covered; sx++)
                    {
                        var column = sourceX + x * 2 + sx;
                        if (column < 0 || column >= sourceWidth)
                            continue;

                        if (source[(row * sourceWidth + column) * 4 + 3] != 0)
                            covered = true;
                    }
                }

                var offset = ((cellY + y) * targetWidth + cellX + x) * 4;
                if (covered)
                    target[offset + 3] = ShadowAlpha;
            }
        }
    }

    private static void WriteManifest(string path, string type, float targetCells,
        IReadOnlyList<(string Name, float Fps, int Frames, int CellW, int CellH, int ShadowCellW, int ShadowCellH,
            float[,] Anchors, string Atlas, string Shadow)> actions)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });

        writer.WriteStartObject();
        writer.WriteString("type", type);
        writer.WriteNumber("directions", Directions);
        writer.WriteNumber("targetCells", targetCells);

        writer.WriteStartArray("actions");
        foreach (var action in actions)
        {
            writer.WriteStartObject();
            writer.WriteString("name", action.Name);
            writer.WriteNumber("fps", action.Fps);
            writer.WriteNumber("frames", action.Frames);
            writer.WriteNumber("cellWidth", action.CellW);
            writer.WriteNumber("cellHeight", action.CellH);
            writer.WriteNumber("shadowCellWidth", action.ShadowCellW);
            writer.WriteNumber("shadowCellHeight", action.ShadowCellH);
            writer.WriteString("atlas", action.Atlas);
            writer.WriteString("shadow", action.Shadow);

            writer.WriteStartArray("anchors");
            for (var f = 0; f < action.Frames; f++)
            {
                writer.WriteStartArray();
                for (var d = 0; d < Directions * 2; d++)
                    writer.WriteNumberValue(MathF.Round(action.Anchors[f, d], 1));
                writer.WriteEndArray();
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>预览图：一行一个动作、一列一帧，都取 0 号朝向，方便肉眼核对动作是否连贯。</summary>
    private static void WritePreview(string path,
        IReadOnlyList<(string Name, float Fps, int Frames, int CellW, int CellH, int ShadowCellW, int ShadowCellH,
            float[,] Anchors, string Atlas, string Shadow)> actions, string directory)
    {
        if (actions.Count == 0)
            return;

        var columns = 1;
        var cellW = 1;
        var cellH = 1;
        foreach (var action in actions)
        {
            columns = Math.Max(columns, action.Frames);
            cellW = Math.Max(cellW, action.CellW);
            cellH = Math.Max(cellH, action.CellH);
        }

        var width = columns * cellW;
        var height = actions.Count * cellH;
        var pixels = new byte[width * height * 4];

        for (var row = 0; row < actions.Count; row++)
        {
            var action = actions[row];
            var atlasPath = Path.Combine(directory, action.Atlas);
            if (!File.Exists(atlasPath))
                continue;

            var image = PngDecoder.Decode(atlasPath);
            for (var f = 0; f < action.Frames; f++)
            {
                for (var y = 0; y < action.CellH; y++)
                {
                    var source = ((f * action.CellH + y) * image.Width) * 4;
                    var target = ((row * cellH + y) * width + f * cellW) * 4;
                    Array.Copy(image.Rgba, source, pixels, target, action.CellW * 4);
                }
            }
        }

        PngWriter.Save(path, width, height, pixels);
    }
}
