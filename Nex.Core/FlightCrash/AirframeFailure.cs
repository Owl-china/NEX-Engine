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
    internal void Step(float dt, FragmentMotion f)
    {
        Age += dt;
        if (Settled) return;
        float drag = Part switch
        {
            AirPart.Port or AirPart.Starboard => f.WingDrag,
            AirPart.Tail => f.TailDrag,
            _ => f.Drag
        };
        Velocity /= 1 + drag * Velocity.Length() * dt;
        Velocity.Z -= f.Gravity * dt;
        Position += Velocity * dt;
        Angles += Spin * dt;
        Spin *= MathF.Exp(-f.SpinDrag * dt);
        if (Position.Z > 0) return;
        Position.Z = 0;
        if (Velocity.Z < -.92f)
        {
            Velocity *= new Vector3(.64f,.64f,-f.Restitution);
            Spin *= .52f;
            return;
        }
        Velocity.Z = 0;
        Velocity *= MathF.Exp(-f.Friction * dt);
        Spin *= MathF.Exp(-7 * dt);
        Angles.X *= MathF.Exp(-10 * dt);
        Angles.Y *= MathF.Exp(-10 * dt);
        Settled = Velocity.LengthSquared() < .003f && MathF.Abs(Angles.X)+MathF.Abs(Angles.Y) < .04f;
    }
}

public struct CrashMote
{
    public CrashParticle Kind;
    public Vector3 P, V;
    public float Age, Life, Size;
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
    private void SkipOverGround()
    {
        float incoming = _crashSink;
        _crashSink = -incoming * Motion.Restitution[GroundBounces];
        _crashVelocityX *= Motion.BounceRetention;
        _crashVelocityY *= Motion.BounceRetention;
        GroundBounces++;
        ReleaseDue(true);
        Spray(CrashPosition, GroundBounces == 1 ? 32 : 18, true);
        for (int j=0;j<15;j++)
        {
            float a=j*MathF.Tau/15;
            var drift=new Vector3(2.8f*MathF.Cos(a),2.8f*MathF.Sin(a),.42f+SampleDebris()*.6f);
            _motes!.Add(new CrashMote {Kind=CrashParticle.Dust, P=CrashPosition, V=drift,
                Size=1.2f+SampleDebris()*.65f, Life=1.06f, Seed=j});
        }
        CrashRoll = _crashSpin * (GroundBounces == 1 ? .42f : -.32f);
    }

    private void Slide(float dt)
    {
        _slideTime+=dt;
        _crashVelocityX*=MathF.Exp(-Motion.Friction*dt);
        _crashVelocityY*=MathF.Exp(-Motion.Friction*dt);
        X+=_crashVelocityX*dt;
        Y+=_crashVelocityY*dt;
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
        float along = part == AirPart.Tail ? -.61f : part == AirPart.Cabin ? .54f : -.08f;
        var origin = CrashPosition + CrashAxis(along, side * .55f);
        origin.Z = MathF.Max(0, origin.Z);
        var velocity = CrashVelocity * (impact ? .63f : .86f)
            + CrashAxis(along * 1.6f, side * ActiveDeath!.Fragments.Spread);
        if (impact)
        {
            origin.Z = .03f;
            velocity.Z = .6f + SampleDebris() * 1.3f;
        }
        else velocity.Z += .45f + SampleDebris() * 1.1f;
        float sign = side == 0 ? _crashSpin : side;
        _parts.Add(new AirFragment {
            Part=part, Position=origin, Velocity=velocity, Angles=CrashAngles,
            Spin=ActiveDeath.Fragments.Spin * new Vector3(sign * (2 + SampleDebris()*4), 2.8f - SampleDebris()*6, sign * (1 + SampleDebris()*3))
        });
        if (side != 0 && !IsHelicopter) _crashTornWings++;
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

    private void StepDebris(float dt)
    {
        if (_parts == null || _motes == null) return;
        foreach (var p in _parts) p.Step(dt, ActiveDeath!.Fragments);
        for (int i=_motes.Count-1;i>=0;--i)
        {
            var m=_motes[i];
            m.Age+=dt;
            if (m.Age>=m.Life) { _motes.RemoveAt(i); continue; }
            bool hot=m.Kind==CrashParticle.Smoke, dust=m.Kind==CrashParticle.Dust;
            m.V *= MathF.Exp(-(hot?1.4f:dust?2.4f:.66f)*dt);
            m.V.Z += (hot?1.6f:dust?.18f:-5.4f)*dt;
            m.P += m.V*dt;
            if (m.P.Z < 0) { m.P.Z=0; m.V *= new Vector3(.58f,.58f,-.24f); }
            _motes[i]=m;
        }
        if (!IsCrashing && DeadTime>3) return;
        _nextPuff-=dt;
        while (_nextPuff<=0)
        {
            _nextPuff+=IsCrashing?.019f:.05f;
            float side=Detached(AirPart.Tail) ? 0 : (++_nozzle%2==0 ? 1 : -1)*FailureProfile.ExhaustSpacing;
            float offset=Detached(AirPart.Center)?.32f:Detached(AirPart.Tail)?-.21f:FailureProfile.ExhaustX;
            Vector3 start=IsCrashing?CrashPosition+CrashAxis(offset,side):CrashPosition;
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
        _crashTime+=dt;
        float t=_crashTime;
        var m = Motion;
        ReleaseDue();
        float lift = GroundBounces == 0 ? m.Lift * MathF.Exp(-m.LiftDecay*t) : 0;
        float drag = t < m.InitialDragTime ? m.InitialDrag ?? m.Drag : m.Drag;
        if (t < m.PullUpTime) _crashSink -= m.PullUp*dt;

        if (m.Bank is float bank)
        {
            float target = _crashTornWings == 0 ? bank : m.TornBank ?? bank;
            CrashRoll = MoveTowards(CrashRoll,_crashSpin*target,m.BankSpeed*dt);
        }
        else if (m.RollWave != 0)
            CrashRoll = _crashSpin*m.RollWave*MathF.Sin(m.RollFrequency*t);
        else
            CrashRoll += _crashSpin*(m.RollRate + m.RollGain*Math.Clamp((t-m.RollDelay)/m.RollRamp,0,1))*dt;
        float yaw = m.YawRate + m.YawGain*Math.Clamp(t/m.YawRamp,0,1);
        _bodyAngle += (_yawMultiplier*yaw + m.BankTurn*CrashRoll)*dt;

        float speed = MathF.Sqrt(_crashVelocityX*_crashVelocityX+_crashVelocityY*_crashVelocityY);
        float angle = RotateTowards(MathF.Atan2(_crashVelocityY,_crashVelocityX),_bodyAngle,m.Turn*dt);
        float q=speed/MathF.Max(.001f,_crashLaunchSpeed);
        float support=lift*q*q*(1-.47f*_crashTornWings)*MathF.Cos(CrashRoll);
        _crashSink+=dt*(m.Gravity*(1-support)-m.VerticalDrag*_crashSink*MathF.Abs(_crashSink));
        speed*=MathF.Exp(-(drag*FailureProfile.DragScale+.095f*_crashTornWings)*dt);
        _crashVelocityX=speed*MathF.Cos(angle);
        _crashVelocityY=speed*MathF.Sin(angle);
        float step=_crashSink>0 ? MathF.Min(dt,Altitude/_crashSink) : dt;
        X+=_crashVelocityX*step;
        Y+=_crashVelocityY*step;
        Altitude=MathF.Max(0,Altitude-_crashSink*step);
        if (m.PitchRate != 0)
            PitchAngle += m.PitchRate*MathF.Min(1,t/m.PitchRamp)*dt;
        else
        {
            float pitch = m.Pitch ?? -MathF.Atan2(_crashSink,speed);
            pitch += m.PitchWave*MathF.Sin(t*m.PitchFrequency) + m.Flare*Math.Clamp(1-Altitude/m.FlareHeight,0,1);
            if (t < m.InitialPitchTime) pitch = m.InitialPitch ?? pitch;
            if (GroundBounces > 0 && m.BouncePitch != 0) pitch=Math.Clamp(-_crashSink*m.BouncePitch,-.32f,.49f);
            PitchAngle=MoveTowards(PitchAngle,pitch,m.PitchSpeed*dt);
        }
        if (Altitude>.0001f) return;
        Altitude=0;
        if (GroundBounces<m.Restitution.Length && _crashSink>m.BounceThreshold)
        {
            SkipOverGround();
            return;
        }
        if(m.SlideTime>0)
        {
            _track=new(32) { CrashPosition };
            _crashSink=0;
            return;
        }
        FinishAirframe();
    }

    private void FinishAirframe()
    {
        CrashImpactSpeed=MathF.Sqrt(_crashVelocityX*_crashVelocityX+_crashVelocityY*_crashVelocityY);
        Scatter(true);
        Spray(CrashPosition,60,true);
        ImpactCrash();
        ImpactActionsPending = true;
    }
}
