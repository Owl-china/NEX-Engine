#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Only asset loading on the game thread writes these tables. Each match gets
    // new shoreline, placement, shadow and GPU chunk caches.
    private readonly Dictionary<TheaterProfile, GroundSource> _groundSources = new();
    private string? _groundPath;
    private int _groundStamp;

    private sealed class GroundSource(TileSetCatalog catalog)
    {
        public readonly TileSetCatalog.Templates Templates = new(catalog);
        public TemperatePack? Pack;
    }

    private void CheckGroundSource(string directory)
    {
        var stamp = new HashCode();
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles())
        {
            if (file.Extension.ToLowerInvariant() is not (".mix" or ".ini" or ".tem" or ".des" or ".sno" or ".pal"))
                continue;
            stamp.Add(file.Name);
            stamp.Add(file.LastWriteTimeUtc);
            stamp.Add(file.Length);
        }
        int version = stamp.ToHashCode();
        if (_groundPath == directory && _groundStamp == version) return;
        _groundSources.Clear();
        _groundPath = directory;
        _groundStamp = version;
    }

    private TileSetCatalog? GroundCatalog(TheaterProfile profile, Ra2AssetLibrary library)
    {
        if (_groundSources.TryGetValue(profile, out var entry))
            return entry.Templates.Bind(library);

        var catalog = profile.LoadCatalog(library);
        // At most three shared sets. Never reuse a fallback INI as a different climate.
        if (catalog != null && catalog.Extension == profile.Extension &&
            catalog.Extension is ".tem" or ".des" or ".sno")
            _groundSources.Add(profile, new GroundSource(catalog));
        return catalog;
    }

    private TemperatePack? GroundPack(TheaterProfile profile, TileSetCatalog? catalog, Ra2AssetLibrary library)
    {
        if (catalog != null && catalog.Extension == profile.Extension &&
            _groundSources.TryGetValue(profile, out var source))
            return source.Pack ??= TemperatePack.Open(catalog, library);
        return TemperatePack.Open(catalog, library);
    }
}
#endif
