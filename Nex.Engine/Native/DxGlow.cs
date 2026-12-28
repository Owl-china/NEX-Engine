using System;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    // 每个光晕只上传中心、半径和两种颜色。连续同状态的实例共用原来的 28 段拓扑。
    private readonly record struct Glow(float X, float Y, float Rx, float Ry, uint Core, uint Rim);
    private Glow[] _glows = new Glow[64];
    private int _glowCount, _glowDepth, _glowBlend;
    private ID3D12Resource? _diamond, _diamondIndices;
    private bool _fogBatch;
    private readonly bool _gpuFog = Environment.GetEnvironmentVariable("NEX_GPU_FOG") != "0";

    internal void FogTile(float x, float y, float rx, float ry, uint corners)
    {
        if (x + rx < 0 || x - rx > _width || y + ry < 0 || y - ry > _height) return;
        if (!_gpuFog)
        {
            Quad(0, new Vertex(x,y-ry,0,0,0,corners<<24), new Vertex(x+rx,y,0,0,0,(corners>>8)<<24),
                new Vertex(x,y+ry,0,0,0,(corners>>16)<<24), new Vertex(x-rx,y,0,0,0,corners & 0xff000000));
            return;
        }
        QueueGlow(new Glow(x, y, rx, ry, corners, 0), true);
    }

    private ID3D12Resource? _unitRing, _fanIndices;
    private readonly bool _useGlow = Environment.GetEnvironmentVariable("NEX_GPU_GLOW") != "0";

    private void QueueGlow(Glow instance, bool fog = false)
    {
        int depth = SpriteDepth(0);
        if (_modelCount != 0 || _calls != 0 || depth != _glowDepth || BlendMode != _glowBlend || _fogBatch != fog) Flush();
        _fogBatch = fog;
        if (_glowCount == _glows.Length) Array.Resize(ref _glows, _glowCount * 2);
        _glowBlend = BlendMode;
        _glowDepth = depth;
        _glows[_glowCount++] = instance;
    }

    private void EnsureDiamond()
    {
        if (_diamond == null)
        {
            Vertex[] corners = [new(0,-1,0,0,0,0),new(1,0,0,0,0,0),new(0,1,0,0,0,0),new(-1,0,0,0,0,0)];
            _diamond = Own(Immutable(corners, ResourceStates.VertexAndConstantBuffer));
            _diamondIndices = Own(Immutable(new ushort[] {0,1,2,0,2,3}, ResourceStates.IndexBuffer));
        }
    }

#if NEX_BETA
    internal bool WeatherLines(SpriteRenderer.WeatherLine[] lines, int count)
    {
        if (count < 32 || _windDebris || _windWriting || _vs[(int)Pass.WeatherLines] == null) return false;
        Flush();
        EnsureDiamond();
        var page = Stream(lines, count, out int offset, out _);
        _cmd.IASetVertexBuffers(0, new VertexBufferView(_diamond!.GPUVirtualAddress, (uint)(4*sizeof(Vertex)), (uint)sizeof(Vertex)));
        _cmd.IASetIndexBuffer(_diamondIndices!.GPUVirtualAddress, 12, Format.R16_UInt);
        _cmd.SetGraphicsRootShaderResourceView(4, page.Address + (ulong)offset);
        Pipeline(Pass.WeatherLines, BlendMode, SpriteDepth(0));
        _cmd.DrawIndexedInstanced(6, (uint)count, 0, 0, 0);
        return true;
    }
#endif
    private void FlushGlows()
    {
        if (_fogBatch) EnsureDiamond();
        if (!_fogBatch && _unitRing == null)
        {
            var vertices = new Vertex[30];
            vertices[0] = new Vertex(0, 0, 0, 0, 0, uint.MaxValue);
            vertices[1] = new Vertex(1, 0, 0, 0, 0, 0);
            var indices = new ushort[84];
            for (int i = 0; i < 28; i++)
            {
                var (sin, cos) = GlowRing[i];
                vertices[i+2] = new Vertex(cos, sin, 0, 0, 0, 0);
                indices[i*3+1] = (ushort)(i+1);
                indices[i*3+2] = (ushort)(i+2);
            }
            _unitRing = Own(Immutable(vertices, ResourceStates.VertexAndConstantBuffer));
            _fanIndices = Own(Immutable(indices, ResourceStates.IndexBuffer));
        }
        var page = Stream(_glows, _glowCount, out int offset, out _);
        uint count = _fogBatch ? 6u : 84u;
        var vb = _fogBatch ? _diamond! : _unitRing!;
        var ib = _fogBatch ? _diamondIndices! : _fanIndices!;
        _cmd.IASetVertexBuffers(0, new VertexBufferView(vb.GPUVirtualAddress, (uint)((_fogBatch ? 4 : 30)*sizeof(Vertex)), (uint)sizeof(Vertex)));
        _cmd.IASetIndexBuffer(ib.GPUVirtualAddress, count * 2, Format.R16_UInt);
        _cmd.SetGraphicsRootShaderResourceView(4, page.Address + (ulong)offset);
        Pipeline(_fogBatch ? Pass.Fog : Pass.Glow, _glowBlend, _glowDepth);
        _cmd.DrawIndexedInstanced(count, (uint)_glowCount, 0, 0, 0);
        _glowCount = 0;
    }
}
