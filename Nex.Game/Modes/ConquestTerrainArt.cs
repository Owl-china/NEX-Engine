using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine;

namespace Nex.App;

/// <summary>烘焙好的整张棋盘纹理，以及它在屏幕上的落点。</summary>
internal sealed class ConquestMapArt
{
    public required Texture Texture { get; init; }

    public int Left { get; init; }

    public int Top { get; init; }
}

/// <summary>
/// 斜向（等距）棋盘的地形烘焙器。像素先反投影回平面六边形空间，
/// 再按所在格采样真实地形照片做的地皮；格与格交界处做柔和过渡。
/// 之后叠加高度场：每块地形的起伏、山体与丘陵的浮雕明暗、朝向阳光的投影，
/// 以及浅海 / 深海分带、沙滩、湿沙与岸边浪花。
/// </summary>
internal static class ConquestTerrainArt
{
    private const int Margin = 36;
    private const int TextureSize = 512;
    private const float PainterRadius = 42f;
    private static readonly float PainterHexWidth = MathF.Sqrt(3f) * PainterRadius;

    // 阳光从左上方照下来。屏幕上方偏左换算到平面六边形空间，正好是 -x 方向。
    private const float SunX = -0.92f;
    private const float SunY = -0.22f;

    private static readonly (float X, float Y)[] FlatHexOffsets =
    {
        (0f, -PainterRadius),
        (PainterHexWidth * 0.5f, -PainterRadius * 0.5f),
        (PainterHexWidth * 0.5f, PainterRadius * 0.5f),
        (0f, PainterRadius),
        (-PainterHexWidth * 0.5f, PainterRadius * 0.5f),
        (-PainterHexWidth * 0.5f, -PainterRadius * 0.5f),
    };

    // 六条边朝外的单位法线，用来算每块地皮的斜面高光与内阴影
    private static readonly (float X, float Y)[] EdgeNormals =
    {
        (0f, -1f),
        (0.8660254f, -0.5f),
        (0.8660254f, 0.5f),
        (0f, 1f),
        (-0.8660254f, 0.5f),
        (-0.8660254f, -0.5f),
    };

    private static TerrainTexture[]? _textures;

    /// <summary>
    /// 烘焙风格参数。当前仿文明六：明亮、饱和、地表连续，
    /// 不再给每格加厚边与内阴影。
    /// </summary>
    private readonly record struct StyleProfile(
        int BlurRadius,
        float Vibrance,
        float Contrast,
        float Brightness,
        float Warmth,
        float BevelScale,
        int PosterizeLevels,
        float DetailWeight);

    private static readonly StyleProfile Style = new(1, 1.15f, 1.00f, 1.06f, 1.00f, 0f, 0, 0.18f);

    public static ConquestMapArt Build(ConquestGame game, float isoScale, float offsetX, float offsetY,
        float radius, float hexWidth, float rowStep)
    {
        var textures = _textures ??= LoadTextures();
        var depths = BuildWaterDepth(game);

        var (left, top, width, height) = ComputeCanvas(isoScale, offsetX, offsetY, hexWidth, rowStep);
        var pixels = new byte[width * height * 4];
        var inside = new bool[width * height];

        for (var py = 0; py < height; py++)
        {
            for (var px = 0; px < width; px++)
            {
                var screenX = left + px + 0.5f;
                var screenY = top + py + 0.5f;

                var a = (screenX - offsetX) / isoScale;
                var b = 2f * (screenY - offsetY) / isoScale;
                var flatX = (a + b) * 0.5f;
                var flatY = (b - a) * 0.5f;

                if (!TryGetCell(flatX, flatY, radius, hexWidth, rowStep, out var col, out var row))
                    continue;

                var cell = game.Cell(col, row);
                var terrain = cell.Terrain;

                // 高度场先算：格子的基础高度 + 细碎起伏，得到局部坡向。
                // 山地单独用脊状噪声堆出山脊和山峰，不再是一块平滑起伏的高台。
                var mountainRelief = terrain == ConquestTerrain.Mountain
                    ? MountainRelief(flatX, flatY)
                    : 0f;
                var bump = terrain == ConquestTerrain.Mountain
                    ? mountainRelief * 34f - 10f
                    : BumpHeight(flatX, flatY) * BumpAmplitude(terrain);
                var heightHere = cell.Elevation + bump;

                const float sampleStep = 2.6f;
                var hx0 = HeightAt(game, flatX - sampleStep, flatY, radius, hexWidth, rowStep);
                var hx1 = HeightAt(game, flatX + sampleStep, flatY, radius, hexWidth, rowStep);
                var hy0 = HeightAt(game, flatX, flatY - sampleStep, radius, hexWidth, rowStep);
                var hy1 = HeightAt(game, flatX, flatY + sampleStep, radius, hexWidth, rowStep);

                var gradientX = (hx1 - hx0) / (sampleStep * 2f);
                var gradientY = (hy1 - hy0) / (sampleStep * 2f);

                // 水面深度按到邻格的距离做柔性插值，浅海与深海之间是连续色带，
                // 不再沿六边形边出现硬邦邦的深浅色块。
                var waterDepth = terrain is ConquestTerrain.Water or ConquestTerrain.Bridge
                    ? SmoothWaterDepth(game, depths, col, row, flatX, flatY, radius, hexWidth, rowStep)
                    : 0f;

                var reliefShift = 3.2f / (1f + MathF.Abs(cell.Elevation) * 0.015f);
                var (colorR, colorG, colorB) = SampleTerrain(textures, terrain,
                    flatX + gradientX * reliefShift, flatY + gradientY * reliefShift,
                    waterDepth);

                // 海岸用真实几何距离来量：算出像素到每条格边的垂直距离，
                // 再用两组正弦扰动把笔直的六边形边打散成不规则的海岸线，
                // 沙滩、湿沙、浅滩和浪花都按这个距离分层，衔接就不会是硬切边。
                var (centerX, centerY) = FlatCenter(col, row, hexWidth, rowStep);
                var offsetX2 = flatX - centerX;
                var offsetY2 = flatY - centerY;
                var centerDistance = MathF.Sqrt(offsetX2 * offsetX2 + offsetY2 * offsetY2);

                var apothem = radius * 0.8660254f;

                // 到最近一条六边形边的距离：用来做地皮边缘的斜面与内阴影，
                // 让每格读起来是一块有厚度的实体地块，而不是一张平贴的照片。
                var edgeProjection = float.MinValue;
                var edgeFacing = 0f;
                foreach (var normal in EdgeNormals)
                {
                    var projection = offsetX2 * normal.X + offsetY2 * normal.Y;
                    if (projection <= edgeProjection)
                        continue;

                    edgeProjection = projection;
                    edgeFacing = normal.X * SunX + normal.Y * SunY;
                }

                var edgeDistance = apothem - edgeProjection;
                var warp = MathF.Sin(flatX * 0.09f + flatY * 0.05f) * 2.5f
                           + MathF.Sin(flatX * 0.031f - flatY * 0.077f) * 3.5f;
                var fleck = 0.5f + 0.5f * MathF.Sin(flatX * 0.33f + flatY * 0.21f);

                var waterEdge = float.MaxValue;
                var landEdge = float.MaxValue;
                var rockRim = 0f;
                var cliffShade = 0f;
                var basinShade = 0f;
                var basinSoft = 0f;
                var lipLight = 0f;
                var lowland = terrain is ConquestTerrain.Desert or ConquestTerrain.Mud
                    or ConquestTerrain.Swamp;
                // 海面和桥面不参与高差投影，海岸的沙滩与浪花要保持干净
                var waterSurface = terrain is ConquestTerrain.Water or ConquestTerrain.Bridge;

                if (centerDistance > radius * 0.45f)
                {
                    foreach (var next in game.Neighbors(col, row))
                    {
                        var neighbor = game.Cell(next.Col, next.Row);
                        if (neighbor.Terrain == terrain && !waterSurface)
                            continue;

                        var (nx, ny) = FlatCenter(next.Col, next.Row, hexWidth, rowStep);
                        var dirX = nx - centerX;
                        var dirY = ny - centerY;
                        var length = MathF.Sqrt(dirX * dirX + dirY * dirY);
                        if (length < 0.001f)
                            continue;

                        // 到这条格边的垂直距离：水线处约为 0，越靠格心越大
                        var edge = apothem - (offsetX2 * dirX + offsetY2 * dirY) / length + warp;
                        if (edge >= 48f)
                            continue;

                        var neighborIsWater = neighbor.Terrain is ConquestTerrain.Water
                            or ConquestTerrain.Bridge;
                        var terrainIsWater = waterSurface;

                        // 高差：明显高于邻格就在边缘压出崖壁阴影，
                        // 明显低于邻格就在格内压一圈内阴影，读起来像盆地凹陷。
                        // 沙地、泥地、沼泽本身就是低洼地，只要比邻格低一点就要压出阴影。
                        // 海岸两端不做高差投影，免得把沙滩和浪花压暗。
                        var drop = cell.Elevation - neighbor.Elevation;
                        if (!waterSurface && !neighborIsWater)
                        {
                            if (drop > 10)
                            {
                                cliffShade = MathF.Max(cliffShade,
                                    Math.Clamp(1f - edge / 10f, 0f, 1f)
                                    * Math.Clamp((drop - 10) / 26f, 0f, 1f));
                            }
                            else if (drop < (lowland ? -2.5f : -6f))
                            {
                                var depth = Math.Clamp(
                                    (lowland ? -drop - 2.5f : -drop - 6f) / (lowland ? 6f : 16f),
                                    0f, 1f);
                                // 贴边一圈紧实的暗边：坑壁投下来的影子
                                basinShade = MathF.Max(basinShade,
                                    Math.Clamp(1f - edge / 11f, 0f, 1f) * depth);
                                // 再铺一层宽而浅的内阴影，让坑底整体往下沉
                                basinSoft = MathF.Max(basinSoft,
                                    Math.Clamp(1f - edge / 42f, 0f, 1f) * depth);
                            }
                            else if (drop > 3.5f)
                            {
                                // 高出一截的格边是台阶上沿，让被阳光照亮的一圈棱线露出来，
                                // 凹陷处因此多了一圈高光，深度才看得出来。
                                lipLight = MathF.Max(lipLight,
                                    Math.Clamp(1f - edge / 7f, 0f, 1f) * 0.55f);
                            }
                        }

                        if (neighborIsWater && !terrainIsWater)
                        {
                            waterEdge = MathF.Min(waterEdge, MathF.Max(0f, edge));
                            continue;
                        }

                        if (!neighborIsWater && terrainIsWater)
                        {
                            landEdge = MathF.Min(landEdge, MathF.Max(0f, edge));
                            continue;
                        }

                        if (neighborIsWater)
                            continue;

                        // 陆陆交界：柔性混合两种地皮，但把过渡带收窄，边界更利落
                        var weight = 0.65f * Math.Clamp(1f - edge / 16f, 0f, 1f);
                        var (nr, ng, nb) = SampleTerrain(textures, neighbor.Terrain, flatX, flatY,
                            depths[next.Col, next.Row]);
                        colorR = colorR + (nr - colorR) * weight;
                        colorG = colorG + (ng - colorG) * weight;
                        colorB = colorB + (nb - colorB) * weight;

                        if (terrain == ConquestTerrain.Mountain)
                            rockRim = MathF.Max(rockRim, weight);
                    }
                }

                // 沙滩：从水线往内陆由湿沙渐变到干沙，宽度只占近岸一小条
                if (IsBeachLand(terrain) && waterEdge < float.MaxValue)
                {
                    var beach = Math.Clamp(1f - waterEdge / 30f, 0f, 1f);
                    var strength = MathF.Pow(beach, 1.6f) * 1.3f;
                    colorR = colorR + (0.88f - colorR) * strength;
                    colorG = colorG + (0.79f - colorG) * strength;
                    colorB = colorB + (0.57f - colorB) * strength;

                    var wet = Math.Clamp(1f - waterEdge / 9f, 0f, 1f) * 0.6f;
                    colorR = colorR + (0.58f - colorR) * wet;
                    colorG = colorG + (0.52f - colorG) * wet;
                    colorB = colorB + (0.39f - colorB) * wet;
                }

                // 浅滩：近岸海水泛翡翠绿，越靠近岸越亮，向外过渡回深海蓝
                if ((terrain == ConquestTerrain.Water || terrain == ConquestTerrain.Bridge) &&
                    landEdge < float.MaxValue)
                {
                    var shallow = MathF.Pow(Math.Clamp(1f - landEdge / 24f, 0f, 1f), 1.5f) * 0.6f;
                    colorR = colorR + (0.28f - colorR) * shallow;
                    colorG = colorG + (0.62f - colorG) * shallow;
                    colorB = colorB + (0.60f - colorB) * shallow;

                    // 浪花：贴着水线的一圈碎白，用扰动值打散成断续浪带
                    var foam = Math.Clamp(1f - MathF.Abs(landEdge - 2.5f) / 4.5f, 0f, 1f)
                               * (0.2f + 0.7f * fleck);
                    colorR = colorR + (0.93f - colorR) * foam;
                    colorG = colorG + (0.97f - colorG) * foam;
                    colorB = colorB + (0.95f - colorB) * foam;
                }

                // 山体边缘压暗，让岩壁看起来有高度
                if (rockRim > 0f)
                {
                    var rockShade = 1f - rockRim * 0.22f;
                    colorR *= rockShade;
                    colorG *= rockShade;
                    colorB *= rockShade;
                }

                // 陡坡露岩：坡度足够陡时把地皮掺成岩石，
                // 丘陵和林地的坡面不再只是被压暗的草地，读起来是真土真石。
                var slope = MathF.Sqrt(gradientX * gradientX + gradientY * gradientY);
                if (terrain is ConquestTerrain.Hill or ConquestTerrain.Forest or ConquestTerrain.Plain
                    && slope > 0.30f)
                {
                    var rocky = Math.Clamp((slope - 0.30f) * 0.9f, 0f, 0.55f);
                    var (rockR, rockG, rockB) = SampleTerrain(textures, ConquestTerrain.Mountain,
                        flatX * 1.2f + 19f, flatY * 1.2f - 7f, 0f);
                    colorR += (rockR - colorR) * rocky;
                    colorG += (rockG - colorG) * rocky;
                    colorB += (rockB - colorB) * rocky;
                }

                // 山脊顶部提亮成裸露的岩脊，让山峰从岩壁里立起来
                if (terrain == ConquestTerrain.Mountain && mountainRelief > 0.5f)
                {
                    var crest = Math.Clamp((mountainRelief - 0.5f) / 0.5f, 0f, 1f) * 0.35f;
                    colorR = colorR + (0.70f - colorR) * crest;
                    colorG = colorG + (0.69f - colorG) * crest;
                    colorB = colorB + (0.66f - colorB) * crest;
                }

                // 用高度场梯度还原表面法线，再做 Lambert 漫反射 + 高光。
                // 比原来的线性明暗更接近真实受光，岩壁、丘陵与沙丘的体积感更强。
                var normalX = -gradientX;
                var normalY = -gradientY;
                var invNormalLength = 1f / MathF.Sqrt(normalX * normalX + normalY * normalY + 1f);
                normalX *= invNormalLength;
                normalY *= invNormalLength;
                var normalZ = invNormalLength;

                // 光源方向与 SunX/SunY 同向，仰角约 55°；平地法线竖直时亮度约为 1。
                const float lightZ = 0.65f;
                var lightLength = MathF.Sqrt(SunX * SunX + SunY * SunY + lightZ * lightZ);
                var lightX = SunX / lightLength;
                var lightY = SunY / lightLength;
                var lightDirectionZ = lightZ / lightLength;

                var diffuse = Math.Clamp(
                    normalX * lightX + normalY * lightY + normalZ * lightDirectionZ, 0f, 1f);
                var light = Math.Clamp(0.55f + diffuse * 0.80f, 0.60f, 1.35f);

                // 高光：视线取正上方，半程向量与法线夹角越小越亮。
                // 岩石、水面和湿地反光明显，草地几乎不反光。
                var halfX = lightX;
                var halfY = lightY;
                var halfZ = lightDirectionZ + 1f;
                var halfLength = MathF.Sqrt(halfX * halfX + halfY * halfY + halfZ * halfZ);
                var specularDot = Math.Clamp(
                    (normalX * halfX + normalY * halfY + normalZ * halfZ) / halfLength, 0f, 1f);
                var specularStrength = terrain switch
                {
                    ConquestTerrain.Water or ConquestTerrain.Bridge => 0.22f,
                    ConquestTerrain.Mountain or ConquestTerrain.Hill => 0.10f,
                    ConquestTerrain.Mud or ConquestTerrain.Swamp => 0.08f,
                    ConquestTerrain.Desert => 0.04f,
                    _ => 0.03f,
                };
                var specular = MathF.Pow(specularDot, 26f) * specularStrength;

                // 曲率：比四周高就是凸起（山脊、丘陵顶），比四周低就是凹陷（沙坑、沼泽）
                var averageAround = (hx0 + hx1 + hy0 + hy1) * 0.25f;
                var curvature = heightHere - averageAround;
                // 低洼地形对曲率更敏感，坑底和沙窝的明暗才拉得开
                var relief = Math.Clamp(curvature * (lowland ? 0.11f : 0.045f),
                    lowland ? -0.34f : -0.24f, 0.20f);

                // 朝阳光方向找更高的地形：找到就压暗，形成山体和丘陵的投影
                var shadow = 0f;
                for (var step = 1; step <= 3; step++)
                {
                    var distance = step * 13f;
                    var blocker = HeightAt(game, flatX + SunX * distance, flatY + SunY * distance,
                        radius, hexWidth, rowStep);
                    var difference = blocker - heightHere;
                    if (difference <= 6f)
                        continue;

                    shadow = MathF.Max(shadow, Math.Clamp((difference - 6f) / 22f, 0f, 1f) * 0.92f);
                }

                // 地皮边缘的斜面：朝阳一侧提亮、背光一侧压暗，最外一像素压一道缝，
                // 每格因此像一块有厚度的实体地块。内侧再铺一圈很轻的环境光遮蔽。
                var bevel = 1f;
                if (edgeDistance < 18f)
                {
                    var lip = Math.Clamp(1f - edgeDistance / 5f, 0f, 1f);
                    bevel *= 1f + lip * edgeFacing * 0.12f * Style.BevelScale;
                    var occlusion = Math.Clamp(1f - edgeDistance / 18f, 0f, 1f);
                    bevel *= 1f - occlusion * 0.10f * Style.BevelScale;
                    if (edgeDistance < 1.3f)
                        bevel *= 1f - 0.20f * MathF.Min(1f, Style.BevelScale);
                }

                var shade = light * (1f + relief) * (1f - shadow * 0.7f);
                shade *= (1f - cliffShade * 0.42f) * (1f - basinShade * 0.40f);
                shade *= (1f - basinSoft * 0.16f) * (1f + lipLight * 0.22f);
                shade *= bevel;

                // 色彩分级：提饱和、加对比、亮部偏暖暗部偏冷。
                // 高光先叠加进来，再统一分级，亮斑会呈现阳光下的暖白。
                (colorR, colorG, colorB) = GradeColor(
                    colorR * shade + specular,
                    colorG * shade + specular * 0.97f,
                    colorB * shade + specular * 0.92f);

                // 沙粒感：像素级细颗粒 + 两层风纹，贴近看是沙砾，远看是起伏的沙面
                if (terrain == ConquestTerrain.Desert)
                {
                    var grain = (Hash01(px * 92837111 ^ py * 689287499) - 0.5f) * 0.14f;
                    var ripple = MathF.Sin(flatX * 0.62f + flatY * 0.31f) * 0.025f
                               + MathF.Sin(flatX * 0.21f - flatY * 0.47f) * 0.018f;
                    var sand = 1f + grain + ripple;
                    colorR *= sand;
                    colorG *= sand;
                    colorB *= sand;
                }
                else if (terrain is not (ConquestTerrain.Water or ConquestTerrain.Bridge))
                {
                    // 其他陆地的微观颗粒：草叶、土块与碎屑在近距离下不至于完全平滑
                    var micro = (Hash01(px * 374761393 ^ py * 668265263) - 0.5f) * 0.045f;
                    colorR *= 1f + micro;
                    colorG *= 1f + micro;
                    colorB *= 1f + micro;
                }

                // 每格做一点亮度/冷暖扰动，避免整片地皮像同一张壁纸
                var hash = Hash01(col * 73856093 ^ row * 19349663);
                var variation = 0.985f + hash * 0.03f;
                var warm = (Hash01(col * 19349663 ^ row * 83492791) - 0.5f) * 0.02f;
                colorR *= variation * (1f + warm);
                colorG *= variation;
                colorB *= variation * (1f - warm);

                // 大尺度色区：连成几格的一片整体略偏暖或偏冷，
                // 像文明六里自然过渡的地貌，而不是每格各贴一张壁纸。
                var region = ValueNoise(flatX * 0.011f + 311f, flatY * 0.011f + 97f) - 0.5f;
                colorR *= 1f + region * 0.10f;
                colorG *= 1f + region * 0.04f;
                colorB *= 1f - region * 0.06f;

                var index = (py * width + px) * 4;
                pixels[index] = ToByte(colorR);
                pixels[index + 1] = ToByte(colorG);
                pixels[index + 2] = ToByte(colorB);
                pixels[index + 3] = 255;
                inside[py * width + px] = true;
            }
        }

        ApplyDropShadow(pixels, inside, width, height);

        return new ConquestMapArt
        {
            Texture = Texture.FromPixels(width, height, pixels),
            Left = left,
            Top = top,
        };
    }

    /// <summary>
    /// 色彩分级：提饱和、加对比、亮部偏暖暗部偏冷，把照片的灰绿色调
    /// 压成文明六那种干净、浓郁、统一的手绘色。
    /// </summary>
    private static (float R, float G, float B) GradeColor(float r, float g, float b)
    {
        var luminance = r * 0.299f + g * 0.587f + b * 0.114f;

        // 以亮度为轴向外拉开饱和度：草地更翠、海水更蓝、沙地更暖
        r = luminance + (r - luminance) * Style.Vibrance;
        g = luminance + (g - luminance) * Style.Vibrance;
        b = luminance + (b - luminance) * Style.Vibrance;

        // 围绕中灰压对比，去掉照片发灰的感觉
        r = SCurve(r, Style.Contrast);
        g = SCurve(g, Style.Contrast);
        b = SCurve(b, Style.Contrast);

        // 阳光的暖色倾向：亮部加金，暗部补一点冷蓝
        var warmth = Math.Clamp((luminance - 0.45f) * 0.55f, -0.045f, 0.075f) * Style.Warmth;
        r += warmth;
        g += warmth * 0.55f;
        b -= warmth * 0.5f;

        r *= Style.Brightness;
        g *= Style.Brightness;
        b *= Style.Brightness;

        // 卡通档做轻微色阶量化，压出平涂色块
        if (Style.PosterizeLevels > 1)
        {
            r = Posterize(r, Style.PosterizeLevels);
            g = Posterize(g, Style.PosterizeLevels);
            b = Posterize(b, Style.PosterizeLevels);
        }

        return (Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f));
    }

    private static float SCurve(float value, float strength)
    {
        var t = Math.Clamp(value, 0f, 1f);
        return Math.Clamp(0.5f + (t - 0.5f) * strength, 0f, 1f);
    }

    private static float Posterize(float value, int levels)
    {
        var steps = levels - 1;
        return MathF.Round(Math.Clamp(value, 0f, 1f) * steps) / steps;
    }

    /// <summary>陆地（不含海洋、桥梁）会铺沙滩。</summary>
    private static bool IsBeachLand(ConquestTerrain terrain)
        => terrain != ConquestTerrain.Water && terrain != ConquestTerrain.Bridge;

    private static float HeightAt(ConquestGame game, float flatX, float flatY, float radius,
        float hexWidth, float rowStep)
    {
        if (!TryGetCell(flatX, flatY, radius, hexWidth, rowStep, out var col, out var row))
            return -10f;

        var cell = game.Cell(col, row);
        var relief = cell.Terrain == ConquestTerrain.Mountain
            ? MountainRelief(flatX, flatY) * 34f - 10f
            : BumpHeight(flatX, flatY) * BumpAmplitude(cell.Terrain);
        return cell.Elevation + relief;
    }

    private static float BumpAmplitude(ConquestTerrain terrain) => terrain switch
    {
        ConquestTerrain.Mountain => 12f,
        ConquestTerrain.Hill => 9f,
        ConquestTerrain.Desert => 5f,
        ConquestTerrain.Forest => 4f,
        ConquestTerrain.Plain => 3f,
        ConquestTerrain.Mud => 1.8f,
        ConquestTerrain.Swamp => 1.2f,
        ConquestTerrain.City => 1f,
        ConquestTerrain.Bridge => 0.15f,
        _ => 0.3f,
    };

    /// <summary>三层平滑值噪声：大起伏、土包、细碎凹凸，模拟自然地面的多尺度起伏。</summary>
    private static float BumpHeight(float flatX, float flatY)
    {
        var large = (ValueNoise(flatX * 0.055f + 13.7f, flatY * 0.055f + 7.1f) - 0.5f) * 2f;
        var small = (ValueNoise(flatX * 0.16f + 41.2f, flatY * 0.16f + 19.4f) - 0.5f) * 0.8f;
        var fine = (ValueNoise(flatX * 0.55f + 77.7f, flatY * 0.55f + 33.1f) - 0.5f) * 0.45f;
        return large + small + fine;
    }

    /// <summary>山脊噪声：把平滑噪声折成尖脊，四层叠加出山峰、山脊、岩壁褶皱与碎石坡。</summary>
    private static float MountainRelief(float flatX, float flatY)
    {
        var broad = RidgedNoise(flatX * 0.030f + 91.7f, flatY * 0.030f + 17.3f);
        var medium = RidgedNoise(flatX * 0.072f + 23.9f, flatY * 0.072f + 61.1f);
        var fine = RidgedNoise(flatX * 0.17f + 7.3f, flatY * 0.17f + 44.9f);
        var micro = RidgedNoise(flatX * 0.42f + 55.1f, flatY * 0.42f + 12.9f);
        return broad * 0.60f + medium * 0.26f + fine * 0.09f + micro * 0.05f;
    }

    private static float RidgedNoise(float x, float y)
        => 1f - MathF.Abs(ValueNoise(x, y) * 2f - 1f);

    private static float ValueNoise(float x, float y)
    {
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        var sx = fx * fx * (3f - 2f * fx);
        var sy = fy * fy * (3f - 2f * fy);

        var n00 = Hash01(x0 * 374761393 + y0 * 668265263);
        var n10 = Hash01((x0 + 1) * 374761393 + y0 * 668265263);
        var n01 = Hash01(x0 * 374761393 + (y0 + 1) * 668265263);
        var n11 = Hash01((x0 + 1) * 374761393 + (y0 + 1) * 668265263);

        var top = n00 + (n10 - n00) * sx;
        var bottom = n01 + (n11 - n01) * sx;
        return top + (bottom - top) * sy;
    }

    /// <summary>棋盘边缘一圈压暗，像沙盘底座的厚度。</summary>
    private static void ApplyEdgeShading(byte[] pixels, bool[] inside, int width, int height)
    {
        var distance = DistanceToOutside(inside, width, height);
        const float rim = 11f;

        for (var i = 0; i < distance.Length; i++)
        {
            if (!inside[i] || distance[i] >= rim)
                continue;

            var factor = 0.78f + 0.22f * (distance[i] / rim);
            var index = i * 4;
            pixels[index] = ToByte(pixels[index] / 255f * factor);
            pixels[index + 1] = ToByte(pixels[index + 1] / 255f * factor);
            pixels[index + 2] = ToByte(pixels[index + 2] / 255f * factor);
        }
    }

    /// <summary>把棋盘轮廓往右下偏移再模糊，烘焙成落在背景上的投影。</summary>
    private static void ApplyDropShadow(byte[] pixels, bool[] inside, int width, int height)
    {
        const int offsetX = 7;
        const int offsetY = 12;
        const int blurRadius = 9;

        var mask = new float[width * height];
        for (var y = 0; y < height; y++)
        {
            var sourceY = y - offsetY;
            if (sourceY < 0)
                continue;

            for (var x = 0; x < width; x++)
            {
                var sourceX = x - offsetX;
                if (sourceX < 0 || !inside[sourceY * width + sourceX])
                    continue;

                mask[y * width + x] = 1f;
            }
        }

        BoxBlur(mask, width, height, blurRadius);

        for (var i = 0; i < mask.Length; i++)
        {
            if (inside[i] || mask[i] <= 0.004f)
                continue;

            var index = i * 4;
            pixels[index] = 4;
            pixels[index + 1] = 8;
            pixels[index + 2] = 6;
            pixels[index + 3] = ToByte(mask[i] * 0.62f);
        }
    }

    private static void BoxBlur(float[] values, int width, int height, int radius)
    {
        var temp = new float[values.Length];
        var window = radius * 2 + 1;

        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            var sum = 0f;
            for (var x = -radius; x <= radius; x++)
                sum += values[row + Math.Clamp(x, 0, width - 1)];

            for (var x = 0; x < width; x++)
            {
                temp[row + x] = sum / window;
                sum -= values[row + Math.Clamp(x - radius, 0, width - 1)];
                sum += values[row + Math.Clamp(x + radius + 1, 0, width - 1)];
            }
        }

        for (var x = 0; x < width; x++)
        {
            var sum = 0f;
            for (var y = -radius; y <= radius; y++)
                sum += temp[Math.Clamp(y, 0, height - 1) * width + x];

            for (var y = 0; y < height; y++)
            {
                values[y * width + x] = sum / window;
                sum -= temp[Math.Clamp(y - radius, 0, height - 1) * width + x];
                sum += temp[Math.Clamp(y + radius + 1, 0, height - 1) * width + x];
            }
        }
    }

    /// <summary>两遍 chamfer 距离变换，求出每个棋盘内像素到边缘的距离。</summary>
    private static float[] DistanceToOutside(bool[] inside, int width, int height)
    {
        const float infinity = 1e6f;
        const float diagonal = 1.41421356f;
        var distance = new float[width * height];

        for (var i = 0; i < distance.Length; i++)
            distance[i] = inside[i] ? infinity : 0f;

        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var index = row + x;
                if (!inside[index])
                    continue;

                var best = distance[index];
                if (x > 0)
                    best = MathF.Min(best, distance[index - 1] + 1f);
                if (y > 0)
                {
                    best = MathF.Min(best, distance[index - width] + 1f);
                    if (x > 0)
                        best = MathF.Min(best, distance[index - width - 1] + diagonal);
                    if (x < width - 1)
                        best = MathF.Min(best, distance[index - width + 1] + diagonal);
                }

                distance[index] = best;
            }
        }

        for (var y = height - 1; y >= 0; y--)
        {
            var row = y * width;
            for (var x = width - 1; x >= 0; x--)
            {
                var index = row + x;
                if (!inside[index])
                    continue;

                var best = distance[index];
                if (x < width - 1)
                    best = MathF.Min(best, distance[index + 1] + 1f);
                if (y < height - 1)
                {
                    best = MathF.Min(best, distance[index + width] + 1f);
                    if (x < width - 1)
                        best = MathF.Min(best, distance[index + width + 1] + diagonal);
                    if (x > 0)
                        best = MathF.Min(best, distance[index + width - 1] + diagonal);
                }

                distance[index] = best;
            }
        }

        return distance;
    }

    private static (int Left, int Top, int Width, int Height) ComputeCanvas(float isoScale,
        float offsetX, float offsetY, float hexWidth, float rowStep)
    {
        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minY = float.MaxValue;
        var maxY = float.MinValue;

        for (var row = 0; row < ConquestGame.Rows; row++)
        {
            for (var col = 0; col < ConquestGame.Columns; col++)
            {
                var (flatX, flatY) = FlatCenter(col, row, hexWidth, rowStep);
                foreach (var (offsetFlatX, offsetFlatY) in FlatHexOffsets)
                {
                    var px = flatX + offsetFlatX - (flatY + offsetFlatY);
                    var py = (flatX + offsetFlatX + flatY + offsetFlatY) * 0.5f;
                    var screenX = px * isoScale + offsetX;
                    var screenY = py * isoScale + offsetY;
                    minX = MathF.Min(minX, screenX);
                    maxX = MathF.Max(maxX, screenX);
                    minY = MathF.Min(minY, screenY);
                    maxY = MathF.Max(maxY, screenY);
                }
            }
        }

        var left = (int)MathF.Floor(minX) - Margin;
        var top = (int)MathF.Floor(minY) - Margin;
        var right = (int)MathF.Ceiling(maxX) + Margin;
        var bottom = (int)MathF.Ceiling(maxY) + Margin;
        return (left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    private static bool TryGetCell(float flatX, float flatY, float radius, float hexWidth,
        float rowStep, out int col, out int row)
    {
        var q = (MathF.Sqrt(3f) / 3f * flatX - flatY / 3f) / radius;
        var r = 2f * flatY / (3f * radius);
        var s = -q - r;

        var rq = MathF.Round(q);
        var rr = MathF.Round(r);
        var rs = MathF.Round(s);

        var dq = MathF.Abs(rq - q);
        var dr = MathF.Abs(rr - r);
        var ds = MathF.Abs(rs - s);

        if (dq > dr && dq > ds)
            rq = -rr - rs;
        else if (dr > ds)
            rr = -rq - rs;

        row = (int)rr;
        col = (int)rq + (row - (row & 1)) / 2;
        return ConquestGame.InBounds(col, row);
    }

    private static (float X, float Y) FlatCenter(int col, int row, float hexWidth, float rowStep)
        => (hexWidth * (col + ((row & 1) == 0 ? 0f : 0.5f)), rowStep * row);

    private static (float R, float G, float B) SampleTerrain(TerrainTexture[] textures,
        ConquestTerrain terrain, float flatX, float flatY, float waterDepth)
    {
        if (terrain == ConquestTerrain.Bridge)
            terrain = ConquestTerrain.Water;

        var texture = textures[(int)terrain];
        var (r, g, b) = texture.Sample(flatX, flatY);

        if (terrain == ConquestTerrain.Water)
        {
            // 浅海是明亮的翡翠青，深海是沉下去的藏蓝；用连续深度插值，
            // 贴图保留一半细节，其余交给统一的色带。
            var depth = Math.Clamp((waterDepth - 1f) / 4f, 0f, 1f);
            var targetR = Lerp(0.20f, 0.020f, depth);
            var targetG = Lerp(0.62f, 0.12f, depth);
            var targetB = Lerp(0.62f, 0.30f, depth);

            r = r * 0.48f + targetR * 0.52f;
            g = g * 0.48f + targetG * 0.52f;
            b = b * 0.48f + targetB * 0.52f;

            // 海面的大尺度笔触：两道低频明暗带，远看是平缓的水色起伏
            var band = MathF.Sin(flatX * 0.045f + flatY * 0.021f) * 0.5f
                     + MathF.Sin(flatX * 0.019f - flatY * 0.037f) * 0.5f;
            var bandShade = 1f + band * 0.05f;
            r *= bandShade;
            g *= bandShade;
            b *= bandShade;
        }

        return (Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f));
    }

    private static float Lerp(float from, float to, float t) => from + (to - from) * t;

    /// <summary>把当前水格的离岸深度按到相邻水格的距离做柔性插值，得到连续的浅深渐变。</summary>
    private static float SmoothWaterDepth(ConquestGame game, int[,] depths, int col, int row,
        float flatX, float flatY, float radius, float hexWidth, float rowStep)
    {
        var depth = (float)depths[col, row];
        var (centerX, centerY) = FlatCenter(col, row, hexWidth, rowStep);
        var offsetX = flatX - centerX;
        var offsetY = flatY - centerY;
        var apothem = radius * 0.8660254f;

        foreach (var next in game.Neighbors(col, row))
        {
            var nextDepth = depths[next.Col, next.Row];
            if (nextDepth <= 0)
                continue;

            var (nx, ny) = FlatCenter(next.Col, next.Row, hexWidth, rowStep);
            var dirX = nx - centerX;
            var dirY = ny - centerY;
            var length = MathF.Sqrt(dirX * dirX + dirY * dirY);
            if (length < 0.001f)
                continue;

            var edge = apothem - (offsetX * dirX + offsetY * dirY) / length;
            if (edge >= 22f)
                continue;

            depth += (nextDepth - depth) * Math.Clamp(1f - edge / 22f, 0f, 1f) * 0.45f;
        }

        return depth;
    }

    private static int[,] BuildWaterDepth(ConquestGame game)
    {
        var depth = new int[ConquestGame.Columns, ConquestGame.Rows];
        var queue = new Queue<(int Col, int Row)>();

        for (var col = 0; col < ConquestGame.Columns; col++)
        {
            for (var row = 0; row < ConquestGame.Rows; row++)
            {
                var terrain = game.Cell(col, row).Terrain;
                if (terrain == ConquestTerrain.Water || terrain == ConquestTerrain.Bridge)
                {
                    depth[col, row] = -1;
                }
                else
                {
                    depth[col, row] = 0;
                    queue.Enqueue((col, row));
                }
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var next in game.Neighbors(current.Col, current.Row))
            {
                if (depth[next.Col, next.Row] >= 0)
                    continue;

                depth[next.Col, next.Row] = depth[current.Col, current.Row] + 1;
                queue.Enqueue((next.Col, next.Row));
            }
        }

        return depth;
    }

    private static float Hash01(int value)
    {
        unchecked
        {
            var x = (uint)value;
            x ^= x >> 16;
            x *= 0x7feb352d;
            x ^= x >> 15;
            x *= 0x846ca68b;
            x ^= x >> 16;
            return (x & 0xFFFFFF) / 16777216f;
        }
    }

    private static TerrainTexture[] LoadTextures()
    {
        return new[]
        {
            Load("grass", 1.05f, 0f, 0f, 0.50f, 0.74f, 0.32f),            // Plain
            Load("forest", 1.15f, 137f, 89f, 0.28f, 0.46f, 0.26f),       // Forest
            Load("grass", 0.92f, 311f, 53f, 0.74f, 0.64f, 0.34f),        // Hill：偏干的草地
            Load("rock", 1.1f, 47f, 277f, 0.90f, 0.88f, 0.84f),          // Mountain
            Load("ocean", 1.35f, 0f, 0f, 0.30f, 0.66f, 0.74f),           // Water
            Load("swamp", 1.05f, 223f, 401f, 0.50f, 0.58f, 0.34f),       // Swamp
            Load("mud", 1.1f, 163f, 331f, 0.68f, 0.56f, 0.42f),          // Mud
            Load("city", 0.95f, 71f, 197f, 1f, 1f, 0.98f),               // City
            Load("desert", 0.95f, 0f, 0f, 1.00f, 0.88f, 0.64f),          // Desert
            Load("ocean", 1.2f, 100f, 50f, 0.30f, 0.62f, 0.70f),         // Bridge（桥面由场景另画）
        };
    }

    private static TerrainTexture Load(string name, float scale, float offsetX, float offsetY,
        float tintR, float tintG, float tintB)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Modes", "Terrain", name + ".dds");
            var image = Nex.Engine.Formats.Bc7Dds.Panel(path);
            return new TerrainTexture(image.Rgba, image.Width, image.Height, scale, offsetX, offsetY,
                tintR, tintG, tintB);
        }
        catch
        {
            return TerrainTexture.Fallback(tintR, tintG, tintB);
        }
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)(value * 255f + 0.5f), 0, 255);

    /// <summary>
    /// 一张地形照片的 CPU 像素副本。采样时用镜像平铺 + 双层不同尺度混采样，
    /// 既避免明显接缝，也削弱「同一张图反复平铺」的重复感。
    /// </summary>
    private sealed class TerrainTexture
    {
        private const float DetailScale = 0.37f;

        private readonly byte[]? _pixels;
        private readonly byte[]? _smoothPixels;
        private readonly int _width;
        private readonly int _height;
        private readonly float _scale;
        private readonly float _offsetX;
        private readonly float _offsetY;
        private readonly float _tintR;
        private readonly float _tintG;
        private readonly float _tintB;

        public TerrainTexture(byte[]? pixels, int width, int height, float scale, float offsetX,
            float offsetY, float tintR, float tintG, float tintB)
        {
            _pixels = pixels;
            // 预先生成一张轻模糊副本作为底色：照片的细碎噪点会显得脏，
            // 平滑后的底色更接近文明六那种干净的手绘地表。
            _smoothPixels = pixels is null ? null : BlurRgba(pixels, width, height, Style.BlurRadius);
            _width = width;
            _height = height;
            _scale = scale;
            _offsetX = offsetX;
            _offsetY = offsetY;
            _tintR = tintR;
            _tintG = tintG;
            _tintB = tintB;
        }

        public static TerrainTexture Fallback(float r, float g, float b)
            => new(null, 1, 1, 1f, 0f, 0f, r, g, b);

        public (float R, float G, float B) Sample(float flatX, float flatY)
        {
            if (_pixels is null)
                return (_tintR, _tintG, _tintB);

            var (r, g, b) = SampleAt(_smoothPixels!, flatX * _scale + _offsetX,
                flatY * _scale + _offsetY);
            var (dr, dg, db) = SampleAt(_pixels,
                flatX * _scale * DetailScale + _offsetX * 0.5f + 71f,
                flatY * _scale * DetailScale + _offsetY * 0.5f + 37f);

            r = r + (dr - r) * Style.DetailWeight;
            g = g + (dg - g) * Style.DetailWeight;
            b = b + (db - b) * Style.DetailWeight;

            return (Math.Clamp(r * _tintR, 0f, 1f),
                Math.Clamp(g * _tintG, 0f, 1f),
                Math.Clamp(b * _tintB, 0f, 1f));
        }

        private (float R, float G, float B) SampleAt(byte[] source, float u, float v)
        {
            var x0 = (int)MathF.Floor(u);
            var y0 = (int)MathF.Floor(v);
            var fx = u - x0;
            var fy = v - y0;

            var p00 = Pixel(source, Mirror(x0, _width), Mirror(y0, _height));
            var p10 = Pixel(source, Mirror(x0 + 1, _width), Mirror(y0, _height));
            var p01 = Pixel(source, Mirror(x0, _width), Mirror(y0 + 1, _height));
            var p11 = Pixel(source, Mirror(x0 + 1, _width), Mirror(y0 + 1, _height));

            var topR = p00.R + (p10.R - p00.R) * fx;
            var topG = p00.G + (p10.G - p00.G) * fx;
            var topB = p00.B + (p10.B - p00.B) * fx;
            var bottomR = p01.R + (p11.R - p01.R) * fx;
            var bottomG = p01.G + (p11.G - p01.G) * fx;
            var bottomB = p01.B + (p11.B - p01.B) * fx;

            return (topR + (bottomR - topR) * fy,
                topG + (bottomG - topG) * fy,
                topB + (bottomB - topB) * fy);
        }

        private (float R, float G, float B) Pixel(byte[] source, int x, int y)
        {
            var index = (y * _width + x) * 4;
            return (source[index] / 255f, source[index + 1] / 255f, source[index + 2] / 255f);
        }

        /// <summary>可分离盒式模糊，边缘按夹取处理；只用于把照片底噪磨平。</summary>
        private static byte[] BlurRgba(byte[] source, int width, int height, int radius)
        {
            var temp = new byte[source.Length];
            var result = new byte[source.Length];
            var window = radius * 2 + 1;

            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var channel = 0; channel < 4; channel++)
                {
                    var sum = 0;
                    for (var x = -radius; x <= radius; x++)
                        sum += source[(row + Math.Clamp(x, 0, width - 1)) * 4 + channel];

                    for (var x = 0; x < width; x++)
                    {
                        temp[(row + x) * 4 + channel] = (byte)(sum / window);
                        sum -= source[(row + Math.Clamp(x - radius, 0, width - 1)) * 4 + channel];
                        sum += source[(row + Math.Clamp(x + radius + 1, 0, width - 1)) * 4 + channel];
                    }
                }
            }

            for (var x = 0; x < width; x++)
            {
                for (var channel = 0; channel < 4; channel++)
                {
                    var sum = 0;
                    for (var y = -radius; y <= radius; y++)
                        sum += temp[(Math.Clamp(y, 0, height - 1) * width + x) * 4 + channel];

                    for (var y = 0; y < height; y++)
                    {
                        result[(y * width + x) * 4 + channel] = (byte)(sum / window);
                        sum -= temp[(Math.Clamp(y - radius, 0, height - 1) * width + x) * 4 + channel];
                        sum += temp[(Math.Clamp(y + radius + 1, 0, height - 1) * width + x) * 4 + channel];
                    }
                }
            }

            return result;
        }

        private static int Mirror(int value, int size)
        {
            var period = size * 2;
            var wrapped = value % period;
            if (wrapped < 0)
                wrapped += period;

            return wrapped <= size ? Math.Min(wrapped, size - 1) : Math.Min(period - wrapped, size - 1);
        }
    }
}
