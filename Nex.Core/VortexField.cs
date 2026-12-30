#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

/// <summary>八向风的连续速度响应。换向保留速度与加速度，反向时穿过零。</summary>
public static class WindResponse
{
    public static void Step(int index,float dt,ref bool ready,ref Vector2 velocity,ref Vector2 acceleration)
    {
        var (x,y)=WindForces.Direction(index);
        Vector2 target=new(Abs(x)<1e-6f?0:x,Abs(y)<1e-6f?0:y);
        if (!ready)
        {
            velocity=target;
            acceleration=default;
            ready=true;
            return;
        }
        if (dt<=0) return;
        // (1+x) exp(-x)=.1 时 x≈3.88972。
        float omega=3.88972f/WeatherEvents.WindResponseSeconds;
        float decay=Exp(-omega*dt);
        var offset=velocity-target;
        var slope=acceleration+omega*offset;
        velocity=target+(offset+slope*dt)*decay;
        acceleration=(acceleration-omega*slope*dt)*decay;
    }
}

/// <summary>风柱脚点和力场以地图格为单位。渲染、作战、动植物都采样同一条轨迹。</summary>
public sealed class VortexField
{
    public WeatherType Type { get; private set; }
    public WeatherEventProfile? Profile { get; private set; }
    public bool Active { get; private set; }
    public int Generation { get; private set; }
    public Vector2 Center { get; private set; }
    public int FloorLevel { get; private set; }
    public Vector2 Previous { get; private set; }
    public Vector2 Wind { get; private set; }
    public Vector2 Heading { get; private set; }
    public float Age { get; private set; }
    public float Spin { get; private set; }
    public float Seed { get; private set; }
    public float Strength { get; private set; }
    public float Growth { get; private set; }
    public bool HasForce => Active && Strength>0 &&
        Profile is { Impact.Interaction:true } p && Strength>=p.Impact.MinForce;
    public float Handedness => Sign(Profile?.Rotation ?? 0);
    private Vector2 _air,_acceleration;
    private float _lastAge, _lastSpin;
    private Vector2 _lastWind, _lastHeading;
    private bool _ready;
    private bool[]? _cells;
    private bool _restart;
    private Vector2? _requested;
    private WeatherType _requestedType;
    private int _sequence;

    internal int StripGeneration;
    internal float StripTime;
    internal void ShareBounds(VortexField first)=>_cells=first._cells;
    public void LimitTo(bool[]? playable) => _cells=playable;
    public bool OnMap(GameWorld w,Vector2 q)
        => w.IsInside(q.X,q.Y) && (_cells==null || _cells[(int)q.Y*w.Width+(int)q.X]);
    public bool Suitable(GameWorld w,Vector2 q,bool water) => OnMap(w,q) &&
        (w.TerrainAt((int)q.X,(int)q.Y)==TerrainType.Water)==water &&
        (w.Climates==null || w.Climates.CanPlace((int)q.X,(int)q.Y,water));
    // A new column may form on either terrace. Its height is fixed only after placement.
    public bool CanStart(GameWorld w,Vector2 at,WeatherEventProfile p) =>
        Suitable(w,at,p.Water) && ClearPath(w,p,at,at,w.LevelAt((int)at.X,(int)at.Y));

    private static bool ClipAxis(float pos,float delta,float min,float max,ref float enter,ref float leave)
    {
        if(delta==0)return pos>=min && pos<=max;
        float t0=(min-pos)/delta,t1=(max-pos)/delta;
        enter=Max(enter,Min(t0,t1));
        leave=Min(leave,Max(t0,t1));
        return enter<=leave;
    }

    // Sweep the foot against expanded cliff cells. Endpoints alone miss diagonal
    // corners and narrow walls, both during long ticks and during frame interpolation.
    private bool ClearPath(GameWorld w,WeatherEventProfile p,Vector2 a,Vector2 b,int level)
    {
        if(!p.LockToLevel)return true;
        float r=p.CliffClearance;
        int left=Math.Max(0,(int)Ceiling(Min(a.X,b.X)-r)-1);
        int top=Math.Max(0,(int)Ceiling(Min(a.Y,b.Y)-r)-1);
        int right=Math.Min(w.Width-1,(int)Floor(Max(a.X,b.X)+r));
        int bottom=Math.Min(w.Height-1,(int)Floor(Max(a.Y,b.Y)+r));
        var delta=b-a;
        for(int y=top;y<=bottom;y++)
        for(int x=left;x<=right;x++)
        {
            if(_cells!=null && !_cells[x+y*w.Width])continue;
            if(w.LevelAt(x,y)==level && !w.BlocksVortex(x,y))continue;
            if(a==b)return false;
            float enter=0,leave=1;
            if(ClipAxis(a.X,delta.X,x-r,x+1+r,ref enter,ref leave) &&
               ClipAxis(a.Y,delta.Y,y-r,y+1+r,ref enter,ref leave))return false;
        }
        return true;
    }

    private bool CanMove(GameWorld w,WeatherEventProfile p,Vector2 to) =>
        Suitable(w,to,p.Water) && ClearPath(w,p,Center,to,FloorLevel);

    public Vector2 InterpolatedCenter(GameWorld w,float fraction)
    {
        if(!Active || Profile is not {} p || fraction>=1 || Previous==Center)return Center;
        var q=Vector2.Lerp(Previous,Center,Math.Clamp(fraction,0,1));
        return Suitable(w,q,p.Water) && ClearPath(w,p,Previous,q,FloorLevel)?q:Center;
    }

    // Keep the along-wall component. For a head-on approach choose the free tangent.
    // Persist the new heading so the following tick does not push through the bank.
    private bool Slide(GameWorld w,WeatherEventProfile p,ref Vector2 move)
    {
        float length=move.Length();
        Vector2 tx=new(MathF.CopySign(length,move.X),0),ty=new(0,MathF.CopySign(length,move.Y));
        if(Abs(move.Y)>Abs(move.X))(tx,ty)=(ty,tx);
        if(CanMove(w,p,Center+tx))move=tx;
        else if(CanMove(w,p,Center+ty))move=ty;
        else if(CanMove(w,p,Center-ty))move=-ty;
        else if(CanMove(w,p,Center-tx))move=-tx;
        else return false;
        Heading=Vector2.Normalize(new Vector2(move.X-move.Y,move.X+move.Y))*Heading.Length();
        return true;
    }

    public bool NeedsSite(WeatherEventProfile p) => _restart || Type!=p.Type || Age>=p.Lifetime;
    public bool Pending(WeatherType type) => _restart && type==_requestedType;
    public bool RequestSite(GameWorld w, WeatherType type, Vector2 point)
    {
        if (WeatherEvents.Find(type) is not { Enabled:true,Vortex:true } p ||
            !CanStart(w,point,p)) return false;
        _requested=point;
        _requestedType=type;
        _restart=true;
        return true;
    }

    public void Clear()
    {
        _physicsPath=null;
        _airRangeSquared=null;
        Type=WeatherType.Clear;
        Profile=null;
        _requested=null;
        Active=_ready=_restart=false;
        Age=Spin=Strength=Growth=0;
        _lastAge=_lastSpin=0;
        _lastWind=Wind;
        _lastHeading=Heading;
    }

    // 自动天气独立取样。按地图大小和本局出现次数混合，不消耗战斗随机数，也不看镜头或阵营。
    private bool AutomaticSite(GameWorld w,WeatherEventProfile p,out Vector2 at)
    {
        uint s=unchecked((uint)(w.Width*1877+w.Height*9923+_sequence*1973+(int)p.Type*9311));
        int total=w.Width*w.Height;
        int offset=(int)((s*2654435761u)%(uint)total);
        for (int k=0;k<total;k++)
        {
            int i=(offset+k)%total;
            at=new(i%w.Width+.5f,i/w.Width+.5f);
            if (CanStart(w,at,p)) return true;
        }
        at=default;
        return false;
    }

    public static float Ease(float x) => MotionKinematics.Smooth(x);

    // 1 倍投影坐标 (X, 2Y) 与地格位移互转，平移不受坡高和变焦影响。
    public static Vector2 Tiles(Vector2 v) => new((v.Y+v.X)/60,(v.Y-v.X)/60);
    public static Vector2 Project(GameWorld world,Vector2 at) =>
        new(30*(1+at.X-at.Y),15*(at.X+at.Y-world.LevelAt((int)at.X,(int)at.Y)));

    public void Step(GameWorld world,WeatherType type,float intensity,int windDirection,float dt)
    {
        if (WeatherEvents.Find(type) is not {Enabled:true,Vortex:true} p || intensity<=0)
        {
            if (Active || _restart || Type!=WeatherType.Clear) Clear();
            return;
        }
        _physicsPath=null;
        _airRangeSquared=null;
        WindResponse.Step(windDirection,dt,ref _ready,ref _air,ref _acceleration);
        Profile=p;
        if (NeedsSite(p))
        {
            Type=type;
            Age=Spin=0;
            Vector2 point=_requested.GetValueOrDefault();
            Active=(_requested.HasValue && type==_requestedType && CanStart(world,point,p)) ||
                AutomaticSite(world,p,out point);
            _restart=false;
            _requested=null;
            if(!Active){Strength=Growth=0;return;}
            Center=point;
            FloorLevel=world.LevelAt((int)point.X,(int)point.Y);
            Wind=Heading=_air;
            Generation=++_sequence;
            float seed=Generation*.618034f+(int)type*.73f;
            Seed=(seed-Floor(seed))*47;
        }
        if (!Active) return;
        // A live rules edit can make the old footprint invalid. Retire it in place.
        if(!ClearPath(world,p,Center,Center,FloorLevel))
        {
            Active=false;
            Strength=Growth=0;
            return;
        }
        Previous=Center;
        // Sample after any respawn. Interpolation must not link two vortices.
        _lastAge=Age;
        _lastSpin=Spin;
        _lastWind=Wind;
        _lastHeading=Heading;
        Age+=dt;
        float ramp=Min(p.RiseSeconds,.45f*p.Lifetime);
        Growth=Ease(Min(Age,p.Lifetime-Age)/ramp);
        Strength=Growth*Math.Clamp(intensity,0,1);
        float gust=.91f+.12f*Sin(Age*1.7f)+.09f*Sin(Age*.43f);
        Spin+=dt*p.Rotation*gust;
        float wave=.31f*Sin(Age*.82f+Seed)+.14f*Sin(Age*1.55f);
        Wind=Vector2.Lerp(Wind,_air,1-Exp(-dt*1.05f));
        var flow=Wind+wave*new Vector2(-Wind.Y,Wind.X);
        Heading=Vector2.Lerp(Heading,flow,1-Exp(-dt*1.48f));
        var move=Tiles(Heading*(dt*p.Travel*gust));
        if (move==default) return;
        // 沿岸偏转，两侧都被挡住则回流。大步长细分，不能跳过窄水道。
        int steps=Math.Max(1,(int)Ceiling(move.Length()*3));
        move/=steps;
        for (int i=0;i<steps;i++)
        {
            if(!CanMove(world,p,Center+move) && !Slide(world,p,ref move))
            {
                Heading*=-.42f;
                break;
            }
            Center+=move;
        }
    }

    // h in [0,1] measures altitude from the terrain. The same cubic drives the
    // condensation column, the cloud base and entrained debris, in units of height.
    public readonly record struct VortexPath(Vector2 A, Vector2 B, Vector2 C)
    {
        public Vector2 At(float h) => h*(A+h*(B+h*C));
    }

    // The simulation uses the current pose. The renderer needs the same
    // fractional step as the swept-up object, even on a 120/144 Hz screen.
    public (float Age,float Spin,Vector2 Wind,Vector2 Heading,VortexPath Path) RenderPhase(float fraction)
    {
        float f=Math.Clamp(fraction,0,1);
        float t=float.Lerp(_lastAge,Age,f);
        var wind=Vector2.Lerp(_lastWind,Wind,f);
        return (t,float.Lerp(_lastSpin,Spin,f),wind,Vector2.Lerp(_lastHeading,Heading,f),Curve(t,wind));
    }

    // 仅缓存当前模拟步。RenderPhase 仍按每帧的插值时刻采样。
    private VortexPath? _physicsPath;
    private float? _airRangeSquared;
    public VortexPath Path() => _physicsPath ??= Curve(Age,Wind);

    internal bool NearColumn(Vector2 point)
    {
        if (_airRangeSquared is not {} limit)
        {
            // 将三次曲线转换成贝塞尔控制点。整条轴线都在控制点的凸包内，
            // 所以能一次排除远处飞机，也不会漏掉被风吹偏的柱顶。
            var (a,b,c)=Path();
            float h=Profile!.ColumnHeight(Growth);
            float extent=Max(Tiles(a*(h/3)).LengthSquared(),Max(
                Tiles((2*a+b)*(h/3)).LengthSquared(),Tiles((a+b+c)*h).LengthSquared()));
            float range=Sqrt(extent)+Profile.Impact.AircraftRadius;
            _airRangeSquared=limit=range*range;
        }
        return Vector2.DistanceSquared(point,Center)<=limit;
    }

    private VortexPath Curve(float t,Vector2 wind)
    {
        float phase=Seed;
        bool dust=Type==WeatherType.DustDevil, fire=Type==WeatherType.FireWhirl;
        float lean=dust?.235f:fire?.171f:Type==WeatherType.Waterspout?.165f:.115f;
        Vector2 shear=lean*wind +
            new Vector2(.076f*MathF.Sin(.64f*t+phase),.054f*MathF.Cos(.53f*t+phase));
        Vector2 bow=new(.069f*MathF.Cos(.93f*t+phase),.041f*MathF.Sin(.69f*t-phase));
        Vector2 kink=new(.048f*MathF.Sin(1.31f*t+phase),.031f*MathF.Cos(.99f*t+phase));
        // Smooth wind shear plus two modes, both pinned at the foot and at the cloud.
        return new(.32f*shear+3.2f*bow-6*kink,.68f*shear-3.2f*bow+18*kink,-12*kink);
    }

    public float ForceAt(float distance)
    {
        if (!HasForce || Profile is not {} p || distance>=p.Impact.ForceRadius) return 0;
        var f=p.Impact;
        return Strength*(1-Ease(distance/f.ForceRadius));
    }

    public Vector2 GroundFlow(Vector2 point,float weight)
    {
        if (!HasForce || Profile is not {} p) return default;
        Vector2 radial=point-Center;
        float distance=radial.Length();
        if(distance<.001f)return default;
        var cfg=p.Impact;
        float speed=ForceAt(distance)/WeatherEvents.WindLoad.Inertia(weight);
        radial/=distance;
        // 内圈近似以常角速度整体转动，风眼两侧缓慢换向。重物的动量由调用者保留。
        float eye=cfg.EyeRadius*cfg.SwirlRadius;
        float t=eye>0 ? distance/eye : 1;
        float pull=cfg.PullSpeed*Ease(t);
        float swirl=cfg.SwirlSpeed*Min(1,t);
        return speed*MotionKinematics.Polar(radial,-pull,Handedness*swirl);
    }
}

public sealed partial class GameWorld
{
    public VortexField Vortex { get; private set; } = new();
    public VortexField SecondVortex { get; private set; } = new();
    public VortexField VortexFor(WeatherType source)=>SecondVortex.Active && SecondVortex.Type==source ? SecondVortex:Vortex;

    // Choose the stronger field only for a fresh encounter. A captured object keeps
    // its original source; the other column cannot advance its motion a second time.
    public VortexField VortexAt(Vector2 q)
    {
        var a=Vortex;
        var b=SecondVortex;
        if(!b.HasForce)return a;
        if(!a.HasForce)return b;
        float da=Vector2.Distance(q,a.Center),db=Vector2.Distance(q,b.Center);
        float fa=a.ForceAt(da),fb=b.ForceAt(db);
        return fb>fa || fb==fa && db<da ? b:a;
    }
    // Volcanic maps classify both lava and cliff faces as impassable rock.
    public Func<int,int,bool>? VortexWall { get; set; }
    internal bool BlocksVortex(int x,int y) =>
        (_foundations?[y*Width+x]==FoundationKind.Slope) ||
        (VortexWall?.Invoke(x,y) ?? TerrainAt(x,y)==TerrainType.Rock);
    public bool HasWeatherSimulation { get; private set; }
    private void StepVortex(float dt)
    {
        HasWeatherSimulation=true;
        var column=ColumnWeather;
        var first=column.ColumnType;
        var second=column.SecondColumnType;
        // If the first member fades sooner, promote the remaining object without
        // changing its center, lifetime, path, generation or captured units.
        if(first!=WeatherType.Clear && SecondVortex.Type==first && Vortex.Type!=first)
            (Vortex,SecondVortex)=(SecondVortex,Vortex);
        Vortex.Step(this,first,column.PowerOf(first),WindDirection,dt);
        if(second!=WeatherType.Clear)
        {
            SecondVortex.ShareBounds(Vortex);
            SecondVortex.Step(this,second,column.PowerOf(second),WindDirection,dt);
        }
        else if(SecondVortex.Type!=WeatherType.Clear || SecondVortex.Active)SecondVortex.Clear();
    }
}
#endif
