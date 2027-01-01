using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Engine.Formats;

namespace Nex.Engine;

/// <summary>
/// 把一个 glTF/GLB 场景烘焙成等距精灵。
///
/// 与体素使用同一组 2:1 正交相机轴。
///   横向 screenX = (x - y) · scale
///   纵向 screenY = (x + y) · 0.5 · scale − z · VoxelSprite.VerticalScale · scale
///   光照按 SceneLight 的直射 + 高光公式逐点算，再换算成亮度系数。
/// 区别只在光栅化方式：体素是逐格画方块，这里是把三角形填进 z-buffer，
/// 并用 2× 超采样把边缘磨平，所以导入的模型不会出现明显的锯齿。
///
/// 模型会按整体 XY 包围盒缩放到 targetCells 格，中心落在原点、最低点贴地，
/// 这样车体、炮塔、炮管三块部件共用同一个变换，转到炮塔时才不会错位。
/// </summary>
public sealed partial class MeshModel
{
    /// <summary>原始方向帧每轴的基础采样数，拾取与显示共用这一投影基准。</summary>
    private const int Supersample = 2;

    /// <summary>画布四周留的空白（超采样像素），避免贴边被裁掉。</summary>
    private const int Padding = 2;

    /// <summary>等距投影的纵向压缩比，和体素烘焙保持一致。</summary>
    private const float Rise = 0.5f;
    private const float Up = VoxelSprite.VerticalScale;
    private const float EyeZ = 1f / Up;
    internal static readonly Vector3 ViewDirection = Vector3.Normalize(new Vector3(1f, 1f, EyeZ));

    // 先转到地图方向，再按 VXL 相机投影。深度轴同时垂直于两个屏幕轴。
    internal static Vector3 ToView(float x, float y, float z)
        => new(x - y, (x + y) * Rise - z * Up, x + y + z * EyeZ);

    // 三角形内插的屏幕坐标和深度都已去掉画布偏移与像素缩放。
    internal static Vector3 FromView(float sx, float sy, float depth)
    {
        float z = (depth - 2f * sy) / (2f * Up + EyeZ);
        float mid = sy + Up * z;
        return new Vector3(mid + sx * .5f, mid - sx * .5f, z);
    }

    private readonly IReadOnlyList<MeshPart> _parts;
    private readonly float _centerX;
    private readonly float _centerY;
    private readonly float _groundZ;
    private readonly float _extentXy;
    private readonly float _targetCells;

    /// <summary>模型中心与贴地高度一次性算好，之后所有朝向、所有部件都共用。</summary>
    /// <param name="parts">参与烘焙的网格部件。</param>
    /// <param name="targetCells">整体在屏幕上的目标格数。</param>
    /// <param name="bounds">
    /// 可选的固定包围盒。逐帧动画必须传它：每帧的包围盒都会变，
    /// 如果每帧各自归一化，模型就会在格子里前后伸缩、像在呼吸一样抖。
    /// </param>
    public MeshModel(IReadOnlyList<MeshPart> parts, float targetCells = 1f, MeshBounds? bounds = null)
    {
        _parts = parts;
        _targetCells = MathF.Max(0.05f, targetCells);

        var fixedBounds = bounds ?? MeshBounds.FromParts(parts);
        _centerX = fixedBounds.CenterX;
        _centerY = fixedBounds.CenterY;
        _groundZ = fixedBounds.GroundZ;
        _extentXy = MathF.Max(.0001f, fixedBounds.ExtentXy);
    }

    /// <summary>默认 0 沿用旧顶点光照。配置开启后只在方向帧生成时采样切线法线。</summary>
    public float NormalStrength { get; init; }
    public bool DetailTexture { get; init; }
    /// <summary>增强显示帧每轴采样数。1 复用原始缓冲，2 独立生成抗锯齿显示帧。</summary>
    public int DetailSamples { get; init; } = 1;
    public int BakeWorkers { get; init; } = 1;
    public MeshShading Shading { get; init; }

    public IReadOnlyList<MeshPart> Parts => _parts;

    /// <summary>烘焙全部朝向；brightness &lt; 1 时直接得到残骸用的暗色版本。</summary>
    public VoxelSprite[] Bake(Predicate<MeshPart> include, float cellWidth, int directions, float brightness = 1f)
    {
        var sprites = new VoxelSprite[Math.Max(1, directions)];
        if (DetailTexture && brightness == 1f)
        {
            // 与 VoxelSprite.BakeInto 一致，设备上传只能在调用线程上按朝向顺序做。
            var frames = RenderDetailDirections(include, cellWidth, sprites.Length);
            for (int i = 0; i < sprites.Length; i++)
            {
                sprites[i] = ToSprite(frames[i], brightness);
                sprites[i].MeshShift = Placement.Screen(MathF.Tau * i / frames.Length, cellWidth);
            }
        }
        else
        {
            for (int i = 0; i < sprites.Length; i++)
            {
                var angle = MathF.PI * 2f * i / sprites.Length;
                sprites[i] = BakeFacing(include, angle, cellWidth, brightness);
            }
        }
        return sprites;
    }

    private static VoxelSprite ToSprite((VoxelRaster Frame, VoxelRaster Detail) pair, float brightness = 1f)
    {
        var sprite = VoxelSprite.FromRaster(pair.Frame, brightness);
        sprite.MeshShift = Vector2.Zero;
        var image = pair.Detail;
        if (image.Width > 0)
            sprite.Detail = Texture.FromLinearPixels(image.Width, image.Height, image.Pixels);
        return sprite;
    }

    public int DirectionWorkers => Math.Min(Environment.ProcessorCount, Math.Clamp(BakeWorkers, 1, 16));

    /// <summary>只读部件和材质，每个方向独占投影、深度及像素数组。并行时筛选器也应为纯函数。</summary>
    public (VoxelRaster Frame, VoxelRaster Detail)[] RenderDetailDirections(
        Predicate<MeshPart> include, float cellWidth, int directions)
    {
        var frames = new (VoxelRaster Frame, VoxelRaster Detail)[Math.Max(1, directions)];
        void Draw(int i)
        {
            var angle = MathF.PI * 2f * i / frames.Length;
            var frame = RenderWithDetail(include, angle, cellWidth, out var detail);
            frames[i] = (frame, detail);
        }

        ForDirections(frames.Length, Draw);
        return frames;
    }

    private void ForDirections(int count, Action<int> draw)
    {
        var workers = Math.Min(count, DirectionWorkers);
        if (workers == 1)
        {
            for (int i = 0; i < count; i++) draw(i);
        }
        else
        {
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = workers }, draw);
        }
    }

    /// <summary>只做 CPU 光栅化，不创建纹理：便于单测和离线核对像素。</summary>
    public VoxelRaster Render(Predicate<MeshPart> include, float angle, float cellWidth)
    {
        var scale = cellWidth * _targetCells / _extentXy * Supersample;
        return Rasterize(include, angle, scale, false, false, out _);
    }

    /// <summary>复用 2× 采样结果作为可选显示贴图。返回值仍是原尺寸的拾取、锚点和阴影基准。</summary>
    public VoxelRaster RenderWithDetail(Predicate<MeshPart> include, float angle, float cellWidth, out VoxelRaster detail)
    {
        var scale = cellWidth * _targetCells / _extentXy * Supersample;
        return Rasterize(include, angle, scale, false, true, out detail);
    }

    /// <summary>复用车身三角形、等距投影与超采样。只取覆盖，不烘焙贴图、法线和颜色。</summary>
    public VoxelRaster RenderFootprint(Predicate<MeshPart> include, float angle, float cellWidth)
    {
        var scale = cellWidth * _targetCells / _extentXy * Supersample;
        return Rasterize(include, angle, scale, true, false, out _);
    }

    /// <summary>被选中部件在地图 XY 上的尺寸（格），用于登记占地碰撞盒。</summary>
    public (float Length, float Width) FootprintCells(Predicate<MeshPart> include)
    {
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;

        foreach (var part in _parts)
        {
            if (!include(part))
                continue;

            var positions = part.Positions;
            for (var i = 0; i + 2 < positions.Length; i += 3)
            {
                minX = MathF.Min(minX, positions[i]);
                maxX = MathF.Max(maxX, positions[i]);
                minY = MathF.Min(minY, positions[i + 1]);
                maxY = MathF.Max(maxY, positions[i + 1]);
            }
        }

        if (minX == float.MaxValue)
            return (_targetCells, _targetCells);

        var cellsPerUnit = _targetCells / _extentXy;
        return ((maxX - minX) * cellsPerUnit, (maxY - minY) * cellsPerUnit);
    }

    /// <summary>被选中部件在 +X（朝向 0）方向最远伸出多少格，用来登记炮口长度。</summary>
    public float MaxTipCells(Predicate<MeshPart> include)
    {
        var maxX = float.MinValue;
        foreach (var part in _parts)
        {
            if (!include(part))
                continue;

            var positions = part.Positions;
            for (var i = 0; i + 2 < positions.Length; i += 3)
                maxX = MathF.Max(maxX, positions[i]);
        }

        return maxX == float.MinValue ? 0f : maxX * _targetCells / _extentXy;
    }

    private VoxelRaster Rasterize(Predicate<MeshPart> include, float angle, float scale, bool ground,
        bool preserveDetail, out VoxelRaster detail)
    {
        detail = default;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);

        var (left, top, width, height) = Canvas(include, cos, sin, scale, ground);
        if (width == 0) return new VoxelRaster(1, 1, new byte[4], 0f, 0f);

        var sunlight = ground ? null : CastSurfaceShadow(include, cos, sin);
        var pixels = DrawParts(include, cos, sin, scale, left, top, width, height, ground, sunlight);
        var frame = Downsample(width, height, pixels, left, top);
        if (preserveDetail)
        {
            // Downsample 舍弃奇数尾行、尾列的透明留边。高分辨率画布必须与原帧精确同宽高比。
            int w = frame.Width * Supersample, h = frame.Height * Supersample;
            byte[] raw = pixels;
            if (DetailSamples == 2)
            {
                // 原拾取帧、边界和挂点必须保持不变。只为显示在同一投影范围内多取样。
                int sw = checked(w * Supersample), sh = checked(h * Supersample);
                var filtered = DrawParts(include, cos, sin, scale * Supersample,
                    left * Supersample, top * Supersample, sw, sh, false, sunlight);
                raw = Downsample(sw, sh, filtered, left * Supersample, top * Supersample).Pixels;
            }
            else if (w != width || h != height)
            {
                raw = new byte[w*h*4];
                for (int y=0; y<h; y++) Buffer.BlockCopy(pixels, y*width*4, raw, y*w*4, w*4);
            }
            ExtendEdgeColor(raw,w,h);
            detail = new VoxelRaster(w,h,raw,frame.AnchorX * Supersample,frame.AnchorY * Supersample);
        }
        return frame;
    }

    private (float Left, float Top, int Width, int Height) Canvas(Predicate<MeshPart> include,
        float cos, float sin, float scale, bool ground, Predicate<MeshPart>? moving = null, float travel = 0)
    {
        // 第一遍：把选定部件的顶点投影一遍，只求画布范围
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        var any = false;

        foreach (var part in _parts)
        {
            if (!include(part))
                continue;

            bool slides = moving != null && moving(part);
            var positions = part.Positions;
            for (var i = 0; i + 2 < positions.Length; i += 3)
            {
                Project(positions[i], positions[i + 1], positions[i + 2], cos, sin, scale, ground,
                    out var screenX, out var screenY, out _);
                minX = MathF.Min(minX, screenX);
                maxX = MathF.Max(maxX, screenX);
                minY = MathF.Min(minY, screenY);
                maxY = MathF.Max(maxY, screenY);
                if (slides)
                {
                    Project(positions[i] - travel, positions[i + 1], positions[i + 2], cos, sin, scale, ground,
                        out float endX, out float endY, out _);
                    minX = MathF.Min(minX, endX);
                    maxX = MathF.Max(maxX, endX);
                    minY = MathF.Min(minY, endY);
                    maxY = MathF.Max(maxY, endY);
                }
                any = true;
            }
        }

        if (!any)
            return default;

        var left = MathF.Floor(minX) - Padding;
        var top = MathF.Floor(minY) - Padding;
        if (moving != null || AlignCanvas)
        {
            // 基础帧的锚点是整数。先把所有层的裁图边界对齐到同一采样网格，
            // 再降采样，避免车身和炮塔分别丢掉半像素或在相邻方向上来回跳。
            left = MathF.Floor(left / Supersample) * Supersample;
            top = MathF.Floor(top / Supersample) * Supersample;
            maxX = MathF.Ceiling(maxX / Supersample) * Supersample;
            maxY = MathF.Ceiling(maxY / Supersample) * Supersample;
        }
        var width = Math.Max(1, (int)(MathF.Ceiling(maxX) - left) + Padding);
        var height = Math.Max(1, (int)(MathF.Ceiling(maxY) - top) + Padding);

        return (left, top, width, height);
    }

    private byte[] DrawParts(Predicate<MeshPart> include, float cos, float sin, float scale,
        float left, float top, int width, int height, bool ground, SurfaceDepth? sunlight)
    {
        var depth = ground ? Array.Empty<float>() : new float[checked(width * height)];
        var pixels = new byte[checked(width * height * 4)];
        Array.Fill(depth, float.MinValue);

        foreach (var part in _parts)
        {
            if (include(part))
                RasterizePart(part, cos, sin, scale, left, top, width, height, depth, pixels, ground, sunlight: sunlight);
        }
        return pixels;
    }

    // 线性插值取到透明边时借用相邻表面色，保持 alpha 为零，防止出现黑色轮廓。
    private static void ExtendEdgeColor(byte[] rgba,int w,int h)
    {
        for (int y=0; y<h; y++)
        for (int x=0; x<w; x++)
        {
            int i=(y*w+x)*4;
            if (rgba[i+3]!=0) continue;
            int j = x>0 && rgba[i-1]!=0 ? i-4 : x+1<w && rgba[i+7]!=0 ? i+4 :
                y>0 && rgba[i-w*4+3]!=0 ? i-w*4 : y+1<h && rgba[i+w*4+3]!=0 ? i+w*4 : -1;
            if (j<0) continue;
            rgba[i]=rgba[j]; rgba[i+1]=rgba[j+1]; rgba[i+2]=rgba[j+2];
        }
    }

    /// <summary>投影：返回屏幕坐标与朝相机方向的深度（越大越靠近观察者）。</summary>
    private void Project(float x, float y, float z, float cos, float sin, float scale, bool ground,
        out float screenX, out float screenY, out float depth)
    {
        var localX = x - _centerX;
        var localY = y - _centerY;
        var localZ = z - _groundZ;

        var rotatedX = cos * localX - sin * localY;
        var rotatedY = sin * localX + cos * localY;

        depth = Screen(rotatedX, rotatedY, localZ, scale, ground, out screenX, out screenY);
    }

    private float Screen(float x, float y, float z, float scale, bool ground, out float sx, out float sy)
    {
        var view = ToView(x, y, ground ? 0f : z);
        sx = view.X * scale;
        sy = view.Y * scale;
        if (ground)
        {
            sx += Shading.ShadowShift.X * z * scale;
            sy += Shading.ShadowShift.Y * z * scale;
        }
        return view.Z;
    }

    private void RasterizePart(MeshPart part, float cos, float sin, float scale,
        float left, float top, int width, int height, float[] depth, byte[] pixels, bool ground, float slide = 0f,
        SurfaceDepth? sunlight = null, bool fromLight = false)
    {
        var count = part.VertexCount;
        if (count == 0 || part.Indices.Length < 3)
            return;

        var screenX = new float[count];
        var screenY = new float[count];
        var rotatedX = new float[count];
        var rotatedY = new float[count];
        var rotatedZ = new float[count];
        var depths = new float[count];
        var lights = new float[count];

        var positions = part.Positions;
        var hasNormals = part.Normals.Length == positions.Length;

        for (var i = 0; i < count; i++)
        {
            var x = positions[i * 3] - _centerX - slide;
            var y = positions[i * 3 + 1] - _centerY;
            var z = positions[i * 3 + 2] - _groundZ;

            rotatedX[i] = cos * x - sin * y;
            rotatedY[i] = sin * x + cos * y;
            rotatedZ[i] = z;
            if (fromLight)
            {
                screenX[i] = (rotatedX[i] + sunlight!.Slope.X * z) * scale - left;
                screenY[i] = (rotatedY[i] + sunlight.Slope.Y * z) * scale - top;
                depths[i] = z;
                continue;
            }
            depths[i] = Screen(rotatedX[i], rotatedY[i], z, scale, ground, out screenX[i], out screenY[i]);
            screenX[i] -= left;
            screenY[i] -= top;

            if (hasNormals && !ground)
            {
                var nx = part.Normals[i * 3];
                var ny = part.Normals[i * 3 + 1];
                lights[i] = LightFactor(cos * nx - sin * ny, sin * nx + cos * ny, part.Normals[i * 3 + 2]);
            }
        }

        var hasUv = part.Uvs.Length >= count * 2;
        var indices = part.Indices;
        float bump = NormalStrength > 0f && part.CanSampleNormal
            ? NormalStrength * part.Material.NormalScale : 0f;

        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            var i0 = indices[t];
            var i1 = indices[t + 1];
            var i2 = indices[t + 2];
            if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= count || i1 >= count || i2 >= count)
                continue;

            var area = (screenX[i1] - screenX[i0]) * (screenY[i2] - screenY[i0])
                - (screenX[i2] - screenX[i0]) * (screenY[i1] - screenY[i0]);
            if (MathF.Abs(area) < 1e-5f)
                continue;

            // 没导出法线时按面法线着色；反正 Engines 的模型多数是硬表面，逐面更接近原版体素观感
            var faceLight = 0f;
            if (!hasNormals && !ground)
            {
                var ax = rotatedX[i1] - rotatedX[i0];
                var ay = rotatedY[i1] - rotatedY[i0];
                var az = rotatedZ[i1] - rotatedZ[i0];
                var bx = rotatedX[i2] - rotatedX[i0];
                var by = rotatedY[i2] - rotatedY[i0];
                var bz = rotatedZ[i2] - rotatedZ[i0];
                faceLight = LightFactor(ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);
            }

            var minPixelX = Math.Max(0, (int)MathF.Floor(MathF.Min(screenX[i0], MathF.Min(screenX[i1], screenX[i2]))));
            var maxPixelX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(screenX[i0], MathF.Max(screenX[i1], screenX[i2]))));
            var minPixelY = Math.Max(0, (int)MathF.Floor(MathF.Min(screenY[i0], MathF.Min(screenY[i1], screenY[i2]))));
            var maxPixelY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(screenY[i0], MathF.Max(screenY[i1], screenY[i2]))));

            var material = part.Material;

            for (var py = minPixelY; py <= maxPixelY; py++)
            {
                for (var px = minPixelX; px <= maxPixelX; px++)
                {
                    var sampleX = px + 0.5f;
                    var sampleY = py + 0.5f;

                    var w0 = ((screenX[i1] - sampleX) * (screenY[i2] - sampleY)
                        - (screenX[i2] - sampleX) * (screenY[i1] - sampleY)) / area;
                    var w1 = ((screenX[i2] - sampleX) * (screenY[i0] - sampleY)
                        - (screenX[i0] - sampleX) * (screenY[i2] - sampleY)) / area;
                    var w2 = 1f - w0 - w1;

                    if (w0 < -0.0001f || w1 < -0.0001f || w2 < -0.0001f)
                        continue;

                    if (ground)
                    {
                        pixels[(py * width + px) * 4 + 3] = 255;
                        continue;
                    }

                    var pixelDepth = w0 * depths[i0] + w1 * depths[i1] + w2 * depths[i2];
                    var offset = py * width + px;
                    if (pixelDepth <= depth[offset])
                        continue;

                    depth[offset] = pixelDepth;
                    if (fromLight) continue;

                    var light = hasNormals
                        ? w0 * lights[i0] + w1 * lights[i1] + w2 * lights[i2]
                        : faceLight;

                    var red = material.R;
                    var green = material.G;
                    var blue = material.B;
                    if (hasUv && (material.Texture.HasValue || bump != 0f))
                    {
                        var u = w0 * part.Uvs[i0 * 2] + w1 * part.Uvs[i1 * 2] + w2 * part.Uvs[i2 * 2];
                        var v = w0 * part.Uvs[i0 * 2 + 1] + w1 * part.Uvs[i1 * 2 + 1] + w2 * part.Uvs[i2 * 2 + 1];
                        if (material.Texture is { } texture)
                            SampleTexture(texture, u, v, out red, out green, out blue);
                        float gear = 0f;
                        float unlit = Shading.Mask is { } mask && material.Texture.HasValue
                            ? ShadeMask(mask, u, v, ref red, ref green, ref blue, out gear) : 0f;
                        if (Shading.Surface is { } surface && bump != 0f && material.NormalTexture is { } map)
                        {
                            SampleTexture(map, u, v, out float mx, out float my, out float mz);
                            SampleTexture(surface, u, v, out float ao, out float roughness, out float metal);
                            var color = new Vector3(red,green,blue);
                            light = SurfaceLight(part, i0, i1, i2, w0, w1, w2, cos, sin,
                                new Vector3(mx, my, mz), bump, light, ao, roughness, metal,
                                sunlight, (left + sampleX) / scale, (top + sampleY) / scale, pixelDepth, ref color, unlit, gear);
                            red=color.X;green=color.Y;blue=color.Z;
                        }
                        else if (bump != 0f && material.NormalTexture is { } normal)
                        {
                            SampleTexture(normal, u, v, out var nx, out var ny, out var nz);
                            light = MappedLight(part, i0, i1, i2, w0, w1, w2, cos, sin,
                                new Vector3(nx, ny, nz), bump, light);
                        }
                        light += (1f - light) * unlit;
                    }

                    var colorOffset = offset * 4;
                    pixels[colorOffset] = (byte)Math.Clamp(red * light * 255f, 0f, 255f);
                    pixels[colorOffset + 1] = (byte)Math.Clamp(green * light * 255f, 0f, 255f);
                    pixels[colorOffset + 2] = (byte)Math.Clamp(blue * light * 255f, 0f, 255f);
                    pixels[colorOffset + 3] = 255;
                }
            }
        }
    }

    /// <summary>把超采样缓冲按 2×2 平均回正常分辨率；按预乘 alpha 平均，边缘不会出现黑边。</summary>
    private static VoxelRaster Downsample(int width, int height, byte[] pixels, float left, float top)
    {
        var outWidth = Math.Max(1, width / Supersample);
        var outHeight = Math.Max(1, height / Supersample);
        var result = new byte[outWidth * outHeight * 4];
        var samples = Supersample * Supersample;

        for (var y = 0; y < outHeight; y++)
        {
            for (var x = 0; x < outWidth; x++)
            {
                var sumRed = 0f;
                var sumGreen = 0f;
                var sumBlue = 0f;
                var sumAlpha = 0f;

                for (var sy = 0; sy < Supersample; sy++)
                {
                    for (var sx = 0; sx < Supersample; sx++)
                    {
                        var sourceX = x * Supersample + sx;
                        var sourceY = y * Supersample + sy;
                        if (sourceX >= width || sourceY >= height)
                            continue;

                        var source = (sourceY * width + sourceX) * 4;
                        var alpha = pixels[source + 3] / 255f;
                        sumRed += pixels[source] * alpha;
                        sumGreen += pixels[source + 1] * alpha;
                        sumBlue += pixels[source + 2] * alpha;
                        sumAlpha += alpha;
                    }
                }

                var offset = (y * outWidth + x) * 4;
                if (sumAlpha > 0f)
                {
                    result[offset] = (byte)Math.Clamp(sumRed / sumAlpha, 0f, 255f);
                    result[offset + 1] = (byte)Math.Clamp(sumGreen / sumAlpha, 0f, 255f);
                    result[offset + 2] = (byte)Math.Clamp(sumBlue / sumAlpha, 0f, 255f);
                }

                result[offset + 3] = (byte)Math.Clamp(sumAlpha / samples * 255f, 0f, 255f);
            }
        }

        // 模型原点始终投影到 (0,0)，画布左上角是 (left, top)，所以锚点就是偏移量的相反数
        return new VoxelRaster(outWidth, outHeight, result,
            MathF.Round(-left / Supersample), MathF.Round(-top / Supersample));
    }

    /// <summary>与体素同一套公式：直射 + 高光换算成亮度系数。</summary>
    private float LightFactor(float nx, float ny, float nz)
    {
        if (Shading.Sun.Z > 0f)
        {
            var n = new Vector3(nx,ny,nz);
            var len = n.LengthSquared();
            if (len < 1e-12f || !float.IsFinite(len)) return Shading.FillLight;
            n /= MathF.Sqrt(len);
            var key = MathF.Max(0, Vector3.Dot(n, Shading.Sun));
            var h = Math.Clamp(Vector3.Dot(n, Shading.Half), 0f, 1f);
            var shine = h / (SceneLight.Alpha - (SceneLight.Alpha - 1f) * h);
            return Shading.FillLight + Shading.KeyLight * key + Shading.Gloss * shine;
        }
        var diffuse = MathF.Max(0f, nx * SceneLight.DirectionX + ny * SceneLight.DirectionY + nz * SceneLight.DirectionZ);
        var half = nx * SceneLight.HalfX + ny * SceneLight.HalfY + nz * SceneLight.HalfZ;
        var specular = MathF.Max(0f, half / (SceneLight.Alpha - (SceneLight.Alpha - 1f) * half));
        return Math.Clamp(0.32f + 0.78f * (diffuse + specular), 0.28f, 1.18f);
    }

    private static Vector3 Interpolate(float[] a, int stride, int i0, int i1, int i2, float w0, float w1, float w2)
    {
        int a0 = i0 * stride, a1 = i1 * stride, a2 = i2 * stride;
        return new Vector3(a[a0], a[a0+1], a[a0+2]) * w0
            + new Vector3(a[a1], a[a1+1], a[a1+2]) * w1
            + new Vector3(a[a2], a[a2+1], a[a2+2]) * w2;
    }

    // 在未旋转的地图坐标中构造正交切线基，再与模型一同转向并复用场景光照。
    // 只叠加凹凸引起的明暗差，平坦法线严格保留原来的顶点插值和轮廓。
    private float MappedLight(MeshPart part, int i0, int i1, int i2, float w0, float w1, float w2,
        float cos, float sin, Vector3 rgb, float strength, float baseline)
    {
        if (!TryMappedNormal(part, i0, i1, i2, w0, w1, w2, rgb, strength,
                out var n, out var mapped, out bool flat) || flat) return baseline;
        float Lit(Vector3 v) => LightFactor(cos * v.X - sin * v.Y, sin * v.X + cos * v.Y, v.Z);
        float change = Lit(mapped) - Lit(n);
        return Shading.Sun.Z > 0f
            ? Math.Clamp(baseline + change, Shading.FillLight, Shading.FillLight + Shading.KeyLight + Shading.Gloss)
            : Math.Clamp(baseline + change, .28f, 1.18f);
    }

    private float ShadeMask(DecodedImage mask, float u, float v, ref float red, ref float green, ref float blue, out float gear)
    {
        SampleTexture(mask, u, v, out float team, out float unlit, out gear);
        // 同一份蒙版只采一次。边缘插值时所属色和免光件优先。
        gear *= 1f - MathF.Max(team, unlit);
        if (team > 0f && Shading.TeamRamp is { Length: > 0 } colors)
        {
            float value = Math.Clamp(MathF.Max(red, MathF.Max(green,blue)), 0f, 1f);
            int index = (int)MathF.Round((1f - value) * (colors.Length - 1));
            var swatch = colors[index];
            red += (swatch.X - red) * team;
            green += (swatch.Y - green) * team;
            blue += (swatch.Z - blue) * team;
        }
        return Shading.UnlitMask ? unlit : 0f;
    }

    /// <summary>材质贴图采样（双线性 + 平铺），UV 越界按 REPEAT 处理。</summary>
    private static void SampleTexture(DecodedImage texture, float u, float v,
        out float red, out float green, out float blue)
    {
        u -= MathF.Floor(u);
        v -= MathF.Floor(v);

        var width = texture.Width;
        var height = texture.Height;
        var x = u * (width - 1);
        var y = v * (height - 1);
        var x0 = Math.Clamp((int)MathF.Floor(x), 0, width - 1);
        var y0 = Math.Clamp((int)MathF.Floor(y), 0, height - 1);
        var x1 = Math.Min(x0 + 1, width - 1);
        var y1 = Math.Min(y0 + 1, height - 1);
        var fx = x - x0;
        var fy = y - y0;

        var rgba = texture.Rgba;
        var topLeft = (y0 * width + x0) * 4;
        var topRight = (y0 * width + x1) * 4;
        var bottomLeft = (y1 * width + x0) * 4;
        var bottomRight = (y1 * width + x1) * 4;

        var r = Blend2(rgba[topLeft], rgba[topRight], rgba[bottomLeft], rgba[bottomRight], fx, fy);
        var g = Blend2(rgba[topLeft + 1], rgba[topRight + 1], rgba[bottomLeft + 1], rgba[bottomRight + 1], fx, fy);
        var b = Blend2(rgba[topLeft + 2], rgba[topRight + 2], rgba[bottomLeft + 2], rgba[bottomRight + 2], fx, fy);

        red = r / 255f;
        green = g / 255f;
        blue = b / 255f;
    }

    private static float Blend2(byte topLeft, byte topRight, byte bottomLeft, byte bottomRight,
        float fx, float fy)
    {
        var top = topLeft * (1f - fx) + topRight * fx;
        var bottom = bottomLeft * (1f - fx) + bottomRight * fx;
        return top * (1f - fy) + bottom * fy;
    }
}

/// <summary>
/// 一组固定不变的归一化参数：中心、贴地高度、水平尺寸。
/// 逐帧动画的每一帧都用同一份，模型才不会一帧一个尺寸。
/// </summary>
public readonly record struct MeshBounds(float CenterX, float CenterY, float GroundZ, float ExtentXy)
{
    /// <summary>把一批部件的地图坐标算成包围盒参数。</summary>
    public static MeshBounds FromParts(IReadOnlyList<MeshPart> parts)
    {
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var minZ = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;

        foreach (var part in parts)
        {
            var positions = part.Positions;
            for (var i = 0; i + 2 < positions.Length; i += 3)
            {
                minX = MathF.Min(minX, positions[i]);
                maxX = MathF.Max(maxX, positions[i]);
                minY = MathF.Min(minY, positions[i + 1]);
                maxY = MathF.Max(maxY, positions[i + 1]);
                minZ = MathF.Min(minZ, positions[i + 2]);
            }
        }

        if (minX == float.MaxValue)
            return new MeshBounds(0f, 0f, 0f, 1f);

        return new MeshBounds(
            (minX + maxX) * 0.5f,
            (minY + maxY) * 0.5f,
            minZ,
            MathF.Max(0.0001f, MathF.Max(maxX - minX, maxY - minY)));
    }
}

public sealed partial class VoxelSprite
{
    internal Texture? Detail { get; set; }
    // 仅显示用。外形、命中、残骸与逻辑尺寸始终使用 Texture 和既有锚点。
    public Texture DisplayTexture => Detail ?? Texture;
}
