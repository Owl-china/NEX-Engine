#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly Dictionary<int, VoxelUnitArt> _modeModels = new();
    private readonly Dictionary<(string, int), VoxelUnitArt> _stageModels = new();
    private readonly Dictionary<string, (VoxelSurface Low, VoxelSurface High, Matrix4x4 Local)> _splitModels = new();
    private readonly Dictionary<Unit, (Unit Ship, Vector3 Pad)> _departures = new();
    private bool _airPass;
    private readonly UnitLighting _unitLighting = new();

    private UnitLight LightAtUnit(Unit unit)
    {
        var (x, y) = unit.RenderPosition(_battleClock.Fraction);
        if (_lunarGround != null) return LunarUnitLight(unit);
        return _unitLighting.Sample(x, y, unit.IsAircraft ? MathF.Max(0, unit.Altitude) : 0);
    }

    private bool TryVehiclePose(Unit unit, string key, out VoxelUnitArt art,
        out Matrix4x4 model, out Matrix4x4 projection)
    {
        if (TryNavalPose(unit, key, out art, out model, out projection)) return true;
        if (!unit.IsVehicle || (unit.IsDead && !unit.IsCrashing) || unit.IsNaval && !unit.IsHovering
            || !_unitArts.TryGetValue(key, out art!)) return false;

        var feet = RawFeetPosition(unit);
        var (x, y) = unit.RenderPosition(_battleClock.Fraction);
        var jolt = HullShake(unit, Zoom);
        var lift = AircraftHoverLift(unit) - 4.8f*Zoom*Immersion(unit);
#if NEX_BETA
        if(unit==_testTank && _expSoil!=null)lift+=Zoom*_lunarBounce;
#endif
        var scale = AircraftDrawScale(unit);
        float pitch = 0, roll = 0;
        if (unit.IsAircraft)
        {
            pitch = unit.PitchAngle;
            roll = unit.IsCrashing && (unit.HasAirframeFailure || unit.CrashMode == CrashKind.Roll) ? unit.CrashRoll : -unit.BankAngle;
        }
        else if (unit.IsHovering)
            lift += (Unit.HoverHeight * TileHeight + 2f * MathF.Sin(_elapsed * 3.2f + unit.Id * 0.7f)) * Zoom;
        else
        {
            if (_maxTileLevel > 0)
            {
                var (sin, cos) = MathF.SinCos(unit.BodyAngle);
                float Level(float forward, float right)
                {
                    float px = x + forward * cos - right * sin, py = y + forward * sin + right * cos;
                    // 车轮探到相邻崖面时不能把整车抬起。车身中心已在 RawFeetPosition 贴地。
                    return _world.TerrainAt((int)MathF.Floor(px),(int)MathF.Floor(py)) == TerrainType.Rock
                        ? GroundLevel(x,y) : GroundLevel(px,py);
                }

                float Slope(float a, float b) => Math.Clamp((a - b) * 0.31f, -0.28f, 0.28f);
                pitch = Slope(Level(.58f, 0), Level(-.58f, 0));
                roll = Slope(Level(0, .58f), Level(0, -.58f));
            }
            pitch += unit.CrushLift * 0.17f;
            lift += unit.CrushLift * 4f * Zoom;
            if (unit.Type == ProductCatalog.HarvesterType && _world.IsMining(unit))
                lift += MathF.Sin(_elapsed * 9f + unit.Id * 1.4f) * Zoom;
        }
        var impact = unit.TiltAngle - unit.BodyAngle;
        pitch -= MathF.Cos(impact) * unit.Tilt * .34f;
        roll -= MathF.Sin(impact) * unit.Tilt * .34f;
        if (_shock.TryGetValue(unit, out var shock) && unit.ImpactBearing is float hit)
        {
            float age = _sea.Time - shock.Time;
            float impulse = shock.Strength * MathF.Exp(-6 * age) * MathF.Sin(18 * age);
            pitch += MathF.Cos(hit - unit.BodyAngle) * impulse;
            roll += MathF.Sin(hit - unit.BodyAngle) * impulse;
        }
        var orientation = VehiclePose.Rotation(unit.BodyAngle, pitch, roll);
        var anchor = new Vector3(feet.X + jolt.X, feet.Y - lift + jolt.Y, feet.Y + lift / 3f);

        // 起飞时逻辑层立即释放机位。短暂保存离舰前的局部位置，只用于显示。
        if (unit.IsAircraft && unit.HomeCarrierId is int id && !unit.IsCrashing && unit.Altitude < 1.25f
            && FindUnit(id) is { IsNaval: true, IsDead: false } ship)
        {
            Vector3? pad = unit.IsLanding && unit.ParkedPadIndex >= 0 ? PadOnHull(unit, ship)
                : _departures.TryGetValue(unit, out var previous) && previous.Ship == ship ? previous.Pad : null;
            if (pad.HasValue)
            {
                var deck = HullMotion(ship);
                var deckFeet = SurfaceFeetPosition(ship);
                var offset = Vector3.Transform(pad.Value * Zoom, deck.Orientation);
                var seat = Vector3.Transform(offset, VoxelSurface.Projection(deckFeet.X, deckFeet.Y,
                    deckFeet.Y + deck.Heave * TileHeight * Zoom * (4f / 3f), 1));
                var t = VehiclePose.DeckBlend(unit.Altitude, Vector2.Distance(
                    new Vector2(anchor.X, anchor.Y + lift), new Vector2(seat.X, seat.Y)) / (TileHeight * Zoom));
                seat.Y -= lift;
                seat.Z += lift / 3f;
                anchor = Vector3.Lerp(anchor, seat, t);
                orientation = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(
                    Quaternion.CreateFromRotationMatrix(orientation), Quaternion.CreateFromRotationMatrix(deck.Orientation), t));
            }
        }
        model = orientation * Matrix4x4.CreateScale(Zoom * scale);
        projection = VoxelSurface.Projection(anchor.X, anchor.Y, anchor.Z - Height * .5f, Height * .5f + 2048f);
        return true;
    }

    private void DrawContactShadow(Unit unit, VoxelUnitArt art, float alpha)
    {
        if (unit.IsHovering && !unit.IsAircraft && !unit.IsDead && _lunarGround == null)
        {
            // 运输艇在水中走下方的舰船投影路径。跨岸时交叉淡化，避免叠出两块黑影。
            var (x, y) = unit.RenderPosition(_battleClock.Fraction);
            float wet = unit.IsNaval ? Ease((_waterDepth?.DepthAt(x+.5f, y+.5f) ?? 0)*1.7f) : 0;
            if (wet < 1) DrawHoverShadow(unit, art, alpha * (1-wet));
            if (wet <= 0) return;
            alpha *= wet;
        }
        if (unit.IsDockedOnCarrier || unit.IsDead && !unit.IsCrashing ||
            art.GetGroundShadow(VoxelFrameIndex(unit), unit.Facing) is not { } shadow) return;
        var anchor = SurfaceFeetPosition(unit);
        var fraction = unit.IsAircraft ? Math.Clamp(unit.Altitude / MathF.Max(unit.FlightAltitude, .01f), 0, 1) : 0f;
        var scale = !unit.IsAircraft ? Zoom : Zoom * (unit.IsHelicopter ? AircraftHelicopterShadowScale
            : float.Lerp(AircraftDockedShadowScale, AircraftCruiseShadowScale, fraction));
        var dx = unit.IsAircraft ? AircraftShadowShiftX(unit) : 0;
        if (_lunarGround != null) dx += (_lunarLight == 1 ? -20f : _lunarLight == 2 ? -3f : 5f) * Zoom;
        var dy = unit.IsAircraft ? AircraftShadowShiftY(unit) : 0;
        if (_lunarGround != null) dy -= 3.2f * Zoom;
        Renderer.Draw(shadow.Shadow, anchor.X - shadow.AnchorX * scale + ShadowOffsetX + dx,
            anchor.Y - shadow.AnchorY * scale + ShadowOffsetY + dy, shadow.Shadow.Width * scale,
            shadow.Shadow.Height * scale, alpha * ObjectShadow * (unit.IsNaval ? .36f : 1f - .35f * fraction));
    }

    private void DrawVehicle(Unit unit, VoxelUnitArt art, Matrix4x4 model, Matrix4x4 projection, float alpha)
    {
        var frame = VoxelFrameIndex(unit);
        var flash = _world.AttackFlashOf(unit);
        // 深潜艇身已经在水面层绘制，避免近岸投影越过水域边缘画到陆地上。
        if (unit.IsSubmarine && unit.DiveDepth > .92f)
            return;
        var light = LightAtUnit(unit);
        art.DrawSolid(Renderer, frame, model, projection, alpha, flash, light);
        if (unit.IsAircraft) return;
        var mount = Matrix4x4.CreateRotationZ(unit.TurretAngle - unit.BodyAngle) * model;
        if (unit.IsNaval && !unit.IsDead && !unit.IsHovering)
        {
            // 甲板基座与船身保持连接，独立舰炮部分抵消摇摆，保留自行瞄准的方位。
            var level = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, unit.TurretAngle);
            var actual = Quaternion.CreateFromRotationMatrix(mount * Matrix4x4.CreateScale(1f / Zoom));
            mount = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(actual, level, .8f)) * Matrix4x4.CreateScale(Zoom);
        }
        var turretKey = PartArtKeyOf(unit, _turretSprites);
        if (!_stageModels.TryGetValue((unit.Type, unit.TurretAnimationFrame), out var turret)
            && !(unit.IsIfv && _modeModels.TryGetValue(unit.IfvMode, out turret)))
            _turretArts.TryGetValue(turretKey, out turret);
        turret?.DrawSolid(Renderer, frame, mount, projection, alpha, flash, light);
        var barrelKey = PartArtKeyOf(unit, _barrelSprites);
        if (_barrelArts.TryGetValue(barrelKey, out var barrel))
        {
            Matrix4x4 Recoil(float delay)
            {
                var r = BarrelRecoil(unit, delay);
                var back = -MathF.Sqrt(.5f * r.X * r.X + 2f * r.Y * r.Y);
                return Matrix4x4.CreateTranslation(back, 0, 0) * mount;
            }
            if (_splitModels.TryGetValue(barrelKey, out var split))
            {
                Renderer.DrawVoxels(split.Low, split.Local * Recoil(unit.SalvoFirst == 0 ? 0 : SalvoRecoilDelay), projection, alpha, flash, light);
                Renderer.DrawVoxels(split.High, split.Local * Recoil(unit.SalvoFirst == 0 ? SalvoRecoilDelay : 0), projection, alpha, flash, light);
            }
            else barrel.DrawSolid(Renderer, frame, Recoil(0), projection, alpha, flash, light);
        }
    }
}
#endif
