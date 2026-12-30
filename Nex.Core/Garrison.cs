#if NEX_BETA
using System.Collections.Generic;
using System;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private readonly Dictionary<Structure,List<Unit>> _garrisons = new();
    private readonly List<Structure> _emptyGarrisons = new();
    public int GarrisonSize(Structure site) => _garrisons.TryGetValue(site,out var troops) ? troops.Count : 0;

    public bool CanGarrison(Unit u,Structure site) =>
        !site.IsDead && !site.IsUnderConstruction && site.Owner==u.Owner &&
        !u.IsLoaded && !u.IsDead && !u.MovementControlled && !u.IsDeployed && !u.IsDeployTransactional &&
        u.Ability?.Text("OccupyWeapon") is {} gun && WeaponRules.Get(gun)!=null &&
        (BattleRules.Active is {SiteAccess:true} rules && rules.Site(site.Type) is {} siteRule
            ? siteRule.Data.Has("CanBeOccupied") && GarrisonSize(site)<siteRule.Data.Int("MaxNumberOccupants",0,0)
            : Abilities.Contains("GarrisonSites",site.Type) && GarrisonSize(site)<Abilities.Number("MaxNumberOccupants"));

    public bool Evacuate(Structure site)
    {
        if (!_garrisons.TryGetValue(site,out var troops) || troops.Count==0) return false;
        for (int i=troops.Count-1;i>=0;i--)
        {
            var u=troops[i];
            if (!TryFindDropCell(u,(int)site.CenterX,(int)site.CenterY,out var cell)) continue;
            u.ExitTransport(cell.X,cell.Y);
            MarkUnitCell(u);
            troops.RemoveAt(i);
        }
        return true;
    }

    private void UpdateGarrisons()
    {
        AlignUnitRows();
        for (int slot = 0; (slot = NextActive(UnitWork.StructureTarget, slot, _units.Count)) < _units.Count; slot++)
        {
            var u = _units[slot];
            if (u.Target is not Structure b)
            {
                Retire(UnitWork.StructureTarget, slot);
                continue;
            }
            if (u.Suspended || b.Owner!=u.Owner || u.Ability?.Text("OccupyWeapon")==null) continue;
            if (!CanGarrison(u,b)) { u.Stop(); continue; }
            if (DistanceToStructure(u.X,u.Y,b)>Abilities.Number("GarrisonRange")) continue;
            if (!_garrisons.TryGetValue(b,out var team)) _garrisons[b]=team=new();
            team.Add(u);
            u.EnterCargo(b.CenterX,b.CenterY);
            _selection.Remove(u);
            foreach (var group in _controlGroups.Values) group.Remove(u);
        }
        foreach (var (site,team) in _garrisons)
        {
            team.RemoveAll(u=>u.IsDead);
            if (team.Count!=0 && (site.IsDead || site.Owner!=team[0].Owner || !_structures.Contains(site)))
                Evacuate(site);
            if (team.Count==0) { _emptyGarrisons.Add(site); continue; }
            if (site.IsDead || site.Owner!=team[0].Owner || _erasing.ContainsKey(site)) continue;
            if(BattleRules.Active is {} rules && rules.Field.Has("GarrisonBonuses",true))
            {
                if(rules.Site(site.Type)?.Data.Has("CanOccupyFire",true)!=false) FireOccupied(site,team,rules);
                continue;
            }
            for(int seat=0;seat<team.Count;seat++)
            {
                var u=team[seat];
                if (_passengerReady.GetValueOrDefault(u)>MatchSeconds || !ScanDue(u) ||
                    WeaponRules.Get(u.RankedWeapon("OccupyWeapon","EliteOccupyWeapon")) is not {Range:{} range,Damage:{} damage,Cooldown:{} reload} weapon) continue;
                Unit? aim=null;
                float best=range*range;
                foreach (var enemy in _units)
                {
                    if (enemy.IsDead || enemy.IsLoaded || enemy.Owner==u.Owner || !u.CanTargetUnit(enemy)) continue;
                    float d=DistanceSquaredTo(enemy,site.CenterX,site.CenterY);
                    if (d>=best || Concealed(enemy,u.Owner) || IsHiddenByGap(enemy)) continue;
                    best=d;
                    aim=enemy;
                }
                if (aim==null) continue;
                var shot=ProjectileRules.Get(weapon.Projectile);
                _shells.Add(new Shell(site.CenterX,site.CenterY,damage,MathF.Sqrt(best)/Math.Max(.01f,shot?.Speed??45),
                    aim,true,u,shot,WarheadRules.Get(weapon.Warhead)){FiredWeapon=weapon.Name});
                PresentLaunch(_shells[^1],site,passenger:seat);
                _passengerReady[u]=MatchSeconds+reload;
            }
        }
        foreach (var site in _emptyGarrisons)
        {
            _garrisons.Remove(site);
            _occupiedWeapons.Remove(site);
        }
        _emptyGarrisons.Clear();
    }
}
#endif
