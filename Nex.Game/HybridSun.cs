#if NEX_BETA
using System;
using Nex.Engine;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // A single world pass. No per-unit screen copies or changes to the simulation.
    internal static readonly bool HybridEnabled=Environment.GetEnvironmentVariable("NEX_HYBRID_LIGHT")!="0";
    private bool UseSun => HybridEnabled && !_coastPreview && !_theater.Extension.Equals(".lun",StringComparison.OrdinalIgnoreCase);
    private Texture? _sunScreen;
    private float _sunDirect,_sunLow,_sunDawn;
    private float SunShadow => UseSun ? .42f+.58f*_sunDirect : 1;

    private void ReleaseSun()
    {
        _sunScreen?.Dispose();
        _sunScreen=null;
        _plateaus.ReleaseLight();
    }
    internal static (float R,float G,float B) SunAmbient(float phase)
    {
        float altitude=Cos(phase*Tau);
        float day=Math.Clamp((.31f+.5f*altitude)*1.44f,0,1);
        float evening=Max(0,Sin(phase*Tau));
        return (Min(1,float.Lerp(.41f,1,day)+.085f*evening*day),
            float.Lerp(.565f,1,day),float.Lerp(.79f,1,day)-.12f*evening*day);
    }
    private void RefreshSun(float phase,float transmission)
    {
        float altitude=Cos(phase*Tau);
        _sunDirect=Math.Clamp((altitude+.085f)*3.6f,0,1)*transmission;
        _sunLow=1-Math.Clamp(altitude*1.43f,0,1);
        _sunDawn=Math.Clamp(.5f-Sin(phase*Tau)*2,0,1);
        // Only light the lab's demonstration buildings. Preserve visibility rules in battles.
        float power=(.73f-SunAmbient(phase).R)*2.4f;
        if(!_weatherLab || power<=0)return;
        foreach(var b in _world.Structures)
        {
            if(b.IsDead) continue;
            float x=b.X+b.Width*.78f,y=b.Y+b.Height*.72f;
            _lightField.Add(x,y,2.55f,power*.67f,1f,.68f,.33f);
            _lightField.Add(x,y,.37f,power,1f,.77f,.52f);
        }
    }
    private Texture CaptureLighting()
    {
        if(_sunScreen==null || _sunScreen.Width!=Width || _sunScreen.Height!=Height)
        {
            _sunScreen?.Dispose();
            _sunScreen=Texture.CaptureScreen(Width,Height);
        }
        else _sunScreen.RecaptureScreen();
        return _sunScreen;
    }
    private void DrawSun()
    {
        // 云层在日照之后统一合成，避免两次遮光。
        Renderer.Sunlight(CaptureLighting(),default,default,new(_sunDirect,_sunLow,_sunDawn,0));
    }
}
#endif
