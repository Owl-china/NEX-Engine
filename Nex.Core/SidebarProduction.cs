#if NEX_BETA
using System;

namespace Nex.Core;

/// <summary>按已完成的工作量结算。暂停不追赶时间，退款只使用实际支出。</summary>
public sealed class ProductionBill(int price, float seconds)
{
    public int Paid { get; private set; }
    public float Progress { get; private set; }
    public bool Held { get; set; }
    public bool Waiting { get; private set; }
    public bool Ready => Progress >= 1f;
    public int Outstanding => Math.Max(0,price-Paid);
    public (float X,float Y)? Destination { get; internal set; }
    public int Team { get; internal set; }
    public bool Watched { get; set; }

    internal void Advance(GameWorld world, int owner, float delta)
    {
        if (Held || Ready || delta <= 0) return;
        if (Paid < price && world.ProductionFunds(owner) <= 0)
        {
            Waiting = true;
            return;
        }
        float next = Math.Min(1f, Progress + delta / Math.Max(.01f, seconds));
        int target = next >= 1 ? price : (int)(price * next);
        int debit = Math.Clamp(target - Paid, 0, Math.Max(0, world.ProductionFunds(owner)));
        world.AddCredits(owner, -debit);
        Paid += debit;
        Waiting = Paid < target;
        Progress = Waiting ? Math.Max(Progress, Paid / (float)price) : next;
    }
}

public sealed partial class GameWorld
{
    // 等候前面订单的单位只显示数量，扇形和暂停操作仅对应队首。
    public ProductionBill? ActiveBill(Structure factory, string type)
    {
        foreach (var job in _production)
            if (job.StructureId == factory.Id)
                return job.UnitType == type ? job.Bill : null;
        return null;
    }

    public ProductionBill? ActiveBill(int owner, string type)
    {
        for (int i = 0; i < _production.Count; ++i)
        {
            var job = _production[i];
            if (job.Bill == null || job.UnitType != type || JobOwner(job) != owner) continue;
            int j = 0;
            while (j < i && !SameProducer(_production[j], job)) ++j;
            if (j == i) return job.Bill;
        }
        return null;
    }

    public bool CancelActiveBill(int owner, string type)
    {
        var bill = ActiveBill(owner, type);
        if (bill == null) return false;
        for (int i = 0; i < _production.Count; ++i)
            if (_production[i].Bill == bill) return CancelJobAt(i);
        return false;
    }
}
#endif
