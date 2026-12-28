#if NEX_BETA
using System;
using Nex.Core;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

// 位置沿用 VortexField.Tiles 的 1 倍俯视像素。世界步驱动倒树，绘制只读取状态。
internal sealed class Windfall
{
    internal readonly V Direction;
    internal readonly float Length,Stop;
    internal float Angle { get; private set; }
    internal float Speed { get; private set; }
    internal float ImpactAt { get; private set; } = -1;
    internal float PullAt { get; private set; } = -1;
    internal bool Still { get; private set; }
    private readonly TreeFallTuning _config;
    private readonly VortexTuning _storm;
    private float _gust,_peakLift,_age;
    internal Windfall(V direction,float length,float support,float power,VortexTuning storm)
    {
        _config=WeatherEvents.TreeFall;
        _storm=storm;
        Direction=direction.LengthSquared()>.0001f ? V.Normalize(direction) : V.UnitX;
        Length=Max(1,length);
        // 落点比根高时提前碰地，下坡时允许越过水平，树冠厚度包含在 support 中。
        Stop=Acos(Math.Clamp(support/Length,-.6f,.8f));
        _gust=power;
    }

    internal void Step(float dt,float force) => Step(dt,force,force);

    internal void Step(float dt,float force,float lift)
    {
        if(Still || dt<=0)return;
        _gust=Max(_gust,force);
        _peakLift=Max(_peakLift,lift);
        // 细杆绕固定端的 I=mL²/3，质心在 L/2；撞地后撤去风力矩。
        float time=dt;
        while(time>0 && !Still)
        {
            float step=Min(time,1f/120);
            time-=step;
            _age+=step;
            float wind=ImpactAt<0 ? _config.Gust*(.55f+.7f*_gust)*Max(0,Cos(Angle)) : 0;
            Speed+=1.5f*step*(_config.Gravity*Sin(Angle)+wind)/Length;
            Angle+=Speed*step;
            if(lift>0 && ImpactAt<0 && _storm.WoodPieces>0 && _peakLift>=_storm.BreakForce &&
                Angle>=_config.PullAngle*(PI/180) && Angle<Stop)
            {
                PullAt=_age;
                Still=true;
                return;
            }
            if(Angle<Stop)continue;
            Angle=Stop;
            if(ImpactAt<0)
            {
                ImpactAt=_age;
                Speed=-Speed*_config.Bounce;
                Still=Speed==0;
            }
            else
            {
                Still=true;
                Speed=0;
            }
        }
    }

    internal V Ground => Direction*(Length*Sin(Angle));
    internal V Projected => new(Direction.X*Sin(Angle),Direction.Y*.5f*Sin(Angle)-Cos(Angle));
}

// 整株先沿共享风柱轨迹抬升。木段和叶簇在达到目标高度后才出现，随母体继续绕轴，入地前消散。
internal sealed class PlantFlight
{
    internal readonly VortexFlight Flight;
    internal readonly VortexTuning Rule;
    internal readonly bool Timber;
    internal float Age { get; private set; }
    internal float SplitAt { get; private set; } = -1;
    internal float SplitHeight { get; private set; }
    internal bool Split => SplitAt>=0;
    internal float Fraction => !Split ? 0 : Math.Clamp((Age-SplitAt)/
        (Rule.BurnToAsh ? Rule.AshSeconds : Rule.FragmentSeconds),0,1);
    internal float Alpha => (1-VortexField.Ease((Fraction-.56f)/.44f))*
        (1-VortexField.Ease(Flight.FallFraction*1.7f));

    internal PlantFlight(VortexField field,V root,bool timber)
    {
        Rule=field.Profile!.Impact;
        Timber=timber;
        float load=timber ? WeatherEvents.TreeFall.TreeLoad : WeatherEvents.TreeFall.BrushLoad;
        Flight=new(field,root,Rule.LiftWeight*load);
    }

    internal bool Step(VortexField field,float dt)
    {
        Age+=dt;
        if(Flight.Step(field,dt))return true;
        if(!Split && !Flight.Falling && Flight.Height>0 &&
            Flight.Height>=Rule.BreakHeight*Flight.HeightLimit)
        {
            SplitAt=Age;
            SplitHeight=Flight.Height;
        }
        return Alpha<=0;
    }

    // 围绕同一高度的实际弯曲轴线展开，每片有自己的相位和半径，无独立地面落点。
    internal V Offset(float seed,float phase)
    {
        float t=Fraction;
        var radial=Flight.Position-Flight.Axis;
        var (s,c)=SinCos(phase*t);
        V orbit=new(radial.X*c-radial.Y*s,radial.X*s+radial.Y*c);
        float spread=VortexField.Ease(t*3);
        V d=orbit*float.Lerp(1,.96f+.46f*seed,spread)-radial;
        float lift=Flight.Height*.26f*(seed-.45f)*Sin(t*PI);
        return new(30*(d.X-d.Y),15*(d.X+d.Y)-lift);
    }
}
#endif
