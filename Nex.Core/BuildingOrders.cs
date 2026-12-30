#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // The sidebar holds paid work, never a hidden Structure. The world owns each bill until placement or cancellation.
    private sealed record BuildingOrder(int Owner, string Type, bool Defense, ProductionBill Bill);
    private readonly List<BuildingOrder> _buildingOrders = new();

    public ProductionBill? BuildingBill(int owner, string type)
    {
        foreach (var order in _buildingOrders)
            if (order.Owner == owner && order.Type == type) return order.Bill;
        return null;
    }

    public string? BuildingLine(int owner, bool defense)
    {
        bool separate = BattleRules.Active?.SplitBuildingLines != false;
        foreach (var order in _buildingOrders)
            if (order.Owner == owner && (!separate || order.Defense == defense)) return order.Type;
        return null;
    }

    public ConsoleOrder? BuildingWork(int owner, bool defense)
    {
        foreach (var order in _buildingOrders)
        {
            if (order.Owner != owner || order.Defense != defense) continue;
            float remaining = (1-order.Bill.Progress) * NewSiteSeconds(owner,BuildingCatalog.Get(order.Type));
            return new ConsoleOrder(order.Bill, order.Type, -1, -1, remaining, true) { ForPlacement=true };
        }
        return null;
    }

    public bool CanBuildStructure(int owner, string type)
    {
        if (!BuildingCatalog.Contains(type) || BuildingCatalog.IsConstructionYard(type) || !IsUnlocked(owner,type))
            return false;
        if (BattleRules.For(type) == null && IsSuperWeaponStructure(type))
            foreach (var s in _structures)
                if (s.Owner == owner && !s.IsDead && s.Type == type) return false;
        foreach (var s in _structures)
            if (s.Owner == owner && BuildingCatalog.IsConstructionYard(s.Type) && !s.IsDead &&
                !s.IsPacking && !s.IsUnderConstruction) return true;
        return false;
    }

    public bool OrderBuilding(int owner, string type, bool defense)
    {
        if (BattleRules.Active?.ConstructionChoice != true || BuildingLine(owner,defense) != null ||
            BuildingBill(owner,type) != null || !CanBuildStructure(owner,type)) return false;
        // One normalized work unit. The rate is recomputed as power and the number of yards change.
        _buildingOrders.Add(new(owner, type, defense, new ProductionBill(BuildingCatalog.Get(type).Cost, 1f)));
        return true;
    }

    private void AdvanceBuildingOrders(float dt)
    {
        foreach (var order in _buildingOrders)
        {
            var bill = order.Bill;
            if (bill.Held || bill.Ready || !CanBuildStructure(order.Owner,order.Type)) continue;
            float seconds = NewSiteSeconds(order.Owner, BuildingCatalog.Get(order.Type));
            bill.Advance(this,order.Owner,dt / Math.Max(.001f,seconds));
            if (bill.Ready && order.Owner == Scenario.PlayerOwner) PushSound("EVA_ConstructionComplete");
        }
    }

    public bool CancelBuilding(int owner, string type)
    {
        for (int i = 0; i < _buildingOrders.Count; ++i)
        {
            var order = _buildingOrders[i];
            if (order.Owner != owner || order.Type != type) continue;
            _buildingOrders.RemoveAt(i);
            AddCredits(owner, order.Bill.Paid, LedgerEntry.Refund);
            return true;
        }
        return false;
    }

    public Structure? PlaceReadyBuilding(int owner, string type, int x, int y, int adjacent = 2)
    {
        if (BuildingBill(owner,type) is not { Ready: true } bill || !CanBuildStructure(owner,type)) return null;
        var d = BuildingCatalog.Get(type);
        if (!WithinBase(owner,x,y,d.Width,d.Height,BattleRules.For(type)?.Adjacent ?? adjacent)) return null;
        for (int ty = y; ty < y + d.Height; ++ty)
            for (int tx = x; tx < x + d.Width; ++tx)
                if (HasUnitAt(tx,ty)) return null;

        // PlaceStructure rechecks terrain, bounds and occupancy before registering a building.
        var site = PlaceStructure(type,owner,x,y,d.Width,d.Height,0,complete:true);
        if (site == null) return null;
        _buildingOrders.RemoveAt(_buildingOrders.FindIndex(order => order.Bill == bill));
        site.SidebarPlacedAt = MatchSeconds;
        OnStructureCompleted(site, announce:false);
        return site;
    }
}
#endif
