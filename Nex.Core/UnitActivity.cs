#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

// 每 64 个连续槽位共用四个候选集合。单位只置位，不自行删除工作。
// 离场对象的迟到通知至多多检查一次，不能消掉补员的请求或改变迭代顺序。
internal sealed class UnitActivity
{
    internal ulong Traffic, Chase, Position, Weapons;
}

public sealed partial class Unit
{
    private UnitActivity? _activity;
    private ulong _activityBit;
    // 即使本步没有扣扳机，也要维持展开辐射、车载武器和导弹连射的节拍。
    internal bool HasWeaponWork => _pendingShot != null || IsDeployed || Cargo.Count != 0 || SpawnPool is { Missile: true };

    internal void WakeWeapons()
    {
        if (_activity != null) _activity.Weapons |= _activityBit;
    }

    internal void BindActivity(UnitActivity page, int index, bool resetTraffic)
    {
        _activity = page;
        _activityBit = 1UL << (index & 63);
        if (resetTraffic || State == UnitState.Moving || Blocker != null ||
            NeedsResume || NeedsSidestep || NeedsDetour)
            page.Traffic |= _activityBit;
        if (IsChasing) page.Chase |= _activityBit;
        if (HasWeaponWork) page.Weapons |= _activityBit;
        if (!SeparationAnchorValid || SeparationAnchorX != X || SeparationAnchorY != Y)
            page.Position |= _activityBit;
    }

    partial void WakeTraffic()
    {
        if (_activity != null) _activity.Traffic |= _activityBit;
    }

    private void PositionChanged()
    {
        if (_activity != null) _activity.Position |= _activityBit;
    }

    private void ChaseChanged()
    {
        if (_activity != null) _activity.Chase |= _activityBit;
        SlotChanged();
    }
}

public sealed partial class GameWorld
{
    private enum Work : byte { Traffic, Chase, Position, Weapons }
    private UnitActivity[] _activity = [];

    private void ResetActivity()
    {
        int pages = (_units.Count + 63) >> 6;
        if (_activity.Length < pages) Array.Resize(ref _activity, Math.Max(pages, _activity.Length * 2));
        for (int i = 0; i < pages; i++)
        {
            var page = _activity[i] ??= new UnitActivity();
            page.Traffic = page.Chase = page.Position = page.Weapons = 0;
        }
    }

    // 每次从当前位置重新读取。一次推挤可能立刻唤醒同页内排序靠后的单位。
    private int NextActive(Work work, int index, int end)
    {
        while (index < end)
        {
            var page = _activity[index >> 6];
            ulong bits = work switch
            {
                Work.Traffic => page.Traffic,
                Work.Chase => page.Chase,
                Work.Weapons => page.Weapons,
                _ => page.Position
            };
            bits &= ulong.MaxValue << (index & 63);
            if (bits != 0) return (index & ~63) + BitOperations.TrailingZeroCount(bits);
            index = (index & ~63) + 64;
        }
        return end;
    }
}
#endif
