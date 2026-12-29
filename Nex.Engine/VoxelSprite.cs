using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine.Formats;

namespace Nex.Engine;

/// <summary>
/// 把体素肢体烘焙成等距投影的精灵。
///
/// 按「面」绘制而不是按「方块」绘制：每个体素只画朝向相机、且没有邻居遮挡的面，
/// 顶面投影成菱形、侧面投影成平行四边形，同一个平面上的相邻面天然共边并铺满像素，
/// 因此不会出现方块叠放造成的锯齿、缝隙和阶梯边缘。
///
/// 明暗按原版做法：优先读体素自带的法线（VXL 每个体素存了一个法线序号，
/// 按 NormalType 查法线表），算不出来的旧模型再退回按几何形状推算；
/// 亮度由原版光照公式算成 .vpl 的明暗档位，再到调色板色带里换索引，
/// 不乘 RGB 系数、也不额外加冷暖着色。
/// </summary>
public sealed partial class VoxelSprite
{
    /// <summary>
    /// 等距投影的纵向比例。地形是 2:1 的菱形（60×30），对应原版相机约 30° 的俯角：
    /// 地面横轴每单位的屏幕横向步长是 cos45°，竖直方向（z 轴）的步长是 cos30°，
    /// 两者之比 cos30°/cos45° ≈ 1.2247。之前竖直方向按 1 倍步长画，
    /// 模型纵向被压掉约两成，载具看起来扁平、贴在地上，影子也跟着显得不协调。
    /// </summary>
    private const float VerticalScale = 1.2247f;

    /// <summary>RA2 里一格地形的对角线约等于 43 个体素。游戏层也按这个值把模型尺寸折算成碰撞半径。</summary>
    public const float VoxelsPerCell = 43f;

    /// <summary>
    /// 原版体素着色是分级查表出来的：亮度只有有限的若干档，曲面与转角的色带因此呈现明显台阶，
    /// 不会像实时渲染那样平滑过渡。原版 .vpl 自带 32 档，着色公式又正好按 16 的倍数落档
    /// （直射 0~1 + 高光 0~1 → 0~32），这里取同样的档数才能一一对上。
    /// </summary>
    private const int ShadeLevels = SceneLight.Sections;

    private static (byte R, byte G, byte B)[] Shades(Palette palette, VplFile? vpl)
        => vpl?.ShadeTable(ShadeLevels, palette) ?? palette.ShadeTable(ShadeLevels);

    /// <summary>
    /// 影子的透明度：原版体素阴影是模型轮廓整体压暗，地形纹理仍能透出来。
    /// 132/255 ≈ 52%：按原版截图实测，亮地面上影子亮度约为背景的一半，之前 110 偏淡，影子像一层雾。
    /// </summary>
    private const byte ShadowAlpha = 132;

#if NEX_BETA
    // 侧面剪影与车体共用颜色纹理，不改变顶视软阴影、朝向和锚点。
    private static VoxelSprite FromComposed(VoxelRaster raster)
    {
        var body = Texture.FromUnitPixels(raster.Width, raster.Height, raster.Pixels);
        return new VoxelSprite(body, body.Silhouette(raster.Pixels), raster.AnchorX, raster.AnchorY);
    }
#endif

    // 光照参数集中在 SceneLight：整个场景共用同一盏方向光，模型只是按它烘焙。
    // 关键点：法线要先随单位朝向一起转到相机空间再和光向做点积，
    // 否则光照会焊死在模型上，单位转向时高光跟着转，看起来像光源在跟着车跑。

    private VoxelSprite(Texture texture, Texture shadow, float anchorX, float anchorY)
    {
        Texture = texture;
        Shadow = shadow;
        AnchorX = anchorX;
        AnchorY = anchorY;
    }

    public Texture Texture { get; }

    /// <summary>同一朝向的剪影阴影：整体偏移几像素压在地面上，车体 / 炮塔 / 炮管共用同一种打法。</summary>
    public Texture Shadow { get; }

    /// <summary>模型原点（体素坐标 0）在图片中的横坐标。</summary>
    public float AnchorX { get; }

    /// <summary>模型原点（体素坐标 0）在图片中的纵坐标。</summary>
    public float AnchorY { get; }

    /// <summary>
    /// 按朝向烘焙多张精灵，索引与地图方向一致：0 为 +x（地图东），随后每张顺时针转 360/directions 度。
    /// </summary>
    /// <param name="cellWidth">一格地形在屏幕上的宽度（本引擎为 60×Zoom），用来换算体素比例。</param>
    /// <param name="vpl">
    /// 体素专用调色板。给了就用它自带的明暗表（原版编好的色阶），
    /// 没给则退回 .pal 的色带切分。
    /// </param>
    /// <param name="brightness">
    /// 整体亮度系数，1 为原色。载具残骸用小于 1 的值再烘焙一套，车身、炮塔都压成烧焦的暗色。
    /// </param>
    public static VoxelSprite[] Bake(VxlLimb limb, Palette palette, float cellWidth, int directions,
        VplFile? vpl = null, float brightness = 1f)
    {
        var sprites = new VoxelSprite[directions];
        BakeInto(sprites, limb, palette, cellWidth, vpl, brightness, 0, directions);
        return sprites;
    }

    /// <summary>
    /// 带 HVA 变换的烘焙。变换会先作用到体素网格上（旋转/缩放走重采样，纯平移只挪网格原点），
    /// 再按朝向烘焙，因此炮塔随 .hva 摆到车体正确的位置时不会出现「整个模型平移后光照错位」。
    /// </summary>
    public static VoxelSprite[] Bake(VxlLimb limb, HvaTransform transform, Palette palette, float cellWidth,
        int directions, VplFile? vpl = null, float brightness = 1f)
    {
        var sprites = new VoxelSprite[directions];
        BakeInto(sprites, limb, palette, cellWidth, vpl, brightness, 0, directions, transform);
        return sprites;
    }

    /// <summary>
    /// 只烘焙一个朝向，索引含义与 <see cref="Bake"/> 完全一致：0 为 +x，随后顺时针转 360/directions 度。
    /// 残骸这类可能整局都看不到、看到时也只要一个朝向的资源用它按需烘焙，
    /// 省掉开局为每辆车预烘全部朝向的开销。
    /// </summary>
    public static VoxelSprite BakeFacing(VxlLimb limb, Palette palette, float cellWidth, int facing,
        int directions, VplFile? vpl = null, float brightness = 1f)
        => FromRaster(BakeFacingPixels(limb, palette, cellWidth, facing, directions, vpl), brightness);

    /// <summary>只烘焙一个朝向的像素，不创建纹理。facing 的语义与 <see cref="Bake"/> 一致。</summary>
    public static VoxelRaster BakeFacingPixels(VxlLimb limb, Palette palette, float cellWidth, int facing,
        int directions, VplFile? vpl = null)
    {
        var index = facing % directions;
        if (index < 0)
            index += directions;

        return Render(VoxelGrid.FromLimb(limb), MathF.PI * 2f * index / directions,
            -limb.Bounds[0], -limb.Bounds[1], -limb.Bounds[2], palette, cellWidth, vpl, new RenderScratch());
    }

    /// <summary>
    /// 把肢体烘焙到给定的数组里，从 start 开始按朝向顺序写入 directions 张。
    /// 多肢体、多帧模型会按 (帧 → 肢体) 依次把结果放进同一个大数组，避免反复分配。
    /// </summary>
    public static void BakeInto(VoxelSprite[] target, VxlLimb limb, Palette palette, float cellWidth,
        VplFile? vpl, float brightness, int start, int directions, HvaTransform? transform = null)
    {
        if (directions <= 0 || start < 0 || start + directions > target.Length)
            return;

        var source = transform is { IsIdentity: false } t ? ApplyTransform(limb, t) : limb;
        var grid = VoxelGrid.FromLimb(source);

        // 体素坐标 0 对应包围盒的最小值取反处，旋转时原点要跟着一起转
        var originX = -source.Bounds[0];
        var originY = -source.Bounds[1];
        var originZ = -source.Bounds[2];

        // 光栅化是纯 CPU 计算，可以多线程铺开；纹理上传使用设备上下文，必须留在调用线程上按序做。
        // 朝向数加密以后单是烘焙就要几秒，按核心数并行能把启动时间压回去。
        var rasters = new VoxelRaster[directions];
        var shades = Shades(palette, vpl);
        Parallel.For(0, directions, () => new RenderScratch(shades),
            (i, _, scratch) =>
            {
                var angle = MathF.PI * 2f * i / directions;
                var raster = Render(grid, angle, originX, originY, originZ, palette, cellWidth, vpl, scratch);

                if (NeedsScale(brightness))
                    ScaleBrightness(raster.Pixels, brightness);

                rasters[i] = raster;
                return scratch;
            },
            _ => { });

        for (var i = 0; i < directions; i++)
        {
            var raster = rasters[i];
            target[start + i] = new VoxelSprite(
                Texture.FromUnitPixels(raster.Width, raster.Height, raster.Pixels),
                Texture.FromPixels(raster.Width, raster.Height, ShadowPixels(raster.Pixels)),
                raster.AnchorX,
                raster.AnchorY);
        }
    }

    /// <summary>
    /// 把 HVA 的 3×4 矩阵作用到肢体上，生成一份新的体素网格。
    /// 纯平移时直接挪动包围盒原点，体素数据原样保留（不丢精度、也不重算法线）；
    /// 带旋转/缩放时按最近邻重采样，并把法线序号置成无效，让渲染退回按几何形状推算明暗，
    /// 旋转后的法线才不会指向错误的亮面。
    /// </summary>
    private static VxlLimb ApplyTransform(VxlLimb limb, HvaTransform transform)
    {
        var pivotX = limb.Bounds[0];
        var pivotY = limb.Bounds[1];
        var pivotZ = limb.Bounds[2];

        var minX = limb.Bounds[0];
        var minY = limb.Bounds[1];
        var minZ = limb.Bounds[2];
        var maxX = limb.Bounds[3];
        var maxY = limb.Bounds[4];
        var maxZ = limb.Bounds[5];

        if (transform.IsIdentityLinear)
        {
            var (tx, ty, tz) = transform.Translation3;

            // 只平移：网格尺寸不变，原点跟着平移量走
            var shifted = new VxlLimb(limb.Name, limb.Scale,
                new[] { minX + tx, minY + ty, minZ + tz, maxX + tx, maxY + ty, maxZ + tz },
                limb.NormalType, limb.SizeX, limb.SizeY, limb.SizeZ);
            for (var z = 0; z < limb.SizeZ; z++)
            {
                for (var y = 0; y < limb.SizeY; y++)
                {
                    for (var x = 0; x < limb.SizeX; x++)
                    {
                        if (limb.IsSolid(x, y, z))
                            shifted.SetVoxel(x, y, z, limb.GetColor(x, y, z), limb.GetNormal(x, y, z));
                    }
                }
            }

            return shifted;
        }

        // 旋转/缩放：先把包围盒八个角变换一遍，得到新的轴对齐包围盒
        var transformedMinX = float.MaxValue;
        var transformedMinY = float.MaxValue;
        var transformedMinZ = float.MaxValue;
        var transformedMaxX = float.MinValue;
        var transformedMaxY = float.MinValue;
        var transformedMaxZ = float.MinValue;

        for (var corner = 0; corner < 8; corner++)
        {
            float cx = (corner & 1) != 0 ? maxX : minX;
            float cy = (corner & 2) != 0 ? maxY : minY;
            float cz = (corner & 4) != 0 ? maxZ : minZ;
            var (px, py, pz) = transform.Apply(cx, cy, cz);

            transformedMinX = MathF.Min(transformedMinX, px);
            transformedMinY = MathF.Min(transformedMinY, py);
            transformedMinZ = MathF.Min(transformedMinZ, pz);
            transformedMaxX = MathF.Max(transformedMaxX, px);
            transformedMaxY = MathF.Max(transformedMaxY, py);
            transformedMaxZ = MathF.Max(transformedMaxZ, pz);
        }

        var sizeX = Math.Max(1, (int)MathF.Ceiling(transformedMaxX - transformedMinX) + 1);
        var sizeY = Math.Max(1, (int)MathF.Ceiling(transformedMaxY - transformedMinY) + 1);
        var sizeZ = Math.Max(1, (int)MathF.Ceiling(transformedMaxZ - transformedMinZ) + 1);

        if ((long)sizeX * sizeY * sizeZ > 4_000_000)
            throw new InvalidDataException($"HVA 变换后的网格过大：{sizeX}x{sizeY}x{sizeZ}");

        var result = new VxlLimb(limb.Name, limb.Scale,
            new[] { transformedMinX, transformedMinY, transformedMinZ, transformedMaxX, transformedMaxY, transformedMaxZ },
            limb.NormalType, sizeX, sizeY, sizeZ);

        // 体素坐标 0 对应 bounds 最小值，所以世界坐标 = 索引 + bounds[0]
        for (var z = 0; z < limb.SizeZ; z++)
        {
            for (var y = 0; y < limb.SizeY; y++)
            {
                for (var x = 0; x < limb.SizeX; x++)
                {
                    if (!limb.IsSolid(x, y, z))
                        continue;

                    var (wx, wy, wz) = transform.Apply(
                        x + pivotX + 0.5f, y + pivotY + 0.5f, z + pivotZ + 0.5f);
                    var nx = (int)MathF.Round(wx - transformedMinX - 0.5f);
                    var ny = (int)MathF.Round(wy - transformedMinY - 0.5f);
                    var nz = (int)MathF.Round(wz - transformedMinZ - 0.5f);

                    if (nx < 0 || ny < 0 || nz < 0 || nx >= sizeX || ny >= sizeY || nz >= sizeZ)
                        continue;

                    // 带有旋转时体素自带的法线已经不对应新朝向，标记成无效让渲染按几何推算
                    result.SetVoxel(nx, ny, nz, limb.GetColor(x, y, z), 255);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 一次烘焙多个肢体并合成一张精灵。所有肢体共用同一个模型原点，按各自的锚点对齐后叠加，
    /// 合成结果的锚点与新画布相对，绘制时的落点计算与单肢体完全一致。
    /// 多肢体 VXL（矿车的收割臂、带活动部件的 MOD 模型）因此可以沿用原来的单张贴图路径。
    /// </summary>
    /// <param name="parts">每个肢体的体素、可选的 HVA 变换、以及该肢体自己的体素比例换算出的格宽。</param>
    /// <param name="roll">
    /// 绕机身纵轴（模型 X 轴）的滚转角，弧度。0 表示原样，非 0 时模型在三维里真正翻过去再烘焙。
    /// </param>
    public static VoxelSprite[] BakeComposed(
        IReadOnlyList<(VxlLimb Limb, HvaTransform? Transform, float CellWidth)> parts,
        Palette palette, int directions, VplFile? vpl = null, float brightness = 1f, float roll = 0f)
    {
        if (parts.Count == 0)
            throw new InvalidDataException("没有可烘焙的肢体");

        var sprites = new VoxelSprite[directions];

        // HVA 变换与体素网格只和肢体有关，与朝向无关：放在循环外只算一次。
        // 逐个朝向重建网格会让同一份肢体在 32 个朝向上被重复解析 32 遍，
        // 这是载具预热阶段最主要的耗时来源。
        var sources = BuildSources(parts);

        // 同一批次的肢体与朝向共享只读色阶，避免逐个方向重复生成 256 × 32 项。
        var shades = Shades(palette, vpl);
#if NEX_BETA
        Task? saving = null;
        var key = BakeCache.Key(sources, shades, directions, brightness, roll);
        var composed = BakeCache.Read(key, directions);
#else
        VoxelRaster[]? composed = null;
#endif
        if (composed == null)
        {
            composed = new VoxelRaster[directions];
            Parallel.For(0, directions, () => (Scratch: new RenderScratch(shades), Parts: new List<VoxelRaster>(parts.Count)),
                (direction, _, local) =>
                {
                    var angle = MathF.PI * 2f * direction / directions;
                    local.Parts.Clear();

                    for (var i = 0; i < sources.Length; i++)
                    {
                        var source = sources[i];
                        local.Parts.Add(Render(source.Grid, angle, source.OriginX, source.OriginY, source.OriginZ,
                            palette, source.CellWidth, vpl, local.Scratch, roll));
                    }

                    var raster = ComposeRasters(local.Parts);
                    if (NeedsScale(brightness))
                        ScaleBrightness(raster.Pixels, brightness);

                    composed[direction] = raster;
                    return local;
                },
                _ => { });
#if NEX_BETA
            // 上传只读像素时并行压缩，最多保留当前一批，函数返回前完成写入。
            if (key != null) saving = Task.Run(() => BakeCache.Save(key, composed));
#endif
        }

        for (var direction = 0; direction < directions; direction++)
        {
            var raster = composed[direction];
#if NEX_BETA
            sprites[direction] = FromComposed(raster);
#else
            sprites[direction] = new VoxelSprite(
                Texture.FromUnitPixels(raster.Width, raster.Height, raster.Pixels),
                Texture.FromPixels(raster.Width, raster.Height, ShadowPixels(raster.Pixels)),
                raster.AnchorX,
                raster.AnchorY);
#endif
        }
#if NEX_BETA
        saving?.GetAwaiter().GetResult();
#endif
        return sprites;
    }

    /// <summary>
    /// 烘焙「从模型顶部竖直投到地面」的顶视影子：把每个体素柱压到地面平面上再取剪影。
    /// 得到的是模型的正上方脚印——直升机会把旋翼盘一起投下来，而不是侧视轮廓。
    /// </summary>
    public static VoxelSprite[] BakeComposedGroundShadow(
        IReadOnlyList<(VxlLimb Limb, HvaTransform? Transform, float CellWidth)> parts,
        Palette palette, int directions, VplFile? vpl = null)
    {
        if (parts.Count == 0)
            throw new InvalidDataException("没有可烘焙的肢体");

        var sprites = new VoxelSprite[directions];
        var sources = BuildSources(parts);
#if NEX_BETA
        // 此处没有俯仰或滚转。HVA 变换后，同列各高度投影完全相同，所有朝向共用一层轮廓。
        for (var i = 0; i < sources.Length; i++)
            sources[i].Grid = sources[i].Grid.GroundFootprint();
#endif

        var composed = new ShadowRaster[directions];
        Parallel.For(0, directions, () => (Scratch: new RenderScratch(), Parts: new List<VoxelRaster>(parts.Count)),
            (direction, _, local) =>
            {
                var angle = MathF.PI * 2f * direction / directions;
                local.Parts.Clear();

                for (var i = 0; i < sources.Length; i++)
                {
                    var source = sources[i];
                    local.Parts.Add(Render(source.Grid, angle, source.OriginX, source.OriginY, source.OriginZ,
                        palette, source.CellWidth, vpl, local.Scratch, groundShadow: true));
                }

                var footprint = ComposeRasters(local.Parts);
#if NEX_BETA
                composed[direction] = SoftShadow(footprint);
#else
                composed[direction] = new ShadowRaster(footprint.Width, footprint.Height, footprint.Pixels,
                    footprint.AnchorX, footprint.AnchorY);
#endif
                return local;
            },
            _ => { });

        for (var direction = 0; direction < directions; direction++)
        {
            var raster = composed[direction];
#if NEX_BETA
            var shadow = Texture.FromShadow(raster.Width, raster.Height, raster.Pixels);
#else
            var shadow = Texture.FromPixels(raster.Width, raster.Height, ShadowPixels(raster.Pixels));
#endif
            sprites[direction] = new VoxelSprite(shadow, shadow, raster.AnchorX, raster.AnchorY);
        }

        return sprites;
    }

    private readonly record struct ShadowRaster(int Width, int Height, byte[] Pixels, float AnchorX, float AnchorY);

#if NEX_BETA
    // 用原始覆盖率形成紧贴履带的暗芯，再叠加低对比的漫射边。留透明边以免线性采样跨边。
    public static VoxelSprite BakeContactShadow(VoxelRaster footprint)
    {
        var raster=SoftShadow(footprint);
        var mask=Texture.FromShadow(raster.Width,raster.Height,raster.Pixels);
        return new VoxelSprite(mask,mask,raster.AnchorX,raster.AnchorY);
    }

    private static ShadowRaster SoftShadow(VoxelRaster raster)
    {
        const int pad = 4;
        int w = raster.Width + pad * 2, h = raster.Height + pad * 2;
        int count = w * h;
        var alphaBuffer = System.Buffers.ArrayPool<byte>.Shared.Rent(count);
        var blurBuffer = System.Buffers.ArrayPool<int>.Shared.Rent(count);
        try
        {
            var mask = alphaBuffer.AsSpan(0, count);
            mask.Clear();
            var tmp = blurBuffer.AsSpan(0, count);
            tmp[..2].Clear();
            tmp[^2..].Clear();
            for (int y = 0; y < raster.Height; y++)
                for (int x = 0; x < raster.Width; x++)
                    mask[(y + pad) * w + x + pad] = raster.Pixels[4 * (y * raster.Width + x) + 3];
            var pixels = new byte[count];
            for (int i = 2; i < mask.Length - 2; i++)
                tmp[i] = mask[i - 2] + 4 * mask[i - 1] + 6 * mask[i] + 4 * mask[i + 1] + mask[i + 2];
            for (int i = 2 * w; i < mask.Length - 2 * w; i++)
            {
                int blur = tmp[i - 2*w] + 4 * tmp[i - w] + 6 * tmp[i] + 4 * tmp[i + w] + tmp[i + 2*w];
                pixels[i] = (byte)((mask[i] * 48 + blur * 100 / 256) / 255);
            }
            return new ShadowRaster(w, h, pixels, raster.AnchorX + pad, raster.AnchorY + pad);
        }
        finally
        {
            System.Buffers.ArrayPool<int>.Shared.Return(blurBuffer);
            System.Buffers.ArrayPool<byte>.Shared.Return(alphaBuffer);
        }
    }
#endif

    /// <summary>把每个肢体的 HVA 变换先落到网格上，并算出该肢体的模型原点。所有朝向共用这一份结果。</summary>
    private static (VoxelGrid Grid, float OriginX, float OriginY, float OriginZ, float CellWidth)[] BuildSources(
        IReadOnlyList<(VxlLimb Limb, HvaTransform? Transform, float CellWidth)> parts)
    {
        var sources = new (VoxelGrid Grid, float OriginX, float OriginY, float OriginZ, float CellWidth)[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var source = part.Transform is { IsIdentity: false } transform
                ? ApplyTransform(part.Limb, transform)
                : part.Limb;

            sources[i] = (VoxelGrid.FromLimb(source),
                -source.Bounds[0], -source.Bounds[1], -source.Bounds[2], part.CellWidth);
        }

        return sources;
    }

    /// <summary>按锚点把多张光栅叠成一张，返回的锚点以新画布左上角为基准。</summary>
    private static VoxelRaster ComposeRasters(IReadOnlyList<VoxelRaster> rasters)
    {
        if (rasters.Count == 1)
            return rasters[0];

        var minLeft = float.MaxValue;
        var minTop = float.MaxValue;
        var maxRight = float.MinValue;
        var maxBottom = float.MinValue;

        foreach (var raster in rasters)
        {
            minLeft = MathF.Min(minLeft, -raster.AnchorX);
            minTop = MathF.Min(minTop, -raster.AnchorY);
            maxRight = MathF.Max(maxRight, raster.Width - raster.AnchorX);
            maxBottom = MathF.Max(maxBottom, raster.Height - raster.AnchorY);
        }

        var width = Math.Max(1, (int)MathF.Ceiling(maxRight - minLeft));
        var height = Math.Max(1, (int)MathF.Ceiling(maxBottom - minTop));
        var rgba = new byte[width * height * 4];

        foreach (var raster in rasters)
        {
            var destinationX = (int)MathF.Round(-raster.AnchorX - minLeft);
            var destinationY = (int)MathF.Round(-raster.AnchorY - minTop);
            Blit(rgba, width, height, raster, destinationX, destinationY);
        }

        return new VoxelRaster(width, height, rgba, -minLeft, -minTop);
    }

    /// <summary>把源光栅按 alpha 覆盖到目标画布；体素面之间没有半透明，后画的直接盖住先画的。</summary>
    private static void Blit(byte[] target, int width, int height, VoxelRaster source, int offsetX, int offsetY)
    {
        var pixels = source.Pixels;
        var sourceWidth = source.Width;

        for (var y = 0; y < source.Height; y++)
        {
            var destinationY = offsetY + y;
            if (destinationY < 0 || destinationY >= height)
                continue;

            for (var x = 0; x < sourceWidth; x++)
            {
                var destinationX = offsetX + x;
                if (destinationX < 0 || destinationX >= width)
                    continue;

                var sourceOffset = (y * sourceWidth + x) * 4;
                if (pixels[sourceOffset + 3] == 0)
                    continue;

                var targetOffset = (destinationY * width + destinationX) * 4;
                target[targetOffset] = pixels[sourceOffset];
                target[targetOffset + 1] = pixels[sourceOffset + 1];
                target[targetOffset + 2] = pixels[sourceOffset + 2];
                target[targetOffset + 3] = pixels[sourceOffset + 3];
            }
        }
    }

    /// <summary>
    /// 按系数整体缩放 RGB：小于 1 压暗（烧黑的残骸），大于 1 提亮（载具整体亮度），超出 255 的截断。
    /// 透明度保持不变，剪影阴影另算。
    /// </summary>
    private static void ScaleBrightness(byte[] pixels, float brightness)
    {
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset] = ScaleChannel(pixels[offset], brightness);
            pixels[offset + 1] = ScaleChannel(pixels[offset + 1], brightness);
            pixels[offset + 2] = ScaleChannel(pixels[offset + 2], brightness);
        }
    }

    /// <summary>单个颜色通道乘系数并夹到 0~255。</summary>
    private static byte ScaleChannel(byte value, float scale)
    {
        var scaled = value * scale;
        if (scaled <= 0f)
            return 0;
        return scaled >= 255f ? (byte)255 : (byte)scaled;
    }

    /// <summary>亮度系数是否真的需要作用到像素上（1.0 表示原样）。</summary>
    private static bool NeedsScale(float brightness) => MathF.Abs(brightness - 1f) > 0.001f;

    /// <summary>把烘焙出的像素压成剪影：保留轮廓和透明度，颜色一律置黑。</summary>
    private static byte[] ShadowPixels(byte[] pixels)
    {
        var shadow = new byte[pixels.Length];
        for (var offset = 3; offset < pixels.Length; offset += 4)
        {
            if (pixels[offset] != 0)
                shadow[offset] = ShadowAlpha;
        }

        return shadow;
    }

    /// <summary>
    /// 用已经烘焙好的像素直接构造精灵。mesh（glTF）烘焙也走这条路，
    /// 才能和体素共用同一套纹理上传与剪影阴影逻辑。
    /// </summary>
    public static VoxelSprite FromRaster(VoxelRaster raster, float brightness = 1f)
    {
        if (NeedsScale(brightness))
            ScaleBrightness(raster.Pixels, brightness);

        return new VoxelSprite(
            Texture.FromUnitPixels(raster.Width, raster.Height, raster.Pixels),
            Texture.FromPixels(raster.Width, raster.Height, ShadowPixels(raster.Pixels)),
            raster.AnchorX,
            raster.AnchorY);
    }

    /// <summary>只烘焙朝向 0 的像素，不创建纹理，便于离线核对结果。</summary>
    public static VoxelRaster BakePixels(VxlLimb limb, Palette palette, float cellWidth, VplFile? vpl = null)
    {
        var grid = VoxelGrid.FromLimb(limb);
        return Render(grid, 0f, -limb.Bounds[0], -limb.Bounds[1], -limb.Bounds[2], palette, cellWidth, vpl,
            new RenderScratch());
    }

    private static VoxelRaster Render(VoxelGrid grid, float angle, float originX, float originY, float originZ,
        Palette palette, float cellWidth, VplFile? vpl, RenderScratch scratch, float roll = 0f,
        float pitch = 0f, bool groundShadow = false)
    {
        var raster = RenderPixels(grid, angle, originX, originY, originZ, palette,
            cellWidth * Supersample, vpl, scratch, roll, pitch, groundShadow);

        return Supersample == 1 ? raster : Downsample(raster);
    }

    /// <summary>
    /// 超采样倍数。载具在游戏里的体素密度不到 1 体素/像素（0.6 缩放时约 0.84），
    /// 直接按目标尺寸光栅化时同一个像素会被好几个体素争抢、只看最后画上去的那个，
    /// 边缘因此出现断口和锯齿，平面上的色阶也变成明暗噪点。按 2 倍尺寸绘制再做面积平均，
    /// 等于给体素模型开了抗锯齿。α 版固定为 1，保持原有输出逐字节不变。
    /// </summary>
#if NEX_BETA
    private const int Supersample = 2;
#else
    private const int Supersample = 1;
#endif

    /// <summary>按 2×2 面积平均缩回目标尺寸：颜色按覆盖到的样本平均，透明度按全部样本平均。</summary>
    private static VoxelRaster Downsample(VoxelRaster source)
    {
        var width = Math.Max(1, source.Width / Supersample);
        var height = Math.Max(1, source.Height / Supersample);
        var rgba = new byte[width * height * 4];
        var samples = Supersample * Supersample;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var red = 0;
                var green = 0;
                var blue = 0;
                var alpha = 0;
                var covered = 0;

                for (var sy = 0; sy < Supersample; sy++)
                {
                    var sourceY = y * Supersample + sy;
                    if (sourceY >= source.Height)
                        continue;

                    for (var sx = 0; sx < Supersample; sx++)
                    {
                        var sourceX = x * Supersample + sx;
                        if (sourceX >= source.Width)
                            continue;

                        var offset = (sourceY * source.Width + sourceX) * 4;
                        var sampleAlpha = source.Pixels[offset + 3];
                        if (sampleAlpha == 0)
                            continue;

                        red += source.Pixels[offset];
                        green += source.Pixels[offset + 1];
                        blue += source.Pixels[offset + 2];
                        alpha += sampleAlpha;
                        covered++;
                    }
                }

                if (covered == 0)
                    continue;

                var destination = (y * width + x) * 4;
                rgba[destination] = (byte)(red / covered);
                rgba[destination + 1] = (byte)(green / covered);
                rgba[destination + 2] = (byte)(blue / covered);
                rgba[destination + 3] = (byte)(alpha / samples);
            }
        }

        return new VoxelRaster(width, height, rgba,
            MathF.Round(source.AnchorX / Supersample), MathF.Round(source.AnchorY / Supersample));
    }

    /// <param name="roll">
    /// 绕机身纵轴（模型 X 轴，即机头—机尾连线）的滚转角，单位弧度。
    /// 这是在 3D 里把体素真正转过去再投影，不是把烘焙好的贴图错切或压扁：
    /// 机头机尾这条长轴保持不动，左右机翼绕它一上一下，翼面因此出现真实的透视收窄。
    /// </param>
    private static VoxelRaster RenderPixels(VoxelGrid grid, float angle, float originX, float originY, float originZ,
        Palette palette, float cellWidth, VplFile? vpl, RenderScratch scratch, float roll = 0f,
        float pitch = 0f, bool groundShadow = false)
    {
        var scale = cellWidth / VoxelsPerCell;      // 每体素在屏幕上的横向步长
        var rise = scale * 0.5f;                    // (x+y) 每增加 1 的纵向步长（等距 2:1）
        var up = scale * VerticalScale;             // z 每增加 1 的纵向步长（30° 俯角下的竖直投影）

        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        var cosRoll = MathF.Cos(roll);
        var sinRoll = MathF.Sin(roll);
        var cosPitch = MathF.Cos(pitch);
        var sinPitch = MathF.Sin(pitch);
        var centerX = (grid.SizeX - 1) / 2f;
        var centerY = (grid.SizeY - 1) / 2f;
        var centerZ = (grid.SizeZ - 1) / 2f;

        var count = grid.SizeX * grid.SizeY * grid.SizeZ;
        scratch.Ensure(count);

        var screenX = scratch.ScreenX;
        var screenY = scratch.ScreenY;
        var depth = scratch.Depth;
        var shade = scratch.Shade;
        var useVoxelShade = scratch.UseVoxelShade;

        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        // 相机方向 (1,1,1) 与各侧面法线旋转后的点积，决定这一朝向能看到哪两面。
        // 法线要先跟着滚转、再跟着朝向一起转，否则压坡度时机翼外侧的侧面会漏画或重画
        var showPX = FacesCamera(1f, 0f, 0f);
        var showPY = FacesCamera(0f, 1f, 0f);
        var showNX = FacesCamera(-1f, 0f, 0f);
        var showNY = FacesCamera(0f, -1f, 0f);

        // 地面影子只画每个体素柱的顶面，拼起来正好是完整的地面脚印
        if (groundShadow)
            showPX = showPY = showNX = showNY = false;

        var order = scratch.Order;
        order.Clear();

        for (var z = 0; z < grid.SizeZ; z++)
        {
            for (var y = 0; y < grid.SizeY; y++)
            {
                for (var x = 0; x < grid.SizeX; x++)
                {
                    if (!grid.IsSolid(x, y, z))
                        continue;

                    var index = grid.Index(x, y, z);

                    // 先绕机身横轴（模型 Y 轴）抬头/低头：x、z 在机身纵剖面里转，
                    // 起飞抬头、降落压头都靠这一步，两侧机翼不会跟着歪
                    var pitchedX = centerX + (x - centerX) * cosPitch - (z - centerZ) * sinPitch;
                    var pitchedZ = centerZ + (x - centerX) * sinPitch + (z - centerZ) * cosPitch;

                    // 再绕机身纵轴（模型 X 轴）滚转：y、z 在垂直于机头的平面里转，x 不变，
                    // 所以机头机尾始终留在原来的长轴上，只有两侧机翼上下翻
                    var rolledY = centerY + (y - centerY) * cosRoll - (pitchedZ - centerZ) * sinRoll;
                    var rolledZ = centerZ + (y - centerY) * sinRoll + (pitchedZ - centerZ) * cosRoll;

                    // 再按朝向绕模型中心旋转，最后投影：s = (x-y)·scale，v = (x+y)·rise - z·scale
                    var rotatedX = centerX + cos * (pitchedX - centerX) - sin * (rolledY - centerY);
                    var rotatedY = centerY + sin * (pitchedX - centerX) + cos * (rolledY - centerY);

                    screenX[index] = (rotatedX - rotatedY) * scale;
                    // 地面影子：把高度分量从纵向去掉，每个体素柱都落在地面平面上，
                    // 得到的轮廓就是模型从正上方投下来的顶视脚印（旋翼也会包含在内）
                    screenY[index] = groundShadow
                        ? (rotatedX + rotatedY) * rise
                        : (rotatedX + rotatedY) * rise - rolledZ * up;

                    // 视线方向在旋转后的坐标里仍是 (1,1,1)，沿该方向的和越大越靠近相机
                    depth[index] = rotatedX + rotatedY + rolledZ;

                    if (screenX[index] < minX) minX = screenX[index];
                    if (screenX[index] > maxX) maxX = screenX[index];
                    if (screenY[index] < minY) minY = screenY[index];
                    if (screenY[index] > maxY) maxY = screenY[index];

#if NEX_BETA
                    // 包围盒仍计入全部实体。没有任何朝向相机的外露面时，跳过光照和排序。
                    if (!groundShadow && grid.IsSolid(x, y, z + 1)
                        && (!showPX || grid.IsSolid(x + 1, y, z))
                        && (!showPY || grid.IsSolid(x, y + 1, z))
                        && (!showNX || grid.IsSolid(x - 1, y, z))
                        && (!showNY || grid.IsSolid(x, y - 1, z)))
                        continue;
#endif
                    // 阴影只读取覆盖率，无需计算光照。
                    if (!groundShadow)
                        shade[index] = VoxelShade(grid, index, x, y, z, cos, sin, cosRoll, sinRoll,
                            out useVoxelShade[index]);

                    order.Add(index);
                }
            }
        }

        if (order.Count == 0)
            throw new InvalidDataException("体素网格为空，无法烘焙");

        // 面比体素中心更大：顶面半宽 scale，侧面还要叠加 z 方向的 scale，统一留出裕量
        var padding = (int)MathF.Ceiling(scale * 2f) + 2;
        var width = (int)MathF.Ceiling(maxX - minX) + 1 + padding * 2;
        var height = (int)MathF.Ceiling(maxY - minY) + 1 + padding * 2;
        var rgba = new byte[width * height * 4];

        var offsetX = padding - minX;
        var offsetY = padding - minY;

        // 体素空间三个轴向经「抬头 → 滚转 → 朝向旋转 → 等距投影」后在屏幕上的增量。
        // 几次旋转把 X、Y、Z 搅在一起，投影出来的边向量因此不再是水平/竖直的，
        // 侧面的竖向边（ez）也跟着斜过来——这正是抬头、压坡度、机身侧转的真实投影。
        (float X, float Y) Axis(float vx, float vy, float vz)
        {
            var ax = vx * cosPitch - vz * sinPitch;
            var az = vx * sinPitch + vz * cosPitch;
            var ay = vy * cosRoll - az * sinRoll;
            var rz = vy * sinRoll + az * cosRoll;
            var rx = cos * ax - sin * ay;
            var ry = sin * ax + cos * ay;
            return ((rx - ry) * scale, (rx + ry) * rise - rz * up);
        }

        var (exX, exY) = Axis(1f, 0f, 0f);
        var (eyX, eyY) = Axis(0f, 1f, 0f);
        var (ezX, ezY) = Axis(0f, 0f, 1f);

        // 地面影子的高度方向已经被压平：侧面会退化成零面积，直接把竖向边也压成 0
        if (groundShadow)
        {
            ezX = 0f;
            ezY = 0f;
        }

        // 面自身的法线亮度：平壁、薄板一律用它，保证侧面明暗正确。
        // 这些面法线同样是转到相机空间后再打光，八个朝向看到的是同一盏灯
        var shadeTop = Shade(0f, 0f, 1f, cos, sin, cosRoll, sinRoll);
        var shadePX = Shade(1f, 0f, 0f, cos, sin, cosRoll, sinRoll);
        var shadePY = Shade(0f, 1f, 0f, cos, sin, cosRoll, sinRoll);
        var shadeNX = Shade(-1f, 0f, 0f, cos, sin, cosRoll, sinRoll);
        var shadeNY = Shade(0f, -1f, 0f, cos, sin, cosRoll, sinRoll);

        bool FacesCamera(float nx, float ny, float nz)
        {
            RotateNormal(nx, ny, nz, cos, sin, cosRoll, sinRoll, out var vx, out var vy, out var vz);
            return vx + vy + vz > 0.001f;
        }

        // 亮度档位到颜色的换算走调色板查表：原版靠挪索引压暗，颜色不会褪成灰。
        // 有 .vpl 时直接用原版编好的明暗表，没有才退回按色带切分算出来的表
        var shadeTable = groundShadow ? null : scratch.SharedShades ?? Shades(palette, vpl);

        // 由远到近绘制，保证近处的面覆盖远处的面。
        // 等距投影下很多体素的深度和相同，只比深度的话同深度的面谁先谁后完全由排序实现决定，
        // 侧面之间会出现闪烁式的穿插；补上高度与列序做次序，遮挡关系就稳定且可复现
        var sizeXY = grid.SizeX * grid.SizeY;
        scratch.SizeXY = sizeXY;
        if (!groundShadow)
            order.Sort(scratch.OrderComparison);

        foreach (var index in order)
        {
            var colorIndex = grid.GetColorAt(index);
            if (colorIndex == 0)
                continue;

            // 有自带法线（或处在转角曲面）时整个体素用同一个亮度，与原版「一个体素一个色」一致
            var flat = !groundShadow && useVoxelShade[index];
            var voxelShade = shade[index];
            var topShade = flat ? voxelShade : shadeTop;
            var pxShade = flat ? voxelShade : shadePX;
            var pyShade = flat ? voxelShade : shadePY;
            var nxShade = flat ? voxelShade : shadeNX;
            var nyShade = flat ? voxelShade : shadeNY;

            (byte R, byte G, byte B) FaceColor(int level)
                => shadeTable is null ? default : shadeTable[colorIndex * ShadeLevels + level];

            var x = index % grid.SizeX;
            var y = index % sizeXY / grid.SizeX;
            var z = index / sizeXY;

            var centerSx = screenX[index] + offsetX;
            var centerSy = screenY[index] + offsetY;

            // 顶面(+z)：等距视角下永远朝上，只在上一格为空时绘制
            if (!grid.IsSolid(x, y, z + 1))
            {
                Fill(rgba, width, height,
                    centerSx - exX * 0.5f - eyX * 0.5f,
                    centerSy - exY * 0.5f - eyY * 0.5f,
                    exX, exY, eyX, eyY,
                    FaceColor(topShade));
            }

            // 侧面：只在朝相机、且对应方向没有邻居时绘制
            if (showPX && !grid.IsSolid(x + 1, y, z))
            {
                Fill(rgba, width, height,
                    centerSx + exX * 0.5f - eyX * 0.5f,
                    centerSy + exY * 0.5f - eyY * 0.5f,
                    eyX, eyY, ezX, ezY,
                    FaceColor(pxShade));
            }

            if (showPY && !grid.IsSolid(x, y + 1, z))
            {
                Fill(rgba, width, height,
                    centerSx + eyX * 0.5f - exX * 0.5f,
                    centerSy + eyY * 0.5f - exY * 0.5f,
                    exX, exY, ezX, ezY,
                    FaceColor(pyShade));
            }

            if (showNX && !grid.IsSolid(x - 1, y, z))
            {
                Fill(rgba, width, height,
                    centerSx - exX * 0.5f + eyX * 0.5f,
                    centerSy - exY * 0.5f + eyY * 0.5f,
                    -eyX, -eyY, ezX, ezY,
                    FaceColor(nxShade));
            }

            if (showNY && !grid.IsSolid(x, y - 1, z))
            {
                Fill(rgba, width, height,
                    centerSx - eyX * 0.5f + exX * 0.5f,
                    centerSy - eyY * 0.5f + exY * 0.5f,
                    -exX, -exY, ezX, ezY,
                    FaceColor(nyShade));
            }
        }

        // 锚点：原点在图片中的位置，绘制时用它把模型原点对准地格中心。
        // 原点要和体素走同一套抬头 + 滚转 + 朝向旋转，姿态变化时整机才不会在屏幕上移位
        var originPitchedX = centerX + (originX - centerX) * cosPitch - (originZ - centerZ) * sinPitch;
        var originPitchedZ = centerZ + (originX - centerX) * sinPitch + (originZ - centerZ) * cosPitch;
        var originRolledY = centerY + (originY - centerY) * cosRoll - (originPitchedZ - centerZ) * sinRoll;
        var originRolledZ = centerZ + (originY - centerY) * sinRoll + (originPitchedZ - centerZ) * cosRoll;

        var rotatedOriginX = centerX + cos * (originPitchedX - centerX) - sin * (originRolledY - centerY);
        var rotatedOriginY = centerY + sin * (originPitchedX - centerX) + cos * (originRolledY - centerY);
        var anchorX = MathF.Round((rotatedOriginX - rotatedOriginY) * scale + offsetX);
        var anchorY = MathF.Round((rotatedOriginX + rotatedOriginY) * rise
            - (groundShadow ? 0f : originRolledZ * up) + offsetY);

        return new VoxelRaster(width, height, rgba, anchorX, anchorY);
    }

    /// <summary>
    /// 单次烘焙中所有朝向复用的临时缓冲。
    ///
    /// 一个朝向都要为每个体素准备投影坐标、深度和亮度，体素网格大时这些数组可达数 MB；
    /// 一辆载具 32 个朝向 × 车体/炮塔/炮管 × 多个载具，一次性分配会直接把 GC 打满，
    /// 启动阶段的大部分停顿就来自这里。按最大网格容量复用一份后，
    /// 分配次数从「数组 × 朝向」降到「数组 × 一次烘焙」，渲染结果完全不变。
    ///
    /// 排序委托也挂在缓冲上：原来的 lambda 每个朝向都会捕获局部变量而新分配一次。
    /// </summary>
    private sealed class RenderScratch
    {
        public float[] ScreenX = Array.Empty<float>();
        public float[] ScreenY = Array.Empty<float>();
        public float[] Depth = Array.Empty<float>();
        public int[] Shade = Array.Empty<int>();
        public bool[] UseVoxelShade = Array.Empty<bool>();
        public readonly List<int> Order = new();
        public readonly Comparison<int> OrderComparison;

        /// <summary>当前网格一层（x×y）的体素数，排序时用来把索引换算成高度。</summary>
        public int SizeXY = 1;

        public readonly (byte R, byte G, byte B)[]? SharedShades;
        public RenderScratch((byte R, byte G, byte B)[]? shades = null)
        {
            SharedShades = shades;
            OrderComparison = CompareOrder;
        }

        public void Ensure(int count)
        {
            if (ScreenX.Length >= count)
                return;

            var capacity = Math.Max(count, 16);
            ScreenX = new float[capacity];
            ScreenY = new float[capacity];
            Depth = new float[capacity];
            Shade = new int[capacity];
            UseVoxelShade = new bool[capacity];
        }

        /// <summary>先按深度，再按高度与列序：同深度体素之间的遮挡顺序固定且可复现。</summary>
        private int CompareOrder(int a, int b)
        {
            var compare = Depth[a].CompareTo(Depth[b]);
            if (compare != 0)
                return compare;

            var byHeight = (a / SizeXY).CompareTo(b / SizeXY);
            return byHeight != 0 ? byHeight : a.CompareTo(b);
        }
    }

    /// <summary>
    /// 逐体素亮度档位。优先用 VXL 里存着的法线——原版就是查表拿法线的；
    /// 没有法线记录时退回按几何形状推算：把六个方向里「邻居为空」的方向相加得到外法线。
    /// 只有相邻两个方向同时为空（真正的转角/曲面边缘）时这个和才是有意义的斜法线，
    /// 用它做明暗过渡自然；若是「一正一反」相互抵消（一格厚的薄板、裙板），
    /// 求和结果会退化成某个单轴，此时整个体素不使用体素亮度，改用该面自身的法线。
    /// </summary>
    private static int VoxelShade(VoxelGrid grid, int index, int x, int y, int z,
        float cos, float sin, float cosRoll, float sinRoll, out bool useVoxelShade)
    {
        if (grid.TryGetNormalAt(index, out var storedX, out var storedY, out var storedZ))
        {
            useVoxelShade = true;
            return Shade(storedX, storedY, storedZ, cos, sin, cosRoll, sinRoll);
        }

        var nx = 0f;
        var ny = 0f;
        var nz = 0f;

        if (!grid.IsSolid(x + 1, y, z)) nx += 1f;
        if (!grid.IsSolid(x - 1, y, z)) nx -= 1f;
        if (!grid.IsSolid(x, y + 1, z)) ny += 1f;
        if (!grid.IsSolid(x, y - 1, z)) ny -= 1f;
        if (!grid.IsSolid(x, y, z + 1)) nz += 1f;
        if (!grid.IsSolid(x, y, z - 1)) nz -= 1f;

        var length = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        useVoxelShade = length >= 1.2f;

        if (!useVoxelShade)
            return 0; // 调用方不会用到这个值

        return Shade(nx / length, ny / length, nz / length, cos, sin, cosRoll, sinRoll);
    }

    /// <summary>
    /// 把模型空间的法线转到相机空间：先跟体素一起绕机身纵轴滚转，再按朝向绕 Z 轴旋转。
    /// 两步都做完之后，视线方向仍是 (1,1,1)，光照方向也仍是同一个。
    /// </summary>
    private static void RotateNormal(float nx, float ny, float nz, float cos, float sin,
        float cosRoll, float sinRoll, out float x, out float y, out float z)
    {
        // 绕 X 轴滚转：机头方向的分量不动
        var rolledY = ny * cosRoll - nz * sinRoll;
        var rolledZ = ny * sinRoll + nz * cosRoll;

        // 绕 Z 轴按朝向旋转
        x = cos * nx - sin * rolledY;
        y = sin * nx + cos * rolledY;
        z = rolledZ;
    }

    /// <summary>
    /// 原版光照公式：法线随朝向转到相机空间后，先算直射项（法线与光向的点积），
    /// 再算高光项（法线与「光向 + 视向」半角向量的点积，按 3 为分母做 Fresnel 式衰减），
    /// 两项只取正值相加，乘 16 得到 .vpl 的明暗档位。原版 32 档就是这样一一对应的，
    /// 曲面因此呈现硬朗的分级色带，而不是平滑渐变。
    /// </summary>
    private static int Shade(float nx, float ny, float nz, float cos, float sin,
        float cosRoll = 0f, float sinRoll = 0f)
    {
        // 与顶点相同的旋转（滚转 + 绕模型中心按朝向旋转），保证光照和模型一起转
        RotateNormal(nx, ny, nz, cos, sin, cosRoll, sinRoll, out var rotatedX, out var rotatedY, out var rotatedZ);

        var diffuse = MathF.Max(0f, rotatedX * SceneLight.DirectionX + rotatedY * SceneLight.DirectionY
            + rotatedZ * SceneLight.DirectionZ);

        var half = rotatedX * SceneLight.HalfX + rotatedY * SceneLight.HalfY + rotatedZ * SceneLight.HalfZ;
        var specular = MathF.Max(0f,
            half / (SceneLight.Alpha - (SceneLight.Alpha - 1f) * half));

        var section = (int)(SceneLight.LevelScale * (diffuse + specular));
        if (section < 0) section = 0;
        if (section > ShadeLevels - 1) section = ShadeLevels - 1;
        return section;
    }

    /// <summary>
    /// 填充由角点与两条边向量定义的平行四边形（像素空间）。
    /// 用像素中心反解 (a, b) 坐标，a、b 落在 [0,1] 内即命中；两端各放半像素，
    /// 让同一平面上的相邻面严丝合缝。
    /// </summary>
    private static void Fill(byte[] rgba, int width, int height,
        float cornerX, float cornerY, float e1x, float e1y, float e2x, float e2y,
        (byte R, byte G, byte B) color)
    {
        var determinant = e1x * e2y - e1y * e2x;
        if (MathF.Abs(determinant) < 1e-4f)
            return;

        var minPx = (int)MathF.Floor(MathF.Min(MathF.Min(cornerX, cornerX + e1x), MathF.Min(cornerX + e2x, cornerX + e1x + e2x)));
        var maxPx = (int)MathF.Ceiling(MathF.Max(MathF.Max(cornerX, cornerX + e1x), MathF.Max(cornerX + e2x, cornerX + e1x + e2x)));
        var minPy = (int)MathF.Floor(MathF.Min(MathF.Min(cornerY, cornerY + e1y), MathF.Min(cornerY + e2y, cornerY + e1y + e2y)));
        var maxPy = (int)MathF.Ceiling(MathF.Max(MathF.Max(cornerY, cornerY + e1y), MathF.Max(cornerY + e2y, cornerY + e1y + e2y)));

        if (minPx < 0) minPx = 0;
        if (minPy < 0) minPy = 0;
        if (maxPx >= width) maxPx = width - 1;
        if (maxPy >= height) maxPy = height - 1;

        var toleranceA = 0.5f / MathF.Max(1f, MathF.Sqrt(e1x * e1x + e1y * e1y));
        var toleranceB = 0.5f / MathF.Max(1f, MathF.Sqrt(e2x * e2x + e2y * e2y));

        var r = color.R;
        var g = color.G;
        var b = color.B;

        for (var py = minPy; py <= maxPy; py++)
        {
            for (var px = minPx; px <= maxPx; px++)
            {
                var dx = px + 0.5f - cornerX;
                var dy = py + 0.5f - cornerY;

                var a = (dx * e2y - dy * e2x) / determinant;
                var t = (e1x * dy - e1y * dx) / determinant;

                if (a < -toleranceA || a > 1f + toleranceA || t < -toleranceB || t > 1f + toleranceB)
                    continue;

                var offset = (py * width + px) * 4;
                rgba[offset] = r;
                rgba[offset + 1] = g;
                rgba[offset + 2] = b;
                rgba[offset + 3] = 255;
            }
        }
    }

    /// <summary>烘焙用的体素网格：从肢体构建，保留实心体素、颜色索引和体素自带的法线序号。</summary>
    private sealed class VoxelGrid
    {
        private readonly bool[] _solid;
        private readonly byte[] _colors;
        private readonly byte[] _normals;
        private readonly int _normalType;

        private VoxelGrid(int sizeX, int sizeY, int sizeZ, int normalType)
        {
            SizeX = sizeX;
            SizeY = sizeY;
            SizeZ = sizeZ;
            _normalType = normalType;

            var count = sizeX * sizeY * sizeZ;
            _solid = new bool[count];
            _colors = new byte[count];
            _normals = new byte[count];
        }

        public int SizeX { get; }

        public int SizeY { get; }

        public int SizeZ { get; }

        public static VoxelGrid FromLimb(VxlLimb limb)
        {
            var grid = new VoxelGrid(limb.SizeX, limb.SizeY, limb.SizeZ, limb.NormalType);
            for (var z = 0; z < limb.SizeZ; z++)
            {
                for (var y = 0; y < limb.SizeY; y++)
                {
                    for (var x = 0; x < limb.SizeX; x++)
                    {
                        if (!limb.IsSolid(x, y, z))
                            continue;

                        var index = grid.Index(x, y, z);
                        grid._solid[index] = true;
                        grid._colors[index] = limb.GetColor(x, y, z);
                        grid._normals[index] = limb.GetNormal(x, y, z);
                    }
                }
            }

            return grid;
        }

#if NEX_BETA
        public void AppendTo(System.Security.Cryptography.IncrementalHash hash)
        {
            ReadOnlySpan<int> shape = [SizeX, SizeY, SizeZ, _normalType];
            hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(shape));
            hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(_solid.AsSpan()));
            hash.AppendData(_colors);
            hash.AppendData(_normals);
        }

        public VoxelGrid GroundFootprint()
        {
            var result = new VoxelGrid(SizeX, SizeY, 1, _normalType);
            int plane = SizeX * SizeY;
            for (int z = 0; z < SizeZ; z++)
            for (int xy = 0; xy < plane; xy++)
            {
                int i = z * plane + xy;
                if (!_solid[i]) continue;

                // 零色体素参与包围盒，但不着色。只要任一段暴露的顶面非零，整列就有投影。
                result._solid[xy] = true;
                if (_colors[i] != 0 && (z + 1 == SizeZ || !_solid[i + plane]))
                    result._colors[xy] = _colors[i];
            }
            return result;
        }
#endif

        public int Index(int x, int y, int z) => (z * SizeY + y) * SizeX + x;

        public bool IsSolid(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= SizeX || y >= SizeY || z >= SizeZ)
                return false;

            return _solid[Index(x, y, z)];
        }

        public byte GetColorAt(int index) => _colors[index];

        /// <summary>取体素自带的法线；没有记录（序号超出法线表）时返回 false。</summary>
        public bool TryGetNormalAt(int index, out float x, out float y, out float z)
            => VxlNormals.TryGet(_normalType, _normals[index], out x, out y, out z);
    }
}

/// <summary>烘焙出的 RGBA 像素与锚点，不涉及显卡资源。</summary>
public readonly struct VoxelRaster
{
    public VoxelRaster(int width, int height, byte[] pixels, float anchorX, float anchorY)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
        AnchorX = anchorX;
        AnchorY = anchorY;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public float AnchorX { get; }

    public float AnchorY { get; }
}

