using System;
using System.Collections.Generic;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>INI 中的单个段落。</summary>
public sealed class IniSection
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    internal IniSection(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public IReadOnlyDictionary<string, string> Values => _values;

    internal void Set(string key, string value) => _values[key] = value;

    public string? ReadString(string key, string? fallback = null)
        => _values.TryGetValue(key, out var value) ? value : fallback;

    public int ReadInt(string key, int fallback = 0)
        => _values.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;

    public short ReadShort(string key, short fallback = -1)
        => _values.TryGetValue(key, out var value) && short.TryParse(value, out var parsed) ? parsed : fallback;

    public bool ReadBool(string key, bool fallback = false)
    {
        if (!_values.TryGetValue(key, out var value))
            return fallback;

        return value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value == "1";
    }
}

/// <summary>
/// 极简 INI 读取器，只覆盖原版 rules/theater ini 的写法：
/// [段落]、key = value、整行 ; 注释。键名不区分大小写。
/// </summary>
public sealed class IniFile
{
    private readonly Dictionary<string, IniSection> _sections = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IniSection> _order = new();

    public IReadOnlyList<IniSection> Sections => _order;

    public static IniFile Parse(byte[] data)
    {
        using var reader = new StreamReader(new MemoryStream(data));
        return ParseText(reader.ReadToEnd());
    }

    public static IniFile ParseText(string text)
    {
        var ini = new IniFile();
        IniSection? current = null;

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r');
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                continue;

            if (line[0] == '[')
            {
                var end = line.IndexOf(']');
                if (end <= 1)
                    continue;

                var name = line[1..end].Trim();
                current = ini.AddSection(name);
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0 || current is null)
                continue;

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (key.Length > 0)
                current.Set(key, value);
        }

        return ini;
    }

    private IniSection AddSection(string name)
    {
        if (!_sections.TryGetValue(name, out var section))
        {
            section = new IniSection(name);
            _sections[name] = section;
            _order.Add(section);
        }

        return section;
    }

    public IniSection? GetSection(string name)
        => _sections.TryGetValue(name, out var section) ? section : null;

    public string? ReadString(string section, string key, string? fallback = null)
        => GetSection(section)?.ReadString(key, fallback);

    public short ReadShort(string section, string key, short fallback = -1)
        => GetSection(section)?.ReadShort(key, fallback) ?? fallback;
}
