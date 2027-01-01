#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Zero is the uncached path, including ships finishing their sinking animation.
    private readonly record struct UnitRow(Unit Actor, (float X, float Y) Feet,
        (float X, float Y) Position, string Key, int Frame, VoxelUnitArt? Prepared = null, float DepthOffset = 0);
    private struct FramePoseData
    {
        public Matrix4x4 Model, Projection;
        public UnitLight Light;
    }
    private UnitRow[] _unitRows = new UnitRow[64];
    private FramePoseData[] _framePoses = new FramePoseData[1];
    private int _rowCount, _poseCandidates;
    private static readonly int PoseWorkers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    // Deck and sea motion can also displace X. Only reject on flat X for a raw anchor.
    private static bool UsesRawAnchor(Unit unit) =>
        !unit.IsNaval && !unit.IsDockedOnCarrier && !unit.ExternallyLifted && !unit.HasJetpack;

    private bool TryFrameFeet(Unit unit, (float X, float Y) position, out (float X, float Y) feet)
    {
        if (!UsesRawAnchor(unit))
        {
            feet = FeetPosition(unit);
            return IsUnitInView(unit, feet);
        }
        feet = FlatFeet(unit, position.X, position.Y);
        if (!UnitXInView(feet.X)) return false;
        feet.Y -= UnitSurfaceLift(unit, position.X, position.Y);
        return UnitYInView(unit, feet.Y);
    }

    private int FrameIndex(Unit unit, int slot) =>
        slot == 0 || !unit.IsVehicle ? VoxelFrameIndex(unit) : _unitRows[slot].Frame;

    private int QueueUnitRow(Unit unit, (float X, float Y) feet, (float X, float Y) position)
    {
        int slot = ++_rowCount;
        if (slot >= _unitRows.Length) Array.Resize(ref _unitRows, slot * 2);
        // EnemyArtKey populates a dictionary. Resolve it only on the render thread.
        _unitRows[slot] = new(unit, feet, position, FiringArt(unit, ArtKeyOf(unit)),
            unit.IsVehicle ? VoxelFrameIndex(unit) : 0);
        if (unit.IsVehicle && !unit.IsDead && !unit.IsAircraft && !unit.IsNaval) _poseCandidates++;
        if (unit.BoardingHost is { } host) _boardingDraw.Track(host);
        return slot;
    }

    private void PrepareUnitRows(int previous)
    {
        if (_rowCount < previous) Array.Clear(_unitRows, _rowCount + 1, previous - _rowCount);
        int candidates = _poseCandidates;
        _poseCandidates = 0;
        if (candidates < 512 || PoseWorkers == 1 || _lunarGround != null ||
            _weatherOverlay.VortexPosition.HasValue || _volcanic != null)
        {
            _sceneOrder.Sort(_drawOrder);
            return;
        }
        if (_framePoses.Length <= _rowCount) Array.Resize(ref _framePoses, _unitRows.Length);

        // The simulation, lighting grid and camera stay fixed until all ranges join.
        // Do not access graphics resources, material caches or the command list here.
        // Sorting moves DrawSlot values, never the rows. Caldera lighting is a pure
        // function of the frozen scene and time. The separate volcanic terrain has caches.
        Parallel.For(0, PoseWorkers + 1, PreparePoseRange);
    }

    private void PreparePoseRange(int worker)
    {
        if (worker == 0)
        {
            _sceneOrder.Sort(_drawOrder);
            return;
        }
        worker--;
        int end = (worker + 1) * _rowCount / PoseWorkers;
        for (int i = worker * _rowCount / PoseWorkers + 1; i <= end; i++)
        {
            ref readonly var row = ref _unitRows[i];
            var u = row.Actor;
            if (!u.IsVehicle || u.IsDead || u.IsAircraft || u.IsNaval || u.IsHovering ||
                u.IsDockedOnCarrier || u.HasJetpack || u.ExternallyLifted || u.RightingAfterVortex ||
                u.IsLoaded || u.DisguiseBlend >= .999f || u.HasAirframeFailure || u.IsInvulnerable) continue;
            // Beach sampling can touch shoreline caches. Keep it on the normal path.
            if (_world.Sea != null)
            {
                var (x, y) = row.Position;
                if (_world.IsBeach((int)MathF.Floor(x), (int)MathF.Floor(y))) continue;
            }
            PrepareUnitPose(i);
        }
    }

    // 阴影先于车身提交。串行帧按需准备，批量帧直接读取工作线程已生成的同一份姿态。
    private bool PrepareUnitPose(int slot)
    {
        ref readonly var row = ref _unitRows[slot];
        ref var p = ref _framePoses[slot];
        if (!TryVehiclePose(row.Actor, row.Key, out var art, out p.Model, out p.Projection, slot)) return false;
        p.Light = LightAtUnit(row.Actor, slot);
        _unitRows[slot] = row with { Prepared = art };
        return true;
    }

    private bool ShadowArt(int slot, string key, out VoxelUnitArt art)
    {
        if (_unitRows[slot].Prepared is not { } cached) return _unitArts.TryGetValue(key, out art!);
        art = cached;
        return true;
    }

    private bool FramePose(int slot, Unit unit, string key, out VoxelUnitArt art,
        out Matrix4x4 model, out Matrix4x4 projection)
    {
        if (_unitRows[slot].Prepared is not { } cached)
            return TryVehiclePose(unit, key, out art, out model, out projection, slot);
        ref readonly var p = ref _framePoses[slot];
        art = cached;
        model = p.Model;
        projection = p.Projection;
        return true;
    }
}
#endif
