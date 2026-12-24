#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed class Voyage
    {
        public HullProfile Shape;
        public readonly HullResponse Motion = new();
        public readonly HullWash Wash = new();
        public Vector2 Position;
        public float Speed, Health, Emission, WaterDepth, Heading;
        public float Surface = 1;
        public SubmarineTrail? Trail;
        public bool Present;
        public float IceTime,IceStrength,IceSide;
    }
    private readonly Dictionary<Unit, Voyage> _fleet = new();
    private readonly List<Unit> _prune = new();
    private GameWorld? _fleetWorld;
    private readonly HashSet<Unit> _activeVehicles = new();
    private readonly Dictionary<Unit, float> _hitHealth = new();
    private readonly Dictionary<Unit, (float Time, float Strength)> _shock = new();

    private ShipMotion HullMotion(Unit ship) 
    {
        if(!_fleet.TryGetValue(ship,out var track))return _sea.MotionAt(ship,_waterDepth);
        var motion=track.Motion.Current;
        float elapsed=_sea.Time-track.IceTime;
        if(track.IceStrength<=0||elapsed<0||elapsed>1.2f)return motion;
        float kick=track.IceStrength*MathF.Sin(13*elapsed)*MathF.Exp(-3.8f*elapsed);
        return motion with{
            Heave=motion.Heave+.083f*kick,Pitch=motion.Pitch+.053f*kick,
            Roll=motion.Roll-.049f*kick*track.IceSide,Surge=motion.Surge-.087f*kick};
    }


    private void UpdateFleet(float dt)
    {
        if (_fleetWorld != _world)
        {
            _fleetWorld = _world;
            _fleet.Clear();
            _hoverTracks.Clear();
            _sea.Wakes.Reset();
            _departures.Clear();
            _hitHealth.Clear();
            _shock.Clear();
        }
        _oceanMesh.ClearSubmarines();
        var size = Zoom * TileHeight;
        var (cx, cy) = ScreenToTile(Width * .5f - size, Height * .5f);
        var view = new WakeField.View(new Vector2(cx, cy), Width * .5f / size + 4f,
            Height * .5f / size + 4f + _maxTileLevel * .5f, Zoom < .95f);
        _sea.Wakes.Begin(_sea.Time, _waterDepth, view);
        _activeVehicles.Clear();
        foreach (var track in _fleet.Values) track.Present = false;
        foreach (var unit in _world.Units)
        {
            if (!unit.IsVehicle) continue;
            _activeVehicles.Add(unit);
            if (unit.IsAircraft)
            {
                if (unit.IsDockedOnCarrier && FindUnit(unit.HomeCarrierId) is { } carrier)
                    _departures[unit] = (carrier, PadOnHull(unit, carrier));
                continue;
            }
            if (!unit.IsNaval || unit.IsHovering)
            {
                if (unit.IsDead) continue;
                if (unit.IsHovering && !unit.IsLoaded && !IsHiddenFromPlayer(unit))
                    UpdateHoverWake(unit, dt, view.Distant);
                if (_hitHealth.TryGetValue(unit, out var hp) && hp > unit.Hp)
                    _shock[unit] = (_sea.Time, Math.Clamp((hp - unit.Hp) / unit.MaxHp * 2.2f, .04f, .24f));
                _hitHealth[unit] = unit.Hp;
                continue;
            }
            if (!_fleet.TryGetValue(unit, out var track))
            {
                if (unit.IsDead || !_unitArts.TryGetValue(ArtKeyOf(unit), out var art)) continue;
                var dimensions = art.Waterline();
                track = new Voyage
                {
                    Shape = HullProfile.FromDimensions(dimensions.X / TileHeight,
                    dimensions.Y / TileHeight, unit.Weight),
                    Health = unit.Hp / unit.MaxHp,
                    Heading = unit.BodyAngle,
                    Position = new Vector2(unit.X, unit.Y)
                };
                _fleet.Add(unit, track);
            }
            track.Present = true;
        }
        foreach (var unit in _hoverTracks.Keys)
            if (!_activeVehicles.Contains(unit) || unit.IsDead || unit.IsLoaded || !unit.IsHovering ||
                IsHiddenFromPlayer(unit)) _hoverTracks.Remove(unit);
        _prune.Clear();
        foreach (var (ship, track) in _fleet)
        {
            if (!track.Present && (!ship.IsDead || track.Motion.Flooding >= 1)) { _prune.Add(ship); continue; }
            if (track.Motion.Flooding >= 1) continue;
            var (x, y) = ship.RenderPosition(_battleClock.Fraction);
            var pos = new Vector2(x, y);
            var travel = Vector2.Distance(pos, track.Position);
            if (travel > 1.2f) { track.Speed = 0; track.Trail = null; track.Wash.Reset(); }
            var speed = travel > 1.2f ? 0f : MathF.Min(ship.Speed * 1.3f, travel / MathF.Max(.001f, dt));
            track.Speed = float.Lerp(track.Speed, speed, 1f - MathF.Exp(-8 * dt));
            track.Position = pos;
            float turn = MathF.IEEERemainder(ship.BodyAngle - track.Heading, MathF.Tau) / MathF.Max(dt, .001f);
            track.Heading = ship.BodyAngle;
            track.Surface = ship.IsSubmarine ? Math.Clamp(1 - 2.65f * ship.DiveDepth, 0, 1) : 1;
            if (ship.IsDead || IsHiddenFromPlayer(ship) || track.Speed < .08f) continue;
            track.Emission += dt;
            var period = view.Distant ? .155f : .115f;
            bool emit = track.Emission >= period;
            if (emit) track.Emission %= period;
            _sea.Wakes.Displace(pos + new Vector2(.5f), track.Heading, track.Shape,
                track.Speed * track.Surface, turn, _sea.Time, emit);
        }
        foreach (var unit in _prune) _fleet.Remove(unit);
        // 舰船先共同写入本帧水面，再读取同一时刻的浮力，避免依赖单位遍历顺序。
        foreach (var (ship, track) in _fleet)
        {
            if (track.Motion.Flooding >= 1) continue;
            var pos = track.Position;
            var target = _sea.SampleHull(pos + new Vector2(.5f), ship.BodyAngle, track.Shape, _waterDepth);
            if (ship.IsSubmarine)
            {
                track.WaterDepth = SubmarineMotion.DepthFactor(_waterDepth, pos);
                target = SubmarineMotion.Apply(target, ship.DiveDepth, track.WaterDepth, ship.DiveRequested);
            }
            float previous = track.Motion.Current.Heave;
            float hp = Math.Clamp(ship.Hp / ship.MaxHp, 0, 1);
            var motion = track.Motion.Step(target, track.Shape, dt, hp, MathF.Max(0, track.Health - hp),
                ship.ImpactBearing ?? (ship.Tilt > 0 || ship.TiltAngle != 0 ? ship.TiltAngle + MathF.PI : ship.BodyAngle + ship.Id * 2.4f), ship.IsDead, track.Speed);
            track.Health = hp;
            if (ship.IsDead || ship.IsLoaded || track.Surface <= 0 || track.Speed >= .78f || IsHiddenFromPlayer(ship))
                track.Wash.Reset();
            else
            {
                var pose = HullMotion(ship);
                track.Wash.Advance(pose, dt);
                _sea.Wakes.Waterline(pos + new Vector2(.5f), pose, track.Shape, track.Wash,
                    track.Speed, track.Surface, _sea.Time, ship.Id);
            }
            if (!ship.IsSubmarine) continue;
            if (ship.IsDead || ship.IsLoaded || IsHiddenFromPlayer(ship) || !IsUnitInView(ship))
            {
                track.Trail = null;
                continue;
            }
            bool crossed = track.Trail != null && ship.DiveProgress is > 0 and < 1 &&
                SubmarineMotion.CrossedSurface(previous, motion.Heave, ship.DiveRequested);
            track.Trail ??= new SubmarineTrail(ship.Id);
            track.Trail.Advance(this, ship, track, crossed);
        }
        _prune.Clear();
        foreach (var u in _departures.Keys) if (u.IsDead || !_activeVehicles.Contains(u) || u.Altitude >= 1.25f || !u.HomeCarrierId.HasValue) _prune.Add(u);
        foreach (var unit in _prune) _departures.Remove(unit);
        _prune.Clear();
        foreach (var u in _hitHealth.Keys) if (u.IsDead || !_activeVehicles.Contains(u)) _prune.Add(u);
        foreach (var unit in _prune) { _hitHealth.Remove(unit); _shock.Remove(unit); }
    }

    private readonly List<Unit> _visibleSubs = new();

    private void DrawSeaAndSubmarines()
    {
        _visibleSubs.Clear();
        foreach (var (ship, voyage) in _fleet)
            if (ship.IsSubmarine && !ship.IsLoaded && voyage.Motion.Flooding < .8f
                && !IsHiddenFromPlayer(ship) && IsUnitInView(ship))
                _visibleSubs.Add(ship);
        if (_visibleSubs.Count == 0)
        {
            DrawSeaWaves();
            return;
        }

        Renderer.BeginWaterMask();
        try
        {
            DrawSeaWaves();
            var origin = TileToScreen(0, 0);
            float size = TileHeight * Zoom;
            foreach (var ship in _visibleSubs)
            {
                if (!TryNavalPose(ship, ArtKeyOf(ship), out var art, out var model, out var projection)) continue;
                var track = _fleet[ship];
                Renderer.BeginUnderwater(origin.X + size, origin.Y - GroundLift(track.Position.X, track.Position.Y),
                    size, _sea.Time);
                float opacity = float.Lerp(.46f, .67f - .16f * track.WaterDepth, ship.DiveDepth)
                    * (1 - .22f * _sea.Strength) * (1 - track.Motion.Flooding / .8f);
                var light = LightAtUnit(ship);
                float throughWater = 1f - .8f * ship.DiveDepth;
                art.DrawSolid(Renderer, VoxelFrameIndex(ship), model, projection, opacity, _world.AttackFlashOf(ship) * .4f,
                    light with { Direct = light.Direct * throughWater, Radiance = light.Radiance * throughWater });
            }
        }
        finally { Renderer.EndWaterMask(); }

        foreach (var ship in _visibleSubs) _fleet[ship].Trail?.DrawBubbles(this);
    }

    private bool WaterPoint(Vector2 p, out Vector2 screen, out float wave)
    {
        screen = default;
        wave = 0;
        var depth = _waterDepth.WaveFactor(p.X, p.Y);
        if (depth <= 0) return false;
        wave = _sea.HeightAt(p.X, p.Y, _waterDepth) * SeaWaves.HeightScale * depth;
        var (x, y) = TileToScreen(p.X, p.Y);
        var size = TileHeight * Zoom;
        screen = new(x + size, y - GroundLift(p.X, p.Y) - wave * size);
        return true;
    }

    // 局部水面超过舷缘时，水花越过近侧舷墙。喷溅的垂直分量走抛物线。
    private void DrawShipSpray(Unit ship)
    {
        if (!_fleet.TryGetValue(ship, out var track)) return;
        if (ship.IsSubmarine)
        {
            track.Trail?.DrawSpray(this);
            return;
        }
        var m = HullMotion(ship);
        var front = new Vector2(m.Cos, m.Sin);
        var right = new Vector2(-front.Y, front.X);
        var center = track.Position + new Vector2(.5f) + front * m.Surge + right * m.Sway;
        var size = TileHeight * Zoom;
        float sinking = track.Motion.Flooding;
        if (sinking > .75f || track.Surface <= 0) return;
        Renderer.BeginCircleBatch();
        for (int i = 0; i < 9; i++)
        {
            var side = i == 0 ? 0 : (i % 2 == 0 ? 1 : -1);
            var along = track.Shape.Length * (i == 0 ? 1f : .92f - ((i - 1) / 2) * .54f);
            var cross = track.Shape.Beam * side * (i <= 2 ? .53f : 1f);
            var p = center + front * along + right * cross;
            if (!WaterPoint(p, out var point, out var wave)) continue;
            var rail = m.Heave + VoxelSurface.Vertical * (along * MathF.Sin(m.Pitch) + cross * MathF.Sin(m.Roll));
            var crest = wave - rail;
            var force = Math.Clamp((crest - .025f) * 3.8f + (i <= 2 ? track.Speed * .32f : 0f), 0, 1) * (1 - sinking);
            if (force < .05f) continue;
            var over = Math.Clamp((crest - .135f) * 4f, 0, 1) * _sea.Strength;
            var inward = side * new Vector2(right.X - right.Y, (right.X + right.Y) * .5f);
            for (int j = 0; j < 12; j++)
            {
                float phase = _sea.Time * (1.3f + .07f * j) + i * .29f + j * .618f + ship.Id * .31f;
                float t = phase - MathF.Floor(phase);
                float height = 4 * t * (1 - t) * (.045f + .18f * force) * (.6f + .4f * MathF.Cos(j * 4f));
                var offset = inward * (t * (.16f - over * .42f)) + new Vector2(MathF.Sin(j * 3.7f + i) * .18f * t, -height);
                if (j < 3 && over > 0) offset = -inward * (t * .6f * track.Shape.Beam * over) + new Vector2(0, -.045f);
                var q = point + offset * size;
                Renderer.AddCircle(q.X, q.Y, (.55f + force * (1 - t) * 1.35f) * Zoom, .62f * Zoom,
                    .87f, .96f, 1f, (1 - t) * force * .76f * track.Surface, 5);
            }
        }
        Renderer.EndCircleBatch();
    }
}
#endif
