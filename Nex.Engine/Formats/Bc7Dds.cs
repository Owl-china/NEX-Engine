using System;
using System.IO;
using System.Numerics;
using System.Buffers.Binary;

namespace Nex.Engine.Formats;

// Single-surface DX10 DDS. BC7_UNORM keeps the terrain's existing byte-space blending.
public sealed class Bc7Dds
{
    private readonly byte[] data;
    private readonly int[] offsets;
    public int Width { get; }
    public int Height { get; }
    public int Levels => offsets.Length - 1;
    public static bool Enabled { get; } = Environment.GetEnvironmentVariable("NEX_GROUND_DDS") != "0";

    public static Bc7Dds? ForPng(string png, int width = 0, int height = 0, int minLevels = 1)
    {
        if (!Enabled) return null;
        string file = Path.ChangeExtension(png, ".dds");
        if (!File.Exists(file)) return null;
        try
        {
            if (File.Exists(png) && File.GetLastWriteTimeUtc(png) > File.GetLastWriteTimeUtc(file)) return null;
            var dds = new Bc7Dds(File.ReadAllBytes(file));
            if ((width > 0 && dds.Width != width) || (height > 0 && dds.Height != height) ||
                dds.Levels < minLevels) throw new InvalidDataException("DDS size or mip count");
            return dds;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine($"DDS fallback {file}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Decode one CPU material panel. Remove only the right/bottom block-alignment gutter.</summary>
    public DecodedImage DecodeColor(int width=0,int height=0)
    {
        width=width==0?Width:width;
        height=height==0?Height:height;
        if(width<=0 || height<=0 || (uint)(Width-width)>3 || (uint)(Height-height)>3)
            throw new InvalidDataException("BC7 panel crop");
        AssetRipper.TextureDecoder.Bc.Bc7.Decompress<AssetRipper.TextureDecoder.Rgb.Formats.ColorRGBA<byte>,byte>(
            Blocks(0),Width,Height,out byte[] rgba);
        if(width==Width && height==Height)return new(Width,Height,rgba);
        var cropped=new byte[checked(width*height*4)];
        for(int y=0;y<height;y++)
            rgba.AsSpan(4*y*Width,4*width).CopyTo(cropped.AsSpan(4*y*width));
        return new(width,height,cropped);
    }

    // A color panel has one runtime source. Authoring PNGs are not an alternate game version.
    public static Bc7Dds Ground(string path,int width=0,int height=0,int minLevels=1)
    {
        string file=Path.ChangeExtension(path,".dds");
        var data=new Bc7Dds(File.ReadAllBytes(file));
        if ((width>0 && data.Width!=width) || (height>0 && data.Height!=height) || data.Levels<minLevels)
            throw new InvalidDataException("Invalid NEX BC7 surface "+file);
        return data;
    }
    public static DecodedImage Panel(string path,int width=0,int height=0) =>
        Ground(path,(width+3)&~3,(height+3)&~3).DecodeColor(width,height);

    /// <summary>Decode directly into an existing colour plane. The caller can append relief rows.</summary>
    public void DecodeInto(Span<byte> rgba)
    {
        if(rgba.Length!=checked(Width*Height*4))throw new InvalidDataException("BC7 plane size");
        AssetRipper.TextureDecoder.Bc.Bc7.Decompress<AssetRipper.TextureDecoder.Rgb.Formats.ColorRGBA<byte>,byte>(
            Blocks(0),Width,Height,rgba);
    }

    // NCV1: dimensions, used 4x4 blocks, paired DDS digest, then one lossless alpha byte
    // per texel. The DDS contains the same row-major non-empty block stream as NexTiles.
    public static DecodedImage MaskedPanel(string path,int width=0,int height=0)
    {
        using var file=new BinaryReader(File.OpenRead(Path.ChangeExtension(path,".coverage")));
        if(file.ReadUInt32()!=0x3156434E)throw new InvalidDataException("Expected NCV1 coverage");
        int w=file.ReadInt32(),h=file.ReadInt32(),blocks=file.ReadInt32();
        if(w is <1 or >8192 || h is <1 or >8192 || w*h>16*1024*1024 ||
           (width>0 && w!=width) || (height>0 && h!=height) ||
           blocks<=0 || blocks>((w+3)/4)*((h+3)/4))
            throw new InvalidDataException("BC7 coverage dimensions");
        var digest=file.ReadBytes(32);
        var data=File.ReadAllBytes(path);
        if(!System.Security.Cryptography.SHA256.HashData(data).AsSpan().SequenceEqual(digest))
            throw new InvalidDataException("BC7 and coverage do not match");
        var page=new Bc7Dds(data);
        if(page.Levels!=1 || page.Width!=NexTiles.PageWidth ||
           page.Height!=4*((blocks+page.Width/4-1)/(page.Width/4)))
            throw new InvalidDataException("BC7 block page dimensions");
        byte[] alpha=new byte[w*h];
        using(var control=new System.IO.Compression.ZLibStream(file.BaseStream,System.IO.Compression.CompressionMode.Decompress))
        {
            control.ReadExactly(alpha);
            if(control.ReadByte()!=-1)throw new InvalidDataException("Excess BC7 coverage data");
        }
        AssetRipper.TextureDecoder.Bc.Bc7.Decompress<AssetRipper.TextureDecoder.Rgb.Formats.ColorRGBA<byte>,byte>(
            page.Blocks(0)[..(blocks*16)],4,blocks*4,out byte[] colors);
        int offset=0;
        var pixels=TileFootprint.Unpack(alpha,w,h,false,colors,ref offset,preserveAlpha:true);
        if(offset!=colors.Length)throw new InvalidDataException("Unused BC7 coverage blocks");
        return new(w,h,pixels);
    }

    public Bc7Dds(byte[] bytes)
    {
        int Read(int i) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i,4));
        if (bytes.Length < 148 || Read(0) != 0x20534444 || Read(4) != 124 ||
            Read(76) != 32 || (Read(80) & 4) == 0 || Read(84) != 0x30315844 ||
            Read(128) != 98 || Read(132) != 3 || (Read(136) & 4) != 0 || Read(140) != 1 ||
            Read(112) != 0 || Read(24) > 1)
            throw new InvalidDataException("Expected 2D BC7_UNORM DX10 DDS");
        Width = Read(16);
        Height = Read(12);
        int levels = Read(28);
        if (Width is < 4 or > 16384 || Height is < 4 or > 16384 ||
            (Width | Height) % 4 != 0 || levels < 1 ||
            levels > 1 + BitOperations.Log2((uint)Math.Max(Width,Height)))
            throw new InvalidDataException("Invalid BC7 dimensions");
        data = bytes;
        offsets = new int[levels + 1];
        offsets[0] = 148;
        for (int i = 0; i < levels; ++i)
            offsets[i+1] = checked(offsets[i] + RowBytes(i) * Rows(i));
        if (offsets[levels] != data.Length) throw new InvalidDataException("DDS payload length");
        // BC7 mode is selected by the first set bit. Reject reserved blocks before decoding.
        for (int p=148;p<data.Length;p+=16)
            if (data[p]==0) throw new InvalidDataException("Reserved BC7 block mode");
    }

    public int RowBytes(int level) => ((Math.Max(1,Width >> level) + 3) / 4) * 16;
    public int Rows(int level) => (Math.Max(1,Height >> level) + 3) / 4;
    public ReadOnlySpan<byte> Blocks(int level) => data.AsSpan(offsets[level], offsets[level+1]-offsets[level]);
}

