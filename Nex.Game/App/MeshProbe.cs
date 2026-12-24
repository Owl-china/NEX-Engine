using System;
using System.IO;
using System.Text;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 开发用预览：把 mesh 烘焙出来的 8 个朝向拼成一张图，每格中心标出锚点（单位落点）。
/// 不开窗口、不建 OpenGL 纹理，直接走 CPU 光栅化，方便确认朝向、缩放和贴地位置是否正确。
/// </summary>
public static class MeshProbe
{
    /// <summary>每格用的格宽（像素），和游戏里 1 倍缩放下的单格尺寸接近。</summary>
    private const float CellWidth = 60f;

    private const int Directions = 8;

    private const int ScaleUp = 2;

    private const int Margin = 8;

    public static string Save(string path)
    {
        var scene = MeshScene.CreateDemoTank();
        var model = new MeshModel(scene.Parts, 1f);

        var rasters = new VoxelRaster[Directions];
        var widest = 1;
        var tallest = 1;
        for (var i = 0; i < Directions; i++)
        {
            rasters[i] = model.Render(_ => true, MathF.PI * 2f * i / Directions, CellWidth);
            widest = Math.Max(widest, rasters[i].Width);
            tallest = Math.Max(tallest, rasters[i].Height);
        }

        var cellWidth = widest + Margin * 2;
        var cellHeight = tallest + Margin * 2;
        var sheetWidth = cellWidth * Directions;
        var sheetHeight = cellHeight;
        var pixels = new byte[sheetWidth * sheetHeight * 4];

        // 深色棋盘底：透明度看得清，也不会和载具的深绿混在一起
        for (var y = 0; y < sheetHeight; y++)
        {
            for (var x = 0; x < sheetWidth; x++)
            {
                var value = (((x / 8) + (y / 8)) % 2 == 0) ? (byte)56 : (byte)44;
                var offset = (y * sheetWidth + x) * 4;
                pixels[offset] = value;
                pixels[offset + 1] = value;
                pixels[offset + 2] = value;
                pixels[offset + 3] = 255;
            }
        }

        for (var i = 0; i < Directions; i++)
        {
            var raster = rasters[i];
            var originX = i * cellWidth + cellWidth / 2;
            var originY = cellHeight / 2;

            for (var y = 0; y < raster.Height; y++)
            {
                for (var x = 0; x < raster.Width; x++)
                {
                    var source = (y * raster.Width + x) * 4;
                    var alpha = raster.Pixels[source + 3];
                    if (alpha == 0)
                        continue;

                    var destX = originX - (int)raster.AnchorX + x;
                    var destY = originY - (int)raster.AnchorY + y;
                    if (destX < 0 || destY < 0 || destX >= sheetWidth || destY >= sheetHeight)
                        continue;

                    var blend = alpha / 255f;
                    var dest = (destY * sheetWidth + destX) * 4;
                    pixels[dest] = (byte)(raster.Pixels[source] * blend + pixels[dest] * (1f - blend));
                    pixels[dest + 1] = (byte)(raster.Pixels[source + 1] * blend + pixels[dest + 1] * (1f - blend));
                    pixels[dest + 2] = (byte)(raster.Pixels[source + 2] * blend + pixels[dest + 2] * (1f - blend));
                }
            }

            // 锚点画成红色小十字：单位脚下就落在这一点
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
                var sourceX = x / ScaleUp;
                var source = (sourceY * sheetWidth + sourceX) * 4;
                var dest = (y * sheetWidth * ScaleUp + x) * 4;
                scaled[dest] = pixels[source];
                scaled[dest + 1] = pixels[source + 1];
                scaled[dest + 2] = pixels[source + 2];
                scaled[dest + 3] = 255;
            }
        }

        Screenshot.SaveBmpPixels(path, sheetWidth * ScaleUp, sheetHeight * ScaleUp, scaled);

        var report = new StringBuilder();
        report.AppendLine($"模型：{scene.Parts.Count} 块网格（{string.Join(", ", GetNames(scene))}）");
        report.AppendLine($"车体占地：{model.FootprintCells(p => !p.Name.Contains("turret") && !p.Name.Contains("barrel")).Length:F2} 格长");
        report.AppendLine($"预览图：{path}");
        return report.ToString();
    }

    private static string[] GetNames(MeshScene scene)
    {
        var names = new string[scene.Parts.Count];
        for (var i = 0; i < names.Length; i++)
            names[i] = scene.Parts[i].Name;

        return names;
    }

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
