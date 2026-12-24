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
        private readonly Bc7Dds? dds;
        private readonly byte[]? pixels;
        private readonly int width;
        public bool Compressed => dds != null;
        public Material(string file,int w)
        {
            width=w;
            dds=Bc7Dds.ForPng(file,w,w/2,w==2048 ? 5 : 2);
            if(dds!=null)return;
            var png=PngDecoder.Decode(file);
            if(png.Width!=w || png.Height!=w/2)throw new InvalidDataException(file);
            pixels=png.Rgba;
        }
        public byte[] Level(int level)
        {
            if(dds!=null)
            {
                int w=width>>level;
                Bc7.Decompress<ColorRGBA<byte>,byte>(dds.Blocks(level),w,w/2,out byte[] rgba);
                return rgba;
            }
            var data=pixels!;
            for(int i=0;i<level;i++)data=Reduce(data,width>>i);
            return data;
        }
        public DetailPlane Plane(int level) => dds!=null ?
            new DetailPlane(dds,level) : new DetailPlane(Level(level));
    }

    // V4 detail is sampled in world-space scanlines. Keep BC7 and decode contiguous
    // 64 KiB strips, shared across workers. Evicted strips remain valid for existing readers.
    private sealed class DetailPlane
    {
        private const int Shift=16, Bytes=1<<Shift;
        private static readonly Queue<(DetailPlane Plane,int Slot)> resident=new();
        private const int MaxStrips=96*1024*1024/Bytes;
        private readonly Bc7Dds? dds;
        private readonly int level;
        private readonly byte[]? fallback;
        private readonly byte[]?[] strips;
        public DetailPlane(byte[] rgba){ fallback=rgba; strips=[]; }
        public DetailPlane(Bc7Dds dds,int level)
        {
            this.dds=dds;
            this.level=level;
            strips=new byte[dds.Blocks(level).Length*4/Bytes][];
        }
        public Vector3 Pixel(int offset)
        {
            var p=fallback;
            if(p==null)
            {
                int slot=offset>>Shift;
                p=Volatile.Read(ref strips[slot]) ?? Fill(slot);
                offset&=Bytes-1;
            }
            return new Vector3(p[offset],p[offset+1],p[offset+2]);
        }
        private byte[] Fill(int slot)
        {
            lock(this)
            {
                if(Volatile.Read(ref strips[slot]) is {} ready)return ready;
                int w=dds!.Width>>level;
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
