#if NEX_BETA
using System;
using static System.MathF;
namespace Nex.Core;

// 首次触地的支撑面。None 表示不参与抽取（非坦克、提前停风等）。
public enum VortexLanding { None, Tracks, LeftSide, RightSide, Rear, Nose, Roof }

public readonly record struct VortexPose(float Pitch,float Roll,float Yaw,float Contact,float Bounce);

public sealed partial class VortexFlight
{
    public VortexLanding Landing { get; private set; }
    private VortexPose _previous;
    private float _touchPitch,_touchRoll,_touchYaw,_contact,_bounce,_settling;
    private VortexPose Pose => new(Pitch,Roll,Yaw,_contact,_bounce);

    internal VortexPose RenderPose(float fraction)
    {
        float f=Math.Clamp(fraction,0,1);
        return new(float.Lerp(_previous.Pitch,Pitch,f),float.Lerp(_previous.Roll,Roll,f),
            float.Lerp(_previous.Yaw,Yaw,f),float.Lerp(_previous.Contact,_contact,f),
            float.Lerp(_previous.Bounce,_bounce,f));
    }

    internal bool ExplodesOnLanding => FallFraction>=1 && _releaseHeight>=_rule.CrashHeight &&
        _rule.CrashWeight>0 && _weight<=_rule.CrashWeight &&
        ((Landing==VortexLanding.Nose && _rule.NoseCrash) || (Landing==VortexLanding.Roof && _rule.RoofCrash));

    internal static VortexLanding SelectLanding(VortexTuning f,uint sample)
    {
        float total=f.LandingNoseWeight+f.LandingRoofWeight+f.LandingSideWeight+f.LandingRearWeight+f.LandingTracksWeight;
        float draw=(sample>>9)*(1f/8388608f)*total;
        if((draw-=f.LandingNoseWeight)<0)return VortexLanding.Nose;
        if((draw-=f.LandingRoofWeight)<0)return VortexLanding.Roof;
        if((draw-=f.LandingSideWeight)<0)return (sample&1)==0 ? VortexLanding.LeftSide : VortexLanding.RightSide;
        return draw<f.LandingRearWeight ? VortexLanding.Rear : VortexLanding.Tracks;
    }

    private void ChooseLanding(Unit u,float matchSeconds)
    {
        if(!_rule.RandomLanding || !u.IsVehicle || u.IsNaval || u.IsAircraft ||
            !_rule.CrashTypes.Contains(u.ProfileType))return;

        uint sample=u.VortexSample(_generation,matchSeconds);
        Landing=SelectLanding(_rule,sample);
        // 局部 +X 为车头，+Y 为右侧，+Z 为车顶。与 VehiclePose.Rotation 使用同一组轴。
        (_touchPitch,_touchRoll)=Landing switch
        {
            VortexLanding.Nose => (-PI/2,0f),
            VortexLanding.Rear => (PI/2,0f),
            VortexLanding.LeftSide => (0f,PI/2),
            VortexLanding.RightSide => (0f,-PI/2),
            VortexLanding.Roof => (0f,CopySign(PI,_direction)),
            _ => (0f,0f)
        };
        float spread=_rule.LandingScatter*(PI/180);
        _touchPitch+=spread*(((sample>>1)&15)/7.5f-1);
        _touchRoll+=spread*(((sample>>5)&15)/7.5f-1);
        _touchYaw=_finalYaw+spread*(((sample>>1)&255)/127.5f-1);
    }

    // 平移和落差仍由原抛物线给出。保留离柱时的滚转惯量，最后一段带角速度撞地。
    private void Approach(float t)
    {
        float turn=t*t*(2.7f-1.7f*t);
        // 三次插值在起点接续离柱角速度，触地时保留轻微滚转。
        float tangent=_fallTime*t*(1-t)*(1-t);
        var rates=_body?.Angular ?? default;
        Pitch=float.Lerp(_releasePitch,_touchPitch,turn)+rates.X*tangent;
        Roll=float.Lerp(_releaseRoll,_touchRoll,turn)+(_body==null ? _direction*1.3f*t*(1-t)*(1-t) : rates.Y*tangent);
        _contact=VortexField.Ease(t);
        Yaw=float.Lerp(_releaseYaw,_touchYaw,_contact)+rates.Z*tangent;
    }

    internal void BeginRighting()
    {
        // 落地帧完整保留触地面，之后即使天气切换也能独立收尾。
        _previous=Pose;
    }

    // 此阶段已恢复地面占格。以首次触地为时间零点，小幅弹起、压向履带、回摆收稳。
    internal bool AdvanceRighting(float dt)
    {
        _previous=Pose;
        _settling+=dt;
        float t=_settling/_rule.SettleSeconds;
        if(t>=1)return true;
        static float Arc(float x) => x is >0 and <1 ? 4*x*(1-x) : 0;
        float load=Sqrt(Math.Clamp(_releaseHeight/_rule.LiftHeight,0,1));
        float first=Arc(t/.23f),second=Arc((t-.59f)/.19f);
        float settle=1-VortexField.Ease((t-.065f)/.525f)-.072f*second+.014f*Arc((t-.78f)/.22f);
        _bounce=_rule.LandingBounce*load*(first+.22f*second);
        Pitch=_touchPitch*settle+load*(.08f*first-.038f*second);
        Roll=_touchRoll*settle;
        Yaw=float.Lerp(_touchYaw,_finalYaw,VortexField.Ease(t));
        _contact=1-VortexField.Ease((t-.59f)/.41f);
        return false;
    }
}
#endif
