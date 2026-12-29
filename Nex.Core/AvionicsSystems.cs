#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // Opt-in per match. The simulation has no dependency on menu settings.
    public AvionicsRules? Avionics { get; set; }
    public event Action<string,float,float>? CombatLoss;
    public bool BlackoutDrill { get; set; }
    public Faction? CaptureOrigin(Structure site) => site.PreviousOwner < 0 ? null : FactionOf(site.PreviousOwner);

    public bool WithdrawOrder(ProductionBill bill)
    {
        if (Avionics?.AllowWithdraw != true || bill == null) return false;
        for (int i=0; i<_production.Count; i++)
            if (_production[i].Bill == bill && JobOwner(_production[i]) == Scenario.PlayerOwner)
                return CancelJobAt(i);
        return false;
    }

    private bool OwnSite(Structure s) => Avionics is { Enabled:true } &&
        s.Owner == Scenario.PlayerOwner && !s.IsDead && !s.IsPacking && FindStructure(s.Id) == s;

    public bool ToggleSite(Structure s)
    {
        if (!OwnSite(s) || s.CommissionCost < 0 || !s.IsUnderConstruction) return false;
        s.SiteHeld = !s.SiteHeld;
        return true;
    }

    public int Withdrawal(Structure s) =>
        (int)((long)Math.Max(0, s.CommissionCost) * (Avionics?.CancelRefund ?? 0) / 100);

    public bool WithdrawSite(Structure s)
    {
        if (!OwnSite(s) || Avionics?.AllowWithdraw != true || s.CommissionCost < 0 || !s.IsUnderConstruction) return false;
        s.TakeDamage(s.Hp);
        if (!s.IsDead) return false;
        _dismantled.Add(s.Id);
        AddCredits(s.Owner, Withdrawal(s), LedgerEntry.Refund);
        RemoveDestroyedStructures();
        return true;
    }

    public bool ToggleLine(Structure s)
    {
        if (!OwnSite(s) || Avionics?.FactoryPause != true || s.IsUnderConstruction || !ProductionSite(s.Type)) return false;
        s.FactoryHeld = !s.FactoryHeld;
        return true;
    }

    public static bool ProductionSite(string type) =>
        ProductCatalog.ForFactory(BuildingCatalog.FactoryKind(type)).Length > 0;

    public bool UpgradeFactory(Structure s)
    {
        if (!OwnSite(s) || Avionics is not { Upgrade:true } cfg || s.Type != BuildingCatalog.WarFactory ||
            s.Disconnected || s.IsUnderConstruction || s.Upgraded || s.UpgradeLeft > 0 || !HasPower(s.Owner) ||
            !TrySpendCredits(s.Owner, cfg.UpgradeCost)) return false;
        s.UpgradeLeft = cfg.UpgradeMs * .001f;
        return true;
    }

    public bool NeedsUpgrade(int owner, string type)
    {
        if (BattleRules.Active?.Options.Has("ExtraUpgradeGate",false)==false) return false;
        if (owner != Scenario.PlayerOwner || Avionics is not { Enabled:true, Upgrade:true } cfg ||
            !string.Equals(type, cfg.UpgradeUnit, StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var s in _structures)
            if (!s.IsDead && s.Owner == owner && !s.IsPacking && !s.IsUnderConstruction &&
                s.Type == BuildingCatalog.WarFactory && s.Upgraded) return false;
        return true;
    }

    public bool LandingClear(IReadOnlyList<Unit> group, float x, float y)
    {
        if (Avionics is not { CheckLanding:true } cfg) return true;
        for (int i = 0; i < group.Count; i++)
        {
            var p = ChronoPoint(i, x, y);
            var u = group[i];
            if (cfg.VisibilityCheck && !Fog.IsVisible(p.X, p.Y)) return false;
            if (!IsPassable((int)p.X, (int)p.Y, u.CanCrushDecorations, u.IsHovering, u.IsNaval) ||
                HasUnitAt((int)p.X, (int)p.Y)) return false;
        }
        return group.Count != 0;
    }

    public static float DefenseRadius(string type) => BattleRules.Active is {WeaponDefenses:true} rules &&
        rules.Site(type) is {} site ? WeaponRules.Get(site.Primary)?.Range??0 : type switch
    {
        BuildingCatalog.PrismTower => PrismRange,
        BuildingCatalog.Patriot => PatriotRange,
        BuildingCatalog.GrandCannon => CannonRange,
        _ => TryGetDefenseStats(type, out var r, out _, out _, out _) ? r : 0
    };
}
#endif
