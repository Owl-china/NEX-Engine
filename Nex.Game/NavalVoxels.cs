#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 在母舰的模型坐标中摆放飞机，甲板高度沿舰体局部 Z 轴。
    private static Vector3 PadOnHull(Unit aircraft, Unit ship)
    {
        var pads = UnitArtRules.DeckPadsFor(ship.Type);
        var pad = pads[Math.Clamp(aircraft.ParkedPadIndex, 0, pads.Length - 1)];
        var scale = UnitArtRules.ModelScaleFor(ship.Type) / UnitArtRules.DefaultModelScale;
        var p=aircraft.CarrierStrike&&ModelLayout.Bay(ship.Type,aircraft.StrikeSlot) is {} bay
            ?bay:new Vector3(pad.Forward,pad.Lateral,pad.Height);
        var layout=PartLayout(ship);
        return layout!=null?layout.DeckModel(p,scale)*TileHeight:
            new Vector3(p.X,p.Y,p.Z/VoxelSurface.Vertical)*(scale*TileHeight);
    }

    private (float X, float Y) DeckFeet(Unit plane, Unit ship, (float X, float Y) anchor)
    {
        var local = Vector3.Transform(PadOnHull(plane, ship), HullMotion(ship).Orientation);
        var offset = Vector3.Transform(local * Zoom, VoxelSurface.Projection(0, 0, 0, 1));
        return (anchor.X + offset.X, anchor.Y + offset.Y + AircraftHoverLift(plane));
    }

    // 与地形共享等距投影。深度沿视线正向增大，甲板与舰体在同一个深度空间中。
    private bool TryNavalPose(Unit unit, string artKey, out VoxelUnitArt art,
        out Matrix4x4 model, out Matrix4x4 projection)
    {
        model = projection = default;
        art = null!;
        if ((unit.IsDead && !_fleet.ContainsKey(unit)) || (!unit.IsNaval && !unit.IsDockedOnCarrier))
            return false;
        var support = unit.IsDockedOnCarrier ? FindUnit(unit.HomeCarrierId) : unit;
        if (support is not { IsNaval: true } || support.IsHovering && !SinkingCraft(support)
            || !_unitArts.TryGetValue(artKey, out art!))
            return false;
        var motion = HullMotion(support);
        var origin = SurfaceFeetPosition(support);
        var jolt = HullShake(support, Zoom);
        var depth = origin.Y + motion.Heave * TileHeight * Zoom * (1f + 0.5f / (VoxelSurface.Vertical * VoxelSurface.Vertical));
        projection = VoxelSurface.Projection(origin.X + jolt.X, origin.Y + jolt.Y,
            depth - Height * 0.5f, Height * 0.5f + 2048f);
        model = motion.Orientation * Matrix4x4.CreateScale(Zoom);
        if (unit.IsDockedOnCarrier)
        {
            var deck=BodyPose(PartLayout(support));deck.Translation=default;
            model = Matrix4x4.CreateScale(AircraftDrawScale(unit))*deck
                * Matrix4x4.CreateTranslation(PadOnHull(unit, support)) * model;
        }
        model=BodyPose(PartLayout(unit))*model;
        return true;
    }


}
#endif
