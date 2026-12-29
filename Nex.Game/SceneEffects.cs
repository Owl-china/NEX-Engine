using System;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 先排除不可见的光源，防止黑雾后的加色和可见物体的受光同时泄露位置。
    private bool FogAffectsLights => !_weatherLab && _crashShotDirectory == null;

    private bool ShowCombatEffect(Effect effect)
    {
#if NEX_BETA
        if (PowerOn && effect.PowerLayer) return false;
        if (effect.DeathParticle is int seed && !GraphicsQuality.Active.CrashParticleVisible(seed, false))
            return false;
#endif
        return true;
    }

    internal static bool SettledDebris(Effect effect)
    {
#if NEX_BETA
        if (effect.Anchor != null) return false;
#endif
        return effect.Kind is (EffectKind.Casing or EffectKind.WingShard) && effect.Altitude <= 0f;
    }

    // 落地沿用世界层的高度。画在投影与立体物件之间，不再覆盖前景屋顶、树冠和车身。
    private void DrawSettledDebris()
    {
        var width = TileWidth * Zoom;
        var height = TileHeight * Zoom;
        var effects = _world.Effects;
        for (int i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            if (!SettledDebris(effect) || !ShowCombatEffect(effect)) continue;
#if NEX_BETA
            // DrawCasing 和 DrawWingShard 的落点在格心下移半格处。
            float radius = Math.Max(TileHeight, effect.Size * TileWidth);
            bool covered = ClipTerrain(effect.X, effect.Y, radius, radius, radius + TileHeight * .5f);
#endif
            if (effect.Kind == EffectKind.Casing) DrawCasing(effect, width, height);
            else DrawWingShard(effect, width, height);
#if NEX_BETA
            if (covered) Renderer.EndOcclusion();
#endif
        }
    }
}
