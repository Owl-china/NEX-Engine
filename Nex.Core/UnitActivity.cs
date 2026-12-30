#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

internal enum UnitWork : byte
{
    Traffic, Chase, Position, Weapons, Aircraft, StructureTarget, Eraser, Death,
    Boarding, Infantry, Deploy, Engineer, Infiltration, Demolition, MindControl,
    Detector, Sonar, Submarine, Spawned, Ifv, Guard, Count
}

// 每 64 个连续槽位共用一页，内联位图，无逐项分配。单位只置位，当前槽位的系统负责回收。
// 离场对象的迟到通知至多多检查一次，不能消掉补员的请求或改变迭代顺序。
internal sealed class UnitActivity
{
    [System.Runtime.CompilerServices.InlineArray((int)UnitWork.Count)]
    private struct Masks { private ulong _first; }
    private Masks _masks;
    internal ref ulong this[UnitWork work] => ref _masks[(int)work];
    internal void Clear() => _masks = default;

    internal void KeepPrefix(int count)
    {
        ulong keep = (1UL << count) - 1;
        for (int i = 0; i < (int)UnitWork.Count; i++) _masks[i] &= keep;
    }
}

public sealed partial class Unit
{
    private UnitActivity? _activity;
    private ulong _activityBit;
    // 即使本步没有扣扳机，也要维持展开辐射、车载武器和导弹连射的节拍。
    internal bool HasWeaponWork => _pendingShot != null || IsDeployed || CargoCount != 0 || SpawnPool is { Missile: true };

    private void Wake(UnitWork work)
    {
        if (_activity != null) _activity[work] |= _activityBit;
    }

    internal void WakeWeapons() => Wake(UnitWork.Weapons);
    internal bool HasBoardingWork => _cargo != null || Boarders != null || BoardingTransport != null ||
        BoardDelay > 0 || IsUnloading;
    // 待机索敌和攻击中的主动撤退，沿用原来的两个决策时机。
    internal bool HasGuardWork => State == UnitState.Idle || State == UnitState.Attacking && CanRetreat;

    internal bool HasErasureWork => Erases || EraseTarget != null;

    internal void BindActivity(UnitActivity page, int index, bool resetTraffic)
    {
        _activity = page;
        _activityBit = 1UL << (index & 63);
        if (resetTraffic || State == UnitState.Moving || Blocker != null ||
            NeedsResume || NeedsSidestep || NeedsDetour)
            page[UnitWork.Traffic] |= _activityBit;
        if (HasGuardWork) page[UnitWork.Guard] |= _activityBit;
        if (IsChasing) page[UnitWork.Chase] |= _activityBit;
        if (HasWeaponWork) page[UnitWork.Weapons] |= _activityBit;
        if (IsAircraft || _crashImpactPending || _crashWingTearPending != 0) page[UnitWork.Aircraft] |= _activityBit;
        if (Target is Structure) page[UnitWork.StructureTarget] |= _activityBit;
        if (HasErasureWork) page[UnitWork.Eraser] |= _activityBit;
        if (IsDead) page[UnitWork.Death] |= _activityBit;
        if (!IsVehicle) page[UnitWork.Infantry] |= _activityBit;
        if (DeployInto != null) page[UnitWork.Deploy] |= _activityBit;
        if (HasBoardingWork) page[UnitWork.Boarding] |= _activityBit;
        if (Ability?.Detect == true) page[UnitWork.Detector] |= _activityBit;
        if (SensorRadius > 0) page[UnitWork.Sonar] |= _activityBit;
        if (IsSubmarine) page[UnitWork.Submarine] |= _activityBit;
        if (IsSpawned) page[UnitWork.Spawned] |= _activityBit;
        if (IsIfv) page[UnitWork.Ifv] |= _activityBit;
        if (Type == ProductCatalog.EngineerType) page[UnitWork.Engineer] |= _activityBit;
        if (IsInfiltrator) page[UnitWork.Infiltration] |= _activityBit;
        if (HasC4) page[UnitWork.Demolition] |= _activityBit;
        if (IsMindController) page[UnitWork.MindControl] |= _activityBit;
        if (!SeparationAnchorValid || SeparationAnchorX != X || SeparationAnchorY != Y)
            page[UnitWork.Position] |= _activityBit;
    }

    partial void WakeTraffic()
    {
        Wake(UnitWork.Traffic);
    }

    private void PositionChanged()
    {
        Wake(UnitWork.Position);
    }

    private void ChaseChanged()
    {
        Wake(UnitWork.Chase);
        SlotChanged();
    }
}

public sealed partial class GameWorld
{
    private UnitActivity[] _activity = [];

    private void ResetActivity(int first)
    {
        int pages = (_units.Count + 63) >> 6;
        if (_activity.Length < pages) Array.Resize(ref _activity, Math.Max(pages, _activity.Length * 2));
        int pageIndex = first >> 6;
        // 即使之前已经收缩过，离场对象也可能向空出的尾槽发出过迟到通知。
        if ((first & 63) != 0) _activity[pageIndex++].KeepPrefix(first & 63);
        for (int i = pageIndex; i < pages; i++)
        {
            var page = _activity[i] ??= new UnitActivity();
            page.Clear();
        }
    }

    // 不截取一帧的快照。保持原列表顺序，允许本阶段内唤醒后面的单位。
    private ActiveUnits Candidates(UnitWork work)
    {
        AlignUnitRows();
        return new ActiveUnits(this, work);
    }

    // 地图可见性和玩家命令也在模拟步之外查询。结构刚变化时全查，不在读路径重排交通状态。
    private ActiveUnits ReadCandidates(UnitWork work) =>
        new(this, work, !UnitRowsCurrent);

    private struct ActiveUnits(GameWorld world, UnitWork work, bool scanAll = false)
    {
        private int _index = -1;
        public readonly ActiveUnits GetEnumerator() => this;
        public readonly Unit Current => world._units[_index];
        public bool MoveNext()
        {
            _index = scanAll ? _index + 1 : world.NextActive(work, _index + 1, world._units.Count);
            return _index < world._units.Count;
        }
    }

    private void Retire(UnitWork work, int index) =>
        _activity[index >> 6][work] &= ~(1UL << (index & 63));

    // 每次从当前位置重新读取。一次推挤可能立刻唤醒同页内排序靠后的单位。
    private int NextActive(UnitWork work, int index, int end)
    {
        while (index < end)
        {
            ulong bits = _activity[index >> 6][work];
            bits &= ulong.MaxValue << (index & 63);
            if (bits != 0) return (index & ~63) + BitOperations.TrailingZeroCount(bits);
            index = (index & ~63) + 64;
        }
        return end;
    }
}
#endif
