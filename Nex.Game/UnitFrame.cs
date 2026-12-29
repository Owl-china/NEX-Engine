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
    private readonly record struct UnitRow(Unit Actor, (float X, float Y) Feet, string Key, VoxelUnitArt? Prepared = null);
    private struct FramePoseData
    {
        public Matrix4x4 Model, Projection;
        public UnitLight Light;
    }
    private UnitRow[] _unitRows = new UnitRow[64];
    private FramePoseData[] _framePoses = new FramePoseData[1];
    private int _rowCount, _poseCandidates;
    private static readonly int PoseWorkers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    private int QueueUnitRow(Unit unit, (float X, float Y) feet)
    {
        int slot = ++_rowCount;
        if (slot >= _unitRows.Length) Array.Resize(ref _unitRows, slot * 2);
        // EnemyArtKey populates a dictionary. Resolve it only on the render thread.
        _unitRows[slot] = new(unit, feet, FiringArt(unit, ArtKeyOf(unit)));
        if (unit.IsVehicle && !unit.IsDead && !unit.IsAircraft && !unit.IsNaval) _poseCandidates++;
        return slot;
    }

    private void PrepareUnitRows(int previous)
    {
        if (_rowCount < previous) Array.Clear(_unitRows, _rowCount + 1, previous - _rowCount);
        int candidates = _poseCandidates;
        _poseCandidates = 0;
        if (candidates < 512 || PoseWorkers == 1 || _lunarGround != null ||
            _weatherOverlay.VortexPosition.HasValue || _frontierCaldera != null || _volcanic != null)
            return;
        if (_framePoses.Length <= _rowCount) Array.Resize(ref _framePoses, _unitRows.Length);

        // The simulation, lighting grid and camera stay fixed until all ranges join.
        // Do not access graphics resources, material caches or the command list here.
        Parallel.For(0, PoseWorkers, PreparePoseRange);
    }

    private void PreparePoseRange(int worker)
    {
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
                var (x, y) = u.RenderPosition(_battleClock.Fraction);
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
        if (!TryVehiclePose(row.Actor, row.Key, out var art, out p.Model, out p.Projection, row.Feet)) return false;
        p.Light = LightAtUnit(row.Actor, row.Feet);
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
            return TryVehiclePose(unit, key, out art, out model, out projection);
        ref readonly var p = ref _framePoses[slot];
        art = cached;
        model = p.Model;
        projection = p.Projection;
        return true;
    }
}
#endif
