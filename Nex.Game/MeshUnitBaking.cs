using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

#if NEX_BETA
internal sealed partial class CivicMesh
{
    // 与城市建筑共用同一个向阳单位向量。仅公开读值，避免复制或反算太阳位置。
    internal static Vector3 BuildingLightDirection => Lamp;
}
#endif

public sealed partial class Ra2Game
{
#if NEX_BETA
    private readonly Dictionary<string, VoxelSprite[]> _meshGroundShadows = new(StringComparer.Ordinal);
#endif

    private MeshUnitProjection BakeMeshUnit(string type, string path, MeshUnitProfile profile,
        MeshScene scene, Palette palette, float cellWidth)
    {
#if NEX_BETA
        var mask = profile.TeamMask || profile.UnlitMask ? LoadMeshSidecarTexture(type+".mask",path) : null;
        if (mask.HasValue)
        {
            bool matched = false;
            foreach (var part in scene.Parts)
            {
                if (part.Material.Texture is not { } texture) continue;
                if (texture.Width != mask.Value.Width || texture.Height != mask.Value.Height)
                {
                    matched = false;
                    break;
                }
                if (part.Uvs.Length == part.VertexCount*2) matched = true;
            }
            if (!matched) mask = null;
        }
        var sun = CivicMesh.BuildingLightDirection;
        MeshShading SelectPalette(Palette colors)
            => profile.Shading(sun, mask, colors, PlayerColorStart, PlayerColors.Length);
        var shading = SelectPalette(palette);
        var unit = profile.Prepare(scene.Parts, MeshTargetCells, shading);
#else
        var unit = profile.Prepare(scene.Parts, MeshTargetCells);
#endif
        BakeMeshFrames(type, unit, cellWidth);
#if NEX_BETA
        VoxelSprite[]? shadows = null;
        if (profile.GroundShadow)
        {
            shadows = new VoxelSprite[Unit.Facings];
            for (int f = 0; f < shadows.Length; f++)
            {
                var footprint = unit.Model.RenderFootprint(unit.Body, MathF.Tau * f / shadows.Length, cellWidth);
                shadows[f] = VoxelSprite.BakeContactShadow(footprint);
            }
            _meshGroundShadows[type] = shadows;
        }
        if (shading.TeamRamp != null)
        {
            string enemy = EnemyArtKey(type);
            var red = profile.Prepare(scene.Parts, MeshTargetCells, SelectPalette(_enemyVoxelColors));
            BakeMeshFrames(enemy, red, cellWidth);
            if (shadows != null) _meshGroundShadows[enemy] = shadows;
        }
        if (profile.DetailTexture || profile.BuildingLight || profile.GroundShadow || profile.TeamMask || profile.UnlitMask)
            WriteMeshInfo(FormattableString.Invariant($"{type} light=({shading.Sun.X:F4},{shading.Sun.Y:F4},{shading.Sun.Z:F4}) fill={shading.FillLight:F3} key={shading.KeyLight:F3} gloss={shading.Gloss:F3} detail={_voxelSprites[type][0].DisplayTexture.Width / _voxelSprites[type][0].Texture.Width}x samples={(profile.DetailTexture ? profile.DetailSamples : 1)} ground={shadows?.Length ?? 0} cast=({shading.ShadowShift.X:F3},{shading.ShadowShift.Y:F3}) mask={mask.HasValue} teams={(shading.TeamRamp is null ? 1 : 2)} unlit={shading.UnlitMask && mask.HasValue}"));
#endif
        return unit;
    }

    private void BakeMeshFrames(string key, MeshUnitProjection unit, float cellWidth)
    {
        var model = unit.Model;
        _voxelSprites[key] = model.Bake(unit.Body, cellWidth, Unit.Facings);
        _wreckSprites[key] = MeshWreck(model, unit.Body, cellWidth, Unit.Facings);
        if (unit.HasTurret)
        {
            _turretSprites[key] = model.Bake(MeshUnitProfile.IsTurret, cellWidth, Unit.TurretFacings);
            _wreckTurrets[key] = MeshWreck(model, MeshUnitProfile.IsTurret, cellWidth, Unit.TurretFacings);
        }
        if (!unit.HasBarrel) return;
        _barrelSprites[key] = model.Bake(MeshUnitProfile.IsBarrel, cellWidth, Unit.TurretFacings);
        _wreckBarrels[key] = MeshWreck(model, MeshUnitProfile.IsBarrel, cellWidth, Unit.TurretFacings);
    }
}
