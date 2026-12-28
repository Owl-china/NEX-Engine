#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private WeatherType _lightningType;
    private readonly (double At,float Gain,bool Far)[] _rolls = new (double,float,bool)[4];
    private int _rollCount;
    internal int ThunderVersion { get; private set; }
    internal float ThunderVolume { get; private set; }
    internal bool DistantThunder { get; private set; }

    private void ResetLightning()
    {
        _lightningType=WeatherType.Clear;
        _rollCount=_boltCount=0;
        ThunderVolume=0;
        _nextStrike=2.2f;
    }

    // 一组落雷只发出一阵滚雷。听者在视野中心，声音到达时间在落雷时确定。
    private void ScheduleThunder(ThunderTuning p, float intensity)
    {
        if (p.ThunderGain<=0 || intensity<=0 || _zoom<=0 || _rollCount==_rolls.Length) return;
        float best=float.PositiveInfinity, distance=0;
        var listener=new Vector2((_viewWidth*.5f-_originX)/_zoom,(_viewHeight*.5f-_originY)/_zoom);
        for (int i=0;i<_boltCount;i++)
        {
            var b=_bolts[i];
            var diff=new Vector2(b.X[^1],b.Y[^1])-listener;
            diff.Y*=2; // 去掉地面的等距投影压缩
            float d=diff.Length();
            float delay=b.Travel-b.Age+MathF.Min(p.ThunderMaxDelay,p.ThunderDelay+d/p.ThunderDistance);
            if (delay>=best) continue;
            distance=d;
            best=delay;
        }
        if (!float.IsFinite(best)) return;
        float gain=MathF.Min(1,p.ThunderGain*intensity*StrikeVolume);
        if(gain>0) _rolls[_rollCount++]=(_time+best,gain,distance>p.ThunderDistance);
    }

    private void AdvanceThunder()
    {
        for (int i=_rollCount-1;i>=0;i--)
        {
            var roll=_rolls[i];
            if (_time<roll.At) continue;
            _rolls[i]=_rolls[--_rollCount];
            ThunderVolume=roll.Gain;
            DistantThunder=roll.Far;
            ThunderVersion++;
        }
    }
}
#endif
