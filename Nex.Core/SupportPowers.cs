#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nex.Core;

public sealed partial class GameWorld
{
    public static RuleRow? SupportFor(string type)
    {
        if(BattleRules.Active is not {SuperWeapons:true} rules || rules.Site(type) is not {} site)return null;
        string? key=site.Data["SuperWeapon"];
        if(!IsSuperWeaponStructure(type))
        {
            if(!rules.Support.Has("SharedPowers",true))return null;
            if(rules.Support["AmericanField"] is {} id && rules.FindCode(id) is {} field && field.Type==type)
                key=field.Data["SuperWeapon"];
        }
        return key==null?null:rules.Row(key);
    }

    public bool GrantsSupport(Structure s)
    {
        if (!AllowSuperWeapons && IsSuperWeaponStructure(s.Type)) return false;
        if(s.IsDead || s.IsUnderConstruction || s.IsPacking || _erasing.ContainsKey(s)) return false;
        var action=SupportFor(s.Type)?["Type"];
        if(action=="AmerParaDrop" && BattleRules.Active is {} rules &&
            Enum.TryParse<Faction>(rules.Support["AmericanSide"],true,out var faction))
            return FactionOf(s.Owner)==faction;
        return action!=null || IsSuperWeaponStructure(s.Type);
    }

    public bool SupportPowered(Structure s) => !s.Disconnected && (SupportFor(s.Type)?.Has("IsPowered",true)==false || HasPower(s.Owner));

    private readonly Dictionary<(int Owner,string Action),Structure> _supportSources=new();

    private void UpdateSupportPowers(float dt)
    {
        // One charge per action and house. Duplicate sources mirror the highest progress.
        _supportSources.Clear();
        foreach(var s in _structures)
        {
            if(!GrantsSupport(s) || SupportFor(s.Type)?["Type"] is not {} action)continue;
            var key=(s.Owner,action);
            if(!_supportSources.TryGetValue(key,out var other) || s.SuperWeaponCharge>other.SuperWeaponCharge)
                _supportSources[key]=s;
        }
        foreach(var s in _supportSources.Values)
        {
            if(s.IsSuperWeaponReady || !SupportPowered(s))continue;
            float seconds=SuperWeaponChargeSecondsFor(s.Type);
            s.AdvanceSuperWeapon(seconds<=0 ? 1 : dt/seconds);
        }
        foreach(var s in _structures)
        {
            if(!GrantsSupport(s) || SupportFor(s.Type)?["Type"] is not {} action)continue;
            if(_supportSources.TryGetValue((s.Owner,action),out var primary)&&s!=primary)s.CopyCharge(primary);
        }
    }

    private void ClearHouseCharge(Structure source)
    {
        var action=SupportFor(source.Type)?["Type"];
        if(action==null){source.ResetSuperWeapon();return;}
        foreach(var s in _structures)
            if(s.Owner==source.Owner && SupportFor(s.Type)?["Type"]==action)s.ResetSuperWeapon();
    }

    // Integer cell radius used by the simulation, targeting overlay and text.
    public static int SupportCellRadius(string type) =>
        (int)(SupportFor(type)?.Value("Range",1.4f,0,100) ?? SuperWeaponRadiusFor(type));

    public static int SupportCellWidth(string type) => 2*SupportCellRadius(type)+1;

    private static bool InSquare(float cx,float cy,float x,float y,int r) =>
        Math.Abs((int)x-(int)cx)<=r && Math.Abs((int)y-(int)cy)<=r;
    private static bool InSquare(Structure s,float x,float y,int r) =>
        s.X<=(int)x+r && s.X+s.Width>(int)x-r && s.Y<=(int)y+r && s.Y+s.Height>(int)y-r;
    private static bool Organic(Unit u,BattleRules rules) => !u.IsVehicle || rules.Actor(u.ProfileType).Has("Organic");

    private void ProtectSite(Structure site,float seconds,bool shield)
    {
        _charges.RemoveAll(c=>c.Target==site);
        ApplyInvulnerability(site,seconds,curtain:!shield);
    }

    private bool ProtectArea(Structure source,float x,float y,BattleRules rules,bool shield)
    {
        var config=SupportFor(source.Type)!;
        int r=SupportCellRadius(source.Type);
        float seconds=shield ? rules.General.Frames("ForceShieldDuration") : rules.Combat.Frames("IronCurtainDuration");
        bool anyOwner=!shield && rules.Support.Has("CurtainAllSides",true);
        if(!shield)
        {
            foreach(var u in _units)
            {
                if(u.IsDead||u.IsLoaded||AirborneTarget(u)||!anyOwner && u.Owner!=source.Owner||
                    !InSquare(x,y,u.X,u.Y,r))continue;
                if(rules.Support.Has("CurtainKillsOrganic",true) && Organic(u,rules))
                    DamageUnit(u,u.MaxHp,source);
                else
                {
                    ClearInfestation(u);
                    ApplyInvulnerability(u,seconds);
                }
            }
        }
        foreach(var b in _structures)
        {
            if(b.IsDead||!anyOwner&&b.Owner!=source.Owner)continue;
            if(shield ? DistanceToStructure(x,y,b)>rules.General.Value("ForceShieldRadius",4,0) : !InSquare(b,x,y,r))continue;
            ProtectSite(b,seconds,shield);
        }
        if(shield)
        {
            _blackoutUntil[source.Owner]=Math.Max(_blackoutUntil.GetValueOrDefault(source.Owner),
                MatchSeconds+rules.General.Frames("ForceShieldBlackoutDuration"));
            PushSound(config["StartSound"],(x,y));
        }
        if (shield) _effects.Add(new Effect(EffectKind.ChronoIn,x,y,SuperWeaponRadiusFor(source.Type),1));
        else CurtainPulse(source,x,y,SuperWeaponRadiusFor(source.Type));
        return true;
    }

    public bool RequiresChronoSource(Structure source) =>
        source.Type==BuildingCatalog.Chronosphere && BattleRules.Active is {SuperWeapons:true} rules &&
        rules.Support.Has("ChronoTwoClicks",true) && !(Avionics!=null && rules.Support.Has("PreserveAvionicsSelection",true));

    public bool CanTargetChrono(Structure source,float sx,float sy)
    {
        if(!IsInside(sx,sy))return false;
        int radius=SupportCellRadius(source.Type);
        foreach(var u in _units)
            if(!u.IsDead && !u.IsLoaded && !AirborneTarget(u) && InSquare(sx,sy,u.X,u.Y,radius))return true;
        return false;
    }

    public bool FireChronoFrom(Structure source,float sx,float sy,float x,float y)
    {
        if(BattleRules.Active is not {SuperWeapons:true} rules || source.Type!=BuildingCatalog.Chronosphere ||
            !GrantsSupport(source) || !source.IsSuperWeaponReady || !SupportPowered(source) ||
            !CanTargetChrono(source,sx,sy) || !IsInside(x,y)) return false;
        int radius=SupportCellRadius(source.Type);
        int dx=(int)x-(int)sx,dy=(int)y-(int)sy;
        foreach(var u in _units)
        {
            if(u.IsDead||u.IsLoaded||AirborneTarget(u)||!InSquare(sx,sy,u.X,u.Y,radius))continue;
            if(ChronoKills(source,u,rules))continue;
            float tx=u.X+dx,ty=u.Y+dy;
            if(!IsInside(tx,ty))continue;
            if(!CanStandAt(u,tx,ty))
            {
                if((TerrainAt((int)tx,(int)ty)==TerrainType.Water)!=u.IsNaval)DamageUnit(u,u.MaxHp,source);
                continue;
            }
            TransferUnit(source,u,tx,ty);
        }
        PowerDischarged(source);
        ClearHouseCharge(source);
        TriggerOverlay(OverlayTrigger.Skill,source.Type,x,y);
        return true;
    }

    private bool ChronoKills(Structure source,Unit u,BattleRules rules)
    {
        if(!rules.Support.Has("ChronoKillsOrganic",true)||!Organic(u,rules)||
            rules.Actor(u.ProfileType).Has("Teleporter"))return false;
        DamageUnit(u,u.MaxHp,source);
        return true;
    }

    private bool LaunchSupport(Structure source,float x,float y,BattleRules rules)
    {
        var action=SupportFor(source.Type)?["Type"];
        bool fired=action switch
        {
            "IronCurtain"=>ProtectArea(source,x,y,rules,false),
            "ForceShield"=>ProtectArea(source,x,y,rules,true),
            "MultiMissile"=>FireNuclearMissile(source,x,y),
            "ChronoSphere"=>FireChronosphere(source,x,y),
            "LightningStorm"=>FireWeatherStorm(source,x,y),
            "AmerParaDrop" or "SpyPlane"=>LaunchOverflight(source,x,y,rules,action),
            _=>false
        };
        if(fired)
        {
            ClearHouseCharge(source);
            TriggerOverlay(OverlayTrigger.Skill,source.Type,x,y);
        }
        return fired;
    }

    private void DamageArea(int owner,float x,float y,float damage,string? name,WarheadRule head,
        DeathCause cause,IDamageable? attacker,BattleRules rules,bool allSides)
    {
        float spread=head.CellSpread;
        var hit=new DamageOrigin(cause,(x,y),name,head.Name);
        foreach(var u in _units)
        {
            if(u.IsDead || u.IsLoaded || !allSides&&u.Owner==owner || AirborneTarget(u))continue;
            float dx=u.X-x,dy=u.Y-y;
            float d=MathF.Sqrt(dx*dx+dy*dy);
            if(d>spread)continue;
            DamageUnit(u,damage*ArmorModifier(u,head)*BlastFactor(rules,head,d),attacker,hit);
            if(u.IsDead)AwardKill(attacker as Unit,u);
        }
        foreach(var b in _structures)
        {
            if(b.IsDead || b==attacker || !allSides&&b.Owner==owner)continue;
            float d=DistanceToStructure(x,y,b);
            if(d>spread)continue;
            float amount=damage*ArmorModifier(b,head)*BlastFactor(rules,head,d);
            if(BuildingCatalog.IsWall(b.Type)&&rules.Row(head.Name).Has("WallAbsoluteDestroyer"))amount=b.MaxHp;
            DamageUnit(b,amount,attacker,hit);
            if(b.IsDead)AwardKill(attacker as Unit,b);
        }
    }

    private bool NuclearPayload(int owner,float x,float y,string? name,float factor,Structure? source,BattleRules rules)
    {
        if(name==null || WeaponRules.Get(name) is not {Damage:{} amount} gun ||
            WarheadRules.Get(gun.Warhead) is not {} head)return false;
        float damage=amount*factor;
        float radius=head.CellSpread;
        // Reactor explosions retain their own media. Only a launched payload owns the new cloud.
        if(source==null) NuclearFlash(owner,x,y,radius);
        bool visual=PresentExplosion(new(x,y),radius*2,damage,name,head,powerLayer:source==null);
        if(!visual)_effects.Add(new Effect(EffectKind.Explosion,x,y,radius*2,2.2f){PowerLayer=source==null});
        _effects.Add(new Effect(EffectKind.Explosion,x,y,radius,1.4f)
            {PowerLayer=source==null,NoSprite=visual,Anchor=visual?new FirePoint(x,y):null});
        DamageArea(owner,x,y,damage,name,head,DeathCause.Nuclear,source,rules,rules.Support.Has("BlastAllSides",true));
        Contaminate(x,y,radius,rules.Row(name).Int("RadLevel",0,0),owner);
        return true;
    }

    private void SiteExplosion(Structure site)
    {
        if(BattleRules.Active is not {SuperWeapons:true} rules || !rules.Support.Has("ReactorExplosion",true) ||
           rules.Site(site.Type)?.Data is not {} row || !row.Has("Explodes") || row["DeathWeapon"] is not {} bomb)return;
        NuclearPayload(site.Owner,site.CenterX,site.CenterY,bomb,row.Value("DeathWeaponDamageModifier",1,0),site,rules);
    }

    partial void Contaminate(float x,float y,float radius,int level,int owner);
    partial void ClearInfestation(Unit target);
}
#endif
