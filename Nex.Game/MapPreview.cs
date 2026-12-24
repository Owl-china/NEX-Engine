using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

/// <summary>
/// 地图地形预览：把 [IsoMapPack5] 的瓦片按几种候选等距投影烘成 PNG，
/// 用来肉眼确认原版地图坐标与屏幕位置的对应关系。
/// 同时输出地图清单，供后续做地图选择界面。
/// </summary>
internal static class MapPreview
{
    private const int TileWidth = 60;
    private const int TileHeight = 30;
    private const int Margin = 160;

    public static string Run(string mixPath, int mapIndex, string outputPrefix)
    {
        var report = new System.Text.StringBuilder();

        using var mix = MixArchive.OpenFile(mixPath);
        var maps = new List<MapFile>();
        foreach (var pair in mix.Index)
        {
            byte[] data;
            try
            {
                data = mix.ReadEntry(pair.Value);
            }
            catch
            {
                continue;
            }

            var map = MapFile.TryParse(data);
            if (map is not null)
                maps.Add(map);
        }

        report.AppendLine($"识别到地图 {maps.Count} 张");
        for (var i = 0; i < maps.Count; i++)
        {
            var map = maps[i];
            report.AppendLine($"  [{i}] {map.DisplayName}  {map.Width}x{map.Height}  {map.Theater}"
                + $"  瓦片 {map.Tiles.Count}  出生点 {map.Waypoints.Count}  建筑 {map.Structures.Count}");
        }

        if (maps.Count == 0)
            return report.ToString();

        if (mapIndex < 0 || mapIndex >= maps.Count)
            mapIndex = 0;

        var target = maps[mapIndex];
        var gameDirectory = Path.GetDirectoryName(Path.GetFullPath(mixPath))!;

        using var library = Ra2AssetLibrary.Open(gameDirectory);
        var (iniName, extension, paletteName) = target.Theater.ToUpperInvariant() switch
        {
            "SNOW" => ("snow.ini", ".sno", "isosno.pal"),
            "URBAN" => ("urban.ini", ".urb", "isourb.pal"),
#if NEX_BETA
            "NEWURBAN" => ("urbann.ini", ".ubn", "isoubn.pal"),
            "LUNAR" => ("lunar.ini", ".lun", "isolun.pal"),
            "DESERT" => ("desert.ini", ".des", "isodes.pal"),
#endif
            _ => ("temperat.ini", ".tem", "isotem.pal"),
        };

        var catalog = TileSetCatalog.Load(library, iniName, extension);
        var palette = library.LoadPalette(paletteName) ?? library.LoadPalette("unittem.pal");
        if (catalog is null || palette is null)
        {
            report.AppendLine($"缺少剧场素材：{iniName} / {paletteName}");
            return report.ToString();
        }

        // 瓦片号 → (集号, 集内序号)：集内序号按剧场 ini 的 TilesInSet 累加
        var cumulative = new List<int> { 0 };
        foreach (var set in catalog.Sets)
            cumulative.Add(cumulative[^1] + set.TilesInSet);

        for (var mode = 0; mode < 3; mode++)
        {
            var path = $"{outputPrefix}_{mode}.png";
            var (drawn, size) = Bake(catalog, palette, target, cumulative, mode, path);
            report.AppendLine($"投影 {mode}：画出 {drawn} 格 → {path}（{size}）");
        }

        return report.ToString();
    }

    private static (int Drawn, string Size) Bake(TileSetCatalog catalog, Palette palette,
        MapFile map, List<int> cumulative, int mode, string path)
    {
        var minPx = int.MaxValue;
        var maxPx = int.MinValue;
        var minPy = int.MaxValue;
        var maxPy = int.MinValue;

        foreach (var tile in map.Tiles)
        {
            var (px, py) = Project(tile.X, tile.Y, mode);
            minPx = Math.Min(minPx, px);
            maxPx = Math.Max(maxPx, px);
            minPy = Math.Min(minPy, py);
            maxPy = Math.Max(maxPy, py);
        }

        var width = maxPx - minPx + TileWidth + Margin * 2;
        var height = maxPy - minPy + TileHeight + Margin * 2;
        if (width <= 0 || height <= 0 || width > 20000 || height > 20000)
            return (0, $"{width}x{height} 超出范围");

        var surface = new IsoTileSurface(width, height);
        var drawn = 0;

        foreach (var tile in map.Tiles)
        {
            // 瓦片号换算成剧场里的集号与集内序号
            var setNumber = -1;
            var indexInSet = 0;
            for (var i = 0; i < cumulative.Count - 1; i++)
            {
                if (tile.TileIndex >= cumulative[i] && tile.TileIndex < cumulative[i + 1])
                {
                    setNumber = i;
                    indexInSet = tile.TileIndex - cumulative[i];
                    break;
                }
            }

            if (setNumber < 0)
                continue;

            var tmp = catalog.GetTileVariant(setNumber, indexInSet, 0);
            if (tmp is null || tile.SubTileIndex >= tmp.Images.Count)
                continue;

            var (px, py) = Project(tile.X, tile.Y, mode);
            surface.DrawTile(tmp, tile.SubTileIndex, px - minPx + Margin, py - minPy + Margin,
                tile.X + tile.Y, tile.Level, palette);
            drawn++;
        }

        PngWriter.Save(path, surface.Width, surface.Height, surface.Pixels);
        return (drawn, $"{surface.Width}x{surface.Height}");
    }

    /// <summary>候选投影左上角：0 等距、1 直排、2 等距转置。</summary>
    private static (int X, int Y) Project(int x, int y, int mode) => mode switch
    {
        1 => (x * TileWidth, y * TileHeight),
        2 => ((x + y) * TileWidth / 2, (x - y) * TileHeight / 2),
        _ => ((x - y) * TileWidth / 2, (x + y) * TileHeight / 2),
    };
}
