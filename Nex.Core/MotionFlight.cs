#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

public readonly record struct MotionSample(Vector3 Position, Vector3 Direction, float Progress,
    FirePoint End, Vector3 Aim, bool SyncFacing = true, bool SyncFacing3D = true);

public sealed partial class Shell
{
    public MotionPath? Motion { get; private set; }
    public List<MotionSample>? MotionSamples { get; private set; }
    public float MotionStartHeight { get; private set; }
    public Vector3 MotionAim { get; private set; }
    public float MotionProgress => Motion?.Finished == true ? 1 : Math.Clamp(Elapsed / FlightSeconds,0,1);
    internal int SalvoIndex, SalvoSize = 1;
    internal MotionBindings.Flight? Flight { get; private set; }
    internal float FlightSeconds => Flight is {Lifetime: > 0} path ? path.Lifetime : TravelTime;
    private MotionFrame _frame;
    private IDamageable? Source => Originator ?? Shooter;

    internal void BindMotion(GameWorld world)
    {
        Flight = MotionBindings.ForProjectile(Projectile?.Name);
        if (Flight == null) return;
        float height = Flight.LaunchHeight >= 0 ? Flight.LaunchHeight :
            DeathShot || Fragment || StartAltitude > 0 ? StartAltitude : Source is Unit u ? world.UnitMotionPosition(u).Z : 0;
        MotionStartHeight = Altitude = height;
        var start = new Vector3(StartX,StartY,height);
        MotionAim = new(TargetX,TargetY,Target is Unit unit ? world.UnitMotionPosition(unit).Z : 0);
        _frame = new(MotionAim, start, 0, 0);
        Motion = new(Flight.Plan,start,FlightFrame(world),FlightSeconds,SalvoIndex,SalvoSize);
        if (Projectile?.Trail == true)
        {
            MotionSamples = new(24);
            SampleFlight();
        }
    }

    internal MotionFrame FlightFrame(GameWorld world)
    {
        if (Projectile?.Homing == true && Target is {IsDead:false} target && target is not Unit { IsLoaded:true })
            MotionAim = new(TargetX,TargetY,target is Unit tracked ? world.UnitMotionPosition(tracked).Z : 0);
        if (Source is { IsDead:false } actor && actor is not Unit { IsLoaded:true })
        {
            var unit = actor as Unit;
            _frame = new(MotionAim,unit != null ? world.UnitMotionPosition(unit) : new(actor.CenterX, actor.CenterY,0),
                unit?.BodyAngle ?? 0, unit?.TurretAngle ?? 0);
        }
        else _frame = _frame with { Target=MotionAim };
        return _frame;
    }

    internal void SampleFlight()
    {
        if (MotionSamples == null || Motion == null) return;
        if (MotionSamples.Count == 24) MotionSamples.RemoveAt(0);
        MotionSamples.Add(new(Motion.Position, Motion.Direction, MotionProgress, Visual?.To ?? new(TargetX,TargetY),
            MotionAim, Motion.SyncFacing, Motion.SyncFacing3D));
    }
}

public sealed partial class Unit
{
    internal float InterceptReadyAt, MotionSkillReadyAt;
}

public sealed partial class GameWorld
{
    private enum FlightResult { Flying, Impact, Intercepted }

    private FlightResult AdvanceFlight(Shell shell, float dt)
    {
        var path = shell.Motion!;
        var flight = shell.Flight!;
        var frame = shell.FlightFrame(this);
        float remaining = Math.Min(dt,Math.Max(0,shell.FlightSeconds-shell.Elapsed));
        // Subdivide only when requested. The cap bounds the cost of a malformed INI.
        int n = flight.SampleTime > 0 ? (int)Math.Clamp(MathF.Ceiling(remaining/flight.SampleTime),1,64) : 1;
        for (int i=0; i<n && !path.Finished; ++i)
        {
            Vector3 a = path.Position;
            float step = remaining / n;
            path.Step(step,frame);
            shell.Elapsed += step;
            var b = path.Position;
            if (flight.Sweep >= 0 || flight.Interceptable && MotionBindings.HasInterceptors)
            {
                var contact = FindContact(shell, a, b);
                if (contact.Actor is {} actor)
                {
                    Vector3 at = Vector3.Lerp(a,b,contact.T);
                    SetFlightPosition(shell,at);
                    if (contact.Defense is {} defense)
                    {
                        actor.InterceptReadyAt = MatchSeconds+defense.Cooldown;
                        _effects.Add(new Effect(EffectKind.Impact,at.X,at.Y,.5f,.25f)
                        {
                            VisualOnly=true, Altitude=at.Z,
                            Anchor=new(at.X,at.Y,at.Z*Media.CellPixels)
                        });
                        return FlightResult.Intercepted;
                    }
                    FinalizeContact(shell,actor,at);
                    return FlightResult.Impact;
                }
            }
            SetFlightPosition(shell,b);
            if (i+1 < n) shell.SampleFlight();
        }
        if (!path.Finished && shell.Elapsed + 1e-6f < shell.FlightSeconds)
        {
            shell.SampleFlight();
            return FlightResult.Flying;
        }

        // Never turn a timed-out chase into remote damage. An optional proximity gate
        // also lets a unit dodge a locked point. Original weapons keep their target rules.
        var victim = shell.Target;
        var end = path.Position;
        bool atAim = Vector3.DistanceSquared(end,shell.MotionAim) <= 1e-7f;
        bool hit = path.ReachedTarget && atAim;
        if (flight.HitRadius >= 0 && victim != null)
        {
            var center = victim is Unit u ? UnitMotionPosition(u) : new Vector3(victim.CenterX,victim.CenterY,0);
            hit = Vector3.DistanceSquared(center,end) <= flight.HitRadius*flight.HitRadius;
        }
        if (victim is Unit { IsLoaded:true }) hit = false;
        if (!hit || !atAim)
            FinalizeContact(shell,hit ? victim : null,end);
        return FlightResult.Impact;
    }

    private static void SetFlightPosition(Shell shell,Vector3 point)
    {
        shell.X = point.X;
        shell.Y = point.Y;
        shell.Altitude = point.Z;
    }

    private void FinalizeContact(Shell shell,IDamageable? target,Vector3 point)
    {
        shell.Target = target;
        shell.TargetX = point.X;
        shell.TargetY = point.Y;
        if (shell.Visual is not {} visual) return;
        shell.Visual = visual with
        {
            To = target == null ? new FirePoint(point.X,point.Y,point.Z*Media.CellPixels)
                : Media.TargetPoint(target,point.X,point.Y),
            Air = target is Unit { IsAirborne:true } || point.Z>0 && target == null,
            Hull = Media.HullHit(target)
        };
    }

    // A swept sphere query against units. Nearest contact wins, with a stable tie-break.
    private (Unit? Actor, MotionBindings.Defense? Defense, float T) FindContact(Shell shell, Vector3 a, Vector3 b)
    {
        var flight = shell.Flight!;
        var owner = (shell.Originator ?? shell.Shooter)?.Owner;
        Unit? first = null;
        MotionBindings.Defense? defense = null;
        float best = float.PositiveInfinity;
        foreach (var u in _units)
        {
            if (u.IsDead || u.IsLoaded || u.IsSubmerged || u.Owner == owner ||
                u == shell.Shooter || u == shell.Originator || u.IsDockedOnCarrier) continue;
            var center = UnitMotionPosition(u);
            var battery = flight.Interceptable && !u.Suspended && u.InterceptReadyAt <= MatchSeconds
                ? MotionBindings.Interceptor(u.Type) : null;
            float intercept = battery == null ? float.PositiveInfinity : EntryTime(a,b,center,battery.Radius);
            float impact = flight.Sweep < 0 ? float.PositiveInfinity : EntryTime(a,b,center,u.BodyRadius+flight.Sweep);
            float t = Math.Min(intercept,impact);
            if (t>1 || t>best || t==best && first != null && first.Id<=u.Id) continue;
            best = t;
            first = u;
            defense = intercept<=impact ? battery : null;
        }
        return (first,defense,best);
    }

    internal static float EntryTime(Vector3 a,Vector3 b,Vector3 center,float radius)
    {
        var d = b-a;
        var m = a-center;
        float c = m.LengthSquared()-radius*radius;
        if (c<=0) return 0;
        float s = d.LengthSquared(), k = Vector3.Dot(m,d);
        if (s<1e-12f || k>=0) return float.PositiveInfinity;
        float discriminant = k*k-s*c;
        if (discriminant<0) return float.PositiveInfinity;
        float t = c / (-k+MathF.Sqrt(discriminant));
        return t<=1 ? t : float.PositiveInfinity;
    }
}
#endif
