#if NEX_BETA
using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Nex.Engine;

public sealed partial class VoxelSprite
{
    // 仅保存合成后的 CPU 像素，设备纹理仍由当前窗口创建。光栅化算法变化时递增版本。
    private static class BakeCache
    {
        private const int MaxGroup = 32 * 1024 * 1024;
        private const int MaxDisk = 256 * 1024 * 1024;
        private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Cache", "Voxel-v1");
        private static readonly bool Enabled = Environment.GetEnvironmentVariable("NEX_VOXEL_CACHE") != "0";
        private static long _bytes = -1;

        public static string? Key(
            (VoxelGrid Grid, float OriginX, float OriginY, float OriginZ, float CellWidth)[] sources,
            (byte R, byte G, byte B)[] shades, int directions, float brightness, float roll)
        {
            if (!Enabled || directions is < 1 or > 256) return null;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            ReadOnlySpan<float> settings = [directions, brightness, roll, Supersample, VoxelsPerCell,
                VerticalScale, SceneLight.DirectionX, SceneLight.DirectionY, SceneLight.DirectionZ,
                SceneLight.Alpha, SceneLight.LevelScale, sources.Length];
            hash.AppendData(MemoryMarshal.AsBytes(settings));
            hash.AppendData(MemoryMarshal.AsBytes(shades.AsSpan()));
            foreach (var part in sources)
            {
                ReadOnlySpan<float> geometry = [part.OriginX, part.OriginY, part.OriginZ, part.CellWidth];
                hash.AppendData(MemoryMarshal.AsBytes(geometry));
                part.Grid.AppendTo(hash);
            }
            return Path.Combine(Folder, Convert.ToHexString(hash.GetHashAndReset()) + ".vxb");
        }

        public static VoxelRaster[]? Read(string? path, int directions)
        {
            if (path == null || !File.Exists(path)) return null;
            try
            {
                using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (input.Length is <= 64 or > MaxGroup) return null;
                Span<byte> header = stackalloc byte[64];
                input.ReadExactly(header);
                if (!header[..32].SequenceEqual(Convert.FromHexString(Path.GetFileNameWithoutExtension(path))))
                    return null;
                var bytes = new byte[(int)input.Length - 64];
                input.ReadExactly(bytes);
                if (!header[32..].SequenceEqual(SHA256.HashData(bytes))) return null;
                using var stream = new BrotliStream(new MemoryStream(bytes), CompressionMode.Decompress);
                using var reader = new BinaryReader(stream);
                var result = new VoxelRaster[directions];
                int remaining = MaxGroup;
                for (int i = 0; i < directions; i++)
                {
                    int w = reader.ReadInt32(), h = reader.ReadInt32();
                    float x = reader.ReadSingle(), y = reader.ReadSingle();
                    if (w is < 1 or > 16384 || h is < 1 or > 16384 || !float.IsFinite(x) || !float.IsFinite(y)
                        || (long)w * h * 4 > remaining) return null;
                    var pixels = new byte[w * h * 4];
                    remaining -= pixels.Length;
                    stream.ReadExactly(pixels);
                    result[i] = new VoxelRaster(w, h, pixels, x, y);
                }
                return stream.ReadByte() < 0 ? result : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return null;
            }
        }

        public static void Save(string? path, VoxelRaster[] group)
        {
            if (path == null) return;
            long total = 0;
            foreach (var raster in group) total += raster.Pixels.Length;
            if (total > MaxGroup) return;
            string? temp = null;
            try
            {
                if (_bytes < 0)
                {
                    var directory = Directory.CreateDirectory(Folder);
                    long used = 0;
                    foreach (var file in directory.EnumerateFiles("*.vxb")) used += file.Length;
                    _bytes = used;
                }
                if (_bytes >= MaxDisk) return;
                using var data = new MemoryStream();
                using (var encoder = new BrotliStream(data, CompressionLevel.Fastest, leaveOpen: true))
                using (var writer = new BinaryWriter(encoder))
                {
                    foreach (var r in group)
                    {
                        writer.Write(r.Width);
                        writer.Write(r.Height);
                        writer.Write(r.AnchorX);
                        writer.Write(r.AnchorY);
                        writer.Write(r.Pixels);
                    }
                }
                long size = data.Length + 64;
                if (size > MaxGroup || _bytes + size > MaxDisk) return;
                var packed = data.GetBuffer().AsSpan(0, (int)data.Length);
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(Convert.FromHexString(Path.GetFileNameWithoutExtension(path)));
                    output.Write(SHA256.HashData(packed));
                    output.Write(packed);
                }
                File.Move(temp, path, overwrite: true);
                temp = null;
                _bytes += size;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally
            {
                if (temp != null)
                {
                    try { File.Delete(temp); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
        }
    }
}
#endif
