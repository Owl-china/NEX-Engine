#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    public bool HasMotionSkill => MotionBindings.Skill(Type) is {Range:>0} skill &&
        !IsAircraft && !IsAirTarget && (!skill.Airborne || !IsNaval || IsHovering);
}

public sealed partial class GameWorld
{
    /// <summary>Use the same range and terrain gate for the targeting cursor and the actual order.</summary>
    public bool CanUseMotionSkill(Unit u, float x, float y)
    {
        if (MotionBindings.Skill(u.Type) is not { Range: >0 } skill || !CanStartMotion(u,skill.Airborne) ||
            !float.IsFinite(x) || !float.IsFinite(y) || !IsInside(x,y) || u.MotionSkillReadyAt>MatchSeconds) return false;
        float dx = x-u.X, dy = y-u.Y;
        return dx*dx+dy*dy <= skill.Range*skill.Range && CanStandAt(u,x,y);
    }

    public bool UseMotionSkill(Unit u,float x,float y)
    {
        if (!CanUseMotionSkill(u,x,y)) return false;
        var skill = MotionBindings.Skill(u.Type)!;
        if (!TryStartMotion(u,skill.Path,new(x,y,0),u,skill.Seconds,skill.Airborne)) return false;
        u.MotionSkillReadyAt = MatchSeconds + skill.Cooldown;
        return true;
    }

    public float MotionCooldown(Unit u) => Math.Max(0,u.MotionSkillReadyAt-MatchSeconds);

    private void ApplyMotionImpact(Shell shell, Unit u, bool splash)
    {
        if (u.IsDead || u.IsInvulnerable || u.IsLoaded || MotionBindings.Impact(shell.FiredWeapon) is not {} effect ||
            splash && !effect.Splash || !effect.FriendlyFire && (shell.Originator ?? shell.Shooter)?.Owner == u.Owner) return;

        // For splash hits use the radial direction. On a direct hit the epicenter usually
        // coincides with the victim, so use the incoming direction, including curved flight.
        var radial = splash ? new Vector2(u.X-shell.TargetX,u.Y-shell.TargetY) : default;
        if (radial.LengthSquared()<1e-8f && shell.Motion is {} motion)
            radial = new(motion.Direction.X,motion.Direction.Y);
        if (radial.LengthSquared()<1e-8f)
            radial = new(u.X-shell.StartX,u.Y-shell.StartY);
        var destination = new Vector2(u.X,u.Y);
        if (radial.LengthSquared()>=1e-8f) destination += Vector2.Normalize(radial)*effect.Distance;
        TryStartMotion(u,effect.Path,new Vector3(destination,0),shell.Shooter,effect.Seconds,effect.Airborne);
    }
}
#endif
