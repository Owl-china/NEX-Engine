#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nex.Engine.Formats;
using static Nex.App.MediaRules;

namespace Nex.App;

internal sealed record CampaignVoice(string Event, string Side, string File);

/// <summary>Read-only voice references. SoundBank owns decoding, playback and clip lifetimes.</summary>
internal sealed class CampaignVoices
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly string[] Sides = ["Allied", "Russian", "Yuri"];
    private readonly MediaCatalog media;
    private readonly bool expansion;
    private readonly IniFile eva, sound;
    private readonly Dictionary<string, List<CampaignVoice>> linked = new(Names);

    internal IReadOnlyList<CampaignVoice> Advisors { get; }
    internal IReadOnlyList<CampaignVoice> Dialogues { get; }
    internal IReadOnlyDictionary<string, string> TextOnly { get; }
    internal string? Text(string eventName) => Field(eva.GetSection(eventName), "Text");

    internal CampaignVoices(MediaCatalog media, bool expansion, IniSection? associations = null)
    {
        this.media = media;
        this.expansion = expansion;
        // The original English Text fields use Windows punctuation, not UTF-8.
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;
        IniFile Read(string stem) => IniFile.ParseText(encoding.GetString(
            media.Read(stem + (expansion ? "md.ini" : ".ini")) ?? []));
        eva = Read("eva");
        sound = Read("sound");
        var advisors = new List<CampaignVoice>();
        var dialogues = new List<CampaignVoice>();
        var silent = new Dictionary<string, string>(Names);
        var registered = new HashSet<string>(Names);
        if (eva.GetSection("DialogList") is {} list)
        foreach (var value in list.Values.Values)
        {
            // Disabled rows such as "121=;Mis_..." must stay disabled.
            if (Clean(value) is not {} name || !registered.Add(name) || eva.GetSection(name) is not {} section)
                continue;
            var announcer = name.StartsWith("EVA_", StringComparison.OrdinalIgnoreCase);
            var unit = name.StartsWith("Unit_", StringComparison.OrdinalIgnoreCase);
            var samples = new HashSet<string>(Names);
            foreach (var side in Sides)
            {
                if (Field(section, side) is not {} file) continue;
                // Keep the three selectable EVA mappings, even when two sides share a sample.
                if (!samples.Add(file) && !announcer) continue;
                string speaker = announcer ? side :
                    name.StartsWith("Unit_Eva_", StringComparison.OrdinalIgnoreCase) ? "Allied" :
                    name.StartsWith("Unit_Sofia_", StringComparison.OrdinalIgnoreCase) ? "Russian" : "";
                (announcer || unit ? advisors : dialogues).Add(new(name, speaker, Sample(file)));
            }
            if (samples.Count == 0 && Text(name) is {} text) silent[name] = text;
        }

        // Some spoken lines are ambient or unit events, absent from the EVA list.
        // The INI links these to scenarios without scheduling or running any map action.
        if (associations != null)
        foreach (var (name, raw) in associations.Values)
        {
            if (Clean(raw) is not {} targets) continue;
            var files = SoundFiles(name, includeUnmarked: true).Distinct(Names).ToArray();
            if (files.Length == 0) continue;
            var clips = files.Select(file => new CampaignVoice(name, "", file)).ToArray();
            foreach (var target in targets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (target.EndsWith("MD.MAP", StringComparison.OrdinalIgnoreCase) != expansion) continue;
                if (!linked.TryGetValue(target, out var entries)) linked[target] = entries = new();
                entries.AddRange(clips);
            }
        }
        dialogues.AddRange(linked.Values.SelectMany(entries => entries));
        Advisors = advisors;
        Dialogues = dialogues.DistinctBy(v => v.Event + "\0" + v.File, Names).ToArray();
        TextOnly = silent;
    }

    internal string? Indexed(bool speech,int index)=>
        Field((speech?eva:sound).GetSection(speech?"DialogList":"SoundList"),index.ToString());

    private static string Sample(string name)
    {
        var file = name.TrimStart('$').Trim();
        return file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".aud", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }

    private IEnumerable<string> SoundFiles(string name, bool includeUnmarked)
    {
        if (sound.GetSection(name) is {} section)
        {
            if (Field(section, "Sounds") is not {} sounds) yield break;
            foreach (string token in sounds.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
                if ((includeUnmarked || token.StartsWith('$')) && Sample(token) is { Length: > 0 } file)
                    yield return file;
            yield break;
        }
        var direct = Sample(name);
        if (media.Find(direct + ".wav") != null || media.Find(direct + ".aud") != null) yield return direct;
    }

    internal IReadOnlyList<CampaignVoice> ForMap(IniFile map, string scenario)
    {
        var result = new List<CampaignVoice>();
        var seen = new HashSet<string>(Names);
        void Add(CampaignVoice voice)
        {
            if (voice.File.Length > 0 && seen.Add(voice.File)) result.Add(voice);
        }
        var side = scenario.StartsWith("SOV", StringComparison.OrdinalIgnoreCase) ? "Russian" : "Allied";
        foreach (var (kind, type, value) in CampaignReferences.Read(map))
        {
            if (kind is not (19 or 21 or 99) || type is not (6 or 7) || Clean(value) is not {} name) continue;
            if (eva.GetSection(name) is {} section)
            {
                if (Field(section, side) is {} file) Add(new(name, side, Sample(file)));
                continue;
            }
            // '$' isolates spoken variants from radio noise and unrelated ambient loops.
            foreach (var file in SoundFiles(name, includeUnmarked: type == 6 || kind == 21))
                Add(new(name, "", file));
        }
        // Original mission IDs also identify lines cut from the map, including unused briefings.
        if (scenario.Length >= 5 && int.TryParse(scenario.AsSpan(3, 2), out int number))
        {
            string prefix = "Mis_" + (expansion ? "x" : "") + scenario[0] + number + "_";
            string transmission = scenario[0] + scenario.Substring(3, 2) + "_p";
            foreach (var voice in Dialogues)
                if (voice.Event.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || voice.Event.StartsWith(transmission, StringComparison.OrdinalIgnoreCase))
                    Add(voice);
        }
        if (linked.TryGetValue(scenario, out var extras))
            foreach (var voice in extras) Add(voice);
        return result;
    }
}
#endif
