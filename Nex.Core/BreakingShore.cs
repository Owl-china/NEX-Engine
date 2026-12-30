#if NEX_BETA
using System;
using static Nex.Core.MotionKinematics;

namespace Nex.Core;

public sealed partial class SeaWaves
{
    public readonly record struct Breaker(float Lift,float Foam,float Runup,float Return,float Spray,
        float WhiteLip=0,float Drain=0,float WetMark=0,float Travel=0,float Influence=0);

    private static float Band(float d,float radius)
    {
        float q=d/radius;
        float h=MathF.Max(0,1-q*q);
        return h*h;
    }

    // Spatial union for water and whitecaps. A draining sheet must never dim the
    // next crest or double the displacement where two breakers meet.
    private struct SurfSample
    {
        public float Ridge,Impact,Push,Sheet,Ebb,Drain,Leading,Flow,Mark;

        public void Pass(Front f,float d,float rough,float overlap)
        {
            float t=f.Age;
            if(t<=-1.04f || t>=1.02f)return;
            float front=.08f-t*(1.64f+.46f*f.Climb);
            float ramp=Smooth((t+.54f)*3.6f);
            float shoal=float.Lerp(ramp,Smooth((t+1.04f)*2.4f),overlap);
            float ridge=shoal*(1-Smooth((t+.055f)*6.6f))*f.Power;
            float width=.215f+.065f*rough+.045f*f.Power;
            Ridge=MathF.Max(Ridge,ridge*Band(d-front,width));
            Leading=MathF.Max(Leading,ridge*Band(d-front+.04f,width*.58f));
            Impact=MathF.Max(Impact,f.Power*Band(t,.146f)*Band(d-.08f,.277f+.085f*rough));

            if(t<=-.09f)return;
            float rise=Smooth((t+.09f)/(f.Climb+.09f));
            float retreat=Smooth((t-f.Climb)/(.58f+.09f*f.Power));
            float reach=rise*(1-retreat)*f.Power;
            float ebb=retreat*(1-Smooth((t-.62f)*2.5f));
            Push=MathF.Max(Push,reach);
            Sheet=MathF.Max(Sheet,reach*(1-Smooth(retreat*1.36f)));
            Drain=MathF.Max(Drain,ebb);
            Ebb=MathF.Max(Ebb,ebb*f.Power*Band(d-(retreat*.72f-.065f),.235f));
            float flow=reach-.58f*ebb;
            Flow+=flow;
        }
    }

    // Reconstruct peak positions, including the tide when each peak arrived.
    // No screen-space accumulation, saved image or dependence on the frame rate.
    private float HighWater(Front f,Swash water,float excursion,in SurfProfile style)
    {
        float since=f.Age-f.Climb;
        if(since<0 || since>=3)return 0;
        float age=since*style.Period;
        if(age>=style.WetSeconds)return 0;
        float tide=Runup(TideAt(_elapsed-age))*water.TideRange;
        float margin=water.Distance+tide+excursion*f.Power;
        float remain=1-Smooth(age/style.WetSeconds);
        return Smooth((margin+.13f)*4.1f)*Smooth(since*12)*remain;
    }

    public Breaker BreakAt(float x,float y,Swash water,float exposure,float wall,float open,float amount)
    {
        var style=Surf;
        float weight=float.Lerp(water.Coverage*(.18f+.82f*exposure),Smooth((open-.28f)*3),wall);
        float d=float.Lerp(water.Reach,open-.52f,wall);
        if(amount<=0 || weight<=0 || d<=-1.12f || d>=1.8f)return default;
        float rough=Smooth((Strength-.14f)*1.42f);
        float coast=weight*amount*Smooth((d+1.12f)*2.9f)*Smooth((1.8f-d)*2.95f);
        float energy=coast*(.63f+.48f*rough);
        float excursion=MathF.Min(1.3f,energy)*(.31f+.09f*rough)*style.Reach*(1-wall);
        var series=new SurfTrain(x,y,_elapsed,style);
        SurfSample s=default;
        // Max shift is .39 period. A front entering or leaving the three-ID
        // window has |age| >= 1.11 and contributes exactly zero at the join.
        for(int i=-1;i<=1;i++)
            s.Pass(series.Sample(i),d,rough,style.Overlap);
        if(style.WetSeconds>0 && excursion>0 && d<.20f)
        {
            for(int i=0;i>=-5;i--)
            {
                var f=series.Sample(i);
                if(f.Age-f.Climb>=3)break;
                s.Mark=MathF.Max(s.Mark,HighWater(f,water,excursion,style));
            }
            s.Mark*=Smooth((.20f-d)*5)*MathF.Min(1,coast)*(1-wall);
        }

        float runup=excursion*s.Push*Smooth((d+.94f)*2.65f)*(1-Smooth((d-.18f)*1.65f));
        float film=d+runup;
        float fan=s.Sheet*Band(film-.095f,.24f+.052f*rough)*(1-wall);
        float lift=MathF.Min(energy,1.12f)*(.127f*s.Ridge+(.106f+.14f*wall)*s.Impact-.045f*s.Ebb);
        float foam=energy*(MathF.Max(1.03f*s.Ridge,1.13f*s.Impact)+.78f*fan+.26f*s.Ebb);
        float spray=energy*s.Impact*(.93f+.32f*rough+.54f*wall);
        float lip=MathF.Max(s.Leading,s.Sheet*Band(film-.035f,.103f)*(1-wall));
        return new(lift,MathF.Min(1,foam),runup,energy*s.Ebb,spray,
            MathF.Min(1,energy*lip),s.Drain*MathF.Min(1,coast)*(1-wall),s.Mark,
            Math.Clamp(s.Flow,-1,1)*MathF.Min(1,energy)*(1-wall),MathF.Min(1,coast));
    }
}
#endif
