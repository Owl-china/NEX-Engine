using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>地图目录里的一张原版地图：来源包、类型、尺寸与解析结果。</summary>
internal sealed class MapEntry
{
#if NEX_BETA
    private readonly Lazy<MapFile> _map;
    private readonly MapFile.Summary _summary;
    public MapFile Map => _map.Value;
    internal bool Parsed => _map.IsValueCreated;

    public MapEntry(string source, bool campaign, int ordinal, MapFile.Summary summary, byte[] data)
    {
        Source = source;
        Campaign = campaign;
        Ordinal = ordinal;
        _summary = summary;
        // 保留扫描时的原始数据，避免包被替换后预览与目录不一致。解析后 Lazy 释放工厂和原始数组。
        _map = new Lazy<MapFile>(() => MapFile.TryParse(data) ?? throw new InvalidDataException(source));
    }

    // Keep only the CPU survey and parsed layout. Fresh gameplay terrain is
    // built for each match with the selected quality, clock and sea seed.
    internal FrontierVolcano? Volcano { get; }
    internal MapEntry(FrontierVolcano layout,int ordinal,GraphicsQuality quality)
    {
        Source="frontier-volcano.ini";
        Ordinal=ordinal;
        Volcano=layout;
        var settings=new FrontierRules().Apply(layout.Sections);
        using var survey=new VolcanicTerrain(layout.Material(new VolcanicRules()),quality,layout,settings);
        var map=survey.Map;
        _map=new Lazy<MapFile>(()=>map);
        _summary=new(map.Width,map.Height,map.Theater,map.Tiles.Count,map.Tiles[0].TileIndex,map.Tiles[^1].TileIndex);
    }

    private MapFile.Summary Info => _summary;
    internal string? BriefingName { get; set; }
    internal CampaignMission? Mission { get; init; }
    internal string Theater => Info.Theater;
    internal int Width => Info.Width;
    internal int Height => Info.Height;
#else
    public MapEntry(string source, bool campaign, int ordinal, MapFile map)
    {
        Source = source;
        Campaign = campaign;
        Ordinal = ordinal;
        Map = map;
    }

    public MapFile Map { get; }
    private MapFile Info => Map;
#endif

    internal string? SkirmishTitle { get; init; }

    /// <summary>所属 MIX 文件名。</summary>
    public string Source { get; }

    /// <summary>是否为战役地图；false 表示遭遇战地图。</summary>
    public bool Campaign { get; }

    /// <summary>在所属包里的序号，名称缺失时用它给地图编号。</summary>
    public int Ordinal { get; }

    /// <summary>世界格网边长：原版地图的等距坐标是 (宽 + 高 - 1) 的正方形。</summary>
    public int WorldSize => Info.Width + Info.Height - 1;

    /// <summary>优先显示简报标签或原版标题，缺失时回退到编号和地图信息。</summary>
    public string Label
    {
        get
        {
#if NEX_BETA
            if (BriefingName != null) return BriefingName;
            if (Volcano!=null) return FrontierVolcano.Name;
#endif
            if (SkirmishTitle != null) return SkirmishTitle;
            var kind = Campaign ? "战役地图" : "遭遇战地图";
            return $"{kind} {Ordinal:D3}  {Info.Width}×{Info.Height}  {Info.Theater}";
        }
    }
}

/// <summary>
/// 原版地图目录：扫描游戏目录里装地图的 MIX（遭遇战 multimd.mix、战役 mapsmd03.mix 等），
/// 按包内顺序登记地图。Beta 在预览或开局时才构建完整的 MapFile。
/// </summary>
internal sealed partial class MapCatalog : IDisposable
{
    /// <summary>遭遇战地图包：YR 用 multimd.mix，纯 RA2 安装则是 multi.mix。</summary>
    private static readonly string[] SkirmishPackages = { "multimd.mix", "multi.mix" };

    /// <summary>战役地图包：YR 战役在 mapsmd03.mix，RA2 两阵营战役在 maps01/02.mix，补充包 expandmd00.mix 里也有官方任务图。</summary>
    private static readonly string[] CampaignPackages =
        { "mapsmd03.mix", "maps01.mix", "maps02.mix", "expandmd00.mix" };

    /// <summary>缩略图宽度；高度按等距投影固定取一半。</summary>
    private const int ThumbnailWidth = 256;
    private const int ThumbnailHeight = 128;

    private readonly string _gameDirectory;
    private readonly List<MapEntry> _skirmish = new();
    private readonly List<MapEntry> _campaign = new();
    private readonly HashSet<string> _seenMaps = new(StringComparer.Ordinal);
    private readonly Dictionary<MapEntry, Texture?> _thumbnails = new();
    private readonly Dictionary<string, (TileSetCatalog Catalog, Palette Palette)?> _theaterAssets =
        new(StringComparer.OrdinalIgnoreCase);

    private Ra2AssetLibrary? _library;
    private bool _libraryOpen;

    private MapCatalog(string gameDirectory) => _gameDirectory = gameDirectory;

    public IReadOnlyList<MapEntry> SkirmishMaps => _skirmish;

#if NEX_BETA
    private bool _campaignLoaded;
    internal CampaignLibrary? CampaignLibrary { get; private set; }
    internal bool CampaignScanned => _campaignLoaded;
    public IReadOnlyList<MapEntry> CampaignMaps
    {
        get
        {
            // 先扫描遭遇战，维持跨包去重顺序。普通遭遇战无需解包战役地图。
            if (!_campaignLoaded)
            {
                CampaignLibrary = new CampaignLibrary(_gameDirectory);
                Scan(CampaignPackages, campaign: true, _campaign);
                _campaignLoaded = true;
            }
            return _campaign;
        }
    }
#else
    public IReadOnlyList<MapEntry> CampaignMaps => _campaign;
#endif

    /// <summary>扫描游戏目录里的地图包；包缺失时对应列表为空，不会抛出。</summary>
    public static MapCatalog Load(string gameDirectory)
#if NEX_BETA
        => LoadForMenu(gameDirectory,GraphicsQuality.Active);

    internal static MapCatalog LoadForMenu(string gameDirectory,GraphicsQuality quality)
#endif
    {
        var catalog = new MapCatalog(gameDirectory);
        catalog.Scan(SkirmishPackages, campaign: false, catalog._skirmish);
#if NEX_BETA
        // Append after package scanning so existing numeric map IDs never move.
        if(FrontierVolcano.Load(skirmish:true) is {} volcano)
        {
            try { catalog._skirmish.Add(new MapEntry(volcano,catalog._skirmish.Count+1,quality)); }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or FormatException)
            {
                Console.Error.WriteLine($"Volcanic skirmish unavailable: {e.Message}");
            }
        }
#else
        catalog.Scan(CampaignPackages, campaign: true, catalog._campaign);
#endif
        return catalog;
    }

    private void Scan(IEnumerable<string> packages, bool campaign, List<MapEntry> target)
    {
        foreach (var package in packages)
        {
            var path = Path.Combine(_gameDirectory, package);
#if NEX_BETA
            bool external = campaign && !File.Exists(path);
            if (external && CampaignLibrary?.ExternalMap(package) is {} other) path=other;
#endif
            if (!File.Exists(path))
                continue;

            try
            {
                using var mix = MixArchive.OpenFile(path);
                var titles = campaign ? null : SkirmishNames.Load(_gameDirectory, package);
                var ordinal = 0;
#if NEX_BETA
                // MIX 共用一个流，顺序读，分批并行解码。最终严格按索引顺序去重、编号。
                var batch = new List<byte[]>(24);
                var ids = new uint[batch.Capacity];
                var summaries = new MapFile.Summary?[batch.Capacity];
                var options = new System.Threading.Tasks.ParallelOptions
                    { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 6) };
                void RegisterBatch()
                {
                    System.Threading.Tasks.Parallel.For(0, batch.Count, options,
                        i => { summaries[i] = MapFile.ReadSummary(batch[i]); });
                    for (int i = 0; i < batch.Count; i++)
                    {
                        if (summaries[i] is not { } m) continue;
                        var key = $"{m.Width}x{m.Height}:{m.Count}:{m.Theater}:{m.First}:{m.Last}";
                        var scenario=campaign ? CampaignLibrary?.Scenario(ids[i]) : null;
                        // Original discs overlap and also contain editor/demo maps. Only add
                        // named missions from external discs. Preserve local custom entries.
                        if(external && scenario==null) continue;
                        if (!_seenMaps.Add(scenario==null ? key : "campaign:"+scenario)) continue;
                        var mission=scenario==null ? null : CampaignLibrary?.Describe(scenario,batch[i]);
                        target.Add(new MapEntry(package,campaign,++ordinal,m,batch[i])
                            { Mission=mission, BriefingName=mission?.Title,
                              SkirmishTitle=titles?.GetValueOrDefault(ids[i]) });
                    }
                    batch.Clear();
                }
                foreach (var entry in mix.Index)
                {
                    ids[batch.Count]=entry.Key;
                    if(external && CampaignLibrary?.Scenario(entry.Key)==null) continue;
                    try { batch.Add(mix.ReadEntry(entry.Value)); }
                    catch { continue; }
                    if (batch.Count == batch.Capacity) RegisterBatch();
                }
                if (batch.Count > 0) RegisterBatch();
#else
                foreach (var entry in mix.Index)
                {
                    byte[] data;
                    try
                    {
                        data = mix.ReadEntry(entry.Value);
                    }
                    catch
                    {
                        continue;
                    }

                    var map = MapFile.TryParse(data);
                    if (map is null || map.Tiles.Count == 0)
                        continue;

                    // 同一个地图可能同时出现在 multi.mix 与 multimd.mix 里，按尺寸与瓦片特征去重
                    var first = map.Tiles[0];
                    var last = map.Tiles[^1];
                    var key = $"{map.Width}x{map.Height}:{map.Tiles.Count}:{map.Theater}:"
                              + $"{first.TileIndex}:{last.TileIndex}";
                    if (!_seenMaps.Add(key))
                        continue;

                    ordinal++;
                    target.Add(new MapEntry(package, campaign, ordinal, map)
                        { SkirmishTitle = titles?.GetValueOrDefault(entry.Key) });
                }
#endif
            }
            catch
            {
                // 损坏或加密方式不同的包直接跳过，界面照样能列别的地图
            }
        }
    }

    /// <summary>
    /// 地图缩略图：按等距投影把每格瓦片的平均色画成一张小图。
    /// 第一次选中时烘焙，之后复用同一张纹理。
    /// </summary>
    public Texture? Thumbnail(MapEntry entry)
    {
        if (_thumbnails.TryGetValue(entry, out var cached))
            return cached;

#if NEX_BETA
        if(!TrySurvey(entry,out var texture))return null;
        if(_thumbnails.Count>=16)
        {
            using var it=_thumbnails.GetEnumerator();
            if(it.MoveNext())
            {
                var old=it.Current;
                _thumbnails.Remove(old.Key);
                old.Value?.Dispose();
            }
        }
#else
        var texture = BakeThumbnail(entry);
#endif
        _thumbnails[entry] = texture;
        return texture;
    }

    private Texture? BakeThumbnail(MapEntry entry)
    {
        var library = EnsureLibrary();
        if (library is null)
            return null;

        var assets = TheaterAssets(library, entry.Map.Theater);
        if (assets is null)
            return null;

        var map = entry.Map;
        var size = entry.WorldSize;
        if (size <= 0)
            return null;

        var pixels = new byte[ThumbnailWidth * ThumbnailHeight * 4];
        var cellWidth = ThumbnailWidth / (float)size;
        var cellHeight = ThumbnailHeight / (float)size;
        var halfWidth = ThumbnailWidth / 2f;

        var colorCache = new Dictionary<int, (byte R, byte G, byte B)>();

        foreach (var tile in map.Tiles)
        {
            if (tile.X < 0 || tile.Y < 0 || tile.X >= size || tile.Y >= size)
                continue;

            if (!assets.Value.Catalog.TryResolveTile(tile.TileIndex, out var setNumber, out var indexInSet))
                continue;

            var tileNumber = (setNumber << 16) | indexInSet;
            if (!colorCache.TryGetValue(tileNumber, out var color))
            {
                color = AverageTileColor(assets.Value.Catalog, setNumber, indexInSet, assets.Value.Palette);
                colorCache[tileNumber] = color;
            }

            var left = (int)MathF.Round(halfWidth + (tile.X - tile.Y) * cellWidth / 2f);
            var top = (int)MathF.Round((tile.X + tile.Y) * cellHeight / 2f);
            var width = Math.Max(1, (int)MathF.Ceiling(cellWidth));
            var height = Math.Max(1, (int)MathF.Ceiling(cellHeight));

            for (var y = top; y < top + height && y < ThumbnailHeight; y++)
            {
                if (y < 0)
                    continue;

                for (var x = left; x < left + width && x < ThumbnailWidth; x++)
                {
                    if (x < 0)
                        continue;

                    var index = (y * ThumbnailWidth + x) * 4;
                    pixels[index] = color.R;
                    pixels[index + 1] = color.G;
                    pixels[index + 2] = color.B;
                    pixels[index + 3] = 255;
                }
            }
        }

        return Texture.FromPixels(ThumbnailWidth, ThumbnailHeight, pixels);
    }

    /// <summary>取一套瓦片集的代表色：整张模板里不透明像素的平均色。</summary>
    private static (byte R, byte G, byte B) AverageTileColor(TileSetCatalog catalog, int setNumber,
        int indexInSet, Palette palette)
    {
        var tile = catalog.GetTileVariant(setNumber, indexInSet, 0);
        if (tile is null || tile.Images.Count == 0)
            return (90, 100, 70);

        var data = tile.Images[0].TileData;
        if (data.Length == 0)
            return (90, 100, 70);

        long r = 0;
        long g = 0;
        long b = 0;
        var count = 0;
        var step = Math.Max(1, data.Length / 512);
        for (var i = 0; i < data.Length; i += step)
        {
            var value = data[i];
            if (value == 0)
                continue;

            var (cr, cg, cb) = tile.Images[0].GroundColor(i,palette);
            r += cr;
            g += cg;
            b += cb;
            count++;
        }

        if (count == 0)
            return (90, 100, 70);

        return ((byte)(r / count), (byte)(g / count), (byte)(b / count));
    }

    private Ra2AssetLibrary? EnsureLibrary()
    {
        if (_libraryOpen)
            return _library;

        _libraryOpen = true;
        try
        {
            _library = Ra2AssetLibrary.Open(_gameDirectory);
        }
        catch
        {
            _library = null;
        }

        return _library;
    }

    /// <summary>剧场素材按需载入：地图的 Theater 决定 ini、扩展名与调色板。</summary>
    private (TileSetCatalog Catalog, Palette Palette)? TheaterAssets(Ra2AssetLibrary library, string theater)
    {
        var key = string.IsNullOrWhiteSpace(theater) ? "TEMPERATE" : theater;
        if (_theaterAssets.TryGetValue(key, out var cached))
            return cached;

        var candidates = key.ToUpperInvariant() switch
        {
            "SNOW" => new[] { ("snow.ini", ".sno", "isosno.pal"), ("temperat.ini", ".tem", "isotem.pal") },
            "URBAN" => new[] { ("urban.ini", ".urb", "isourb.pal"), ("temperat.ini", ".tem", "isotem.pal") },
            // 借用温带 / 城市的编号表时扩展名仍用本剧场的，瓦片才和地图上的格子对得上
            "NEWURBAN" => new[] { ("urbann.ini", ".ubn", "isoubn.pal"), ("urban.ini", ".urb", "isoubn.pal"), ("urban.ini", ".urb", "isourb.pal"), ("urban.ini", ".urb", "isotem.pal") },
            "DESERT" => new[] { ("desert.ini", ".des", "isodes.pal"), ("temperat.ini", ".des", "isodes.pal"), ("temperat.ini", ".des", "isotem.pal") },
            "LUNAR" => new[] { ("lunar.ini", ".lun", "isolun.pal"), ("temperat.ini", ".lun", "isolun.pal"), ("temperat.ini", ".lun", "isotem.pal") },
            _ => new[] { ("temperat.ini", ".tem", "isotem.pal") },
        };

        (TileSetCatalog, Palette)? result = null;
        foreach (var (ini, extension, paletteName) in candidates)
        {
            var catalog = TileSetCatalog.Load(library, ini, extension);
            var palette = library.LoadPalette(paletteName);
            if (catalog is not null && palette is not null)
            {
                result = (catalog, palette);
                break;
            }
        }

        _theaterAssets[key] = result;
        return result;
    }

    public void Dispose()
    {
#if NEX_BETA
        FinishSurvey();
        foreach(var thumbnail in _thumbnails.Values) thumbnail?.Dispose();
        _thumbnails.Clear();
#endif
        _library?.Dispose();
        _library = null;
        _libraryOpen = true;
    }
}
