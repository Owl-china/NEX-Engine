#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
namespace Nex.Core;

/// <summary>
/// 所有卷吸物共享离地状态和落点协议。载具按受力积分，其他目标按半径和相位随弯曲风柱爬升。
/// 释放后沿切线抛出。不同载荷的可落脚地形由调用方检查。
/// </summary>
public sealed partial class VortexFlight
{
    public Vector2 Start { get; }
    public Vector2 Position { get; private set; }
    public Vector2 Target { get; private set; }
    public float Height { get; private set; }
    public float Pitch { get; private set; }
    public float Roll { get; private set; }
    public float Tumble => Roll+.32f*Pitch;
    public float Yaw { get; private set; }
    public float HeightLimit => _heightLimit;
    public Vector2 Axis { get; private set; }
    private readonly float _weight;
    internal float CrashSize => _rule.CrashSize;
    internal float CrashSeconds => _rule.CrashSeconds;
    public bool InColumn(VortexField field) => !Falling && field.HasForce && field.Generation==_generation && field.Type==Source;
    public bool Falling { get; private set; }
    public float FallFraction => !Falling ? 0 : _fallTime>0 ? Min(1,_age/_fallTime) : 1;
    public float Damage => _rule.LandingDamage*Math.Clamp(_releaseHeight/_rule.LiftHeight,0,1);
    internal int LandingSearch => _rule.LandingSearch;
    public float Recovery => _rule.LiftCooldown;
    public WeatherType Source { get; }
    private readonly VortexTuning _rule;
    private readonly int _generation;
    private readonly float _azimuth,_radius,_spinAtStart,_heightLimit,_orbitalSpeed,_direction,_lift,_throwScale;
    private float _age,_phase,_releaseHeight,_releasePitch,_releaseRoll,_releaseYaw,_finalYaw,_fallTime;
    private Vector2 _origin,_exit;

    // 进入外环的物体先卷绕，靠近轴线的物体受到更强的垂直升力。
    private static float Updraft(VortexTuning f,float distance,float radius) =>
        1-f.LiftShear*VortexField.Ease(distance/Max(.001f,radius));

    public static bool CanLift(VortexField field,float distance,float weight) =>
        CanLift(field,distance,weight,out _);

    // 树根、动物和单位在同一位置取同一股上升气流。切向风决定推移，不能代替升力。
    public static bool CanLift(VortexField field,float distance,float weight,out float lift)
    {
        lift=0;
        if(!field.HasForce || field.Profile is not { Impact:var f } || f.LiftHeight<=0 || f.LiftWeight<=0 ||
           f.CoreRadius<=0 || distance>f.CoreRadius || distance>=f.ForceRadius)return false;
        lift=field.Strength*Updraft(f,distance,f.CoreRadius);
        return lift>0 && weight<=f.LiftWeight*lift;
    }

    public VortexFlight(VortexField field,Vector2 position,float weight)
        : this(field,position,weight,field.Center,0) { }

    private VortexFlight(VortexField field,Vector2 position,float weight,Vector2 axis,float entryHeight)
    {
        _weight=weight;
        Axis=axis;
        Height=entryHeight;
        _rule=field.Profile!.Impact;
        _generation=field.Generation;
        Source=field.Type;
        Start=Position=Target=position;
        var offset=position-axis;
        _azimuth=_phase=Atan2(offset.Y,offset.X);
        _radius=offset.Length();
        _spinAtStart=field.Spin;
        _direction=field.Handedness;
        float capacity=entryHeight>0 ? _rule.AircraftWeightLimit : _rule.LiftWeight;
        float load=Math.Clamp(weight/Max(.01f,capacity),0,1);
        _lift=Updraft(_rule,_radius,entryHeight>0 ? _rule.AircraftRadius : _rule.CoreRadius);
        var response=WeatherEvents.WindLoad;
        _heightLimit=_rule.LiftHeight*(1-response.HeightLoss*load)*_lift;
        _orbitalSpeed=1.23f*(1-response.SpinLoss*load)*(.52f+.59f*_lift);
        _throwScale=1-response.ThrowLoss*load;
    }

    internal VortexFlight(VortexField field,Vector2 position,float weight,Unit unit,float dt)
        : this(field,position,weight)
    {
        if(unit.IsVehicle && _rule.VehicleMomentum)
        {
            var (x,y)=unit.RenderPosition(0);
            Vector2 motion=dt>0 ? (position-new Vector2(x,y))/dt : default;
            _body=new WindBody(unit.BodyAngle,field.Spin,unit.Slip.Velocity+motion,
                WeatherEvents.WindLoad.Inertia(weight));
        }
        _useSoldier=!unit.IsVehicle && _rule.TumbleInfantry &&
            !_rule.TumbleExclude.Contains(unit.ProfileType) && !_rule.TumbleExclude.Contains(unit.Type);
    }

    // 由地表/占格检查修正落点，弹道始终以修正后的点结束。
    public void LandAt(Vector2 target) => Target=target;

    public void Release()
    {
        if(Falling)return;
        _carriedSeconds=_age;
        Falling=true;
        _age=0;
        _releaseHeight=Height;
        _releasePitch=Pitch;
        _releaseRoll=Roll;
        _releaseYaw=Yaw;
        _finalYaw=Round((Yaw+_direction*1.45f)/Tau)*Tau;
        _fallTime=_rule.FallSeconds*Sqrt(Math.Clamp(Height/Max(.01f,_rule.LiftHeight),0,1));
        _origin=Position;
        float scale=Sqrt(Math.Clamp(Height/Max(.01f,_heightLimit),0,1));
        float reach=_rule.ThrowDistance*scale*_throwScale;
        if(_body!=null)PlanThrow(_body,reach);
        else Target=_origin+_exit*reach;
    }

    public bool Step(VortexField field,float dt) => Step(field,dt,null,0);

    internal bool Step(VortexField field,float dt,Unit? unit,float matchSeconds)
    {
        _previous=Pose;
        _stepSeconds=dt;
        if(!Falling && (!InColumn(field) ||
           _age>=_rule.CarrySeconds))
        {
            bool thrown=InColumn(field);
            Release();
            if(thrown && unit!=null)ChooseLanding(unit,matchSeconds);
        }
        _age+=dt;
        if(Falling)
        {
            float t=FallFraction;
            if(_body!=null)
            {
                Coast(_body,t);
                return t>=1;
            }
            Height=_releaseHeight*(1-t*t);
            Position=Vector2.Lerp(_origin,Target,t*(1.32f-.32f*t));
            if(Landing!=VortexLanding.None)
            {
                Approach(t);
                return t>=1;
            }
            float settle=1-VortexField.Ease(t);
            Pitch=_releasePitch*settle;
            Roll=(_releaseRoll+_direction*t*1.3f)*settle;
            Yaw=float.Lerp(_finalYaw,_releaseYaw,settle);
            return t>=1;
        }
        float u=Min(1,_age/_rule.CarrySeconds);
        if(_body!=null)
        {
            CarryBody(_body,field,dt,u);
            return false;
        }
        float entrain=VortexField.Ease(u*2.2f);
        float climb=VortexField.Ease(Min(1,u*1.21f));
        _phase=_azimuth+(field.Spin-_spinAtStart)*Tau*_orbitalSpeed;
        var (s,c)=SinCos(_phase);
        var radial=new Vector2(c,s);
        Vector2 tangent=new(-s*_direction,c*_direction);
        float radius=float.Lerp(_radius,_rule.SwirlRadius*(.44f+.36f*u+.12f*Sin(_phase)+.48f*(1-_lift)),entrain);
        Height=_heightLimit*climb*field.Strength*(.942f+.058f*Sin(_phase*2));
        float h=Math.Clamp(Height/field.Profile!.Height,0,1);
        Vector2 bend=VortexField.Tiles(field.Path().At(h)*field.Profile.Height);
        Axis=field.Center+bend;
        Position=Axis+radial*radius;
        _exit=Vector2.Normalize(.48f*radial+.87f*tangent);
        Pitch=entrain*(.25f+.68f*Sin(1.33f*_phase));
        Roll=entrain*(.79f*Cos(1.12f*_phase)+_direction*.67f);
        Yaw=(_phase-_azimuth)*1.18f;
        return false;
    }
}

/// <summary>只在接触时点燃；离开高温区后按点燃时的规则衰减。</summary>
public struct VortexHeat
{
    private float _left,_duration,_dps,_ignition;
    private bool _inContact;
    internal float Remaining => _left;
    public bool Active => _inContact || Level>0 || _left>0;
    public bool AshOnDeath { get; private set; }
    public float Level { get; private set; }

    // 人和动物共用同一高度门槛。离地后先显火，再开始结算热伤害。不把本次火势带到落地动画。
    public float AdvanceLiving(VortexField field,float local,float dt,VortexFlight? carried)
    {
        if(field.Profile is not { Impact.AirBurnOnly:true } storm)return Advance(field,local,dt);
        this=default;
        var rule=storm.Impact;
        if(rule.ContactDPS<=0 || carried==null || !carried.InColumn(field) || carried.Height<=0)return 0;
        float threshold=rule.BurnHeight*carried.HeightLimit;
        float ignition=VortexField.Ease(carried.Height/Max(.01f,threshold));
        Level=ignition*field.Strength;
        AshOnDeath=rule.BurnToAsh;
        return carried.Height<threshold ? 0 : dt*rule.ContactDPS*Level;
    }

    // 车体单次点燃的时钟在接触期间也前进。火区内仍受直接伤害，脱离时只烧剩余时间。
    public float Advance(VortexField field,float local,float dt,bool vehicle=false)
    {
        var rule=local>0 ? field.Profile?.Impact : null;
        float direct=rule==null ? 0 : vehicle && rule.VehicleContactDPS>=0 ? rule.VehicleContactDPS : rule.ContactDPS;
        if(vehicle && direct>0 && rule is { VehicleBurnSeconds:>=0 })
        {
            if(!_inContact && _left<=0)
            {
                _duration=_left=rule.VehicleBurnSeconds;
                _ignition=0;
            }
            _inContact=true;
            _ignition=Max(_ignition,local);
            _dps=rule.BurnDPS*_ignition;
            _left=Max(0,_left-dt);
            Level=_left>0 ? _ignition*_left/_duration : 0;
            return dt*direct*local;
        }
        _inContact=false;
        if (direct>0 && rule!=null)
        {
            AshOnDeath=rule.BurnToAsh && !vehicle;
            _duration=_left=rule.BurnSeconds;
            // 渐弱的外围气流不会在最后一帧抹掉火芯积热，擦边时也不会突然满身起火。
            _ignition=Max(local,Level*Max(0,1-dt/Max(.001f,_duration)));
            _dps=rule.BurnDPS*_ignition;
            Level=_ignition;
            return dt*direct*local;
        }
        Level=0;
        if (_left<=0) return 0;
        float span=Min(dt,_left);
        float amount=_dps*span*(_left-.5f*span)/_duration;
        _left-=span;
        Level=_ignition*_left/_duration;
        return amount;
    }
}
#endif
