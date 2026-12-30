using System;
using Nex.Engine.Native;

namespace Nex.Engine;

/// <summary>Direct3D 纹理对象。</summary>
public sealed class Texture : IDisposable
{
    private int _id;

    private Texture(int id, int width, int height, (int Left, int Top, int Right, int Bottom) opaqueBounds)
    {
        _id = id;
#if NEX_BETA
        _owner.TrackTexture(id, this);
#endif
        Width = width;
        Height = height;
        OpaqueBounds = opaqueBounds;
    }

    public int Id => _id;

    public int Width { get; }

    public int Height { get; }

    /// <summary>
    /// 不透明像素的包围盒（纹理像素坐标，右/下为开区间）。SHP 与体素精灵的画布四周
    /// 都有大片透明留白，点选单位时要用这块「真正画出来的部分」，不能拿整张画布算。
    /// 整张全透明时退化为整块画布，避免出现零尺寸的命中框。
    /// </summary>
    public (int Left, int Top, int Right, int Bottom) OpaqueBounds { get; }

    public static Texture FromFile(string path)
    {
        var image = PngDecoder.Decode(path);
        return FromPixels(image.Width, image.Height, image.Rgba);
    }

    // 只有需要拾取的主体保存一位透明度。地表、阴影和特效不保留额外副本。
#if NEX_BETA
    public PixelCoverage? Coverage { get; private set; }
#endif
    public static Texture FromUnitPixels(int width, int height, byte[] rgba)
    {
        var texture = FromPixels(width, height, rgba);
#if NEX_BETA
        texture.Coverage = new PixelCoverage(width, height, rgba);
#endif
        return texture;
    }

    public static Texture FromUnitFile(string path)
    {
        var image = PngDecoder.Decode(path);
        return FromUnitPixels(image.Width, image.Height, image.Rgba);
    }

    private readonly DxRenderer _owner = DxRenderer.Current;
    public static Texture FromTiledPixels(int width, int height, byte[] rgba)
        => Upload(width, height, rgba, 1);
    public static Texture FromPixels(int width, int height, byte[] rgba)
        => Upload(width, height, rgba, 0);
    private static Texture Upload(int width, int height, byte[] rgba, int sampler)
        => new(DxRenderer.Current.Upload(width, height, rgba, sampler), width, height, ComputeOpaqueBounds(width, height, rgba));
    // UI and scaled sprites share clamped linear sampling in every configuration.
    public static Texture FromLinearPixels(int width, int height, byte[] rgba)
        => Upload(width, height, rgba, DxRenderer.LinearSprite);
#if NEX_BETA
    public void SetMaterial(SceneMaterial kind,float weight) => _owner.SetMaterial(Id,kind,weight);

    // Baked ground has no picking bounds. Avoid scanning its full alpha plane on the render thread.
    // One-shot and streamed terrain both need upright UVs and the original
    // alpha if an optional shader falls back to an ordinary sprite.
    private static Texture CreateGround(int width, int height, byte[]? rgba, bool linear)
        => new(DxRenderer.Current.Upload(width, height, rgba, linear ? DxRenderer.LinearSprite : 0),
            width, height, (0,0,width,height));
    public static Texture FromLinearGround(int width, int height, byte[] rgba)
        => CreateGround(width, height, rgba, true);
    public static Texture FromGround(int width, int height, byte[] rgba)
        => CreateGround(width, height, rgba, false);

    // 只有最后一行上传完成才移交所有权，中途换图也可以安全释放。
    public void RefreshSurface(byte[] rgba){if(rgba.Length!=Width*Height*4)throw new ArgumentException();_owner.UploadGroundRows(Id,Width,0,Height,rgba);}

    // RGBA 地表的局部更新。源行紧排，允许传入比有效区域大的池化缓冲区。
    public void RefreshGroundRegion(int x,int y,int width,int height,byte[] rgba)
    {
        if(x<0||y<0||width<=0||height<=0||width>Width-x||height>Height-y||
            rgba.Length<checked(width*height*4))
            throw new ArgumentException("地表更新范围或像素长度无效");
        _owner.UploadGroundRegion(Id,x,y,width,height,rgba);
    }

    public sealed class GroundUpload : IDisposable
    {
        private Texture? _target;
        private int _row;
        public GroundUpload(int width, int height, bool linear=false)
        {
            _target = CreateGround(width, height, null, linear);
        }

        public Texture? Advance(byte[] rgba, int maxBytes)
        {
            var t = _target ?? throw new ObjectDisposedException(nameof(GroundUpload));
            int stride = checked(t.Width * 4);
            if (rgba.Length != checked(stride * t.Height) || maxBytes < stride)
                throw new ArgumentException("地表纹理或上传预算不匹配");
            int count = Math.Min(t.Height - _row, maxBytes / stride);
            t._owner.UploadGroundRows(t.Id, t.Width, _row, count, rgba);
            _row += count;
            if (_row < t.Height) return null;
            _target = null;
            return t;
        }
        public void Dispose() { _target?.Dispose(); _target = null; }
    }

    internal static Texture FromShadow(int width, int height, byte[] alpha)
    {
        int id = DxRenderer.Current.UploadShadow(width, height, alpha);
        int left = width, right = -1, top = height, bottom = -1;
        for (int y = 0; y < height; y++)
        {
            var row = alpha.AsSpan(y * width, width);
            int x = row.IndexOfAnyInRange((byte)13, byte.MaxValue);
            if (x < 0) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, row.LastIndexOfAnyInRange((byte)13, byte.MaxValue));
            top = Math.Min(top, y);
            bottom = y;
        }
        return new Texture(id, width, height, right < 0 ? (0, 0, width, height) : (left, top, right + 1, bottom + 1));
    }

    // Whole-sheet bounds for terrain effects. Selectable sprites retain their alpha bounds.
    public static Texture FromBc7(Formats.Bc7Dds dds, bool tiled = false)
        => new(DxRenderer.Current.UploadBc7(dds,tiled ? 1 : 0),dds.Width,dds.Height,(0,0,dds.Width,dds.Height));

    // Padded sprite atlases and single deposits can filter without crossing frame boundaries.
    public static Texture FromLinearBc7(Formats.Bc7Dds dds)
        => new(DxRenderer.Current.UploadBc7(dds,DxRenderer.LinearSprite),dds.Width,dds.Height,(0,0,dds.Width,dds.Height));

    // 旧剪影把所有非零 alpha 映射到 132，故命中包围盒按原图 alpha >= 1 计算。
    internal Texture Silhouette(byte[] sourcePixels)
        => new(_owner.Silhouette(_id), Width, Height, ComputeOpaqueBounds(Width, Height, sourcePixels, 1));
#endif

    public static Texture CaptureScreen(int width, int height)
    {
        var texture = new Texture(DxRenderer.Current.Upload(width, height, null, 2), width, height, (0, 0, width, height));
        texture.RecaptureScreen();
        return texture;
    }
    public void RecaptureScreen()
    {
        if (_id != 0) _owner.Capture(_id);
    }

    /// <summary>扫描一次像素，求出所有非透明像素的包围盒；上传纹理时顺手算好，点选就不必每帧扫图。</summary>
    private static (int Left, int Top, int Right, int Bottom) ComputeOpaqueBounds(int width, int height, byte[] rgba, byte threshold = 13)
    {
#if NEX_BETA
        // 在小端平台，RGBA 的最高字节就是透明度。用无符号区间查找保留原先 alpha > 12 的阈值。
        if (BitConverter.IsLittleEndian)
        {
            uint visible = (uint)threshold << 24;
            var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(rgba.AsSpan(0, width * height * 4));
            int first = pixels.IndexOfAnyInRange(visible, uint.MaxValue);
            if (first < 0) return (0, 0, width, height);
            int last = pixels.LastIndexOfAnyInRange(visible, uint.MaxValue);
            int y0 = first / width, y1 = last / width;
            int x0 = first % width, x1 = last % width;
            // 上下界已确定，每行只查当前左右边界外的部分。首尾行的左右端可能交错。
            for (int y = y0; y <= y1 && (x0 > 0 || x1 < width - 1); y++)
            {
                var row = pixels.Slice(y * width, width);
                if (x0 > 0)
                {
                    int x = row[..x0].IndexOfAnyInRange(visible, uint.MaxValue);
                    if (x >= 0) x0 = x;
                }
                if (x1 < width - 1)
                {
                    int x = row[(x1 + 1)..].LastIndexOfAnyInRange(visible, uint.MaxValue);
                    if (x >= 0) x1 += x + 1;
                }
            }
            return (x0, y0, x1 + 1, y1 + 1);
        }
#endif
        var left = width;
        var top = height;
        var right = -1;
        var bottom = -1;

        for (var y = 0; y < height; y++)
        {
            var rowStart = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                // 极淡的半透明边缘不算可见像素
                if (rgba[rowStart + x * 4 + 3] < threshold)
                    continue;

                if (x < left)
                    left = x;
                if (x > right)
                    right = x;
                if (y < top)
                    top = y;
                bottom = y;
            }
        }

        return right < left ? (0, 0, width, height) : (left, top, right + 1, bottom + 1);
    }

    public void Dispose()
    {
        if (_id == 0)
            return;

        _owner.Drop(_id);
        _id = 0;
    }
}
