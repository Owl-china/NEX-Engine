using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    public string? DeathTypeId { get; private set; }
    public DeathType? ActiveDeath { get; private set; }
    public Vector3 DeathPosition { get; private set; }
    internal IDamageable? Killer { get; private set; }
    internal bool DeathActionsPending { get; set; }
    internal bool ImpactActionsPending { get; set; }

    private void CaptureDeath(IDamageable? killer)
    {
        (DeathTypeId, ActiveDeath) = DeathTypes.Resolve(_previewProfile ?? Type,
            IsAircraft && Altitude > .05f, IsHelicopter, Hash(Id,41), _previewMode);
        if (ActiveDeath == null) return;
        DeathPosition = CrashPosition;
        Killer = killer;
        DeathActionsPending = true;
    }

    private void CompleteGroundDeath()
    {
        ImpactActionsPending = true;
        if (!IsVehicle || ActiveDeath!.Vxl == VxlMode.Intact) return;
        FailureProfile = FlightCrashSystem.For(Type,IsHelicopter);
        _parts = new(5);
        _motes = new(64);
        _debrisSeed = unchecked((uint)Id+3001);
        _crashSpin = (Hash(Id,43)&1)==0 ? 1 : -1;
        LeavesWreck = true;
        Scatter(true);
        Spray(CrashPosition,60,true);
    }
}

#if NEX_BETA
public sealed partial class GameWorld
{
    // 在弹道压缩完成后、清理单位之前依次提交。新弹从下一帧开始推进。
    private void FlushDeathActions()
    {
        foreach (var unit in _units)
        {
            if (unit.DeathActionsPending)
            {
                unit.DeathActionsPending = false;
                PlayDeathActions(unit,unit.ActiveDeath!.OnDeath,unit.DeathPosition);
            }
            if (unit.ImpactActionsPending)
            {
                unit.ImpactActionsPending = false;
                PlayDeathActions(unit,unit.ActiveDeath!.OnImpact,new Vector3(unit.X,unit.Y,0));
            }
        }
    }

    private void PlayDeathActions(Unit unit, DeathAction[] actions, Vector3 origin)
    {
        foreach (var action in actions)
        {
            if (action.Animation is string anim)
            {
                bool explosion = anim == "Explosion";
                float size = action.Size + Math.Clamp(unit.CrashImpactSpeed*action.SpeedScale,0,.9f);
                _effects.Add(new Effect(explosion ? EffectKind.Explosion : EffectKind.Impact,
                    origin.X,origin.Y,size,action.Duration,anim is "Explosion" or "Impact" ? null : anim)
                    { Altitude=origin.Z, DeathScale=action.Scale });
            }
            if (action.Weapon == null) continue;
            IDamageable? target = null;
            Vector3 aim = origin;
            switch (action.Target)
            {
                case DeathTarget.DeathPosition:
                    aim = unit.DeathPosition;
                    break;
                case DeathTarget.Killer:
                    target = unit.Killer;
                    if (target == null || target.IsDead || target == unit || target is Unit { IsLoaded:true }) continue;
                    aim = new(target.CenterX,target.CenterY,target is Unit u ? u.Altitude : 0);
                    break;
            }

            var weapon = WeaponRules.Get(action.Weapon)!;
            var projectile = ProjectileRules.Get(weapon.Projectile);
            var warhead = WarheadRules.Get(weapon.Warhead);
            float distance = Vector3.Distance(origin,new Vector3(aim.X,aim.Y,target == null ? 0 : aim.Z));
            float time = distance / Math.Max(.01f,projectile?.Speed ?? 45);
            for (int i=0; i<weapon.Burst; ++i)
                _shells.Add(new Shell(origin.X,origin.Y,weapon.Damage!.Value,time,target,
                    shooter:unit,projectile:projectile,warhead:warhead)
                {
                    FiredWeapon=weapon.Name, TargetX=aim.X, TargetY=aim.Y,
                    StartAltitude=origin.Z, Altitude=origin.Z, DeathShot=true
                });
        }
    }
}
#endif
