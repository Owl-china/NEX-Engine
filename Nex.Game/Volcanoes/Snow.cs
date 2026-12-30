#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private readonly float[] _snowMass=new float[3];
    private float SnowAmount(int i) => _rangeSnow>=0 ? _rangeSnow : _snowMass[RangeZone(i)];
    private void ResetSummitSnow()
    {
        for(int k=0;k<_snowMass.Length;k++)_snowMass[k]=_world.VolcanoRules.Snow.Initial(k);
    }
    private void AdvanceSnow(float dt)
    {
        var w=_world.Weather;
        _snowfall=StepSummitSnow(_world.VolcanoRules.Snow,_snowMass,w.Type,w.Intensity,dt);
    }
    // Return unscaled local snowfall for the separate heat/thaw layer. Zone order matches RangeZone.
    internal static float StepSummitSnow(VolcanoTuning.SnowRules snow,Span<float> mass,WeatherType weather,float intensity,float dt)
    {
        var (limit,rate)=weather switch
        {
            WeatherType.LightSnow=>(snow.LightSnowLimit,snow.LightSnowRate),
            WeatherType.Snow=>(snow.SnowLimit,snow.SnowRate),
            WeatherType.HeavySnow=>(snow.HeavySnowLimit,snow.HeavySnowRate),
            WeatherType.Blizzard=>(snow.BlizzardLimit,snow.BlizzardRate),
            _=>(-1f,0f)
        };
        for(int k=0;k<3;k++)
        {
            float baseline=snow.Initial(k),depth=mass[k];
            if(limit>=0)
            {
                // Fill only the remaining space above the snowy baseline. A weaker storm cannot strip snow.
                float target=k==2?Min(3,baseline+(3-baseline)*limit/3):limit;
                if(depth<target)mass[k]=Min(target,depth+dt*rate*intensity*(k==0?snow.DesertRateScale:1));
            }
            else
            {
                bool hot=weather==WeatherType.Heat;
                float target=hot?0:baseline;
                if(depth>target)mass[k]=Max(target,depth-dt*(hot?snow.HeatMelt:snow.Melt(k)));
            }
        }
        return rate*intensity;
    }
    private void LoadCaps(int i,RangeArt art)
    {
        float amount=SnowAmount(i);
        int lo=(int)Floor(amount),hi=(int)Ceiling(amount);
        if(art.Body.Level==hi || art.Body.Level==lo)
        {
            int other=art.Body.Level==lo?hi:lo;
            if(other!=art.Body.Level && art.Transition.Level!=other)
                StartStream(art.Transition,other,art.Surfaces);
        }
        else if(art.Transition.Level==lo || art.Transition.Level==hi)
            (art.Body,art.Transition)=(art.Transition,art.Body);
        else StartStream(art.Body,(int)Round(amount),art.Surfaces);
    }
    private void PaintCaps(int i,RangeArt art,float left,float top,float z,float east)
    {
        if(art.Body.Images==null)
        {
            Renderer.Draw(art.Preview(),left,top,art.Width*z,art.Height*z);
            return;
        }
        art.ReleasePreview();
        void Paint(Texture[] sides,float opacity)
        {
            // Source-over weights make both lighting and snow interpolation sum to unity.
            float e=opacity*east;
            if(e<1 && opacity>e) Renderer.Draw(sides[0],left,top,art.Width*z,art.Height*z,(opacity-e)/(1-e));
            if(e>0)Renderer.Draw(sides[1],left,top,art.Width*z,art.Height*z,e);
        }
        float difference=art.Transition.Level-art.Body.Level;
        float mix=art.Transition.Images!=null && difference!=0?
            Math.Clamp((SnowAmount(i)-art.Body.Level)/difference,0,1):0;
        if(mix<1)Paint(art.Body.Images,1);
        if(mix>0)Paint(art.Transition.Images!,mix);
    }
}
#endif
