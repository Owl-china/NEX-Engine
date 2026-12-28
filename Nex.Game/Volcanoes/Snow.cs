#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private readonly float[] _snowMass=[0,0,2];
    private float SnowAmount(int i) => _rangeSnow>=0 ? _rangeSnow : _snowMass[RangeZone(i)];
    private void AdvanceSnow(float dt)
    {
        var w=_world.Weather;
        (float limit,float rate)=w.Type switch
        {
            WeatherType.LightSnow=>(1.05f,.029f),
            WeatherType.Snow=>(2.05f,.063f),
            WeatherType.HeavySnow=>(2.85f,.118f),
            WeatherType.Blizzard=>(3f,.19f),
            _=>(0f,0f)
        };
        _snowfall=rate*w.Intensity;
        for(int k=0;k<3;k++)
        {
            float baseline=k==2?2f:0;
            float depth=_snowMass[k];
            if(rate>0)
            {
                float target=k==2?2+limit/3:limit;
                // Lighter snow never strips a deep pack left by a previous storm.
                if(depth<target)_snowMass[k]=Min(target,depth+dt*rate*w.Intensity*(k==0?.72f:1));
            }
            else
            {
                bool hot=w.Type==WeatherType.Heat;
                float target=hot?0:baseline;
                if(depth>target)_snowMass[k]=Max(target,depth-dt*(hot?.085f:k==2?.007f:.018f));
            }
        }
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
