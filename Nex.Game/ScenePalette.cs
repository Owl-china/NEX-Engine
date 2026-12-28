#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine;

namespace Nex.App;

// Resolve once per scene. A texture carries its own setting for the whole of its lifetime.
internal sealed record ScenePalette
{
    internal static ScenePalette Loaded = new();
    internal static ScenePalette Active { get; private set; } = new();
    internal static void Begin() => Active = Loaded;

    internal bool Enabled { get; init; } = true;
    internal int Ground { get; init; } = 90;
    internal int Mountains { get; init; } = 95;
    internal int Allied { get; init; } = 95;
    internal int Objects { get; init; } = 90;
    internal int Wildlife { get; init; } = 95;

    internal ScenePalette Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("ScenePalette",out var values)) return this;
        int Read(string key,int fallback,int max=100) =>
            values.TryGetValue(key,out var raw) && int.TryParse(raw,out int value)
                ? Math.Clamp(value,0,max) : fallback;
        return this with {
            Enabled=Read(nameof(Enabled),Enabled ? 1 : 0,1)!=0,
            Ground=Read(nameof(Ground),Ground), Mountains=Read(nameof(Mountains),Mountains),
            Allied=Read(nameof(Allied),Allied), Objects=Read(nameof(Objects),Objects),
            Wildlife=Read(nameof(Wildlife),Wildlife)
        };
    }

    internal float Weight(SceneMaterial kind) => !Enabled ? 0 : (kind switch {
        SceneMaterial.Ground => Ground,
        SceneMaterial.Mountain => Mountains,
        SceneMaterial.Metal => Allied,
        SceneMaterial.Foliage or SceneMaterial.Ore or SceneMaterial.Stone => Objects,
        SceneMaterial.Wildlife => Wildlife,
        _ => 0
    }) / 100f;
}

internal static class SceneTextures
{
    // Only use on a single sprite or an atlas with gutters. Keep the original sampling when disabled.
    internal static Texture Body(int w,int h,byte[] rgba,SceneMaterial kind) =>
        ScenePalette.Active.Weight(kind)>0 ? Texture.FromLinearPixels(w,h,rgba).Styled(kind)
            : Texture.FromPixels(w,h,rgba);

    internal static Texture Body(Nex.Engine.Formats.Bc7Dds dds,SceneMaterial kind) =>
        ScenePalette.Active.Weight(kind)>0 ? Texture.FromLinearBc7(dds).Styled(kind) : Texture.FromBc7(dds);

    internal static Texture Styled(this Texture texture,SceneMaterial kind)
    {
        float weight=ScenePalette.Active.Weight(kind);
        if (weight>0) texture.SetMaterial(kind,weight);
        return texture;
    }
}
#endif
