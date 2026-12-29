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
        LabSeabed, WeatherColumn, WindDebris, PolarSky, Atmosphere, Fall, GroundAir, Lens, LabWater, Wake, Canopy, DropOptics, Glass, InlandWater, LavaSea,
        PowerCloud, PowerPlume, PowerLens, VirtualGround, Coverage, LinkedSea, WeatherLines,
#endif
        Count }
    // Bit 0 belongs to water, bit 1 to fixed lighting and bit 2 to local terrain occlusion.
    private enum LightMask : byte { None, Mark, Erase, Test }
    private enum ClipMode : byte { None, Write, Test }
    private readonly record struct Key(Pass Pass, int Blend, int Depth, CullMode Cull, bool Foam = false, bool Wind = false, bool Instanced = false, LightMask Mask = LightMask.None, ClipMode Clip = ClipMode.None);
    private byte[] _groupVs = null!;
    private readonly Dictionary<Key, ID3D12PipelineState> _states = new();
    private Key? _bound;
    private readonly byte[][] _vs = new byte[(int)Pass.Count][], _ps = new byte[(int)Pass.Count][];
    private readonly InputLayoutDescription _sprite = new(
        new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
        new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 12, 0),
        new InputElementDescription("COLOR", 0, Rgba, 20, 0));
    // 白沫共用海面的三维位置，读取 WaterVertex 后半部的纹理坐标和颜色。
#if NEX_BETA
    private readonly InputLayoutDescription _seaLink = new(
        new InputElementDescription("POSITION", 0, Format.R32_UInt, 0, 0),
        new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 4, 0),
        new InputElementDescription("COLOR", 0, Rgba, 12, 0));

    private void OptionalVertex(Pass pass, string option)
    {
        if (Environment.GetEnvironmentVariable(option) == "0") return;
        try { _vs[(int)pass] = DxShaders.Compile(pass.ToString(), "vs_5_1"); }
        catch (InvalidOperationException ex) { Console.Error.WriteLine(ex.Message); }
    }
#endif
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
#if NEX_BETA
                new(new RootConstants(0, 0, 4), ShaderVisibility.All),
#else
                new(new RootConstants(0, 0, 4), ShaderVisibility.Vertex),
#endif
                new(new RootConstants(1, 0, (uint)sizeof(Pose) / 4), ShaderVisibility.All),
                Table(DescriptorRangeType.ShaderResourceView, 0),
                Table(DescriptorRangeType.Sampler, 0),
                new(RootParameterType.ShaderResourceView, new RootDescriptor(1,0), ShaderVisibility.Vertex),
#if NEX_BETA
                Table(DescriptorRangeType.ShaderResourceView, 2), // optional inland material
#endif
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
            () => _groupVs = DxShaders.Compile("VoxelGroup", "vs_5_1"),
            () => _vs[2] = DxShaders.Compile("GlowVS", "vs_5_1"),
            () => _vs[3] = DxShaders.Compile("FogVS", "vs_5_1"),
            () => _ps[0] = DxShaders.Compile("Solid", "ps_5_1"),
            () => _ps[1] = DxShaders.Compile("Surface", "ps_5_1"),
#if NEX_BETA
            () => OptionalVertex(Pass.LinkedSea, "NEX_LINK_SEA"),
            () => OptionalVertex(Pass.WeatherLines, "NEX_WEATHER_LINES"),
            () => _ps[(int)Pass.Coverage] = DxShaders.Compile("Coverage", "ps_5_1"),
            () => _windPs[(int)Pass.Surface] = DxShaders.WindShader("WindSprite"),
            () => _windPs[(int)Pass.Solid] = DxShaders.WindShader("WindSolid"),
            () => _windPs[(int)Pass.Voxel] = DxShaders.WindShader("WindModel"),
            () => _ps[(int)Pass.WindDebris] = DxShaders.Compile("DebrisPS", "ps_5_1", WeatherProgram),
            () => CompilePowerPass(Pass.PowerCloud, "CloudPS"),
            () => CompilePowerPass(Pass.PowerPlume, "PlumePS"),
            () => CompilePowerPass(Pass.PowerLens, "LensPS"),
            () => _ps[(int)Pass.WeatherColumn] = DxShaders.Compile("ColumnPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.Wake] = DxShaders.Compile("WakePS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.Canopy] = DxShaders.Compile("CanopyPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.PolarSky] = DxShaders.Compile("PolarPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.Fall] = DxShaders.Compile("FallPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.GroundAir] = DxShaders.Compile("GroundAirPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.DropOptics] = DxShaders.Compile("DropPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.Glass] = DxShaders.Compile("GlassPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.Lens] = DxShaders.Compile("LensPS", "ps_5_1", WeatherProgram),
            () => _ps[(int)Pass.Atmosphere] = DxShaders.Compile("AirPS", "ps_5_1", WeatherProgram),
            () => _ps[5] = DxShaders.Compile("Sunlight", "ps_5_1"),
            () => _ps[6] = DxShaders.Compile("CliffLight", "ps_5_1"),
#endif
            () => _ps[4] = DxShaders.Compile("Silhouette", "ps_5_1"),
            () => _ps[3] = DxShaders.Compile("Armor", "ps_5_1"),
            () => _ps[2] = DxShaders.Compile("Screen", "ps_5_1"));

#if NEX_BETA
        _ps[(int)Pass.LinkedSea] = _ps[1];
        _ps[(int)Pass.WeatherLines] = _ps[0];
        _groundBatch = _groundBatch && PrepareGroundPass(Pass.Ground,"Ground",GroundProgram);
        SupportsVirtualGround = _groundBatch && Environment.GetEnvironmentVariable("NEX_GROUND_VT") != "0" &&
            PrepareGroundPass(Pass.VirtualGround,"VirtualGround",VirtualGroundProgram);
        PackedSnow = Environment.GetEnvironmentVariable("NEX_GPU_SNOW") != "0" &&
            PrepareGroundPass(Pass.Snow,"Snow",SnowProgram);
#endif
        // 并行预建常用状态，避免第一辆车进入视野时现场编译。绘制顺序仍由窗口线程决定。
        Key[] common = [
#if NEX_BETA
            new(Pass.Surface,0,0,CullMode.None,Wind:true), new(Pass.Solid,0,0,CullMode.None,Wind:true),
            new(Pass.Voxel,0,1,CullMode.Front,Wind:true), new(Pass.Voxel,0,1,CullMode.Back,Wind:true),
            new(Pass.WindDebris,0,0,CullMode.None), new(Pass.WindDebris,1,0,CullMode.None),
            new(Pass.Wake,0,0,CullMode.None), new(Pass.Canopy,0,0,CullMode.None),
            new(Pass.Surface,0,9,CullMode.None), new(Pass.Solid,0,9,CullMode.None),
            new(Pass.WeatherColumn,0,0,CullMode.None), new(Pass.PolarSky,0,0,CullMode.None),
            new(Pass.Atmosphere,0,0,CullMode.None), new(Pass.Fall,0,0,CullMode.None),
            new(Pass.DropOptics,0,0,CullMode.None), new(Pass.Glass,0,0,CullMode.None),
            new(Pass.GroundAir,0,0,CullMode.None), new(Pass.Lens,0,0,CullMode.None),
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
#if NEX_BETA
        if (PowerFieldsReady)
            common = [.. common, new(Pass.PowerCloud,0,0,CullMode.None),
                new(Pass.PowerPlume,0,0,CullMode.None), new(Pass.PowerLens,0,0,CullMode.None)];
#endif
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
        var pixel = _ps[key.Pass is Pass.Glow or Pass.Fog ? 0 : (int)key.Pass];
        Format[] targets = [Rgba];
#if NEX_BETA
        if (d==9)
        {
            // Water-colour effects must not spend the stencil bit needed by a submerged VXL.
            depth.StencilWriteMask=0;
            depth.FrontFace=depth.BackFace=new DepthStencilOperationDescription(
                StencilOperation.Keep,StencilOperation.Keep,StencilOperation.Keep,ComparisonFunction.Equal);
        }
        if (key.Mask != LightMask.None)
        {
            bool test = key.Mask == LightMask.Test;
            depth.StencilEnable = true;
            depth.StencilReadMask = 2;
            depth.StencilWriteMask = (byte)(test ? 0 : d >= 3 ? 3 : 2);
            // A normal reference of 1 tests/clears bit 1. Only Mark uses 3.
            depth.FrontFace = depth.BackFace = new DepthStencilOperationDescription(
                StencilOperation.Keep, StencilOperation.Keep, test ? StencilOperation.Keep : StencilOperation.Replace,
                test ? ComparisonFunction.Equal : ComparisonFunction.Always);
        }
        if (key.Pass == Pass.Coverage) blend.RenderTarget[0].RenderTargetWriteMask = 0;
        if (key.Wind)
        {
            targets = [Rgba, WindFormat];
            if (key.Blend == 0 && _windPs[(int)key.Pass] is {} wind)
                pixel = wind;
            else
            {
                blend.IndependentBlendEnable = true;
                blend.RenderTarget[1] = blend.RenderTarget[0];
                blend.RenderTarget[1].RenderTargetWriteMask = 0;
            }
        }
        if (key.Clip != ClipMode.None) ConfigureOcclusion(key.Clip, ref depth, ref blend);
#endif
        var raster = RasterizerDescription.CullNone;
        raster.CullMode = key.Cull;
        raster.FrontCounterClockwise = false;
        return _device.CreateGraphicsPipelineState(new GraphicsPipelineStateDescription
        {
            RootSignature = _root,
            VertexShader = key.Instanced ? _groupVs : _vs[key.Pass is Pass.Ground or Pass.Snow
#if NEX_BETA
                or Pass.LabWater or Pass.InlandWater or Pass.VirtualGround or Pass.LinkedSea or Pass.WeatherLines
#endif
                ? (int)key.Pass : model ? 1 : key.Pass == Pass.Glow ? 2 : key.Pass == Pass.Fog ? 3 : 0],
            PixelShader = pixel,
            InputLayout =
#if NEX_BETA
                key.Pass == Pass.LinkedSea ? _seaLink :
                key.Pass is Pass.LabWater or Pass.InlandWater ? _labLayout :
#endif
                model ? _voxel : key.Foam ? _foam : _sprite,
            PrimitiveTopologyType = PrimitiveTopologyType.Triangle,
            BlendState = blend,
            DepthStencilState = depth, DepthStencilFormat = Z24,
            RasterizerState = raster, RenderTargetFormats = targets,
            SampleMask = uint.MaxValue, SampleDescription = new(1, 0)
        });
    }

    private void Pipeline(Pass pass, int blend = 0, int depth = 0, CullMode cull = CullMode.None, bool foam = false, bool instanced = false)
    {
        var key = new Key(pass, blend, depth, cull, foam, Instanced: instanced);
#if NEX_BETA
        if (_clipMode == ClipMode.Write)
            key = new Key(Pass.Solid, 0, 0, CullMode.None, Wind: _windWriting, Clip: ClipMode.Write);
        else
            key = key with { Wind = _windWriting, Clip = _clipMode };
        if (_clipMode != ClipMode.Write && depth != 6 && _fixedVisible)
        {
            if (_testingLight) key = key with { Mask = LightMask.Test };
            else if (pass == Pass.Coverage) key = key with { Mask = _markingLight ? LightMask.Mark : LightMask.Erase };
            else if (_lightActors && pass == Pass.Voxel && blend == 0) key = key with { Mask = LightMask.Erase };
        }
#endif
        if (_bound == key) return;
        if (!_states.TryGetValue(key, out var state)) _states.Add(key, state = Own(CreateState(key)));
        _cmd.SetPipelineState(state);
        _bound = key;
    }
}


