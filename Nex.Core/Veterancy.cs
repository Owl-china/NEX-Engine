#if NEX_BETA
using System;

namespace Nex.Core;

/// <summary>Retail kill credit, rank abilities and the shared self-heal pulse.</summary>
public sealed partial class Unit
{
    internal bool OriginalTraining { get; private set; }
    internal bool OriginalRecovery { get; private set; }
    public float Experience { get; private set; }
    public int CombatRankLimit { get; private set; } = MaxRank;
    internal float RankArmor { get; private set; } = 1;
    internal float RankSpeed { get; private set; } = 1;
    internal float RankSight { get; private set; } = 1;
    internal float RateFactor => _rankCooldownBonus;
    internal bool HealsByRank { get; private set; }
    public bool UsesExperience => OriginalTraining;
    public float RankProgress => Rank>=CombatRankLimit?1:Math.Clamp(Experience-Rank,0,1);

    internal void SetupTraining()
    {
        if (BattleRules.Active is not {} rules || rules.Catalog.FindType(ProfileType)==null) return;
        SetGuardRange(rules);
        var actor=rules.Actor(ProfileType);
        OriginalRecovery=rules.Training.Has("SelfHeal",true);
        if (OriginalRecovery) ConfigureSelfHealing(actor.Has("SelfHealing"));
        OriginalTraining=rules.Training.Has("CostExperience",true);
        if(!OriginalTraining)return;
        CombatRankLimit=rules.General.Int("VeteranCap",2,0,MaxRank);
        ConfigurePromotion(actor.Has("Trainable",true) && actor.Has("CanPromote",true) && CombatRankLimit>0);
        if(rules.General.Has("InitialVeteran")) GrantVeterancy();
    }

    // VERA combat/veterancy.rs. The stock x87 store truncates to the lower
    // positive float after EACH award. Three equal-value kills stay just below 1.
    internal static float AwardExperience(float current,long points,int cost,double ratio,int cap)
    {
        if(points<=0 || cost<=0 || ratio<=0 || current>=cap)return current;
        double sum=current+points/(cost*ratio);
        if(sum>=cap)return cap;
        float rounded=(float)sum;
        return rounded>sum?MathF.BitDecrement(rounded):rounded;
    }

    internal void Credit(long points,int cost,BattleRules rules)
    {
        if(!CanPromote || IsDead || points<=0)return;
        Kills++;
        Experience=AwardExperience(Experience,points,cost,rules.General.Number("VeteranRatio",3,0),CombatRankLimit);
        ApplyTraining((int)Experience,rules);
    }

    private void ApplyTraining(int rank,BattleRules rules)
    {
        if(rank<=Rank)return;
        Rank=rank;
        var actor=rules.Actor(ProfileType);
        var veteran=actor.List("VeteranAbilities");
        var elite=actor.List("EliteAbilities");
        bool Has(string ability) =>
            Array.Exists(veteran,x=>x.Equals(ability,StringComparison.OrdinalIgnoreCase)) ||
            Elite && Array.Exists(elite,x=>x.Equals(ability,StringComparison.OrdinalIgnoreCase));
        var general=rules.General;
        _rankDamageBonus=Has("FIREPOWER")?general.Value("VeteranCombat",1.1f,0):1;
        _rankCooldownBonus=Has("ROF")?general.Value("VeteranROF",.6f,.001f):1;
        RankArmor=Has("STRONGER")?general.Value("VeteranArmor",1.5f,.001f):1;
        RankSpeed=Has("FASTER")?general.Value("VeteranSpeed",1.2f,0):1;
        float sight=general.Value("VeteranSight",0,0);
        RankSight=Has("SIGHT") && sight>0?sight:1;
        HealsByRank=Has("SELF_HEAL");
        ApplyWeaponForStance();
    }

    internal float PromotedSight(float sight) =>
        RankSight==1 ? sight : MathF.Truncate(sight*RankSight);

    // Rebind only the active payload. Do not reset ammunition, waypoints or deck assignments.
    private bool ApplyRankedFlightWeapon(bool air)
    {
        if (!OriginalTraining || !Elite || IsStrikeCraft || IsLandedArtillery || Ability==null) return false;
        string? key=Ability.Text(air?"EliteSecondary":"ElitePrimary");
        if(WeaponRules.Get(key) is not {Damage:{} damage, Range:{} range, Cooldown:{} cooldown} weapon)return false;
        AttackRange=range;
        AttackDamage=damage*_rankDamageBonus;
        AttackCooldown=Math.Max(.05f,cooldown*_rankCooldownBonus);
        Projectile=ProjectileRules.Get(weapon.Projectile);
        Warhead=WarheadRules.Get(weapon.Warhead);
        _attackTimer=Math.Min(_attackTimer,AttackCooldown);
        return true;
    }
}

public sealed partial class GameWorld
{
    private double _recoveryFrames;
    private int _lastHealPulse;
    private void RecoverUnits(float delta,BattleRules rules)
    {
        if (!rules.Training.Has("SelfHeal",true))return;
        _recoveryFrames+=delta*UnitRules.LogicFramesPerSecond;
        int interval=(int)(rules.General.Number("RepairRate",.016,0,100)*60*UnitRules.LogicFramesPerSecond);
        if(interval<=0)return;
        int pulse=(int)(_recoveryFrames/interval);
        if(pulse<=_lastHealPulse)return;
        int amount=(pulse-_lastHealPulse)*rules.Training.Int("HealPerPulse",1,0,10000);
        _lastHealPulse=pulse;
        foreach (var unit in _units)
            if (unit.OriginalRecovery && !unit.IsDead && !unit.IsLoaded &&
                (unit.SelfHealing || unit.HealsByRank) && unit.Hp<unit.MaxHp)
                unit.Heal(amount);
    }

    private int CombatCost(Unit unit,int house,BattleRules rules)
    {
        int price=rules.Actor(unit.ProfileType).Int("Cost",0,0);
        if (rules.Catalog.FindType(unit.ProfileType) is not {} actor)return price;
        return DiscountedCost(house,actor,price,rules);
    }

    private bool CreditKill(Unit shooter,IDamageable victim)
    {
        if (BattleRules.Active is not {} rules || !rules.Training.Has("CostExperience",true))return false;
        if (shooter.IsSpawned && !shooter.CanPromote && shooter.HomeCarrierId!=0 &&
            rules.Training.Has("ParentCredit",true))
        {
            foreach(var carrier in _units)
                if (carrier.Id==shooter.HomeCarrierId && carrier.Owner==shooter.Owner && !carrier.IsDead)
                { shooter=carrier;break; }
        }
        if(!shooter.OriginalTraining)return false;
        int points=0,rank=0;
        if(victim is Unit killed)
        {
            points=CombatCost(killed,killed.Owner,rules);
            rank=killed.Rank;
        }
        else if(victim is Structure site && rules.Training.Has("BuildingCredit",true))
            points=rules.Site(site.Type)?.Data.Int("Cost",0,0)??0;
        if(points>0 && shooter.CanPromote)
        {
            var config=rules.Training;
            int multiplier=rank==0?1:config.Int(rank==1?"VeteranValue":"EliteValue",rank==1?2:3,0,100);
            int house=config.Has("UseVictimPrice",true)?victim.Owner:shooter.Owner;
            int before=shooter.Rank;
            shooter.Credit((long)points*multiplier,CombatCost(shooter,house,rules),rules);
            if(shooter.Rank>before)
                PushSound(rules.Row("AudioVisual")[shooter.Elite?"UpgradeEliteSound":"UpgradeVeteranSound"],(shooter.X,shooter.Y));
        }
        return true;
    }
}
#endif
