#if NEX_BETA
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private static bool WallsCountAsBase => BattleRules.Active?.Options.Has("WallsCountAsBase") == true;
    private static bool SitesCountAsBase => BattleRules.Active?.Options.Has("SitesCountAsBase",true) != false;
    private static bool WinSimultaneousLoss => BattleRules.Active?.Options.Has("WinSimultaneousLoss") == true;

    private static bool CountsAsBase(Structure s) =>
        (!s.IsUnderConstruction || SitesCountAsBase) && (WallsCountAsBase || !BuildingCatalog.IsWall(s.Type));

    public static string BaseObjective => "清除敌方建筑" + (SitesCountAsBase ? "、工地" : "") +
        "和基地车" + (WallsCountAsBase ? "（含围墙）" : "（围墙不计）");
    public static string BaseTieRule => WinSimultaneousLoss ? "同时失守判胜" : "同时失守判负";

    public string RemainingBaseTargets(int owner)
    {
        bool building = false, site = false, mcv = false;
        foreach (var s in _structures)
        {
            if (s.IsDead || s.Owner != owner || !CountsAsBase(s)) continue;
            if (s.IsUnderConstruction) site = true;
            else building = true;
        }
        foreach (var u in _units)
            if (!u.IsDead && u.Owner == owner && IsMcv(u.Type)) { mcv = true; break; }
        var categories = new List<string>(3);
        if (building) categories.Add("建筑");
        if (site) categories.Add("工地");
        if (mcv) categories.Add("基地车");
        return categories.Count == 0 ? "无" : string.Join("、",categories);
    }
}
#endif
