#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

// A snapshot belongs to one match. The art and template caches are shared, the profile is not.
internal sealed record SkirmishArtProfile
{
    public bool Enabled { get; init; }
    public string Climate { get; init; } = "";
    public int Seed { get; init; }
    public int GroundStrength { get; init; }
    public int CoverDensity { get; init; }
    public int NatureDensity { get; init; }
    public int StartClearance { get; init; }
    public bool Animals { get; init; }
    public bool AnimalVariety { get; init; }
    public bool AnimalAvoidInfrastructure { get; init; }
    public int AnimalLimit { get; init; }
    public int AnimalCells { get; init; }
    public bool Mountains { get; init; }
    public int MountainStrength { get; init; }
    public int PeakLimit { get; init; }
    public int PeakWidth { get; init; }
    public bool Ocean { get; init; }
    public OceanBands Bands { get; init; } = new();
    public int OceanSites { get; init; }
    public int OceanMinRadius { get; init; }
    public string OceanBasins { get; init; } = "";
}

internal sealed class SkirmishArtRules
{
    private const string Prefix="SkirmishArt";
    private readonly Dictionary<string,Dictionary<string,string>> layers=new(StringComparer.OrdinalIgnoreCase);

    internal void Merge(Dictionary<string,Dictionary<string,string>> sections)
    {
        foreach (var (section,values) in sections)
        {
            if (!section.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase)) continue;
            if (!layers.TryGetValue(section,out var layer))
                layers[section]=layer=new(StringComparer.OrdinalIgnoreCase);
            foreach (var (k,v) in values) layer[k]=v;
        }
    }

    internal SkirmishArtProfile Resolve(MapEntry? entry)
    {
        if (entry == null || entry.Campaign || entry.Volcano!=null) return new();
        string climate=entry.Theater.ToUpperInvariant() switch
        {
            "TEMPERATE" => "tem", "DESERT" => "des", "SNOW" => "sno", _ => ""
        };
        if (climate=="") return new();
        return Resolve(climate,$"{entry.Ordinal:D3}",unchecked(entry.Ordinal*7919+entry.Width*67+entry.Height));
    }

    internal SkirmishArtProfile Resolve(string climate,string keyName,int seed)
    {
        layers.TryGetValue(Prefix,out var all);
        layers.TryGetValue($"{Prefix}.{climate}",out var region);
        layers.TryGetValue($"{Prefix}.{keyName}",out var map);
        string? Read(string key) => map?.GetValueOrDefault(key) ?? region?.GetValueOrDefault(key) ?? all?.GetValueOrDefault(key);
        int Number(string key,int fallback,int min,int max) =>
            int.TryParse(Read(key),out int n) ? Math.Clamp(n,min,max) : fallback;
        bool On(string key) => Read(key)?.ToLowerInvariant() is not ("no" or "false" or "0");
        var defaults=new OceanBands();
        string basins=climate switch
        {
            "sno"=>"19,24,25,31,14,27", "des"=>"26,20,13,28,32,17", _=>"21,22,12,10,30,15"
        };
        return new()
        {
            Enabled=On("Enabled"), Climate=climate,
            Seed=Number("Seed",seed,0,int.MaxValue),
            GroundStrength=Number("GroundStrength",65,0,100),
            CoverDensity=Number("CoverDensity",125,0,300),
            NatureDensity=Number("NatureDensity",155,0,300),
            StartClearance=Number("StartClearance",4,0,20),
            Animals=On("Animals"), AnimalVariety=On("AnimalVariety"), AnimalAvoidInfrastructure=On("AnimalAvoidInfrastructure"),
            AnimalLimit=Number("AnimalLimit",160,0,12000), AnimalCells=Number("AnimalCells",140,1,10000),
            Mountains=On("Mountains"), MountainStrength=Number("MountainStrength",75,0,100),
            PeakLimit=Number("PeakLimit",12,0,64), PeakWidth=Number("PeakWidth",56,56,160),
            Ocean=On("Ocean"), OceanSites=Number("OceanSites",4,0,12),
            Bands=new OceanBands(Number("OceanShallowRows",OceanBands.DefaultShallow,1,64),
                Number("OceanMiddleRows",OceanBands.DefaultMiddle,1,128),
                On("OceanTrenches"),On("OceanOpenings"))
            {
                CoralThreshold=Number("OceanCoralThreshold",defaults.CoralThreshold,0,100),
                GrassThreshold=Number("OceanGrassThreshold",defaults.GrassThreshold,0,100),
                ShallowRockThreshold=Number("OceanShallowRockThreshold",defaults.ShallowRockThreshold,0,100),
                ShelfRockThreshold=Number("OceanShelfRockThreshold",defaults.ShelfRockThreshold,0,100),
                OpeningAttempts=Number("OceanOpeningAttempts",defaults.OpeningAttempts,0,256)
            },
            OceanMinRadius=Number("OceanMinRadius",3,2,10), OceanBasins=Read("OceanBasins") ?? basins
        };
    }
}

public sealed partial class Ra2Game
{
    private SkirmishArtProfile MatchArt { get; set; } = new();
    private bool RemasterSkirmish => MatchArt.Enabled;
    private SkirmishLandscape? _matchLandscape;
}
#endif
