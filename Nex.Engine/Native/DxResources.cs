using System;
using System.Collections.Generic;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    private const int MaxViews = 131072;
    private readonly Views _rtv, _dsv, _srv, _samplers;
    private readonly ID3D12DescriptorHeap[] _visible;
    private readonly Dictionary<int, Picture> _images = new();
    private readonly Stack<int> _recycled = new();
    private int _next, _viewCount;

    private sealed class Views
    {
        internal readonly ID3D12DescriptorHeap Heap;
        private readonly CpuDescriptorHandle _cpu;
        private readonly GpuDescriptorHandle _gpu;
        private readonly uint _stride;
        internal Views(DxRenderer dx, DescriptorHeapType type, uint count, bool visible = false)
        {
            Heap = dx.Own(dx._device.CreateDescriptorHeap(new DescriptorHeapDescription(type, count,
                visible ? DescriptorHeapFlags.ShaderVisible : DescriptorHeapFlags.None)));
            _stride = dx._device.GetDescriptorHandleIncrementSize(type);
            _cpu = Heap.GetCPUDescriptorHandleForHeapStart();
            if (visible) _gpu = Heap.GetGPUDescriptorHandleForHeapStart();
        }
        internal CpuDescriptorHandle Cpu(int i) => new(_cpu, i, _stride);
        internal GpuDescriptorHandle Gpu(int i) => new(_gpu, i, _stride);
    }

    // 每个交换链缓冲区独占自己的上传页和待释放资源。只有围栏完成后才能覆盖。
    private sealed class Page : IDisposable
    {
        internal readonly ID3D12Resource Buffer;
        internal readonly int Capacity;
        internal readonly byte* Data;
        internal readonly ulong Address;
        internal Page(ID3D12Device device, int bytes)
        {
            Capacity = Math.Max(4 << 20, bytes);
            Buffer = device.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer((ulong)Capacity), ResourceStates.GenericRead);
            Address = Buffer.GPUVirtualAddress;
            Data = Buffer.Map<byte>(0);
        }
        public void Dispose() { Buffer.Unmap(0); Buffer.Dispose(); }
    }
    private sealed class Frame(ID3D12Device device) : IDisposable
    {
        internal readonly ID3D12CommandAllocator Allocator = device.CreateCommandAllocator(CommandListType.Direct);
        internal readonly List<IDisposable> Pending = new();
        private readonly List<Page> _pages = new();
        private int _page, _end, _peakPages, _frames;
        internal ulong Serial;
        internal long Used;
        internal Page Allocate(int size, int align, out int offset)
        {
            offset = (_end + align - 1) & -align;
            while (_page < _pages.Count && _pages[_page].Capacity - offset < size)
            {
                _page++;
                offset = 0;
            }
            if (_page == _pages.Count) _pages.Add(new Page(device, size));
            _end = offset + size;
            Used += size;
            return _pages[_page];
        }
        internal void Retire()
        {
            foreach (var resource in Pending) resource.Dispose();
            Pending.Clear();
        }
        internal void Reset()
        {
            Retire();
            Allocator.Reset();
            // Reset runs after the fence. Retain one spare page above recent peak
            // demand, and retire at most one unused loading page per frame.
            _peakPages = Math.Max(_peakPages, _page + 1);
            if (++_frames >= 60)
            {
                if (_pages.Count > _peakPages + 1)
                {
                    _pages[^1].Dispose();
                    _pages.RemoveAt(_pages.Count - 1);
                }
                else
                {
                    _frames = _peakPages = 0;
                }
            }
            _page = _end = 0;
            Used = 0;
        }
        public void Dispose()
        {
            Retire();
            foreach (var page in _pages) page.Dispose();
            Allocator.Dispose();
        }
    }

    private void LimitUploads()
    {
        // 关卡载入时可能一次提交数千张纹理。只在两次独立上传之间切分命令列表。
        if (_frame.Used < (64 << 20)) return;
        Submit(false);
        Begin(false);
    }

    // 线性采样的精灵与屏幕拷贝共用 LinearClamp 描述符，前者保持正向 UV 和原始透明度。
    internal const int LinearSprite = 3;
    internal sealed class Picture : IDisposable
    {
        private readonly DxRenderer _owner;
        internal readonly ID3D12Resource Resource;
        internal readonly int Sampler;
        internal readonly bool IsScreen;
#if NEX_BETA
        internal System.Numerics.Vector2 Tone;
#endif
        // 同一张点采样贴图最多有一个剪影视图。两个纹理句柄分别在所属帧的围栏完成后释放。
        internal int SilhouetteId { get; private set; }
        private int _references = 1;
        internal void AttachSilhouette(int id)
        {
            if (Sampler != 0 || SilhouetteId != 0) throw new InvalidOperationException();
            SilhouetteId = id;
            _references++;
        }
        internal readonly GpuDescriptorHandle View;
        internal int Slot => _slot;
        private readonly int _slot;
        private readonly Stack<(ID3D12Heap, ulong)>? _pool;
        private readonly (ID3D12Heap, ulong) _block;
        internal Picture(DxRenderer owner, ID3D12Resource resource, int sampler,
            Stack<(ID3D12Heap, ulong)>? pool = null, (ID3D12Heap, ulong) block = default, bool shadow = false)
        {
            _owner = owner; Resource = resource;
            IsScreen = sampler == 2;
            Sampler = sampler == LinearSprite ? 2 : sampler;
            _pool = pool; _block = block;
            if (!owner._recycled.TryPop(out _slot)) _slot = owner._viewCount++;
            if (_slot >= MaxViews) { resource.Dispose(); throw new InvalidOperationException("纹理描述符不足"); }
            ShaderResourceViewDescription? view = null;
            if (shadow)
            {
                // R8 只存覆盖率。SRV 将 RGB 映射到常量零，A 读取分量 0，保留线性采样。
                const uint zero = 4;
                view = new ShaderResourceViewDescription
                {
                    Format = Format.R8_UNorm, ViewDimension = ShaderResourceViewDimension.Texture2D,
                    Shader4ComponentMapping = (1u << 12) | zero | (zero << 3) | (zero << 6),
                    Texture2D = new Texture2DShaderResourceView { MipLevels = 1 }
                };
            }
            owner._device.CreateShaderResourceView(resource, view, owner._srv.Cpu(_slot));
            View = owner._srv.Gpu(_slot);
        }
        public void Dispose()
        {
            if (--_references != 0) return;
            Resource.Dispose();
            _owner._recycled.Push(_slot);
            _pool?.Push(_block);
        }
    }

    // 小图使用 4 KiB 对齐，按实际分配大小分组，避免每张精灵独占一块 64 KiB 堆。
    private readonly Dictionary<ulong, Stack<(ID3D12Heap, ulong)>> _pools = new();
    // 体素车体与地面阴影每个方向各一张。中等尺寸也按设备返回的实际大小分池，
    // 保留标准 64 KiB 对齐；超过 512 KiB 的纹理单独分配，不长期占用池内存。
    private readonly Dictionary<(int Width, int Height, Format Format), (ulong Size, ulong Alignment)> _textureSizes = new();

    private Picture AllocateImage(int w, int h, int sampler, ResourceStates state, Format format = Rgba)
    {
        var desc = ResourceDescription.Texture2D(format, (uint)w, (uint)h, 1, 1);
        if ((long)w * h <= 512 * 1024 / 4)
        {
            if (!_textureSizes.TryGetValue((w, h, format), out var allocation))
            {
                if (((w + 31) / 32) * ((h + 31) / 32) <= 16)
                    desc.Alignment = 4096;
                var info = _device.GetResourceAllocationInfo([desc]);
                if (desc.Alignment != 0 && info.Alignment != 4096)
                {
                    desc.Alignment = 0;
                    info = _device.GetResourceAllocationInfo([desc]);
                }
                if ((info.Alignment is 4096 or 65536) && info.SizeInBytes is > 0 and <= (512 << 10)
                    && info.SizeInBytes % info.Alignment == 0)
                    allocation = (info.SizeInBytes, info.Alignment);
                _textureSizes.Add((w, h, format), allocation);
            }
            ulong size = allocation.Size;
            if (size != 0)
            {
                desc.Alignment = allocation.Alignment;
                if (!_pools.TryGetValue(size, out var pool)) _pools.Add(size, pool = new());
                if (!pool.TryPop(out var slot))
                {
                    const ulong bytes = 4 << 20;
                    var heap = Own(_device.CreateHeap<ID3D12Heap>(new HeapDescription(bytes, HeapType.Default, 0,
                        HeapFlags.AllowOnlyNonRenderTargetDepthStencilTextures)));
                    for (ulong offset = size; offset + size <= bytes; offset += size) pool.Push((heap, offset));
                    slot = (heap, 0);
                }
                var placed = _device.CreatePlacedResource<ID3D12Resource>(slot.Item1, slot.Item2, desc, state);
                _cmd.ResourceBarrierAliasing(null!, placed);
                return new Picture(this, placed, sampler, pool, slot, format == Format.R8_UNorm);
            }
            desc.Alignment = 0;
        }
        return new Picture(this, _device.CreateCommittedResource(HeapType.Default, desc, state), sampler, shadow: format == Format.R8_UNorm);
    }

    private static TextureCopyLocation Location(ID3D12Resource buffer, int w, int h, int pitch, int start, Format format = Rgba)
        => new(buffer, new PlacedSubresourceFootPrint
        {
            Offset = (ulong)start,
            Footprint = new SubresourceFootPrint(format, (uint)w, (uint)h, 1, (uint)pitch)
        });

    private Picture Image(int w, int h, void* data, int sampler = -1, bool shadow = false)
    {
        LimitUploads();
        var state = sampler < 0 ? ResourceStates.NonPixelShaderResource : ResourceStates.PixelShaderResource;
        if (data == null) return AllocateImage(w, h, sampler, state);
        int rowBytes = checked(w * (shadow ? 1 : 4));
        int pitch = (rowBytes + 255) & -256;
        var format = shadow ? Format.R8_UNorm : Rgba;
        var page = _frame.Allocate(checked(h * pitch), 512, out int start);
        for (int y = 0; y < h; y++)
            Buffer.MemoryCopy((byte*)data + y * rowBytes, page.Data + start + y * pitch, pitch, rowBytes);
        var result = AllocateImage(w, h, sampler, ResourceStates.CopyDest, format);
        _cmd.CopyTextureRegion(new TextureCopyLocation(result.Resource, 0), 0, 0, 0, Location(page.Buffer, w, h, pitch, start, format), null);
        _cmd.ResourceBarrierTransition(result.Resource, ResourceStates.CopyDest, state);
        return result;
    }

#if NEX_BETA
    // 已发布的纹理可能被未刷出的批次引用，先记录旧内容的绘制，再写入局部像素。
    internal void UploadGroundRegion(int id, int x, int y, int width, int height, byte[] rgba)
    {
        Flush();
        LimitUploads();
        UploadGroundRows(id, width, 0, height, rgba, x, y);
    }

    // 源从 row 行开始，目标默认同一行。局部更新时指定附加的目标偏移。
    internal void UploadGroundRows(int id, int width, int row, int count, byte[] rgba, int offsetX=0, int offsetY=0)
    {
        int stride = checked(width * 4);
        int pitch = (stride + 255) & -256;
        var page = _frame.Allocate(checked(count * pitch), 512, out int offset);
        fixed (byte* src = rgba)
        {
            for (int i = 0; i < count; i++)
                Buffer.MemoryCopy(src + (row+i)*stride, page.Data + offset + i*pitch, pitch, stride);
        }
        var target = _images[id].Resource;
        _cmd.ResourceBarrierTransition(target, ResourceStates.PixelShaderResource, ResourceStates.CopyDest);
        _cmd.CopyTextureRegion(new TextureCopyLocation(target, 0), (uint)offsetX, (uint)(row+offsetY), 0,
            Location(page.Buffer, width, count, pitch, offset), null);
        _cmd.ResourceBarrierTransition(target, ResourceStates.CopyDest, ResourceStates.PixelShaderResource);
    }

    internal int UploadShadow(int w, int h, byte[] alpha)
    {
        if (w <= 0 || h <= 0 || alpha.Length != checked(w * h)) throw new ArgumentException("阴影尺寸错误");
        int id = ++_next;
        // 接地软影在坡面上按整格采样，超出 UV 的位置必须保持透明，不能平铺第二个车影。
        fixed (byte* data = alpha) _images.Add(id, Image(w, h, data, LinearSprite, shadow: true));
        return id;
    }
#endif

    internal int Upload(int w, int h, byte[]? rgba, int sampler)
    {
        if (w <= 0 || h <= 0 || rgba != null && rgba.Length < checked(w * h * 4)) throw new ArgumentException("纹理尺寸错误");
        int id = ++_next;
        fixed (byte* data = rgba) _images.Add(id, Image(w, h, data, sampler));
        return id;
    }

    internal int Silhouette(int source)
    {
        var picture = _images[source];
        int id = ++_next;
        picture.AttachSilhouette(id);
        _images.Add(id, picture);
        return id;
    }

#if NEX_BETA
    // A reloaded sprite sheet may simply replace its last reference. Never free
    // the underlying picture from a finalizer or before the last draw is submitted.
    private readonly Dictionary<int, WeakReference<Texture>> _textures = new();
    private int _collection;
    internal void TrackTexture(int id, Texture owner) => _textures.Add(id, new(owner));

    private void CollectTextures()
    {
        int collection = GC.CollectionCount(2);
        if (collection == _collection) return;
        _collection = collection;
        // Dictionary.Remove is supported during enumeration in .NET Core 3+.
        foreach (var (id, owner) in _textures)
            if (!owner.TryGetTarget(out _)) Drop(id);
    }
#endif

    internal void Drop(int id)
    {
        if (!_images.TryGetValue(id, out var picture)) return;
        Flush();
        _images.Remove(id);
#if NEX_BETA
        _textures.Remove(id);
#endif
        _frame.Pending.Add(picture);
    }

    internal void Capture(int id)
    {
        Flush();
        var output = _images[id].Resource;
        _cmd.ResourceBarrierTransition(Back, ResourceStates.RenderTarget, ResourceStates.CopySource);
        _cmd.ResourceBarrierTransition(output, ResourceStates.PixelShaderResource, ResourceStates.CopyDest);
        _cmd.CopyResource(output, Back);
        _cmd.ResourceBarrierTransition(output, ResourceStates.CopyDest, ResourceStates.PixelShaderResource);
        _cmd.ResourceBarrierTransition(Back, ResourceStates.CopySource, ResourceStates.RenderTarget);
    }

    internal byte[] Read(int w, int h, byte[]? buffer = null)
    {
        Flush();
        if (w != _width || h != _height) throw new ArgumentException("截图尺寸与窗口不符");
        int pitch = (w * 4 + 255) & -256;
        using var staging = _device.CreateCommittedResource(HeapType.Readback,
            ResourceDescription.Buffer((ulong)checked(pitch * h)), ResourceStates.CopyDest);
        _cmd.ResourceBarrierTransition(Back, ResourceStates.RenderTarget, ResourceStates.CopySource);
        _cmd.CopyTextureRegion(Location(staging, w, h, pitch, 0), 0, 0, 0, new TextureCopyLocation(Back, 0), null);
        _cmd.ResourceBarrierTransition(Back, ResourceStates.CopySource, ResourceStates.RenderTarget);
        Submit(false);
        Begin(false);
        byte[] result = buffer ?? new byte[checked(w * h * 4)];
        byte* src = staging.Map<byte>(0);
        for (int y = 0; y < h; y++)
            new ReadOnlySpan<byte>(src + y * pitch, w * 4).CopyTo(result.AsSpan(y * w * 4));
        staging.Unmap(0);
        return result;
    }
}

