#if NEX_BETA
using System;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    private ID3D12RootSignature? _capRoot;
    private ID3D12PipelineState? _capState;
    private ID3D12Resource? _capBuffer;
    private bool _capsDisabled = Environment.GetEnvironmentVariable("NEX_GPU_FOAM") == "0";

    // One thread per quad. Invisible triangles degenerate in place, preserving
    // the precise order of the two triangles in each cell and the depth test.
    private const string CapProgram = """
        cbuffer Params : register(b0) { uint n; uint quads; };
        ByteAddressBuffer water : register(t0);
        RWByteAddressBuffer faces : register(u0);
        uint alpha(uint v) { return water.Load(36 * v + 32) >> 24; }
        [numthreads(64,1,1)]
        void Caps(uint3 tid : SV_DispatchThreadID)
        {
            uint k = tid.x;
            if (k >= quads) return;
            uint tile = k / (n*n), local = k % (n*n);
            uint a = tile * (n+1)*(n+1) + local + local/n;
            uint b = a+1, c = b+n, d = c+1;
            uint common = alpha(b) | alpha(c);
            faces.Store3(k*24, (common | alpha(a)) ? uint3(a,b,c) : uint3(0,0,0));
            faces.Store3(k*24+12, (common | alpha(d)) ? uint3(b,d,c) : uint3(0,0,0));
        }
        """;

    internal bool PrepareFoam()
    {
        if (_capsDisabled) return false;
        if (_capBuffer != null) return true;
        try
        {
            var code = DxShaders.Compile("Caps", "cs_5_1", CapProgram);
            var layout = new RootSignatureDescription(RootSignatureFlags.None,
            [
                new(new RootConstants(0, 0, 2), ShaderVisibility.All),
                new(RootParameterType.ShaderResourceView, new RootDescriptor(0,0), ShaderVisibility.All),
                new(RootParameterType.UnorderedAccessView, new RootDescriptor(0,0), ShaderVisibility.All)
            ]);
            _capRoot = Own(_device.CreateRootSignature(in layout, RootSignatureVersion.Version1));
            _capState = Own(_device.CreateComputePipelineState(new ComputePipelineStateDescription
                { RootSignature = _capRoot, ComputeShader = code }));
            var desc = ResourceDescription.Buffer((ulong)WaterGrid.Get(16).Indices.Length * 4, ResourceFlags.AllowUnorderedAccess);
            _capBuffer = Own(_device.CreateCommittedResource(HeapType.Default, desc, ResourceStates.IndexBuffer));
            return true;
        }
        catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException or InvalidOperationException)
        {
            Console.Error.WriteLine($"GPU foam unavailable: {ex.Message}");
            _capsDisabled = true;
            return false;
        }
    }

    private void BuildCaps(ulong vertices, int n, uint count)
    {
        var output = _capBuffer!;
        _cmd.ResourceBarrierTransition(output, ResourceStates.IndexBuffer, ResourceStates.UnorderedAccess);
        _cmd.SetComputeRootSignature(_capRoot!);
        _cmd.SetPipelineState(_capState!);
        _bound = null;
        _cmd.SetComputeRoot32BitConstant(0, n, 0);
        _cmd.SetComputeRoot32BitConstant(0, count / 6, 1);
        _cmd.SetComputeRootShaderResourceView(1, vertices);
        _cmd.SetComputeRootUnorderedAccessView(2, output.GPUVirtualAddress);
        _cmd.Dispatch((count/6 + 63)/64, 1, 1);
        _cmd.ResourceBarrierTransition(output, ResourceStates.UnorderedAccess, ResourceStates.IndexBuffer);
        _cmd.IASetIndexBuffer(output.GPUVirtualAddress, count * 4, Format.R32_UInt);
    }
}
#endif
