#if NEX_BETA
using System;
using System.Numerics;
using System.Threading;
using Nex.Core;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    // 只保留视口附近的格子。索引在两个等距投影轴上回绕，实际命中还要核对世界格号。
    internal static int BedSlot(int x, int y, int width)
        => ((x-y) & (width-1)) + (((x+y) >> 1) & (width/2-1))*width;

    private sealed record FixedBed(long Cell, Bottom Floor, Habitat Habitat);
    private sealed class BedSamples
    {
        public int Cell = -1;
        public int Busy;
        public StaticPoint[] Points = [];
    }

    private struct StaticPoint
    {
        public float Depth, Shelf, Sounding, FinalSounding, Cover, Local;
    }

    // 不同区块可能映到同一槽。冲突的工作线程走直接计算，避免等待或读到半格数据。
    private readonly struct BedLease(BedSamples? entry) : IDisposable
    {
        public readonly BedSamples? Entry = entry;
        public void Dispose()
        {
            if (Entry != null) Volatile.Write(ref Entry.Busy,0);
        }
    }

    private sealed class BedCache
    {
        private readonly FixedBed?[] _beds = new FixedBed[256*128];
        private readonly BedSamples?[][] _points =
            [new BedSamples[256*128], new BedSamples[128*64], new BedSamples[64*32]];

        public void Terrain(OceanMesh mesh, LabFloor? lab, int cell, int x, int y, WaterTile tile,
            out Bottom floor, out Habitat habitat)
        {
            if (lab != null && lab.PlainWater[cell] != LabFloor.PlainKind.Unknown) { floor = default; habitat = default; return; }
            // 普通地图不依赖实验室跨度。水深图或配色变更时由窗口线程释放整个缓存。
            long key = lab == null ? ((long)x << 32) | (uint)y : cell;
            ref var slot = ref _beds[BedSlot(x,y,256)];
            var entry = Volatile.Read(ref slot);
            if (entry?.Cell == key)
            {
                floor = entry.Floor;
                habitat = entry.Habitat;
                return;
            }
            floor = mesh.FloorPatch(x,y,tile);
            habitat = mesh.HabitatAt(x,y);
            if (lab != null && !floor.Active && habitat.Flags == 0)
                lab.PlainWater[cell] = lab.VisibleGround(x,y,tile) ? LabFloor.PlainKind.WithGround : LabFloor.PlainKind.NoGround;
            else Volatile.Write(ref slot,new FixedBed(key,floor,habitat));
        }

        public BedLease Acquire(int x,int y,int steps)
        {
            int level = steps == 4 ? 0 : steps == 8 ? 1 : 2;
            ref var slot = ref _points[level][BedSlot(x,y,256 >> level)];
            var entry = Volatile.Read(ref slot);
            if (entry == null)
            {
                var created = new BedSamples { Points = new StaticPoint[(steps+1)*(steps+1)] };
                entry = Interlocked.CompareExchange(ref slot,created,null) ?? created;
            }
            return Interlocked.Exchange(ref entry.Busy,1) == 0 ? new BedLease(entry) : default;
        }
    }

    private BedCache? _bedCache;
    internal void ReleaseProjectionCache() => _bedCache = null;

    internal sealed partial class LabFloor
    {
        internal float GroundCoverage(int tx,int ty,float a,float b,float depth,float level)
        {
            int k = ty*Stride+tx;
            float safe = SampleCorner(_coastOpacity,k,a,b);
            float inner = Smooth((-SampleCorner(_rim,k,a,b)-1)/10);
            return Smooth((safe-.35f)*1.54f)*Smooth((depth-1.6f)/4.5f)*inner*(1-Smooth((level-.228f)*4.5f));
        }
    }
}
#endif

