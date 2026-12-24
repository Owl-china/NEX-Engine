#if NEX_BETA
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
        int surface, int foam, int[]? foamFaces, int foamCount)
    {
        Flush();
        var indices = WaterIndices(grid);
        var vb = Stream(vertices, tiles * grid.VerticesPerTile, out int v, out uint vbSize);
        _cmd.IASetVertexBuffers(0, new VertexBufferView(vb.Address + (ulong)v, vbSize, (uint)sizeof(WaterVertex)));
        uint count = (uint)(tiles * grid.IndicesPerTile);
        _cmd.IASetIndexBuffer(indices.GPUVirtualAddress, count * sizeof(int), Format.R32_UInt);
        int sampler = -1;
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

    private void DrawWaterLayer(int image, uint count, bool foam, ref int sampler)
    {
        var pass = BindSprite(image, ref sampler);
        Pipeline(pass, BlendMode, SpriteDepth(foam ? 2 : 1), foam: foam);
        _cmd.DrawIndexedInstanced(count, 1, 0, 0, 0);
    }
}
#endif
