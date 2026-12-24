using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 开发预览：把一辆载具的车体 / 炮塔 / 炮管按全部朝向烘成一张对照图。
/// 不开窗口、不建 GL 纹理，直接走 CPU 光栅化，并按游戏里完全相同的锚点把三层叠在一起，
/// 用来核对朝向是否连续、边缘有没有缺像素的缝隙、炮塔和炮管是否落在车体正确的位置上。
/// 红色十字标的是模型原点，也就是游戏里单位脚下的落点。
/// </summary>
internal static class VxlProbe
{
    private const int Directions = 32;
    private const int Columns = 8;
    private const int Margin = 6;
    private const int ScaleUp = 3;

    /// <summary>一格地形在屏幕上的宽度，与 Ra2Game.TileWidth 保持一致。</summary>
    private const float CellPixelWidth = 60f;

    /// <summary>RA2 体素尾表的标准比例，与 Ra2Game.ReferenceLimbScale 保持一致。</summary>
    private const float ReferenceLimbScale = 1f / 12f;

    /// <param name="vxlNames">依次叠加的体素文件：车体、炮塔、炮管（后两者可省略）。</param>
    /// <param name="voxelScale">整体缩放系数，游戏里是 0.6；给 1 可看 1:1 体素密度的原始观感。</param>
    public static string Run(IReadOnlyList<string> vxlNames, string path, float voxelScale)
    {
        var report = new StringBuilder();
        var directory = Ra2AssetLibrary.FindGameDirectory();
        if (directory is null)
            return "找不到游戏目录。";

        using var library = Ra2AssetLibrary.Open(directory);
        var palette = library.LoadPalette("unittem.pal");
        if (palette is null)
            return "ra2.mix 中找不到 unittem.pal。";

        var vpl = library.LoadVpl("voxels.vpl");

        // 每个文件的所有肢体都保留：多肢体 VXL 与游戏里一样按锚点依次叠加
        var parts = new List<(string Name, List<(VxlLimb Limb, float CellWidth)> Limbs)>();
        foreach (var name in vxlNames)
        {
            var vxl = library.LoadVxl(name);
            if (vxl is null)
            {
                report.AppendLine($"缺素材：{name}");
                continue;
            }

            var limbs = new List<(VxlLimb, float)>();
            foreach (var limb in vxl.LimbsAt(0))
                limbs.Add((limb, CellPixelWidth * voxelScale * RatioOf(limb)));

            parts.Add((name, limbs));
            report.AppendLine($"{name}：{vxl.FrameCount} 帧、{limbs.Count} 个肢体，比例 {vxl.LimbsAt(0)[0].Scale:F4}，"
                + $"包围盒 [{string.Join(", ", vxl.LimbsAt(0)[0].Bounds)}]");

            // 多肢体模型（直升机、展开单位）要能看出每块肢体分别是什么，方便定位旋翼
            foreach (var limb in vxl.LimbsAt(0))
            {
                report.AppendLine($"  - {limb.Name}：包围盒 [{string.Join(", ", limb.Bounds)}]，"
                    + $"尺寸 {limb.SizeX}×{limb.SizeY}×{limb.SizeZ}");
            }

            var hvaName = Path.ChangeExtension(name, ".hva");
            var hva = library.LoadHva(hvaName);
            if (hva is not null)
            {
                report.AppendLine($"  HVA {hvaName}：{hva.FrameCount} 帧，肢体 "
                    + $"[{string.Join(", ", hva.LimbNames)}]");

                for (var limbIndex = 0; limbIndex < hva.LimbNames.Count; limbIndex++)
                {
                    for (var frame = 0; frame < hva.FrameCount; frame++)
                    {
                        var transform = hva.GetTransform(frame, limbIndex);
                        var origin = transform.Apply(0f, 0f, 0f);
                        var axisX = transform.Apply(1f, 0f, 0f);
                        var axisY = transform.Apply(0f, 1f, 0f);
                        var axisZ = transform.Apply(0f, 0f, 1f);
                        report.AppendLine(
                            $"    {hva.LimbNames[limbIndex]} 帧{frame}：原点 ({origin.X:F2},{origin.Y:F2},{origin.Z:F2}) "
                            + $"X轴 ({axisX.X:F3},{axisX.Y:F3},{axisX.Z:F3}) "
                            + $"Y轴 ({axisY.X:F3},{axisY.Y:F3},{axisY.Z:F3}) "
                            + $"Z轴 ({axisZ.X:F3},{axisZ.Y:F3},{axisZ.Z:F3})");
                    }
                }
            }
        }

        if (parts.Count == 0)
            return report.AppendLine("没有可烘焙的体素。").ToString();

        // 先把全部朝向的像素烘出来，才好算出统一大小的格子
        var sheets = new VoxelRaster[parts.Count][][];
        for (var part = 0; part < parts.Count; part++)
        {
            sheets[part] = new VoxelRaster[Directions][];
            for (var facing = 0; facing < Directions; facing++)
            {
                var limbs = parts[part].Limbs;
                var rasters = new VoxelRaster[limbs.Count];
                for (var i = 0; i < limbs.Count; i++)
                    rasters[i] = VoxelSprite.BakeFacingPixels(limbs[i].Limb, palette, limbs[i].CellWidth,
                        facing, Directions, vpl);

                sheets[part][facing] = rasters;
            }
        }

        var minLeft = 0f;
        var minTop = 0f;
        var maxRight = 1f;
        var maxBottom = 1f;
        foreach (var part in sheets)
        {
            foreach (var rasters in part)
            {
                foreach (var raster in rasters)
                {
                    minLeft = MathF.Min(minLeft, -raster.AnchorX);
                    minTop = MathF.Min(minTop, -raster.AnchorY);
                    maxRight = MathF.Max(maxRight, raster.Width - raster.AnchorX);
                    maxBottom = MathF.Max(maxBottom, raster.Height - raster.AnchorY);
                }
            }
        }

        var cellWidth = (int)MathF.Ceiling(maxRight - minLeft) + Margin * 2;
        var cellHeight = (int)MathF.Ceiling(maxBottom - minTop) + Margin * 2;
        var rows = (Directions + Columns - 1) / Columns;
        var sheetWidth = cellWidth * Columns;
        var sheetHeight = cellHeight * rows;
        var pixels = new byte[sheetWidth * sheetHeight * 4];

        // 深色棋盘底：一眼能看出哪里透出了背景，缝隙不会被底色掩盖
        for (var y = 0; y < sheetHeight; y++)
        {
            for (var x = 0; x < sheetWidth; x++)
            {
                var value = ((x / 8) + (y / 8)) % 2 == 0 ? (byte)56 : (byte)44;
                var offset = (y * sheetWidth + x) * 4;
                pixels[offset] = value;
                pixels[offset + 1] = value;
                pixels[offset + 2] = value;
                pixels[offset + 3] = 255;
            }
        }

        for (var facing = 0; facing < Directions; facing++)
        {
            var originX = (facing % Columns) * cellWidth + Margin + (int)-minLeft;
            var originY = (facing / Columns) * cellHeight + Margin + (int)-minTop;

            for (var part = 0; part < parts.Count; part++)
            {
                foreach (var raster in sheets[part][facing])
                {
                    var left = originX - (int)raster.AnchorX;
                    var top = originY - (int)raster.AnchorY;
                    for (var y = 0; y < raster.Height; y++)
                    {
                        for (var x = 0; x < raster.Width; x++)
                        {
                            var source = (y * raster.Width + x) * 4;
                            if (raster.Pixels[source + 3] == 0)
                                continue;

                            SetPixel(pixels, sheetWidth, sheetHeight, left + x, top + y,
                                raster.Pixels[source], raster.Pixels[source + 1], raster.Pixels[source + 2]);
                        }
                    }
                }
            }

            for (var d = -3; d <= 3; d++)
            {
                SetPixel(pixels, sheetWidth, sheetHeight, originX + d, originY, 220, 40, 40);
                SetPixel(pixels, sheetWidth, sheetHeight, originX, originY + d, 220, 40, 40);
            }
        }

        var scaled = new byte[sheetWidth * ScaleUp * sheetHeight * ScaleUp * 4];
        for (var y = 0; y < sheetHeight * ScaleUp; y++)
        {
            var sourceY = y / ScaleUp;
            for (var x = 0; x < sheetWidth * ScaleUp; x++)
            {
                var source = (sourceY * sheetWidth + x / ScaleUp) * 4;
                var dest = (y * sheetWidth * ScaleUp + x) * 4;
                scaled[dest] = pixels[source];
                scaled[dest + 1] = pixels[source + 1];
                scaled[dest + 2] = pixels[source + 2];
                scaled[dest + 3] = 255;
            }
        }

        Screenshot.SaveBmpPixels(path, sheetWidth * ScaleUp, sheetHeight * ScaleUp, scaled);

        report.AppendLine($"缩放 {voxelScale:F2}：每体素约 {CellPixelWidth * voxelScale / VoxelSprite.VoxelsPerCell:F2} 像素");
        report.AppendLine($"格子 {cellWidth}×{cellHeight}，{Directions} 向排成 {Columns}×{rows}");
        report.AppendLine($"预览图：{path}");
        return report.ToString();
    }

    /// <summary>按肢体自带比例换算体素与地格的关系，和 Ra2Game.CellWidthFor 一致。</summary>
    private static float RatioOf(VxlLimb limb) => limb.Scale > 0.0001f ? ReferenceLimbScale / limb.Scale : 1f;

    private static void SetPixel(byte[] pixels, int width, int height, int x, int y, byte r, byte g, byte b)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
            return;

        var offset = (y * width + x) * 4;
        pixels[offset] = r;
        pixels[offset + 1] = g;
        pixels[offset + 2] = b;
        pixels[offset + 3] = 255;
    }
}
