using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

public enum AirPart { Cabin, Port, Starboard, Tail, Center }
public enum CrashParticle { Smoke, Spark, Metal, Dust }

// 坐标沿用对局的格与秒。碎块脱离时继承线速度，随后单独积分，不再跟随机头。
public sealed class AirFragment
{
    public AirPart Part;
    public Vector3 Position, Velocity, Angles, Spin;
    public bool Settled;
    public float Age;
    internal float Mass, Ground;
    private bool _supported;

    private void Rest()
    {
        Velocity=Spin=Vector3.Zero;
        Settled=true;
    }

    private void AlignToSurface(Vector3 normal,FragmentMotion f,float dt)
    {
        // 先移除偏航。机腹和机背都能着地，选离当前姿态最近的支撑面。
        // 累计的整圈旋转不应再倒放一遍。角度偏差按 π 取余，限制每秒总回正角。
        var local=Vector3.Transform(normal,Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-Angles.Z));
        float pitch=MathF.IEEERemainder(MathF.Atan2(-local.X,local.Z)-Angles.Y,MathF.PI);
        float target=Angles.Y+pitch;
        float z=local.Z*MathF.Cos(target)-local.X*MathF.Sin(target);
        float roll=MathF.IEEERemainder(MathF.Atan2(-local.Y,z)-Angles.X,MathF.PI);
        var error=new Vector3(roll,pitch,0);
        float length=error.Length();
        if(length>0)
            Angles+=error*MathF.Min(1-MathF.Exp(-f.LevelRate*dt),f.MaxLevelSpeed*dt/length);
    }

    internal void Step(float dt, FragmentMotion f, GameWorld? world, Vector3 wind)
    {
        if (Settled) return;
        Age += dt;
        float drag = Part switch
        {
            AirPart.Port or AirPart.Starboard => f.WingDrag,
            AirPart.Tail => f.TailDrag,
            _ => f.Drag
        };
        // 持续接触时由支撑面承重。只有腾空才再施加自由落体和风力。
        if (!_supported)
        {
            if (Position.Z>0) Velocity += wind*(f.WindResponse*dt/MathF.Max(.001f,Mass));
            Velocity /= 1 + drag * Velocity.Length() * dt;
            Velocity.Z -= f.Gravity * dt;
        }
        Position += Velocity * dt;
        Angles += Spin * dt;
        Spin *= MathF.Exp(-f.SpinDrag * dt);
        var surface=CrashSurfaces.Sample(world, Position.X,Position.Y);
        Position.Z+=Ground-surface.Ground;
        Ground=surface.Ground;
        if (Position.Z > surface.Height+(_supported?f.ContactMargin:0))
        {
            _supported=false;
            return;
        }
        Position.Z=surface.Height;
        float vn=Vector3.Dot(Velocity,surface.Normal);
        if (surface.Water || surface.Stop)
        {
            Rest();
            return;
        }
        if (!_supported && vn < -f.BounceThreshold && f.Restitution*surface.Restitution>0)
        {
            Velocity=(Velocity-vn*surface.Normal)*f.TangentRetention - surface.Normal*(vn*f.Restitution*surface.Restitution);
            Spin*=f.BounceSpin;
            return;
        }
        _supported=true;
        Velocity-=vn*surface.Normal;
        Velocity*=MathF.Exp(-f.Friction*surface.Friction*dt);
        Spin*=MathF.Exp(-f.SpinFriction*dt);
        if (Velocity.LengthSquared()<=f.RestSpeed*f.RestSpeed && Spin.LengthSquared()<=f.RestSpin*f.RestSpin)
        {
            Rest();
            return;
        }
        AlignToSurface(surface.Normal,f,dt);
    }
}

public struct CrashMote
{
    public CrashParticle Kind;
    public Vector3 P, V;
    public float Age, Life, Size, RestAge;
    public readonly float MotionAge => RestAge>0 ? RestAge : Age;
    public int Seed;
}

public sealed partial class Unit
{
    private List<AirFragment>? _parts;
    private List<CrashMote>? _motes;
    public IReadOnlyList<AirFragment> Fragments => _parts ?? (IReadOnlyList<AirFragment>)Array.Empty<AirFragment>();
    public IReadOnlyList<CrashMote> CrashParticles => _motes ?? (IReadOnlyList<CrashMote>)Array.Empty<CrashMote>();
    public bool HasAirframeFailure => _parts != null;
    public int DetachedMask { get; private set; }
    public bool Detached(AirPart part) => (DetachedMask & (1 << (int)part)) != 0;
    private uint _debrisSeed;
    private float _nextPuff, _slideTime, _nextScrape;
    private List<Vector3>? _track;
    public IReadOnlyList<Vector3>? SkidTrack => _track;
    private int _nozzle;
    private float _yawMultiplier;
    private Vector3 _worldSpin;
    private FallMotion Motion => ActiveDeath!.Fall;

    private void Scatter(bool impact)
    {
        if (ActiveDeath!.Vxl == VxlMode.Intact) return;
        for (int i=0; i<5; i++) Shed((AirPart)i,impact);
    }

    // 同一条目的多个条件按“最先满足”处理。掩码保证每个部件只生成一次。
    private void ReleaseDue(bool ground=false)
    {
        if (ActiveDeath!.Vxl != VxlMode.Scheduled) return;
        var first = _crashSpin > 0 ? AirPart.Port : AirPart.Starboard;
        foreach (var r in ActiveDeath.Release)
        {
            if (!(ground ? r.Bounce == GroundBounces || (_track != null && _slideTime >= r.SlideSeconds)
                         : _crashTime >= r.Seconds || CrashProgress >= r.Progress)) continue;
            var part = r.Part switch
            {
                ReleasePart.FirstWing => first,
                ReleasePart.OtherWing => first == AirPart.Port ? AirPart.Starboard : AirPart.Port,
                _ => (AirPart)r.Part
            };
            Shed(part,ground);
        }
    }

    public int GroundBounces { get; private set; }
    // 首次接地保留前冲速度，法向速度按恢复系数反向。最后一次落地才提交撞击事件。
    private void SkipOverGround(CrashSurface surface)
    {
        var outgoing=Bounce(CrashVelocity,surface.Normal,Motion.Restitution[GroundBounces]*surface.Restitution,Motion.BounceRetention);
        _crashSink=-outgoing.Z;
        _crashVelocityX=outgoing.X;
        _crashVelocityY=outgoing.Y;
        GroundBounces++;
        EmitDeath(DeathEvent.OnBounce);
        ReleaseDue(true);
        Spray(CrashPosition, GroundBounces == 1 ? 32 : 18, true);
        for (int j=0;j<15;j++)
        {
            float a=j*MathF.Tau/15;
            var drift=new Vector3(2.8f*MathF.Cos(a),2.8f*MathF.Sin(a),.42f+SampleDebris()*.6f);
            _motes!.Add(new CrashMote {Kind=CrashParticle.Dust, P=CrashPosition, V=drift,
                Size=1.2f+SampleDebris()*.65f, Life=1.06f, Seed=j});
        }
        CrashRoll = _crashSpin * (GroundBounces == 1 ? Motion.BounceBank : Motion.RepeatBank);
    }

    private void Slide(float dt)
    {
        _slideTime+=dt;
        var normal=_lastSurface.Normal;
        float friction=MathF.Exp(-Motion.Friction*_lastSurface.Friction*dt);
        _crashVelocityX=(_crashVelocityX+Motion.Gravity*normal.X*normal.Z*dt)*friction;
        _crashVelocityY=(_crashVelocityY+Motion.Gravity*normal.Y*normal.Z*dt)*friction;
        var surface=MoveOverTerrain(dt,true);
        if (surface.Kind!=_lastSurface.Kind || surface.Target!=_lastSurface.Target)
            RecordContact(surface);
        else _lastSurface=surface;
        if (!surface.AllowSlide) { FinishAirframe(); return; }
        _bodyAngle+=_crashSpin*Motion.SlideYaw*dt;
        CrashRoll=MoveTowards(CrashRoll,_crashSpin*Motion.SlideBank,dt);
        PitchAngle=MoveTowards(PitchAngle,0,dt);
        ReleaseDue(true);
        _nextScrape-=dt;
        if (_nextScrape<=0)
        {
            _track!.Add(CrashPosition);
            _nextScrape+=.043f;
            for(int i=0;i<6;++i)
            {
                var v=CrashAxis(-.9f-2.8f*SampleDebris(),3*SampleDebris()-1.5f);
                v.Z=.26f+SampleDebris()*1.56f;
                _motes!.Add(new CrashMote {P=CrashPosition,V=v, Kind=i==0?CrashParticle.Dust:CrashParticle.Spark,
                    Size=.78f,Life=i==0?.94f:.32f+SampleDebris()*.28f,Seed=i});
            }
        }
        if(_slideTime>=Motion.SlideTime) FinishAirframe();
    }
    private float SampleDebris()
    {
        _debrisSeed = unchecked(_debrisSeed * 1664525u + 1013904223u);
        return (_debrisSeed >> 8) / 16777216f;
    }
    private Vector3 CrashPosition => new(X,Y,Altitude);
    private Vector3 CrashVelocity => new(_crashVelocityX,_crashVelocityY,-_crashSink);
    private Vector3 CrashAngles => new(CrashRoll,PitchAngle,_bodyAngle);
    private Vector3 CrashAxis(float along,float side) =>
        Vector3.Transform(new Vector3(along, side, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ,_bodyAngle)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitY,-PitchAngle)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX,CrashRoll));

    private void Shed(AirPart part, bool impact = false)
    {
        if (_parts == null || Detached(part)) return;
        DetachedMask |= 1 << (int)part;
        float side = part == AirPart.Port ? -1 : part == AirPart.Starboard ? 1 : 0;
        var f=ActiveDeath!.Fragments;
        float along=part==AirPart.Tail ? f.TailArm : part==AirPart.Cabin ? f.CabinArm : f.BodyArm;
        float fraction=part switch
        {
            AirPart.Port or AirPart.Starboard => f.WingMass,
            AirPart.Cabin => f.CabinMass,
            AirPart.Center => f.CenterMass,
            _ => f.TailMass
        };
        var arm=SeparationArm(part,CrashAxis(along,side*f.SideArm));
        var origin=CrashPosition+arm;
        float ground=CrashSurfaces.GroundAt(CrashWorld,origin.X,origin.Y);
        origin.Z=MathF.Max(0,origin.Z+CrashSurfaces.GroundAt(CrashWorld,X,Y)-ground);
        var velocity=CrashVelocity*(impact?f.ImpactRetention:f.LaunchRetention)
            + CrashAxis(along*f.LongitudinalSpread,side*f.Spread)
            + Vector3.Cross(_worldSpin,SpinArm(arm))*f.TangentialInertia;
        if (impact)
        {
            velocity.Z=f.ImpactEjectSpeed+SampleDebris()*f.ImpactEjectVariation;
        }
        else velocity.Z+=f.EjectSpeed+SampleDebris()*f.EjectVariation;
        float sign = side == 0 ? _crashSpin : side;
        _parts.Add(new AirFragment {
            Part=part, Position=origin, Velocity=velocity, Angles=CrashAngles, Mass=CrashMass*fraction, Ground=ground,
            Spin=ActiveDeath.Fragments.Spin * new Vector3(sign * (2 + SampleDebris()*4), 2.8f - SampleDebris()*6, sign * (1 + SampleDebris()*3))
        });
        if (side != 0 && !IsHelicopter) _crashTornWings++;
        EmitDeath(DeathEvent.OnPartDetach,origin,part);
        if (!impact) Spray(origin, 18, false);
    }

    private void Spray(Vector3 origin, int count, bool impact)
    {
        for (int i=0; i<count; ++i)
        {
            float a=SampleDebris()*MathF.Tau, speed=.5f+SampleDebris()*(impact?5.2f:3.6f);
            var v=new Vector3(MathF.Cos(a)*speed, MathF.Sin(a)*speed, SampleDebris()*(impact?4:3)-(impact?0:1));
            if (!impact) v += CrashVelocity * .61f;
            var kind=impact && i%4==0 ? CrashParticle.Dust : i%3==0 ? CrashParticle.Metal : CrashParticle.Spark;
            _motes!.Add(new CrashMote { P=origin,V=v,Kind=kind,Seed=i,Size=.5f+SampleDebris(),
                Life=(kind==CrashParticle.Spark?.39f:1.08f)+SampleDebris()*.53f });
        }
    }

    private void StepDebris(float motionStep, float dt)
    {
        if (_parts == null || _motes == null) return;
        var wind=CrashWind();
        foreach (var p in _parts) p.Step(motionStep, ActiveDeath!.Fragments, CrashWorld, wind);
        // 粒子寿命按对局秒计，空中烟迹的间距则随机体运动。
        for (int i=_motes.Count-1;i>=0;--i)
        {
            var m=_motes[i];
            m.Age+=dt;
            if (m.Age>=m.Life) { _motes.RemoveAt(i); continue; }
            if (m.RestAge>0) { _motes[i]=m; continue; }
            bool hot=m.Kind==CrashParticle.Smoke, dust=m.Kind==CrashParticle.Dust;
            m.V *= MathF.Exp(-(hot?1.4f:dust?2.4f:.66f)*dt);
            m.V.Z += (hot?1.6f:dust?.18f:-5.4f)*dt;
            m.P += m.V*dt;
            if (m.P.Z < 0)
            {
                m.P.Z=0;
                if (!hot && !dust && -m.V.Z<=ActiveDeath!.Fragments.BounceThreshold)
                {
                    m.V=Vector3.Zero;
                    m.RestAge=m.Age;
                }
                else m.V *= new Vector3(.58f,.58f,-.24f);
            }
            _motes[i]=m;
        }
        if (CrashInWater || (!IsCrashing && DeadTime>3)) return;
        _nextPuff-=IsCrashing ? motionStep : dt;
        while (_nextPuff<=0)
        {
            _nextPuff+=IsCrashing?.019f:.05f;
            float side=Detached(AirPart.Tail) ? 0 : (++_nozzle%2==0 ? 1 : -1)*FailureProfile.ExhaustSpacing;
            float offset=Detached(AirPart.Center)?.32f:Detached(AirPart.Tail)?-.21f:FailureProfile.ExhaustX;
            Vector3 start=IsCrashing?CrashPosition+CrashAxis(offset,side):new Vector3(X,Y,CrashRestHeight);
            start.Z=MathF.Max(.06f,start.Z);
            _motes.Add(new CrashMote { Kind=CrashParticle.Smoke, P=start,
                V=new Vector3(-.62f+SampleDebris()*.62f, SampleDebris()*.64f-.32f,.55f+SampleDebris()*.75f),
                Size=.8f+SampleDebris()*.57f, Life=1.25f+SampleDebris()*.5f, Seed=(int)(SampleDebris()*999) });
        }
    }

    // 机翼升力随空速平方、剩余面积、滚转角变化。偏航与航迹方向分开，保留侧滑。
    private void StepAirframe(float dt)
    {
        if (_track!=null) { Slide(dt); return; }
        var prior=CrashAngles;
        float before=Altitude;
        _crashTime+=dt;
        float t=_crashTime;
        var m = Motion;
        ReleaseDue();
        float blend=ApplyAirImpulse(dt);
        float lift = GroundBounces == 0 ? m.Lift * MathF.Exp(-m.LiftDecay*t) * blend : 0;
        float stability=Detached(AirPart.Tail) ? m.TailStability : 1;
        if (t>=m.MaxAirTime) lift=0;
        float drag = t < m.InitialDragTime ? m.InitialDrag ?? m.Drag : m.Drag;
        if (t < m.PullUpTime && t<m.MaxAirTime) _crashSink -= m.PullUp*dt*blend;

        CrashRoll-=_freeRoll;
        PitchAngle-=_freePitch;
        if (m.Bank is float bank)
        {
            float target = _crashTornWings == 0 ? bank : m.TornBank ?? bank;
            CrashRoll = MoveTowards(CrashRoll,_crashSpin*target,m.BankSpeed*dt*blend);
        }
        else if (m.RollWave != 0)
        {
            // 钟摆式坠机的横滚是绝对角。离柱时从真实侧倾过渡，防止首帧回正。
            float wave=_crashSpin*m.RollWave*MathF.Sin(m.RollFrequency*t);
            CrashRoll=_exitImpulse is {} f ? float.Lerp(f.StartRoll,wave,blend) : wave;
        }
        else
            CrashRoll += _crashSpin*(m.RollRate + m.RollGain*Math.Clamp((t-m.RollDelay)/m.RollRamp,0,1))*dt*blend;
        float yaw = m.YawRate + m.YawGain*Math.Clamp(t/m.YawRamp,0,1);
        _bodyAngle += (_yawMultiplier*yaw + m.BankTurn*CrashRoll)*dt*blend;

        float speed = MathF.Sqrt(_crashVelocityX*_crashVelocityX+_crashVelocityY*_crashVelocityY);
        float angle = RotateTowards(MathF.Atan2(_crashVelocityY,_crashVelocityX),_bodyAngle,m.Turn*stability*dt*blend);
        float q=MathF.Min(1,speed/MathF.Max(.001f,_crashLaunchSpeed));
        float support=lift*q*q*(1-m.WingLiftLoss*_crashTornWings)*MathF.Cos(CrashRoll+_freeRoll);
        _crashSink+=dt*(m.Gravity*(1-support)-m.VerticalDrag*_crashSink*MathF.Abs(_crashSink));
        speed*=MathF.Exp(-(drag*FailureProfile.DragScale+m.WingDrag*_crashTornWings)*dt);
        var wind=CrashWind()*(m.WindResponse*dt*m.ReferenceMass/CrashMass);
        _crashVelocityX=speed*MathF.Cos(angle)+wind.X;
        _crashVelocityY=speed*MathF.Sin(angle)+wind.Y;
        float step=_crashSink>0 ? MathF.Min(dt,Altitude/_crashSink) : dt;
        var surface=MoveOverTerrain(step,false);
        CheckDeathAltitude(before);
        if (m.PitchRate != 0)
            PitchAngle += m.PitchRate*MathF.Min(1,t/m.PitchRamp)*dt*blend;
        else
        {
            float pitch = m.Pitch ?? -MathF.Atan2(_crashSink,speed);
            pitch += m.PitchWave*MathF.Sin(t*m.PitchFrequency) + m.Flare*Math.Clamp(1-Altitude/m.FlareHeight,0,1);
            if (t < m.InitialPitchTime) pitch = m.InitialPitch ?? pitch;
            if (GroundBounces > 0 && m.BouncePitch != 0) pitch=Math.Clamp(-_crashSink*m.BouncePitch,m.MinBouncePitch,m.MaxBouncePitch);
            PitchAngle=MoveTowards(PitchAngle,pitch,m.PitchSpeed*stability*dt*blend);
        }
        InertialRotation(dt,q);
        TrackBreakupSpin((CrashAngles-prior)/dt);
        if (Altitude>surface.Height+.0001f) return;
        Altitude=surface.Height;
        RecordContact(surface);
        if (!surface.Stop && surface.Restitution>0 && GroundBounces<m.Restitution.Length &&
            -Vector3.Dot(CrashVelocity,surface.Normal)>m.BounceThreshold)
        {
            SkipOverGround(surface);
            return;
        }
        if(m.SlideTime>0 && surface.AllowSlide)
        {
            EmitDeath(DeathEvent.OnSlide);
            _track=new(32) { CrashPosition };
            _crashSink=0;
            return;
        }
        FinishAirframe();
    }

    private void FinishAirframe()
    {
        CrashRestHeight=Altitude;
        Scatter(true);
        if (!CrashInWater) Spray(CrashPosition,60,true);
        ImpactCrash();
        NotifyDeathImpact();
    }
}
