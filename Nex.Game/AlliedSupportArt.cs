#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Rendering;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static bool UsesAlliedAttachment(string type) => type is BuildingCatalog.PrismTower
        or BuildingCatalog.GrandCannon or BuildingCatalog.Patriot;

    private void DrawAlliedSupport()
    {
        DrawFieldRays();
        foreach (var ray in _world.PrismRays)
        {
            var s=ray.Source;
            if (s.IsDead) continue;
            if (!_weatherLab && !_revealMap && s.Owner!=PlayerOwner && !_world.Fog.IsVisible(s)) continue;
            var src=WeaponScreen(ray.From);
            var dst=WeaponScreen(ray.To);
            float fade=Math.Clamp(1f-(_world.MatchSeconds-ray.At)/Math.Max(.001f,BattleMedia.Number("TowerSeconds",.22f,3)),0f,1f);
            DrawBattleRay(src.X,src.Y,dst.X,dst.Y,s.Owner,fade,false,ray.Support);
        }
    }
}
#endif
