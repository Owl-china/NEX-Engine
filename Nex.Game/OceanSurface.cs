#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    // One immutable optical state per sea update. Phase units and integer
    // world vertices are the same as SeaWaves.LayerAt, including at a seam.
    private SeaFinish _finish;
    internal readonly record struct SeaFinish(int Swell,int Cross,int Short,float Tint,
        float Relief,float Detail,float Glint,float Bend,float Focus)
    {
        internal static SeaFinish Capture(SeaWaves sea,in OceanOptics style,GraphicsQuality quality,
            float sun,float zoom,float resolution)
        {
            var phase=sea.RenderPhases;
            float clear=1-.72f*sea.Strength;
            float focus=Smooth((zoom-.65f)*1.9f)*resolution;
            float film=style.Stage>=2 && quality.Allows(QualityLevel.Medium) ? focus*clear : 0;
            float fine=quality.Allows(QualityLevel.High) ? focus : .52f*focus;
            float mirror=style.Stage>0 && quality.Allows(QualityLevel.Low)
                ? style.Reflection*sun*clear*resolution : 0;
            return new((int)phase.Z,(int)phase.W,(int)sea.RenderFine,style.MarineTint*style.Clarity*clear,
                style.Swell*resolution,fine,mirror,film*style.Refraction,film*style.Caustics*sun);
        }

        // Tilt the short fronts using the longer crossing train. Domain warping
        // breaks the straight rows without changing the height used by ships.
        internal Facet At(int x,int y,in SeaWaves.Wave wave,float slope)
        {
            var sine=SeaWaves.RenderSine;
            float bend=sine[(4139*x-3613*y-Swell+(int)(36500*wave.Ripple))&65535];
            float crossing=sine[(4171*x+8393*y-Cross+(int)(9470*bend))&65535];
            int deflect=(int)(9870*bend+6410*crossing+53800*wave.Ripple+7800*slope);
            float face=sine[(9631*x+3313*y-Cross-deflect)&65535];
            float tip=sine[(14887*x+5647*y-Short+(deflect>>1)+(int)(7400*face))&65535];
            float crest=.61f*face+.46f*tip+.30f*crossing;
            float light=Smooth((crest-.34f)*1.31f);
            return new(crossing,face,tip,light);
        }

        internal float Highlight(in Facet facet,in SeaWaves.Wave wave,float specular)
        {
            if(Glint<=0 || specular<=0) return 0;
            float train=Smooth((wave.Group-.89f)*4.6f+1.8f*wave.Ripple);
            float peak=facet.Light*facet.Light*train;
            return Glint*specular*(.056f+2.55f*peak*peak);
        }
    }

    internal readonly record struct Facet(float Cross,float Face,float Tip,float Light)
    {
        internal float Relief(float fine) =>
            2.3f*Cross+2.6f*Face+fine*(2.6f*Tip+7.8f*(Light-.19f));
    }

    // Shape two overlapping wave trains in the existing tile. Integer harmonics
    // keep the slope continuous at both wraps. Applied once on material upload.
    internal static void ShapeWavelets(byte[] detail,byte[]? combined,float amount)
    {
        for(int j=0;j<DetailSize;j++)
        for(int i=0;i<DetailSize;i++)
        {
            float x=i*(MathF.Tau/DetailSize),y=j*(MathF.Tau/DetailSize);
            float bend=MathF.Sin(4*x-3*y)+.54f*MathF.Sin(9*x+7*y)+.34f*MathF.Sin(15*x-8*y);
            float a=43*y+4*x+2.4f*bend+1.06f*MathF.Sin(5*x+9*y);
            float b=32*y-9*x+1.73f*MathF.Sin(5*x-4*y)-1.28f*bend;
            float w=.53f+.24f*MathF.Sin(3*y-2*x)+.17f*MathF.Sin(6*x+3*y);
            float crest=float.Lerp(MathF.Sin(b),MathF.Sin(a),w);
            float line=Smooth((crest-.18f)*1.32f);
            int p=(i+j*DetailSize)*4;
            float grain=detail[p]-DetailMean;
            float focus=.76f+.24f*MathF.Sin(x+5*y+1.7f*bend);
            float value=DetailMean+grain*.32f+6*crest+focus*40*(line*line-.22f);
            byte shade=(byte)Channel(float.Lerp(detail[p],value,amount));
            detail[p]=detail[p+1]=detail[p+2]=shade;
        }
        if(combined==null)return;
        for(int j=0;j<FoamSize;j++)
        for(int i=0;i<FoamSize;i++)
            combined[4*(i+j*FoamSize)+2]=detail[4*SeaWaves.Index(i,j)];
    }

    // Scattering and bottom absorption are separate from the specular lobe.
    // Keep the existing climate, depth attenuation, habitat and local shadows.
    private static uint MarineReflection(uint bed,float depth,float water,float sand,in SeaFinish style,
        in Facet facet,in SeaWaves.Wave layer,float highlight,float coastalClarity)
    {
        if(water<=0)return bed;
        float shelf=Smooth((10.65f-depth)*.205f);
        float blue=Smooth((depth-8.5f)*.159f);
        float thin=Smooth((5.5f-depth)*.23f)*(1-sand);
        float transmission=style.Tint*(1-.82f*sand);
        // The clear shelf thins the neutral sky veil in the same transition
        // as the coastal bed. The attenuated mirror term stays independent.
        float veil=(1-coastalClarity)*(1-shelf)*Saturate((18-depth)*.19f);
        float light=style.Relief*(facet.Relief(style.Detail)+31*layer.Ripple+10*(layer.Group-.89f))+5*veil;
        float crest=highlight*(1-.9f*sand);
        // A dark bottom still has a lit column of water above it. Recover
        // blue transmission in proportion to the missing diffuse light.
        float green=(bed>>8)&255;
        float column=Smooth((depth-2.6f)*.29f)*MathF.Max(0,56-green);
        float r=(bed&255)+water*(transmission*(-3+8*blue+28*shelf+26*thin+.27f*column)+.83f*light+crest);
        float g=green+water*(transmission*(-2+9*blue+39*shelf+33*thin+.63f*column)+light+.95f*crest);
        float b=(bed>>16)+water*(transmission*(-4+7*blue+19*shelf+35*thin+.88f*column)+1.05f*light+.80f*crest);
        return Pack(r,g,b);
    }

    // The short-wave field carries both the pressure ring and the travelling
    // arcs. A steep face lengthens the path through the water above pale sand.
    // Leave the normal, the foam mask and the height used by the vessel alone.
    internal static uint RefractWash(uint bottom,float ripple,float cover)
    {
        float path=cover*Saturate(MathF.Abs(ripple)*3.4f);
        float light=MathF.Max(0,ripple)*cover;
        return Pack((bottom&255)-47*path+46*light,((bottom>>8)&255)-17*path+67*light,
            (bottom>>16)+6*path+74*light);
    }

    // Only for the mapped-water shader. Pure salt vertices have a constant
    // foam colour. B stays 255 and A remains the actual foam opacity. Inland
    // velocities in [-1,1] use G=65..191, leaving 0..63 for the film weight.
    internal static uint PackFilm(float weight,float focus,uint foam) =>
        Channel(170*focus+.5f) |
        (Channel(63*Saturate(weight)+.5f)<<8) | 0x00ff0000u | (foam<<24);

    // Reuse only the salt-water foam payload. Encode a nonnegative sounding
    // with sub-decimetre precision along the strand and no hard deep-water cut.
    internal static uint PackColumn(float depth,float coverage,uint foam)
    {
        float d=MathF.Max(0,depth);
        return Channel(255*d/(5+d)+.5f) | (Channel(63*Saturate(coverage)+.5f)<<8) |
            0x00ff0000u | (foam<<24);
    }

    // G=192..239 is above signed currents and below the normal pale foam.
    // The vertex shader decodes before interpolating; a receding swash front
    // therefore stays narrow even when the projected grid becomes coarse.
    internal static uint PackLip(float axis,float exposure,uint foam) =>
        Channel(255*Saturate(axis+.5f)+.5f) | ((192+Channel(47*Saturate(exposure)+.5f))<<8) |
        0x00ff0000u | (foam<<24);

    // Exposed sand uses the spare tags below normal foam (G=248). For a
    // breaking lip retain its sub-cell axis and derive wetness from it.
    // A stays untouched. B holds sand coverage only on exposed vertices.
    internal static uint PackEbb(float amount,float wet,float axis,float lip,uint foam)
    {
        uint tag=lip>0 ? 241+Channel(6*Saturate(lip)+.5f) : 240;
        return Channel(255*Saturate(lip>0 ? axis+.5f : wet)+.5f) |
            (tag<<8) | (Channel(255*Saturate(amount)+.5f)<<16) | (foam<<24);
    }

    // Use the blue byte only on the two tagged salt formats. A normal foam
    // vertex keeps B=255. The VS restores B=255 before mixing with currents.
    internal static uint PackPressure(uint salt,float ripple) =>
        (salt&0xff00ffffu)|(Channel(127.5f+127*Math.Clamp(ripple,-1,1))<<16);

    // Refract only a lookup into the fixed ridge print. Never accumulate an
    // offset, advect a shoreline or displace the visible edge of the sand bed.
    internal static float SandRay(float[]? print,int x,int y,in Facet facet,float bend)
    {
        int u=print==null ? x : x-y, v=print==null ? y : 2*x+y;
        var map=print??SandRidges;
        if(bend<=0)return map[SeaWaves.Index(u,v)];
        float du=.42f*facet.Cross-.21f*facet.Tip;
        float dv=.71f*facet.Face+.35f*facet.Cross+.18f*facet.Tip;
        // Keep sub-texel offsets equally precise on both sides of the
        // world origin and on distant repetitions of the same print.
        return WaterLens.Trace(map,(u&255)+bend*du,(v&255)+bend*dv);
    }
}
#endif
