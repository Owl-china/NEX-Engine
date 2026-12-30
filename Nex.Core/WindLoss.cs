#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

// 只保留卷起时的轨迹和绘制数据，不持有 Unit，也不再寻路、占格、受击或触发落地。
public sealed class WindLoss
{
    private readonly VortexFlight _flight;
    private readonly VortexTuning _rule;
    private readonly float _life;
    private float _age, _ashBudget, _lastHeight;
    private Vector2 _last;
    private VortexHeat _heat;

    public int Id { get; }
    public int Owner { get; }
    public float Fire => _heat.Level;
    public float Height => _flight.Height;
    public Vector2 Position { get; private set; }
    public WeatherType Source => _flight.Source;
    internal bool Ash => _rule.BurnToAsh;

    internal WindLoss(Unit unit,VortexFlight flight,VortexTuning rule)
    {
        _flight=flight;
        _rule=rule;
        Id=unit.Id;
        Owner=unit.Owner;
        Position=_last=flight.Start;
        _life=rule.CarrySeconds*rule.InfantryVanishAt;
        _ashBudget=unit.Hp;
    }

    internal bool Advance(VortexField field,float dt)
    {
        // 停风、换位和到时都直接结束，不进入抛出状态。
        if(!_flight.InColumn(field) || _age+dt>=_life)return false;
        _last=Position;
        _lastHeight=Height;
        if(Ash)
        {
            // 只给火焰计时，保留原有起火高度和烧成灰的节奏，不再给已阵亡的单位扣血。
            float local=field.ForceAt(Vector2.Distance(Position,field.Center));
            _ashBudget-=_heat.AdvanceLiving(field,local,dt,_flight);
            if(_ashBudget<=0)return false;
        }
        _age+=dt;
        _flight.Step(field,dt);
        float fade=Min(_rule.TumbleVeil,_life*.5f);
        float pull=VortexField.Ease((_age-(_life-2*fade))/(2*fade));
        Position=Vector2.Lerp(_flight.Position,_flight.Axis,pull);
        return true;
    }

    public Vector2 RenderPosition(float f) => Vector2.Lerp(_last,Position,Math.Clamp(f,0,1));
    public float RenderHeight(float f) => float.Lerp(_lastHeight,Height,Math.Clamp(f,0,1));
    public WindFigurePose RenderFigure(float f)
    {
        var pose=_flight.SoldierPose(f,Id);
        if(pose.Figure==WindFigure.None)return default;
        // 原人物已从世界移除。在遮挡下交接，末段再随尘雾隐入柱心。
        if(pose.Figure!=WindFigure.Tumbling)return pose with { Figure=WindFigure.Covered,Dust=1 };
        float remaining=_life-pose.Time;
        float cover=VortexField.Ease(1-remaining/Min(_rule.TumbleVeil,_life*.5f));
        return pose with { Dust=Max(pose.Dust,cover), Figure=cover>=.95f ? WindFigure.Covered : WindFigure.Tumbling };
    }
}

public sealed partial class GameWorld
{
    private readonly List<WindLoss> _windLosses=new();
    public IReadOnlyList<WindLoss> WindLosses => _windLosses;

    private void LoseInfantry(Unit unit,VortexFlight flight,VortexTuning rule,Vector2 point,float dt)
    {
        var loss=new WindLoss(unit,flight,rule);
        DamageUnit(unit,unit.Hp,null,new DamageOrigin(DeathCause.VortexCapture,(point.X,point.Y)));
        unit.CarriedByWind=null;
        unit.LastLift=unit.VortexLean=0;
        unit.Exposure=default;
        if(loss.Advance(VortexFor(loss.Source),dt))_windLosses.Add(loss);
    }

    private void AdvanceWindLosses(float dt)
    {
        for(int i=_windLosses.Count-1;i>=0;i--)
        {
            var loss=_windLosses[i];
            if(loss.Advance(VortexFor(loss.Source),dt))continue;
            if(loss.Ash && loss.Height>0 && Vortex.OnMap(this,loss.Position))
                _vortexImpacts.Add(new(VortexContact.Ash,loss.Source,loss.Position,1,loss.Height,loss.Id));
            _windLosses.RemoveAt(i);
        }
    }
}
#endif
