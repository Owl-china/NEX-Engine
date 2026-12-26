#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine;
using Nex.Engine.Formats;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static readonly string FieldPath = Path.Combine(AppContext.BaseDirectory, "Assets", "GroundV3", "FieldArt");
    private static readonly bool FieldEnabled = Environment.GetEnvironmentVariable("NEX_FIELD_ART") != "0"
        && Directory.Exists(FieldPath);
    // 精细本体与原投影分开采样。缺少单个文件时，保留原贴图和原始落点。
    private static readonly bool DetailAvailable = Environment.GetEnvironmentVariable("NEX_FIELD_DETAIL") != "0";
    private static bool DetailEnabled => GraphicsQuality.Active.FieldDetail && DetailAvailable;
    private static DecodedImage? DetailImage(string folder, string name, int width, int height)
        => DetailEnabled ? GraphicsQuality.Active.Variant(level =>
            FieldImage(level == QualityLevel.Ultra ? "Ultra/" + folder : "Detail/" + folder,
                name, width, height), QualityLevel.High) : null;

    private readonly Dictionary<string, DecorationSprite?> _mapArt = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(int X, int Y)> _gemCells = new();
    private readonly Texture?[] _minerals = new Texture?[48];

    private static DecodedImage? FieldImage(string folder, string name, int width, int height, bool allowTree = false)
        => FieldImage(folder,name,width,height,out _,allowTree);

    private static DecodedImage? FieldImage(string folder,string name,int width,int height,
        out Bc7Dds? compressed,bool allowTree = false)
    {
        compressed=null;
        if (!FieldEnabled) return null;
        var path = Path.Combine(FieldPath, folder, name + ".png");
        var dds = Bc7Dds.ForPng(path);
        if (dds!=null && ((dds.Width==width && dds.Height==height) ||
            (allowTree && dds.Width==832 && dds.Height==256)))
        {
            // The CPU also needs the silhouette for cropping, baked shadows and shoreline masks.
            Bc7.Decompress<ColorRGBA<byte>,byte>(dds.Blocks(0),dds.Width,dds.Height,out byte[] rgba);
            compressed=dds;
            return new DecodedImage(dds.Width,dds.Height,rgba);
        }
        if (!File.Exists(path)) return null;
        try
        {
            var image = PngDecoder.Decode(path);
            if (image.Width == width && image.Height == height) return image;
            if (allowTree && image.Width == 832 && image.Height == 256) return image;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            Console.WriteLine($"地形对象 {path} 读取失败，沿用原素材。{ex.Message}");
        }
        return null;
    }

    // 双倍采样，左右分别存本体和投影。新版树影沿建筑方向伸出，画布加宽，
    // 树根在 (104,98)，旧素材仍为 (56,86)。对称裁空列以保留水平锚点。
    private static DecorationSprite? FieldDecoration(string name, string extension)
    {
        if (!FieldEnabled) return null;
        bool rock = name.StartsWith("trock", StringComparison.OrdinalIgnoreCase);
        int prefix = rock ? 5 : 4;
        if (name.Length != prefix + 2 || !int.TryParse(name.AsSpan(prefix), out int id)) return null;
        if (!rock && !name.StartsWith("tree", StringComparison.OrdinalIgnoreCase)) return null;
        string climate = extension switch { ".sno" => "sno", ".des" => "des", _ => "tem" };
        string stem = (rock ? "rock" : "tree") + id.ToString("D2");
        if (FieldImage(climate, stem, 448, 240, !rock) is not { } image) return null;
        return DecodeFieldSprite(image, false, DetailImage(climate, stem, image.Width, image.Height * 2));
    }

    private static DecorationSprite? DecodeFieldSprite(DecodedImage image, bool groundCover, DecodedImage? detail = null)
    {
        bool treeShadow = image.Width == 832;
        int half = image.Width / 2, root = treeShadow ? 98 : 86;
        var data = image.Rgba;
        int left = half / 2, top = root * 2, bottom = (root + 6) * 2;
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < half; x++)
        {
            int p = (y * image.Width + x) * 4 + 3;
            if (data[p] < 3 && data[p + half * 4] < 3) continue;
            left = Math.Min(left, Math.Min(x, half - 1 - x));
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y);
        }
        // 以原来的双倍像素为坐标系，必要时把新枝梢也纳入裁剪区。
        if (detail is { } fine)
        {
            for (int y = 0; y < fine.Height; y++)
            for (int x = 0; x < fine.Width; x++)
            {
                if (fine.Rgba[(y * fine.Width + x) * 4 + 3] < 3) continue;
                left = Math.Min(left, Math.Min(x / 2, half - 1 - x / 2));
                top = Math.Min(top, y / 2);
                bottom = Math.Max(bottom, y / 2);
            }
        }
        if (left == half / 2) return null;
        left = Math.Max(0, left / 2 - 1) * 2;
        top = Math.Max(0, top / 2 - 1) * 2;
        int w = half - 2 * left, h = Math.Min(image.Height, (bottom / 2 + 2) * 2) - top;
        int ratio = detail.HasValue ? 2 : 1;
        int stride = w * ratio * 4;
        var body = new byte[stride * h * ratio];
        var shadow = new byte[w * h * 4];
        var source = detail ?? image;
        for (int y = 0; y < h * ratio; y++)
        {
            int offset = ((y + top * ratio) * source.Width + left * ratio) * 4;
            Buffer.BlockCopy(source.Rgba, offset, body, y * stride, stride);
        }
        for (int y = 0; y < h; y++)
        {
            int p = ((y + top) * image.Width + left) * 4;
            Buffer.BlockCopy(data, p + half * 4, shadow, y * w * 4, w * 4);
        }
        // 树影与建筑用同一黑色遮罩强度。上传前只计算一次，保留枝叶间的透光孔。
        // 旧格式岩石贴图已经带有投影透明度。
        if (treeShadow)
            for (int p = 3; p < shadow.Length; p += 4)
                shadow[p] = (byte)MathF.Round(shadow[p] * BuildingShadowAlpha);
        return new DecorationSprite(body, shadow, w / 2, h / 2, root + 6 - top / 2, 2, 2 * ratio) { IsGroundCover = groundCover };
    }

    // 原地图 [Terrain] 中的非树石对象。仅匹配已知编号，其他类型继续走原版 SHP。
    private DecorationSprite? SceneryDetail(string type, bool winter)
    {
        if (type.Length < 3 || !char.IsAsciiDigit(type[^1]) || !char.IsAsciiDigit(type[^2]))
            return null;
        string id = type.ToUpperInvariant();
        if (id[..^2] is not ("LT_GEN" or "LT_SGN" or "LT_EUR" or "SIGN" or "POLE" or "TRFF"
            or "SPKR" or "TIBTRE" or "HDSTN")) return null;
        var sheet = DetailImage("scenery", winter ? "winter_" + id : id, 448, 480);
        // LT_EUR uses a full-height source canvas. Keep the same street scale when
        // the detail tier or sheet is unavailable. Do not change the original map cell.
        if (id is "LT_EUR01" or "LT_EUR02" &&
            (_theater == TheaterProfile.Urban || _theater == TheaterProfile.NewUrban) &&
            Environment.GetEnvironmentVariable("NEX_CIVIC_HD") != "0")
        {
            if (sheet is { } hd)
                return new DecorationSprite(hd.Rgba, new byte[56 * 60 * 4], 56, 60, 53, 1, 8);
            var lamp = CivicMesh.Build(CivicMesh.Streetscape["CIVILAMP"], GraphicsQuality.Active);
            return new DecorationSprite(lamp.Pixels, new byte[lamp.W * lamp.H * 4],
                lamp.W, lamp.H, TileHeight - 6 - lamp.Y, 1, lamp.Scale);
        }
        // Static map decorations have no baked projection in this path.
        return sheet is { } art
            ? new DecorationSprite(art.Rgba, new byte[112 * 120 * 4], 112, 120, 92, 1, 4)
            : null;
    }

    // 原版地图的静态树石只参与绘制，不改变地图上的可通行格和可建造区域。
    private bool QueueMapArt(string type, int x, int y)
    {
        if (!FieldEnabled || _launchMode == "riverbank") return false;
        if (type.StartsWith("GEM", StringComparison.OrdinalIgnoreCase))
        {
            _gemCells.Add((x, y));
            return true;
        }
        if (type.StartsWith("TIB", StringComparison.OrdinalIgnoreCase)
            && !type.StartsWith("TIBTRE", StringComparison.OrdinalIgnoreCase)) return true;
        if (!_mapArt.TryGetValue(type, out var sprite))
        {
            sprite = FieldDecoration(type, _theater.Extension)
                ?? SceneryDetail(type, _theater == TheaterProfile.Snow);
            _mapArt.Add(type, sprite);
        }
        if (sprite == null) return false;
        var (sx, sy) = TerrainCanvasPosition(x, y);
        _decorations.Add((sprite, sx + TileWidth / 2 - sprite.Width / 2,
            sy + TileHeight - 6 - sprite.BaseRow - TileLevelAtCell(x, y) * (TileHeight / 2), x, y));
        return true;
    }

    // 只对自动生成的景物选种，原图 [Terrain] 仍按编号读取。
    private int ClimateTree(int x, int y, int zone, int count, int index)
    {
        if (!FieldEnabled || count != 28) return index;
        if (_zoneTheaters[zone] == TheaterProfile.Snow)
            return index < 15 && (index % 3 != 0) ? 19 + index % 9 : index;
        if (_zoneTheaters[zone] != TheaterProfile.Temperate) return index;
        bool island = _earth!=null ? _earth.Cell(x,y)==EarthMap.Biome.Forest : _weatherLab && _map != null && x + y < WeatherLabMap.Center * 2 - 64;
        if (island) return index < 9 || index == 27 ? 19 + index % 5 : index;
        // 内陆的 20~24 号棕榈和 28 号仙人掌换为针叶、灌木和阔叶。
        return index switch { 19 or 20 or 21 => index + 5, 22 => 4, 23 => 15, 27 => 6, _ => index };
    }

    private void LoadMinerals()
    {
        if (!FieldEnabled) return;
        for (int i = 0; i < _minerals.Length; i++)
        {
            bool gem = i >= 24;
            if (gem && _gemCells.Count == 0) break;
            var name = (gem ? "gem" : "gold") + (i % 24).ToString("D2");
            if (DetailImage("ore", name, 240, 240) is { } ore)
            {
                _minerals[i] = Texture.FromPixels(ore.Width, ore.Height, ore.Rgba);
                continue;
            }
            var dds=Bc7Dds.ForPng(Path.Combine(FieldPath,"ore",name+".png"),120,120);
            if (dds!=null) _minerals[i]=Texture.FromBc7(dds);
            else if (FieldImage("ore", name, 120, 120) is { } art)
                _minerals[i] = Texture.FromPixels(art.Width, art.Height, art.Rgba);
        }
    }

    private Texture MineralAt(int x, int y, int amount, int stage)
    {
        // 同一格从富矿开采到贫矿沿用相同种子。宝石初始储量为普通矿的两倍。
        bool gem = _gemCells.Count > 0 && _gemCells.Contains((x, y));
        int variant = (int)(Hash01(x * 47 + 11, y * 79 + 31) * 8);
        int density = gem ? (amount >= 52 ? 2 : amount >= 24 ? 1 : 0) : stage;
        return _minerals[(gem ? 24 : 0) + 3 * variant + density] ?? _oreTiles[stage];
    }

    private void ReleaseFieldArt()
    {
        foreach (var sprite in _mapArt.Values)
        {
            sprite?.BodyTexture?.Dispose();
            sprite?.ShadowTexture?.Dispose();
        }
        _mapArt.Clear();
        _gemCells.Clear();
        foreach (var texture in _minerals) texture?.Dispose();
        Array.Clear(_minerals);
        foreach (var texture in _oreTiles) texture.Dispose();
        _oreTiles = Array.Empty<Texture>();
    }
}
#endif
