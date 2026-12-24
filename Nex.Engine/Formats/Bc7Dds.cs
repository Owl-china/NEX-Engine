#if NEX_BETA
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
#endif
