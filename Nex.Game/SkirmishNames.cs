using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.App;

// PKT section names are archive filenames without an extension. Menu ordinals
// and terrain fingerprints are not stable identities for translated strings.
internal static class SkirmishNames
{
    private static T? TryRead<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or OverflowException) { return null; }
    }

    private static byte[]? Packed(string root, string pack, string file, string? nested = null)
    {
        using var archive = MixArchive.OpenFile(Path.Combine(root, pack));
        if (nested == null) return archive.ReadFile(file);
        using var child = archive.OpenNested(nested);
        return child?.ReadFile(file);
    }

    internal static Dictionary<uint,string> Load(string root, string package)
    {
        bool yr = package.Equals("multimd.mix", StringComparison.OrdinalIgnoreCase);
        string pkt = yr ? "missionsmd.pkt" : "missions.pkt";
        string csf = yr ? "ra2md.csf" : "ra2.csf";
        string language = yr ? "langmd.mix" : "language.mix";
        string rules = Path.Combine(AppContext.BaseDirectory, "rules");
        var names = new Dictionary<uint,string>();
        var tables = new List<CsfTable>();
        void AddTable(Func<byte[]?> read)
        {
            if (TryRead(() => read() is {} data ? CsfTable.Parse(data) : null) is {} table)
                tables.Add(table);
        }
        if (File.Exists(Path.Combine(root, csf))) AddTable(() => File.ReadAllBytes(Path.Combine(root, csf)));
#if NEX_BETA
        var media = TryRead(() => IniFile.Parse(File.ReadAllBytes(Path.Combine(rules, "CampaignMedia.ini"))));
        if (TryRead(() => CampaignLibrary.Folder(media?.GetSection("CampaignMedia"), "Localization")) is {} locale)
            AddTable(() => File.ReadAllBytes(Path.Combine(locale, csf)));
#endif
        AddTable(() => Packed(root, language, csf));
        if (tables.Count == 0)
            AddTable(() => File.ReadAllBytes(Path.Combine(root, "MixFiles", yr ? "langmd" : "language", csf)));

        void Register(string stem, string? key, bool titleOnly = false)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            string? title = null;
            foreach (var table in tables)
                if (!string.IsNullOrWhiteSpace(title = table.Lookup(key)?.Trim())) break;
            if (string.IsNullOrWhiteSpace(title)) return;
            if (titleOnly && title.LastIndexOfAny(['（','(']) is > 0 and var end)
                title = title[..end].TrimEnd();
            void Index(string file)
            {
                names.TryAdd(MixArchive.HashCrc32(file), title);
                names.TryAdd(MixArchive.HashClassic(file), title);
            }
            if (Path.HasExtension(stem)) Index(stem);
            else
            {
                Index(stem + ".map");
                if (!yr) Index(stem + ".mpr");
            }
        }

        var bytes = (File.Exists(Path.Combine(root, pkt)) ? TryRead(() => File.ReadAllBytes(Path.Combine(root, pkt))) : null)
            ?? TryRead(() => yr ? Packed(root, language, pkt) : Packed(root, "ra2.mix", pkt, "local.mix"))
            ?? TryRead(() => File.ReadAllBytes(Path.Combine(root, "MixFiles", yr ? "langmd" : "ra2/local", pkt)));
        if (bytes != null)
            foreach (var section in IniFile.Parse(bytes).Sections)
                Register(section.Name, section.ReadString("Description"));

        // Some original revisions are still in the MIX but omitted from MultiMaps.
        if (yr && TryRead(() => IniFile.Parse(File.ReadAllBytes(Path.Combine(rules, "SkirmishMapNames.ini")))) is {} extra)
            foreach (var section in extra.Sections)
                foreach (var (file, key) in section.Values)
                    Register(file, key, section.Name.Equals("TitleOnly", StringComparison.OrdinalIgnoreCase));
        return names;
    }
}
