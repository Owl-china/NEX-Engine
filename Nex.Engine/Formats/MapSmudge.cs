#if NEX_BETA
using System;
using System.Globalization;

namespace Nex.Engine.Formats;

/// <summary>地图 [Smudge] 的编号从 01 起，转换至贴图列表的 0..11。</summary>
public readonly record struct MapSmudge(int X, int Y, bool Burnt, int Index)
{
    internal static bool TryRead(string entry, out MapSmudge result)
    {
        result = default;
        var parts = entry.Split(',',StringSplitOptions.TrimEntries);
        if (parts.Length < 3 || !int.TryParse(parts[1],out int x) || !int.TryParse(parts[2],out int y)
            || (uint)x >= 512 || (uint)y >= 512) return false;
        string name = parts[0];
        bool burnt = name.StartsWith("BURNT",StringComparison.OrdinalIgnoreCase);
        if (!burnt && !name.StartsWith("CRATER",StringComparison.OrdinalIgnoreCase)) return false;
        int prefix = burnt ? 5 : 6;
        if (name.Length != prefix+2 ||
            !int.TryParse(name.AsSpan(prefix), NumberStyles.None,CultureInfo.InvariantCulture,out int n)
            || n < 1 || n > 12) return false;
        result = new MapSmudge(x,y,burnt,n-1);
        return true;
    }
}
#endif
