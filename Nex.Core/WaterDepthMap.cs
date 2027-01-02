#if NEX_BETA
using System;

namespace Nex.Core;

// 普通海岸从内向外是 Beach → Shallow → Coastal → Ocean。保留旧 Deep 数值供已有接口读取。
public enum WaterKind : byte { None, Shallow, Deep, Beach, Coastal, Ocean }

/// <summary>四角按上、右、下、左排列。以格为深度标尺，近岸为零。</summary>
public readonly record struct WaterTile(WaterKind Kind, bool Pond, byte BandRow, float Top, float Right, float Bottom, float Left,
    byte ChannelEdges, Seabed Bed, bool OnBank, byte BeachRow)
{
    // BandRow 是浅水或中水区内从 1 起算的排数，使用 Top 前的填充字节。原有 24 字节布局不变。
    public WaterTile(WaterKind Kind, bool Pond, float Top, float Right, float Bottom, float Left,
        byte ChannelEdges, Seabed Bed, bool OnBank, byte BeachRow)
        : this(Kind,Pond,0,Top,Right,Bottom,Left,ChannelEdges,Bed,OnBank,BeachRow) { }
    public WaterTile(WaterKind Kind, float Top, float Right, float Bottom, float Left,
        byte ChannelEdges = 0, Seabed Bed = Seabed.Sand, bool OnBank = false, byte BeachRow = 0)
        : this(Kind,false,Top,Right,Bottom,Left,ChannelEdges,Bed,OnBank,BeachRow) { }

    public float Depth(float u, float v)
    {
        var d = float.Lerp(float.Lerp(Top, Right, u), float.Lerp(Left, Bottom, u), v);
        if (ChannelEdges == 0) return d;
        // 单格水道两侧的顶点全在岸上。补入水道中线，沿水格共边延续，遇岸归零。
        var x = MathF.Min(u, 1f - u);
        var y = MathF.Min(v, 1f - v);
        var mid = MathF.Min(x, y);
        if ((ChannelEdges & 1) != 0) mid = MathF.Max(mid, MathF.Min(x, 1f - v));
        if ((ChannelEdges & 2) != 0) mid = MathF.Max(mid, MathF.Min(y, u));
        if ((ChannelEdges & 4) != 0) mid = MathF.Max(mid, MathF.Min(x, v));
        if ((ChannelEdges & 8) != 0) mid = MathF.Max(mid, MathF.Min(y, 1f - u));
        return MathF.Max(d, mid);
    }
}

/// <summary>载入时从实际岸线推算水深。地形和通行共用此层，保留原版地图的格子数据。</summary>
public sealed partial class WaterDepthMap
{
    private readonly int _width, _height;
    private readonly WaterTile[] _tiles;
    public WaterTile this[int x, int y] => _tiles[y * _width + x];

    public float WaveFactor(float x, float y) => Math.Clamp(DepthAt(x,y)*1.65f,0,1);

    // 普通地图在滩头定宽后才确定海区。共角采用较浅一侧，整片浅海保持原浪高。
    private readonly byte[] _stormCorners;
    private byte[] BuildStormCorners(int height)
    {
        int stride = _width + 1;
        var corners = new byte[stride * (height + 1)];
        Array.Fill(corners, (byte)2);
        for (int j = 0; j < height; j++)
        for (int i = 0; i < _width; i++)
        {
            byte band = this[i,j].Kind switch
            {
                WaterKind.Deep or WaterKind.Ocean => 2,
                WaterKind.Coastal => 1,
                _ => 0
            };
            if (band == 2) continue;
            int p = j * stride + i;
            corners[p] = Math.Min(corners[p], band);
            corners[p+1] = Math.Min(corners[p+1], band);
            corners[p+stride] = Math.Min(corners[p+stride], band);
            corners[p+stride+1] = Math.Min(corners[p+stride+1], band);
        }
        return corners;
    }

    // 同一共角表用于逐点插值和整格判断。调用方已通过 KindAt 确认水格在图内。
    internal byte? UniformStormBand(int x, int y)
    {
        int stride = _width + 1, p = y * stride + x;
        byte band = _stormCorners[p];
        return band == _stormCorners[p+1] && band == _stormCorners[p+stride] &&
            band == _stormCorners[p+stride+1] ? band : null;
    }

    internal float StormBand(int x, int y, float u, float v)
    {
        int stride = _width + 1, p = y * stride + x;
        u *= u * (3 - 2*u);
        v *= v * (3 - 2*v);
        return float.Lerp(float.Lerp(_stormCorners[p], _stormCorners[p+1], u),
            float.Lerp(_stormCorners[p+stride], _stormCorners[p+stride+1], u), v);
    }

    public float DepthAt(float x, float y)
    {
        int i=(int)MathF.Floor(x), j=(int)MathF.Floor(y);
        if ((uint)i >= _width || (uint)j >= _height) return 0f;
        return this[i,j].Depth(x-i,y-j);
    }

    public WaterDepthMap(GameWorld world, bool[]? mapCells = null, Func<int,int,float?>? bank = null, bool warm = true,
        Func<int,int,bool>? warmAt = null, Func<float,float,float>? trenchDistance = null,DeepWaterSites? sites=null,
        OceanBands? bands=null)
    {
        Bands = bands ?? new();
        _trenchDistance = trenchDistance;
        _width = world.Width;
        var height = _height = world.Height;
        var stride = _width + 1;
        _tiles = new WaterTile[_width * height];
        var depth = new float[stride * (height + 1)];
        Array.Fill(depth, 18f);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < _width; x++)
        {
            // 原版菱形地图外的占位岩地不是真实海岸，开放海域可以一直延伸到图外。
            if (mapCells != null && !mapCells[y * _width + x]) continue;
            if (world.TerrainAt(x, y) == TerrainType.Water) continue;
            var p = y * stride + x;
            depth[p] = depth[p + 1] = depth[p + stride] = depth[p + stride + 1] = 0f;
        }

        // 两次扫描求近似欧氏岸距。共享顶点让岛角、凹岸和不同水块之间连续。
        for (var direction = 1; direction >= -1; direction -= 2)
        for (var j = 0; j <= height; j++)
        for (var i = 0; i <= _width; i++)
        {
            var p = j * stride + i;
            if (direction < 0) p = depth.Length - 1 - p;
            var prev = p - direction * stride;
            var d = depth[p];
            if (i > 0) d = MathF.Min(d, depth[p - direction] + 1f);
            if (j > 0)
            {
                d = MathF.Min(d, depth[prev] + 1f);
                if (i > 0) d = MathF.Min(d, depth[prev - direction] + 1.414214f);
                if (i < _width) d = MathF.Min(d, depth[prev + direction] + 1.414214f);
            }
            depth[p] = d;
        }

        // 让海床坡度沿岸有缓慢变化，避免在直岸外形成等宽色带。
        for (var y = 0; y <= height; y++)
        for (var x = 0; x <= _width; x++)
        {
            ref var d = ref depth[y * stride + x];
            if (d > 0f && d < 6f)
                d *= 1f + 0.18f * MathF.Sin(0.77f * x + 0.32f * y)
                    + 0.13f * MathF.Sin(1.11f * y - 0.44f * x);
        }
        for (var y = 0; y < height; y++)
        for (var x = 0; x < _width; x++)
        {
            if (mapCells != null && !mapCells[y * _width + x] || world.TerrainAt(x, y) != TerrainType.Water) continue;
            var p = y * stride + x;
            var a = depth[p];
            var b = depth[p + 1];
            var c = depth[p + stride + 1];
            var d = depth[p + stride];
            byte edges = 0;
            if (a + b == 0 && world.TerrainAt(x, y - 1) == TerrainType.Water) edges |= 1;
            if (b + c == 0 && world.TerrainAt(x + 1, y) == TerrainType.Water) edges |= 2;
            if (c + d == 0 && world.TerrainAt(x, y + 1) == TerrainType.Water) edges |= 4;
            if (d + a == 0 && world.TerrainAt(x - 1, y) == TerrainType.Water) edges |= 8;
            if (a + b + c + d == 0 && edges == 0) edges = 16; // 孤立小水坑
            _tiles[y * _width + x] = new WaterTile(WaterKind.Ocean, a, b, c, d, edges);
        }
        Classify(world,mapCells,bank,warm,warmAt,sites?.OnShelf);
        if(Bands.Openings)PlaceOpenings(mapCells,sites);
        _stormCorners = BuildStormCorners(height);
    }
}
#endif
