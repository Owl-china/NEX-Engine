using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

public sealed partial class Unit
{
    public string? DeathTypeId { get; private set; }
    public DeathType? ActiveDeath { get; private set; }
    public Vector3 DeathPosition { get; private set; }
    internal IDamageable? Killer { get; private set; }
#if NEX_BETA
    private DeathEventRule[] _deathEvents = [];
    private HashSet<int>? _crossedAltitudes;
    private int _deathSequence;
    private bool _hasImpact, _hasWreck, _suppressWaterImpact;

    private void CaptureDeath(IDamageable? killer)
    {
        (DeathTypeId, ActiveDeath) = DeathConditions.Resolve(this,_previewProfile ?? Type,
            IsAircraft && Altitude > .05f, IsHelicopter, Hash(Id,41), _previewMode);
        if (ActiveDeath == null) return;
        DeathPosition = CrashPosition;
        Killer = killer;
        _deathEvents = DeathEvents.Bind(this);
        _suppressWaterImpact = DeathEvents.SuppressWaterImpactAnimations;
        EmitDeath(DeathEvent.OnDeath);
    }

    private void CompleteGroundDeath()
    {
        if (IsVehicle && ActiveDeath!.Vxl != VxlMode.Intact)
        {
            FailureProfile = FlightCrashSystem.For(Type,IsHelicopter);
            _parts = new(5);
            _motes = new(64);
            _debrisSeed = unchecked((uint)Id+3001);
            _crashSpin = (Hash(Id,43)&1)==0 ? 1 : -1;
            LeavesWreck = true;
            Scatter(true);
            Spray(CrashPosition,60,true);
        }
        NotifyDeathImpact();
    }

    internal void SetDeathWreck(bool leave)
    {
        if (IsVehicle && !CrushKilled) LeavesWreck=leave;
    }

    internal void DetachOnEvent(AirPart part)
    {
        if (_parts!=null && IsCrashing && ActiveDeath!.Vxl!=VxlMode.Intact)
            Shed(part,Altitude<=0);
    }

    internal void AnnounceWreck(bool expire)
    {
        if (expire)
        {
            if (_hasWreck) EmitDeath(DeathEvent.OnWreckExpire,new Vector3(X,Y,CrashRestHeight));
            return;
        }
        if (!_hasWreck && LeavesWreck && IsVehicle && !CrushKilled)
        {
            _hasWreck=true;
            EmitDeath(DeathEvent.OnWreck,new Vector3(X,Y,CrashRestHeight));
        }
    }

    private void ScheduleRule(DeathEventRule r,Vector3 origin)
    {
        if (origin.Z < r.MinHeight || origin.Z > r.MaxHeight ||
            CrashImpactEnergy < r.MinEnergy || CrashImpactEnergy > r.MaxEnergy ||
            r.KillerAlive is bool alive && alive!=(Killer is { IsDead:false })) return;
        // 概率按每次触发抽一次，完全独立于碎片和武器使用的伪随机序列。
        var sample=Hash(Id,unchecked(r.Seed + ++_deathSequence));
        if ((sample>>8)/16777216f >= r.Chance) return;
        CrashWorld!.ScheduleDeath(new(this,origin,r.Action,r),r.Delay);
    }
#endif

    private void CheckDeathAltitude(float previousAltitude)
    {
#if NEX_BETA
        if (CrashWorld==null || Altitude>=previousAltitude) return;
        for (int i=0;i<_deathEvents.Length;i++)
        {
            var r=_deathEvents[i];
            if (r.Trigger!=DeathEvent.OnAltitude || r.Altitude>previousAltitude || r.Altitude<Altitude) continue;
            if ((_crossedAltitudes??=new()).Add(i)) ScheduleRule(r,new Vector3(X,Y,r.Altitude));
        }
#endif
    }

    internal void EmitDeath(DeathEvent when, Vector3? point=null, AirPart? part=null)
    {
#if NEX_BETA
        if (ActiveDeath==null || CrashWorld==null) return;
        var origin=point ?? CrashPosition;
        // 旧表的两个动作数组继续按原顺序执行，扩展动作按 INI 的节顺序追加。
        var actions=when==DeathEvent.OnDeath ? ActiveDeath.OnDeath :
            when==DeathEvent.OnImpact ? ActiveDeath.OnImpact : Array.Empty<DeathAction>();
        foreach (var action in actions)
        {
            if (CrashInWater && _suppressWaterImpact && when==DeathEvent.OnImpact &&
                action.Animation is "Explosion" or "Impact")
            {
                if (action.Weapon!=null) CrashWorld.ScheduleDeath(new(this,origin,action with {Animation=null}));
                continue;
            }
            CrashWorld.ScheduleDeath(new(this,origin,action));
        }
        foreach (var r in _deathEvents)
            if (r.Trigger==when && (r.Part==null || r.Part==part) && (r.Bounce==null || r.Bounce==GroundBounces))
                ScheduleRule(r,origin);
#endif
    }

    private void NotifyDeathImpact()
    {
#if NEX_BETA
        if (_hasImpact || ActiveDeath==null || CrashWorld==null) return;
        _hasImpact=true;
        var point=new Vector3(X,Y,CrashRestHeight);
        EmitDeath(DeathEvent.OnImpact,point);
        // 留下残骸的决定须在本帧所有即时撞击动作完成之后读取。
        CrashWorld.ScheduleDeath(new(this,point,null));
#endif
    }
}

#if NEX_BETA
internal readonly record struct DeathCommand(Unit Unit,Vector3 Origin,DeathAction? Action,
    DeathEventRule? Rule=null,int Iteration=0)
{
    internal float Energy { get; } = Unit.CrashImpactEnergy;
}

public sealed partial class GameWorld
{
    private readonly PriorityQueue<DeathCommand,(double Due,long Sequence)> _deathCommands = new();
    private long _deathSequence;

    internal void ScheduleDeath(DeathCommand command,double delay=0) =>
        _deathCommands.Enqueue(command,(MatchSeconds+delay,++_deathSequence));

    private void ExpireWreck(Unit unit) => unit.AnnounceWreck(true);
    private void FlushExpiredDeaths() => FlushDeathActions();

    // 在世界安全点依序提交，允许新增单位。延迟动作保留原事件坐标，源残骸移除也不会丢失。
    private void FlushDeathActions()
    {
        while (_deathCommands.TryPeek(out var cmd,out var key) && key.Due<=MatchSeconds)
        {
            _deathCommands.Dequeue();
            var u=cmd.Unit;
            var p=cmd.Origin;
            if (cmd.Action==null) { u.AnnounceWreck(false); continue; }
            if (cmd.Rule is {} r)
            {
                if ((r.FollowSlide || r.FollowFall) && (cmd.Iteration>0 || r.Delay>0))
                {
                    if (!u.IsCrashing || r.FollowFall && u.SkidTrack!=null) continue;
                    p=new Vector3(u.X,u.Y,u.Altitude);
                }
                if (r.LeaveWreck is bool keep) u.SetDeathWreck(keep);
                if (r.Detach is AirPart part) u.DetachOnEvent(part);
                if (r.Sound!=null) PushSound(r.Sound,(p.X,p.Y));
                if (r.ReleasePassengers) ReleaseOnDeath(u,p);
                if (r.SpawnUnit!=null) SpawnOnDeath(r.SpawnUnit,u.Owner,p,r.SpawnRadius);
                if (r.Particles is {} kind)
                {
                    for (int i=0;i<r.ParticleCount;i++)
                    {
                        float a=MathF.Tau*i/r.ParticleCount;
                        _effects.Add(new Effect(kind,p.X,p.Y,r.Action.Size,r.Action.Duration)
                        {
                            Altitude=p.Z,VelocityX=MathF.Cos(a)*r.ParticleSpeed,VelocityY=MathF.Sin(a)*r.ParticleSpeed,
                            Lift=r.ParticleLift,Spin=a,SpinRate=r.ParticleSpin,DeathParticle=i
                        });
                    }
                }
                switch (r.Surface)
                {
                    case DeathSurfaceEffect.Dust:
                        _effects.Add(new Effect(EffectKind.Crush,p.X,p.Y,r.Action.Size,r.Action.Duration));
                        break;
                    case DeathSurfaceEffect.Splash:
                        EmitWaterImpact(p.X,p.Y,r.SplashTier);
                        break;
                    case DeathSurfaceEffect.ClearDecoration:
                        ClearDecoration((int)MathF.Floor(p.X),(int)MathF.Floor(p.Y));
                        break;
                }
                if (cmd.Iteration+1<r.Count)
                    _deathCommands.Enqueue(cmd with { Iteration=cmd.Iteration+1 },(key.Due+r.Interval,++_deathSequence));
            }
            PlayDeathAction(u,cmd.Action,p,cmd.Energy);
        }
    }

    private void ReleaseOnDeath(Unit unit, Vector3 p)
    {
        for (int i=unit.Cargo.Count-1;i>=0;i--)
        {
            var passenger=unit.Cargo[i];
            if (passenger.IsDead || !TryFindDropCell(passenger,(int)MathF.Floor(p.X),(int)MathF.Floor(p.Y),out var pos)) continue;
            unit.Cargo.RemoveAt(i);
            passenger.ExitTransport(pos.X,pos.Y);
            MarkUnitCell(passenger);
        }
    }

    private void SpawnOnDeath(string type,int owner,Vector3 p,int radius)
    {
        var rule=UnitRules.Get(type);
        bool hover=rule?.Hover ?? InfantryRules.Get(type)?.Hover ?? false;
        int x0=(int)MathF.Floor(p.X), y0=(int)MathF.Floor(p.Y);
        for (int n=0;n<=radius;n++)
        for (int y=y0-n;y<=y0+n;y++)
        for (int x=x0-n;x<=x0+n;x++)
        {
            if (Math.Max(Math.Abs(x-x0),Math.Abs(y-y0))!=n ||
                !IsPassable(x,y,false,hover,rule?.Naval==true) || HasUnitAt(x,y)) continue;
            Spawn(type,owner,x+.5f,y+.5f,0);
            return;
        }
    }

    private void PlayDeathAction(Unit unit, DeathAction action, Vector3 origin, float energy)
    {
        if (action.Animation is string anim)
        {
            bool explosion = anim == "Explosion";
            float equivalentSpeed = MathF.Sqrt(2*energy/unit.ActiveDeath!.Fall.ReferenceMass);
            float size = action.Size + Math.Clamp(equivalentSpeed*action.SpeedScale,0,.9f);
            _effects.Add(new Effect(explosion ? EffectKind.Explosion : EffectKind.Impact,
                origin.X,origin.Y,size,action.Duration,anim is "Explosion" or "Impact" ? null : anim)
                { Altitude=origin.Z, DeathScale=action.Scale });
        }
        if (action.Weapon == null) return;
        IDamageable? target = null;
        Vector3 aim = origin;
        switch (action.Target)
        {
            case DeathTarget.DeathPosition:
                aim = unit.DeathPosition;
                break;
            case DeathTarget.Killer:
                target = unit.Killer;
                if (target == null || target.IsDead || target == unit || target is Unit { IsLoaded:true }) return;
                aim = new(target.CenterX,target.CenterY,target is Unit u ? u.Altitude : 0);
                break;
        }

        var weapon = WeaponRules.Get(action.Weapon)!;
        var projectile = ProjectileRules.Get(weapon.Projectile);
        var warhead = WarheadRules.Get(weapon.Warhead);
        float distance = Vector3.Distance(origin,new Vector3(aim.X,aim.Y,target == null ? 0 : aim.Z));
        float time = distance / Math.Max(.01f,projectile?.Speed ?? 45);
        for (int i=0; i<weapon.Burst; ++i)
        {
            _shells.Add(new Shell(origin.X,origin.Y,weapon.Damage!.Value,time,target,
                shooter:unit,projectile:projectile,warhead:warhead)
            {
                FiredWeapon=weapon.Name, TargetX=aim.X, TargetY=aim.Y,
                StartAltitude=origin.Z, Altitude=origin.Z, DeathShot=true
            });
            PresentLaunch(_shells[^1],unit,index:i,count:weapon.Burst,
                origin:new FirePoint(origin.X,origin.Y,origin.Z*Media.CellPixels),flash:false);
        }
    }
}
#endif
