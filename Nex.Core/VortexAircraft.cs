#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

public sealed partial class Unit
{
    internal bool ForcedWindLoss(DeathCause cause) => LiftedByVortex &&
        (IsAircraft ? CarriedByWind!.FatalEjection && cause==CarriedByWind.AircraftCause
                    : !IsVehicle && cause==DeathCause.VortexCapture);

    internal (Vector3 Speed,Vector3 Rotation) WindMotionSample => (_lastVelocity,_lastRotation);

    internal void FlyWithWind(VortexFlight flight, float altitude, float dt)
    {
        var before=SampleLivePose();
        SetPosition(flight.Position.X,flight.Position.Y);
        Altitude=altitude;
        if (FlightTerrain!=null)
        {
            var (surface,minimum)=FlightTerrain.Sample(X,Y);
            TerrainBelow=surface;
            Altitude=Max(Altitude,minimum);
        }
        TurnWithWind(NormalizeAngle(flight.AirHeading-_bodyAngle));
        PitchAngle=flight.Pitch;
        BankAngle=-flight.Roll;
        UpdateRotor(dt);
        // 通过正常飞行的惯性采样交接给坠机系统。导航状态、航点、目标和弹药均不改写。
        TrackLiveMotion(before,dt);
    }
}

public sealed partial class VortexFlight
{
    // 高度相对于卷入点的地平面，位置按地图格积分。跨越坡面时维持世界高度。
    private sealed class Airframe(float entryHeight,float ground,float cell,bool crash)
    {
        internal readonly bool Crash=crash;
        internal readonly float EntryHeight=entryHeight, Ground=ground, Cell=cell;
        internal Vector2 EntryVelocity, ReleaseVelocity, Departure;
        internal double Carried;
        internal float ContactTime,Strength;
        internal Vector3 Torque;
        internal float StartYaw, StartPitch, StartRoll, RestoreYaw;
    }

    private readonly Airframe? _air;
    internal float AirFire { get; private set; }
    internal bool FatalEjection => _air is {Crash:true} && Falling;
    internal DeathCause AircraftCause => Source==WeatherType.FireWhirl ? DeathCause.FireWhirl : DeathCause.VortexImpact;
    internal float AirHeading => _body!.Heading+Yaw;
    // 飞行积分相对入卷点，表现和碰撞使用当前地面的实际净空。
    internal float LocalHeight(Unit u) => _air is {} air ? u.Altitude*air.Cell : Height;
    internal float AirDamage(float hp) => Falling ? 0 :
        Min(_rule.AircraftDPS*AirFire*_air!.ContactTime,Max(0,hp-_rule.AircraftBurnFloor));

    private static Vector2 ColumnAxis(VortexField field,float height,bool airborne)
    {
        var profile=field.Profile!;
        float column=airborne ? profile.ColumnHeight(field.Growth) : profile.Height;
        return field.Center+VortexField.Tiles(field.Path().At(Math.Clamp(height/column,0,1))*column);
    }

    internal static VortexFlight? CatchPlane(GameWorld world,Unit unit,float cell,float dt,VortexField? candidate=null)
    {
        var field=candidate??world.Vortex;
        var profile=field.Profile!;
        var rule=profile.Impact;
        Vector2 p=new(unit.X,unit.Y);
        if(!field.NearColumn(p) || !field.OnMap(world,p))return null;
        float ground=CrashSurfaces.GroundAt(world,unit.X,unit.Y);
        float height=unit.Altitude*cell;
        float local=height+(ground-CrashSurfaces.GroundAt(world,field.Center.X,field.Center.Y))*cell;
        if(local<=0 || local>profile.ColumnHeight(field.Growth))return null;
        var axis=ColumnAxis(field,local,true);
        float distance=Vector2.Distance(p,axis);
        if(distance>rule.AircraftRadius)return null;
        float weight=WeatherEvents.UnitWeight(unit,rule);
        if(weight>rule.AircraftWeightLimit*field.Strength*Updraft(rule,distance,rule.AircraftRadius))return null;
        // 通过高度和重量筛选后只取一次样。沿用风柱的可重放取样，不消耗战斗随机数。
        bool crash=rule.AircraftCrash;
        if(crash && unit.IsHelicopter)
        {
            uint sample=unit.VortexSample(field.Generation,world.MatchSeconds);
            float draw=(sample>>9)*(100f/8388608f);
            crash=draw>=rule.HelicopterRecoveryChance;
        }
        return new VortexFlight(field,p,weight,axis,new Airframe(height,ground,cell,crash),unit,dt,local);
    }

    private VortexFlight(VortexField field,Vector2 p,float weight,Vector2 axis,Airframe air,Unit plane,
        float dt,float local) : this(field,p,weight,axis,air.EntryHeight)
    {
        _air=air;
        air.Strength=field.Strength;
        _heightLimit=Height+Min(_heightLimit,Max(0,field.Profile!.Height-local));
        var (x,y)=plane.RenderPosition(0);
        air.EntryVelocity=(p-new Vector2(x,y))/dt;
        var (motion,omega)=plane.WindMotionSample;
        _body=new WindBody(plane.BodyAngle,field.Spin,air.EntryVelocity,WeatherEvents.WindLoad.Inertia(weight))
        {
            Vertical=motion.Z*air.Cell,
            Angular=new(omega.Y,omega.X,omega.Z)
        };
        Pitch=plane.PitchAngle;
        Roll=-plane.BankAngle;
    }

    // 机身追随相对风眼的实际航迹。速度过零时逐渐把方向控制交给气流旋转，
    // 避免 atan2 在机头穿过零速点时突然反向。俯仰、横滚、偏航共用二阶阻尼响应。
    private void TurnAirframe(Airframe air,WindBody b,Vector2 force,float spin,float dt)
    {
        Vector2 relative=b.Velocity-b.AxisVelocity;
        float reference=Max(.01f,_rule.AircraftPullSpeed);
        float speed=relative.Length();
        float course=Atan2(relative.Y,relative.X);
        float track=speed*speed/(speed*speed+reference*reference*.1f);
        float slip=IEEERemainder(course-AirHeading,Tau);
        float lateral=(relative.X*force.Y-relative.Y*force.X)/Max(.01f,speed);
        float curve=lateral/Max(reference,speed);
        float yawSpeed=float.Lerp(spin,curve,track);
        float climb=Atan2(b.Vertical/air.Cell,Max(reference,speed));
        float level=reference/(_rule.AirDragSeconds*b.Inertia);
        float bank=-Atan2(lateral,level)*track;
        var (s,c)=SinCos(AirHeading);
        float pitch=climb-Atan2(c*force.X+s*force.Y,level)*_rule.AirGust;
        float k=2/(_rule.AircraftResponseSeconds*b.Inertia);
        var error=new Vector3(pitch*_rule.AirTilt-Pitch,bank*_rule.AirTilt-Roll,track*slip);
        var target=new Vector3(0,0,yawSpeed);
        float kd=k*dt;
        b.Angular=(b.Angular+kd*(k*error+2*target))/((1+kd)*(1+kd));
        Pitch+=b.Angular.X*dt;
        Roll+=b.Angular.Y*dt;
        Yaw+=b.Angular.Z*dt;
    }

    private void BeginAirExit(Airframe air,WindBody body)
    {
        Falling=true;
        _fallTime=_rule.AircraftEjectSeconds;
        _age=0;
        _releaseHeight=Height;
        air.ReleaseVelocity=body.Velocity;
        air.StartPitch=Pitch;
        air.StartRoll=Roll;
        air.StartYaw=Yaw;
        air.RestoreYaw=Yaw-IEEERemainder(Yaw,Tau);

        // 机身保留已有速度。最后一股气流沿脱离点的切线向外展开，经过轴心时
        // 由来速确定切线，避免半径趋零时方向无定义或沿固定世界方向弹射。
        var arm=Position-Axis;
        var relative=body.Velocity-body.AxisVelocity;
        var (s,c)=SinCos(AirHeading);
        Vector2 forward=relative.LengthSquared()>1e-6f ? Vector2.Normalize(relative) : new(c,s);
        float sign=_direction==0 ? 1 : _direction;
        Vector2 radial=arm.LengthSquared()>1e-6f ? Vector2.Normalize(arm) : new(sign*forward.Y,-sign*forward.X);
        Vector2 tangent=sign*new Vector2(-radial.Y,radial.X);
        var (outward,along)=SinCos(_rule.AircraftEjectAngle*PI/180);
        Vector2 jet=tangent*along+radial*outward;
        float impart=_throwScale*air.Strength;
        air.Departure=MotionKinematics.Limit(body.Velocity+jet*(_rule.AircraftEjectSpeed*impart),_rule.AirSpeedLimit);
        // 侧向来风使外翼翻起，迎头来风使机头下沉。角动量沿用坠毁系统的滚转、俯仰、偏航顺序。
        float side=c*jet.Y-s*jet.X, nose=c*jet.X+s*jet.Y;
        air.Torque=new Vector3(-side,-Abs(nose),sign*Abs(side))*(_rule.AircraftEjectSpin*impart);
    }

    internal Unit.AirImpulse ExitImpulse()
    {
        var air=_air!;
        return new(air.Departure-air.ReleaseVelocity,air.Torque,_fallTime,Roll);
    }

    // 直升机成功复飞与非致命风柱共用拉平过程。保留当前生命、弹药以及原有导航任务。
    private void RecoverAircraft(Airframe air,WindBody body,float dt)
    {
        float t=FallFraction, ease=VortexField.Ease(t);
        var thrown=Vector2.Lerp(air.ReleaseVelocity,air.Departure,1-Exp(-_age/(_rule.AirDragSeconds*body.Inertia)));
        var velocity=Vector2.Lerp(thrown,air.EntryVelocity,ease);
        Position+=(body.Velocity+velocity)*(.5f*dt);
        body.Velocity=velocity;
        float coast=t*_fallTime*(1-t)*(1-t);
        Yaw=float.Lerp(air.StartYaw,air.RestoreYaw,ease)+body.Angular.Z*coast;
        Pitch=air.StartPitch*(1-ease)+body.Angular.X*coast;
        Roll=air.StartRoll*(1-ease)+body.Angular.Y*coast;
        Height=float.Lerp(_releaseHeight,air.EntryHeight,ease)+body.Vertical*coast;
    }

    internal bool StepAircraft(GameWorld world,Unit plane,float dt)
    {
        var air=_air!;
        var body=_body!;
        var field=world.VortexFor(Source);
        if(!Falling && (!InColumn(field) || _age>=_rule.CarrySeconds))
            BeginAirExit(air,body);
        if(!Falling)
        {
            // 接触时间的最后一帧只计剩余部分，不因固定步长舍入多烧一帧。
            air.ContactTime=(float)Math.Min(dt,_rule.CarrySeconds-air.Carried);
            air.Strength=field.Strength;
            air.Carried=Math.Min(_rule.CarrySeconds,air.Carried+dt);
            _age=(float)air.Carried;
            float datum=(air.Ground-CrashSurfaces.GroundAt(world,field.Center.X,field.Center.Y))*air.Cell;
            CarryBody(body,field,dt,Min(1,_age/_rule.CarrySeconds),datum);
            if(_rule.AircraftDPS>0)AirFire=field.Strength;
        }
        else
        {
            _age+=dt;
            AirFire=0;
            if(FatalEjection)
            {
                // 释放当步延续实际动量，保留最后的姿态和导数。之后只有坠机系统写位置。
                Position+=body.Velocity*dt;
                Height+=body.Vertical*dt;
                Pitch+=body.Angular.X*dt;
                Roll+=body.Angular.Y*dt;
                Yaw+=body.Angular.Z*dt;
            }
            else RecoverAircraft(air,body,dt);
        }
        if(!field.OnMap(world,Position))SlideOnBoundary(world,new(plane.X,plane.Y));
        float below=CrashSurfaces.GroundAt(world,Position.X,Position.Y);
        // 甩出路径本身不能被误判为落地。舰载机和直升机也遵守同一条规则。
        float altitude=Max(air.EntryHeight/air.Cell,Height/air.Cell+air.Ground-below);
        plane.FlyWithWind(this,altitude,dt);
        return FatalEjection || Falling && _age>=_fallTime;
    }
}

public sealed partial class GameWorld
{
    private void StepWindAircraft(Unit u,float dt,ref int firstHeld,ref int secondHeld)
    {
        if(dt<=0)return;
        if(u.CarriedByWind is not {} flight)
        {
            if(!u.IsAirborne || u.IsDockedOnCarrier || u.IsMissileBody ||
               u.IsManualLanded || u.InMotion || u.IsDeployTransactional || u.IsDeployed ||
               u.BeingErased || u.PhaseDelay>0 || MatchSeconds<u.WindRecovery)return;
            var preferred=VortexAt(new(u.X,u.Y));
            for(int attempt=0;attempt<(SecondVortex.HasForce?2:1);attempt++)
            {
                var field=attempt==0?preferred:preferred==Vortex?SecondVortex:Vortex;
                ref int held=ref (field==SecondVortex?ref secondHeld:ref firstHeld);
                if(!field.HasForce || field.Profile?.Impact is not {Aircraft:true,AircraftRadius:>0,AircraftWeightLimit:>0} rule ||
                   held>=rule.MaxLifted || (u.Disabled && !rule.MoveDisabled))continue;
                if(VortexFlight.CatchPlane(this,u,Media.CellPixels,dt,field) is not {} caught)continue;
                u.ReleaseFlightField();
                u.CarriedByWind=caught;
                u.LastLift=caught.Height;
                held++;
                _vortexImpacts.Add(new(VortexContact.Lift,caught.Source,caught.Position,field.Strength,caught.Height,u.Id));
                break;
            }
            // The plane already advanced this tick. Integrate its captor next tick.
            return;
        }
        u.LastLift=u.VortexHeight;
        bool detached=flight.StepAircraft(this,u,dt);
        // 风柱自身只烧至临界状态，复飞不会回血。敌方武器仍可在途中击毁飞机。
        float damage=flight.AirDamage(u.Hp);
        if(damage>0)DamageUnit(u,damage,null,new DamageOrigin(DeathCause.FireWhirl,(u.X,u.Y),Warhead:"Fire"));
        if(!detached)return;
        _vortexImpacts.Add(new(VortexContact.Eject,flight.Source,flight.Position,0,u.VortexHeight,u.Id)
            {FatalCapture=flight.FatalEjection});
        if(flight.FatalEjection)
            DamageUnit(u,u.Hp,null,new DamageOrigin(flight.AircraftCause,(flight.Axis.X,flight.Axis.Y),
                Warhead:flight.AircraftCause==DeathCause.FireWhirl ? "Fire" : null));
        u.CarriedByWind=null;
        u.LastLift=0;
        u.WindRecovery=MatchSeconds+flight.Recovery;
    }
}
#endif
