#if NEX_BETA
using System;
using System.Globalization;
using System.IO;

namespace Nex.Core;

// 同一份 INI 供正常对局和未安装原版资料时的初始化使用。只在装载规则时解析。
internal sealed class RankSteps
{
    internal readonly record struct Step(string Name,int Count,float Damage,float Reload);
    private readonly Step[] _steps;
    private RankSteps(Step[] steps) => _steps=steps;
    public int Last => _steps.Length-1;
    public Step this[int i] => _steps[Math.Clamp(i,0,Last)];
    public static RankSteps Active => BattleRules.Active?.Promotions ?? Defaults.Value;
    private static readonly Lazy<RankSteps> Defaults=new(() =>
    {
        using var source=new StreamReader(typeof(RankSteps).Assembly.GetManifestResourceStream("Nex.TrainingDefaults.ini")!);
        var row=UnitRules.ParseSections(source.ReadToEnd())["NexVeterancy"];
        return Parse(row["RankSteps"]) ?? throw new InvalidDataException("打包的 RankSteps 无效");
    });
    internal static RankSteps Read(RuleRow row) => Parse(row["RankSteps"]) ?? Defaults.Value;

    private static RankSteps? Parse(string? text)
    {
        if(string.IsNullOrWhiteSpace(text))return null;
        var entries=text.Split(',',StringSplitOptions.TrimEntries);
        var steps=new Step[entries.Length];
        static bool Factor(string s,out float f) => float.TryParse(s,NumberStyles.Float,
            CultureInfo.InvariantCulture,out f) && float.IsFinite(f) && f>0;
        for(int i=0;i<steps.Length;i++)
        {
            var part=entries[i].Split(':',StringSplitOptions.TrimEntries);
            if(part.Length!=4 || part[0].Length==0 || !int.TryParse(part[1],NumberStyles.None,
                CultureInfo.InvariantCulture,out int count) || (i==0? count!=0:count<=steps[i-1].Count) ||
                !Factor(part[2],out var damage) || !Factor(part[3],out var reload))return null;
            steps[i]=new(part[0],count,damage,reload);
        }
        return new(steps);
    }
}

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
    public bool UsesExperience {get; private set;}
    public int RankCounter {get; private set;}
    public string RankName => RankSteps.Active[Rank].Name;
    public int NextRankCount => Rank>=CombatRankLimit?0:RankSteps.Active[Rank+1].Count;
    public float RankProgress
    {
        get
        {
            if(Rank>=CombatRankLimit)return 1;
            if(UsesExperience)return Math.Clamp(Experience-Rank,0,1);
            int start=RankSteps.Active[Rank].Count;
            return Math.Clamp((RankCounter-start)/(float)(NextRankCount-start),0,1);
        }
    }

    internal void SetupTraining()
    {
        if (BattleRules.Active is not {} rules || rules.Catalog.FindType(ProfileType)==null) return;
        SetGuardRange(rules);
        var actor=rules.Actor(ProfileType);
        OriginalRecovery=rules.Training.Has("SelfHeal",true);
        if (OriginalRecovery) ConfigureSelfHealing(actor.Has("SelfHealing"));
        OriginalTraining=true;
        UsesExperience=rules.Training.Has("CostExperience",true);
        CombatRankLimit=UsesExperience?rules.General.Int("VeteranCap",2,0,MaxRank):MaxRank;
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
        if(!UsesExperience){ RegisterKill();return; }
        Kills++;
        Experience=AwardExperience(Experience,points,cost,rules.General.Number("VeteranRatio",3,0),CombatRankLimit);
        ApplyTraining((int)Experience,rules);
    }

    private void ApplyTraining(int rank,BattleRules? rules)
    {
        if(rank<=Rank || rank>CombatRankLimit)return;
        Rank=rank;
        if(!UsesExperience)
        {
            var step=RankSteps.Active[rank];
            _rankDamageBonus=step.Damage;
            _rankCooldownBonus=step.Reload;
        }
        if(rules==null || !OriginalTraining){ ApplyWeaponForStance();return; }
        var actor=rules.Actor(ProfileType);
        var veteran=actor.List("VeteranAbilities");
        var elite=actor.List("EliteAbilities");
        bool Has(string ability) =>
            Array.Exists(veteran,x=>x.Equals(ability,StringComparison.OrdinalIgnoreCase)) ||
            Elite && Array.Exists(elite,x=>x.Equals(ability,StringComparison.OrdinalIgnoreCase));
        var general=rules.General;
        if(UsesExperience)
        {
            _rankDamageBonus=Has("FIREPOWER")?general.Value("VeteranCombat",1.1f,0):1;
            _rankCooldownBonus=Has("ROF")?general.Value("VeteranROF",.6f,.001f):1;
        }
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
        if (BattleRules.Active is not {} rules)return false;
        if (shooter.IsSpawned && !shooter.CanPromote && shooter.HomeCarrierId!=0 &&
            rules.Training.Has("ParentCredit",true))
        {
            foreach(var carrier in _units)
                if (carrier.Id==shooter.HomeCarrierId && carrier.Owner==shooter.Owner && !carrier.IsDead)
                { shooter=carrier;break; }
        }
        if(!shooter.OriginalTraining)return false;
        var config=rules.Training;
        if(!shooter.CanPromote || victim is not Unit && !(victim is Structure && config.Has("BuildingCredit",true)))
            return true;
        int before=shooter.Rank;
        if(!shooter.UsesExperience)shooter.RegisterKill();
        else
        {
            int points=victim is Unit killed ? CombatCost(killed,killed.Owner,rules)
                : rules.Site(((Structure)victim).Type)?.Data.Int("Cost",0,0)??0;
            int rank=(victim as Unit)?.Rank??0;
            int multiplier=rank==0?1:config.Int(rank==1?"VeteranValue":"EliteValue",rank==1?2:3,0,100);
            int house=config.Has("UseVictimPrice",true)?victim.Owner:shooter.Owner;
            shooter.Credit((long)points*multiplier,CombatCost(shooter,house,rules),rules);
        }
        if(shooter.Rank>before)
            PushSound(rules.Row("AudioVisual")[shooter.Elite?"UpgradeEliteSound":"UpgradeVeteranSound"],(shooter.X,shooter.Y));
        return true;
    }
}
#endif
