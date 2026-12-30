#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

[Flags]
internal enum TargetKind
{
    None=0, Infantry=1, Vehicle=2, Ship=4, Sub=8, Air=16, Building=32,
    Surface=Infantry|Vehicle|Ship|Building
}

// Values are the NavalTargeting indices in rulesmd.ini. Missing keeps local loadouts.
internal enum NavalMode { Missing=-1, NoSub, SecondarySub, OnlySub, SecondaryOrganic, Seal, Primary, NoWater, NavalPrimary }

// Tables are built once at rule load. Do not split strings or parse flags in target scans.
internal sealed class AbilityRule
{
    internal static readonly AbilityRule Empty = new(new(StringComparer.OrdinalIgnoreCase));
    private readonly Dictionary<string,string> values;
    internal readonly TargetKind Targets, Deployed, Demolish;
    internal readonly bool RoadHaul, Selectable, PreventAttackMove, Siege, CanAcquire, Detect, Immune, Crusher, Crushable, DeployedCrushable, Resistant, Open, Erase, Bite;
    internal readonly float AirBonus, Regeneration, JetHeight, PassengerBonus;
    internal readonly string? Support, Strike, Craft, OpenWeapon;
    internal readonly int Mode, Limit, Storage;
    internal readonly NavalMode NavalTarget;
    internal readonly bool NoLand;
    internal readonly bool? Combatant;
    internal readonly Dictionary<int,int> Turrets = new();

    internal AbilityRule(Dictionary<string,string> section)
    {
        values = section;
        Targets = Mask("Targets", TargetKind.Surface);
        int naval=(int)Number("NavalTargeting",-1);
        NavalTarget=naval is >=0 and <=7 ? (NavalMode)naval : NavalMode.Missing;
        NoLand=Number("LandTargeting")==1;
        Deployed = Mask("DeployTargets", Targets);
        Demolish = Mask("Demolish", TargetKind.None);
        Storage = (int)Number("Storage");
        RoadHaul = Flag("Harvester") && !Flag("Teleporter");
        Selectable = Flag("Selectable",true);
        PreventAttackMove = Flag("PreventAttackMove");
        Combatant = Text("IsSelectableCombatant") == null ? null : Flag("IsSelectableCombatant");
        Siege = Flag("IsSimpleDeployer") && Flag("DeployToLand") && Text("Secondary") != null;
        // Aquire 为原版拼写，同时兼容书写正确的本地配置。
        CanAcquire = Flag("CanPassiveAcquire", Flag("CanPassiveAquire", true));
        Detect = Flag("DetectDisguise");
        Immune = Flag("ImmuneToPsionics");
        Crusher = Flag("Crusher");
        Crushable = Flag("Crushable",true);
        DeployedCrushable = Flag("DeployedCrushable",Crushable);
        Resistant = Flag("OmniCrushResistant");
        Open = Flag("OpenTopped");
        Erase = Flag("Erase");
        Bite = Flag("LethalBite");
        AirBonus = Number("AirRangeBonus");
        Regeneration = Number("Regeneration");
        JetHeight = Number("JetHeight");
        PassengerBonus = Number("PassengerRangeBonus");
        Support = Text("SupportBuilding");
        Strike = Text("StrikeWeapon");
        Craft = Text("StrikeCraft");
        OpenWeapon = Text("OpenWeapon");
        Mode = (int)Number("IFVMode");
        Limit = (int)Number("SizeLimit",int.MaxValue/2);
        foreach (var key in section.Keys)
            if (key.EndsWith("TurretWeapon",StringComparison.OrdinalIgnoreCase))
                Turrets[(int)Number(key)] = (int)Number(key[..^6]+"Index");
    }

    internal string? Text(string key) => values.GetValueOrDefault(key);
    internal bool Flag(string key,bool fallback=false) =>
        UnitRules.TryParseFlag(values,key,out var b) ? b : fallback;
    internal float Number(string key,float fallback=0) =>
        UnitRules.TryParseFloat(values,key,out var n) && float.IsFinite(n) && n>=0 ? n : fallback;
    internal bool Contains(string key,string type) => Text(key)?.Split(',',StringSplitOptions.TrimEntries) is {} items
        && Array.Exists(items,v=>v.Equals(type,StringComparison.OrdinalIgnoreCase));
    private TargetKind Mask(string key,TargetKind fallback) =>
        Enum.TryParse<TargetKind>(Text(key),true,out var mask) ? mask : fallback;
}

internal static class AbilityRules
{
    internal static AbilityRule General { get; private set; } = AbilityRule.Empty;
    private static readonly Dictionary<string,AbilityRule> units = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,AbilityRule> weapons = new(StringComparer.OrdinalIgnoreCase);
    internal static AbilityRule? UnitFor(string type) => units.GetValueOrDefault(type);
    internal static AbilityRule? WeaponFor(string? name) => name==null ? null : weapons.GetValueOrDefault(name);
    internal static void Load(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("NexAbilities",out var general)) return;
        General = new(general);
        units.Clear();
        weapons.Clear();
        if (!General.Flag("Enabled")) return;
        foreach (var (name,section) in sections)
            if (section.TryGetValue("NexType",out var type)) units[type] = new(section);
            else if (section.ContainsKey("Targets") || section.ContainsKey("Erase") || section.ContainsKey("ShrapnelWeapon") || section.ContainsKey("PercentAtMax"))
                weapons[name] = new(section);
    }
}

public sealed partial class Unit
{
    internal AbilityRule? Ability { get; private set; }
    private AbilityRule? armament;
    public bool IsSelectableCombatant(bool fallback) => Ability?.Combatant ?? fallback;
    public bool HasJetpack => Ability is {JetHeight:>0};
    public bool IsLandedArtillery => IsManualLanded && IsHelicopter && Ability is { Siege: true };
    public bool IsAirTarget => IsAircraft && !IsLandedArtillery || HasJetpack;
    public bool SpyDisguised { get; set; }
    public bool Disabled { get; internal set; }
    public float PhaseDelay { get; internal set; }
    public bool BeingErased { get; internal set; }
    internal bool Suspended => Grappled || Disabled || BeingErased || PhaseDelay>0 || MovementControlled;
    internal bool Erases => Ability?.Erase==true || armament?.Erase==true;
    internal bool IsStrikeCraft { get; set; }
    internal bool Elite => Rank>=AbilityRules.General.Number("EliteRank",2);
    internal bool CashRaid;
    internal float NextRepairAt;
    public bool RepairsVehicles => IsIfv && Ability!=null && WeaponRules.Get(WeaponName)?.Damage<0;
    public bool CanRepair(Unit target) => RepairsVehicles && target!=this && target.Owner==Owner &&
        target.IsVehicle && !target.IsAirTarget && !target.IsLoaded && !target.IsDead && (target.Infested || target.Hp<target.MaxHp);
    internal float C4ReadyAt;
    internal string? PendingWeapon;
    internal float DamageBonus => _rankDamageBonus;
    public bool CanRepairBuilding => Ability?.Flag("RepairBuilding")==true;
    public bool CanDemolish(Unit victim) => Demolishes(victim);
    public bool CanLaunchAsw => (Ability==null || Ability.NavalTarget is NavalMode.SecondarySub or NavalMode.Missing)
        && UnitRules.Get(Type) is {Spawns:{Length:>0},Carrier:false};
    public bool HasStrikeGroup => Ability?.Craft!=null;
    internal TargetKind Category => IsAirTarget ? TargetKind.Air : IsSubmarine ? TargetKind.Sub :
        IsNaval ? TargetKind.Ship : IsVehicle ? TargetKind.Vehicle : TargetKind.Infantry;

    internal void InitializeAbilities()
    {
        Ability = AbilityRules.UnitFor(ProfileType);
        if (HasErasureWork) Wake(UnitWork.Eraser);
        if (Ability is not {} a) return;
        if (a.Detect) Wake(UnitWork.Detector);
        if (a.Text("Armor") is {} armor && UnitRules.TryParseArmorTier(armor,out var tier)) ConfigureArmor(tier);
        if (!IsVehicle)
        {
            CargoSize = Math.Max(1,(int)a.Number("Size",1));
            ConfigureSelfHealing(a.Regeneration == 0 && a.Flag("SelfHealing"));
        }
        if (a.Flag("Swim")) ConfigureHover(true);
        if (a.NavalTarget is NavalMode.Primary or NavalMode.SecondaryOrganic or NavalMode.OnlySub ||
            a.NavalTarget==NavalMode.Missing && a.Flag("CanDiveAttack"))
            ConfigureAntiSub(true,AntiSubOnly);
        else if (a.NavalTarget is NavalMode.NoSub or NavalMode.NoWater or NavalMode.SecondarySub)
            ConfigureAntiSub(false,AntiSubOnly);
        if (!a.Flag("Trainable",true)) ConfigurePromotion(false);
        if (HasJetpack)
        {
            Altitude = a.JetHeight;
            TerrainProbe = null;
            BlockedByUnit = null;
        }
        if (IsIfv) RefreshIfvMode();
        else if (!IsAircraft) ApplyAbilityWeapon();
    }

    internal string? AntiAirName { get; private set; }

    // 只在生成或晋升时解析一次。弹体、弹头、音效及出膛表现共用这个名字。
    internal void BindAntiAir(string? name)
    {
        if (WeaponRules.Get(name) is not { Damage: > 0f, Range: > 0f } gun) return;
        AntiAirName = name;
        ConfigureAntiAirWeapon(gun.Range.Value, gun.Damage.Value, gun.Cooldown ?? AttackCooldown,
            ProjectileRules.Get(gun.Projectile), WarheadRules.Get(gun.Warhead), gun.MaxAltitude);
    }

    internal string? RankedWeapon(string slot, string eliteSlot) =>
        (Elite ? Ability?.Text(eliteSlot) : null) ?? Ability?.Text(slot);

    private bool ApplyAbilityWeapon()
    {
        if (Ability is not {} a) return false;
        string key = IsDeployed || IsLandedArtillery ? "Secondary" : "Primary";
        if (IsIfv)
        {
            int mode = CargoCount>0 ? Cargo[0].Ability?.Mode ?? (int)a.Number("Mode."+Cargo[0].Type) : 0;
            key = "Weapon"+(mode+1);
            IfvMode = a.Turrets.GetValueOrDefault(mode);
        }
        string? name = RankedWeapon(key,"Elite"+key);
        if (WeaponRules.Get(name) is not {Damage:{} damage, Range:{} range, Cooldown:{} cooldown} w)
            return false;
        if (!IsAircraft && a.Flag("AntiAirSecondary"))
            BindAntiAir(RankedWeapon("Secondary","EliteSecondary"));
        ConfigureWeaponName(name);
        armament = AbilityRules.WeaponFor(name);
        if (HasErasureWork) Wake(UnitWork.Eraser);
        AttackRange = Math.Max(0,range);
        AttackDamage = Math.Max(0, Elite ? w.EliteDamage ?? damage : damage)*_rankDamageBonus;
        AttackCooldown = Math.Max(.05f,cooldown*_rankCooldownBonus);
        ConfigureSalvo(w.Burst);
        ConfigureWeapon(ProjectileRules.Get(w.Projectile),
            WarheadRules.Get(Elite ? w.EliteWarhead ?? w.Warhead : w.Warhead));
        ConfigureAttackAltitude(w.MaxAltitude);
        _attackTimer = Math.Min(_attackTimer,AttackCooldown);
        if (AttackDamage<=0) CancelAttack();
        return true;
    }

    internal bool CanCrush(Unit victim)
    {
        if (victim.IsAirTarget || victim.IsNaval) return false;
        if (victim.IsVehicle) return RamsTargets && victim.Ability?.Resistant!=true;
        if (Ability is {Crusher:false} && !RamsTargets) return false;
        return victim.Ability is not {} a || (victim.IsDeployed ? a.DeployedCrushable : a.Crushable);
    }

    internal bool Demolishes(Unit victim) => Ability is {} a && (a.Demolish & victim.Category)!=0;
    // A transport can cross the coast. Check its current cell, independent of visual swimming effects.
    internal bool WaterTarget => IsSubmarine || (IsHovering && TerrainProbe!=null
        ? TerrainProbe.IsWaterTargetCell(X,Y) : IsNaval);

    internal bool PermitsSurface(bool water) => Ability is not {} a ||
        a.NavalTarget!=NavalMode.OnlySub && (water ? a.NavalTarget!=NavalMode.NoWater : !a.NoLand);

    public bool CanTargetStructure(Structure target) => !AirTargetsOnly && !TargetsInfantryOnly && Allows(target);

    internal bool Allows(IDamageable target)
    {
        if (Ability==null) return true;
        if (target is GroundTarget || HeadingForService(target)) return true;
        if (target is Structure site && (IsCharging(site) || Designator(site)!=null)) return true;
        if (target is Unit {AttachedBomb:true,IsLoaded:false} && CanDisarm) return true;
        if (IsIfv && AttackDamage<=0) return target is Unit ally && CanRepair(ally);
        if (target is Unit other)
        {
            if (other.IsLoaded || (IsMindController && other.Ability?.Immune==true)) return false;
            if (other.IsSubmerged && !CanHitSubmarines) return false;
        }
        TargetKind kind = target is Unit u ? u.Category : TargetKind.Building;
        if (kind==TargetKind.Sub && target is Unit {IsSubmerged:false}) kind |= TargetKind.Ship;
        if (IsStrikeCraft && kind==TargetKind.Air) return false;
        if (kind!=TargetKind.Air)
        {
            if (Ability.NavalTarget==NavalMode.OnlySub)
            {
                if (target is not Unit {IsSubmarine:true}) return false;
            }
            else if (Ability.NoLand || Ability.NavalTarget is NavalMode.Primary or NavalMode.NoWater)
            {
                bool water=target is Unit afloat ? afloat.WaterTarget :
                    target is Structure b && BattleRules.For(b.Type)?.Naval==true;
                if (!PermitsSurface(water)) return false;
                // NavalTargeting=5 uses the ship weapon against naval structures as well.
                if (water && Ability.NavalTarget==NavalMode.Primary) kind|=TargetKind.Ship;
            }
        }
        var mask = armament?.Targets ?? (IsDeployed ? Ability.Deployed : Ability.Targets);
        return (mask & kind)!=0;
    }

    internal bool CanFireFrom(IDamageable target)
    {
        if (IsDead || AttackDamage<=0 || IsInfiltrator || IsMindController || Erases || Suspended) return false;
        if (HasC4 && target is Structure || target is Unit ship && Demolishes(ship)) return false;
        if (BattleRules.Active is {} rules && rules.Intel.Has("TransportWeaponRules",true) &&
            !rules.Row(OpenSeatWeapon()??WeaponName).Has("FireInTransport",true)) return false;
        if (Ability?.OpenWeapon is {} open && WeaponRules.Get(open)!=null)
            return target is not Unit {IsSubmerged:true} && (Ability.Deployed &
                (target is Unit u ? u.Category : TargetKind.Building))!=0;
        return Allows(target) && (target is not Unit victim || CanTargetUnit(victim));
    }

    internal void GrantVeterancy()
    {
        if (Rank!=0 || !CanPromote) return;
        if(CombatRankLimit<1)return;
        if(UsesExperience)Experience=1;
        RankCounter=RankSteps.Active[1].Count;
        ApplyTraining(1,BattleRules.Active);
    }
}
#endif
