#if NEX_BETA
using System;
using System.Numerics;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    // Positive IDs are regular pictures, zero is solid. Only terrain quads share this range.
    private const int GroundBatch = -1;
    private bool _groundBatch;
    internal bool PackedSnow { get; private set; }

    private RootParameter[] GroundTables(RootParameter[] common)
    {
        if (Environment.GetEnvironmentVariable("NEX_GPU_TERRAIN") == "0") return common;
        if (_device.CheckFeatureSupport<FeatureDataD3D12Options>().ResourceBindingTier < ResourceBindingTier.Tier2) return common;
        _groundBatch = true;
        // Existing shader-visible heap, separate register space. No per-frame descriptor copies.
        return [..common, new(new RootDescriptorTable(new DescriptorRange(
            DescriptorRangeType.ShaderResourceView, MaxViews, 0, 1)), ShaderVisibility.Pixel)];
    }

    private static readonly string GroundProgram = SceneResponse.Shader + $$"""
        cbuffer Frame : register(b0) { float4 viewport; };
        SamplerState sampling : register(s0);
        Texture2D ground[{{MaxViews}}] : register(t0, space1);
        struct Tile { float4 pos:SV_POSITION; float2 uv:TEXCOORD; nointerpolation uint slot:TEXCOORD1; nointerpolation float tone:TEXCOORD2; };
        Tile GroundVS(float3 p:POSITION, float2 uv:TEXCOORD, float4 color:COLOR) {
            Tile o; o.pos=float4(p.xy * viewport.xy + float2(-1,1), .5, 1);
            o.uv=uv; o.slot=(uint)p.z; o.tone=color.r; return o;
        }
        float4 GroundPS(Tile i):SV_Target {
            return groundColor(ground[NonUniformResourceIndex(i.slot)].SampleLevel(sampling,i.uv,0),i.tone);
        }
        """;

    private const string SnowProgram = """
        cbuffer Frame : register(b0) { float4 viewport; };
        cbuffer Amount : register(b1) { float4 phases; };
        Texture2D snow : register(t0);
        SamplerState sampling : register(s0);
        struct Snow { float4 pos:SV_POSITION; float2 uv:TEXCOORD; float4 col:COLOR; };
        Snow SnowVS(float3 p:POSITION,float2 uv:TEXCOORD,float4 c:COLOR) {
            Snow o; o.pos=float4(p.xy * viewport.xy + float2(-1,1), .5, 1);
            o.uv=uv;
            // Match the old per-vertex opacity rounding before interpolation.
            o.col=float4(floor(saturate(p.z*phases.xyz)*255+.5)/255,c.r);
            return o;
        }
        float4 SnowPS(Snow i):SV_Target {
            float4 tex=snow.Sample(sampling,i.uv);
            float3 a=tex.rgb*i.col.rgb;
            float alpha=1-(1-a.x)*(1-a.y)*(1-a.z);
            float3 tint=(float3(207,224,240)+tex.a*float3(42,28,15)-.5)/255;
            return float4(tint*i.col.a,alpha);
        }
        """;

    private bool PrepareGroundPass(Pass pass,string name,string program)
    {
        try
        {
            int index = (int)pass;
            bool bindless = pass is Pass.Ground or Pass.VirtualGround;
            _vs[index] = DxShaders.Compile(name+"VS","vs_5_1",program,bindless);
            _ps[index] = DxShaders.Compile(name+"PS","ps_5_1",program,bindless);
            var key = new Key(pass,0,0,CullMode.None);
            _states.Add(key,Own(CreateState(key)));
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or SharpGen.Runtime.SharpGenException)
        {
            Console.Error.WriteLine($"{name} shader unavailable: {error.Message}");
            return false;
        }
    }

    internal void Ground(int id,float x,float y,float w,float h)
    {
        // Keep the original sprite path for nonstandard render states and Tier 1 hardware.
        bool batch = _groundBatch && WaterPass == 0 && BlendMode == 0 && _images[id].Sampler == 0;
        float slot = batch ? _images[id].Slot : 0;
        // GroundBatch has no per-picture bind. Carry the weight with each tile in its unused colour.
        uint color=batch ? (uint)MathF.Round(_images[id].Tone.Y*255) : uint.MaxValue;
        Quad(batch ? GroundBatch : id, new(x,y,slot,0,0,color),new(x+w,y,slot,1,0,color),
            new(x+w,y+h,slot,1,1,color),new(x,y+h,slot,0,1,color));
    }

    private ID3D12Resource? _snowBuffer;
    private long _snowRevision;
    private int _lastSnowFrame, _snowVertices, _snowIndices;

    internal void RetireDrySnow()
    {
        if (_snowBuffer == null || unchecked(_frameNumber-_lastSnowFrame) < 3) return;
        _frame.Pending.Add(_snowBuffer);
        _snowBuffer=null;
        _snowRevision=0;
    }

    internal void Snow(int id,long revision,float[] xy,float[] uv,uint[] light,float[] weight,
        int vertices,int[] faces,int count,Vector3 phases)
    {
        if (count == 0) return;
        if (vertices <= 0 || count < 0 || count > faces.Length || vertices > xy.Length/2 ||
            vertices > uv.Length/2 || vertices > light.Length || vertices > weight.Length)
            throw new ArgumentException("Invalid snow mesh");
        _lastSnowFrame = _frameNumber;
        bool repeat = revision == _snowRevision && vertices == _snowVertices && count == _snowIndices;
        Flush();
        int vb = checked(vertices*sizeof(Vertex)), ib = checked(count*sizeof(int));
        ulong address;
        if (_snowBuffer != null && repeat)
            address = _snowBuffer.GPUVirtualAddress;
        else
        {
            if (_snowBuffer != null) { _frame.Pending.Add(_snowBuffer); _snowBuffer=null; }
            int bytes=checked(vb+ib);
            var page=_frame.Allocate(bytes,16,out int start);
            Vertex* data=(Vertex*)(page.Data+start);
            for (int i=0;i<vertices;i++)
                data[i]=new Vertex(xy[2*i],xy[2*i+1],weight[i],uv[2*i],uv[2*i+1],light[i]);
            faces.AsSpan(0,count).CopyTo(new Span<int>(page.Data+start+vb,count));
            address=page.Address+(ulong)start;
            // While scrolling use the normal upload page. Promote only a repeated view.
            if (repeat)
            {
                _snowBuffer=_device.CreateCommittedResource(HeapType.Default,
                    ResourceDescription.Buffer((ulong)bytes),ResourceStates.CopyDest);
                _cmd.CopyBufferRegion(_snowBuffer,0,page.Buffer,(ulong)start,(ulong)bytes);
                _cmd.ResourceBarrierTransition(_snowBuffer,ResourceStates.CopyDest,
                    ResourceStates.VertexAndConstantBuffer | ResourceStates.IndexBuffer);
                address=_snowBuffer.GPUVirtualAddress;
            }
            _snowRevision=revision;
            _snowVertices=vertices;
            _snowIndices=count;
        }
        Pipeline(Pass.Snow);
        _cmd.SetGraphicsRoot32BitConstants(1,new Vector4(phases,0),0);
        _cmd.SetGraphicsRootDescriptorTable(2,_images[id].View);
        _cmd.SetGraphicsRootDescriptorTable(3,_samplers.Gpu(1));
        _cmd.IASetVertexBuffers(0,new VertexBufferView(address,(uint)vb,(uint)sizeof(Vertex)));
        _cmd.IASetIndexBuffer(address+(ulong)vb,(uint)ib,Format.R32_UInt);
        _cmd.DrawIndexedInstanced((uint)count,1,0,0,0);
    }
}
#endif
