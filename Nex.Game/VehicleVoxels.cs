#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly Dictionary<(string,int), VoxelUnitArt> _modeModels = new();
    private readonly Dictionary<(string, int), VoxelUnitArt> _stageModels = new();
    private readonly Dictionary<string, (VoxelSurface Low, VoxelSurface High, Matrix4x4 Local)> _splitModels = new();
    private readonly Dictionary<Unit, (Unit Ship, Vector3 Pad, float Scale, long Docked)> _departures = new();
    private bool _airPass;
    private readonly UnitLighting _unitLighting = new();

    private UnitLight LightAtUnit(Unit unit, int slot = 0)
    {
        var (x, y) = slot == 0 ? unit.RenderPosition(_battleClock.Fraction) : _unitRows[slot].Position;
        if (_lunarGround != null) return ArmorLight(unit,LunarUnitLight(unit));
        var light = _unitLighting.Sample(x, y, unit.IsAircraft ? MathF.Max(0, unit.Altitude) : 0);
        if (unit.IsVehicle && !unit.IsAircraft && light.Direct > 0 && _weatherOverlay.HasCloudMap)
        {
            var feet = slot != 0 && UsesRawAnchor(unit) ? _unitRows[slot].Feet : RawFeetPosition(unit);
            light = light with { Direct = light.Direct * _weatherOverlay.CloudTransmission(feet.X, feet.Y) };
        }
        if(unit.IsVehicle && !unit.IsAircraft && (_frontierCaldera!=null || _volcanic!=null))
            light=MagmaLight(light,x,y);
        if (!_weatherOverlay.VortexPosition.HasValue) return ArmorLight(unit,light);
        float height=unit.IsAircraft ? unit.Altitude*TileHeight : unit.RenderWindHeight(_battleClock.Fraction);
        return ArmorLight(unit,_weatherOverlay.WindLight(light,x,y,height));
    }

    private bool TryVehiclePose(Unit unit, string key, out VoxelUnitArt art,
        out Matrix4x4 model, out Matrix4x4 projection, int slot = 0)
    {
        if (TryNavalPose(unit, key, out art, out model, out projection)) return true;
        if (!unit.IsVehicle || (unit.IsDead && !unit.IsCrashing) || unit.IsNaval && !unit.IsHovering
            || !_unitArts.TryGetValue(key, out art!)) return false;

        var feet = slot != 0 && UsesRawAnchor(unit) ? _unitRows[slot].Feet : RawFeetPosition(unit);
        var (x, y) = slot == 0 ? unit.RenderPosition(_battleClock.Fraction) : _unitRows[slot].Position;
        var jolt = HullShake(unit, Zoom);
        var lift = AircraftHoverLift(unit) - 4.8f*Zoom*Immersion(unit);
#if NEX_BETA
        if(unit==_testTank && _expSoil!=null)lift+=Zoom*_lunarBounce;
#endif
        var scale = AircraftDrawScale(unit);
        if(_studio!=null)scale*=_studio.ModelRatio(unit.Type);
        var wind = unit.RenderVortexPose(_battleClock.Fraction);
        float pitch = 0, roll = 0;
        if (unit.IsAircraft)
        {
            pitch = unit.PitchAngle;
            roll = unit.IsCrashing && (unit.HasAirframeFailure || unit.CrashMode == CrashKind.Roll) ? unit.CrashRoll : -unit.BankAngle;
        }
        else if (unit.IsHovering)
        {
            lift += ((Unit.HoverHeight - unit.DriveDip) * TileHeight + 2f * MathF.Sin(_elapsed * 3.2f + unit.Id * 0.7f)) * Zoom * (1 - wind.Contact);
            if (unit.GyreStrength>0 && _hoverTracks.TryGetValue(unit,out var skirt))
            {
                var (s,c)=MathF.SinCos(unit.BodyAngle);
                var dip=GyreBuoyancy(unit,skirt.Position,skirt.Shape,new(0,0,0,0,0,c,s));
                lift+=dip.Heave*TileHeight*Zoom;
                pitch+=dip.Pitch;
                roll+=dip.Roll;
            }
        }
        else
        {
            if (_maxTileLevel > 0 && !_world.OnBridge(unit,x,y))
            {
                var (sin, cos) = MathF.SinCos(unit.BodyAngle);
                float Level(float forward, float right)
                {
                    float px = x + forward * cos - right * sin, py = y + forward * sin + right * cos;
                    // 车轮探到相邻崖面时不能把整车抬起。车身中心已在 RawFeetPosition 贴地。
                    return _world.TerrainAt((int)MathF.Floor(px),(int)MathF.Floor(py)) == TerrainType.Rock
                        ? GroundLevel(x,y) : UnitSurfaceLevel(unit,px,py);
                }

                float Slope(float a, float b) => Math.Clamp((a - b) * 0.31f, -0.28f, 0.28f);
                pitch = Slope(Level(.58f, 0), Level(-.58f, 0));
                roll = Slope(Level(0, .58f), Level(0, -.58f));
            }
            pitch += unit.CrushLift * 0.17f;
            lift += unit.CrushLift * 4f * Zoom;
        }
        if (!unit.IsAircraft) pitch += unit.DrivePitch;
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
        // 车体、炮塔、履带共用同一姿态，投影、拾取都读取此矩阵。
        if (!unit.IsAircraft) lift += (unit.RenderWindHeight(_battleClock.Fraction) + wind.Bounce) * Zoom;
        roll += .38f * unit.VortexLean * (1 - wind.Contact);
        var orientation = VehiclePose.Rotation(unit.BodyAngle + wind.Yaw, pitch + wind.Pitch, roll + wind.Roll);
        if (wind.Contact > 0)
        {
            var frame = VoxelFrameIndex(unit);
            var shift = WindTrackOffset(unit, art, wind) * Zoom;
            feet.X += shift.X;
            feet.Y += shift.Y;
            var rest = VehiclePose.Rotation(unit.BodyAngle, pitch, roll);
            var layout=PartLayout(unit);
            var body=BodyPose(layout);
            var bottom = art.LowestZ(frame,body*rest,layout);
            var support = art.LowestZ(frame,body*orientation,layout);
            if (TurretModel(unit) is { } turret)
                support = MathF.Min(support,turret.LowestZ(frame,TurretMount(unit)*body*orientation,layout,ModelLayout.Tower));
            if (float.IsFinite(bottom) && float.IsFinite(support))
                lift += wind.Contact * (bottom - support) * VoxelSurface.Vertical * scale * Zoom;
        }
        var anchor = new Vector3(feet.X + jolt.X, feet.Y - lift + jolt.Y, feet.Y + lift / 3f);
        // A sprite between two voxel draws does not clear the shared depth buffer.
        // Account for the raised road in depth as well as in screen Y.
        int deckLevel = UnitDeckLevel(unit,x,y);
        if (deckLevel>=0)
            anchor.Z += (deckLevel-GroundLevel(x,y)) * TileHeight*.5f*Zoom *
                (1f + .5f / (VoxelSurface.Vertical * VoxelSurface.Vertical));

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
                    Quaternion.CreateFromRotationMatrix(orientation),
                    Quaternion.CreateFromRotationMatrix(BodyPose(PartLayout(ship))*deck.Orientation),t));
            }
        }
        model = BodyPose(PartLayout(unit)) * orientation * Matrix4x4.CreateScale(Zoom * scale);
        projection = VoxelSurface.Projection(anchor.X, anchor.Y, anchor.Z - Height * .5f, Height * .5f + 2048f);
        return true;
    }

    // 履带边缘是回正支点。车身偏移随翻转角度收敛，车尾和左右侧共用几何尺寸。
    // 接近完全倒扣时转由炮塔支撑，消除按履带翻转造成的横跳。
    private Vector2 WindTrackOffset(Unit unit, VoxelUnitArt art, VortexPose wind)
    {
        static float Edge(float angle, float span)
        {
            float a = MathF.Abs(angle);
            float side = 1 - VortexField.Ease((a - MathF.PI/2) * (2/MathF.PI));
            return -MathF.CopySign(.5f * span * (1 - MathF.Cos(a)) * side, angle);
        }
        var layout=PartLayout(unit);
        var box = art.SolidBounds(VoxelFrameIndex(unit),BodyPose(layout),layout);
        if (!float.IsFinite(box.Right - box.Left + box.Bottom - box.Top)) return default;
        float x = Edge(wind.Pitch, box.Right - box.Left), y = Edge(wind.Roll, box.Bottom - box.Top);
        var (s, c) = MathF.SinCos(unit.BodyAngle + wind.Yaw);
        float dx = c*x - s*y, dy = s*x + c*y;
        return new Vector2(dx - dy, (dx + dy)*.5f) * wind.Contact;
    }

    // 阴影和扬尘共享体素投影后的支撑点。保留 1 倍坐标，让落地后缩放镜头也不会滑动。
    private Vector2 WindGroundOffset(Unit unit, VortexPose wind)
    {
        if (wind.Contact <= 0 || !_unitArts.TryGetValue(ArtKeyOf(unit), out var hull)) return default;
        var shift = WindTrackOffset(unit, hull, wind);
        var layout=PartLayout(unit);
        float bottom = hull.LowestZ(VoxelFrameIndex(unit),BodyPose(layout),layout);
        if (float.IsFinite(bottom)) shift.Y -= bottom * VoxelSurface.Vertical * wind.Contact;
        return shift;
    }

    private static ModelLayout? PartLayout(Unit unit)=>ModelLayout.For(unit.ProfileType)??
        (unit.ProfileType==unit.Type?null:ModelLayout.For(unit.Type));
    internal static Matrix4x4 BodyPose(ModelLayout? layout)=>layout!=null&&layout.HasPose(ModelLayout.Body)
        ?ModelLayout.Pixels(layout.BodyTransform()):Matrix4x4.Identity;
    internal static Matrix4x4 GunPose(ModelLayout? layout,Vector3 pivot,float yaw)
    {
        if(layout!=null)return ModelLayout.Pixels(layout.TurretTransform(pivot,yaw));
        return Matrix4x4.CreateRotationZ(yaw)*Matrix4x4.CreateTranslation(pivot*(TileWidth*.5f));
    }
    private static Matrix4x4 TurretMount(Unit unit)=>GunPose(PartLayout(unit),
        new Vector3(BattleMedia.TurretPivot(unit.Type),0,0),unit.TurretAngle-unit.BodyAngle);

    private VoxelUnitArt? TurretModel(Unit unit)
    {
        var key = PartArtKeyOf(unit, _turretSprites);
        if (!_stageModels.TryGetValue((key, unit.TurretAnimationFrame), out var turret)
            && !(unit.IsIfv && _modeModels.TryGetValue((key,unit.IfvMode), out turret)))
            _turretArts.TryGetValue(key, out turret);
        return turret;
    }

    private Vector4 SpriteWaterShadow(Unit unit) => NavalSprite(unit)?.WaterShadow ?? default;

    private SpritePose? NavalSprite(Unit unit)
    {
        if(!unit.IsNaval || unit.IsDead || unit.IsLoaded || unit.IsHovering ||
            !_spriteVehicles.TryGetValue(unit.Type,out var action))return default;
        return SpriteWeaponPose(unit.Type,action.Walk,action.Fire,GetArt(unit).FrameCount);
    }

    private void DrawNavalContact(VoxelSprite mask,(float X,float Y) anchor,float alpha,float squash=1)
    {
        // The existing soft contact mask is also the shallow-water cast.
        // One submission per visible hull, with no extra set of unit poses.
        var shade=CoastalContact(anchor);
        if(shade.Opacity*alpha<.003f)return;
        var (du,dv)=shade.SunOffset(_sunLow,UseSun?_sunDawn*2-1:0);
        float sx=Zoom*shade.Scale,sy=sx*squash;
        float x=anchor.X+TileHeight*Zoom*du,y=anchor.Y+.5f*TileHeight*Zoom*dv;
        Renderer.Draw(mask.Shadow,x-mask.AnchorX*sx+ShadowOffsetX,
            y-mask.AnchorY*sy+ShadowOffsetY,mask.Shadow.Width*sx,mask.Shadow.Height*sy,
            alpha*ObjectShadowAt(anchor.X,anchor.Y)*shade.Opacity);
    }

    private void DrawContactShadow(Unit unit, VoxelUnitArt art, float alpha, int slot)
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
            art.GetGroundShadow(FrameIndex(unit, slot), unit.Facing) is not { } shadow) return;
        var anchor = slot != 0 && !unit.ExternallyLifted && !unit.HasJetpack && !unit.IsDockedOnCarrier
            ? _unitRows[slot].Feet : SurfaceFeetPosition(unit);
        if (_maxTileLevel > 0 && _lunarGround == null && CliffTerrainRules.Active.ConformVehicleShadows &&
            !unit.IsAircraft && !unit.IsNaval && !unit.IsHovering && !unit.ExternallyLifted && !unit.RightingAfterVortex &&
            !_world.OnBridge(unit) && DrawSlopeShadow(unit, art, slot, shadow, anchor, alpha)) return;
        var fraction = unit.IsAircraft ? Math.Clamp(unit.Altitude / MathF.Max(unit.FlightAltitude, .01f), 0, 1) : 0f;
        var scale = !unit.IsAircraft ? Zoom : Zoom * (unit.IsHelicopter ? AircraftHelicopterShadowScale
            : float.Lerp(AircraftDockedShadowScale, AircraftCruiseShadowScale, fraction));
        var dx = unit.IsAircraft ? AircraftShadowShiftX(unit) : 0;
        if (_lunarGround != null && !_dynamicSun) dx += (_lunarLight == 1 ? -20f : _lunarLight == 2 ? -3f : 5f) * Zoom;
        var dy = unit.IsAircraft ? AircraftShadowShiftY(unit) : 0;
        if (_lunarGround != null && _dynamicSun)
        {
            float lift = MathF.Max(0, _lunarBounce);
            dx -= (_sunLean * (7 + lift) / _sunPitch + 5) * Zoom;
            dy += ((7 + lift) * .5f / _sunPitch - 3.2f) * Zoom;
            float stretch = 1 + MathF.Abs(_sunLean) * .088f / _sunPitch;
            Renderer.Draw(shadow.Shadow, anchor.X - shadow.AnchorX * scale * stretch + ShadowOffsetX + dx,
                anchor.Y - shadow.AnchorY * scale + ShadowOffsetY + dy, shadow.Shadow.Width * scale * stretch,
                shadow.Shadow.Height * scale, alpha * .83f);
            return;
        }
        if (_lunarGround != null) dy -= 3.2f * Zoom;
        if(unit.IsNaval)
        {
            DrawNavalContact(shadow,(anchor.X+dx,anchor.Y+dy),alpha);
            return;
        }
        Renderer.Draw(shadow.Shadow, anchor.X - shadow.AnchorX * scale + ShadowOffsetX + dx,
            anchor.Y - shadow.AnchorY * scale + ShadowOffsetY + dy, shadow.Shadow.Width * scale,
            shadow.Shadow.Height * scale, alpha * ObjectShadowAt(anchor.X + dx, anchor.Y + dy)
                * (1f - .35f * fraction));
    }

    private void DrawVehicle(Unit unit, VoxelUnitArt art, Matrix4x4 model, Matrix4x4 projection, float alpha, bool underwater=false, int slot=0)
    {
        var frame = FrameIndex(unit, slot);
        if(unit.IsDead && _fleet.TryGetValue(unit,out var sinking))
        {
            alpha*=sinking.Motion.Visibility;
            if(alpha<=.003f) return;
        }
        var flash = underwater ? 0 : MathF.Max(_world.AttackFlashOf(unit),unit.LoadFlash);
        // 深潜艇身已经在水面层绘制，避免近岸投影越过水域边缘画到陆地上。
        if (!underwater && unit.IsSubmarine && unit.DiveDepth > .92f)
            return;
        var light = !underwater && _unitRows[slot].Prepared != null ? _framePoses[slot].Light : LightAtUnit(unit, slot);
        if (!underwater && slot != 0) projection.M43 += _unitRows[slot].DepthOffset;
        VehicleParts(unit, art, model, projection, frame, alpha, flash, light, _unitPicks.For(unit));
    }

    // 投影测量和实际提交共用同一组车体、炮塔和后坐变换。
    private void VehicleParts(Unit unit, VoxelUnitArt art, Matrix4x4 model, Matrix4x4 projection,
        int frame, float alpha, float flash, UnitLight light, UnitPickSink pick)
    {
        var layout=PartLayout(unit);
        art.DrawSolid(Renderer, frame, model, projection, alpha, flash, light, pick,layout);
        if (unit.IsAircraft) return;
        if(unit.IsDead && _fleet.TryGetValue(unit,out var voyage) && voyage.DeckWrecks is {} deck)
            foreach(var (plane,local) in deck)
                plane.DrawSolid(Renderer,0,local*model,projection,alpha,0,light);
        var mount = TurretMount(unit) * model;
        if (unit.IsNaval && !unit.IsDead && !unit.IsHovering)
        {
            // 甲板基座与船身保持连接，独立舰炮部分抵消摇摆，保留自行瞄准的方位。
            var anchor=mount.Translation;
            var level = layout is {Poses.Count:>0}
                ?Quaternion.CreateFromRotationMatrix(TurretMount(unit)*BodyPose(layout)*Matrix4x4.CreateRotationZ(unit.BodyAngle))
                :Quaternion.CreateFromAxisAngle(Vector3.UnitZ, unit.TurretAngle);
            var actual = Quaternion.CreateFromRotationMatrix(mount * Matrix4x4.CreateScale(1f / Zoom));
            mount = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(actual, level, .8f)) * Matrix4x4.CreateScale(Zoom);
            mount.Translation=anchor;
        }
        var turret = TurretModel(unit);
        turret?.DrawSolid(Renderer, frame, mount, projection, alpha, flash, light, pick,layout,ModelLayout.Tower);
        var barrelKey = PartArtKeyOf(unit, _barrelSprites);
        if (_barrelArts.TryGetValue(barrelKey, out var barrel))
        {
            Matrix4x4 Recoil(float delay)
            {
                var r = BarrelRecoil(unit, delay);
                var back = -MathF.Sqrt(.5f * r.X * r.X + 2f * r.Y * r.Y);
                return (layout==null?Matrix4x4.CreateTranslation(back,0,0):
                    ModelLayout.Pixels(layout.BarrelTransform(back/(TileWidth*.5f))))*mount;
            }
            if (_splitModels.TryGetValue(barrelKey, out var split))
            {
                pick.DrawVoxels(Renderer, split.Low, split.Local * Recoil(unit.SalvoFirst == 0 ? 0 : SalvoRecoilDelay), projection, alpha, flash, light);
                pick.DrawVoxels(Renderer, split.High, split.Local * Recoil(unit.SalvoFirst == 0 ? SalvoRecoilDelay : 0), projection, alpha, flash, light);
            }
            else barrel.DrawSolid(Renderer, frame, Recoil(0), projection, alpha, flash, light, pick,layout,ModelLayout.Tube);
        }
    }
}
#endif
