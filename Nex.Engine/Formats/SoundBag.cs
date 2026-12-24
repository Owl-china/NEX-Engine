#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Nex.Engine.Formats;

/// <summary>
/// audio.idx 里的一条声音索引。原版 RA2/YR 把音效拆成两个文件：
/// audio.idx 存名字、偏移、采样率与压缩参数，audio.bag 存压缩后的采样数据。
/// 两个文件都嵌在 language.mix 的 audio.mix 里（YR 版本在 langmd.mix 的 audiomd.mix）。
///
/// 条目固定 36 字节：名字 16 字节（补零）+ 偏移 + 长度 + 采样率 + 标志 + 分块大小；
/// 文件头 12 字节：'GABA' + 固定值 + 条目数。
/// </summary>
public readonly record struct SoundIndexEntry(
    string Name,
    long Offset,
    int Size,
    int SampleRate,
    int Flags,
    int ChunkSize);

/// <summary>解码完成后的一段单声道 16 位采样。</summary>
public sealed class SoundClip
{
    public SoundClip(short[] samples, int sampleRate)
    {
        Samples = samples;
        SampleRate = sampleRate;
    }

    public short[] Samples { get; }

    public int SampleRate { get; }

    public float Duration => SampleRate > 0 ? Samples.Length / (float)SampleRate : 0f;
}

/// <summary>
/// 原版音效库：按名字从 audio.idx / audio.bag 取一段声音并解码成 PCM。
/// 采样格式有两种，靠条目的 ChunkSize 区分：
///   ChunkSize &gt; 0 → IMA ADPCM（每块开头 4 字节是初始采样 + 步进索引，后面是 4 位半字节）；
///   ChunkSize = 0 → 16 位小端 PCM。
/// 素材缺失或格式不认识时一律返回 null，调用方静默跳过。
/// </summary>
public sealed class SoundBag : IDisposable
{
    private const int HeaderSize = 12;
    private const int EntrySize = 36;
    private const int CacheLimit = 96;

    /// <summary>IMA ADPCM 的步进表与索引修正表（与原版编码器一致）。</summary>
    private static readonly int[] StepTable =
    {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31,
        34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
        157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
        724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024,
        3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
        15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    };

    private static readonly int[] IndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };

    private readonly record struct Source(
        MixArchive Mix,
        MixArchive.Entry Bag,
        Dictionary<string, SoundIndexEntry> Index);

    private readonly List<MixArchive> _roots;
    private readonly List<Source> _sources;
    private readonly Dictionary<string, SoundClip?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _cacheOrder = new();

    /// <summary>开发核查逐包读取，不能让同名高优先级采样掩盖低优先级条目的损坏。</summary>
    public IEnumerable<(int Package, string Name, SoundClip? Clip)> ReadSamples()
    {
        for (int i = 0; i < _sources.Count; ++i)
            foreach (var entry in _sources[i].Index.Values)
                yield return (i, entry.Name, ReadEntry(_sources[i], entry));
    }

    public int Count => _sources.Count;

    /// <summary>当前已索引的声音条数（多处来源相加）。</summary>
    public int EntryCount { get; }

    private SoundBag(List<MixArchive> roots, List<Source> sources, int entryCount)
    {
        _roots = roots;
        _sources = sources;
        EntryCount = entryCount;
    }

    /// <summary>
    /// 打开游戏目录下的音效包。先取 YR 的 audiomd.mix，再补 RA2 的 audio.mix：
    /// 两代音效名字有重叠，YR 版本优先。都不存在时返回 null。
    /// </summary>
    public static SoundBag? Open(string gameDirectory)
    {
        var roots = new List<MixArchive>();
        var sources = new List<Source>();
        var entryCount = 0;

        foreach (var (rootName, nestedName) in new[] { ("langmd.mix", "audiomd.mix"), ("language.mix", "audio.mix") })
        {
            var path = Path.Combine(gameDirectory, rootName);
            if (!File.Exists(path))
                continue;

            if (!TryOpenSource(path, nestedName, out var root, out var source))
                continue;

            roots.Add(root!);
            sources.Add(source);
            entryCount += source.Index.Count;
        }

        if (sources.Count == 0)
        {
            foreach (var root in roots)
                root.Dispose();

            return null;
        }

        return new SoundBag(roots, sources, entryCount);
    }

    private static bool TryOpenSource(string rootPath, string nestedName,
        out MixArchive? root, out Source source)
    {
        root = null;
        source = default;

        try
        {
            var opened = MixArchive.OpenFile(rootPath);
            var mix = opened.OpenNested(nestedName);
            if (mix is null || !mix.TryFind("audio.idx", out var idxEntry) || !mix.TryFind("audio.bag", out var bagEntry))
            {
                mix?.Dispose();
                opened.Dispose();
                return false;
            }

            var entries = ParseIndex(mix.ReadEntry(idxEntry));
            var index = new Dictionary<string, SoundIndexEntry>(entries.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (entry.Name.Length > 0)
                    index[entry.Name] = entry;
            }

            root = opened;
            source = new Source(mix, bagEntry, index);
            return true;
        }
        catch
        {
            root?.Dispose();
            return false;
        }
    }

    /// <summary>解析 audio.idx 的字节内容；条目数写错时按实际长度截断。</summary>
    public static IReadOnlyList<SoundIndexEntry> ParseIndex(byte[] data)
    {
        var entries = new List<SoundIndexEntry>();
        if (data.Length < HeaderSize)
            return entries;

        var declared = BitConverter.ToUInt32(data, 8);
        var capacity = (uint)((data.Length - HeaderSize) / EntrySize);
        var count = (int)Math.Min(declared, capacity);

        for (var i = 0; i < count; i++)
        {
            var offset = HeaderSize + i * EntrySize;
            var name = Encoding.ASCII.GetString(data, offset, 16).TrimEnd('\0').Trim();
            if (name.Length == 0)
                continue;

            entries.Add(new SoundIndexEntry(
                name,
                BitConverter.ToUInt32(data, offset + 16),
                (int)BitConverter.ToUInt32(data, offset + 20),
                (int)BitConverter.ToUInt32(data, offset + 24),
                (int)BitConverter.ToUInt32(data, offset + 28),
                (int)BitConverter.ToUInt32(data, offset + 32)));
        }

        return entries;
    }

    public bool Contains(string name)
    {
        foreach (var source in _sources)
            if (source.Index.ContainsKey(name))
                return true;

        return false;
    }

    /// <summary>按名字取一段解码后的采样；名字不存在或解码失败返回 null。</summary>
    public SoundClip? Read(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        if (_cache.TryGetValue(name, out var cached))
            return cached;

        SoundClip? clip = null;
        foreach (var source in _sources)
        {
            if (!source.Index.TryGetValue(name, out var entry))
                continue;

            clip = ReadEntry(source, entry);
            break;
        }

        Remember(name, clip);
        return clip;
    }

    private static SoundClip? ReadEntry(Source source, SoundIndexEntry entry)
    {
        try
        {
            var data = source.Mix.ReadEntryRange(source.Bag, entry.Offset, entry.Size);
            return Decode(data, entry.SampleRate, entry.ChunkSize);
        }
        catch
        {
            return null;
        }
    }

    private void Remember(string name, SoundClip? clip)
    {
        if (!_cache.ContainsKey(name))
            _cacheOrder.Enqueue(name);

        _cache[name] = clip;

        while (_cacheOrder.Count > CacheLimit)
            _cache.Remove(_cacheOrder.Dequeue());
    }

    /// <summary>
    /// 把一条条目解码成单声道 PCM。ChunkSize &gt; 0 走 IMA ADPCM，
    /// 否则按 16 位小端 PCM 处理（原版少数循环音效用这种未压缩格式）。
    /// </summary>
    public static SoundClip? Decode(byte[] data, int sampleRate, int chunkSize)
    {
        if (data.Length < 2)
            return null;

        if (sampleRate <= 0)
            sampleRate = 22050;

        if (chunkSize > 0)
        {
            var samples = DecodeIma(data, chunkSize);
            return samples.Length == 0 ? null : new SoundClip(samples, sampleRate);
        }

        var count = data.Length / 2;
        var pcm = new short[count];
        for (var i = 0; i < count; i++)
            pcm[i] = (short)(data[i * 2] | (data[i * 2 + 1] << 8));

        return new SoundClip(pcm, sampleRate);
    }

    /// <summary>
    /// IMA ADPCM 解码。每 chunkSize 字节为一块，块头 4 字节：
    /// 初始采样（16 位小端）+ 步进索引 + 保留字节；其余字节每字节两个半字节，
    /// 低半字节在前——这是 Westwood 编码器的顺序，反了会听到明显的噪声。
    /// </summary>
    private static short[] DecodeIma(byte[] data, int chunkSize)
    {
        if (chunkSize <= 4)
            return Array.Empty<short>();

        var chunkCount = (data.Length + chunkSize - 1) / chunkSize;
        var total = 0;
        for (var chunk = 0; chunk < chunkCount; chunk++)
        {
            var size = Math.Min(chunkSize, data.Length - chunk * chunkSize);
            if (size >= 4)
                total += 1 + (size - 4) * 2;
        }

        var samples = new short[total];
        var written = 0;

        for (var chunk = 0; chunk < chunkCount; chunk++)
        {
            var start = chunk * chunkSize;
            var size = Math.Min(chunkSize, data.Length - start);
            if (size < 4)
                continue;

            var predictor = (int)(short)(data[start] | (data[start + 1] << 8));
            var index = Math.Clamp((int)data[start + 2], 0, StepTable.Length - 1);
            samples[written++] = (short)predictor;

            for (var i = start + 4; i < start + size; i++)
            {
                var value = data[i];
                predictor = DecodeNibble(predictor, ref index, value & 0x0F);
                samples[written++] = (short)predictor;
                predictor = DecodeNibble(predictor, ref index, value >> 4);
                samples[written++] = (short)predictor;
            }
        }

        return samples;
    }

    internal static int DecodeNibble(int predictor, ref int index, int nibble)
    {
        var step = StepTable[index];
        var delta = step >> 3;
        if ((nibble & 1) != 0)
            delta += step >> 2;
        if ((nibble & 2) != 0)
            delta += step >> 1;
        if ((nibble & 4) != 0)
            delta += step;
        if ((nibble & 8) != 0)
            delta = -delta;

        predictor += delta;
        predictor = Math.Clamp(predictor, short.MinValue, short.MaxValue);

        index = Math.Clamp(index + IndexTable[nibble], 0, StepTable.Length - 1);
        return predictor;
    }

    public void Dispose()
    {
        foreach (var root in _roots)
            root.Dispose();

        _roots.Clear();
        _sources.Clear();
        _cache.Clear();
        _cacheOrder.Clear();
    }
}
#endif
