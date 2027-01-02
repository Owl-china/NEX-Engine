using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Nex.Engine.Formats;

namespace TileDesk;

// Preserve the original file and tile records, including values normalised by MapFile.
internal sealed class MapDocument
{
    private const int BlockSize = 8192;
    private const int Stride = MapFile.TileRecordSize;
    private readonly byte[] source, raw, packed;
    private readonly int start, end;
    private readonly string newline;
    public MapFile Map { get; }

    public MapDocument(byte[] source)
    {
        this.source = (byte[])source.Clone();
        (start, end, newline) = Locate(this.source);
        var section = MapIni.Parse(this.source).Get("IsoMapPack5")
            ?? throw new InvalidDataException("找不到地形段。");
        packed = Convert.FromBase64String(string.Concat(section.Values));

        // MapFile tolerates broken tails for preview. Editing requires complete blocks.
        using var stream = new MemoryStream();
        for (int p = 0; p < packed.Length;)
        {
            if (packed.Length - p < 4) throw new InvalidDataException("地形块头被截断。");
            int size = BinaryPrimitives.ReadUInt16LittleEndian(packed.AsSpan(p));
            int count = BinaryPrimitives.ReadUInt16LittleEndian(packed.AsSpan(p + 2));
            p += 4;
            if (size < 3 || size > packed.Length - p || count is < 1 or > BlockSize ||
                stream.Length + count > 1023 * 512 * Stride + Stride - 1 ||
                !packed.AsSpan(p + size - 3, 3).SequenceEqual("\x11\0\0"u8))
                throw new InvalidDataException("地形压缩块长度或结束标记异常。");
            stream.Write(Lzo.Decompress(packed[p..(p + size)], count));
            p += size;
        }
        raw = stream.ToArray();
        Map = MapFile.TryParse(this.source) ?? throw new InvalidDataException("地图尺寸无效。");
        if (Map.Tiles.Count != Map.CellCount || raw.Length / Stride != Map.CellCount ||
            raw.AsSpan(Map.CellCount * Stride).IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException($"地形记录不完整，应有 {Map.CellCount} 格，实际读取 {Map.Tiles.Count} 格。");
    }

    // Latin1 and the engine's line splitting make every offset a byte offset, even in a GBK map.
    private static (int Start, int End, string Newline) Locate(byte[] data)
    {
        var text = Encoding.Latin1.GetString(data);
        int start = -1, end = -1;
        bool inside = false;
        foreach (var r in text.AsSpan().Split('\n'))
        {
            var line = text.AsSpan()[r].Trim();
            if (line.IsEmpty || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line.IndexOf(']') is int close && close > 1)
            {
                inside = line[1..close].Trim().Equals("IsoMapPack5", StringComparison.OrdinalIgnoreCase);
                if (inside && start >= 0) throw new InvalidDataException("存在重复地形段，无法安全写回。");
                continue;
            }
            if (!inside || line.IndexOf('=') <= 0) continue;
            if (start < 0) start = r.Start.Value;
            end = r.End.Value;
        }
        if (start < 0) throw new InvalidDataException("地图缺少 IsoMapPack5 地形记录。");
        if (end > start && text[end - 1] == '\r') end--;
        return (start, end, start >= 2 && text[start - 2] == '\r' ? "\r\n" : "\n");
    }

    public byte[] Encode(IReadOnlyList<MapTileEntry> tiles)
    {
        if (tiles.Count != Map.Tiles.Count) throw new InvalidDataException("不支持改变地图尺寸。");
        var edited = (byte[])raw.Clone();
        for (int i = 0; i < tiles.Count; i++)
        {
            var a = Map.Tiles[i];
            var b = tiles[i];
            if (a.X != b.X || a.Y != b.Y) throw new InvalidDataException("格子坐标或顺序已改变。");
            int offset = i * Stride;
            if (a.TileIndex != b.TileIndex)
                BinaryPrimitives.WriteInt32LittleEndian(edited.AsSpan(offset + 4), b.TileIndex);
            edited[offset + 8] = b.SubTileIndex;
            edited[offset + 9] = b.Level;
            edited[offset + 10] = b.IceGrowth;
        }
        if (edited.AsSpan().SequenceEqual(raw)) return (byte[])source.Clone();

        using var payload = new MemoryStream();
        using var writer = new BinaryWriter(payload, Encoding.ASCII, leaveOpen: true);
        // Original chunk boundaries may split a record. Compare bytes, not whole cells.
        for (int p = 0, offset = 0; p < packed.Length;)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(packed.AsSpan(p));
            int count = BinaryPrimitives.ReadUInt16LittleEndian(packed.AsSpan(p + 2));
            var block = edited.AsSpan(offset, count);
            if (block.SequenceEqual(raw.AsSpan(offset, count))) writer.Write(packed, p, size + 4);
            else WriteLiteralBlock(writer, block);
            offset += count;
            p += size + 4;
        }

        string encoded = Convert.ToBase64String(payload.GetBuffer(), 0, checked((int)payload.Length));
        var lines = new StringBuilder();
        const int width = 70;
        for (int p = 0; p < encoded.Length; p += width)
        {
            if (p != 0) lines.Append(newline);
            lines.Append(p / width + 1).Append('=').Append(encoded, p, Math.Min(width, encoded.Length - p));
        }
        using var output = new MemoryStream();
        output.Write(source.AsSpan(0, start));
        output.Write(Encoding.ASCII.GetBytes(lines.ToString()));
        output.Write(source.AsSpan(end));
        byte[] result = output.ToArray();
        var check = MapFile.TryParse(result);
        if (check == null || check.Tiles.Count != tiles.Count)
            throw new InvalidDataException("地形写回后回读失败。");
        for (int i = 0; i < tiles.Count; i++)
        {
            var a = tiles[i];
            var b = check.Tiles[i];
            if (a.X != b.X || a.Y != b.Y || a.TileIndex != b.TileIndex ||
                a.SubTileIndex != b.SubTileIndex || a.Level != b.Level || a.IceGrowth != b.IceGrowth)
                throw new InvalidDataException($"地形写回后第 {i + 1} 格不一致。");
        }
        return result;
    }

    // LZO1X accepts a single literal run followed by the normal end marker.
    private static void WriteLiteralBlock(BinaryWriter writer, ReadOnlySpan<byte> data)
    {
        int count = data.Length;
        int prefix = count <= 238 ? 1 : 2 + (count - 19) / 255;
        writer.Write(checked((ushort)(prefix + count + 3)));
        writer.Write(checked((ushort)count));
        if (count <= 238) writer.Write((byte)(17 + count));
        else
        {
            writer.Write((byte)0);
            int extra = count - 18;
            while (extra > 255) { writer.Write((byte)0); extra -= 255; }
            writer.Write((byte)extra);
        }
        writer.Write(data);
        writer.Write("\x11\0\0"u8);
    }
}
