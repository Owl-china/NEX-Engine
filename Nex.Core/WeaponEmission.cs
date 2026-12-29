#if NEX_BETA
using System;
using System.Collections.Generic;
namespace Nex.Core;

public sealed partial class GameWorld
{
    public readonly record struct LightRay(FirePoint From,FirePoint To,int Owner,float At,float Life,
        bool Fragment,WeaponBeam Beam)
    {
        public float X=>From.X;
        public float Y=>From.Y;
        public float U=>To.X;
        public float V=>To.Y;
    }
    private readonly List<LightRay> _lightRays=new();
    public IReadOnlyList<LightRay> LightRays=>_lightRays;

    // Physical coordinates stay on Shell. The presentation snapshot survives a weapon swap,
    // a promotion, a moving platform, and the death/despawn of either participant.
    private void PresentLaunch(Shell shell,IDamageable platform,string? sound=null,int index=0,int count=1,
        int passenger=-1,IDamageable? visualTarget=null,FirePoint? origin=null,bool flash=true,bool beam=true)
    {
        var target=visualTarget??shell.Target;
        bool aa=false;
        string? id=shell.FiredWeapon;
        if(platform is Unit gun && passenger<0 && !shell.Fragment && !shell.DeathShot)
        {
            aa=gun.UsesAntiAirWeapon(target);
            if(aa)id=gun.AntiAirName??UnitRules.Get(gun.Type)?.SecondaryWeapon??id;
            if((!aa || gun.AntiAirName==null) && Media.WeaponEffects && target is Unit {IsAirborne:true} &&
                Media.Field("WeaponAir",gun.Type) is {Length:>0} secondary)
            {
                id=secondary;
                aa=true;
            }
        }
        var style=Media.Weapon(id);
        float x=shell.TargetX,y=shell.TargetY;
        var from=origin??Media.FirePort(platform,x,y,style,index,count,passenger,aa,firing:true);
        var to=Media.TargetPoint(target,x,y);
        if(!Media.WeaponEffects)
        {
            from=new(shell.StartX,shell.StartY,platform is Unit u ?
                u.Altitude*Media.CellPixels+(u.IsVehicle?13:28):0) { GroundVehicleAnchor = from.GroundVehicleAnchor };
            to=new(x,y) { GroundVehicleAnchor = to.GroundVehicleAnchor };
        }
        shell.Visual=new(from,to,style,target is Unit {IsAirborne:true},
            Media.MissileArc(style.Projectile??shell.Projectile?.Name),Media.HullHit(target));
        if(beam&&style.Beam!=WeaponBeam.None&&style.BeamLife>0)
            _lightRays.Add(new(from,to,platform.Owner,MatchSeconds,style.BeamLife,shell.Fragment,style.Beam));
        if(!flash)return;
        string? anim=style.Flash(x-platform.CenterX,y-platform.CenterY,passenger>=0&&platform is Structure);
        float seconds=Media.ClipLife(anim,Math.Max(.01f,Media.Number("MuzzleSeconds",.12f,2)));
        (Unit Source,IDamageable Target)? contact=null;
        if(Media.WeaponEffects && platform is Unit attacker && target!=null && id!=null &&
            Media.Flag("WeaponContact",id))
        {
            contact=(attacker,target);
            if(attacker.AttackCooldown>0)seconds=Math.Min(seconds,attacker.AttackCooldown);
        }
        // A report can exist without a muzzle animation (missile racks, bombs, silent beams).
        _effects.Add(new Effect(EffectKind.Muzzle,from.X,from.Y,.45f,seconds,anim,index==0?sound:null)
            { WeaponId=id, Anchor=from, Contact=contact, NoSprite=anim==null && Media.WeaponEffects && id!=null,
                Altitude=platform is Unit {IsAirTarget:true} flying ? flying.Altitude:0 });
    }

    private static bool HasSurfaceHit(Shell shell) =>
        shell.Visual is {Hull:true} or {Air:true} or {Style.Beam:not WeaponBeam.None} or {Style.SilentHit:true};

    private void PresentHeavyBlast(Shell shell)
    {
        // Keep the original explosion impulse even when the visible blast is a water plume.
        var water=WaterTier(shell);
        bool splash=!HasSurfaceHit(shell)&&water.HasValue;
        PresentImpact(shell,heavy:true,hide:splash,
            sound:splash ? WaterImpact.Blast(shell,water!.Value) : null);
    }

    private void PresentLanding(Shell shell)
    {
        var water=WaterTier(shell);
        bool heavy=shell.FiredWeapon=="GrandCannonWeapon";
        if(water is {} tier && !HasSurfaceHit(shell))
        {
            // A grand cannon's explosion already owns the audio and impulse.
            EmitWaterImpact(shell.TargetX,shell.TargetY,tier,heavy ? null : WaterImpact.Blast(shell,tier));
            return;
        }
        // The heavy blast already owns the animation. Retain the original non-water
        // hit event for subscribers. Hull graphics added over water carry no extra impulse.
        if(!heavy||water==null)PresentImpact(shell,hide:heavy,visualOnly:water!=null,
            sound:water is {} hit ? WaterImpact.Blast(shell,hit,hull:true) : null);
    }

    private void PresentImpact(Shell shell,bool heavy=false,bool hide=false,bool visualOnly=false,string? sound=null)
    {
        var visual=shell.Visual;
        var style=visual?.Style??Media.Weapon(shell.FiredWeapon);
        bool building=shell.Target is Structure;
        var hit=visual?.To??Media.TargetPoint(shell.Target,shell.TargetX,shell.TargetY);
        string? anim=hide?null:Media.Impact(style,shell.Warhead,shell.Damage);
        float seconds=Media.ClipLife(anim,heavy?1.2f:building?.6f:.4f);
        float altitude=visual is {Air:true} ? MathF.Max(.01f,hit.Lift/Media.CellPixels):0;
        // Preserve the original explosion event for overlays and audio. It owns the warhead
        // graphic too, so a grand cannon round no longer draws three fireballs plus a spark.
        _effects.Add(new Effect(heavy?EffectKind.Explosion:EffectKind.Impact,shell.TargetX,shell.TargetY,
            heavy?1.55f:building?1.4f:.8f,seconds,anim,sound)
            { WeaponId=style.Id,Anchor=hit,NoSprite=hide||style.SilentHit,Altitude=altitude,VisualOnly=visualOnly });
    }

    public IReadOnlyList<PendingNuke> MissileFlights=>_pendingNukes;
    private void PresentSilo(PendingNuke missile,Structure source)
    {
        var carrier=Media.WeaponSetting("NuclearCarrier");
        if(!Media.WeaponEffects||carrier==null)return;
        missile.LaunchSite=source.Id;
        missile.Port=Media.FirePort(source,missile.X,missile.Y,Media.Weapon(carrier),firing:true);
        missile.Launcher=Media.Weapon(carrier).Projectile??WeaponRules.Get(carrier)?.Projectile;
        missile.Payload??=Media.WeaponSetting("NuclearPayload");
        if(Media.Field("General","NukeTakeOff") is not {Length:>0} plume)return;
        var port=missile.Port;
        _effects.Add(new Effect(EffectKind.Muzzle,port.X,port.Y,1,Media.ClipLife(plume,.5f),plume)
            {WeaponId=carrier,Anchor=port});
    }
    private bool PresentLightning(float x,float y,float size)
    {
        var id=BattleRules.Active?.General["LightningWarhead"]??Media.Field("General","LightningWarhead");
        return id!=null && PresentExplosion(new(x,y),size,StormDamage,null,WarheadRules.Get(id),id);
    }

    private bool PresentExplosion(FirePoint point,float size,float damage,string? weapon,WarheadRule? warhead,
        string? visualWarhead=null,bool powerLayer=false)
    {
        if(!Media.WeaponEffects)return false;
        string? anim=Media.Impact(Media.Weapon(weapon),warhead,damage,visualWarhead);
        if(anim==null || !Media.HasClip(anim))return false;
        _effects.Add(new Effect(EffectKind.Explosion,point.X,point.Y,size,
            Media.ClipLife(anim,1),anim) {WeaponId=weapon,Anchor=point,PowerLayer=powerLayer});
        return true;
    }

    private void PresentContact(Unit source,IDamageable target,string? weapon)
    {
        if(!Media.WeaponEffects || weapon==null)return;
        var rule=WeaponRules.Get(weapon);
        var shot=new Shell(source.X,source.Y,rule?.Damage??0,0,target,shooter:source,
            warhead:WarheadRules.Get(rule?.Warhead)){FiredWeapon=weapon};
        PresentLaunch(shot,source,flash:false,beam:false);
        if(!shot.Visual!.Value.Style.SilentHit)PresentImpact(shot,visualOnly:true);
    }

    // Hitscan defenses do not acquire travel time, projectile damage or a second damage event.
    private void PresentDefense(Structure site,Unit target,float damage,string? sound)
    {
        site.AimX=target.X;
        site.AimY=target.Y;
        site.LastAim=MatchSeconds;
        var name=Media.DefenseWeapon(site.Type);
        var weapon=WeaponRules.Get(name);
        var feedback=new Shell(site.CenterX,site.CenterY,damage,0,target,
            projectile:ProjectileRules.Get(weapon?.Projectile),warhead:WarheadRules.Get(weapon?.Warhead))
            {FiredWeapon=name, Originator=site};
        PresentLaunch(feedback,site,sound);
        bool water=!target.IsAirborne && site.Type!=BuildingCatalog.SovietTeslaCoil &&
            TerrainAt((int)target.X,(int)target.Y)==TerrainType.Water;
        if(water && !HasSurfaceHit(feedback))
            EmitWaterImpact(target.X,target.Y,damage<30f?SplashTier.Bullet:SplashTier.Autocannon);
        else PresentImpact(feedback,visualOnly:water);
    }
}
#endif
