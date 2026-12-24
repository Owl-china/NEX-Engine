using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Nex.Engine;

namespace Nex.App;

/// <summary>
/// 把 C4D 渲染出来的逐帧 PNG 拼成游戏用的 8 向动作图集。
///
/// 和 AnimBaker 的区别：那边是自己光栅化 OBJ，这边是拿 C4D 已经渲好的图，
/// 所以只需要「抠背景 → 统一缩放 → 按方向对齐 → 拼图集」。
/// C4D 的 Standard 渲染器不给透明通道，背景是纯黑，这里用边界洪泛把黑底抠掉；
/// 抠出来的 alpha 是硬边，靠缩小时的面积平均自然产生半透明边缘。
/// </summary>
internal static class C4DAtlasBaker
{
    /// <summary>朝向外数，与 SHP / 引擎一致。</summary>
    private const int Directions = 8;

    /// <summary>一格朝向在屏幕上的宽度：TileWidth(60) × VoxelScale(0.6)，和 AnimBaker 一致。</summary>
    private const float CellWidth = 36f;

    /// <summary>剪影影子的透明度，与 VoxelSprite 的剪影一致。</summary>
    private const byte ShadowAlpha = 110;

    /// <summary>三通道都不超过这个值的像素算背景黑。</summary>
    private const int KeyThreshold = 8;

    /// <summary>动作表：目录名 → 播放帧率（与 AnimBaker 的节奏保持一致）。</summary>
    private static readonly (string Name, float Fps)[] ActionTable =
    {
        ("ready", 8f),
        ("walk", 8f),
        ("fire", 8f),
        ("die1", 10f),
    };

    public static string Run(string renderRoot, string outputDir, string type, float targetCells,
        float yawOffsetDegrees)
    {
        var log = new StringBuilder();
        Directory.CreateDirectory(outputDir);
        log.AppendLine($"渲染根目录：{renderRoot}");
        log.AppendLine($"偏航偏移：{yawOffsetDegrees}°");

        var actions = new List<ActionFrames>();
        foreach (var (name, fps) in ActionTable)
        {
            var directory = Path.Combine(renderRoot, name);
            if (!Directory.Exists(directory))
            {
                log.AppendLine($"{name}：目录不存在，跳过");
                continue;
            }

            var loaded = LoadAction(directory, name, log);
            if (loaded is null)
                continue;

            actions.Add(new ActionFrames(name, fps, loaded));
        }

        if (actions.Count == 0)
            throw new InvalidDataException($"在 {renderRoot} 里没有找到任何动作帧");

        // 统一缩放：所有动作共用一个比例，动作之间的大小关系才不会变。
        // 基准取第一个动作（站立）：倒地动作是躺平的，比站立宽得多，
        // 拿它当基准会把站立的巨兽缩得过小。
        // 目标是让站立最宽的一帧在屏幕上占 targetCells 格（1 格 = 36 像素）。
        var widest = 1;
        var tallest = 1;
        foreach (var sprite in actions[0].Sprites)
        {
            widest = Math.Max(widest, sprite.Width);
            tallest = Math.Max(tallest, sprite.Height);
        }

        var wantedWidth = targetCells * CellWidth;
        var scale = wantedWidth / widest;
        log.AppendLine($"最宽一帧 {widest}px，目标 {wantedWidth:0.#}px，缩放 {scale:0.0000}");

        var entries = new List<ActionEntry>();
        foreach (var action in actions)
        {
            var entry = BakeAction(action, scale, outputDir, type, yawOffsetDegrees, log);
            entries.Add(entry);
        }

        WriteManifest(Path.Combine(outputDir, $"{type}.seq.json"), type, targetCells, entries);
        log.AppendLine($"完成：{outputDir}");
        return log.ToString();
    }

    /// <summary>读一个动作目录里的 f##_d#.png，抠背景并算包围盒。</summary>
    private static Sprite[,]? LoadAction(string directory, string name, StringBuilder log)
    {
        var files = Directory.GetFiles(directory, "*.png");
        if (files.Length == 0)
        {
            log.AppendLine($"{name}：目录里没有 png，跳过");
            return null;
        }

        var frames = 0;
        var directions = 0;
        var grid = new Dictionary<(int Frame, int Direction), string>();
        foreach (var file in files)
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            var parts = stem.Split('_');
            if (parts.Length != 2 || !parts[0].StartsWith("f", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!int.TryParse(parts[0].AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var frame))
                continue;
            if (!int.TryParse(parts[1].AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var direction))
                continue;

            grid[(frame, direction)] = file;
            frames = Math.Max(frames, frame + 1);
            directions = Math.Max(directions, direction + 1);
        }

        if (frames == 0 || directions == 0)
        {
            log.AppendLine($"{name}：文件名不符合 f##_d#.png，跳过");
            return null;
        }

        var sprites = new Sprite[frames, Directions];
        for (var f = 0; f < frames; f++)
        {
            for (var d = 0; d < Directions; d++)
            {
                var key = (f, d);
                if (!grid.TryGetValue(key, out var file))
                {
                    log.AppendLine($"{name}：缺少帧 f{f:00}_d{d}.png");
                    return null;
                }

                sprites[f, d] = MakeSprite(PngDecoder.Decode(file));
            }
        }

        return sprites;
    }

    /// <summary>抠掉纯黑背景，并把包围盒缩到实际内容。</summary>
    private static Sprite MakeSprite(DecodedImage image)
    {
        var width = image.Width;
        var height = image.Height;
        var alpha = new byte[width * height];
        var visited = new bool[width * height];
        var queue = new Stack<int>();

        void Push(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height)
                return;

            var index = y * width + x;
            if (visited[index])
                return;

            var pixel = index * 4;
            if (image.Rgba[pixel] > KeyThreshold || image.Rgba[pixel + 1] > KeyThreshold
                || image.Rgba[pixel + 2] > KeyThreshold)
                return;

            queue.Push(index);
        }

        for (var x = 0; x < width; x++)
        {
            Push(x, 0);
            Push(x, height - 1);
        }

        for (var y = 0; y < height; y++)
        {
            Push(0, y);
            Push(width - 1, y);
        }

        // 从画面四边往里灌，只把和边界连通的黑色挖掉，
        // 模型内部本来就黑的像素（阴影、履带）仍然保留。
        while (queue.Count > 0)
        {
            var index = queue.Pop();
            if (visited[index])
                continue;

            visited[index] = true;
            var x = index % width;
            var y = index / width;

            Push(x - 1, y);
            Push(x + 1, y);
            Push(x, y - 1);
            Push(x, y + 1);
        }

        var minX = width;
        var minY = height;
        var maxX = -1;
        var maxY = -1;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                if (visited[index])
                {
                    alpha[index] = 0;
                    continue;
                }

                alpha[index] = 255;
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }
        }

        if (maxX < 0)
            return new Sprite(image, alpha, 0, 0, 0, 0);

        return new Sprite(image, alpha, minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    /// <summary>把一个动作的全部帧拼成一张图（8 列方向 × N 行帧），并写半分辨率影子。</summary>
    private static ActionEntry BakeAction(ActionFrames action, double scale, string outputDir, string type,
        float yawOffsetDegrees, StringBuilder log)
    {
        var frames = action.Sprites.GetLength(0);

        // 每张图对应绕 Y 轴转 d*45°；引擎的朝向 0 未必等于渲染的第 0 张，
        // 用偏航偏移把两者对齐，偏移量为正时往高编号方向转。
        var stepDegrees = 360.0 / Directions;
        var offsetColumns = (int)Math.Round(yawOffsetDegrees / stepDegrees);

        var maxW = 1;
        var maxH = 1;

        // 每一帧都按自己的包围盒居中摆放，丢掉 C4D 里的整体位移。
        // 这些动作是按帧号均匀抽样的（走路/倒地跨了几十帧，根节点会跑出去很远），
        // 保留位移会让模型飞到格子外面被裁掉；游戏里单位的位置由引擎控制，
        // 动作只需要在原地演。
        for (var f = 0; f < frames; f++)
        {
            for (var d = 0; d < Directions; d++)
            {
                var sprite = action.Sprites[f, d];
                maxW = Math.Max(maxW, (int)Math.Ceiling(sprite.Width * scale));
                maxH = Math.Max(maxH, (int)Math.Ceiling(sprite.Height * scale));
            }
        }

        const int padX = 2;
        const int padY = 3;
        var cellW = maxW + padX * 2;
        var cellH = maxH + padY * 2;
        var anchorX = cellW / 2f;
        var anchorY = cellH - padY;

        var atlas = new byte[cellW * Directions * cellH * frames * 4];
        var anchors = new float[frames, Directions * 2];

        for (var f = 0; f < frames; f++)
        {
            for (var column = 0; column < Directions; column++)
            {
                // 渲染时 C4D 是绕场景 Y 轴按 d*45° 转模型的，
                // 这里把「图集列」换算成「渲染色号」：列 d 取第 (d+offset) 张
                var source = (column + offsetColumns) % Directions;
                if (source < 0)
                    source += Directions;

                var sprite = action.Sprites[f, source];

                var contentW = Math.Max(1, (int)Math.Round(sprite.Width * scale));
                var contentH = Math.Max(1, (int)Math.Round(sprite.Height * scale));

                var originX = column * cellW + (int)Math.Round((double)anchorX - contentW / 2.0);
                var originY = f * cellH + (int)Math.Round((double)anchorY - contentH);

                BlitScaled(atlas, cellW * Directions, cellH * frames, originX, originY, sprite, contentW, contentH);

                anchors[f, column * 2] = anchorX;
                anchors[f, column * 2 + 1] = anchorY;
            }
        }

        var atlasName = $"{type}_{action.Name}.png";
        PngWriter.Save(Path.Combine(outputDir, atlasName), cellW * Directions, cellH * frames, atlas);

        var shadowCellW = Math.Max(1, (cellW + 1) / 2);
        var shadowCellH = Math.Max(1, (cellH + 1) / 2);
        var shadowAtlas = new byte[shadowCellW * Directions * shadowCellH * 4];
        for (var d = 0; d < Directions; d++)
            BlitShadow(shadowAtlas, shadowCellW * Directions, shadowCellW, shadowCellH,
                d * shadowCellW, 0, atlas, cellW * Directions, cellW, cellH, d * cellW, 0);

        var shadowName = $"{type}_{action.Name}_sh.png";
        PngWriter.Save(Path.Combine(outputDir, shadowName), shadowCellW * Directions, shadowCellH, shadowAtlas);

        log.AppendLine($"{action.Name}：{frames} 帧 × {Directions} 向，单元 {cellW}×{cellH}，" +
            $"图集 {cellW * Directions}×{cellH * frames}，影子 {shadowCellW}×{shadowCellH}");

        return new ActionEntry(action.Name, action.Fps, frames, cellW, cellH, shadowCellW, shadowCellH,
            anchors, atlasName, shadowName);
    }

    /// <summary>按面积平均把一块缩到 contentW×contentH 再画进图集。</summary>
    private static void BlitScaled(byte[] atlas, int atlasWidth, int atlasHeight, int destX, int destY,
        Sprite sprite, int contentW, int contentH)
    {
        var sourceW = sprite.Width;
        var sourceH = sprite.Height;

        for (var y = 0; y < contentH; y++)
        {
            var targetY = destY + y;
            if (targetY < 0 || targetY >= atlasHeight)
                continue;

            var sy0 = sprite.MinY + y * sourceH / contentH;
            var sy1 = Math.Max(sy0 + 1, sprite.MinY + (y + 1) * sourceH / contentH);

            for (var x = 0; x < contentW; x++)
            {
                var targetX = destX + x;
                if (targetX < 0 || targetX >= atlasWidth)
                    continue;

                var sx0 = sprite.MinX + x * sourceW / contentW;
                var sx1 = Math.Max(sx0 + 1, sprite.MinX + (x + 1) * sourceW / contentW);

                var coverage = 0;
                var sumR = 0;
                var sumG = 0;
                var sumB = 0;
                var count = 0;

                // 只遍历这个目标像素覆盖到的源矩形，避免每个像素都扫一遍整张图
                var x0 = sx0;
                var x1 = Math.Min(sx1, sprite.MinX + sprite.Width);
                var y0 = sy0;
                var y1 = Math.Min(sy1, sprite.MinY + sprite.Height);
                if (x1 <= x0 || y1 <= y0)
                    continue;

                for (var sy = y0; sy < y1; sy++)
                {
                    for (var sx = x0; sx < x1; sx++)
                    {
                        var source = (sy * sprite.Image.Width + sx) * 4;
                        count++;
                        var alpha = sprite.Alpha[sy * sprite.Image.Width + sx];
                        if (alpha == 0)
                            continue;

                        coverage++;
                        sumR += sprite.Image.Rgba[source];
                        sumG += sprite.Image.Rgba[source + 1];
                        sumB += sprite.Image.Rgba[source + 2];
                    }
                }

                if (count == 0 || coverage == 0)
                    continue;

                var alphaOut = (byte)(255 * coverage / count);
                var target = (targetY * atlasWidth + targetX) * 4;
                atlas[target] = (byte)(sumR / coverage);
                atlas[target + 1] = (byte)(sumG / coverage);
                atlas[target + 2] = (byte)(sumB / coverage);
                atlas[target + 3] = alphaOut;
            }
        }
    }

    /// <summary>把图集里的一块按 2×2 取最大透明度压成半尺寸剪影。</summary>
    private static void BlitShadow(byte[] target, int targetWidth, int cellWidth, int cellHeight, int cellX,
        int cellY, byte[] source, int sourceWidth, int sourceCellW, int sourceCellH, int sourceX, int sourceY)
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
                    for (var sx = 0; sx < 2 && !covered; sx++)
                    {
                        var column = sourceX + x * 2 + sx;
                        if (column < 0 || column >= sourceCellW)
                            continue;

                        if (source[(row * sourceWidth + column) * 4 + 3] != 0)
                            covered = true;
                    }
                }

                if (!covered)
                    continue;

                var targetIndex = ((cellY + y) * targetWidth + cellX + x) * 4;
                target[targetIndex] = 0;
                target[targetIndex + 1] = 0;
                target[targetIndex + 2] = 0;
                target[targetIndex + 3] = ShadowAlpha;
            }
        }
    }

    private static void WriteManifest(string path, string type, float targetCells,
        IReadOnlyList<ActionEntry> entries)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });

        writer.WriteStartObject();
        writer.WriteString("type", type);
        writer.WriteNumber("directions", Directions);
        writer.WriteNumber("targetCells", targetCells);

        writer.WriteStartArray("actions");
        foreach (var entry in entries)
        {
            writer.WriteStartObject();
            writer.WriteString("name", entry.Name);
            writer.WriteNumber("fps", entry.Fps);
            writer.WriteNumber("frames", entry.Frames);
            writer.WriteNumber("cellWidth", entry.CellWidth);
            writer.WriteNumber("cellHeight", entry.CellHeight);
            writer.WriteNumber("shadowCellWidth", entry.ShadowCellWidth);
            writer.WriteNumber("shadowCellHeight", entry.ShadowCellHeight);
            writer.WriteString("atlas", entry.Atlas);
            writer.WriteString("shadow", entry.Shadow);

            writer.WriteStartArray("anchors");
            for (var f = 0; f < entry.Frames; f++)
            {
                writer.WriteStartArray();
                for (var d = 0; d < Directions * 2; d++)
                    writer.WriteNumberValue(MathF.Round(entry.Anchors[f, d], 1));
                writer.WriteEndArray();
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private sealed record Sprite(DecodedImage Image, byte[] Alpha, int MinX, int MinY, int Width, int Height)
    {
        public double CenterX => MinX + Width / 2.0;

        public double BottomY => MinY + Height;
    }

    private sealed record ActionFrames(string Name, float Fps, Sprite[,] Sprites);

    private sealed record ActionEntry(string Name, float Fps, int Frames, int CellWidth, int CellHeight,
        int ShadowCellWidth, int ShadowCellHeight, float[,] Anchors, string Atlas, string Shadow);
}
