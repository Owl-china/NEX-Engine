#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 开发工具：核对音效包（audio.idx / audio.bag）与 sound(md).ini 的解析结果。
/// 只读不播，输出每个事件有几个变体、每个采样多长、峰值与 RMS，
/// 用来判断「某条音效是否解出来了、解出来的对不对」。
/// </summary>
internal static class SoundProbe
{
    public static string Run(string[] args)
    {
        var report = new StringBuilder();

        var gameDirectory = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal)
            ? args[1]
            : Ra2AssetLibrary.FindGameDirectory();

        if (gameDirectory is null)
            return "找不到游戏目录（设置 RA2_DIR）";

        report.AppendLine($"游戏目录 {gameDirectory}");

        using var library = Ra2AssetLibrary.Open(gameDirectory);
        using var bank = SoundBank.Create(library, gameDirectory, withOutput: false);
        if (bank is null)
            return report.AppendLine("没有可用的音效包：language.mix / langmd.mix 里找不到 audio.bag + audio.idx").ToString();

        report.AppendLine($"音效条目 {bank.SoundCount}，事件 {bank.EventCount}");

        if (args.Length > 2 && args[2] == "--all")
        {
            Audit(report, bank, library.Media);
            return report.ToString();
        }

        for (var i = 2; i < args.Length; i++)
        {
            var name = args[i];
            var files = bank.FilesOf(name);
            if (files.Count == 0)
            {
                // 不是事件名时按采样名直接查
                AppendClip(report, bank, name);
                continue;
            }

            report.AppendLine($"[{name}] {files.Count} 个变体：{string.Join(' ', files)}");
            foreach (var file in files)
                AppendClip(report, bank, file);
        }

        return report.ToString();
    }

    // --soundprobe <游戏目录> --all：按实际加载优先级解码，原始副官表也要查，避免漏掉注册时跳过的文件。
    private static void Audit(StringBuilder report, SoundBank bank, MediaCatalog media)
    {
        var checkedFiles = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        static string Status(SoundClip? clip) =>
            clip == null || clip.SampleRate <= 0 || clip.Samples.Length == 0 ? "缺失或解码失败"
            : !clip.Samples.Any(x => x != 0) ? "静音" : "正常";
        string Check(string name)
        {
            if (checkedFiles.TryGetValue(name, out var result)) return result;
            return checkedFiles[name] = Status(bank.ReadClip(name));
        }

        report.AppendLine("类别\t事件或路径\t采样\t状态");
        foreach (var (package, file, clip) in bank.ReadSamples())
        {
            var status = Status(clip);
            checkedFiles.TryAdd(file, status);
            report.AppendLine($"音效包\t{package + 1}\t{file}\t{status}");
        }
        foreach (var entry in media.Entries.Where(e => e.Format is "wav" or "aud"))
            report.AppendLine($"散装\t{entry.Path}\t{entry.Name}\t{Check(entry.Path)}");
        foreach (var name in bank.EventNames.Order())
            foreach (var file in bank.FilesOf(name))
                report.AppendLine($"音效\t{name}\t{file}\t{Check(file)}");

        if (media.Read("evamd.ini") is not {} data)
        {
            report.AppendLine("副官\t-\tevamd.ini\t缺失");
            return;
        }
        var ini = IniFile.Parse(data);
        foreach (var side in new[] { "Allied", "Russian", "Yuri" })
        {
            if (side != "Yuri") bank.LoadAnnouncer(side == "Russian");
            foreach (var section in ini.Sections)
            {
                if (MediaRules.Field(section, side) is not {} file) continue;
                var result = Check(file);
                if (side != "Yuri" && !bank.FilesOf(section.Name).Contains(file, StringComparer.OrdinalIgnoreCase))
                    result += "，未正确注册";
                report.AppendLine($"{side}\t{section.Name}\t{file}\t{result}");
            }
        }
    }

    private static void AppendClip(StringBuilder report, SoundBank bank, string file)
    {
        var clip = bank.ReadClip(file);
        if (clip is null)
        {
            report.AppendLine($"  {file}：缺失");
            return;
        }

        var peak = 0;
        var sum = 0.0;
        foreach (var sample in clip.Samples)
        {
            var magnitude = Math.Abs((int)sample);
            if (magnitude > peak)
                peak = magnitude;

            sum += (double)sample * sample;
        }

        var rms = Math.Sqrt(sum / Math.Max(1, clip.Samples.Length));
        report.AppendLine(
            $"  {file}：{clip.Samples.Length} 采样 / {clip.SampleRate} Hz / {clip.Duration:F2}s / 峰值 {peak} / RMS {rms:F0}");
    }
}
#endif
