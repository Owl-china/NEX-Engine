#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    public bool HasMotionSkill => MotionBindings.Skill(Type) is {Range:>0} skill &&
        AcceptsPath(skill.LiftsCaster);
}

public sealed partial class GameWorld
{
    /// <summary>Use the same range and terrain gate for the targeting cursor and the actual order.</summary>
    public bool CanUseMotionSkill(Unit u, float x, float y)
    {
        if (MotionBindings.Skill(u.Type) is not { Range: >0 } skill || !CanStartMotion(u,skill.LiftsCaster) ||
            !float.IsFinite(x) || !float.IsFinite(y) || !IsInside(x,y) || u.MotionSkillReadyAt>MatchSeconds) return false;
        float dx = x-u.X, dy = y-u.Y;
        return dx*dx+dy*dy <= skill.Range*skill.Range && (skill.AreaRadius > 0 || CanStandAt(u,x,y));
    }

    public bool UseMotionSkill(Unit u,float x,float y)
    {
        if (!CanUseMotionSkill(u,x,y)) return false;
        var skill = MotionBindings.Skill(u.Type)!;
        if (skill.AreaRadius > 0)
        {
            if (!ApplyAreaMotion(u, new(x, y, 0), skill)) return false;
        }
        else if (!TryStartMotion(u,skill.Path,new(x,y,0),u,skill.Seconds,skill.Airborne)) return false;
        u.MotionSkillReadyAt = MatchSeconds + skill.Cooldown;
        return true;
    }

    // A single cast takes a fresh center snapshot. No recurring scans or new damage events.
    // OrderStop does not add or remove units. The shared index can be reused by the next blast.
    private bool ApplyAreaMotion(Unit source, Vector3 point, MotionBindings.Action action)
    {
        IndexBlastTargets();
        CollectAreaCandidates(point.X, point.Y, action.AreaRadius);
        int started = 0;
        foreach (int index in _blastHits)
        {
            Unit u = BlastTargetAt(index);
            if (u == source || u.IsDead || u.IsWildlife || u.IsInvulnerable || u.IsLoaded ||
                !action.FriendlyFire && u.Owner == source.Owner) continue;
            float dx = u.X - point.X, dy = u.Y - point.Y;
            if (dx * dx + dy * dy > action.AreaRadius * action.AreaRadius) continue;
            if (TryStartMotion(u, action.Path, point, source, action.Seconds, action.Airborne) &&
                ++started >= action.MaxTargets) break;
        }
        return started != 0;
    }

    public float MotionCooldown(Unit u) => Math.Max(0,u.MotionSkillReadyAt-MatchSeconds);

    private void ApplyMotionImpact(Shell shell, Unit u, bool splash)
    {
        if (u.IsDead || u.IsInvulnerable || u.IsLoaded || MotionBindings.Impact(shell.FiredWeapon) is not {} effect ||
            splash && !effect.Splash || !effect.FriendlyFire && (shell.Originator ?? shell.Shooter)?.Owner == u.Owner) return;

        if (effect.CenterOnImpact)
        {
            TryStartMotion(u, effect.Path, new(shell.TargetX, shell.TargetY, 0), shell.Shooter,
                effect.Seconds, effect.Airborne);
            return;
        }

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
