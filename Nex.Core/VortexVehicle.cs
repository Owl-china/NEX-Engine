#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
namespace Nex.Core;

public sealed partial class Unit
{
    // 车体与炮塔一起继承着陆朝向，二者相对方位不变。继续由地面转向逻辑接管。
    internal void TurnWithWind(float yaw)
    {
        _bodyAngle=IEEERemainder(_bodyAngle+yaw,Tau);
        _turretAngle=IEEERemainder(_turretAngle+yaw,Tau);
    }
}

public sealed partial class VortexFlight
{
    // 水平运动按地图格积分，升程沿用风柱的 1 倍投影像素，角度使用弧度。
    // 风柱曲线给出局部气流中心，不直接决定车的位置，也不强制车身跟随公转。
    private sealed class WindBody(float heading,float spin,Vector2 initial,float inertia)
    {
        internal readonly float Heading=heading, Inertia=inertia;
        internal Vector2 Velocity=initial,AxisVelocity,FreeThrow;
        internal Vector3 Angular;
        internal float Spin=spin,Vertical,Drag;
    }
    private readonly WindBody? _body;

    private static Vector2 Limited(Vector2 v,float limit)
    {
        float length=v.LengthSquared();
        return length>limit*limit ? v*(limit/Sqrt(length)) : v;
    }

    private float Gravity => 2*_rule.LiftHeight/(_rule.FallSeconds*_rule.FallSeconds);

    private void CarryBody(WindBody b,VortexField f,float dt,float elapsed,float datum=0)
    {
        if(dt<=0)return;
        float lag=_rule.AirDragSeconds*b.Inertia;
        // 刚切入风柱时保留进场动量，机体受力在响应时间内逐步建立。
        float coupling=_air==null ? 1 : 1-Exp(-(_age-.5f*Min(dt,_age))/(_rule.AircraftResponseSeconds*b.Inertia));
        float blend=1-Exp(-dt*coupling/lag);
        float entry=_air?.EntryHeight??0;
        float load=Max(.01f,_heightLimit-entry);
        float high=Math.Clamp((Height-entry)/load,0,1);
        float spin=(f.Spin-b.Spin)/dt*Tau;
        b.Spin=f.Spin;
        float phase=f.Spin*Tau+f.Seed+_azimuth;
        if(_air!=null)phase-=.5f*spin*dt;
        float gust=_rule.AirGust*(.6f*Sin(1.6f*phase)+.4f*Sin(.7f*phase+1.4f));

        // 飞机在气流外抛时继续上冲，保留垂直动量交给机体坠毁系统。地面物体仍按升限衰减。
        if(_air!=null)elapsed-=.5f*dt/_rule.CarrySeconds;
        float release=VortexField.Ease((elapsed-_rule.ShedStart)/(1-_rule.ShedStart));
        float climb=_air==null ? Sqrt(1-high) : float.Lerp(_rule.AircraftClimbFraction,1,release);
        float up=load/_rule.CarrySeconds*_rule.AirClimb*climb*f.Strength*(1+gust);
        float lift=float.Lerp(b.Vertical,up,blend);
        // 让升力提前衰减，避免碰到高度上限后突然停住。预留 v²/(2g) 的惯性上冲空间，
        // 即使自定义极短卷升、极长下落组合也不会在脱离后冲出风柱数倍高度。
        float half=dt*.5f, room=Max(0,_heightLimit-Height-half*b.Vertical);
        float launch=2*room/(half+Sqrt(half*half+2*room/Max(.001f,Gravity)));
        lift=Min(lift,Min(room/(lag+half),launch));
        Height=Min(_heightLimit,Height+half*(b.Vertical+lift));
        b.Vertical=lift;

        var last=Axis;
        Axis=ColumnAxis(f,Height+datum,_air!=null);
        // 移动风眼的速度经过惯性过滤，沿岸偏转、弯曲或换风时不会拖着车瞬移。
        var axisMotion=Limited((Axis-last)/dt,_rule.AirSpeedLimit);
        b.AxisVelocity=Vector2.Lerp(b.AxisVelocity,axisMotion,1-Exp(-2*dt/lag));
        // 风眼取步中点，机体也预估到同一时刻，否则低帧率下风力会一直落后半步。
        Vector2 offset=Position-.5f*(Axis+last);
        if(_air!=null)offset+=b.Velocity*half;
        float peak=_air==null ? _rule.SwirlRadius*_rule.EyeRadius : _rule.AircraftRadius*_rule.AircraftEyeFraction;
        float eye=Max(.04f,peak*(.76f+.62f*high));
        float q2=offset.LengthSquared()/(eye*eye);
        // 内圈近似刚体旋转，外圈切向风速随半径反比衰减。压差牵引在外抛前逐渐卸载。
        float rotation=spin*_orbitalSpeed*_rule.AirSwirl*(1+gust*.48f);
        Vector2 swirl=new(-offset.Y,offset.X);
        swirl*=rotation*2/(1+q2);
        float pull=_air==null ? _rule.PullSpeed : _rule.AircraftPullSpeed;
        float intake=pull*(1-release)/Sqrt(eye*eye*.45f+offset.LengthSquared());
        Vector2 eddy=new(Sin(phase*.83f),Cos(phase*1.27f));
        eddy*=(_rule.SwirlSpeed*_rule.AirGust);
        var wind=b.AxisVelocity+f.Strength*(swirl-offset*intake+eddy);
        var velocity=Vector2.Lerp(b.Velocity,Limited(wind,_rule.AirSpeedLimit),blend);
        Position+=.5f*(b.Velocity+velocity)*dt;

        // 将实际加速度投到车体前轴和侧轴。用阻尼弹簧表现惯性与不平衡的悬挂载荷。
        Vector2 force=(velocity-b.Velocity)/dt;
        b.Velocity=velocity;
        if(_air!=null)
        {
            TurnAirframe(_air,b,force,rotation*f.Strength,dt);
            return;
        }
        var (s,c)=SinCos(b.Heading+Yaw);
        float forward=c*force.X+s*force.Y,side=c*force.Y-s*force.X;
        float loose=VortexField.Ease(high*4)*_rule.AirTilt;
        float pitch=loose*Atan2(forward,10f),roll=loose*Atan2(side,8f);
        float w=Min(13f,2.3f/lag);
        float spring=1+1.42f*w*dt+w*w*dt*dt;
        b.Angular.X=(b.Angular.X+dt*w*w*(pitch-Pitch))/spring;
        b.Angular.Y=(b.Angular.Y+dt*w*w*(roll-Roll))/spring;
        float turn=(spin*_orbitalSpeed*.73f+.24f*roll)*loose;
        b.Angular.Z=float.Lerp(b.Angular.Z,turn,blend);
        Pitch+=b.Angular.X*dt;
        Roll+=b.Angular.Y*dt;
        Yaw+=b.Angular.Z*dt;
    }

    private void PlanThrow(WindBody b,float reach)
    {
        // 解 z0 + v0 t - g t²/2 = 0。初始垂向速度为零时退化到原来的落差计时。
        float gravity=Gravity;
        _fallTime=(b.Vertical+Sqrt(b.Vertical*b.Vertical+2*gravity*_releaseHeight))/Max(gravity,.001f);
        if(_rule.KeepLandingHeading)
            _finalYaw=_releaseYaw+.68f*b.Angular.Z*_fallTime;
        var drift=b.Velocity*_fallTime;
        // x(t)=v0 t/(1+k t)。通过空气阻力限制射程，保留起点速度和切线。
        b.Drag=Max(_rule.CoastDrag*_fallTime/b.Inertia,drift.Length()/Max(.001f,reach)-1);
        b.FreeThrow=reach>0 ? drift/(1+b.Drag) : Vector2.Zero;
        Target=_origin+b.FreeThrow;
    }

    private void Coast(WindBody b,float t)
    {
        float settle=VortexField.Ease(t);
        Height=(1-t)*(_releaseHeight*(1+t)+b.Vertical*_fallTime*t);
        // 只有非法落点才有修正量，起点和终点的修正速度均为零。
        var correction=Target-(_origin+b.FreeThrow);
        Position=t>=1 ? Target : _origin+b.FreeThrow*(t*(1+b.Drag)/(1+b.Drag*t))+correction*settle;
        if(Landing!=VortexLanding.None)Approach(t);
        else
        {
            float tangent=_fallTime*t*(1-t)*(1-t);
            Pitch=_releasePitch*(1-settle)+b.Angular.X*tangent;
            Roll=_releaseRoll*(1-settle)+b.Angular.Y*tangent;
            Yaw=float.Lerp(_releaseYaw,_finalYaw,settle)+b.Angular.Z*tangent;
        }
    }

    // 可玩区既可能是矩形，也可能有斜边或空洞。保留沿边界的速度，把受阻分量
    // 截到上一有效格的内沿。同步修正积分位置，避免单位留在原地而轨迹在图外越走越远。
    internal Vector2 SlideOnBoundary(GameWorld world,Vector2 from)
    {
        if(_body==null || !world.Vortex.OnMap(world,from))return from;
        var cell=new Vector2(Floor(from.X),Floor(from.Y));
        var edge=new Vector2(BitDecrement(cell.X+1),BitDecrement(cell.Y+1));
        var nearest=Vector2.Clamp(Position,cell,edge);
        Vector2 x=new(Position.X,nearest.Y),y=new(nearest.X,Position.Y);
        var slide=nearest;
        if(world.Vortex.OnMap(world,x))slide=x;
        if(world.Vortex.OnMap(world,y) && Vector2.DistanceSquared(y,Position)<Vector2.DistanceSquared(slide,Position))
            slide=y;
        if(slide.X!=Position.X)_body.Velocity.X=0;
        if(slide.Y!=Position.Y)_body.Velocity.Y=0;
        Position=slide;
        return slide;
    }

    internal void TransferHeading(Unit unit)
    {
        if(_body==null || !_rule.KeepLandingHeading)return;
        unit.TurnWithWind(_finalYaw);
        Yaw-=_finalYaw;
        _touchYaw-=_finalYaw;
        _finalYaw=0;
    }
}
#endif
