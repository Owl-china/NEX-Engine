using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Nex.Engine.Formats;

/// <summary>[IsoMapPack5] 里的一格：坐标、瓦片号、子块、高度等级。</summary>
#if NEX_BETA
public readonly struct MapTileEntry
#else
public sealed class MapTileEntry
#endif
{
    public short X { get; init; }
    public short Y { get; init; }
    public int TileIndex { get; init; }
    public byte SubTileIndex { get; init; }
    public byte Level { get; init; }
    public byte IceGrowth { get; init; }
}

/// <summary>地图上的一个预置对象（建筑 / 载具 / 步兵），坐标按格算。</summary>
public sealed class MapPlacement
{
    public string Owner { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public int Health { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Facing { get; init; }
}

/// <summary>地图上的一个叠加物：矿、宝石、树、路灯等，坐标按格算。</summary>
public sealed class MapOverlay
{
#if NEX_BETA
    public object? RuntimeData {get;init;}
#endif
    public string Name { get; init; } = string.Empty;
    public int X { get; init; }
    public int Y { get; init; }
}

/// <summary>地图出生点：[Waypoints] 里的 0~7 号。</summary>
public sealed class MapWaypoint
{
    public int Index { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
}

/// <summary>
/// 原版 RA2/YR 的 .map / .mpr 场景文件。
///
/// 文件本身是 INI 文本，地形全部装在 [IsoMapPack5]：
/// base64 → 若干块「输入长度 / 输出长度 + LZO 数据」→ 每格 11 字节。
/// 这里负责把尺寸、瓦片、出生点与预置对象读出来，渲染与逻辑都用这一份数据。
/// </summary>
public sealed class MapFile
{
    /// <summary>每格在 [IsoMapPack5] 里占的字节数。</summary>
    public const int TileRecordSize = 11;

    private readonly List<MapTileEntry> _tiles = new();
    private readonly Dictionary<int, MapWaypoint> _waypoints = new();
    private readonly List<MapPlacement> _structures = new();
    private readonly List<MapPlacement> _units = new();
    private readonly List<MapPlacement> _infantry = new();
    private readonly List<MapOverlay> _overlays = new();

    /// <summary>[Basic] Name，多数原版遭遇战地图这里是空的。</summary>
    public string Name { get; private init; } = string.Empty;

    /// <summary>文件里第一个段落的名字（如 GAYARD），[Basic] Name 为空时当显示名用。</summary>
    public string SectionName { get; private init; } = string.Empty;

    public int Width { get; private init; }

    public int Height { get; private init; }

    public string Theater { get; private init; } = "TEMPERATE";

    public IReadOnlyList<MapTileEntry> Tiles => _tiles;

    public IReadOnlyDictionary<int, MapWaypoint> Waypoints => _waypoints;

    public IReadOnlyList<MapPlacement> Structures => _structures;

    public IReadOnlyList<MapPlacement> Units => _units;

    public IReadOnlyList<MapPlacement> Infantry => _infantry;

    /// <summary>[Terrain] 里的矿、宝石、树木、路灯等叠加物。</summary>
    public IReadOnlyList<MapOverlay> Overlays => _overlays;
#if NEX_BETA
    // Preserve the original display layers without adding objects to the world.
    public MapSection? OverlayPack { get; private init; }
    public MapSection? OverlayDataPack { get; private init; }
#endif
#if NEX_BETA
    private readonly Dictionary<(int,int),int> _runtimeIndex=new();
    private readonly Dictionary<(int,int),MapOverlay> _runtime=new();
    public IReadOnlyDictionary<(int,int),MapOverlay> RuntimeOverlays=>_runtime;
    public void SetRuntimeOverlay(int x,int y,string name,object state)
    {
        var entry=new MapOverlay{X=x,Y=y,Name=name,RuntimeData=state};
        _runtime[(x,y)]=entry;
        if(_runtimeIndex.TryGetValue((x,y),out int index))_overlays[index]=entry;
        else {_runtimeIndex[(x,y)]=_overlays.Count;_overlays.Add(entry);}
    }
#endif
#if NEX_BETA
    private readonly List<MapSmudge> _smudges = new();
    public IReadOnlyList<MapSmudge> Smudges => _smudges;
#endif

    /// <summary>显示名：优先 [Basic] Name，其次第一个段落名。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? SectionName : Name;

    /// <summary>按原版规则，一张地图的等距格数是 (宽×2-1)×高。</summary>
    public int CellCount => (2 * Width - 1) * Height;

#if NEX_BETA
    /// <summary>由程序生成的地形与读入的场景共用同一套地图通路。</summary>
    public static MapFile CreateTerrain(string name, string theater, int width, int height,
        IEnumerable<MapTileEntry> tiles, IEnumerable<MapWaypoint>? waypoints = null,
        IEnumerable<MapOverlay>? overlays = null)
    {
        var map = new MapFile { Name = name, Theater = theater, Width = width, Height = height };
        if (waypoints != null)
            foreach (var start in waypoints) map._waypoints.Add(start.Index, start);
        if (overlays != null) map._overlays.AddRange(overlays);
        map._tiles.AddRange(tiles);
        if (map.Tiles.Count != map.CellCount)
            throw new ArgumentException("地块数与地图尺寸不符", nameof(tiles));
        return map;
    }
#endif

    /// <summary>解析一份地图；不是合法地图（缺 [Map] 或尺寸非法）时返回 null。</summary>
    public static MapFile? TryParse(byte[] data)
    {
        var ini = MapIni.Parse(data);
        var mapSection = ini.Get("Map");
        if (mapSection is null)
            return null;

        var (width, height) = ReadSize(mapSection);
        if (width <= 0 || height <= 0 || width > 512 || height > 512)
            return null;

        var basic = ini.Get("Basic");
        var map = new MapFile
        {
            Name = basic?.Read("Name") ?? string.Empty,
            SectionName = ini.FirstSectionName,
            Width = width,
            Height = height,
            Theater = mapSection.Read("Theater") ?? "TEMPERATE",
#if NEX_BETA
            OverlayPack = ini.Get("OverlayPack"),
            OverlayDataPack = ini.Get("OverlayDataPack"),
#endif
        };

        map.ReadTiles(ini.Get("IsoMapPack5"));
        map.ReadWaypoints(ini.Get("Waypoints"));
        map.ReadPlacements(ini.Get("Structures"), map._structures);
        map.ReadPlacements(ini.Get("Units"), map._units);
        map.ReadPlacements(ini.Get("Infantry"), map._infantry);
        map.ReadOverlays(ini.Get("Terrain"));
#if NEX_BETA
        if (ini.Get("Smudge") is { } marks)
            foreach (var value in marks.Values)
                if (MapSmudge.TryRead(value, out var mark)) map._smudges.Add(mark);
#endif

        return map;
    }

#if NEX_BETA
    // 目录仅使用这些字段来显示和去重。复用实际解包逻辑，包含残缺尾块和 Clear 的处理。
    public readonly record struct Summary(int Width, int Height, string Theater, int Count, int First, int Last);

    public static Summary? ReadSummary(byte[] data)
    {
        var ini = MapIni.Parse(data, terrainOnly: true);
        if (ini.Get("Map") is not { } section) return null;
        var (w, h) = ReadSize(section);
        if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;
        var raw = UnpackTiles(ini.Get("IsoMapPack5"));
        var count = raw.Length / TileRecordSize;
        if (count == 0) return null;
        return new Summary(w, h, section.Read("Theater") ?? "TEMPERATE", count,
            TileIndexAt(raw, 0), TileIndexAt(raw, (count - 1) * TileRecordSize));
    }
#endif

    private static (int Width, int Height) ReadSize(MapSection section)
    {
        var size = section.Read("Size");
        if (!string.IsNullOrEmpty(size))
        {
            var parts = size.Split(',');
            if (parts.Length >= 4
                && int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
                && int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                return (w, h);
        }

        var width = section.Read("Width");
        var height = section.Read("Height");
        return (int.TryParse(width, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedWidth) ? parsedWidth : 0,
            int.TryParse(height, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedHeight) ? parsedHeight : 0);
    }

    /// <summary>解开 [IsoMapPack5]：分块 LZO 解压后按 11 字节一格读。</summary>
    private static byte[] UnpackTiles(MapSection? section)
    {
        if (section is null || section.Pairs.Count == 0)
            return Array.Empty<byte>();

        var builder = new StringBuilder();
        foreach (var value in section.Values)
            builder.Append(value);

        byte[] packed;
        try
        {
            packed = Convert.FromBase64String(builder.ToString());
        }
        catch (FormatException)
        {
            return Array.Empty<byte>();
        }

        var raw = new List<byte>();
        var position = 0;
        while (position + 4 <= packed.Length)
        {
            var inputSize = packed[position] | (packed[position + 1] << 8);
            var outputSize = packed[position + 2] | (packed[position + 3] << 8);
            position += 4;

            if (inputSize == 0 || position + inputSize > packed.Length)
                break;

            var block = new byte[inputSize];
            Array.Copy(packed, position, block, 0, inputSize);
            position += inputSize;

            try
            {
                raw.AddRange(Lzo.Decompress(block, outputSize));
            }
            catch (System.IO.InvalidDataException)
            {
                break;
            }
        }

        return raw.ToArray();
    }

    private static int TileIndexAt(byte[] data, int offset)
    {
        var index = BitConverter.ToInt32(data, offset + 4);
        return index == ushort.MaxValue ? 0 : index; // 0xFFFF 补 Clear 瓦片
    }

    private void ReadTiles(MapSection? section)
    {
        var data = UnpackTiles(section);
        _tiles.EnsureCapacity(data.Length / TileRecordSize);
        for (var offset = 0; offset + TileRecordSize <= data.Length; offset += TileRecordSize)
        {
            _tiles.Add(new MapTileEntry
            {
                X = BitConverter.ToInt16(data, offset),
                Y = BitConverter.ToInt16(data, offset + 2),
                TileIndex = TileIndexAt(data, offset),
                SubTileIndex = data[offset + 8],
                Level = data[offset + 9],
                IceGrowth = data[offset + 10],
            });
        }
    }

    /// <summary>[Waypoints]：值是「Y×1000 + X」的格坐标，0~7 号为出生点。</summary>
    private void ReadWaypoints(MapSection? section)
    {
        if (section is null)
            return;

        foreach (var pair in section.Pairs)
        {
            if (!int.TryParse(pair.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                continue;

            if (!int.TryParse(pair.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                continue;

            _waypoints[index] = new MapWaypoint
            {
                Index = index,
                X = value % 1000,
                Y = value / 1000,
            };
        }
    }

    /// <summary>
    /// [Structures] / [Units] / [Infantry]：逗号分隔，前几项是
    /// 所属、类型、耐久、X、Y、朝向。坐标可能是格也可能已经乘过 256。
    /// </summary>
    private void ReadPlacements(MapSection? section, List<MapPlacement> target)
    {
        if (section is null)
            return;

        foreach (var value in section.Values)
        {
            var fields = value.Split(',');
            if (fields.Length < 6)
                continue;

            var x = ParseCoordinate(fields[3]);
            var y = ParseCoordinate(fields[4]);
            if (x < 0 || y < 0)
                continue;

            target.Add(new MapPlacement
            {
                Owner = fields[0].Trim(),
                Type = fields[1].Trim(),
                Health = int.TryParse(fields[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var health) ? health : 0,
                X = x,
                Y = y,
                Facing = int.TryParse(fields[5].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var facing) ? facing : 0,
            });
        }
    }

    /// <summary>
    /// [Terrain]：键是「Y×1000 + X」的格坐标，值首项是叠加物名（TIB01 矿、GEM01 宝石、TREE14 树…）。
    /// 部分地图会在值后面再跟逗号参数，这里只取名字。
    /// </summary>
    private void ReadOverlays(MapSection? section)
    {
        if (section is null)
            return;

        foreach (var pair in section.Pairs)
        {
            if (!int.TryParse(pair.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                continue;

            var name = pair.Value.Split(',')[0].Trim();
            if (name.Length == 0)
                continue;

            _overlays.Add(new MapOverlay
            {
                Name = name,
                X = value % 1000,
                Y = value / 1000,
            });
        }
    }

    /// <summary>坐标兼容两种写法：直接是格，或者是「格 × 256」的 leptons。</summary>
    private static int ParseCoordinate(string text)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return -1;

        if (value < 0)
            return -1;

        return value % 256 == 0 && value > 0 ? value / 256 : value;
    }
}

/// <summary>地图 INI 的单个段落，保持键值原始顺序（base64 分块依赖顺序）。</summary>
public sealed class MapSection
{
    private readonly List<(string Key, string Value)> _pairs = new();

    internal MapSection(string name) => Name = name;

    public string Name { get; }

    public IReadOnlyList<(string Key, string Value)> Pairs => _pairs;

    public IEnumerable<string> Values
    {
        get
        {
            foreach (var pair in _pairs)
                yield return pair.Value;
        }
    }

    internal void Add(string key, string value) => _pairs.Add((key, value));

    public string? Read(string key)
    {
        foreach (var pair in _pairs)
            if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                return pair.Value;

        return null;
    }
}

/// <summary>按行解析地图 INI，保留段落顺序与重复键。</summary>
public sealed class MapIni
{
    private readonly List<MapSection> _sections = new();
    private readonly Dictionary<string, MapSection> _lookup = new(StringComparer.OrdinalIgnoreCase);

    public string FirstSectionName => _sections.Count > 0 ? _sections[0].Name : string.Empty;

    public static MapIni Parse(byte[] data) => Parse(data, terrainOnly: false);

    internal static MapIni Parse(byte[] data, bool terrainOnly)
    {
        var ini = new MapIni();
        var text = DecodeText(data);
        MapSection? current = null;

        var span = text.AsSpan();
        foreach (var range in span.Split('\n'))
        {
            var line = span[range].Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                continue;

            if (line[0] == '[')
            {
                var end = line.IndexOf(']');
                if (end <= 1)
                    continue;

                var name = line[1..end].Trim();
                current = !terrainOnly || name.Equals("Map", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("IsoMapPack5", StringComparison.OrdinalIgnoreCase)
                    ? ini.AddSection(name.ToString()) : null;
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0 || current is null)
                continue;

            current.Add(line[..separator].Trim().ToString(), line[(separator + 1)..].Trim().ToString());
        }

        return ini;
    }

    private MapSection AddSection(string name)
    {
        // 同名段落合并，键值按出现顺序累积
        if (_lookup.TryGetValue(name, out var existing))
            return existing;

        var section = new MapSection(name);
        _lookup[name] = section;
        _sections.Add(section);
        return section;
    }

    public MapSection? Get(string name) => _lookup.TryGetValue(name, out var section) ? section : null;

    private static string DecodeText(byte[] data)
    {
        // 地图都是 ASCII/本地代码页的 INI 文本，直接按 Latin1 读，避免编码探测丢掉高位字节
        return Encoding.Latin1.GetString(data);
    }
}
