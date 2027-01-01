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

    // One swash front for natural sand. The receding sheet changes opacity
    // through ThinFilm instead of lighting a second parallel crest.
    internal static float SwashLip(float reach,float pulse,float pore,float surf,float pressure,float drain)
    {
        float broken=Smooth(.67f+.56f*pore+.21f*pulse+.16f*surf);
        float axis=reach-.152f+.047f*pore+.022f*pulse;
        float edge=Smooth(1.16f-MathF.Abs(axis)*(7.4f-1.5f*pressure));
        return edge*(.42f+.58f*broken)*(1-.31f*drain);
    }

    // Crest and weaker returning foam share the moving shoreline.
    private void BeachLace(ref float wash,ref float opacity,float reach,float weight,
        Shoreline.Point edge,float grain,float surf,float pulse,in SeaWaves.Breaker front,int tx,int ty)
    {
        if(weight<=0 || reach<-.22f || reach>.78f || _surf.Lace<=0)return;
        float exposed=weight*(.62f+.38f*Saturate(edge.Exposure))*Saturate(_surf.Lace)*(1-ShoreSnow);
        if(basinMap?.VolcanicSoil!=null)
            exposed*=TemperateHd.Chunk.MeadowExtent((tx-ty)*30,(tx+ty)*30);
        float r=reach+.065f*grain+.034f*pulse;
        float lip=Smooth(1-MathF.Abs(r-.18f)*4.6f);
        float trailing=Smooth(1-MathF.Abs(r-.43f)*5f);
        float openings=Smooth(.60f+1.45f*grain+.46f*surf+.25f*pulse);
        float lace=lip*(.39f+.89f*openings)*(1-.44f*front.Drain)
            +trailing*openings*(.29f+.36f*front.Drain);
        float ink=Saturate(lace*exposed*1.48f);
        wash+=ink*(1-wash);
        opacity=MathF.Max(opacity,253f*ink);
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
