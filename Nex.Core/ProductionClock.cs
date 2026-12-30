#if NEX_BETA
using System;
using System.Globalization;
namespace Nex.Core;

// The editor links this code and the two production catalogs. No second set of times.
internal readonly record struct ProductionClock(int Steps,int MinFrames,int MaxFrames,
    double Speed,double FrameScale,double WallFactor,float MultipleFactory,float Hz,int ProductionTimeDivisor=1,int InfantryTimeDivisor=1)
{
    internal const string Table="NexBuildTimes", ScaleKey="Scale";
    internal const string Key="BuildTimeSeconds";
    internal const string DeployKey="DeploySeconds";
    internal const float Minimum=.1f, Maximum=86400f;
    internal const float DeployAnimation=1.45f, DeploySkip=.55f;
    internal static float Read(string? s) =>
        float.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out float n)
        && n>=Minimum && n<=Maximum ? n : 0;

    // The game and Studio both use the original rules ID, independent of local section aliases.
    // Convert to seconds once, without passing through credit pricing or logic-frame rounding.
    internal static float TableSeconds(string? source,string? scale)
    {
        if (!double.TryParse(scale,NumberStyles.Float,CultureInfo.InvariantCulture,out var factor) ||
            factor is not (>0 and <=100)) return 0;
        double result=Read(source)*factor;
        return result is >=.1 and <=Maximum ? (float)result : 0;
    }

    internal ProductionClock WithDivisors(Func<string,string?> read)
    {
        int Divisor(string key) => int.TryParse(read(key),NumberStyles.Integer,
            CultureInfo.InvariantCulture,out int n) ? Math.Clamp(n,1,100) : 1;
        return this with
        {
            ProductionTimeDivisor=Divisor(nameof(ProductionTimeDivisor)),
            InfantryTimeDivisor=Divisor(nameof(InfantryTimeDivisor))
        };
    }

    // Full power, one factory. An explicit duration already includes the wall coefficient.
    internal float Seconds(int cost,float multiplier,bool wall,float power=1,int factories=1,float seconds=0,bool infantry=false)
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
        // Divide only after stock stage rounding, including the minimum for inexpensive infantry.
        double stockFrames=Math.Clamp(Math.Truncate(frames/Steps),MinFrames,MaxFrames)*Steps;
        return (float)(stockFrames/Hz/(infantry ? InfantryTimeDivisor : ProductionTimeDivisor));
    }
}
#endif
