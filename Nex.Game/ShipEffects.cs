#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static ShipSinking _shipSinking=new();
    private static NavalAudio _navalAudio=new();
    private readonly NavalAudio.Rotation _wreckStyles=new();
    private sealed class Voyage
    {
        public HullProfile Shape;
        public SpritePose? Swimmer;
        public int Stroke = -1;
        public float Drive => Speed * Surface * (Swimmer?.Wake.Drive ?? 1);
        public float Foam => Swimmer?.Wake.Foam ?? 1;
        public readonly HullResponse Motion = new(_shipSinking);
        public required HullWash Wash;
        public readonly BowSpray Spray = new();
        public Vector2 Position;
        public SeaGyre? LossSite;
        public Vector2 LossEye=>LossSite?.SurfaceCenter??default;
        public float Speed, Health, Emission, WaterDepth, Heading, Turn;
        public float Surface = 1;
        public SubmarineTrail? Trail;
        public FloodCue FloodStages;
        public int SoundVariant;
        public bool HeardSwallow;
        public List<(VoxelUnitArt Art, Matrix4x4 Local)>? DeckWrecks;
        public bool Present;
        public int Sample;
        public float IceTime,IceStrength,IceSide;
    }
    private readonly Dictionary<Unit, Voyage> _fleet = new();
    private static BreakupRules _breakupRules=new();
    private readonly BottomBursts _breakups=new();
    // Guard only dead entries still awaiting removal from the world. Never retain a history of ships.
    private readonly HashSet<Unit> _sunkModels = new();
    private readonly List<Unit> _prune = new();
    private GameWorld? _fleetWorld;
    private readonly HashSet<Unit> _activeVehicles = new();
    private readonly Dictionary<Unit, (float Hp, long Frame)> _hitHealth = new();
    private long _healthFrame;
    private readonly Dictionary<Unit, (float Time, float Strength)> _shock = new();

    private ShipMotion HullMotion(Unit ship) 
    {
        if(!_fleet.TryGetValue(ship,out var track))return _sea.MotionAt(ship,_waterDepth);
        var motion=track.Motion.Current;
        if (track.Motion.Loss.Whirlpool)
        {
            var shift=LossCenter(track)-track.Position-new Vector2(.5f);
            motion=motion with { Surge=motion.Surge+shift.X*motion.Cos+shift.Y*motion.Sin,
                Sway=motion.Sway+shift.Y*motion.Cos-shift.X*motion.Sin };
        }
        if(ship.IsDead)return motion;
        if(ship.VortexLean!=0)
        {
            float force=ship.VortexLean;
            float oscillation=MathF.Sin(_sea.Time*4+ship.Id);
            motion=motion with {Roll=motion.Roll+force*(.33f+.12f*oscillation),
                Pitch=motion.Pitch+force*.13f*oscillation,Heave=motion.Heave+.12f*force*oscillation};
        }
        float elapsed=_sea.Time-track.IceTime;
        if(track.IceStrength<=0||elapsed<0||elapsed>1.2f)return motion;
        float kick=track.IceStrength*MathF.Sin(13*elapsed)*MathF.Exp(-3.8f*elapsed);
        return motion with{
            Heave=motion.Heave+.083f*kick,Pitch=motion.Pitch+.053f*kick,
            Roll=motion.Roll-.049f*kick*track.IceSide,Surge=motion.Surge-.087f*kick};
    }


    // Underwater targeting does not imply that a surface SHP has a diving or sinking model.
    private bool VisibleSwimmer(Unit u) => !u.IsDead && !u.IsLoaded && !u.ExternallyLifted &&
        u.DisguiseBlend<.999f && !IsHiddenFromPlayer(u);

    private Voyage? FollowShip(Unit unit)
    {
        if (_fleet.TryGetValue(unit,out var existing)) return existing;
        SpritePose? sprite=null;
        HullProfile shape;
        if (_unitArts.TryGetValue(ArtKeyOf(unit),out var art))
        {
            var dims=art.Waterline();
            shape=HullProfile.FromDimensions(dims.X/TileHeight,dims.Y/TileHeight,unit.Weight);
        }
        else
        {
            sprite=NavalSprite(unit);
            if(sprite is not { Wake.Drive: >0 } || !VisibleSwimmer(unit))return null;
            shape=HullProfile.FromDimensions(sprite.WaterShadow.X,sprite.WaterShadow.Y,unit.Weight);
        }
        // Keep the ordinary wave spring mass unchanged. Flooding uses the same displacement as the current.
        if (unit.Ship.Class!=ShipClass.None) shape=shape with {RuleWeight=unit.Ship.Weight};
        var track=new Voyage
        {
            Swimmer=sprite, Shape=shape, Wash=new HullWash(shape,unit.Id,GraphicsQuality.Active.HullWashSamples),
            Health=unit.IsDead?1:unit.Hp/unit.MaxHp, Heading=unit.BodyAngle, Position=new(unit.X,unit.Y)
        };
        _fleet.Add(unit,track);
        return track;
    }

    // A landing craft uses its hover model on dry ground. Switch to a clipped hull only on a water loss.
    private bool SinkingCraft(Unit unit) => unit.IsHovering && unit.IsDead && unit.Ship.Class!=ShipClass.None &&
        !unit.IsLoaded && _world.TerrainAt((int)unit.X,(int)unit.Y)==TerrainType.Water;

    // Use the same local water band as the Alt depth readout. Sample once on loss,
    // before waves and hull roll can move the projected wreck across a contour.
    internal static bool DeepSeaBand(WaterTile tile,bool inland,float? shelf=null) =>
        !tile.Pond && !inland && (shelf is float d ? d>=AbyssSounding : tile.Kind is WaterKind.Deep or WaterKind.Ocean);

    private bool InDeepSea(Vector2 point)
    {
        int x=(int)MathF.Floor(point.X),y=(int)MathF.Floor(point.Y);
        if (!_shipSinking.DeepFade || _waterDepth.KindAt(x,y)==WaterKind.None) return false;
        var tile=_waterDepth[x,y];
        float u=point.X-x,v=point.Y-y;
        bool inland=(_oceanMesh.Fresh?.Get(x,y).Sample(u,v).W??0)>.05f;
        if(_oceanMesh.Laboratory is {} shelf && tile.Kind!=WaterKind.Beach)
            return DeepSeaBand(tile,inland || shelf.Inland(x,y),shelf.Sounding(x,y,u,v,tile.Depth(u,v)));
        return DeepSeaBand(tile,inland);
    }

    private void UpdateFleet(float dt)
    {
        if (_fleetWorld != _world)
        {
            _fleetWorld = _world;
            _fleet.Clear();
            _breakups.Reset(_breakupRules);
            _sunkModels.Clear();
            _hoverTracks.Clear();
            _sea.Wakes.Reset();
            _departures.Clear();
            _hitHealth.Clear();
            _shock.Clear();
        }
        _breakups.Advance(dt);
        _oceanMesh.ClearSubmarines();
        var size = Zoom * TileHeight;
        var (cx, cy) = ScreenToTile(Width * .5f - size, Height * .5f);
        var view = new WakeField.View(new Vector2(cx, cy), Width * .5f / size + 4f,
            Height * .5f / size + 4f + _maxTileLevel * .5f, Zoom < .95f);
        _sea.Wakes.Begin(_sea.Time, _waterDepth, view);
        var wind = _sea.SurfaceWind;
        var optics = OceanOptics.Config;
        _activeVehicles.Clear();
        long frame = ++_healthFrame;
        int seen = 0;
        foreach (var track in _fleet.Values) track.Present = false;
        foreach (var unit in _world.Units)
        {
            if (!unit.IsVehicle) continue;
            // 普通地面载具由受击记录本身标记存活，额外集合只跟踪甲板、舰艇和气垫单位。
            if (unit.IsAircraft || unit.IsNaval || unit.IsHovering) _activeVehicles.Add(unit);
            if (unit.IsAircraft)
            {
                if (unit.IsDockedOnCarrier && FindUnit(unit.HomeCarrierId) is { } carrier)
                    _departures[unit] = (carrier, PadOnHull(unit, carrier),AircraftDrawScale(unit),frame);
                continue;
            }
            if (!unit.IsNaval || unit.IsHovering && !SinkingCraft(unit))
            {
                if (unit.IsDead) continue;
                if (unit.IsHovering && !unit.IsLoaded && !IsHiddenFromPlayer(unit))
                    UpdateHoverWake(unit, dt, view.Distant);
                ref var previousHp = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(
                    _hitHealth, unit, out bool known);
                if (known && previousHp.Hp > unit.Hp)
                    _shock[unit] = (_sea.Time, Math.Clamp((previousHp.Hp - unit.Hp) / unit.MaxHp * 2.2f, .04f, .24f));
                previousHp = (unit.Hp, frame);
                seen++;
                continue;
            }
            if (unit.IsDead && _sunkModels.Contains(unit)) continue;
            if (FollowShip(unit) is {} track) track.Present=true;
        }
        foreach (var unit in _hoverTracks.Keys)
        {
            if (SinkingCraft(unit)) FollowShip(unit);
            if (!_activeVehicles.Contains(unit) || unit.IsDead || unit.IsLoaded || !unit.IsHovering ||
                IsHiddenFromPlayer(unit)) _hoverTracks.Remove(unit);
        }
        _prune.Clear();
        foreach (var (ship, track) in _fleet)
        {
            if (track.Swimmer!=null ? !track.Present || !VisibleSwimmer(ship) : !track.Present && !ship.IsDead)
            {
                _prune.Add(ship);
                continue;
            }
            var (x, y) = ship.RenderPosition(_battleClock.Fraction);
            var pos = new Vector2(x, y);
            var travel = Vector2.Distance(pos, track.Position);
            if (travel > 1.2f) { track.Speed = 0; track.Stroke = -1; track.Trail = null; track.Wash.Reset(); track.Spray.Reset(); }
            var speed = travel > 1.2f ? 0f : MathF.Min(ship.Speed * 1.3f, travel / MathF.Max(.001f, dt));
            track.Speed = float.Lerp(track.Speed, speed, 1f - MathF.Exp(-8 * dt));
            track.Position = pos;
            float turn = MathF.IEEERemainder(ship.BodyAngle - track.Heading, MathF.Tau) / MathF.Max(dt, .001f);
            track.Heading = ship.BodyAngle;
            track.Turn = float.Lerp(track.Turn, Math.Clamp(turn, -1f, 1f), 1-MathF.Exp(-7*dt));
            track.Surface = track.Swimmer!=null ? 1-ship.DisguiseBlend :
                ship.IsSubmarine ? Math.Clamp(1 - 2.65f * ship.DiveDepth, 0, 1) : 1;
            if (track.Swimmer is {} swimmer)
            {
                bool swimming=ship.State!=UnitState.Idle &&
                    !(ship.State==UnitState.Attacking && !ship.IsChasing && swimmer.Fire>0);
                int cycle=swimming ? swimmer.StrokeCycle(ship.AnimTime) : -1;
                if (track.Stroke>=0 && cycle>track.Stroke && track.Drive>=.08f && swimmer.Wake.Stroke>0)
                {
                    var forward=new Vector2(MathF.Cos(track.Heading),MathF.Sin(track.Heading));
                    var tail=pos+new Vector2(.5f)-forward*track.Shape.Length;
                    _sea.Wakes.FloodRipple(tail,-forward,track.Shape.Beam*2,
                        swimmer.Wake.Stroke*MathF.Min(1,track.Drive),_sea.Time);
                }
                track.Stroke=cycle;
            }
            if (ship.IsDead || ship.IsLoaded || IsHiddenFromPlayer(ship) || track.Speed < .08f) continue;
            track.Emission += dt;
            var period = view.Distant ? .155f : .115f;
            bool emit = track.Emission >= period;
            if (emit) track.Emission %= period;
            _sea.Wakes.Displace(pos + new Vector2(.5f), track.Heading, track.Shape,
                track.Drive, turn, _sea.Time, emit, optics.WakeFoam * track.Foam, wind * optics.FoamDrift);
        }
        foreach (var unit in _prune) _fleet.Remove(unit);
        _prune.Clear();
        // 舰船先共同写入本帧水面，再读取同一时刻的浮力，避免依赖单位遍历顺序。
        foreach (var (ship, track) in _fleet)
        {
            var pos = track.Position;
            var target = _sea.SampleHull(pos + new Vector2(.5f), ship.BodyAngle, track.Shape, _waterDepth);
            if (track.Swimmer==null && ship.IsSubmarine)
            {
                track.WaterDepth = SubmarineMotion.DepthFactor(_waterDepth, pos);
                target = SubmarineMotion.Apply(target, ship.DiveDepth, track.WaterDepth, ship.DiveRequested);
            }
            if (ship.GyreStrength>0 || ship.LostInGyre)
                target=GyreBuoyancy(ship,pos+new Vector2(.5f),track.Shape,target);
            float previous = track.Motion.Current.Heave;
            float hp = Math.Clamp(ship.Hp / ship.MaxHp, 0, 1);
            ShipLoss loss=default;
            if (ship.IsDead && track.Motion.SinkingTime==0)
            {
                int index=InFrontier?Array.IndexOf(_lossBoats,ship):-1;
                track.Sample=index>=0?index:ship.Id/3;
                track.LossSite=ship.LossSite;
                if (ship.LostInGyre && !ship.IsLoaded && !IsHiddenFromPlayer(ship) && !_matchOver)
                    track.HeardSwallow=_gyreAudio.Lost(this,ship,NavalRules.Active.Audio);
                loss=ShipLoss.For(ship,NavalRules.Active,index>=0?index:null)
                    with {Deep=InDeepSea(pos)};
            }
            var motion = track.Motion.Step(target, track.Shape, dt, hp, MathF.Max(0, track.Health - hp),
                ship.ImpactBearing ?? (ship.Tilt > 0 || ship.TiltAngle != 0 ? ship.TiltAngle + MathF.PI : ship.BodyAngle + ship.Id * 2.4f), ship.IsDead, track.Speed,loss);
            if(ship.IsDead)
            {
                var center=LossCenter(track);
                float bed=0;
                if(!track.Motion.Loss.Deep)
                {
                    bed=_shipSinking.BedDepth(_waterDepth.DepthAt(center.X,center.Y));
                    float keel=_unitArts.TryGetValue(ArtKeyOf(ship),out var hull)
                        ? hull.LowestZ(VoxelFrameIndex(ship),BodyPose(PartLayout(ship))*motion.Orientation,PartLayout(ship))*VoxelSurface.Vertical/TileHeight : 0;
                    track.Motion.RestOnBed(bed,keel);
                }
                if(track.Motion.Flooding>=1)
                {
                    // Release the VXL and deck on this tick. The transient pulse keeps only values.
                    _prune.Add(ship);
                    if(track.Present) _sunkModels.Add(ship);
                    if (track.Motion.Loss.Deep || ship.IsLoaded || IsHiddenFromPlayer(ship)) continue;
                    if (_breakupRules.Enabled && _breakupRules.Limit>0 && track.Motion.Loss.Class!=ShipClass.None)
                    {
                        _breakups.Emit(ship.Id,ship.Owner==PlayerOwner,center,track.Shape,track.Motion,bed,track.Sample);
                        PlayAt(WaterImpact.DepthBlast,center.X-.5f,center.Y-.5f,1);
                    }
                    // The existing keel sound runs on this last tick only on a real bottom strike.
                }
            }
            track.Health = hp;
            if (ship.IsDead || ship.IsLoaded || track.Surface <= 0 || IsHiddenFromPlayer(ship))
            {
                track.Wash.Reset();
                track.Spray.Reset();
            }
            else
            {
                var pose = HullMotion(ship);
                var center = pos + new Vector2(.5f);
                track.Wash.Advance(_sea.Wakes, center, pose, track.Speed, track.Surface, _sea.Time, dt,
                    track.Swimmer!=null ? track.Foam * optics.WakeFoam : 0);
                track.Spray.Advance(this, ship, track, center, pose, wind, optics, dt);
            }
            if (track.Swimmer!=null || !ship.IsSubmarine && !ship.IsDead) continue;
            var stage=ship.IsDead ? _navalAudio.Advance(ref track.FloodStages,track.Motion.Flooding,
                -track.Motion.Current.Heave,track.Shape.Beam,ship.IsSubmerged) : FloodCue.None;
            if (ship.IsLoaded || IsHiddenFromPlayer(ship) || !IsUnitInView(ship))
            {
                track.Trail = null;
                continue;
            }
            if(ship.IsDead)
            {
                track.Trail??=new SubmarineTrail(ship.Id);
                track.Trail.AdvanceFlood(this,track,stage);
                continue;
            }
            bool crossed = track.Trail != null && ship.DiveProgress is > 0 and < 1 &&
                SubmarineMotion.CrossedSurface(previous, motion.Heave, ship.DiveRequested);
            track.Trail ??= new SubmarineTrail(ship.Id);
            track.Trail.Advance(this, ship, track, crossed);
        }
        foreach (var ship in _prune) _fleet.Remove(ship);
        _prune.Clear();
        foreach (var (u,seat) in _departures)
        {
            // 只保留随母舰一起损毁的停机。离舰、自由起飞和正在坠毁的飞机仍由航空系统处理。
            if(u.IsDead && (u.SankOnDeck || u.IsSpawned && !u.IsCrashing && !u.HasAirframeFailure) && seat.Ship.IsDead &&
                seat.Docked==frame-1 && _fleet.TryGetValue(seat.Ship,out var carrierTrack) &&
                _unitArts.TryGetValue(ArtKeyOf(u),out var plane))
            {
                var pad=Matrix4x4.Invert(BodyPose(PartLayout(seat.Ship)),out var inverse)?Vector3.Transform(seat.Pad,inverse):seat.Pad;
                var local=BodyPose(PartLayout(u))*Matrix4x4.CreateScale(seat.Scale)*Matrix4x4.CreateTranslation(pad);
                (carrierTrack.DeckWrecks??=new()).Add((plane,local));
                _sunkModels.Add(u);
            }
            if (u.IsDead || !_activeVehicles.Contains(u) || u.Altitude >= 1.25f || !u.HomeCarrierId.HasValue) _prune.Add(u);
        }
        foreach (var unit in _prune) _departures.Remove(unit);
        if(_sunkModels.Count!=0)_sunkModels.RemoveWhere(u=>!_activeVehicles.Contains(u));
        _prune.Clear();
        if (seen != _hitHealth.Count)
            foreach (var (u, health) in _hitHealth)
                if (health.Frame != frame && (u.IsDead || !_activeVehicles.Contains(u))) _prune.Add(u);
        foreach (var unit in _prune) { _hitHealth.Remove(unit); _shock.Remove(unit); }
    }

    private readonly List<(Unit Ship,Voyage Track)> _underwaterModels = new();

    private void DrawSeaAndSubmarines()
    {
        _underwaterModels.Clear();
        foreach (var (ship, voyage) in _fleet)
            if (voyage.Swimmer==null && (ship.IsDead ? _shipSinking.UnderwaterOpacity>0 || voyage.Trail!=null : ship.IsSubmarine) && !ship.IsLoaded
                && !IsHiddenFromPlayer(ship) && IsUnitInView(ship))
                _underwaterModels.Add((ship,voyage));
        // 水下模板在第一次写入后清空。先画近水面的船，再画下沉的船体。
        if(_underwaterModels.Count>1)
            _underwaterModels.Sort(static (a,b)=>
            {
                int height=b.Track.Motion.Current.Heave.CompareTo(a.Track.Motion.Current.Heave);
                if(height!=0) return height;
                var p=a.Track.Position;
                var q=b.Track.Position;
                int depth=(q.X+q.Y).CompareTo(p.X+p.Y);
                return depth!=0 ? depth : a.Ship.Id.CompareTo(b.Ship.Id);
            });
        ulong bursts=VisibleBottomBursts();
        bool mask = _underwaterModels.Count != 0 || bursts!=0;
        if (mask) Renderer.BeginWaterMask();
        try
        {
            try { DrawSeaWaves(); }
            finally
            {
                if (_oceanMesh.MappedSurface)
                {
                    Renderer.EndLabSurface();
                    _oceanMesh.MappedSurface=false;
                }
            }
            // 反光只作用于已经画好的地表。先停止写潜艇水面遮罩，再绘制反光，
            // 避免整个天气矩形把遮罩写满。潜艇和水上单位随后覆盖这一层。
            if (mask) Renderer.EndWaterMask();
            if (!TerrainPreview) DrawGroundWeather(surface: true);
            if (!mask) return;
            if (bursts!=0)
            {
                Renderer.BeginWaterOverlay();
                DrawBottomBursts(bursts);
                Renderer.EndWaterMask();
            }
            var origin = TileToScreen(0, 0);
            float size = TileHeight * Zoom;
            int firstUnderwater = _unitPicks.PartCount;
            foreach (var (ship,track) in _underwaterModels)
            {
                if (!TryNavalPose(ship, ArtKeyOf(ship), out var art, out var model, out var projection)) continue;
                Renderer.BeginUnderwater(origin.X + size, origin.Y - GroundLift(track.Position.X, track.Position.Y),
                    size, _sea.Time,ship.IsDead);
                if(ship.IsDead)
                {
                    if(_shipSinking.UnderwaterOpacity>0)
                        DrawVehicle(ship,art,model,projection,_shipSinking.UnderwaterOpacity,true);
                    continue;
                }
                float opacity = float.Lerp(.46f, .67f - .16f * track.WaterDepth, ship.DiveDepth)
                    * (1 - .22f * _sea.Strength);
                var light = LightAtUnit(ship);
                float throughWater = 1f - .8f * ship.DiveDepth;
                art.DrawSolid(Renderer, VoxelFrameIndex(ship), model, projection, opacity, _world.AttackFlashOf(ship) * .4f,
                    light with { Direct = light.Direct * throughWater, Radiance = light.Radiance * throughWater }, _unitPicks.For(ship),PartLayout(ship));
            }
            _unitPicks.FinishUnderwater(firstUnderwater);
        }
        finally { if (mask) Renderer.EndWaterMask(); }

        if(bursts!=0 && _breakupRules.SplashScale>0) DrawBreakupSpray(bursts);
        foreach (var (ship,track) in _underwaterModels)
        {
            track.Trail?.DrawBubbles(this);
            if(ship.IsDead)track.Trail?.DrawSpray(this);
        }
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

    private void DrawShipSpray(Unit ship)
    {
        if (!_fleet.TryGetValue(ship, out var track)) return;
        if (track.Swimmer==null && ship.IsSubmarine) track.Trail?.DrawSpray(this);
        else track.Spray.Draw(this);
    }
}
#endif
