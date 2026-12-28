#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    // V3 has seven frequently sampled planes. Decode only the requested zoom level.
    private sealed class Material
    {
        private readonly Bc7Dds dds;
        public Material(string file,int w) => dds=Bc7Dds.Ground(file,w,w/2,w==2048 ? 5 : 2);
        public byte[] Level(int level)
        {
            int w=dds.Width>>level;
            Bc7.Decompress<ColorRGBA<byte>,byte>(dds.Blocks(level),w,w/2,out byte[] rgba);
            return rgba;
        }
        public DetailPlane Plane(int level) => new(dds,level);
    }

    // V4 detail is sampled in world-space scanlines. Keep BC7 and decode contiguous
    // 64 KiB strips, shared across workers. Evicted strips remain valid for existing readers.
    private sealed class DetailPlane
    {
        private const int Shift=16, Bytes=1<<Shift;
        private static readonly Queue<(DetailPlane Plane,int Slot)> resident=new();
        private const int MaxStrips=96*1024*1024/Bytes;
        private readonly Bc7Dds dds;
        private readonly int level;
        private readonly byte[]?[] strips;
        public DetailPlane(Bc7Dds dds,int level)
        {
            this.dds=dds;
            this.level=level;
            strips=new byte[dds.Blocks(level).Length*4/Bytes][];
        }
        public Vector3 Pixel(int offset)
        {
            int slot=offset>>Shift;
            var p=Volatile.Read(ref strips[slot]) ?? Fill(slot);
            offset&=Bytes-1;
            return new Vector3(p[offset],p[offset+1],p[offset+2]);
        }
        private byte[] Fill(int slot)
        {
            lock(this)
            {
                if(Volatile.Read(ref strips[slot]) is {} ready)return ready;
                int w=dds.Width>>level;
                var blocks=dds.Blocks(level).Slice(slot*(Bytes/4),Bytes/4);
                Bc7.Decompress<ColorRGBA<byte>,byte>(blocks,w,Bytes/(4*w),out byte[] rgba);
                lock(resident)
                {
                    if(resident.Count>=MaxStrips)
                    {
                        var old=resident.Dequeue();
                        Volatile.Write(ref old.Plane.strips[old.Slot],null);
                    }
                    Volatile.Write(ref strips[slot],rgba);
                    resident.Enqueue((this,slot));
                }
                return rgba;
            }
        }
    }
}
#endif
