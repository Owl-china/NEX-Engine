#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private static AbilityRule Abilities => AbilityRules.General;
    private readonly Dictionary<int,float> _blackoutUntil = new();
    private readonly HashSet<int> _trainedInfantry = new(), _trainedVehicles = new();
    private readonly HashSet<(int,string)> _stolenTech = new();
    private readonly List<(Unit Controller,Unit Victim,int Owner)> _controlled = new();
    private readonly List<(Unit Source,IDamageable Target,float Time)> _charges = new();
    private readonly Dictionary<IDamageable,float> _erasing = new();
    private readonly HashSet<IDamageable> _beams = new();
    private readonly List<IDamageable> _expiredBeams = new();
    private readonly Dictionary<(int,string),bool> _support = new();

    public bool InBlackout(int owner) => _blackoutUntil.GetValueOrDefault(owner)>MatchSeconds;
    private bool Concealed(Unit target,int owner)
    {
        if (HiddenInWater(target,owner)) return true;
        if (target.Owner==owner || target.Ability==null || !(target.IsDisguised || target.SpyDisguised))
            return false;
        float range = Abilities.Number("RevealRange");
        foreach (var u in ReadCandidates(UnitWork.Detector))
            if (u.Owner==owner && !u.IsDead && !u.IsLoaded && !u.Suspended && u.Ability?.Detect==true
                && DistanceSquaredTo(u,target.X,target.Y)<=range*range)
                return false;
        return true;
    }

    private void StartAbilityStep(float dt)
    {
        _support.Clear();
        foreach (var animal in _neutralInfantry)
            if (float.IsFinite(animal.SecondsSinceHit)) animal.BeginHealthStep(dt);
        foreach (var u in _units)
        {
            u.BeginHealthStep(dt);
            if (u.IsDead || u.IsLoaded) continue;
            if (u.Ability?.Support is {} building)
            {
                var key = (u.Owner,building);
                if (!_support.TryGetValue(key,out var enabled))
                    _support[key] = enabled = HasPower(u.Owner) && HasCompletedStructure(u.Owner,building);
                bool disabled = !enabled;
                if (u.Disabled != disabled)
                {
                    u.Disabled = disabled;
                    PushSound(Media.Cue(VoiceTypeOf(u),enabled ? "ActivateSound" : "DeactivateSound"),(u.X,u.Y));
                }
            }
            if (u.PhaseDelay>0) u.PhaseDelay = Math.Max(0,u.PhaseDelay-dt);
            if (u.Ability is {Regeneration:>0} a) u.HealContinuously(a.Regeneration, dt);
            if (u.Target is Unit enemy && (enemy.IsLoaded || Concealed(enemy,u.Owner) ||
                u.Ability!=null && !u.CanTargetUnit(enemy))) u.Stop();
        }
        for (int i=_controlled.Count-1;i>=0;i--)
        {
            var (source,victim,owner) = _controlled[i];
            if (!source.IsDead && !source.IsLoaded && !victim.IsDead && victim.Owner==source.Owner) continue;
            _controlled.RemoveAt(i);
            if (!victim.IsDead) ChangeAllegiance(victim,owner);
        }
        for (int i=_charges.Count-1;i>=0;i--)
        {
            var (source,target,time) = _charges[i];
            if (time>MatchSeconds && !target.IsDead) continue;
            _charges.RemoveAt(i);
            if (target.IsDead) continue;
            PresentContact(source,target,Abilities.Text("Sapper"));
            DamageUnit(target,target.MaxHp,source);
            AwardKill(source,target);
        }
    }

    private void ChangeAllegiance(Unit victim,int owner)
    {
        victim.SetOwner(owner);
        victim.Stop();
        _selection.Remove(victim);
        foreach (var group in _controlGroups.Values) group.Remove(victim);
        _chaseTimers.Remove(victim.Id);
        _retreatTimers.Remove(victim.Id);
        _retreated.Remove(victim.Id);
        _jobs.Remove(victim.Id);
        RebuildUnitCells();
    }

    private bool ClaimControl(Unit source,Unit target)
    {
        int limit = (int)Abilities.Number("ControlLimit");
        if (limit<=0 || target.Ability?.Immune==true || target.IsAirTarget || target.IsLoaded) return false;
        int count=0,first=-1;
        for (int i=0;i<_controlled.Count;i++)
        {
            var link=_controlled[i];
            if (link.Victim==target || link.Controller==target || link.Victim==source) return false;
            if (link.Controller!=source) continue;
            if (first<0) first=i;
            count++;
        }
        if (count>=limit && first>=0)
        {
            var old = _controlled[first];
            _controlled.RemoveAt(first);
            if (!old.Victim.IsDead) ChangeAllegiance(old.Victim,old.Owner);
        }
        _controlled.Add((source,target,target.Owner));
        PresentContact(source,target,source.WeaponName);
        ChangeAllegiance(target,source.Owner);
        return true;
    }

    private void Warp(Unit u,float x,float y)
    {
        var factor = Abilities.Number("ChronoDistanceFactor");
        var stock=BattleRules.Active;
        bool useStock=stock?.Field.Has("StockTimers",true)==true;
        if (u.Ability!=null && (useStock || factor>0))
        {
            float distance=MathF.Sqrt(DistanceSquaredTo(u,x,y));
            u.PhaseDelay = useStock ? WarpSeconds(stock!,distance)
                : Math.Max(Abilities.Number("ChronoMinimumDelay"),distance*256f/factor)/WeaponTicks;
            PushSound(Media.Cue(u.Type,"ChronoOutSound"),(u.X,u.Y));
            PushSound(Media.Cue(u.Type,"ChronoInSound"),(x,y));
            _effects.Add(new Effect(EffectKind.ChronoOut,u.X,u.Y,1,ChronoEffectSeconds));
            _effects.Add(new Effect(EffectKind.ChronoIn,x,y,1,ChronoEffectSeconds));
        }
        u.TeleportTo(x,y);
    }

    // Only uninterrupted channels count. Multiple beams contribute to the same target.
    private void UpdateErasure(float dt)
    {
        _beams.Clear();
        AlignUnitRows();
        for (int slot = 0; (slot = NextActive(UnitWork.Eraser, slot, _units.Count)) < _units.Count; slot++)
        {
            var u = _units[slot];
            if (!u.HasErasureWork)
            {
                Retire(UnitWork.Eraser, slot);
                continue;
            }
            var previous=u.EraseTarget;
            u.EraseTarget=null;
            if (!u.Erases || u.IsDead || u.IsLoaded || u.Suspended || u.Target is not {IsDead:false} t
                || t is GroundTarget || t.Owner==u.Owner || t is Unit {IsInvulnerable:true} or Structure {IsInvulnerable:true}) continue;
            float range = u.RangeAgainst(t);
            if (DistanceSquaredTo(u,t.CenterX,t.CenterY)>range*range) continue;
            _beams.Add(t);
            u.EraseTarget=t;
            if(previous!=t)PushSound(Media.Report(u.WeaponName,Media.Setting("EraseSound")),(u.X,u.Y));
            if (!_erasing.ContainsKey(t)) _effects.Add(new Effect(EffectKind.ChronoIn,t.CenterX,t.CenterY,1,ChronoEffectSeconds));
            if (t is Unit victim) victim.BeingErased=true;
            float progress = _erasing.GetValueOrDefault(t)+u.DamageAgainst(t)*Abilities.Number("EraseRate")*dt;
            _erasing[t] = progress;
            if (progress<t.MaxHp) continue;
            DamageUnit(t,t.MaxHp,u);
            AwardKill(u,t);
            _effects.Add(new Effect(EffectKind.ChronoOut,t.CenterX,t.CenterY,1,ChronoEffectSeconds));
        }
        _expiredBeams.Clear();
        foreach (var target in _erasing.Keys)
            if (!_beams.Contains(target) || target.IsDead)
            {
                if (target is Unit victim) victim.BeingErased=false;
                _expiredBeams.Add(target);
            }
        foreach (var target in _expiredBeams) _erasing.Remove(target);
    }

    public bool HasCharge(Structure site) => _charges.Exists(c=>c.Target==site) || HasTimedBomb(site);

    private void PlantCharge(Unit u,IDamageable target)
    {
        foreach (var item in _charges)
            if (item.Target==target) { u.Stop(); return; }
        float delay = BattleRules.Active is {} rules && rules.Field.Has("StockTimers",true)
            ? (int)Math.Round(rules.Combat.Number("C4Delay",.03,0)*60*WeaponTicks)/WeaponTicks
            : Abilities.Number("C4Delay")*60;
        u.C4ReadyAt=MatchSeconds+Abilities.Number("C4Cooldown");
        _charges.Add((u,target,MatchSeconds+delay));
        if(!Media.WeaponEffects)_effects.Add(new Effect(EffectKind.Muzzle,u.X,u.Y,1,delay));
        u.Stop();
    }

    public bool CanOrderInfiltration(Structure target) =>
        CanInfiltrate(target) && (AllowStolenTech || !Abilities.Contains("Lab",target.Type));

    public bool OrderCashRaid(IEnumerable<Unit> group,Structure target)
    {
        if (!Abilities.Flag("AllowCashRaid") || !CanInfiltrate(target)) return false;
        bool sent=false;
        foreach (var spy in group)
        {
            if (!spy.IsInfiltrator || spy.IsDead || spy.IsLoaded || spy.Owner==target.Owner) continue;
            spy.Attack(target);
            if (spy.Target!=target) continue;
            spy.CashRaid=true;
            sent=true;
        }
        return sent;
    }

    private void CashRaid(Unit spy,Structure site)
    {
        int amount=Math.Min(Math.Max(0,CreditsFor(site.Owner)),(int)Abilities.Number("SpyFallbackCredits"));
        TransferStolen(site.Owner, spy.Owner, amount);
        spy.CashRaid=false;
        spy.Stop();
    }

    public Action<Structure>? CampaignInfiltrated {get;set;}
    private void Infiltrate(Unit spy,Structure target)
    {
        if(CampaignActive)CampaignInfiltrated?.Invoke(target);
        var a=Abilities;
        int owner=spy.Owner, victim=target.Owner;
        string type=target.Type;
        if (a.Contains("Power",type)) _blackoutUntil[victim]=MatchSeconds+
            (BattleRules.Active?.General.Frames("SpyPowerBlackout")??a.Number("SpyPowerBlackout")/WeaponTicks);
        else if (a.Contains("Infantry",type)) _trainedInfantry.Add(owner);
        else if (a.Contains("Vehicles",type)) _trainedVehicles.Add(owner);
        else if (a.Contains("Radar",type))
        {
            if (victim==Scenario.PlayerOwner) Fog.ForgetExploration();
        }
        else if (a.Contains("Lab",type))
        {
            if (a.Text(type==BuildingCatalog.SovietBattleLab ? "SovietUnlock" : "AlliedUnlock") is {} unlock)
                _stolenTech.Add((owner,unlock));
        }
        else if (IsSuperWeaponStructure(type)) ClearHouseCharge(target);
        else
        {
            int funds = Math.Max(0,CreditsFor(victim));
            int amount = a.Contains("Money",type)
                ? (int)(funds*(BattleRules.Active?.General.Value("SpyMoneyStealPercent",.5f,0,1)??Math.Min(1,a.Number("SpyMoneyStealPercent"))))
                : Math.Min(funds,(int)a.Number("SpyFallbackCredits"));
            TransferStolen(victim, owner, amount);
        }
        spy.Stop();
    }

    private void TrainRecruit(Unit u)
    {
        if (!u.IsVehicle && _trainedInfantry.Contains(u.Owner) ||
            u.IsVehicle && !u.IsNaval && !u.IsAircraft && _trainedVehicles.Contains(u.Owner))
            u.GrantVeterancy();
    }
}
#endif
