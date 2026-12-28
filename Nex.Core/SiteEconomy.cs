#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private readonly Dictionary<int,double> _mineralFractions=new();
    private double _siteRepairClock;

    public bool IsOperational(Structure site) => !site.Disconnected && !site.IsDead && !site.IsUnderConstruction &&
        !site.IsPacking && (BattleRules.For(site.Type)?.Powered!=true || HasPower(site.Owner));

    internal bool HasActiveSatellite(int owner)
    {
        if (BattleRules.Active is not {} rules) return HasCompletedStructure(owner,BuildingCatalog.SpySat);
        foreach(var site in _structures)
            if(site.Owner==owner && rules.Site(site.Type)?.Data.Has("SpySat")==true && IsOperational(site))return true;
        return false;
    }

    public static bool CanCapture(Structure b) => !b.IsDead && !b.IsUnderConstruction &&
        (BattleRules.Active is not {SiteAccess:true} rules || rules.Site(b.Type)?.Capturable!=false);
    public static bool CanInfiltrate(Structure b) => !b.IsDead && !b.IsUnderConstruction &&
        (BattleRules.Active is not {SiteAccess:true} rules || rules.Site(b.Type)?.Spyable!=false);
    public static bool CanRepairSite(Structure b) => !b.IsDead && !b.IsUnderConstruction && !b.IsPacking &&
        (BattleRules.Active is not {SiteAccess:true} rules || rules.Site(b.Type)?.Repairable!=false);

    private double MineralIncome(int owner,bool gem,BattleRules rules)
    {
        string key=gem?"Gems":"Ore";
        double income=rules.Row(rules.Economy[key]).Int("Value",CreditsPerOre,0);
        int plants=0;
        foreach(var b in _structures)
            if(b.Owner==owner && !b.IsDead && !b.IsUnderConstruction && !b.IsPacking &&
                rules.Site(b.Type)?.Data.Has("OrePurifier")==true &&
                (!rules.Economy.Has("PurifierNeedsPower") || IsOperational(b))) plants++;
        income*=1+plants*rules.General.Number("PurifierBonus",.25,0,100);
        if(owner!=Scenario.PlayerOwner && _oreIncomePercent.TryGetValue(owner,out var percent))
            income=income*percent/100;
        return income;
    }

    public int GemValuePerUnit(int owner) =>
        BattleRules.Active is {Minerals:true} rules ? (int)MineralIncome(owner,true,rules) : OreValuePerUnit(owner);

    private void PayBale(int owner,bool gem)
    {
        if(BattleRules.Active is not {Minerals:true} rules)
        {
            AddCredits(owner,OreValuePerUnit(owner));
            return;
        }
        // Preserve fractional purifier income over the entire cargo (including interruptions).
        double amount=MineralIncome(owner,gem,rules)+_mineralFractions.GetValueOrDefault(owner);
        int credits=(int)Math.Min(int.MaxValue,Math.Floor(amount));
        _mineralFractions[owner]=amount-credits;
        AddCredits(owner,credits);
    }

    private bool GrantFreeUnit(Structure site)
    {
        if(BattleRules.Active is not {} rules || !rules.Economy.Has("FreeUnit",true) ||
            rules.Site(site.Type) is not {} b) return false;
        if(b.Data["FreeUnit"] is not {} key || rules.Catalog.FindCode(key) is not {} gift) return true;
        if(FindFreeCellAround(site) is {} cell)
            SpawnProfile(gift.Type,site.Owner,cell.X+.5f,cell.Y+.5f,DefaultSpeed(gift.Type));
        else AddCredits(site.Owner,gift.Cost??0);
        return true;
    }

    private enum RepairEvent { Start, Stop, Full, Engineer }

    private void RepairFeedback(Structure site, RepairEvent action)
    {
        if (site.Owner != Scenario.PlayerOwner) return;
        var settings = BattleRules.Active?.Row("NexBuildingRepair");
        var audio = BattleRules.Active?.Row("AudioVisual");
        if (action == RepairEvent.Start)
        {
            float duration = (settings?.Int("FlashFrames",7,0,60) ?? 7) / (float)UnitRules.LogicFramesPerSecond;
            if (duration > 0) _attackFlashes[site] = (duration,duration);
        }
        if (settings?.Has("Sounds",true) == false) return;
        if (action == RepairEvent.Engineer)
        {
            PushSound(audio?["BuildingRepairedSound"] ?? "BuildingRepaired", (site.CenterX,site.CenterY));
            return;
        }
        // Sweep and repair-all may issue many orders in a single update.
        if (action == RepairEvent.Start) Once(settings?["StartVoice"] ?? "EVA_Repairing",null);
        Once(action == RepairEvent.Full ? audio?["ScoldSound"] ?? "MenuScold"
                                        : audio?["GenericClick"] ?? "MenuClick", (site.X+.5f,site.Y+.5f));

        void Once(string name,(float X,float Y)? position)
        {
            foreach (var cue in _soundCues)
                if (cue.Name == name) return;
            PushSound(name,position);
        }
    }

    // VERA ui_overlays.rs: all active wrenches share the scenario frame.
    public static int WrenchFrame(long frame,int speed)
    {
        int period = Math.Max(2,112 / (Math.Clamp(speed,0,7)+1) / 4);
        return (int)(frame % period) * 6 / (period-1);
    }

    public long RepairFrame => (long)_spawnTime;

    private static int RepairStepsLeft(Structure s,BattleRules rules) =>
        (int)Math.Ceiling(Math.Max(0,s.MaxHp-s.Hp)/rules.RepairStep);

    private float TimeToRepair(Structure s,BattleRules rules)
    {
        int count=RepairStepsLeft(s,rules);
        if(count<=0 || !CanRepairSite(s))return 0;
        return (float)((rules.RepairFrames*count - _siteRepairClock % rules.RepairFrames)/UnitRules.LogicFramesPerSecond);
    }

    // VERA production_repair.rs: a common logic-frame cadence, payment before each step,
    // including the last partial one. A frame jump can cover more than one repair tick.
    private void AdvanceSiteRepairs(float dt,BattleRules rules)
    {
        double old=_siteRepairClock;
        _siteRepairClock+=dt*UnitRules.LogicFramesPerSecond;
        int ticks=(int)(Math.Floor(_siteRepairClock/rules.RepairFrames)-Math.Floor(old/rules.RepairFrames));
        if(_repairs.Count==0 || ticks<=0)return;
        foreach(var s in _structures)
        {
            if(!_repairs.ContainsKey(s.Id))continue;
            if(!CanRepairSite(s)||s.Hp>=s.MaxHp) { _repairs.Remove(s.Id); continue; }
            int price=rules.RepairStepCost(s);
            for(int i=0;i<ticks;i++)
            {
                if(!TrySpendCredits(s.Owner,price))
                {
                    if(rules.Economy.Has("RepairStopOnInsufficientFunds",true))_repairs.Remove(s.Id);
                    break;
                }
                s.Heal(rules.RepairStep);
                if(s.Hp>=s.MaxHp) { _repairs.Remove(s.Id); break; }
            }
        }
    }
}
#endif
