using System;
using System.Collections.Generic;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>
/// MIX 归档读取器。
///
/// RA2 的素材包使用 "RA/TS/RA2" 格式的 MIX：文件头 4 字节，前 2 字节为 0，
/// 第 3 字节的 bit1 表示头部是否被 Blowfish 加密；随后是可选的 80 字节密钥块
/// 与（可能加密的）文件索引，索引项为 12 字节：哈希、偏移、长度。
/// 偏移相对于数据区起点（索引之后）。
///
/// 同时兼容 C&amp;C（RA1/TD）格式：首字非 0，无标志位与加密。
/// </summary>
public sealed class MixArchive : IDisposable
{
    public readonly record struct Entry(long Offset, long Length);

    private static readonly uint[] CrcTable = BuildCrcTable();

    private readonly Stream _stream;
    private readonly bool _ownsStream;
    private readonly long _dataStart;
    private readonly Dictionary<uint, Entry> _index = new();

    public int Count => _index.Count;

    public IReadOnlyDictionary<uint, Entry> Index => _index;

    public string? SourcePath { get; }

    private MixArchive(Stream stream, bool ownsStream, string? sourcePath = null)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        SourcePath = sourcePath;
        _dataStart = ParseHeader();
    }

    public static MixArchive OpenFile(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            return new MixArchive(stream, true, path);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>按文件名查找（内部同时尝试经典哈希与 CRC32 哈希）。</summary>
    public bool TryFind(string name, out Entry entry)
    {
        return _index.TryGetValue(HashClassic(name), out entry)
            || _index.TryGetValue(HashCrc32(name), out entry);
    }

    public bool Contains(string name) => TryFind(name, out _);

    /// <summary>
    /// 返回根包中已登记条目的物理字节区间 [start, end)，供支持随机读取的外部解码器使用。
    /// 子包的偏移相对于父流，不能直接用于磁盘文件。重新打开过的索引也要重新核对。
    /// </summary>
    public bool TryGetFileRange(Entry entry, out long start, out long end)
    {
        start = end = 0;
        if (_stream is not FileStream file || entry.Offset < 0 || entry.Length <= 0 ||
            !_index.ContainsValue(entry))
            return false;

        var available = file.Length - _dataStart;
        if (entry.Offset > available || entry.Length > available - entry.Offset)
            return false;

        start = _dataStart + entry.Offset;
        end = start + entry.Length;
        return true;
    }

    public byte[]? ReadFile(string name)
    {
        if (!TryFind(name, out var entry))
            return null;

        return ReadEntry(entry);
    }

    public byte[] ReadEntry(Entry entry)
    {
        var buffer = new byte[entry.Length];
        _stream.Seek(_dataStart + entry.Offset, SeekOrigin.Begin);
        ReadExact(_stream, buffer);
        return buffer;
    }

    /// <summary>
    /// 只读索引项里的一段数据。声音包（audio.bag）有几十兆，
    /// 播一条音效只需要其中几百字节，不能整包读进内存。
    /// </summary>
    public byte[] ReadEntryRange(Entry entry, long offset, int length)
    {
        var available = entry.Length - offset;
        if (offset < 0 || available <= 0 || length <= 0)
            return Array.Empty<byte>();

        if (length > available)
            length = (int)available;

        var buffer = new byte[length];
        _stream.Seek(_dataStart + entry.Offset + offset, SeekOrigin.Begin);
        ReadExact(_stream, buffer);
        return buffer;
    }

    /// <summary>把某个索引项当作子归档打开（RA2 的 MIX 嵌套 MIX）。</summary>
    public MixArchive? OpenNested(string name)
    {
        if (!TryFind(name, out var entry))
            return null;

        var region = new RegionStream(_stream, _dataStart + entry.Offset, entry.Length);
        return new MixArchive(region, false, name);
    }

    private long ParseHeader()
    {
        var head = new byte[4];
        _stream.Seek(0, SeekOrigin.Begin);
        ReadExact(_stream, head);

        var isCnc = ReadUInt16(head, 0) != 0;
        var flags = isCnc ? 0 : ReadUInt16(head, 2);
        var encrypted = !isCnc && (flags & 0x2) != 0;

        if (encrypted)
            return ParseEncryptedHeader();

        var offset = isCnc ? 0 : 4;
        _stream.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[6];
        ReadExact(_stream, buffer);

        var numFiles = ReadUInt16(buffer, 0);
        var entries = new byte[numFiles * 12];
        ReadExact(_stream, entries);
        FillIndex(entries, numFiles);

        return offset + 6 + numFiles * 12;
    }

    private long ParseEncryptedHeader()
    {
        var keyBlock = new byte[80];
        _stream.Seek(4, SeekOrigin.Begin);
        ReadExact(_stream, keyBlock);

        var cipher = new Blowfish(MixKeyProvider.Unwrap(keyBlock));

        // 先解密第一个分组，得到文件数量以便推算整个索引的长度
        var first = new byte[8];
        _stream.Seek(84, SeekOrigin.Begin);
        ReadExact(_stream, first);

        var decrypted = new byte[8];
        cipher.DecryptBlock(first, decrypted);
        var numFiles = ReadUInt16(decrypted, 0);

        // 6 字节头 + 12 字节/项，按 8 字节分组向上取整
        var blockCount = (13 + numFiles * 12) / 8;
        if (blockCount < 1)
            blockCount = 1;

        var blocks = new byte[blockCount * 8];
        _stream.Seek(84, SeekOrigin.Begin);
        ReadExact(_stream, blocks);

        var header = new byte[blockCount * 8];
        for (var i = 0; i < blockCount; i++)
            cipher.DecryptBlock(new ReadOnlySpan<byte>(blocks, i * 8, 8), new Span<byte>(header, i * 8, 8));

        var entries = new byte[numFiles * 12];
        Array.Copy(header, 6, entries, 0, entries.Length);
        FillIndex(entries, numFiles);

        return 4 + 80 + blockCount * 8;
    }

    private void FillIndex(byte[] entries, int numFiles)
    {
        for (var i = 0; i < numFiles; i++)
        {
            var hash = ReadUInt32(entries, i * 12);
            var offset = ReadUInt32(entries, i * 12 + 4);
            var length = ReadUInt32(entries, i * 12 + 8);
            _index[hash] = new Entry(offset, length);
        }
    }

    /// <summary>经典哈希：大写、补零到 4 字节对齐，循环左移后累加。</summary>
    public static uint HashClassic(string name)
    {
        var padded = PadName(name, out _);
        var result = 0u;

        for (var i = 0; i < padded.Length; i += 4)
        {
            var word = ((uint)padded[i] << 24) | ((uint)padded[i + 1] << 16)
                | ((uint)padded[i + 2] << 8) | padded[i + 3];
            result = (result << 1) | (result >> 31);
            result += word;
        }

        return result;
    }

    /// <summary>RA2/TS 使用的 CRC32 文件名哈希。</summary>
    public static uint HashCrc32(string name)
    {
        var padded = PadName(name, out var padding);

        // 长度不是 4 的倍数时，实际参与哈希的字节是：名字 + (长度 % 4) + 补位字符
        if (padding > 0)
        {
            var rounded = name.Length / 4 * 4;
            padded[name.Length] = (byte)(name.Length - rounded);
            for (var i = 1; i < padding; i++)
                padded[name.Length + i] = padded[rounded];
        }

        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < padded.Length; i++)
            crc = (crc >> 8) ^ CrcTable[(crc & 0xFF) ^ padded[i]];

        return crc ^ 0xFFFFFFFFu;
    }

    private static byte[] PadName(string name, out int padding)
    {
        padding = name.Length % 4 != 0 ? 4 - name.Length % 4 : 0;
        var padded = new byte[name.Length + padding];

        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            padded[i] = (byte)(c >= 'a' && c <= 'z' ? c - 32 : c);
        }

        return padded;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (var i = 0; i < 256; i++)
        {
            var value = (uint)i;
            for (var bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;

            table[i] = value;
        }

        return table;
    }

    private static void ReadExact(Stream stream, byte[] buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var got = stream.Read(buffer, read, buffer.Length - read);
            if (got <= 0)
                throw new EndOfStreamException("MIX 归档数据不完整");
            read += got;
        }
    }

    private static ushort ReadUInt16(byte[] data, int offset) => (ushort)(data[offset] | (data[offset + 1] << 8));

    private static uint ReadUInt32(byte[] data, int offset) =>
        data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);

    public void Dispose()
    {
        if (_ownsStream)
            _stream.Dispose();
    }
}

/// <summary>父流上的一段只读区间，用于把嵌套 MIX 当作独立文件打开。</summary>
internal sealed class RegionStream : Stream
{
    private readonly Stream _parent;
    private readonly long _start;
    private readonly long _length;
    private long _position;

    public RegionStream(Stream parent, long start, long length)
    {
        _parent = parent;
        _start = start;
        _length = length;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => _position = value;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var remaining = _length - _position;
        if (remaining <= 0)
            return 0;

        if (count > remaining)
            count = (int)remaining;

        _parent.Seek(_start + _position, SeekOrigin.Begin);
        var read = _parent.Read(buffer, offset, count);
        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        _position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => _position,
        };

        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
