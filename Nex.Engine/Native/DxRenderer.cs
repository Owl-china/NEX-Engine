using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer : IDisposable
{
    [ThreadStatic] private static DxRenderer? _current;
    internal static DxRenderer Current => _current ?? throw new InvalidOperationException("请在渲染线程初始化窗口");
    internal long DedicatedVideoMiB { get; }
    internal int WaterPass, BlendMode;
    private const Format Rgba = Format.R8G8B8A8_UNorm, Z24 = Format.D24_UNorm_S8_UInt;
    private const int Buffers = 3;
    private readonly ID3D12Device _device;
    private readonly ID3D12CommandQueue _queue;
    private readonly IDXGISwapChain3 _swap;
    private readonly ID3D12GraphicsCommandList _cmd;
    private readonly ID3D12Fence _fence;
    private readonly AutoResetEvent _done = new(false);
    private readonly List<IDisposable> _owned = new();
    private T Own<T>(T item) where T : IDisposable { _owned.Add(item); return item; }
    private readonly ID3D12Resource[] _backs = new ID3D12Resource[Buffers];
    private readonly Frame[] _frames = new Frame[Buffers];
    private ID3D12Resource _depth = null!;
    private Frame _frame = null!;
    private int _index, _width, _height;
    private ulong _serial;
    private bool _open, _disposed;
    private ID3D12Resource Back => _backs[_index];
    private CpuDescriptorHandle TargetView => _rtv.Cpu(_index);

    internal DxRenderer(nint hwnd, int width, int height)
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
            _device = Own(D3D12.D3D12CreateDevice<ID3D12Device>(null, FeatureLevel.Level_11_0));
            long luid = _device.AdapterLuid;
            using (var adapter = factory.EnumAdapterByLuid<IDXGIAdapter1>(*(Vortice.Luid*)&luid))
            {
                DedicatedVideoMiB = (long)((ulong)adapter.Description1.DedicatedVideoMemory >> 20);
                Console.WriteLine($"D3D12 | {adapter.Description1.Description.TrimEnd('\0')} | CPU {Environment.ProcessorCount}");
            }
            _queue = Own(_device.CreateCommandQueue(CommandListType.Direct));
            using var chain = factory.CreateSwapChainForHwnd(_queue, hwnd, new SwapChainDescription1
            {
                Width = (uint)width, Height = (uint)height, Format = Rgba, SampleDescription = new(1, 0),
                BufferUsage = Usage.RenderTargetOutput, BufferCount = Buffers, SwapEffect = SwapEffect.FlipDiscard,
                Scaling = Scaling.Stretch, AlphaMode = AlphaMode.Ignore
            });
            _swap = Own(chain.QueryInterface<IDXGISwapChain3>());
            factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter).CheckError();
            _fence = Own(_device.CreateFence(0));
            for (int i = 0; i < Buffers; i++) _frames[i] = Own(new Frame(_device));
            _cmd = Own(_device.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Direct, _frames[0].Allocator));
            _cmd.Close();
#if NEX_BETA
            _rtv = new(this, DescriptorHeapType.RenderTargetView, Buffers + 1);
#else
            _rtv = new(this, DescriptorHeapType.RenderTargetView, Buffers);
#endif
            _dsv = new(this, DescriptorHeapType.DepthStencilView, 1);
            _srv = new(this, DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, MaxViews, true);
            _samplers = new(this, DescriptorHeapType.Sampler, 3, true);
            _visible = [_srv.Heap, _samplers.Heap];
            var sampler0 = SamplerDescription.PointClamp;
            _device.CreateSampler(ref sampler0, _samplers.Cpu(0));
            var sampler1 = SamplerDescription.LinearWrap;
            _device.CreateSampler(ref sampler1, _samplers.Cpu(1));
            var sampler2 = SamplerDescription.LinearClamp;
            _device.CreateSampler(ref sampler2, _samplers.Cpu(2));
            CreatePipelines();
            Resize(width, height);
            _current = this;
        }
        catch { Dispose(); throw; }
    }

    private void Wait(ulong value)
    {
        if (_fence.CompletedValue < value)
        {
            _fence.SetEventOnCompletion(value, _done).CheckError();
            _done.WaitOne();
        }
        if (_fence.CompletedValue == ulong.MaxValue) _device.DeviceRemovedReason.CheckError();
    }

    private void Begin(bool transition)
    {
        _index = (int)_swap.CurrentBackBufferIndex;
        _frame = _frames[_index];
        Wait(_frame.Serial);
#if NEX_BETA
        ReadGpu();
        if (transition) _windReady = false;
#endif
        _frame.Reset();
        _cmd.Reset(_frame.Allocator);
        _open = true;
        if (transition) _cmd.ResourceBarrierTransition(Back, ResourceStates.Present, ResourceStates.RenderTarget);
        _cmd.SetGraphicsRootSignature(_root);
        _cmd.SetDescriptorHeaps(_visible);
        _cmd.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _cmd.OMSetStencilRef(1);
        _bound = null;
        BindTarget();
    }

    private void BindTarget()
    {
#if NEX_BETA
        if (_windWriting) BindWindTargets();
        else
#endif
            _cmd.OMSetRenderTargets(TargetView, _dsv.Cpu(0));
        Viewport(_width, _height);
        _cmd.SetGraphicsRoot32BitConstants(0, new Vector4(2f / _width, -2f / _height, 0, 0), 0);
#if NEX_BETA
        _boundTone=default;
#endif
    }

    private void Viewport(int w, int h)
    {
        _cmd.RSSetViewport(0, 0, w, h);
        _cmd.RSSetScissorRect(w, h);
    }

    private void Submit(bool present)
    {
#if NEX_BETA
        ResolveGpu(present);
        _seaSource = null; // Even a non-present submission can recycle the upload page.
#endif
        if (present) _cmd.ResourceBarrierTransition(Back, ResourceStates.RenderTarget, ResourceStates.Present);
        _cmd.Close();
        _open = false;
        _queue.ExecuteCommandList(_cmd);
        _queue.Signal(_fence, ++_serial).CheckError();
        _frame.Serial = _serial;
        if (present) _swap.Present(0, PresentFlags.None).CheckError();
        else Wait(_serial);
    }

    internal void Present()
    {
        Flush();
        if ((++_frameNumber & 255) == 0) CollectMeshes();
#if NEX_BETA
        RetireWindSurface();
        RetireDrySnow();
        CollectTextures();
#endif
        Submit(true);
        Begin(true);
    }

    internal void Clear(float r, float g, float b)
    {
        Flush();
        _cmd.ClearRenderTargetView(TargetView, new Color4(r, g, b, 1));
        _cmd.ClearDepthStencilView(_dsv.Cpu(0), ClearFlags.Depth | ClearFlags.Stencil, 1, 0);
#if NEX_BETA
        _fixedVisible = _markingLight = _testingLight = _lightActors = false;
#endif
    }

    internal void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0 || width == _width && height == _height) return;
        if (_open)
        {
            Flush();
            Submit(false);
            ReleaseTargets();
            _swap.ResizeBuffers(Buffers, (uint)width, (uint)height, Format.Unknown, SwapChainFlags.None).CheckError();
        }
        _width = width; _height = height;
        for (int i = 0; i < Buffers; i++)
        {
            _backs[i] = _swap.GetBuffer<ID3D12Resource>((uint)i);
            _device.CreateRenderTargetView(_backs[i], null, _rtv.Cpu(i));
        }
        var desc = ResourceDescription.Texture2D(Z24, (uint)width, (uint)height, 1, 1, 1, 0, ResourceFlags.AllowDepthStencil);
        _depth = _device.CreateCommittedResource(HeapType.Default, desc, ResourceStates.DepthWrite, new ClearValue(Z24, 1f, 0));
        _device.CreateDepthStencilView(_depth, null, _dsv.Cpu(0));
        Begin(true);
    }

    private void ReleaseTargets()
    {
#if NEX_BETA
        _windSurface?.Dispose();
        _windSurface = null;
        _windUnavailable = _windReady = false;
#endif
        _depth?.Dispose();
        foreach (var b in _backs) b?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_current == this) _current = null;
        try
        {
            if (_open) Submit(false);
            else if (_serial != 0) Wait(_serial);
        }
        finally
        {
            ReleaseTargets();
#if NEX_BETA
            _snowBuffer?.Dispose();
            _floorCorners?.Dispose();
            _oceanSky?.Dispose();
#endif
            foreach (var picture in _images.Values) picture.Dispose();
            foreach (var entry in _meshes) entry.Mesh.Dispose();
            foreach (var frame in _frames) frame?.Retire();
            for (int i = _owned.Count - 1; i >= 0; i--) _owned[i].Dispose();
            _done.Dispose();
        }
    }
}

