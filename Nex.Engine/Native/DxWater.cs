#if NEX_BETA
using System;
using System.Collections.Generic;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    private readonly Dictionary<WaterGrid, ID3D12Resource> _waterIndices = new();

    private ID3D12Resource WaterIndices(WaterGrid grid)
    {
        if (!_waterIndices.TryGetValue(grid, out var indices))
        {
            indices = Own(Immutable(grid.Indices, ResourceStates.IndexBuffer));
            _waterIndices.Add(grid, indices);
        }
        return indices;
    }

    // 先提交之前的精灵以保留透明层的先后次序。每帧只上传一份顶点和动态白沫索引。
    internal void Water(WaterGrid grid, int tiles, WaterVertex[] vertices,
        int surface, int foam, int[]? foamFaces, int foamCount, int first)
    {
        Flush();
        var indices = WaterIndices(grid);
        // Read the batch from its original range. No intermediate shift to index zero.
        var data = vertices.AsSpan(first,tiles * grid.VerticesPerTile);
        int bytes = checked(data.Length*sizeof(WaterVertex));
        var vb = _frame.Allocate(bytes,16,out int v);
        data.CopyTo(new Span<WaterVertex>(vb.Data+v,data.Length));
        _seaSource = vertices;
        _seaBatch = (grid, first, tiles, _frameNumber, vb.Address + (ulong)v);
        uint vbSize = (uint)bytes;
        _cmd.IASetVertexBuffers(0, new VertexBufferView(vb.Address + (ulong)v, vbSize, (uint)sizeof(WaterVertex)));
        uint count = (uint)(tiles * grid.IndicesPerTile);
        _cmd.IASetIndexBuffer(indices.GPUVirtualAddress, count * sizeof(int), Format.R32_UInt);
        int sampler = -1;
        if (DrawLabSurface(count)) return;
        DrawWaterLayer(surface, count, false, ref sampler);
        if (foamFaces == null)
        {
            BuildCaps(vb.Address + (ulong)v, grid.Steps, count);
            DrawWaterLayer(foam, count, true, ref sampler);
            return;
        }
        if (foamCount == 0) return;
        var ib = Stream(foamFaces, foamCount, out int offset, out uint ibSize);
        _cmd.IASetIndexBuffer(ib.Address + (ulong)offset, ibSize, Format.R32_UInt);
        DrawWaterLayer(foam, (uint)foamCount, true, ref sampler);
    }

    // 只传紧排的可见格。顶点次序和深度模式与 DrawColoredMesh(..., true, true) 一致。
    private WaterVertex[]? _seaSource;
    private (WaterGrid grid, int first, int tiles, int frame, ulong address) _seaBatch;

    internal bool CanLinkSea(WaterGrid grid, WaterVertex[] source, int first, int tiles, int image)
    {
        if (_windWriting || _windDebris || _vs[(int)Pass.LinkedSea] == null ||
            _seaSource != source || _seaBatch.grid != grid || _seaBatch.frame != _frameNumber ||
            _seaBatch.first != first || _seaBatch.tiles != tiles || image <= 0) return false;
        var picture = _images[image];
        return !picture.IsScreen && image != picture.SilhouetteId;
    }

    internal void LinkedSea(WaterGrid grid, int tiles, WaterLink[] links, int image)
    {
        if (_seaSource == null || _seaBatch.frame != _frameNumber || _seaBatch.grid != grid || tiles > _seaBatch.tiles)
            throw new InvalidOperationException("Water source batch expired");
        Flush();
        uint limit = (uint)(_seaBatch.tiles * grid.VerticesPerTile);
        foreach (ref readonly var link in links.AsSpan(0, tiles * grid.VerticesPerTile))
            if (link.Index >= limit) throw new ArgumentOutOfRangeException(nameof(links));
        var vb = Stream(links, tiles * grid.VerticesPerTile, out int offset, out uint size);
        _cmd.IASetVertexBuffers(0, new VertexBufferView(vb.Address + (ulong)offset, size, (uint)sizeof(WaterLink)));
        uint count = (uint)(tiles * grid.IndicesPerTile);
        _cmd.IASetIndexBuffer(WaterIndices(grid).GPUVirtualAddress, count * sizeof(int), Format.R32_UInt);
        int sampler = -1;
        BindSprite(image, ref sampler);
        _cmd.SetGraphicsRootShaderResourceView(4, _seaBatch.address);
        Pipeline(Pass.LinkedSea, BlendMode, SpriteDepth(2));
        _cmd.DrawIndexedInstanced(count, 1, 0, 0, 0);
    }

    internal void WaterOverlay(WaterGrid grid, int tiles, WaterOverlayVertex[] vertices, int image)
    {
        Flush();
        var indices = WaterIndices(grid);
        var vb = Stream(vertices, tiles * grid.VerticesPerTile, out int offset, out uint size);
        _cmd.IASetVertexBuffers(0, new VertexBufferView(vb.Address + (ulong)offset, size, (uint)sizeof(WaterOverlayVertex)));
        uint count = (uint)(tiles * grid.IndicesPerTile);
        _cmd.IASetIndexBuffer(indices.GPUVirtualAddress, count * sizeof(int), Format.R32_UInt);
        int sampler = -1;
        var pass = BindSprite(image, ref sampler);
        Pipeline(pass, BlendMode, SpriteDepth(2));
        _cmd.DrawIndexedInstanced(count, 1, 0, 0, 0);
    }

    private void DrawWaterLayer(int image, uint count, bool foam, ref int sampler)
    {
        var pass = BindSprite(image, ref sampler);
        Pipeline(pass, BlendMode, SpriteDepth(foam ? 2 : 1), foam: foam);
        _cmd.DrawIndexedInstanced(count, 1, 0, 0, 0);
    }
}
#endif
