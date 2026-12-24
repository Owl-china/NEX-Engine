using System;
using System.IO;
using System.Text;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>诊断模式：验证自研 MIX / SHP / PAL 解析链路是否可用。</summary>
internal static class ProbeReport
{
    private static readonly string[] TestFiles =
    {
        "gi.shp", "cons.shp", "engineer.shp", "ggrefn.shp",
        "unittem.pal", "temperat.pal", "clear01.tem", "tib01.tem", "tib02.tem", "tib05.tem",
    };

    public static string Run()
    {
        var report = new StringBuilder();

        var directory = Ra2AssetLibrary.FindGameDirectory();
        report.AppendLine($"游戏目录: {directory ?? "(未找到)"}");
        if (directory is null)
            return report.ToString();

        using var library = Ra2AssetLibrary.Open(directory);
        report.AppendLine($"ra2.mix 条目数: {library.Root.Count}");

        report.AppendLine("--- Blowfish 自检 ---");
        report.AppendLine("向量1: " + DescribeDecrypt(new byte[8], "4EF997456198DD78"));
        report.AppendLine("向量2: " + DescribeDecrypt(Hex("FEDCBA9876543210"), "0ACEAB0FC6A0A28D"));

        var mixPath = Path.Combine(directory, "ra2.mix");
        var head = new byte[92];
        using (var stream = new FileStream(mixPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            stream.ReadExactly(head);
        }

        var keyBlock = new byte[80];
        Array.Copy(head, 4, keyBlock, 0, 80);
        var key = MixKeyProvider.Unwrap(keyBlock);
        report.AppendLine($"解出的 Blowfish 密钥: {BitConverter.ToString(key[..16]).Replace("-", " ")} ...");

        var cipher = new Blowfish(key);
        var block = new byte[8];
        Array.Copy(head, 84, block, 0, 8);
        var plain = new byte[8];
        cipher.DecryptBlock(block, plain);
        report.AppendLine($"首分组明文: {BitConverter.ToString(plain).Replace("-", " ")}");
        report.AppendLine($"  numFiles(u16)={plain[0] | (plain[1] << 8)} dataSize(u32)={plain[2] | (plain[3] << 8) | (plain[4] << 16) | (plain[5] << 24)}");
        report.AppendLine($"  文件长度={new FileInfo(mixPath).Length}");

        report.AppendLine("--- 哈希检测 ---");
        foreach (var name in new[] { "conquer.mix", "temperat.mix", "gi.shp" })
        {
            var classic = MixArchive.HashClassic(name);
            var crc = MixArchive.HashCrc32(name);
            report.AppendLine($"{name}: classic=0x{classic:X8} 存在={library.Root.Index.ContainsKey(classic)}, "
                + $"crc32=0x{crc:X8} 存在={library.Root.Index.ContainsKey(crc)}");
        }

        report.AppendLine("--- 嵌套包 ---");
        foreach (var name in new[] { "conquer.mix", "temperat.mix", "tem.mix", "generic.mix" })
        {
            try
            {
                using var child = library.Root.OpenNested(name);
                report.AppendLine(child is null ? $"  {name}: 索引中不存在" : $"  {name}: {child.Count} 条目");
            }
            catch (Exception exception)
            {
                report.AppendLine($"  {name}: 打开失败 {exception.GetType().Name}: {exception.Message}");
            }
        }

        foreach (var (name, archive) in library.OpenNestedArchives())
            report.AppendLine($"  嵌套包 {name}: {archive.Count} 条目");

        // VXL / HVA 自检：解析每个载具的体素模型，并离线烘焙一张精灵图供目视核对
        try
        {
            var bakePalette = library.LoadPalette("unittem.pal")
                ?? throw new InvalidDataException("ra2.mix 中找不到 unittem.pal");

            // 体素调色板自检：先确认包里到底有没有原版 .vpl（体素专用调色板）文件
            foreach (var name in new[] { "unit.vpl", "unitsno.vpl", "uniturb.vpl",
                         "temperat.vpl", "tem.vpl", "snow.vpl", "sno.vpl", "urban.vpl", "urb.vpl", "anim.vpl", "voxels.vpl" })
            {
                var vpl = library.ReadFile(name);
                if (vpl is null)
                {
                    report.AppendLine($"{name}: 未找到");
                    continue;
                }

                var vplHead = new StringBuilder();
                for (var i = 0; i < Math.Min(16, vpl.Length); i++)
                    vplHead.Append(vpl[i].ToString("X2")).Append(' ');

                // 带上哈希，便于和外部同名文件比对（确认游戏包里那份与手头的 .vpl 是否同一份）
                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(vpl));
                report.AppendLine($"{name}: {vpl.Length} 字节，头 {vplHead}，SHA256 {hash[..16]}");
            }

            foreach (var name in new[] { "harv", "gtnk", "fv", "htnk", "mtnk", "ttnk",
                         "gtnktur", "fvtur", "htnktur", "mtnktur", "ttnktur",
                         "gtnkbarl", "htnkbarl", "mtnkbarl" })
            {
                var vxl = library.LoadVxl(name + ".vxl");
                if (vxl is null)
                {
                    report.AppendLine($"{name}.vxl: 未找到");
                    continue;
                }

                foreach (var limb in vxl.Limbs)
                {
                    report.AppendLine($"{name}.vxl 肢体 {limb.Name}: {limb.SizeX}x{limb.SizeY}x{limb.SizeZ}，"
                        + $"{limb.VoxelCount} 体素，scale={limb.Scale:F5}，法线类型={limb.NormalType}，"
                        + $"包围盒=({limb.Bounds[0]:F2}, {limb.Bounds[1]:F2}, {limb.Bounds[2]:F2})"
                        + $"-({limb.Bounds[3]:F2}, {limb.Bounds[4]:F2}, {limb.Bounds[5]:F2})");
                }

                var hva = library.LoadHva(name + ".hva");
                if (hva is null)
                {
                    report.AppendLine($"{name}.hva: 未找到");
                    continue;
                }

                var translation = hva.GetTranslation(0, 0);
                report.AppendLine($"{name}.hva: {hva.FrameCount} 帧，肢体 [{string.Join(", ", hva.LimbNames)}]，"
                    + $"第 0 帧平移=({translation.X:F3}, {translation.Y:F3}, {translation.Z:F3})");
            }

            var harv = library.LoadVxl("harv.vxl")
                ?? throw new InvalidDataException("ra2.mix 中找不到 harv.vxl");
            var raster = VoxelSprite.BakePixels(harv.Limbs[0], bakePalette, 120f);
            report.AppendLine($"烘焙结果: {raster.Width}x{raster.Height}，锚点=({raster.AnchorX:F1}, {raster.AnchorY:F1})");
        }
        catch (Exception exception)
        {
            report.AppendLine($"VXL/HVA 解析失败 {exception.GetType().Name}: {exception.Message}");
        }

        foreach (var name in TestFiles)
        {
            var data = library.ReadFile(name);
            if (data is null)
            {
                report.AppendLine($"{name}: 未找到");
                continue;
            }

            report.Append($"{name}: {data.Length} 字节");

            try
            {
                if (name.EndsWith(".shp", StringComparison.OrdinalIgnoreCase))
                {
                    var shp = ShpFile.Parse(data);
                    report.Append($"，画布 {shp.CanvasWidth}x{shp.CanvasHeight}，{shp.Frames.Count} 帧");
                    var first = shp.Frames[0];
                    report.Append($"，首帧 {first.Width}x{first.Height} @({first.X},{first.Y})");
                }
                else if (name.EndsWith(".pal", StringComparison.OrdinalIgnoreCase))
                {
                    var palette = Palette.Load(data);
                    report.Append($"，{palette.Count} 色");
                }
                else if (name.EndsWith(".tem", StringComparison.OrdinalIgnoreCase))
                {
                    var tmp = TmpFile.Parse(data);
                    report.Append($"，模板 {tmp.Width}x{tmp.Height}，单格 {tmp.BlockWidth}x{tmp.BlockHeight}，{tmp.Images.Count} 地块");
                }
            }
            catch (Exception exception)
            {
                report.Append($" TMP 解析失败({exception.Message})");
                try
                {
                    var shp = ShpFile.Parse(data);
                    var first = shp.Frames[0];
                    report.Append($"，按 SHP 解析: 画布 {shp.CanvasWidth}x{shp.CanvasHeight}，{shp.Frames.Count} 帧，"
                        + $"首帧 {first.Width}x{first.Height} @({first.X},{first.Y})");
                }
                catch (Exception shpException)
                {
                    report.Append($"，按 SHP 解析也失败({shpException.Message})");
                }
            }

            report.AppendLine();
        }

        return report.ToString();
    }

    private static string DescribeDecrypt(byte[] key, string cipherHex)
    {
        var cipher = new Blowfish(key);
        var output = new byte[8];
        cipher.DecryptBlock(Hex(cipherHex), output);
        return BitConverter.ToString(output).Replace("-", " ");
    }

    private static byte[] Hex(string text)
    {
        var bytes = new byte[text.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);

        return bytes;
    }
}
