using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    private ID3D12RootSignature _root = null!;
    private enum Pass { Solid, Surface, Screen, Voxel, Silhouette, Sunlight, CliffLight, Glow, Fog, Ground, Snow,
#if NEX_BETA
        LabSeabed, VirtualGround,
#endif
        Count }
    private readonly record struct Key(Pass Pass, int Blend, int Depth, CullMode Cull, bool Foam = false);
    private readonly Dictionary<Key, ID3D12PipelineState> _states = new();
    private Key? _bound;
    private readonly byte[][] _vs = new byte[(int)Pass.Count][], _ps = new byte[(int)Pass.Count][];
    private readonly InputLayoutDescription _sprite = new(
        new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
        new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 12, 0),
        new InputElementDescription("COLOR", 0, Rgba, 20, 0));
    // 白沫共用海面的三维位置，读取 WaterVertex 后半部的纹理坐标和颜色。
    private readonly InputLayoutDescription _foam = new(
        new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
        new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0),
        new InputElementDescription("COLOR", 0, Rgba, 32, 0));
    private readonly InputLayoutDescription _voxel = new(
        new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
        new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
        new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 24, 0),
        new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 40, 0));

    private void CreatePipelines()
    {
        static RootParameter Table(DescriptorRangeType type, uint register) =>
            new(new RootDescriptorTable(new DescriptorRange(type, 1, register)), ShaderVisibility.All);
        RootParameter[] commonRoot =
            [
                new(new RootConstants(0, 0, 4), ShaderVisibility.Vertex),
                new(new RootConstants(1, 0, (uint)sizeof(Pose) / 4), ShaderVisibility.All),
                Table(DescriptorRangeType.ShaderResourceView, 0),
                Table(DescriptorRangeType.Sampler, 0),
                new(RootParameterType.ShaderResourceView, new RootDescriptor(1,0), ShaderVisibility.Vertex)
            ];
        var signature = new RootSignatureDescription(RootSignatureFlags.AllowInputAssemblerInputLayout, commonRoot);
#if NEX_BETA
        var layout = GroundTables(commonRoot);
        if (_groundBatch)
        {
            try
            {
                var extended = new RootSignatureDescription(RootSignatureFlags.AllowInputAssemblerInputLayout, layout);
                _root = Own(_device.CreateRootSignature(in extended, RootSignatureVersion.Version1));
            }
            catch (SharpGen.Runtime.SharpGenException) { _groundBatch = false; }
        }
        if (!_groundBatch)
#endif
            _root = Own(_device.CreateRootSignature(in signature, RootSignatureVersion.Version1));
        Parallel.Invoke(
            () => _vs[0] = DxShaders.Compile("Sprite", "vs_5_1"),
            () => _vs[1] = DxShaders.Compile("Voxel", "vs_5_1"),
            () => _vs[2] = DxShaders.Compile("GlowVS", "vs_5_1"),
            () => _vs[3] = DxShaders.Compile("FogVS", "vs_5_1"),
            () => _ps[0] = DxShaders.Compile("Solid", "ps_5_1"),
            () => _ps[1] = DxShaders.Compile("Surface", "ps_5_1"),
#if NEX_BETA
            () => _ps[5] = DxShaders.Compile("Sunlight", "ps_5_1"),
            () => _ps[6] = DxShaders.Compile("CliffLight", "ps_5_1"),
#endif
            () => _ps[4] = DxShaders.Compile("Silhouette", "ps_5_1"),
            () => _ps[3] = DxShaders.Compile("Armor", "ps_5_1"),
            () => _ps[2] = DxShaders.Compile("Screen", "ps_5_1"));

#if NEX_BETA
        _groundBatch = _groundBatch && PrepareGroundPass(Pass.Ground,"Ground",GroundProgram);
        SupportsVirtualGround = _groundBatch && Environment.GetEnvironmentVariable("NEX_GROUND_VT") != "0" &&
            PrepareGroundPass(Pass.VirtualGround,"VirtualGround",VirtualGroundProgram);
        PackedSnow = Environment.GetEnvironmentVariable("NEX_GPU_SNOW") != "0" &&
            PrepareGroundPass(Pass.Snow,"Snow",SnowProgram);
#endif
        // 并行预建常用状态，避免第一辆车进入视野时现场编译。绘制顺序仍由窗口线程决定。
        Key[] common = [
#if NEX_BETA
            new(Pass.Sunlight,0,0,CullMode.None), new(Pass.CliffLight,0,0,CullMode.None),
#endif
            new(Pass.Fog, 0, 0, CullMode.None),
            new(Pass.Glow, 0, 0, CullMode.None), new(Pass.Glow, 1, 0, CullMode.None),
            new(Pass.Solid, 0, 0, CullMode.None), new(Pass.Surface, 0, 0, CullMode.None),
            new(Pass.Silhouette, 0, 0, CullMode.None),
            new(Pass.Screen, 0, 0, CullMode.None), new(Pass.Surface, 1, 0, CullMode.None),
            new(Pass.Voxel, 0, 1, CullMode.Front), new(Pass.Voxel, 0, 1, CullMode.Back),
            new(Pass.Voxel, 0, 6, CullMode.Front), new(Pass.Voxel, 0, 6, CullMode.Back)
        ];
        Parallel.ForEach(common, key =>
        {
            var state = CreateState(key);
            lock (_states) _states.Add(key, Own(state));
        });
    }

    private ID3D12PipelineState CreateState(Key key)
    {
        bool model = key.Pass == Pass.Voxel;
        int d = key.Depth;
        var depth = new DepthStencilDescription(d % 3 != 0 || d == 6,
            d == 6 ? DepthWriteMask.Zero : DepthWriteMask.All,
            d == 6 ? ComparisonFunction.Greater : d % 3 == 2 ? ComparisonFunction.Equal : ComparisonFunction.Less);
        depth.StencilEnable = d >= 3;
        depth.StencilReadMask = depth.StencilWriteMask = 1;
        depth.FrontFace = depth.BackFace = new DepthStencilOperationDescription(
            StencilOperation.Keep, StencilOperation.Keep, d == 6 ? StencilOperation.Zero : StencilOperation.Replace,
            d == 6 ? ComparisonFunction.Equal : ComparisonFunction.Always);
        var blend = new BlendDescription(key.Blend == 2 ? Blend.DestinationColor : Blend.SourceAlpha,
            key.Blend == 2 ? Blend.Zero : key.Blend == 1 ? Blend.One : Blend.InverseSourceAlpha, Blend.One, Blend.Zero);
        var raster = RasterizerDescription.CullNone;
        raster.CullMode = key.Cull;
        raster.FrontCounterClockwise = false;
        return _device.CreateGraphicsPipelineState(new GraphicsPipelineStateDescription
        {
            RootSignature = _root,
            VertexShader = _vs[key.Pass is Pass.Ground or Pass.Snow
#if NEX_BETA
                or Pass.VirtualGround
#endif
                ? (int)key.Pass : model ? 1 : key.Pass == Pass.Glow ? 2 : key.Pass == Pass.Fog ? 3 : 0],
            PixelShader = _ps[key.Pass is Pass.Glow or Pass.Fog ? 0 : (int)key.Pass],
            InputLayout = model ? _voxel : key.Foam ? _foam : _sprite,
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            BlendState = blend,
            DepthStencilState = depth, DepthStencilFormat = Z24,
            RasterizerState = raster, RenderTargetFormats = [Rgba],
            SampleMask = uint.MaxValue, SampleDescription = new(1, 0)
        });
    }

    private void Pipeline(Pass pass, int blend = 0, int depth = 0, CullMode cull = CullMode.None, bool foam = false)
    {
        var key = new Key(pass, blend, depth, cull, foam);
        if (_bound == key) return;
        if (!_states.TryGetValue(key, out var state)) _states.Add(key, state = Own(CreateState(key)));
        _cmd.SetPipelineState(state);
        _bound = key;
    }
}


