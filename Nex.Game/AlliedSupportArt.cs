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
        foreach (var ray in _world.PrismRays)
        {
            var s=ray.Source;
            if (s.IsDead) continue;
            if (!_weatherLab && !_revealMap && s.Owner!=PlayerOwner && !_world.Fog.IsVisible(s)) continue;
            var src=TileToScreen(s.CenterX-.5f,s.CenterY-.5f);
            float x=src.X+TileWidth*.5f*Zoom;
            float y=src.Y+(TileHeight*.5f-76)*Zoom-GroundLift(s.CenterX,s.CenterY);
            var dst=TileToScreen(ray.X-(ray.Support?.5f:0f),ray.Y-(ray.Support?.5f:0f));
            float u=dst.X+TileWidth*.5f*Zoom,v=dst.Y+(TileHeight*.5f-(ray.Support?76:6))*Zoom-GroundLift(ray.X,ray.Y);
            float fade=Math.Clamp(1f-(_world.MatchSeconds-ray.At)/.22f,0f,1f);
            Renderer.BeginAdditive();
            Renderer.DrawLine(x,y,u,v,6*Zoom,.24f,.48f,1f,fade*.32f);
            Renderer.DrawLine(x,y,u,v,2.4f*Zoom,.37f,.76f,1f,fade);
            Renderer.DrawLine(x,y,u,v,1.1f*Zoom,.94f,.98f,1f,fade);
            Renderer.EndAdditive();
        }
    }
}
#endif
