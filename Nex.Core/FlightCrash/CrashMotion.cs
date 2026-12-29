using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

public static class AirframeGeometry
{
    // HVA 传入的是模型局部空间的质心。缓存按机型分开，不能按共享的切割参数串用。
    private static readonly Dictionary<string,Vector3?[]> Centers = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,Vector3> BodyCenters=new(StringComparer.OrdinalIgnoreCase);
    internal static Vector3 BodyCenter(string key)=>BodyCenters.GetValueOrDefault(key);
    public static void Register(string key,Vector3?[] centers,Vector3 bodyMass=default)
    {
        if (centers.Length!=5) throw new ArgumentException(nameof(centers));
        Centers[key]=(Vector3?[])centers.Clone();
        if(bodyMass==default)BodyCenters.Remove(key);else BodyCenters[key]=bodyMass;
    }
    internal static void Clear(){Centers.Clear();BodyCenters.Clear();}
    internal static Vector3? Center(string key,AirPart part) =>
        Centers.TryGetValue(key,out var parts) ? parts[(int)part] : null;
}

public sealed partial class Unit
{
    internal GameWorld? CrashWorld { get; set; }
    public float CrashRestHeight { get; private set; }
    public float CrashImpactEnergy { get; private set; }
    public float CrashMass => Motion.Mass>0 ? Motion.Mass : Weight;
    public Vector3 FailureVelocity => CrashVelocity;
    private Vector3 _lastVelocity, _lastRotation, _angularVelocity;
    private bool _hasLiveSample, _touched;
    private float _ground, _imbalanceRate, _tailPitchRate, _tailYawRate;
    private float _freeRoll, _freePitch;
    private CrashSurface _lastSurface;

    private (Vector3 P,Vector3 Angles) SampleLivePose() =>
        !IsAircraft || IsDead ? default : (new Vector3(X,Y,Altitude+CrashSurfaces.GroundAt(CrashWorld,X,Y)),
            new Vector3(-BankAngle,PitchAngle,_bodyAngle));

    private void TrackLiveMotion((Vector3 P, Vector3 Angles) before,float dt)
    {
        var now=SampleLivePose();
        _lastVelocity=(now.P-before.P)/dt;
        var da=now.Angles-before.Angles;
        da.Z=NormalizeAngle(da.Z);
        _lastRotation=da/dt;
        _hasLiveSample=true;
    }

    // 只给携带短时外力的坠机分配此快照。速度、角速度、坐标均沿用坠毁系统的单位。
    internal sealed record AirImpulse(Vector2 Delta,Vector3 Spin,float Seconds,float StartRoll)
    {
        internal float Fraction(float time)
        {
            float u=Math.Clamp(time/Seconds,0,1);
            return u*u*(3-2*u);
        }
    }
    private AirImpulse? _exitImpulse;

    // 在真实坠机子步中施加有限时长的冲量。累计量在两端导数为零，
    // 用子步两端之差分配，改变帧率或因高速增加碰撞采样不会重复施力。
    private float ApplyAirImpulse(float dt)
    {
        if(_exitImpulse is not {} impulse)return 1;
        float f=impulse.Fraction(_crashTime);
        float portion=f-impulse.Fraction(_crashTime-dt);
        _crashVelocityX+=impulse.Delta.X*portion;
        _crashVelocityY+=impulse.Delta.Y*portion;
        _angularVelocity+=impulse.Spin*portion;
        if(_crashTime>=impulse.Seconds)_exitImpulse=null;
        return f;
    }

    private void TrackBreakupSpin(Vector3 angular)
    {
        _worldSpin=CrashAxis(angular.X,0)+new Vector3(MathF.Sin(_bodyAngle)*angular.Y,
            -MathF.Cos(_bodyAngle)*angular.Y,angular.Z);
    }

    private void LaunchFromMotion()
    {
        var m=Motion;
        var fallback=MathF.Max(Speed*m.SpeedScale,m.MinSpeed);
        var v=new Vector3(fallback*MathF.Cos(_bodyAngle),fallback*MathF.Sin(_bodyAngle),-m.Sink);
        if (_hasLiveSample)
        {
            v.X=float.Lerp(v.X,_lastVelocity.X*m.SpeedScale,m.LinearInertia);
            v.Y=float.Lerp(v.Y,_lastVelocity.Y*m.SpeedScale,m.LinearInertia);
            v.Z=float.Lerp(v.Z,_lastVelocity.Z,m.VerticalInertia);
            _angularVelocity=_lastRotation*m.AngularInertia;
        }
        _crashVelocityX=v.X;
        _crashVelocityY=v.Y;
        _crashSink=-v.Z;
        _crashLaunchSpeed=MathF.Sqrt(v.X*v.X+v.Y*v.Y);
        _ground=CrashSurfaces.GroundAt(CrashWorld,X,Y);
        if (HitWingSign!=0) _crashSpin=HitWingSign;
#if NEX_BETA
        if(CarriedByWind is {FatalEjection:true} air)_exitImpulse=air.ExitImpulse();
#endif
    }

    private Vector3 CrashWind()
    {
#if NEX_BETA
        if(CrashWorld is {} world)
        {
            var (x,y)=WindForces.Direction(world.WindDirection);
            return new Vector3(x,y,0)*world.WindStrengthAt(X,Y);
        }
#endif
        return Vector3.Zero;
    }

    private void InertialRotation(float dt,float q)
    {
        var m=Motion;
        var bank=Detached(AirPart.Port)?1:0;
        bank-=Detached(AirPart.Starboard)?1:0;
        float pressure=q*q;
        float damping=MathF.Exp(-m.AngularDamping*dt);
        _imbalanceRate=(_imbalanceRate+(IsHelicopter?0:bank)*m.WingTorque*pressure*dt)*damping;
        if (Detached(AirPart.Tail))
        {
            _tailPitchRate=(_tailPitchRate-m.TailPitchTorque*pressure*dt)*damping;
            _tailYawRate=(_tailYawRate+_crashSpin*m.TailYawTorque*pressure*dt)*damping;
        }
        // 角动量和气动力贡献单独积分，避免下一子步的姿态控制器抹掉偏转。
        _freeRoll+=(_angularVelocity.X+_imbalanceRate)*dt;
        _freePitch+=(_angularVelocity.Y+_tailPitchRate)*dt;
        CrashRoll+=_freeRoll;
        PitchAngle+=_freePitch;
        _bodyAngle+=(_angularVelocity.Z+_tailYawRate)*dt;
        _angularVelocity*=damping;
    }

    private void RecordContact(CrashSurface surface)
    {
        _exitImpulse=null;
        _lastSurface=surface;
        CrashImpactSpeed=CrashVelocity.Length();
        CrashImpactEnergy=.5f*CrashMass*CrashVelocity.LengthSquared();
        bool enteringWater=surface.Water && !CrashInWater;
        ContactSurface(surface,CrashImpactEnergy);
        if (!_touched)
        {
            _touched=true;
            EmitDeath(DeathEvent.OnFirstContact);
        }
        if (enteringWater) EmitDeath(DeathEvent.OnWaterEntry);
    }

    // 坠落按世界高度推进。Altitude 对渲染、武器和事件始终表示当地地面以上的高度。
    private CrashSurface MoveOverTerrain(float dt,bool sliding)
    {
        float z=Altitude+_ground;
        X+=_crashVelocityX*dt;
        Y+=_crashVelocityY*dt;
        var s=CrashSurfaces.Sample(CrashWorld,X,Y);
        _ground=s.Ground;
        Altitude=MathF.Max(0,z-_ground-_crashSink*dt);
        if(s.Kind==CrashSurfaceKind.Forest && Altitude<=s.Height)
        {
            ContactSurface(s,.5f*CrashMass*CrashVelocity.LengthSquared());
            s=CrashSurfaces.Sample(CrashWorld,X,Y);
        }
        if(sliding || Altitude<=s.Height) Altitude=s.Height;
        return s;
    }

    private Vector3 SeparationArm(AirPart part,Vector3 fallback)
    {
        var f=ActiveDeath!.Fragments;
        if (f.UseCentroids<=0 || AirframeGeometry.Center(_previewProfile??Type,part) is not Vector3 center)
            return fallback;
        return Vector3.Lerp(fallback,CrashOrientation(center),f.UseCentroids);
    }

    Vector3 CrashOrientation(Vector3 value)=>Vector3.Transform(value,
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ,_bodyAngle)*
        Quaternion.CreateFromAxisAngle(Vector3.UnitY,-PitchAngle)*
        Quaternion.CreateFromAxisAngle(Vector3.UnitX,CrashRoll));

    // The body mass changes the tangential lever, never the point at
    // which a fragment visually separates from the airframe.
    Vector3 SpinArm(Vector3 arm)
    {
        var center=AirframeGeometry.BodyCenter(_previewProfile??Type);
        return center==default?arm:arm-CrashOrientation(center)*ActiveDeath!.Fragments.UseCentroids;
    }

    private static Vector3 Bounce(Vector3 incoming,Vector3 normal,float restitution,float retention)
    {
        float speed=Vector3.Dot(incoming,normal);
        return (incoming-speed*normal)*retention - MathF.Min(0,speed)*restitution*normal;
    }
}
