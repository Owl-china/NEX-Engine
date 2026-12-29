#if NEX_BETA
using System;
using System.Globalization;
namespace Nex.Core;

// The editor links this code and the two production catalogs. No second set of times.
internal readonly record struct ProductionClock(int Steps,int MinFrames,int MaxFrames,
    double Speed,double FrameScale,double WallFactor,float MultipleFactory,float Hz)
{
    internal const string Key="BuildTimeSeconds";
    internal const string DeployKey="DeploySeconds";
    internal const float Minimum=.1f, Maximum=86400f;
    internal const float DeployAnimation=1.45f, DeploySkip=.55f;
    internal static float Read(string? s) =>
        float.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out float n)
        && n>=Minimum && n<=Maximum ? n : 0;

    // Full power, one factory. An explicit duration already includes the wall coefficient.
    internal float Seconds(int cost,float multiplier,bool wall,float power=1,int factories=1,float seconds=0)
    {
        if(seconds>0)
        {
            double duration=seconds/Math.Max(.001f,power);
            if(MultipleFactory>0)
                for(int i=1;i<factories;i++)duration*=MultipleFactory;
            return (float)Math.Clamp(duration,.01,float.MaxValue);
        }
        double frames=Math.Truncate(cost*Speed*FrameScale);
        frames=Math.Truncate(frames*multiplier);
        frames=Math.Truncate(frames/Math.Max(.001f,power));
        if(MultipleFactory>0)
            for(int i=1;i<factories && frames>0;i++)frames=Math.Truncate(frames*MultipleFactory);
        if(wall)frames=Math.Truncate(frames*WallFactor);
        return (float)Math.Clamp(Math.Truncate(frames/Steps),MinFrames,MaxFrames)*Steps/Hz;
    }
}
#endif
