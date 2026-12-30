#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    // Cargo 的下标仍决定步兵车武器和车内开火位置。只有手动调序才需要额外的卸载表。
    internal List<Unit>? ExitOrder;
    internal List<Unit>? Boarders;
    internal bool CustomBoarding;

    public Unit PassengerAtExit(int zeroBasedIndex) => ExitOrder is { } order
        ? order[zeroBasedIndex] : Cargo[Cargo.Count - 1 - zeroBasedIndex];

    internal void RemovePassengerAtExit(Unit passenger)
    {
        if (ExitOrder is null)
            Cargo.RemoveAt(Cargo.Count - 1);
        else
        {
            Cargo.Remove(passenger);
            ExitOrder.RemoveAt(0);
            if (ExitOrder.Count == 0) ExitOrder = null;
        }
    }

    internal void ForgetBoarder(Unit passenger)
    {
        if (Boarders == null || !Boarders.Remove(passenger)) return;
        if (AtRamp == passenger) AtRamp = null;
        QueueRefresh = 0;
        if (Boarders.Count != 0) return;
        Boarders = null;
        CustomBoarding = false;
    }

    internal void QueueBoarder(Unit passenger)
    {
        if (passenger.BoardingTransport == this && Boarders?.Contains(passenger) == true) return;
        passenger.BoardingTransport?.ForgetBoarder(passenger);
        // 停止后同一帧重新下令，旧位置不能沿用。
        ForgetBoarder(passenger);
        var line = Boarders ??= new();
        Wake(UnitWork.Boarding);
        int index = line.Count;
        // 世界的单位表按生成编号递增，默认仍由世界按该顺序判定。
        if (!CustomBoarding)
            while (index > 0 && line[index - 1].Id > passenger.Id) index--;
        line.Insert(index, passenger);
        QueueRefresh = 0;
    }
}

public sealed partial class GameWorld
{
    private bool IsTransportHere(Unit host) => host is { IsDead: false, IsLoaded: false, CargoCapacity: > 0 }
        && FindUnit(host.Id) == host;

    private static bool MayBoard(Unit host, Unit p) =>
        !p.IsDead && !p.IsLoaded && !p.IsNaval && !host.IsDead && !host.IsLoaded &&
        p.Owner == host.Owner && host.CanCarry(p);

    private bool WaitingHere(Unit host, Unit p) =>
        p.BoardingTransport == host && MayBoard(host, p) && FindUnit(p.Id) == p;

    // 仅从这辆车已收到的上车指令中剔除失效项，不为面板遍历全场单位。
    private void TrimBoarders(Unit host)
    {
        if (host.Boarders is not { } line) return;
        int keep = 0;
        for (int i = 0; i < line.Count; i++)
        {
            Unit p = line[i];
            if (!WaitingHere(host, p)) continue;
            if (i != keep) line[keep] = p;
            keep++;
        }
        if (keep < line.Count)
        {
            if (host.AtRamp is {} head && !WaitingHere(host, head)) host.AtRamp = null;
            host.QueueRefresh = 0;
            line.RemoveRange(keep, line.Count - keep);
        }
        if (keep != 0) return;
        host.Boarders = null;
        host.CustomBoarding = false;
    }

    public IReadOnlyList<Unit> BoardingQueueOf(Unit host)
    {
        if (!IsTransportHere(host) || host.Boarders is not { } line) return Array.Empty<Unit>();
        // 两次模拟更新之间若有取消指令，只过滤显示结果，不能因打开界面改变装载行为。
        List<Unit>? filtered = null;
        for (int i = 0; i < line.Count; i++)
        {
            if (!WaitingHere(host, line[i])) filtered ??= line.GetRange(0, i);
            else filtered?.Add(line[i]);
        }
        return filtered ?? line;
    }

    private bool CanEditOrder(Unit host, bool boarding, out IReadOnlyList<Unit> members)
    {
        members = Array.Empty<Unit>();
        if (!IsTransportHere(host)) return false;
        if (boarding)
        {
            TrimBoarders(host);
            if (host.Boarders == null) return false;
            members = host.Boarders;
            return members.Count > 0;
        }
        foreach (var p in host.Cargo)
            if (p == host || p.IsDead || !p.IsLoaded || p.Owner != host.Owner || FindUnit(p.Id) != p)
                return false;
        members = host.ExitOrder ?? host.Cargo;
        return members.Count > 0;
    }

    private static List<Unit> EditableOrder(Unit host, bool boarding)
    {
        if (boarding)
        {
            host.QueueRefresh = 0;
            host.AtRamp = null;
            host.CustomBoarding = true;
            return host.Boarders!;
        }
        if (host.ExitOrder == null)
        {
            host.ExitOrder = new(host.Cargo);
            host.ExitOrder.Reverse();
        }
        return host.ExitOrder;
    }

    /// <summary>目标下标从零起算，表示移动完成后的位置。调序本身不会启动装卸。</summary>
    public bool MovePassenger(Unit host, Unit passenger, int targetIndex, bool boarding)
    {
        if (passenger == null || passenger == host || !CanEditOrder(host, boarding, out var members)
            || (uint)targetIndex >= (uint)members.Count) return false;
        int from = (boarding ? host.Boarders! : host.ExitOrder ?? host.Cargo).IndexOf(passenger);
        if (from < 0) return false;
        if (!boarding && host.ExitOrder == null) from = members.Count - 1 - from;
        if (from == targetIndex) return false;
        var order = EditableOrder(host, boarding);
        order.RemoveAt(from);
        order.Insert(targetIndex, passenger);
        return true;
    }

    public bool ReversePassengerOrder(Unit host, bool boarding)
    {
        if (!CanEditOrder(host, boarding, out var members) || members.Count < 2) return false;
        EditableOrder(host, boarding).Reverse();
        return true;
    }

    public bool ResetPassengerOrder(Unit host, bool boarding)
    {
        if (!CanEditOrder(host, boarding, out _)) return false;
        if (boarding)
        {
            if (!host.CustomBoarding) return false;
            host.QueueRefresh = 0;
            host.AtRamp = null;
            host.Boarders!.Sort(static (a, b) => a.Id.CompareTo(b.Id));
            host.CustomBoarding = false;
        }
        else
        {
            if (host.ExitOrder == null) return false;
            host.ExitOrder = null;
        }
        return true;
    }

    // 仅在原装载流程确认有人到达、直升机已落地且间隔已过时调用一次。
    private Unit FirstReadyBoarder(Unit host, Unit arrived)
    {
        if (host.CustomBoarding && host.Boarders is { } line)
            foreach (var p in line)
            {
                if (p == arrived) break;
                if (p.BoardingTransport == host && MayBoard(host, p) && InBoardingRange(p, host))
                    return p;
            }
        return arrived;
    }
}
#endif
