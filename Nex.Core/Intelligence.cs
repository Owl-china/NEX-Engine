#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    internal float SensorRadius {get;private set;}
    internal bool SilentTarget => _canCloak && IsSubmerged && _exposedFor <= 0;
    private bool _canCloak;
    private float _recloakSeconds,_exposedFor;
    internal bool RadarHidden {get;private set;}
    internal HashSet<int>? DistributedTargets;

    private void ConfigureIntel(BattleRules rules,RuleRow data)
    {
        RadarHidden=rules.Intel.Has("Radar",true) && data.Has("RadarInvisible");
        if(rules.Intel.Has("Sonar",true))
        {
            _canCloak=data.Has("Cloakable");
            SensorRadius=data.Value("SensorsSight",0,0,1024);
            if (SensorRadius > 0) Wake(UnitWork.Sonar);
            if(_canCloak)
            {
                float delay=rules.General.Value("CloakDelay",.02f,0,100)*60;
                float transition=rules.General.Frames("CloakingStages",9)*data.Int("CloakingSpeed",1,0,1000);
                _recloakSeconds=delay+transition;
                _exposedFor=IsSubmerged&&rules.Intel.Has("StartSubmergedCloaked",true)?0:_recloakSeconds;
            }
        }
        if(data.Has("DistributedFire") && rules.Intel.Has("DistributedFire",true))
        {
            DistributedTargets=new();
            ConfigureScatter(1);
        }
    }
    internal void RevealFirer(string? weapon)
    {
        if(_canCloak && BattleRules.Active is {} rules && rules.Row(weapon).Has("DecloakToFire",true))
            _exposedFor=_recloakSeconds;
    }
    private void TickCloak(float dt)
    {
        if(!_canCloak)return;
        _exposedFor=IsSubmerged ? Math.Max(0,_exposedFor-dt) : _recloakSeconds;
    }
}

public sealed partial class GameWorld
{
    // Keep the same spatial test for placement preview and issuing construction.
    public bool WithinBase(int owner,int x,int y,int width,int height,int adjacent)
    {
        bool any=false;
        var rules=BattleRules.Active;
        foreach(var anchor in _structures)
        {
            if(anchor.Owner!=owner || anchor.IsDead || anchor.IsUnderConstruction) continue;
            any=true;
            if(rules?.Intel.Has("BaseNormal",true)==true &&
                rules.Site(anchor.Type)?.Data.Has("BaseNormal",true)==false)continue;
            int dx=Math.Max(0,Math.Max(x-anchor.X-anchor.Width,anchor.X-x-width));
            int dy=Math.Max(0,Math.Max(y-anchor.Y-anchor.Height,anchor.Y-y-height));
            if(dx<=adjacent && dy<=adjacent)return true;
        }
        return !any && rules?.Intel.Has("AllowEmptyBase",true)!=false;
    }

    public bool HasRadar(int owner)
    {
        if(!HasPower(owner))return false;
        if(BattleRules.Active is not {} rules || !rules.Intel.Has("Radar",true))
        {
            if(Drawer!=null&&owner==Commander)
            {
                foreach(var s in _structures)
                    if(s.Owner==owner&&(s.Type==BuildingCatalog.Airfield||s.Type==BuildingCatalog.SovietRadar)&&IsOperational(s))return true;
                return false;
            }
            return HasCompletedStructure(owner,BuildingCatalog.Airfield) ||
                HasCompletedStructure(owner,BuildingCatalog.SovietRadar);
        }
        foreach(var b in _structures)
            if(b.Owner==owner && rules.Site(b.Type)?.Data.Has("Radar")==true && IsOperational(b))return true;
        return false;
    }

    public bool OnRadar(Unit target,int observer) => !target.IsDead && !target.IsLoaded &&
        (target.Owner==observer || !target.RadarHidden && !HiddenInWater(target,observer) && !IsHiddenByGap(target));

    // Submerged is a physical target class. Cloaked is a separate detection gate.
    public bool HiddenInWater(Unit target,int observer)
    {
        if(!target.SilentTarget || target.Owner==observer || target.IsDead)return false;
        float attenuation=SonarFactor(target);
        foreach(var u in ReadCandidates(UnitWork.Sonar))
        {
            if(u.Owner!=observer || u.SensorRadius<=0 || u.IsLoaded || u.IsDead || u.Suspended)continue;
            float radius=u.SensorRadius*attenuation;
            if(DistanceSquaredTo(u,target.X,target.Y)<=radius*radius)return false;
        }
        return true;
    }

    // AEGIS selects one eligible aircraft per salvo. Invalid history is purged, then
    // previously untouched candidates are preferred until the current cycle is exhausted.
    private Unit DistributedAim(Unit shooter,Unit first,HashSet<int> history)
    {
        if(first.Owner==shooter.Owner)return first;
        Unit chosen=first;
        if(history.Contains(first.Id))
        {
            if(FindBestUnitTarget(shooter,true,history) is {} next)chosen=next;
            else history.Clear();
        }
        history.Add(chosen.Id);
        return chosen;
    }
}
#endif
