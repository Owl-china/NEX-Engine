#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    private SurfMaterial _surf;
    private float[]? _filmPattern;
    internal readonly record struct SurfMaterial(float Film,float Lace,float Light,float Refraction)
    {
        internal static SurfMaterial Select(in OceanOptics o,GraphicsQuality q)
        {
            bool lens=o.Stage>=2 && q.Allows(QualityLevel.Medium) && o.ShoreBreak>0;
            return new(o.ShoreFilm,o.FoamLace*(q.Allows(QualityLevel.High)?1f:.55f),
                lens ? o.Caustics*o.ShoreLight : 0,lens ? o.Refraction*o.ShoreLight : 0);
        }
    }

    // Pressure from the current crest keeps a solid lip. As the foam loses
    // pressure it opens into filaments, then detached specks. Sample positions
    // are in the water, independent of vessel heading, camera and tile owner.
    internal static float Fragment(float density,float pressure,float grain,float lace)
    {
        float dissolve=lace*(1-Smooth(pressure*1.35f));
        float cells=Smooth(.44f+grain*2.4f+.28f*density);
        return density*float.Lerp(1,.27f+.94f*cells,dissolve);
    }

    internal static float ThinFilm(float baseFilm,float reach,in SeaWaves.Breaker front,float amount)
    {
        float shallow=1-Smooth((reach-.025f)*2.15f);
        float taper=shallow*amount*front.Influence*(1-front.WhiteLip);
        return baseFilm*(1-taper*(.31f+.44f*front.Drain));
    }

    private float FilmLight(in SeaWaves.Breaker w,Shoreline.Point edge,float reach,
        int x,int y,float time,float rough,float noise,ref float u,ref float v,ref float foamU,ref float foamV)
    {
        float mask=w.Influence*(1-edge.Wall);
        if(mask<=0 || reach<=-.15f)return 0;
        Vector2 normal=edge.Offshore;
        float travel=w.Travel*(.76f+.24f*noise)*Smooth((reach+.15f)*5);
        float dx=(normal.X-normal.Y)*travel,dy=(normal.X+normal.Y)*travel;
        // The receding sheet pulls the porous foam back along the beach slope.
        foamU+=dx*(10f/FoamSize);
        foamV+=dy*(5f/FoamSize);
        float water=mask*Smooth((reach-.02f)*5.4f)*(1-Smooth((reach-.40f)*1.65f));
        if(water<=0)return 0;
        float bend=_surf.Refraction*water/DetailSize;
        u+=bend*(2.3f*dx+.88f*noise);
        v+=bend*(1.2f*dy+.46f*noise);
        if(_filmPattern==null || SunStrength<=0)return 0;
        float intensity=_surf.Light*water*(1-w.WhiteLip)*SunStrength*(1-.8f*rough);
        float focus=WaterLens.Trace(_filmPattern,x*.80f+3.1f*normal.X*travel-.86f*time,
            y*.80f+3.1f*normal.Y*travel+.59f*time);
        // Keep the light on the retreating water. No highlight on exposed sand.
        return intensity*(.42f+.58f*w.Drain+.24f*MathF.Abs(travel))*(focus-.105f);
    }
}
#endif
