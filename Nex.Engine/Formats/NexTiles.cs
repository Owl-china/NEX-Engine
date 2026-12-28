using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;

namespace Nex.Engine.Formats;

/// <summary>
/// One theater, one immutable NEX index and one linear BC7_UNORM block stream.
/// Color is decoded only for requested templates. Only the offline importer reads TMP.
/// </summary>
internal sealed class NexTiles
{
    internal const uint Magic = 0x3354584E; // NXT3
    internal const int PageWidth = 1024;
    internal const int MaxRaw = 128 * 1024 * 1024;
    internal static readonly string[] Extensions = [".tem",".sno",".des",".urb",".ubn",".lun"];
    internal static bool Supported(string ext) => Array.IndexOf(Extensions,ext)>=0;
    private readonly record struct Location(int Offset, int Bytes, int Block, int Blocks);
    private readonly Dictionary<string,Location> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly byte[] _metadata;
    private readonly byte[] _revision;
    private readonly Bc7Dds _atlas;
    private readonly TileLight _light;
    internal IniFile Definitions { get; }
    internal IniFile ClassicDefinitions { get; }
    internal int[] WaterHistogram { get; }
    internal IEnumerable<string> Names => _entries.Keys;
    internal bool Contains(string name) => _entries.ContainsKey(name);

    internal NexTiles(string directory, string extension)
    {
        if (!Supported(extension)) throw new ArgumentException("Unknown NEX theater",nameof(extension));
        var stem = Path.Combine(directory,extension[1..]);
        if (!File.Exists(stem+".nxt") || !File.Exists(stem+".dds"))
            throw new FileNotFoundException($"缺少 NEX 基础地形 {stem}.nxt / .dds，请恢复配套的地形包。");
        using (var file = new BinaryReader(File.OpenRead(stem+".nxt")))
        {
            Check(file.ReadUInt32()==Magic);
            int length = file.ReadInt32();
            Check(length is > 0 and <= MaxRaw && file.BaseStream.Length is >40 and <=MaxRaw);
            var digest = file.ReadBytes(32);
            var packed = file.ReadBytes(checked((int)file.BaseStream.Length-40));
            Check(SHA256.HashData(packed).AsSpan().SequenceEqual(digest));
            // The verified body includes the matching BC7 digest and the world-space light field.
            _revision=digest;
            _metadata = new byte[length];
            Check(BrotliDecoder.TryDecompress(packed,_metadata,out int n) && n==length);
        }
        using var r = new BinaryReader(new MemoryStream(_metadata,false));
        Check(r.ReadString()==extension);
        int usedBlocks = r.ReadInt32();
        var bytes = File.ReadAllBytes(stem+".dds");
        Check(SHA256.HashData(bytes).AsSpan().SequenceEqual(r.ReadBytes(32)));
        _atlas = new Bc7Dds(bytes);
        Check(_atlas.Width==PageWidth && _atlas.Levels==1 && usedBlocks>0 &&
              usedBlocks<=_atlas.Width*_atlas.Height/16 && _atlas.Width*_atlas.Height/16-usedBlocks<PageWidth/4);
        int fieldWidth=r.ReadUInt16(),fieldHeight=r.ReadUInt16();
        Check((fieldWidth==512 || fieldWidth==1024) && fieldHeight==fieldWidth/2 &&
              fieldWidth*fieldHeight<=usedBlocks*16);
        _light=new TileLight(_atlas.Blocks(0)[..(fieldWidth*fieldHeight)],fieldWidth,fieldHeight);
        Definitions = IniFile.Parse(Blob(r,1024*1024));
        ClassicDefinitions = IniFile.Parse(Blob(r,1024*1024));
        WaterHistogram = new int[256];
        for(int i=0;i<256;i++) WaterHistogram[i]=r.ReadUInt16();
        int count = r.ReadInt32(), cursor = fieldWidth*fieldHeight/16;
        Check(count is >0 and <=65535);
        for(int i=0;i<count;i++)
        {
            var name = r.ReadString();
            int size=r.ReadInt32(), blocks=r.ReadInt32();
            Check(name.Length<=128 && name.EndsWith(extension,StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(name)==name && size>=4 && size<=_metadata.Length-r.BaseStream.Position &&
                blocks>=0 && blocks<=usedBlocks-cursor);
            Check(_entries.TryAdd(name,new((int)r.BaseStream.Position,size,cursor,blocks)));
            r.BaseStream.Position+=size;
            cursor+=blocks;
        }
        Check(cursor==usedBlocks && r.BaseStream.Position==_metadata.Length);
        Console.WriteLine($"NexTiles {extension[1..]} BC7 {_entries.Count} templates, {cursor} blocks");
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidDataException("NEX 地形索引、几何数据或 BC7 图集校验失败。");
    }

    private static byte[] Blob(BinaryReader reader,int cap)
    {
        int count=reader.ReadInt32();
        Check(count>0 && count<=cap);
        var bytes=reader.ReadBytes(count);
        Check(bytes.Length==count);
        return bytes;
    }

    internal TmpFile? Load(string name)
    {
        if (!_entries.TryGetValue(name,out var entry)) return null;
        using var r = new BinaryReader(new MemoryStream(_metadata,entry.Offset,entry.Bytes,false));
        int w=r.ReadUInt16(),h=r.ReadUInt16();
        Check(w>0 && h>0 && (long)w*h<=65536);
        var light=r.ReadBoolean()?_light:null;
        var table=new byte[r.ReadByte()+1];
        r.BaseStream.ReadExactly(table.AsSpan(1));
        byte[] Material(int count)
        {
            var codes=Read(r,count);
            for(int k=0;k<codes.Length;k++)
            {
                Check(codes[k]<table.Length);
                codes[k]=table[codes[k]];
            }
            return codes;
        }
        byte[] colors=Array.Empty<byte>();
        if(entry.Blocks!=0)
        {
            // An aligned group of blocks is just another 4-pixel-wide BC7 image.
            // No atlas-wide RGBA cache, no filtering across unrelated silhouettes.
            Bc7.Decompress<ColorRGBA<byte>,byte>(_atlas.Blocks(0).Slice(entry.Block*16,entry.Blocks*16),
                4,entry.Blocks*4,out colors);
        }
        int offset=0;
        var parts=new TmpImage[w*h];
        for(int i=0;i<parts.Length;i++)
        {
            byte channels=r.ReadByte();
            if(channels==0){parts[i]=new TmpImage();continue;}
            Check((channels&1)==1 && (channels&0xf0)==0);
            int x=r.ReadInt32(),y=r.ReadInt32(),ex=r.ReadInt32(),ey=r.ReadInt32();
            int ew=r.ReadInt32(),eh=r.ReadInt32();
            uint flags=r.ReadUInt32();
            byte level=r.ReadByte(),surface=r.ReadByte(),ramp=r.ReadByte();
            var radar=Read(r,6);
            Check(((flags&2)!=0)==((channels&2)!=0) && ((flags&1)!=0)==((channels&4)!=0));
            var control=Material(900);
            var z=(channels&2)!=0 ? Read(r,900) : null;
            byte[]? extra=null,ez=null,extraColor=null;
            var color=TileFootprint.Unpack(control,60,30,true,colors,ref offset);
            if((channels&4)!=0)
            {
                Check(Math.Abs((long)ew)<=4096 && Math.Abs((long)eh)<=4096);
                int len=Math.Abs(ew*eh);
                extra=Material(len);
                if((channels&8)!=0)ez=Read(r,len);
                extraColor=TileFootprint.Unpack(extra,Math.Abs(ew),Math.Abs(eh),false,colors,ref offset);
            }
            parts[i]=new TmpImage {
                X=x,Y=y,ExtraX=ex,ExtraY=ey,ExtraWidth=ew,ExtraHeight=eh,Flags=flags,
                Height=level,TerrainType=surface,RampType=ramp,
                RadarRedLeft=radar[0], RadarGreenLeft=radar[1], RadarBlueLeft=radar[2],
                RadarRedRight=radar[3], RadarGreenRight=radar[4], RadarBlueRight=radar[5],
                TileData=control,ZData=z,ExtraData=extra,ExtraZData=ez,TileRgba=color,ExtraRgba=extraColor,Light=light
            };
        }
        Check(offset==colors.Length && r.BaseStream.Position==r.BaseStream.Length);
        return new TmpFile(w,h,60,30,parts) { GroundRevision=_revision, GroundOffset=entry.Offset };
    }

    private static byte[] Read(BinaryReader r,int n)
    {
        Check(n>=0 && r.BaseStream.Length-r.BaseStream.Position>=n);
        return r.ReadBytes(n);
    }
}

// Common phase across the map. Sample at the native source before any clipping or minification.
internal sealed class TileLight
{
    private readonly int width,maskX,maskY;
    private readonly sbyte[] delta;
    internal TileLight(ReadOnlySpan<byte> blocks,int w,int h)
    {
        width=w;maskX=w-1;maskY=h-1;
        Bc7.Decompress<ColorRGBA<byte>,byte>(blocks,w,h,out byte[] decoded);
        delta=new sbyte[w*h];
        for(int i=0;i<delta.Length;i++) delta[i]=(sbyte)(decoded[i*4]-128);
    }
    public int At(int x,int y) => delta[(y&maskY)*width+(x&maskX)];
}

/// <summary>Shared, deterministic sparse 4×4 traversal. Control 0 is an exact hole.</summary>
internal static class TileFootprint
{
    // Pixel offsets in the 4,8,...,60,...,4,0 diamond, in 4x4 block order.
    private static readonly int[] Diamond = MakeDiamond();

    private static int[] MakeDiamond()
    {
        var map=new int[60*32];
        Array.Fill(map,-1);
        int offset=0;
        for(int y=0;y<29;y++)
        {
            int inset=2*Math.Abs(y-14);
            for(int x=inset;x<60-inset;x++)
                map[((y>>2)*15+(x>>2))*16+(y&3)*4+(x&3)]=offset++;
        }
        return map;
    }

    internal static byte[] Unpack(byte[] mask,int w,int h,bool diamond,byte[] src,ref int start,bool preserveAlpha=false)
    {
        var dst = new byte[mask.Length*4];
        Transfer(mask,w,h,diamond,src,dst,ref start,null,preserveAlpha);
        return dst;
    }

    internal static void Pack(byte[] mask,int w,int h,bool diamond,byte[] color,Stream blocks)
    {
        if(mask.Length!=(diamond ? 900 : w*h) || color.Length!=mask.Length*4)
            throw new InvalidDataException("Unexpected tile dimensions");
        int start=0;
        Transfer(mask,w,h,diamond,color,null,ref start,blocks);
    }

    private static void Transfer(byte[] mask,int w,int h,bool diamond,byte[] src,byte[]? dst,ref int start,Stream? blocks,bool preserveAlpha=false)
    {
        int d=0;
        Span<byte> block=stackalloc byte[64];
        for(int y=0;y<h;y+=4)
        for(int x=0;x<w;x+=4,d+=16)
        {
            int count=0,red=0,green=0,blue=0,occupied=0;
            for(int i=0;i<16;i++)
            {
                int u=x+(i&3),v=y+(i>>2);
                int j=diamond ? Diamond[d+i] : u<w && v<h ? v*w+u : -1;
                if(j<0 || mask[j]==0)continue;
                count++;
                if(dst!=null)
                {
                    if(start>src.Length-64) throw new InvalidDataException("NEX block overflow");
                    src.AsSpan(start+i*4,4).CopyTo(dst.AsSpan(j*4));
                    dst[4*j+3]=preserveAlpha ? mask[j] : (byte)255;
                }
                else
                {
                    occupied|=1<<i;
                    var pixel=src.AsSpan(j*4,4);
                    pixel.CopyTo(block.Slice(i*4));
                    red+=pixel[0]; green+=pixel[1]; blue+=pixel[2];
                    block[i*4+3]=255;
                }
            }
            if(count==0)continue;
            if(dst!=null){start+=64;continue;}
            // Bleed colors only into unused texels in this block, never across tiles.
            for(int i=0;i<16;i++)if((occupied&(1<<i))==0)
            {
                block[4*i]=(byte)(red/count);
                block[4*i+1]=(byte)(green/count);
                block[4*i+2]=(byte)(blue/count);
                block[4*i+3]=255;
            }
            blocks!.Write(block);
        }
    }
}
