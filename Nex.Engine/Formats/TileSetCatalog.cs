using System;
using System.Collections.Generic;

namespace Nex.Engine.Formats;

/// <summary>剧场 ini 里的一个瓦片集：[TileSet####] 段落。</summary>
public sealed class TileSet
{
    public int Number { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string SetName { get; init; } = string.Empty;
    public int TilesInSet { get; init; }
    internal bool SingleTemplate { get; init; }
}

/// <summary>
/// 瓦片集目录使用 NEX 地形包内置的剧场定义，
/// 并按原版规则给出「集号 + 集内序号 + 格子坐标 → TMP 文件」。
///
/// 变体选择照抄 gamemd：变体数超过 4 的集用 8×8 晶格，
/// 变体较少的集用固定的 4×4 拉丁方，保证相邻格不会连续使用同一张图。
/// </summary>
public sealed class TileSetCatalog
{
    // gamemd 的静态 4×4 变体表（地址 0x81CCA8）
    private static readonly int[] VariantPattern4 =
    {
        0, 1, 2, 3,
        3, 2, 1, 0,
        2, 3, 0, 1,
        1, 0, 3, 2,
    };

    private readonly Ra2AssetLibrary _library;
    private readonly List<TileSet> _sets = new();
    private readonly Dictionary<(int Set, int Index), string[]> _variants = new();
    private readonly Dictionary<string, TmpFile?> _tmpCache = new(StringComparer.OrdinalIgnoreCase);

#if NEX_BETA
    // Keep only the immutable theater definition and decoded tile tables between
    // matches. Neither the open MIX files nor unrelated unit art belongs here.
    public sealed class Templates
    {
        private readonly IniFile _ini;
        private readonly string _extension;
        private readonly Dictionary<(int Set, int Index), string[]> _names;
        private readonly Dictionary<string, TmpFile?> _files;

        public Templates(TileSetCatalog source)
        {
            _ini = source.Theater;
            _extension = source.Extension;
            _names = source._variants;
            _files = source._tmpCache;
        }

        public TileSetCatalog Bind(Ra2AssetLibrary library)
            => new(library, _ini, _extension, _names, _files);
    }

    private TileSetCatalog(Ra2AssetLibrary library, IniFile ini, string extension,
        Dictionary<(int Set, int Index), string[]> variants, Dictionary<string, TmpFile?> files)
        : this(library, ini, extension)
    {
        _variants = variants;
        _tmpCache = files;
    }
#endif

    public IniFile Theater { get; }

    /// <summary>剧场瓦片扩展名：温带 .tem、雪地 .sno、城市 .urb。</summary>
    public string Extension { get; }

    // [General] 里的关键集号，-1 表示该剧场没有这个集
    public short ClearTile { get; private init; }
    public short GreenTile { get; private init; }
    public short WaterSet { get; private init; }
    public short WaterToSwampLat { get; private init; }
    public short ShorePieces { get; private init; }
    public short CliffSet { get; private init; }
    public short RoughTile { get; private init; }
    public short SandTile { get; private init; }
    public short PaveTile { get; private init; }
    public short RampBase { get; private init; }
    public short HeightBase { get; private init; }
    public short SlopeSetPieces { get; private init; }
    public short SlopeSetPieces2 { get; private init; }

    private TileSetCatalog(Ra2AssetLibrary library, IniFile theater, string extension)
    {
        _library = library;
        Theater = theater;
        Extension = extension;

        var general = theater.GetSection("General");
        ClearTile = general?.ReadShort("ClearTile") ?? -1;
        GreenTile = general?.ReadShort("GreenTile") ?? -1;
        WaterSet = general?.ReadShort("WaterSet") ?? -1;
        WaterToSwampLat = general?.ReadShort("WaterToSwampLat") ?? -1;
        ShorePieces = general?.ReadShort("ShorePieces") ?? -1;
        CliffSet = general?.ReadShort("CliffSet") ?? -1;
        RoughTile = general?.ReadShort("RoughTile") ?? -1;
        SandTile = general?.ReadShort("SandTile") ?? -1;
        PaveTile = general?.ReadShort("PaveTile") ?? -1;
        RampBase = general?.ReadShort("RampBase") ?? -1;
        HeightBase = general?.ReadShort("HeightBase") ?? -1;
        SlopeSetPieces = general?.ReadShort("SlopeSetPieces") ?? -1;
        SlopeSetPieces2 = general?.ReadShort("SlopeSetPieces2") ?? -1;

        // TileSet0000 起连续读取，遇到缺号就停，和原版引擎一致
        for (var index = 0; ; index++)
        {
            var section = theater.GetSection($"TileSet{index:D4}");
            if (section is null)
                break;

            _sets.Add(new TileSet
            {
                Number = index,
                FileName = section.ReadString("FileName", string.Empty) ?? string.Empty,
                SetName = section.ReadString("SetName", string.Empty) ?? string.Empty,
                TilesInSet = section.ReadInt("TilesInSet"),
                SingleTemplate = section.ReadBool("NexSingleTemplate"),
            });
        }
    }

    /// <summary>
    /// extension 选择 NEX 地形包，旧调用者的 iniName 参数仅保留接口兼容性。
    /// </summary>
    public static TileSetCatalog? Load(Ra2AssetLibrary library, string iniName = "temperat.ini",
        string extension = ".tem")
    {
        extension=extension.ToLowerInvariant();
        if (!NexTiles.Supported(extension)) return null;
        var pack=library.Ground(extension);
#if NEX_BETA
        return new TileSetCatalog(library, pack.Definitions, extension);
#else
        return new TileSetCatalog(library, pack.ClassicDefinitions, extension);
#endif
    }

    public int[] WaterHistogram() => (int[])_library.Ground(Extension).WaterHistogram.Clone();

    public IReadOnlyList<TileSet> Sets => _sets;

    public TileSet? GetSet(int number)
        => number >= 0 && number < _sets.Count ? _sets[number] : null;

    /// <summary>
    /// 取一个集内瓦片。originX/originY 是该模板左上角所在的格坐标（地图格），
    /// 多格模板的所有子块共用同一个原点来选择变体。
    /// </summary>
    public TmpFile? GetTile(int setNumber, int indexInSet, int originX, int originY)
    {
        var set = GetSet(setNumber);
        if (set is null || indexInSet < 0 || indexInSet >= set.TilesInSet)
            return null;

        var variants = ResolveVariants(set, indexInSet);
        if (variants.Length == 0)
            return null;

        return LoadTmp(variants[PickVariant(variants.Length, originX, originY)]);
    }

    /// <summary>
    /// 把地图里的全局瓦片号换算成「集号 + 集内序号」：
    /// 原版地图的瓦片号按各集的 TilesInSet 顺序累加，与 MapPreview 的拼贴规则一致。
    /// </summary>
    public bool TryResolveTile(int tileIndex, out int setNumber, out int indexInSet)
    {
        setNumber = -1;
        indexInSet = 0;

        if (tileIndex < 0)
            return false;

        var offset = 0;
        for (var i = 0; i < _sets.Count; i++)
        {
            var next = offset + _sets[i].TilesInSet;
            if (tileIndex >= offset && tileIndex < next)
            {
                setNumber = i;
                indexInSet = tileIndex - offset;
                return true;
            }

            offset = next;
        }

        return false;
    }

#if NEX_BETA
    /// <summary>
    /// 集内某个瓦片有几张可互换的变体图（同名文件的 a..z 后缀）。
    /// </summary>
    public int VariantCount(int setNumber, int indexInSet)
    {
        var set = GetSet(setNumber);
        if (set is null || indexInSet < 0 || indexInSet >= set.TilesInSet)
            return 0;

        return ResolveVariants(set, indexInSet).Length;
    }

    /// <summary>
    /// 按格子坐标做确定性散列，从同一瓦片的若干变体图里挑一张。
    /// 同一格每次得到同一张（不会逐帧闪烁），相邻格之间却各不相同，
    /// 整片同号草地才不会像同一张图按网格平铺。
    /// </summary>
    public TmpFile? GetTileRandom(int setNumber, int indexInSet, int x, int y)
    {
        var count = VariantCount(setNumber, indexInSet);
        if (count <= 1)
            return GetTileVariant(setNumber, indexInSet, 0);

        return GetTileVariant(setNumber, indexInSet, PickScatteredVariant(count, x, y));
    }

    /// <summary>坐标 → 变体号的确定性散列；取模前先做整数混合，避免相邻格成片同号。</summary>
    public static int PickScatteredVariant(int count, int x, int y)
    {
        if (count <= 1)
            return 0;

        var value = unchecked((uint)(x * 73856093) ^ (uint)(y * 19349663));
        value ^= value >> 16;
        value *= 0x7FEB352D;
        value ^= value >> 15;
        value *= 0x846CA68B;
        value ^= value >> 16;
        return (int)(value % (uint)count);
    }
#endif

    /// <summary>取集内某个变体（不做晶格选择），用于需要固定图案的场合。</summary>
    public TmpFile? GetTileVariant(int setNumber, int indexInSet, int variant)
    {
        var set = GetSet(setNumber);
        if (set is null || indexInSet < 0 || indexInSet >= set.TilesInSet)
            return null;

        var variants = ResolveVariants(set, indexInSet);
        if (variants.Length == 0)
            return null;

        return LoadTmp(variants[Math.Clamp(variant, 0, variants.Length - 1)]);
    }

    private string[] ResolveVariants(TileSet set, int indexInSet)
    {
        if (set.SingleTemplate) indexInSet=0;
        var key = (set.Number, indexInSet);
        if (_variants.TryGetValue(key, out var cached))
            return cached;

        var names = new List<string>();
        var baseName = $"{set.FileName}{indexInSet + 1:D2}";

        // 基名 + 可选的 a..z 变体后缀 + 剧场扩展名；缺号即停止
        for (var r = '`'; r <= 'z'; r++)
        {
            var name = baseName + (r >= 'a' ? r.ToString() : string.Empty) + Extension;
            if (!_library.Ground(Extension).Contains(name))
                break;

            names.Add(name);
        }

        var result = names.ToArray();
        _variants[key] = result;
        return result;
    }

    private static int PickVariant(int count, int x, int y)
    {
        if (count <= 1)
            return 0;

        var value = count > 4
            ? (3 * (x & 7) + 2 * (y & 7)) & 7
            : VariantPattern4[((y & 3) << 2) | (x & 3)];

        return value >= count ? value % count : value;
    }

    private TmpFile? LoadTmp(string name)
    {
        if (_tmpCache.TryGetValue(name, out var cached))
            return cached;

        var tmp = _library.LoadTmp(name);
        _tmpCache[name] = tmp;
        return tmp;
    }
}
