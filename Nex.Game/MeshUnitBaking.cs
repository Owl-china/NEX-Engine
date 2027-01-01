using System;
using System.Collections.Generic;
using System.Numerics;
using System.Linq;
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
    private readonly Dictionary<string, VoxelSprite[][]> _meshMountPoses = new(StringComparer.Ordinal);

#endif

    private MeshUnitProjection BakeMeshUnit(string type, string path, MeshUnitProfile profile,
        IReadOnlyDictionary<int,MeshScene> scenes, Palette palette, float cellWidth)
    {
        var scene = scenes[0];
#if NEX_BETA
        DecodedImage? Map(string suffix)
        {
            var image = LoadMeshSidecarTexture(type + suffix, path);
            if (image == null) return null;
            bool matched = false;
            foreach (var part in scene.Parts)
            {
                if (part.Material.Texture is not { } texture) continue;
                if (texture.Width != image.Value.Width || texture.Height != image.Value.Height)
                {
                    WriteMeshInfo($"{type}{suffix} 贴图尺寸不匹配，已回退");
                    return null;
                }
                if (part.Uvs.Length == part.VertexCount*2) matched = true;
            }
            return matched ? image : null;
        }
        var mask = profile.TeamMask || profile.UnlitMask || (profile.NaturalLight && profile.GearFill > 0f) ? Map(".mask") : null;
        var surface = profile.SurfaceMap ? Map(".orm") : null;
        var sun = CivicMesh.BuildingLightDirection;
        MeshShading SelectPalette(Palette colors)
            => profile.Shading(sun, mask, colors, PlayerColorStart, PlayerColors.Length, surface);
        var shading = SelectPalette(palette);
        var unit = profile.Prepare(scene.Parts, MeshTargetCells, shading);
#else
        var unit = profile.Prepare(scene.Parts, MeshTargetCells);
#endif
        BakeMeshFrames(type, unit, cellWidth, profile);
#if NEX_BETA
        string? unloading = profile.UnloadScene > 0 && OriginalUnits.Active is { } data
            ? UnloadModel(data, type) : null;
        if (unloading == type) unloading = null;
        void Variants(string key, MeshUnitProjection basis, string? empty)
        {
            foreach (var (index, extra) in scenes)
            {
                if (index == 0) continue;
                var model = profile.VariantModel(basis, extra.Parts, MeshTargetCells);
                if (index <= profile.TurretScenes && unit.HasTurret && extra.Parts.Any(MeshUnitProfile.IsMount))
                {
                    var frames = model.Bake(MeshUnitProfile.IsMount, cellWidth, Unit.TurretFacings);
                    _ifvModeTurrets[(key,index)] = frames;
                    WriteMeshInfo($"{key} turretScene={index} facings={frames.Length}");
                }
                if (empty != null && index == profile.UnloadScene && extra.Parts.Any(MeshUnitProfile.IsBody))
                {
                    _voxelSprites[empty] = model.Bake(MeshUnitProfile.IsBody, cellWidth, Unit.Facings);
                    _wreckSprites[empty] = MeshWreck(model, MeshUnitProfile.IsBody, cellWidth, Unit.Facings);
                    if (_meshGroundShadows.TryGetValue(key, out var floor)) _meshGroundShadows[empty] = floor;
                    _meshTypes.Add(empty);
                    if (key == type) _meshUnloadModels[type] = empty;
                    WriteMeshInfo($"{key} unloadScene={index} model={empty} facings={Unit.Facings}");
                }
            }
        }
        var offset = unit.Model.Placement.Offset;
        WriteMeshInfo(FormattableString.Invariant($"{type} centerBody={profile.CenterBody} pivotOffset=({offset.X:F6},{offset.Y:F6}) aligned=True vertical={VoxelSprite.VerticalScale:F4}"));
#endif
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
        if (scenes.Count > 1) Variants(type, unit, unloading);
        if (shading.TeamRamp != null)
        {
            string enemy = EnemyArtKey(type);
            var red = profile.Prepare(scene.Parts, MeshTargetCells, SelectPalette(_enemyVoxelColors));
            BakeMeshFrames(enemy, red, cellWidth, profile);
            if (shadows != null) _meshGroundShadows[enemy] = shadows;
            if (scenes.Count > 1) Variants(enemy, red, unloading == null ? null : EnemyArtKey(unloading));
        }
        if (profile.DepthMount || profile.SurfaceMap)
        {
            var poses = _meshMountPoses.GetValueOrDefault(type);
            WriteMeshInfo(FormattableString.Invariant($"{type} depthMount={poses != null} phases={poses?.Length ?? 0} facings={poses?[0].Length ?? 0} orm={shading.Surface.HasValue} ao={profile.OcclusionStrength:F3} sky={profile.SkyContrast:F3} self={profile.SelfShadow:F3}"));
        }
        if (profile.DetailTexture || profile.BuildingLight || profile.GroundShadow || profile.TeamMask || profile.UnlitMask)
            WriteMeshInfo(FormattableString.Invariant($"{type} light=({shading.Sun.X:F4},{shading.Sun.Y:F4},{shading.Sun.Z:F4}) fill={shading.FillLight:F3} key={shading.KeyLight:F3} gloss={shading.Gloss:F3} natural={shading.NaturalLight && shading.Surface.HasValue} gearFill={shading.GearFill:F3} detail={_voxelSprites[type][0].DisplayTexture.Width / _voxelSprites[type][0].Texture.Width}x samples={(profile.DetailTexture ? profile.DetailSamples : 1)} workers={(profile.DetailTexture ? unit.Model.DirectionWorkers : 1)} ground={shadows?.Length ?? 0} cast=({shading.ShadowShift.X:F3},{shading.ShadowShift.Y:F3}) mask={mask.HasValue} teams={(shading.TeamRamp is null ? 1 : 2)} unlit={shading.UnlitMask && mask.HasValue}"));
#endif
        return unit;
    }

    private void BakeMeshFrames(string key, MeshUnitProjection unit, float cellWidth, MeshUnitProfile profile)
    {
        var model = unit.Model;
        _voxelSprites[key] = model.Bake(unit.Body, cellWidth, Unit.Facings);
        _wreckSprites[key] = MeshWreck(model, unit.Body, cellWidth, Unit.Facings);
#if NEX_BETA
        if (profile.DepthMount && unit.HasTurret && unit.HasBarrel)
        {
            var poses = model.BakeSliding(MeshUnitProfile.IsTurret, MeshUnitProfile.IsBarrel,
                cellWidth, Unit.TurretFacings, RecoilDistance, profile.RecoilSteps);
            _meshMountPoses[key] = poses;
            _turretSprites[key] = poses[0];
            _wreckTurrets[key] = MeshWreck(model, MeshUnitProfile.IsMount, cellWidth, Unit.TurretFacings);
            // 完整炮组只提交一次。不得再从旧资源叠画一根独立炮管。
            _barrelSprites.Remove(key);
            _wreckBarrels.Remove(key);
            return;
        }
#endif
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
