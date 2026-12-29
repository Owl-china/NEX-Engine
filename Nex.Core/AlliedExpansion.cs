#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    public const float PrismRange = 8f;
    public const float CannonBlindZone = 3f;
    public const float CannonRange = 15f;
    public const float PatriotRange = 12f;
    private const float WeaponTicks = 15f;
    public sealed record PrismRay(Structure Source, float X,float Y,float At,bool Support)
    {
        public FirePoint From {get;init;}
        public FirePoint To {get;init;}
    }
    private readonly List<PrismRay> _prismRays = new();
    public IReadOnlyList<PrismRay> PrismRays => _prismRays;
    private static readonly ProjectileRule HeavyShell = new()
        { Name="GrandCannonBall", Kind=ProjectileKind.Arcing, ArcHeight=3.5f, Speed=13 };
    private static readonly WarheadRule HeavySplash = new() { Name="GrandCannonWH", CellSpread=2f };
    private static readonly ProjectileRule PatriotMissile = new()
        { Name="AAHeatSeeker", Kind=ProjectileKind.Missile, Homing=true, Trail=true, Speed=19 };

    private readonly HashSet<Structure> _charged=new();
    private void UpdateAlliedSites(float dt)
    {
        foreach(var s in _structures)if(s.IsDead)_charged.Remove(s);
        for(int i=_prismRays.Count-1;i>=0;i--)
            if(MatchSeconds-_prismRays[i].At>Media.Number("TowerSeconds",.22f,3))_prismRays.RemoveAt(i);
        foreach(var s in _structures)
        {
            if(s.IsDead||s.IsUnderConstruction)continue;
            if(BattleRules.Active is {WeaponDefenses:true} rules && rules.Site(s.Type)!=null)continue;
            if(s.Type is BuildingCatalog.PrismTower or BuildingCatalog.GrandCannon or BuildingCatalog.Patriot)
                s.DefenseCooldown=Math.Max(0f,s.DefenseCooldown-dt);
        }
    }

    private void EngageAlliedDefense(Structure source)
    {
        bool prism=source.Type==BuildingCatalog.PrismTower,aa=source.Type==BuildingCatalog.Patriot;
        if(!HasPower(source.Owner))return;
        float range=prism?PrismRange:aa?PatriotRange:CannonRange;
        float nearest=range*range;
        IDamageable? target=null;
        void Consider(IDamageable candidate)
        {
            float dx=candidate.CenterX-source.CenterX,dy=candidate.CenterY-source.CenterY;
            float d=dx*dx+dy*dy;
            if(d>nearest || (!prism&&!aa&&d<CannonBlindZone*CannonBlindZone))return;
            nearest=d;target=candidate;
        }
        foreach(var u in _units)
        {
            if(u.IsDead||u.Owner==source.Owner||u.IsLoaded||u.IsAirborne!=aa||u.IsSubmerged||
                Concealed(u,source.Owner)||IsHiddenByGap(u))continue;
            Consider(u);
        }
        if(!aa&&target==null)
            foreach(var building in _structures)
                if(!building.IsDead && building.Owner!=source.Owner && !BuildingCatalog.IsWall(building.Type))
                    Consider(building);
        if(target==null)return;
        source.AimX=target.CenterX;source.AimY=target.CenterY;source.LastAim=MatchSeconds;
        if(prism&&source.DefenseCooldown>0&&source.DefenseCooldown<=Media.Number("TowerChargeSeconds",.55f,3)&&
            _charged.Add(source))
            PushSound(Media.Setting("TowerSound"),(source.CenterX,source.CenterY));
        if(source.DefenseCooldown>0)return;
        float x=source.CenterX,y=source.CenterY;
        if(prism)
        {
            string? weapon=Media.DefenseWeapon(source.Type);
            var emitter=Media.FirePort(source,target.CenterX,target.CenterY,Media.Weapon(weapon),firing:true);
            int count=0;
            foreach(var tower in _structures)
            {
                if(tower==source||tower.IsDead||tower.IsUnderConstruction||tower.Owner!=source.Owner||
                   tower.Type!=BuildingCatalog.PrismTower||tower.DefenseCooldown>0)continue;
                float dx=tower.CenterX-x,dy=tower.CenterY-y;
                if(dx*dx+dy*dy>PrismRange*PrismRange)continue;
                tower.DefenseCooldown=45f/WeaponTicks;
                _prismRays.Add(new(tower,x,y,MatchSeconds,true)
                    {From=Media.FirePort(tower,x,y,Media.Weapon(weapon),firing:true),To=emitter});
                if(!_charged.Remove(tower))PushSound(Media.Setting("TowerSound"),(tower.CenterX,tower.CenterY));
                if(++count==8)break;
            }
            source.DefenseCooldown=45f/WeaponTicks;
            var pulse=new Shell(x,y,120,0,target,warhead:WarheadRules.Get(WeaponRules.Get(weapon)?.Warhead))
                {FiredWeapon=weapon,Originator=source};
            PresentLaunch(pulse,source,origin:emitter,flash:false,beam:false);
            _prismRays.Add(new(source,target.CenterX,target.CenterY,MatchSeconds,false)
                {From=emitter,To=pulse.Visual!.Value.To});
            DamageUnit(target,120f+count*200f*1.5f,source,new DamageOrigin(DeathCause.Defense));
            if(!_charged.Remove(source) && count==0)PushSound(Media.Setting("TowerSound"),(x,y));
            PushSound(Media.Report("PrismShot","PrismTowerAttack"),(x,y));
            PresentImpact(pulse);
            return;
        }
        var shot=aa?PatriotMissile:HeavyShell;
        source.DefenseCooldown=(aa?55f:120f)/WeaponTicks;
        // 以占地中心的地格为基准，按等距投影把炮口推到炮管末端。
        float offset=(aa?.28f:1.75f)/Math.Max(.01f,MathF.Sqrt(nearest));
        x+=(target.CenterX-x)*offset-.5f;
        y+=(target.CenterY-y)*offset-.5f;
        _shells.Add(new Shell(x,y,aa?75:150,Math.Max(.18f,MathF.Sqrt(nearest)/shot.Speed),
            aa?target:null,projectile:shot,warhead:aa?null:HeavySplash)
            {Originator=source,TargetX=target.CenterX,TargetY=target.CenterY,FiredWeapon=aa?"RedEye2":"GrandCannonWeapon"});
        PresentLaunch(_shells[^1],source,aa?"PatriotAttack":"GrandCannonAttack",visualTarget:target);
    }
}
#endif
