using System;
using Nex.Engine.Formats;

namespace Nex.Engine.Rendering;

/// <summary>
/// 离线地形画布：RGBA 像素 + 逐像素深度缓冲。
///
/// 移植自原版的地形拼接路径（Blit_Iso_Tile）：每个 TMP 地块按等距菱形
/// 逐行展开，行宽从 4 像素开始每行 +4 扩到最宽再逐行 -4 收窄；
/// 块内可选的 z 数据用来决定像素先后，扩展区则是一个矩形，
/// 用来画崖壁等伸出本格的美术。整张地形在载入时烘焙一次，
/// 运行时只绘制一张纹理。
/// </summary>
public sealed class IsoTileSurface
{
    public IsoTileSurface(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "地形画布尺寸必须为正");

        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4];
        ZBuffer = new short[width * height];

        // 深度缓冲初始化为最远值：地块的 z 基准随格子纵深增长，
        // 地图左上角一带的基准值可能小于块内 z 数据，若从 0 起算会被判为「在背后」而整块丢失
        Array.Fill(ZBuffer, short.MinValue);
        HeightBuffer = new int[width * height];
    }

    public int OffsetX { get; init; }
    public int OffsetY { get; init; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>RGBA 像素，行优先。</summary>
    public byte[] Pixels { get; }

    /// <summary>逐像素深度：像素仅在 z 不小于当前值时写入。</summary>
    public short[] ZBuffer { get; }

    /// <summary>逐像素地形高度，供需要贴地支点的逻辑使用。</summary>
    public int[] HeightBuffer { get; }

    // Optional caller-defined label of the winning native tile sample. Unlabelled
    // terrain must replace the previous label under the very same depth test.
    public ushort[]? TileLabels { get; private set; }

    public void DrawLabeledTile(TmpFile tmp, int imageIndex, int screenX, int screenY,
        int gridDepth, int height, Palette palette, ushort label, bool materialMask = false)
    {
        if (label != 0) TileLabels ??= new ushort[Width * Height];
        DrawRows(tmp, imageIndex, screenX, screenY, gridDepth, height, palette, 1, 0, Height, materialMask, label);
    }

#if NEX_BETA
    public readonly record struct TileDraw(TmpFile Template, int Image, int X, int Y,
        int Depth, int Level, Palette Colors, ushort Label = 0);

    // A later surface may win at the same Z without having a material pass.
    // Invalidate on the actual write, including extra pixels and unlabelled tiles.
    private short[]? MaterialDepth;
    public void TrackMaterialDepth(short[] depth)
    {
        if(depth.Length!=ZBuffer.Length || ReferenceEquals(depth,ZBuffer))
            throw new ArgumentException(nameof(depth));
        MaterialDepth=depth;
    }

    // 仅在整张地图的素材和调色板都已确定后使用。按目标行分工，
    // 每条带仍按原顺序覆盖，包括跨带的崖壁、无 Z 地块和缩小后重合的像素。
    public void DrawTiles(System.Collections.Generic.List<TileDraw> tiles, float scale)
    {
        if (tiles.Exists(t=>t.Label!=0)) TileLabels ??= new ushort[Width * Height];
        int workers = Math.Clamp(Environment.ProcessorCount - 1, 1, 6);
        if (tiles.Count < 1024 || workers == 1)
        {
            foreach (var t in tiles)
                DrawRows(t.Template, t.Image, t.X, t.Y, t.Depth, t.Level, t.Colors, scale, 0, Height, label:t.Label);
            return;
        }
        int bands = workers * 2;
        System.Threading.Tasks.Parallel.For(0, bands,
            new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = workers }, band =>
        {
            int top = Height * band / bands, bottom = Height * (band + 1) / bands;
            foreach (var t in tiles)
            {
                var tmp = t.Template;
                if ((uint)t.Image >= (uint)tmp.Images.Count) continue;
                var image = tmp.Images[t.Image];
                // 普通地块先排除整块在带外的情况。带扩展区的地块保留逐行裁剪。
                if (!image.HasExtraData)
                {
                    int y = t.Y - t.Level * tmp.BlockHeight / 2;
                    if (scale < 0.999f)
                    {
                        float first = y * scale;
                        if (first >= bottom + OffsetY || first + (tmp.BlockHeight - 1) * scale < top + OffsetY) continue;
                    }
                    else if (y >= bottom + OffsetY || y + tmp.BlockHeight <= top + OffsetY) continue;
                }
                DrawRows(tmp, t.Image, t.X, t.Y, t.Depth, t.Level, t.Colors, scale, top, bottom, label:t.Label);
            }
        });
    }
#endif

    /// <summary>
    /// 把一个 TMP 地块画到画布上。
    /// </summary>
    /// <param name="tmp">地块所属模板。</param>
    /// <param name="imageIndex">模板内的地块序号（多格模板按格子顺序排列）。</param>
    /// <param name="screenX">该格菱形的左上角 X（画布坐标）。</param>
    /// <param name="screenY">该格菱形的左上角 Y（画布坐标），高度抬升会在此基础上上移。</param>
    /// <param name="gridDepth">该格在地图上的纵深（rx+ry），用来生成块内深度基准。</param>
    /// <param name="height">该格的高度等级，1 级等于半格高。</param>
    /// <param name="palette">上色用的调色板。</param>
    public void DrawTile(TmpFile tmp, int imageIndex, int screenX, int screenY,
        int gridDepth, int height, Palette palette, float scale = 1f)
        => DrawRows(tmp, imageIndex, screenX, screenY, gridDepth, height, palette, scale, 0, Height);

    /// <summary>Only the material classification pass may paint palette-remapped control channels.</summary>
    public void DrawMaterialMask(TmpFile tmp, int imageIndex, int screenX, int screenY,
        int gridDepth, int height, Palette mask)
        => DrawRows(tmp, imageIndex, screenX, screenY, gridDepth, height, mask, 1, 0, Height, true);

    private void DrawRows(TmpFile tmp, int imageIndex, int screenX, int screenY,
        int gridDepth, int height, Palette palette, float scale, int top, int heightLimit, bool mask = false, ushort label = 0)
    {
        if (imageIndex < 0 || imageIndex >= tmp.Images.Count)
            return;

        var image = tmp.Images[imageIndex];
        if (image.IsEmpty)
            return;

        if (scale < 0.999f)
        {
            DrawTileScaled(tmp, image, screenX, screenY, gridDepth, height, palette, scale, top, heightLimit, label);
            return;
        }

        var blockWidth = tmp.BlockWidth;
        var blockHeight = tmp.BlockHeight;
        var halfWidth = blockWidth / 2;
        var halfHeight = blockHeight / 2;

        // 菱形像素与 z 数据长度一致；有 z 数据才参与遮挡，否则像素永远画在最上面
        var tileData = image.TileData;
        var zData = image.ZData;
        var organicZ = zData is { Length: > 0 };
        var rgba = palette.RgbaTable;
        var tileColors = mask ? null : image.TileRgba;
        var extraColors = mask ? null : image.ExtraRgba;

        var zBase = (short)(gridDepth * blockHeight / 2);
        var heightValue = (short)(height * blockHeight / 2);
        var originX = screenX - OffsetX;
        var originY = screenY - height * blockHeight / 2 - OffsetY;

        var width = Width;
        var zBuffer = ZBuffer;
        var heightBuffer = HeightBuffer;
        var pixels = Pixels;

        var rIdx = 0;
        var cx = 0;

        // 上半段：行宽 4 → 60，每行向左右各扩 2 像素
        for (var y = 0; y < halfHeight; y++)
        {
            cx += 4;
            var startX = halfWidth - cx / 2;
            var screenY2 = originY + y;
            var rowInBounds = screenY2 >= top && screenY2 < heightLimit;
            var rowStart = screenY2 * width;

            for (var c = 0; c < cx; c++)
            {
                var value = tileData[rIdx];
                var px = originX + startX + c;

                if (value != 0 && rowInBounds && px >= 0 && px < width)
                {
                    var index = rowStart + px;
                    var zValue = (short)(zBase - (organicZ ? zData![rIdx] : 0));
                    if (!organicZ || zValue >= zBuffer[index])
                    {
                        WriteGround(pixels, index, tileColors ?? rgba, tileColors == null ? value : rIdx, mask ? null : image.Light, px+OffsetX, screenY2+OffsetY);
                        if (organicZ)
                            zBuffer[index] = zValue;
                        heightBuffer[index] = heightValue;
                        if (TileLabels != null) TileLabels[index] = label;
#if NEX_BETA
                        if (MaterialDepth != null) MaterialDepth[index] = short.MinValue;
#endif
                    }
                }

                rIdx++;
            }
        }

        // 下半段：行宽 60 → 4，每行向内收 2 像素
        for (var y = halfHeight; y < blockHeight; y++)
        {
            cx -= 4;
            var startX = halfWidth - cx / 2;
            var screenY2 = originY + y;
            var rowInBounds = screenY2 >= top && screenY2 < heightLimit;
            var rowStart = screenY2 * width;

            for (var c = 0; c < cx; c++)
            {
                var value = tileData[rIdx];
                var px = originX + startX + c;

                if (value != 0 && rowInBounds && px >= 0 && px < width)
                {
                    var index = rowStart + px;
                    var zValue = (short)(zBase - (organicZ ? zData![rIdx] : 0));
                    if (!organicZ || zValue >= zBuffer[index])
                    {
                        WriteGround(pixels, index, tileColors ?? rgba, tileColors == null ? value : rIdx, mask ? null : image.Light, px+OffsetX, screenY2+OffsetY);
                        if (organicZ)
                            zBuffer[index] = zValue;
                        heightBuffer[index] = heightValue;
                        if (TileLabels != null) TileLabels[index] = label;
#if NEX_BETA
                        if (MaterialDepth != null) MaterialDepth[index] = short.MinValue;
#endif
                    }
                }

                rIdx++;
            }
        }

        if (!image.HasExtraData || image.ExtraData is null || image.ExtraData.Length == 0)
            return;

        // 扩展区是矩形，锚点由照片自带的 ExtraX/Y - X/Y 决定；
        // 它的 z 数据沿着同一个 zBase 继续延伸，相当于把菱形斜坡延伸到格外的崖壁
        var extraData = image.ExtraData;
        var extraZData = image.ExtraZData;
        var extraZ = extraZData is { Length: > 0 };

        var extraWidth = Math.Abs(image.ExtraWidth);
        var extraHeight = Math.Abs(image.ExtraHeight);
        var extraOriginX = originX + image.ExtraX - image.X;
        var extraOriginY = originY + image.ExtraY - image.Y;

        rIdx = 0;
        for (var y = 0; y < extraHeight; y++)
        {
            var screenY2 = extraOriginY + y;
            var rowInBounds = screenY2 >= top && screenY2 < heightLimit;
            var rowStart = screenY2 * width;

            for (var x = 0; x < extraWidth; x++)
            {
                if (rIdx >= extraData.Length)
                    return;

                var value = extraData[rIdx];
                var px = extraOriginX + x;

                if (value != 0 && rowInBounds && px >= 0 && px < width)
                {
                    var index = rowStart + px;
                    var zValue = (short)(zBase - (extraZ ? extraZData![rIdx] : 0));
                    if (!extraZ || zValue >= zBuffer[index])
                    {
                        WriteGround(pixels, index, extraColors ?? rgba, extraColors == null ? value : rIdx, mask ? null : image.Light, px+OffsetX, screenY2+OffsetY);
                        if (extraZ)
                            zBuffer[index] = zValue;
                        heightBuffer[index] = image.ExtraHeight - y + heightValue;
                        if (TileLabels != null) TileLabels[index] = label;
#if NEX_BETA
                        if (MaterialDepth != null) MaterialDepth[index] = short.MinValue;
#endif
                    }
                }

                rIdx++;
            }
        }
    }

    /// <summary>
    /// 缩小绘制：地图很大时（原版 150×150 的地图烘焙画布接近 18000 像素）
    /// 直接把整张图按 <paramref name="scale"/> 采样到更小的画布，避免超出显卡纹理上限。
    ///
    /// 采样必须按「源像素铺到目标像素」的方向做，而不是反过来逐目标像素取样：
    /// 缩小后一格的宽高只剩二三十像素，若逐格各自取整，相邻地块的边界会落在不同的
    /// 像素上，菱形之间就会露出 1 像素的黑缝，整张地图看上去是一格子一格子的网格。
    /// 这里把所有坐标先乘以同一个比例再取整，一块地砖的每个像素都会落到它该在的
    /// 目标像素上，相邻地块的边界自然贴在一起，缝隙消失，格线也对齐了。
    /// </summary>
    private void DrawTileScaled(TmpFile tmp, TmpImage image, int screenX, int screenY,
        int gridDepth, int height, Palette palette, float scale, int top, int canvasHeight, ushort label)
    {
        var blockWidth = tmp.BlockWidth;
        var blockHeight = tmp.BlockHeight;
        var halfWidth = blockWidth / 2;
        var halfHeight = blockHeight / 2;

        var tileData = image.TileData;
        if (tileData.Length == 0)
            return;

        var zData = image.ZData;
        var organicZ = zData is { Length: > 0 };
        var rgba = palette.RgbaTable;

        var zBase = (short)(gridDepth * blockHeight / 2);
        var heightValue = (short)(height * blockHeight / 2);

        // 目标原点保留小数：同一套比例下所有地块共用一条格线
        var originX = screenX * scale;
        var originY = (screenY - height * blockHeight / 2) * scale;

        // 标准菱形的每列都落在同一个目标 X。保留原始取整顺序，避免逐像素重复计算。
        Span<int> columns = stackalloc int[60];
        bool standard = blockWidth == 60 && blockHeight == 30;
        if (standard)
            for (int x = 0; x < columns.Length; x++)
                columns[x] = (int)MathF.Floor(originX + x * scale);
        int sourceWidth = 0, pixelStart = 0;

        var canvasWidth = Width;
        var zBuffer = ZBuffer;
        var heightBuffer = HeightBuffer;
        var pixels = Pixels;

        for (var y = 0; y < blockHeight; y++)
        {
            sourceWidth += y < halfHeight ? 4 : -4;
            var sourceStart = pixelStart;
            pixelStart += sourceWidth;
            if (sourceWidth <= 0)
                continue;

            var rowLeft = halfWidth - sourceWidth / 2f;
            var destY = (int)MathF.Floor(originY + y * scale) - OffsetY;
            if (destY < top || destY >= canvasHeight)
                continue;

            var canvasRow = destY * canvasWidth;
            for (var x = 0; x < sourceWidth; x++)
            {
                var sourceIndex = sourceStart + x;
                if (sourceIndex >= tileData.Length)
                    break;

                var value = tileData[sourceIndex];
                if (value == 0)
                    continue;

                var destX = standard ? columns[(int)rowLeft + x]
                    : (int)MathF.Floor(originX + (rowLeft + x) * scale);
                destX -= OffsetX;
                if (destX < 0 || destX >= canvasWidth)
                    continue;

                var index = canvasRow + destX;
                var zValue = (short)(zBase - (organicZ ? zData![sourceIndex] : 0));
                if (!organicZ || zValue >= zBuffer[index])
                {
                    WriteGround(pixels, index, image.TileRgba ?? rgba, image.TileRgba == null ? value : sourceIndex, image.Light, screenX+(int)rowLeft+x, screenY-height*halfHeight+y);
                    if (organicZ)
                        zBuffer[index] = zValue;
                    heightBuffer[index] = heightValue;
                    if (TileLabels != null) TileLabels[index] = label;
                }
            }
        }

        if (!image.HasExtraData || image.ExtraData is null || image.ExtraData.Length == 0)
            return;

        var extraData = image.ExtraData;
        var extraZData = image.ExtraZData;
        var extraZ = extraZData is { Length: > 0 };
        var extraWidth = Math.Abs(image.ExtraWidth);
        var extraHeight = Math.Abs(image.ExtraHeight);
        if (extraWidth == 0 || extraHeight == 0)
            return;

        var extraOriginX = originX + (image.ExtraX - image.X) * scale;
        var extraOriginY = originY + (image.ExtraY - image.Y) * scale;

        for (var y = 0; y < extraHeight; y++)
        {
            var destY = (int)MathF.Floor(extraOriginY + y * scale) - OffsetY;
            if (destY < top || destY >= canvasHeight)
                continue;

            var canvasRow = destY * canvasWidth;
            for (var x = 0; x < extraWidth; x++)
            {
                var sourceIndex = y * extraWidth + x;
                if (sourceIndex >= extraData.Length)
                    return;

                var value = extraData[sourceIndex];
                if (value == 0)
                    continue;

                var destX = (int)MathF.Floor(extraOriginX + x * scale) - OffsetX;
                if (destX < 0 || destX >= canvasWidth)
                    continue;

                var index = canvasRow + destX;
                var zValue = (short)(zBase - (extraZ ? extraZData![sourceIndex] : 0));
                if (!extraZ || zValue >= zBuffer[index])
                {
                    WriteGround(pixels, index, image.ExtraRgba ?? rgba, image.ExtraRgba == null ? value : sourceIndex, image.Light, screenX+image.ExtraX-image.X+x, screenY-height*halfHeight+image.ExtraY-image.Y+y);
                    if (extraZ)
                        zBuffer[index] = zValue;
                    heightBuffer[index] = image.ExtraHeight - y + heightValue;
                    if (TileLabels != null) TileLabels[index] = label;
                }
            }
        }
    }

    /// <summary>
    /// 把一张 RGBA 精灵按 alpha 混进画布（地图装饰物用）。
    /// 装饰物是烘焙阶段最后画的，不参与深度测试；
    /// 只往已经有地形的不透明像素上混，地图边界外的树冠和影子会被裁掉。
    /// </summary>
    public void BlendSprite(byte[] rgba, int spriteWidth, int spriteHeight, int screenX, int screenY,
        float scale = 1f)
    {
        if (scale < 0.999f)
        {
            BlendSpriteScaled(rgba, spriteWidth, spriteHeight, screenX, screenY, scale);
            return;
        }

        for (var y = 0; y < spriteHeight; y++)
        {
            var canvasY = screenY + y - OffsetY;
            if (canvasY < 0 || canvasY >= Height)
                continue;

            var rowStart = canvasY * Width;
            for (var x = 0; x < spriteWidth; x++)
            {
                var canvasX = screenX + x - OffsetX;
                if (canvasX < 0 || canvasX >= Width)
                    continue;

                var target = (rowStart + canvasX) * 4;
                if (Pixels[target + 3] == 0)
                    continue;

                var source = (y * spriteWidth + x) * 4;
                var alpha = rgba[source + 3];
                if (alpha == 0)
                    continue;

                if (alpha == 255)
                {
                    Pixels[target] = rgba[source];
                    Pixels[target + 1] = rgba[source + 1];
                    Pixels[target + 2] = rgba[source + 2];
                }
                else
                {
                    var weight = alpha / 255f;
                    var inverse = 1f - weight;
                    Pixels[target] = (byte)(rgba[source] * weight + Pixels[target] * inverse);
                    Pixels[target + 1] = (byte)(rgba[source + 1] * weight + Pixels[target + 1] * inverse);
                    Pixels[target + 2] = (byte)(rgba[source + 2] * weight + Pixels[target + 2] * inverse);
                }

                Pixels[target + 3] = 255;
            }
        }
    }

    /// <summary>
    /// 缩小的精灵混合：地图缩小烘焙时，树与建筑也按同一比例采样。
    /// 和地砖一样按源像素铺放，避免逐目标像素取样时在精灵边缘留下缺行。
    /// </summary>
    private void BlendSpriteScaled(byte[] rgba, int spriteWidth, int spriteHeight,
        int screenX, int screenY, float scale)
    {
        var originX = screenX * scale;
        var originY = screenY * scale;

        for (var y = 0; y < spriteHeight; y++)
        {
            var canvasY = (int)MathF.Floor(originY + y * scale) - OffsetY;
            if (canvasY < 0 || canvasY >= Height)
                continue;

            var rowStart = canvasY * Width;
            var sourceRow = y * spriteWidth;
            for (var x = 0; x < spriteWidth; x++)
            {
                var source = (sourceRow + x) * 4;
                var alpha = rgba[source + 3];
                if (alpha == 0)
                    continue;

                var canvasX = (int)MathF.Floor(originX + x * scale) - OffsetX;
                if (canvasX < 0 || canvasX >= Width)
                    continue;

                var target = (rowStart + canvasX) * 4;
                if (Pixels[target + 3] == 0)
                    continue;

                if (alpha == 255)
                {
                    Pixels[target] = rgba[source];
                    Pixels[target + 1] = rgba[source + 1];
                    Pixels[target + 2] = rgba[source + 2];
                }
                else
                {
                    var weight = alpha / 255f;
                    var inverse = 1f - weight;
                    Pixels[target] = (byte)(rgba[source] * weight + Pixels[target] * inverse);
                    Pixels[target + 1] = (byte)(rgba[source + 1] * weight + Pixels[target + 1] * inverse);
                    Pixels[target + 2] = (byte)(rgba[source + 2] * weight + Pixels[target + 2] * inverse);
                }

                Pixels[target + 3] = 255;
            }
        }
    }

    private static void WriteGround(byte[] pixels, int index, byte[] rgba, int colorIndex, TileLight? light, int x, int y)
    {
        if (light == null) { WritePixel(pixels, index, rgba, colorIndex); return; }
        int change=light.At(x,y), source=colorIndex*4, target=index*4;
        pixels[target]=(byte)Math.Clamp(rgba[source]+change,0,255);
        pixels[target+1]=(byte)Math.Clamp(rgba[source+1]+change,0,255);
        pixels[target+2]=(byte)Math.Clamp(rgba[source+2]+change,0,255);
        pixels[target+3]=255;
    }

    private static void WritePixel(byte[] pixels, int index, byte[] rgba, int colorIndex)
    {
        var source = colorIndex * 4;
        var target = index * 4;
        pixels[target] = rgba[source];
        pixels[target + 1] = rgba[source + 1];
        pixels[target + 2] = rgba[source + 2];
        pixels[target + 3] = 255;
    }
}
