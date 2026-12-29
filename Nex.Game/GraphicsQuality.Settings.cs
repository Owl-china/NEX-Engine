#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Sections = System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, string>>;

namespace Nex.App;

public sealed partial record GraphicsQuality
{
    internal const string FileName = "GraphicsQuality.beta.ini";
    private const int TierCount = (int)QualityLevel.Ultra;

    // 每次加载只解析一次。检查整行，避免缺列导致后续档位错位。
    private sealed class Table
    {
        private const string Main = "GraphicsQuality";
        private const string Auto = Main + ".Auto";
        private const string Switches = Main + ".Minimum";
        private static readonly Sections shipped = ReadShipped();
        private readonly Sections? custom;
        private readonly Dictionary<string, int[]> rows = new(StringComparer.OrdinalIgnoreCase);
        private readonly Action<string> report;

        internal Table(string? text, Action<string> report)
        {
            custom = text is null ? null : UnitRules.ParseSections(text);
            this.report = report;
        }

        private static Sections ReadShipped()
        {
            using var stream = typeof(GraphicsQuality).Assembly.GetManifestResourceStream(FileName)
                ?? throw new InvalidDataException($"缺少内置画质配置 {FileName}");
            using var reader = new StreamReader(stream);
            return UnitRules.ParseSections(reader.ReadToEnd());
        }

        private int[] Values(string section, string key, int count, int min, int max,
            Func<int, bool>? allowed = null, bool strict = false)
        {
            if (rows.TryGetValue(key, out var cached)) return cached;
            int[]? Read(Sections? source)
            {
                if (source == null || !source.TryGetValue(section, out var entries) ||
                    !entries.TryGetValue(key, out var value)) return null;
                var parts = value.Split(',');
                var numbers = new int[count];
                bool valid = parts.Length == count;
                for (int i = 0; valid && i < count; i++)
                {
                    valid = int.TryParse(parts[i], out int n) && n >= min && n <= max &&
                        (allowed == null || allowed(n)) &&
                        (strict ? (i == 0 ? n == 0 : n > numbers[i-1]) : (i == 0 || n >= numbers[i-1]));
                    numbers[i] = n;
                }
                if (valid) return numbers;
                report($"[{section}] {key} 无效，已忽略该行");
                return null;
            }

            var resolved = Read(custom) ?? Read(shipped);
            if (resolved == null)
            {
                // 连构建源表也损坏时只采用安全下限，不允许错误值进入数组下标或纹理尺寸。
                report($"[{section}] {key} 缺少有效默认值，使用保守配置");
                resolved = new int[count];
                Array.Fill(resolved, section == Switches ? max : min);
                if (strict) Array.Fill(resolved, int.MaxValue, 1, count - 1);
            }
            return rows[key] = resolved;
        }

        internal int[] Row(string name, int min, int max, Func<int, bool>? allowed = null) =>
            Values(Main, name, TierCount, min, max, allowed);
        internal int Minimum(string name) => Values(Switches, name, 1, 1, TierCount + 1)[0];
        internal int[] Thresholds() => Values(Auto, "DedicatedMiB", TierCount, 0, 1048576, strict: true);
        internal int AutoNumber(string name, int min, int max) => Values(Auto, name, 1, min, max)[0];
    }

    // 所有预算和权限在这里展开。绘制线程不解析字符串，也不访问磁盘。
    internal sealed class Settings
    {
        private readonly GraphicsQuality[] profiles = new GraphicsQuality[TierCount];
        private readonly int[] thresholds;
        private readonly int largePixels, veryLargePixels, largeReserve, veryLargeReserve;

        internal static Settings Default { get; } = new(null);
        internal Settings(string? text, Action<string>? warn = null)
        {
            var table = new Table(text, warn ?? (s => Console.Error.WriteLine($"{FileName} {s}")));
            for (int i = 0; i < profiles.Length; i++)
                profiles[i] = new GraphicsQuality((QualityLevel)(i + 1), table);
            thresholds = table.Thresholds();
            largePixels = table.AutoNumber("LargePixels", 1, int.MaxValue - 1);
            veryLargePixels = table.AutoNumber("VeryLargePixels", 2, int.MaxValue);
            largeReserve = table.AutoNumber("LargeReserveMiB", 0, 1048576);
            veryLargeReserve = table.AutoNumber("VeryLargeReserveMiB", 0, 1048576);
            if (largePixels >= veryLargePixels || largeReserve > veryLargeReserve)
            {
                (warn ?? Console.Error.WriteLine)($"{FileName} 自动分档像素门槛或显存预留顺序无效");
                if (text != null)
                {
                    largePixels = Default.largePixels;
                    veryLargePixels = Default.veryLargePixels;
                    largeReserve = Default.largeReserve;
                    veryLargeReserve = Default.veryLargeReserve;
                }
                else
                {
                    largePixels = veryLargePixels = int.MaxValue;
                    largeReserve = veryLargeReserve = 0;
                }
            }
        }

        internal static Settings Load(string? path)
        {
            if (path == null) return Default;
            try { return new Settings(File.ReadAllText(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"{FileName} 无法读取，使用内置配置。{ex.Message}");
                return Default;
            }
        }

        internal GraphicsQuality Resolve(QualityLevel choice, long dedicatedMiB, int width, int height)
        {
            if (choice is >= QualityLevel.VeryLow and <= QualityLevel.Ultra)
                return profiles[(int)choice - 1];
            long pixels = (long)Math.Max(0, width) * Math.Max(0, height);
            long reserve = pixels > veryLargePixels ? veryLargeReserve : pixels > largePixels ? largeReserve : 0;
            for (int i = profiles.Length - 1; i > 0; i--)
                if (thresholds[i] != int.MaxValue &&
                    dedicatedMiB >= thresholds[i] + (profiles[i].Level >= QualityLevel.High ? reserve : 0))
                    return profiles[i];
            return profiles[0];
        }
    }
}
#endif
