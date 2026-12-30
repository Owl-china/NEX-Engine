#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    internal float NextChargeAt;

    internal string? AssaultWeapon(BattleRules rules)
    {
        string? weapon=rules.Actor(ProfileType)["Secondary"];
        return weapon!=null && rules.Row(rules.Row(weapon)["Warhead"]).Has("ElectricAssault")?weapon:null;
    }

    public bool IsCharging(Structure target) =>
        target.Owner==Owner && BattleRules.Active is {WeaponDefenses:true} rules &&
        rules.Site(target.Type)?.Data.Has("Overpowerable")==true &&
        rules.Defense.Has("TeslaCharging",true) && AssaultWeapon(rules)!=null;
}

public sealed partial class GameWorld
{
    public static int ArmorFor(Structure building) =>
        building.MissionArmor??(BattleRules.Active is {} rules && rules.Options.Has("BuildingArmor",true) && rules.Site(building.Type) is {} site
            ? site.Armor : (int)Abilities.Number("BuildingArmor",7));

    internal static float ArmorModifier(IDamageable target,WarheadRule? warhead) => target switch
    {
        Unit u => u.DamageMultiplierFor(warhead),
        Structure b => warhead==null?1:b.MissionHead(warhead).ModifierFor(ArmorFor(b)),
        _ => 1
    };

    private static bool AirborneTarget(IDamageable? target) =>
        target is Unit {IsAirTarget:true, IsLoaded:false} flight && (flight.HasJetpack || flight.IsAirborne || flight.IsMissileBody);
    private static float BlastFactor(BattleRules rules,WarheadRule head,float distance)
    {
        float edge=rules.Row(head.Name).Value("PercentAtMax",0,0);
        return head.CellSpread<=0 ? 1 : 1-(1-edge)*Math.Min(1,distance/head.CellSpread);
    }

    private void SplashSites(Shell shell,IDamageable? direct,WarheadRule head,BattleRules rules)
    {
        if(!rules.Defense.Has("SplashBuildings",true) || AirborneTarget(direct))return;
        foreach(var b in _structures)
        {
            if(b.IsDead || b==direct || b==shell.Originator)continue;
            float d=DistanceToStructure(shell.TargetX,shell.TargetY,b);
            if(d>head.CellSpread)continue;
            float damage=shell.Damage*BlastFactor(rules,head,d)*ArmorModifier(b,head);
            if(damage<=0)continue;
            DamageUnit(b,damage,shell.Originator??shell.Shooter,DamageOrigin.FromShell(shell,true));
            if(b.IsDead)AwardKill(shell.Shooter,b);
        }
    }

    /// <summary>Only units in range with the ElectricAssault warhead power a coil.
    /// Charger counts do not change the house's actual total power.</summary>
    private bool SeekAdjacentCoil(Unit u)
    {
        if(u.IsLoaded || u.IsVehicle || u.Target!=null || BattleRules.Active is not {WeaponDefenses:true} rules ||
           !rules.Defense.Has("TeslaCharging",true) || !rules.Defense.Has("AutoCharge",true) ||
           u.AssaultWeapon(rules) is not {} weapon || WeaponRules.Get(weapon)?.Range is not {} range)return false;
        foreach(var site in _structures)
        {
            if(site.Owner!=u.Owner || site.IsDead || site.IsUnderConstruction || site.IsPacking ||
               rules.Site(site.Type)?.Data.Has("Overpowerable")!=true)continue;
            float x=u.X-site.CenterX,y=u.Y-site.CenterY;
            if(x*x+y*y>range*range)continue;
            u.Attack(site);
            return u.Target==site;
        }
        return false;
    }

    private int TeslaChargers(Structure tower,BattleRules rules)
    {
        if(!rules.Defense.Has("TeslaCharging",true)) return 0;
        int count=0;
        foreach(var u in _units)
        {
            if(u.Owner!=tower.Owner || u.IsVehicle || u.Suspended || u.IsLoaded || u.IsDead ||
                u.Target!=tower || u.AssaultWeapon(rules) is not {} name ||
                WeaponRules.Get(name) is not {Range:{} range,Cooldown:{} cooldown} weapon)continue;
            float dx=u.X-tower.CenterX,dy=u.Y-tower.CenterY;
            if(dx*dx+dy*dy>range*range)continue;
            count++;
            if(MatchSeconds<u.NextChargeAt)continue;
            u.NextChargeAt=MatchSeconds+cooldown;
            var bolt=new Shell(u.X,u.Y,0,0,tower,shooter:u,warhead:WarheadRules.Get(weapon.Warhead))
                {FiredWeapon=name,Originator=u};
            PresentLaunch(bolt,u,Media.Report(name,null));
        }
        return count;
    }

    private void EngageSite(Structure source,OriginalBuilding site,BattleRules rules)
    {
        string? name=site.Primary;
        if(name==null)return;
        bool powered=!site.Powered || HasPower(source.Owner);
        if(site.Data.Has("Overpowerable"))
        {
            int charge=TeslaChargers(source,rules);
            if(!powered && charge<rules.Defense.Int("OfflineMinimum",2,1))return;
            if(charge>=(powered ? rules.Defense.Int("OnlineOverpower",1,1) : rules.Defense.Int("OfflineOverpower",3,1)))
                name=site.Secondary??name;
        }
        else if(!powered)return;
        if(WeaponRules.Get(name) is not {Range:>0,Damage:>0,Cooldown:>0} gun)return;
        var round=rules.Row(gun.Projectile);
        var head=WarheadRules.Get(gun.Warhead);
        bool aa=round.Has("AA"),ag=round.Has("AG",true);
        float near=gun.Range.Value*gun.Range.Value,blind=gun.MinimumRange*gun.MinimumRange;
        IDamageable? victim=null;
        void Consider(IDamageable target)
        {
            float dx=target.CenterX-source.CenterX,dy=target.CenterY-source.CenterY;
            float d=dx*dx+dy*dy;
            if(d>near || d<blind || ArmorModifier(target,head)<=0 ||
                head!=null && (target is Structure site?site.MissionHead(head):head)
                    .AgainstTier(target is Unit enemy?enemy.ArmorTier:ArmorFor((Structure)target))<=rules.GuardThreshold)return;
            victim=target;
            near=d;
        }
        foreach(var u in _units)
        {
            if(u.IsDead||u.Owner==source.Owner||u.IsLoaded||u.IsSubmerged||
               CampaignNeutralCeaseFire && u.Owner==NeutralOwner||
               (AirborneTarget(u) ? !aa || gun.MaxAltitude is {} max && u.Altitude>max : !ag)||
               Concealed(u,source.Owner)||IsHiddenByGap(u))continue;
            Consider(u);
        }
        if(ag && victim==null && rules.Defense.Has("AttackBuildings",true))
            foreach(var b in _structures)
                if(!b.IsDead && b.Owner!=source.Owner && (!CampaignActive || b.Owner!=NeutralOwner)
                    && !BuildingCatalog.IsWall(b.Type))Consider(b);
        if(victim==null)return;
        source.AimX=victim.CenterX; source.AimY=victim.CenterY; source.LastAim=MatchSeconds;
        bool prism=string.Equals(site.Id,rules.General["PrismType"],StringComparison.OrdinalIgnoreCase);
        if(source.DefenseCooldown>0)
        {
            if(prism && source.DefenseCooldown<=Media.Number("TowerChargeSeconds",.55f,3) && _charged.Add(source))
                PushSound(Media.Setting("TowerSound"),(source.CenterX,source.CenterY));
            return;
        }
        source.DefenseCooldown=gun.Cooldown.Value;
        float x=source.CenterX,y=source.CenterY,damage=gun.Damage.Value;
        var projectile=ProjectileRules.Get(gun.Projectile);
        bool instant=prism || round.Has("Inviso") || round.Has("Invisible");
        bool fixedImpact=projectile?.Kind==ProjectileKind.Arcing;
        float duration=instant ? 0 : Math.Max(rules.Defense.Value("MinTravelSeconds",.18f,0,5),
            MathF.Sqrt(near)/Math.Max(.01f,projectile?.Speed??45));
        var port=Media.FirePort(source,victim.CenterX,victim.CenterY,Media.Weapon(name),firing:true,
            siteSecondary:name!=site.Primary&&name==site.Secondary);
        if(prism)damage*=PrismSupport(source,site,rules,port);
        var shell=new Shell(x,y,damage,duration,fixedImpact?null:victim,projectile:projectile,warhead:head)
            {FiredWeapon=name,Originator=source,TargetX=victim.CenterX,TargetY=victim.CenterY};
        PresentLaunch(shell,source,Media.Report(name,WeaponSounds.ForStructure(source.Type)),
            visualTarget:victim,origin:port,flash:!prism,beam:!prism);
        if(!instant) { _shells.Add(shell); return; }
        if(prism)
        {
            _prismRays.Add(new(source,victim.CenterX,victim.CenterY,MatchSeconds,false)
                {From=port,To=shell.Visual!.Value.To});
            if(!_charged.Remove(source))PushSound(Media.Setting("TowerSound"),(x,y));
        }
        PresentImpact(shell);
        DamageUnit(victim,damage*ArmorModifier(victim,head),source,
            new DamageOrigin(DeathCause.Defense,(x,y),Warhead:head?.Name));
        if(head is {CellSpread:>0})
        {
            bool indexed=false;
            ApplySplash(shell,victim,head,ref indexed);
        }
    }

    private float PrismSupport(Structure source,OriginalBuilding site,BattleRules rules,FirePoint emitter)
    {
        int count=0,limit=rules.General.Int("PrismSupportMax",8,0);
        if(limit==0 || WeaponRules.Get(site.Secondary) is not {Range:>0} support)return 1;
        float radius=support.Range.Value;
        foreach(var tower in _structures)
        {
            if(tower==source || tower.Type!=source.Type || tower.Owner!=source.Owner ||
                !IsOperational(tower) || tower.DefenseCooldown>0 || _erasing.ContainsKey(tower))continue;
            float dx=tower.CenterX-source.CenterX,dy=tower.CenterY-source.CenterY;
            if(dx*dx+dy*dy>radius*radius)continue;
            tower.DefenseCooldown=rules.General.Frames("PrismSupportDelay",45);
            _prismRays.Add(new(tower,source.CenterX,source.CenterY,MatchSeconds,true)
                {From=Media.FirePort(tower,source.CenterX,source.CenterY,Media.Weapon(site.Secondary),firing:true,siteSecondary:true),To=emitter});
            if(!_charged.Remove(tower))PushSound(Media.Setting("TowerSound"),(tower.CenterX,tower.CenterY));
            if(++count>=limit)break;
        }
        // VERA building_missions.rs support_multiplier uses an 8-bit fractional part.
        return MathF.Truncate((1+count*rules.General.Value("PrismSupportModifier",1.5f,0))*256)/256;
    }
}
#endif
