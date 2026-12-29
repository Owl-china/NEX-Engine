#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

internal sealed class RefiningRules(RuleRow settings)
{
    internal readonly bool DeferGift = settings.Has("DeferBlockedGift", true);
    internal readonly float GiftRetry = settings.Value("GiftRetrySeconds", 1, .1f, 60);
    internal readonly bool LimitRefund = settings.Has("CapGiftRefund", true);
    internal readonly bool NeedsPower = settings.Has("RefineryNeedsPower");
    internal readonly bool RespectSwitch = settings.Has("RefineryRespectDisconnect", true);
    internal readonly bool Store = settings.Has("RefineryStorage", true);
    internal readonly bool Transfer = settings.Has("TransferStoredOre", true);
    internal readonly double Rate = settings.Number("RefineryRate", 10, 0, 10000);
    internal readonly double LowPower = settings.Number("RefineryLowPowerRate", .5, 0, 1);
}

public sealed partial class GameWorld
{
    private sealed class RefineryState(Structure site)
    {
        public readonly Structure Site = site;
        public int Owner = site.Owner;
        public readonly Queue<bool> Bales = new();
        public double Processing = 1;
        public string? Gift;
        public float RetryAt;
    }

    // Only refineries which have received cargo or are waiting for a clear exit need a state.
    private readonly Dictionary<int, RefineryState> _refineries = new();

    public int StoredMinerals(Structure site) => _refineries.TryGetValue(site.Id,out var s) ? s.Bales.Count : 0;
    public bool AwaitingFreeUnit(Structure site) => _refineries.TryGetValue(site.Id,out var s) && s.Gift != null;
    public static int MineralCapacity(Structure site) =>
        BattleRules.Active is { Refining.Store:true, Refining.Rate:>0 } rules && BuildingCatalog.IsRefinery(site.Type)
            ? rules.Site(site.Type)?.MineralStorage ?? 0 : 0;

    private RefineryState RefineryFor(Structure site)
    {
        if (!_refineries.TryGetValue(site.Id, out var state))
            _refineries.Add(site.Id, state = new(site));
        return state;
    }

    private bool RefineryOnline(Structure? site, int owner)
    {
        if (site == null || !CanDeliver(site,owner) || site.IsPacking) return false;
        var cfg = BattleRules.Active?.Refining;
        return cfg == null || ((!cfg.RespectSwitch || !site.Disconnected) && (!cfg.NeedsPower || HasPower(owner)));
    }

    // Once accepted, a bale belongs to the site. Only processing it can credit a wallet.
    private bool TryUnloadBale(Unit unit, HarvestJob job, Structure site)
    {
        if (job.Cargo <= 0 || !RefineryOnline(site, unit.Owner)) return false;
        int capacity = MineralCapacity(site);
        var state = capacity > 0 ? RefineryFor(site) : null;
        if (state != null && state.Bales.Count >= capacity) return false;
        bool gem = job.OreMix.Unload();
        job.Cargo--;
        if (state == null) PayBale(unit.Owner, gem);
        else
        {
            state.Bales.Enqueue(gem);
            ProcessStock(state);
        }
        return true;
    }

    private void ProcessStock(RefineryState state)
    {
        while (state.Processing >= 1 && state.Bales.TryDequeue(out bool gem))
        {
            state.Processing -= 1;
            PayBale(state.Site.Owner, gem);
        }
        // An idle facility may accept one bale immediately, not bank hours of processing.
        if (state.Bales.Count == 0) state.Processing = Math.Min(1, state.Processing);
    }

    private void AdvanceRefineries(float dt, BattleRules rules)
    {
        foreach (var state in _refineries.Values)
        {
            var site = state.Site;
            if (site.IsDead || site.IsUnderConstruction || site.IsPacking) continue;
            var cfg = rules.Refining;
            if (state.Owner != site.Owner)
            {
                state.Gift = null;
                state.Owner = site.Owner;
                if (!cfg.Transfer) state.Bales.Clear();
            }
            if (state.Gift is { } code && MatchSeconds >= state.RetryAt)
            {
                state.RetryAt = MatchSeconds + cfg.GiftRetry;
                if (rules.Catalog.FindCode(code) is not {} gift || ReleaseGift(site,gift)) state.Gift = null;
            }
            if (state.Bales.Count == 0 && state.Processing >= 1) continue;
            if (!RefineryOnline(site, site.Owner)) continue;
            if (MineralCapacity(site) == 0) state.Processing = state.Bales.Count + 1;
            else state.Processing += dt * cfg.Rate * (HasPower(site.Owner) ? 1 : cfg.LowPower);
            ProcessStock(state);
        }
    }

    private bool ReleaseGift(Structure site, OriginalUnit gift)
    {
        if (FindFreeCellAround(site) is not {} cell) return false;
        SpawnProfile(gift.Type,site.Owner,cell.X+.5f,cell.Y+.5f,DefaultSpeed(gift.Type));
        site.GrantedValue = gift.Cost ?? 0;
        return true;
    }

    private bool GrantFreeUnit(Structure site)
    {
        if (BattleRules.Active is not {} rules) return false;
        if (!rules.Economy.Has("FreeUnit", true) || rules.Site(site.Type)?.Data["FreeUnit"] is not {} code ||
            rules.Catalog.FindCode(code) is not {} gift || ReleaseGift(site, gift)) return true;
        if (rules.Refining.DeferGift)
        {
            var state = RefineryFor(site);
            state.Gift = code;
            state.RetryAt = MatchSeconds + rules.Refining.GiftRetry;
        }
        else
        {
            site.GrantedValue = Math.Min(gift.Cost ?? 0, BuildingCatalog.Get(site.Type).Cost);
            AddCredits(site.Owner, site.GrantedValue, LedgerEntry.Refund);
        }
        return true;
    }

    /// <summary>Estimate at current prices. Only actual processing advances the owner's fractional balance.</summary>
    public int CargoValue(Unit unit)
    {
        int gems = HarvesterGemsOf(unit);
        return CargoValue(unit.Owner, HarvesterCargoOf(unit) - gems, gems);
    }

    public int CargoValue(int owner, int ore, int gems)
    {
        ore = Math.Max(0,ore);
        gems = Math.Max(0,gems);
        double value;
        if (BattleRules.Active is { Minerals:true } rules)
            value = (ore > 0 ? ore * MineralIncome(owner,false,rules) : 0)
                + (gems > 0 ? gems * MineralIncome(owner,true,rules) : 0)
                + _mineralFractions.GetValueOrDefault(owner);
        else value = ((double)ore + gems) * OreValuePerUnit(owner);
        return (int)Math.Clamp(Math.Floor(value), 0, int.MaxValue);
    }
}
#endif
