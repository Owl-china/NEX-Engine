#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

// 与海面网格分开控制细纹和白沫的尺度。两张纹理均为无缝循环，只在首次显示水面时生成。
internal sealed partial class OceanMesh
{
    private const int FoamSize = 512;
    private const int Mask = FoamSize - 1;
    private float _foamDrift;
    private Texture? _spindrift;
    private readonly int[] _capFaces = new int[BatchSize * Steps * Steps * 6];
    private readonly int[] _capLengths = new int[MaxProjectionTiles];

    private static float Smooth(float t)
    {
        t = Saturate(t);
        return t * t * (3f - 2f * t);
    }

    private static byte[] BuildFoam(float filaments,byte[]? combined = null, byte[]? detail = null)
    {
        var random = new Random(1889);
        var field = new float[FoamSize * FoamSize];
        for (var i = 0; i < field.Length; i++) field[i] = 2f * random.NextSingle() - 1f;
        float At(int x, int y) => field[(x & Mask) + (y & Mask) * FoamSize];
        float Noise(float x, float y, int sx, int sy)
        {
            var ix = (int)MathF.Floor(x / sx) * sx;
            var iy = (int)MathF.Floor(y / sy) * sy;
            var fx = Smooth((x - ix) / sx);
            var fy = Smooth((y - iy) / sy);
            return float.Lerp(float.Lerp(At(ix, iy), At(ix + sx, iy), fx),
                float.Lerp(At(ix, iy + sy), At(ix + sx, iy + sy), fx), fy);
        }

        // Bake the seams of adjacent air pockets once into the existing alpha
        // channel. Seed addresses wrap along with the texture at either edge.
        float CellRim(float x,float y)
        {
            int ix=(int)MathF.Floor(x),iy=(int)MathF.Floor(y);
            float first=8,second=8;
            for(int j=iy-1;j<=iy+1;j++)
            for(int i=ix-1;i<=ix+1;i++)
            {
                float dx=i+.5f+.35f*At(i*16,j*8)-x;
                float dy=j+.5f+.35f*At(i*16+3,j*8+1)-y;
                float d=dx*dx+dy*dy;
                second=MathF.Min(second,MathF.Max(first,d));
                first=MathF.Min(first,d);
            }
            return Smooth(1-(MathF.Sqrt(second)-MathF.Sqrt(first))*6f);
        }
        var foam = new byte[field.Length * 4];
        for (var y = 0; y < FoamSize; y++)
        for (var x = 0; x < FoamSize; x++)
        {
            var k = (y * FoamSize + x) * 4;
            // 漂沫内部留出大小不同的空洞和细碎泡边，透明度由浪脊的破碎程度控制。
            float u = Noise(x, y, 16, 16), v = Noise(x + 48, y, 16, 16);
            var a = x + 5f * u + 1.4f * Noise(x, y, 4, 4);
            var b = y + 4f * v + 1.8f * Noise(x, y + 20, 4, 4);
            var pockets = Noise(a, b, 8, 4) + .6f * Noise(a, b, 4, 2) + .36f * At(x, y);
            var lace = Smooth(1f - MathF.Abs(pockets) * 4.8f);
            var bubbles = Smooth((pockets - .09f) * 2.8f);
            foam[k] = foam[k + 1] = foam[k + 2] = 255;
            float density=16f + 188f*bubbles + 201f*lace + 29f*At(x,y);
            if(filaments>0)
            {
                float rim=CellRim(a/16f,b/8f);
                density=float.Lerp(density,18+215*rim+120*bubbles+44*lace,.48f*filaments);
            }
            foam[k + 3] = (byte)Channel(density);
            if (combined != null)
            {
                // Reuse the seamless displacements and original alpha. Two flow bands
                // and a 2x2 repeat of the short-wave map fit in the otherwise white RGB.
                combined[k] = (byte)Channel(128+82*u+44*Noise(a,b,32,32));
                combined[k+1] = (byte)Channel(128+77*v+46*Noise(b+12,a+31,8,8));
                combined[k+2] = detail![4*((x&255)+(y&255)*DetailSize)];
                combined[k+3] = foam[k+3];
            }
        }
        return foam;
    }

    // 仅收集接触白沫的三角形，沿用原网格索引与深度。
    private int CollectCaps(int tile, int n)
    {
        var faces = _grid.Faces;
        int start = tile * n * n * 6;
        int write = start;
        // 顶点按投影区寻址，写出的索引相对各自的绘制批次。
        int batchStart = tile / BatchSize * BatchSize;
        int offset = batchStart * _grid.VerticesPerTile;
        int local = start - batchStart * _grid.IndicesPerTile;
        for (int i = local; i < local + n * n * 6; i += 3)
        {
            int a = faces[i], b = faces[i + 1], c = faces[i + 2];
            if (((_vertices[offset + a].FoamColor | _vertices[offset + b].FoamColor | _vertices[offset + c].FoamColor) >> 24) == 0) continue;
            _capFaces[write++] = a;
            _capFaces[write++] = b;
            _capFaces[write++] = c;
        }
        return write - start;
    }
}
#endif
