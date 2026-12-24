#if NEX_BETA
using System;
using System.Runtime.InteropServices;

namespace Nex.Engine;

// 同一个顶点供海面与白沫两次绘制使用。前 24 字节沿用精灵布局。
[StructLayout(LayoutKind.Sequential)]
public readonly record struct WaterVertex(float X, float Y, float Z, float U, float V,
    uint Color, float FoamU, float FoamV, uint FoamColor);

public sealed class WaterGrid
{
    public const int BatchSize = 256;
    public int Steps { get; }
    public int VerticesPerTile => (Steps + 1) * (Steps + 1);
    public int IndicesPerTile => Steps * Steps * 6;
    internal int[] Indices { get; }
    public ReadOnlySpan<int> Faces => Indices;

    // 每档只创建一次。GPU 索引缓冲归渲染设备所有，换窗口后重新上传。
    private static readonly Lazy<WaterGrid> Far = new(() => new(4));
    private static readonly Lazy<WaterGrid> Mid = new(() => new(8));
    private static readonly Lazy<WaterGrid> Near = new(() => new(16));
    public static WaterGrid Get(int steps) => steps switch
    {
        4 => Far.Value,
        8 => Mid.Value,
        16 => Near.Value,
        _ => throw new ArgumentOutOfRangeException(nameof(steps))
    };

    private WaterGrid(int n)
    {
        Steps = n;
        Indices = new int[BatchSize * IndicesPerTile];
        int index = 0;
        for (int tile = 0; tile < BatchSize; tile++)
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int p = tile * VerticesPerTile + j * (n + 1) + i;
            Indices[index++] = p;
            Indices[index++] = p + 1;
            Indices[index++] = p + n + 1;
            Indices[index++] = p + 1;
            Indices[index++] = p + n + 2;
            Indices[index++] = p + n + 1;
        }
    }
}

public sealed partial class SpriteRenderer
{
    public bool PrepareGpuFoam() => DrawList.PrepareFoam();

    public void DrawGpuWater(WaterGrid grid, int tiles, WaterVertex[] vertices, Texture surface, Texture foam)
    {
        if ((uint)tiles > WaterGrid.BatchSize || vertices.Length < tiles * grid.VerticesPerTile)
            throw new ArgumentOutOfRangeException(nameof(tiles));
        if (tiles == 0) return;
        if (!DrawList.PrepareFoam()) throw new InvalidOperationException("GPU foam unavailable");
        DrawList.Water(grid, tiles, vertices, surface.Id, foam.Id, null, 0);
    }

    public void DrawWaterGrid(WaterGrid grid, int tiles, WaterVertex[] vertices,
        Texture surface, Texture foam, int[] foamFaces, int foamCount)
    {
        if ((uint)tiles > WaterGrid.BatchSize || vertices.Length < tiles * grid.VerticesPerTile)
            throw new ArgumentOutOfRangeException(nameof(tiles));
        if ((uint)foamCount > foamFaces.Length || foamCount > tiles * grid.IndicesPerTile || foamCount % 3 != 0)
            throw new ArgumentOutOfRangeException(nameof(foamCount));
        if (tiles > 0)
            DrawList.Water(grid, tiles, vertices, surface.Id, foam.Id, foamFaces, foamCount);
    }
}
#endif
