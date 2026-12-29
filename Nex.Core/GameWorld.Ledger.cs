#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    public enum LedgerEntry { General, Opening, Mining, Refund, Stolen, Raided }

    // Gross payments stay visible after a cancellation. Refunds and transfers never
    // inflate mining throughput. All amounts are actual wallet deltas, after rounding.
    public readonly record struct LedgerSnapshot(
        long Opening, long Mining, long Spending, long Refunds, long Stolen, long Raided, long Other,
        double MiningPerMinute, double SpendingPerMinute, float WindowSeconds);

    private readonly record struct CashFlow(float At, long Mining, long Spending);
    private readonly Queue<CashFlow> _flows = new();
    private CashFlow _currentFlow;
    private LedgerEntry _entry;
    private long? _opening;
    private long _mined, _spent, _refunded, _stolen, _raided, _otherCredits;
    private long _recentMining, _recentSpending;
    private int LedgerWindow => (Drawer ?? DrawerRules.Active).HistorySeconds;

    public LedgerSnapshot Ledger
    {
        get
        {
            TrimFlows();
            float span = Math.Min(MatchSeconds, LedgerWindow);
            double factor = span > 0 ? 60d / span : 0;
            return new(_opening ?? Credits, _mined, _spent, _refunded, _stolen, _raided, _otherCredits,
                _recentMining * factor, _recentSpending * factor, span);
        }
    }

    // Both overloads enter the existing wallet exactly once. The category is scoped
    // to one synchronous debit or credit, including unsuccessful transfers.
    public void AddCredits(int owner, int amount, LedgerEntry category)
    {
        var saved = _entry;
        _entry = category;
        try { AddCredits(owner, amount); }
        finally { _entry = saved; }
    }

    internal void TransferStolen(int victim, int thief, int amount)
    {
        if (amount <= 0 || victim == thief) return;
        var saved = _entry;
        _entry = LedgerEntry.Raided;
        try
        {
            if (TrySpendCredits(victim, amount))
                AddCredits(thief, amount, LedgerEntry.Stolen);
        }
        finally { _entry = saved; }
    }

    // Invoked before the player balance changes. Other owners have independent wallets.
    private void RecordLedger(long change)
    {
        if (change == 0) return;
        _opening ??= Credits;
        switch (_entry)
        {
            case LedgerEntry.Opening: _opening += change; return;
            case LedgerEntry.Refund: _refunded += change; return;
            case LedgerEntry.Stolen: _stolen += change; return;
            case LedgerEntry.Raided: _raided -= change; return;
            case LedgerEntry.Mining: _mined += change; break;
            default:
                if (change > 0) { _otherCredits += change; return; }
                _spent -= change;
                break;
        }

        // At most one value-type sample per simulation tick, independent of the UI.
        TrimFlows();
        if (_currentFlow.At != MatchSeconds)
        {
            if (_currentFlow.Mining != 0 || _currentFlow.Spending != 0) _flows.Enqueue(_currentFlow);
            _currentFlow = new(MatchSeconds, 0, 0);
        }
        long mining = Math.Max(change, 0), spending = Math.Max(-change, 0);
        _currentFlow = new(MatchSeconds, _currentFlow.Mining + mining, _currentFlow.Spending + spending);
        _recentMining += mining;
        _recentSpending += spending;
    }

    private void TrimFlows()
    {
        float cutoff = MatchSeconds - LedgerWindow;
        while (_flows.TryPeek(out var flow) && flow.At <= cutoff)
        {
            _flows.Dequeue();
            _recentMining -= flow.Mining;
            _recentSpending -= flow.Spending;
        }
        if (_currentFlow.At <= cutoff)
        {
            _recentMining -= _currentFlow.Mining;
            _recentSpending -= _currentFlow.Spending;
            _currentFlow = default;
        }
    }
}
#endif
