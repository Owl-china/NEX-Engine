#if NEX_BETA
using System;
using static System.MathF;
namespace Nex.Core;

// None 表示使用本单位原有的资源。遮挡最浓的几步内两种人物都不画。
public enum WindFigure { None, Soldier, Covered, Tumbling }
public readonly record struct WindFigurePose(WindFigure Figure,float Dust,float Time,float Turn,float Land,float Seed);

public sealed partial class Unit
{
    public WindFigurePose AirFigure(float fraction) =>
        LiftedByVortex ? CarriedByWind!.SoldierPose(fraction,Id) : default;
}

public sealed partial class VortexFlight
{
    private readonly bool _useSoldier;
    private float _carriedSeconds,_stepSeconds;

    internal WindFigurePose SoldierPose(float fraction,int id)
    {
        if(!_useSoldier)return default;
        float age=_age-_stepSeconds*(1-Math.Clamp(fraction,0,1));
        float time=Max(0,_carriedSeconds+age);
        float veil=time/_rule.TumbleVeil;
        float dust=VortexField.Ease(Min(veil,1-veil)*2.5f);
        WindFigure figure=veil<.40f ? WindFigure.Soldier : veil<.60f ? WindFigure.Covered : WindFigure.Tumbling;
        // 交接前风柱就消散时保留原士兵，落地过程不再触发一次翻转。
        if(Falling && _carriedSeconds<_rule.TumbleVeil*.4f)
            return new(WindFigure.Soldier,0,time,0,0,0);

        float seed=(id*.618034f+_generation*.317f)%1;
        float speed=_rule.TumbleRate*Tau*(_direction==0 ? 1 : _direction);
        float turn=speed*time+.29f*Sin(time*5+seed*Tau);
        float land=0;
        if(Falling)
        {
            float progress=Math.Clamp(age/Max(.001f,_fallTime),0,1);
            land=VortexField.Ease(progress);
            float final=Round(speed*(_carriedSeconds+.5f*_fallTime)/Tau)*Tau;
            turn=float.Lerp(turn,final,land);
        }
        return new(figure,dust,time,turn,land,seed);
    }
}
#endif
