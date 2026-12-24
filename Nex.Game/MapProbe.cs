using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 地图探测：扫描原版 MIX 里的全部条目，把看起来像地图 INI 的条目
/// （以 [Basic] / [Map] / [IsoMapPack5] 开头的文本）列出来，
/// 解开 [IsoMapPack5] 并核对瓦片记录，用来确认格式细节。
/// 只用于开发期核对格式，不参与游戏运行。
/// </summary>
internal static class MapProbe
{
    public static string Run(string mixPath, string? nestedName)
    {
        var report = new StringBuilder();
        report.AppendLine($"MIX：{mixPath}{(nestedName is null ? string.Empty : " / " + nestedName)}");

        using var root = MixArchive.OpenFile(mixPath);
        using var mix = nestedName is null ? null : root.OpenNested(nestedName)
            ?? throw new InvalidDataException($"找不到内嵌包 {nestedName}");
        var archive = mix ?? root;

        report.AppendLine($"条目总数：{archive.Count}");

        var found = 0;
        var inspected = 0;
        foreach (var pair in archive.Index)
        {
            if (pair.Value.Length < 2048 || pair.Value.Length > 4 * 1024 * 1024)
                continue;

            inspected++;
            byte[] data;
            try
            {
                data = archive.ReadEntry(pair.Value);
            }
            catch
            {
                continue;
            }

            if (!LooksLikeMapIni(data, out var head))
                continue;

            found++;
            report.AppendLine();
            report.AppendLine($"条目 {pair.Key:X8}  大小 {pair.Value.Length}");
            report.Append(head);

            if (found == 1)
            {
                var preview = DecodeText(data).Replace("\r", string.Empty);
                report.AppendLine("  ---- 文件前 800 字符 ----");
                report.AppendLine(preview[..Math.Min(800, preview.Length)]);
                report.AppendLine("  ---- 预览结束 ----");
            }

            var text = DecodeText(data);
            report.AppendLine($"  [Basic] Name = {ReadValue(text, "Basic", "Name")}");
            report.AppendLine($"  [Basic] NewINIFormat = {ReadValue(text, "Basic", "NewINIFormat")}");
            report.AppendLine($"  [Map] Size = {ReadValue(text, "Map", "Size")}  Width = {ReadValue(text, "Map", "Width")}  Height = {ReadValue(text, "Map", "Height")}");
            report.AppendLine($"  [Map] Theater = {ReadValue(text, "Map", "Theater")}");
            report.AppendLine($"  [Waypoints] {DescribeWaypoints(text)}");

            var (width, height) = ReadSize(text);
            report.AppendLine($"  尺寸 {width}x{height}  等距格数 {(2L * width - 1) * height}");

            report.AppendLine($"  [Structures] {CountEntries(text, "Structures")} 条  [Units] {CountEntries(text, "Units")} 条"
                + $"  [Infantry] {CountEntries(text, "Infantry")} 条  [Terrain] {CountEntries(text, "Terrain")} 条");
            var sample = FirstEntry(text, "Structures");
            if (sample is not null)
                report.AppendLine($"  Structures 首条：{sample}");

            DescribeTiles(report, text, width, height);
        }

        report.AppendLine();
        report.AppendLine($"检查条目 {inspected}，识别为地图 {found}");

        // 一个地图都没识别出来时，打印前几个条目的原始字节，用来判断是不是压缩/加密过的数据
        if (found == 0)
        {
            var dumped = 0;
            foreach (var pair in archive.Index)
            {
                if (dumped >= 5)
                    break;

                if (pair.Value.Length < 64)
                    continue;

                byte[] data;
                try
                {
                    data = archive.ReadEntry(pair.Value);
                }
                catch
                {
                    continue;
                }

                var hex = new StringBuilder();
                for (var i = 0; i < Math.Min(64, data.Length); i++)
                    hex.Append(data[i].ToString("X2")).Append(' ');
                report.AppendLine($"  条目 {pair.Key:X8} 大小 {pair.Value.Length} 头部：{hex}");
                dumped++;
            }
        }

        return report.ToString();
    }

    /// <summary>
    /// 解开 [IsoMapPack5]：整段 base64 → 逐块「输入长度/输出长度 + LZO 数据」→ 拼成瓦片表。
    /// 每格 11 字节：short X / short Y / int TileIndex / byte SubTile / byte Level / byte IceGrowth。
    /// </summary>
    private static void DescribeTiles(StringBuilder report, string text, int width, int height)
    {
        var chunks = ReadOrderedValues(text, "IsoMapPack5");
        var joined = string.Concat(chunks);
        if (joined.Length == 0)
        {
            report.AppendLine("  IsoMapPack5：无数据（平地地图）");
            return;
        }

        byte[] packed;
        try
        {
            packed = Convert.FromBase64String(joined);
        }
        catch (FormatException exception)
        {
            report.AppendLine($"  IsoMapPack5 base64 解码失败：{exception.Message}");
            return;
        }

        var raw = new List<byte>();
        var position = 0;
        var blockIndex = 0;
        var failed = false;

        while (position + 4 <= packed.Length)
        {
            var inputSize = packed[position] | (packed[position + 1] << 8);
            var outputSize = packed[position + 2] | (packed[position + 3] << 8);
            position += 4;

            if (inputSize == 0 || position + inputSize > packed.Length)
            {
                report.AppendLine($"  IsoMapPack5：第 {blockIndex} 块头无效（输入 {inputSize}，输出 {outputSize}，剩余 {packed.Length - position}）");
                failed = true;
                break;
            }

            var block = new byte[inputSize];
            Array.Copy(packed, position, block, 0, inputSize);
            position += inputSize;

            try
            {
                raw.AddRange(Lzo.Decompress(block, outputSize));
            }
            catch (Exception exception)
            {
                report.AppendLine($"  IsoMapPack5：第 {blockIndex} 块解压失败（输入 {inputSize}，输出 {outputSize}）：{exception.Message}");
                failed = true;
                break;
            }

            blockIndex++;
        }

        if (failed)
            return;

        var rawArray = raw.ToArray();
        var cells = rawArray.Length / 11;
        report.AppendLine($"  IsoMapPack5：{blockIndex} 块 / 包体 {packed.Length} 字节 / 解出 {rawArray.Length} 字节 / {cells} 格");

        var minX = int.MaxValue;
        var maxX = int.MinValue;
        var minY = int.MaxValue;
        var maxY = int.MinValue;
        var minTile = int.MaxValue;
        var maxTile = int.MinValue;
        var evenSum = 0;
        var oddSum = 0;
        var levels = new HashSet<int>();
        var subTiles = new HashSet<int>();
        var setCounts = new Dictionary<int, int>();

        for (var i = 0; i < cells; i++)
        {
            var offset = i * 11;
            var x = BitConverter.ToInt16(rawArray, offset);
            var y = BitConverter.ToInt16(rawArray, offset + 2);
            var tile = BitConverter.ToInt32(rawArray, offset + 4);
            var sub = rawArray[offset + 8];
            var level = rawArray[offset + 9];

            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
            minTile = Math.Min(minTile, tile);
            maxTile = Math.Max(maxTile, tile);
            levels.Add(level);
            subTiles.Add(sub);

            if (((x + y) & 1) == 0)
                evenSum++;
            else
                oddSum++;

            var set = tile >> 8;
            setCounts[set] = setCounts.TryGetValue(set, out var count) ? count + 1 : 1;
        }

        report.AppendLine($"  坐标范围 X {minX}..{maxX}  Y {minY}..{maxY}  奇偶 {(evenSum)}/{(oddSum)}");
        report.AppendLine($"  超出 X>={width} 的 {CountOver(rawArray, 0, width)} 条，Y>={height} 的 {CountOver(rawArray, 2, height)} 条");
        report.AppendLine($"  瓦片号 {minTile}..{maxTile}  高度等级 {string.Join(',', levels)}  子块 {string.Join(',', subTiles)}");

        var setParts = new List<string>();
        foreach (var pair in setCounts)
            setParts.Add($"{pair.Key}×{pair.Value}");
        report.AppendLine($"  瓦片号高字节（集号）分布：{string.Join(' ', setParts)}");

        for (var i = 0; i < Math.Min(4, cells); i++)
        {
            var offset = i * 11;
            report.AppendLine($"  记录{i}：X={BitConverter.ToInt16(rawArray, offset)} Y={BitConverter.ToInt16(rawArray, offset + 2)}"
                + $" Tile={BitConverter.ToInt32(rawArray, offset + 4)} Sub={rawArray[offset + 8]} Level={rawArray[offset + 9]} Last={rawArray[offset + 10]}");
        }

        for (var i = Math.Max(0, cells - 4); i < cells; i++)
        {
            var offset = i * 11;
            report.AppendLine($"  记录{i}：X={BitConverter.ToInt16(rawArray, offset)} Y={BitConverter.ToInt16(rawArray, offset + 2)}"
                + $" Tile={BitConverter.ToInt32(rawArray, offset + 4)} Sub={rawArray[offset + 8]} Level={rawArray[offset + 9]} Last={rawArray[offset + 10]}");
        }

        // 逐条打印前 12 条的坐标，用来推断坐标变换（等距坐标 ↔ 地图格）
        var coords = new StringBuilder();
        for (var i = 0; i < Math.Min(12, cells); i++)
        {
            var offset = i * 11;
            coords.Append($"({BitConverter.ToInt16(rawArray, offset)},{BitConverter.ToInt16(rawArray, offset + 2)}) ");
        }

        report.AppendLine($"  前 12 条坐标：{coords}");

        // 逐行统计：每个 Y 有多少条、X 的范围，用来看包装坐标的菱形结构
        var rows = new SortedDictionary<int, (int Count, int Min, int Max)>();
        for (var i = 0; i < cells; i++)
        {
            var offset = i * 11;
            var x = BitConverter.ToInt16(rawArray, offset);
            var y = BitConverter.ToInt16(rawArray, offset + 2);
            if (rows.TryGetValue(y, out var row))
                rows[y] = (row.Count + 1, Math.Min(row.Min, x), Math.Max(row.Max, x));
            else
                rows[y] = (1, x, x);
        }

        var rowText = new StringBuilder();
        foreach (var pair in rows)
        {
            if (pair.Key <= 6 || pair.Key >= 105 || pair.Key % 10 == 0)
                rowText.Append($"Y={pair.Key}:{pair.Value.Count}[{pair.Value.Min}..{pair.Value.Max}] ");
        }

        report.AppendLine($"  行结构：{rowText}");
    }

    private static int CountOver(byte[] raw, int fieldOffset, int threshold)
    {
        var cells = raw.Length / 11;
        var count = 0;
        for (var i = 0; i < cells; i++)
            if (BitConverter.ToInt16(raw, i * 11 + fieldOffset) >= threshold)
                count++;

        return count;
    }

    private static string DescribeWaypoints(string text)
    {
        var values = ReadOrderedPairValues(text, "Waypoints");
        if (values.Count == 0)
            return "无";

        var parts = new List<string>();
        foreach (var pair in values)
            parts.Add($"{pair.Key}=({pair.Value})");

        return string.Join(' ', parts);
    }

    private static int CountEntries(string text, string sectionName)
    {
        var count = 0;
        var inSection = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                continue;

            if (line[0] == '[')
            {
                var end = line.IndexOf(']');
                inSection = end > 1 && line[1..end].Trim().Equals(sectionName, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inSection && line.Contains('='))
                count++;
        }

        return count;
    }

    private static string? FirstEntry(string text, string sectionName)
    {
        var inSection = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                continue;

            if (line[0] == '[')
            {
                var end = line.IndexOf(']');
                inSection = end > 1 && line[1..end].Trim().Equals(sectionName, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inSection && line.Contains('='))
                return line;
        }

        return null;
    }

    private static List<(string Key, string Value)> ReadOrderedPairValues(string text, string sectionName)
    {
        var result = new List<(string, string)>();
        var inSection = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                continue;

            if (line[0] == '[')
            {
                var end = line.IndexOf(']');
                inSection = end > 1 && line[1..end].Trim().Equals(sectionName, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inSection)
                continue;

            var separator = line.IndexOf('=');
            if (separator > 0)
                result.Add((line[..separator].Trim(), line[(separator + 1)..].Trim()));
        }

        return result;
    }

    /// <summary>把 [IsoMapPack5] 的分块值按顺序拼起来再 base64 解码。</summary>
    private static List<string> ReadOrderedValues(string text, string sectionName)
    {
        var values = new List<string>();
        foreach (var pair in ReadOrderedPairValues(text, sectionName))
            values.Add(pair.Item2);

        return values;
    }

    private static string? ReadValue(string text, string section, string key)
    {
        var inSection = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                continue;

            if (line[0] == '[')
            {
                var end = line.IndexOf(']');
                inSection = end > 1 && line[1..end].Trim().Equals(section, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inSection)
                continue;

            var separator = line.IndexOf('=');
            if (separator > 0 && line[..separator].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return line[(separator + 1)..].Trim();
        }

        return null;
    }

    /// <summary>地图尺寸：优先 [Map] Size=0,0,W,H，退路是 Width / Height。</summary>
    private static (int Width, int Height) ReadSize(string text)
    {
        var size = ReadValue(text, "Map", "Size");
        if (!string.IsNullOrEmpty(size))
        {
            var parts = size.Split(',');
            if (parts.Length >= 4
                && int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
                && int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                return (w, h);
        }

        var width = ReadValue(text, "Map", "Width");
        var height = ReadValue(text, "Map", "Height");
        return (int.TryParse(width, out var parsedWidth) ? parsedWidth : 0,
            int.TryParse(height, out var parsedHeight) ? parsedHeight : 0);
    }

    /// <summary>条目像不像地图 INI：可打印文本且带 [Basic] / [IsoMapPack5] 之类的段。</summary>
    private static bool LooksLikeMapIni(byte[] data, out string head)
    {
        head = string.Empty;
        var start = 0;
        if (data.Length > 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            start = 3;

        var first = -1;
        for (var i = start; i < Math.Min(data.Length, 256); i++)
        {
            var b = data[i];
            if (b is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t')
                continue;

            first = i;
            break;
        }

        if (first < 0 || (data[first] != (byte)'[' && data[first] != (byte)';'))
            return false;

        // 前 16KB 内不应出现 NUL 之类的控制字符，否则当二进制跳过
        var probeLength = Math.Min(data.Length, 16384);
        for (var i = first; i < probeLength; i++)
        {
            var b = data[i];
            if (b == 0)
                return false;
            if (b < 0x20 && b is not ((byte)'\r' or (byte)'\n' or (byte)'\t'))
                return false;
        }

        var span = Encoding.ASCII.GetString(data, first, Math.Min(data.Length - first, 4096));
        if (!span.Contains("[Basic]", StringComparison.OrdinalIgnoreCase)
            && !span.Contains("[IsoMapPack5]", StringComparison.OrdinalIgnoreCase))
            return false;

        var headEnd = span.IndexOf('\n');
        var secondEnd = headEnd > 0 ? span.IndexOf('\n', headEnd + 1) : -1;
        head = "  " + (secondEnd > 0 ? span[..secondEnd] : span).Replace("\r", string.Empty)
            + Environment.NewLine;
        return true;
    }

    private static string DecodeText(byte[] data)
    {
        using var reader = new StreamReader(new MemoryStream(data), Encoding.UTF8, true);
        return reader.ReadToEnd();
    }
}
