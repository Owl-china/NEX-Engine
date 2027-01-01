#if NEX_BETA
namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    // Both water entry points sample the same opaque, world-registered relief.
    // Only the *light* moves. The sand print, reef and shoreline never advect.
    private const string SeaPrintProgram = """

        // Matches OceanPrint.Compose, including one bilinear gutter.
        float2 printUV(float2 uv,float panel) {
            return (float2(1+514*panel,1)+512*frac(uv))/float2(1028,514);
        }
        float4 fieldAt(float2 uv) {
            float2 q=printUV(uv,0);
            return atlas.SampleLevel(linearWrap,marine.x>0 ? q : uv,0);
        }
        float4 brushAt(float2 uv) {
            return atlas.SampleLevel(linearWrap,printUV(uv,1),0);
        }
        float3 paintSea(Wave i,float2 p,float3 previous,float3 body,float4 micro,float4 drift,
                        float depth,float coverage) {
            float zoom=weather.x;
            float focus=smoothstep(.29,1.33,zoom);
            float energy=weather.y;
            float daylight=saturate(sun.w);
            float wind=waves.w;
            float swell=waves.x;
            float clear=1-.74*energy;
            float shallow=1-smoothstep(1.2,5.8,depth);
            float green=1-smoothstep(4.1,9.3,depth);
            float ocean=smoothstep(8,23,depth);
            float warm=1-brush.w;
            // Oblique packets of successively smaller wavelets. The two axes
            // are projected map diagonals, measured in tiles rather than pixels.
            float2 t=motion.xy;
            float2 u=(p-.17*t)/brush.x;
            float2 large=fieldAt(.011*p-.0015*t).rg-.5;
            float2 bend=.057*large+.012*(micro.rg-.5)+.009*(drift.gr-.5);
            float2 uv=float2(u.x-.061*u.y,u.y+.032*u.x)*float2(.093,.107);
            float4 a=brushAt(uv+bend);
            float4 b=a;
            [branch] if(marine.y>1) {
                float2 v=(p+.085*t-.041*t.yx)/brush.x;
                float2 uv2=float2(v.x+.13*v.y,v.y-.49*v.x)*float2(.153,.158);
                b=brushAt(uv2+.013*(a.gr-.5)+.55*bend.yx);
            }
            float relief=(.59*a.r+.41*b.r-.45)*(.68+.32*focus);
            float edge=(.62*a.g+.38*b.g-.50)*focus;
            float whiteA=saturate(2.7*(.67*a.r+.33*a.g-.694));
            float whiteB=saturate(2.7*(.67*b.r+.33*b.g-.694));
            float tip=(.73*whiteA+.47*whiteB-.075)*focus;
            float stroke=(.141*relief+.054*edge+.054*tip);
            float strength=(.66+.27*energy-.08*shallow+.12*ocean)*brush.y*swell;
            float3 light=lerp(float3(.73,.95,1.09),float3(1.07,1,.73),shallow*warm);
            // Use the actual illuminated seabed, including pressure troughs,
            // clouds and current shadows. Warm sand gives way to a jade shelf,
            // then a cooler scattering layer over the blue offshore water.
            float3 dye=lerp(float3(-.010,-.017,-.020),float3(.004,-.003,-.022),green);
            float jade=smoothstep(.29,.52,body.g)*(1-smoothstep(.34,.66,body.r));
            dye+=jade*float3(.065,-.009,-.039);
            float shelf=smoothstep(.24,.31,body.g)*(1-smoothstep(.32,.42,body.g));
            dye+=shelf*float3(.008,.016,.004);
            dye+=shallow*float3(-.036,-.021,.006)+ocean*float3(.001,.004,.009);
            dye-=smoothstep(.45,.62,body.r)*(1-smoothstep(.70,.82,body.r))*float3(.039,.005,-.004);
            dye+=smoothstep(.27,.51,body.r)*(1-smoothstep(.65,.83,body.r))*float3(.0,.017,.009);
            strength+=.25*jade*brush.y*swell;
            float3 water=body+dye*clear*warm*brush.z;
            water+=light*strength*stroke;
            // A fixed, fine sub-surface ripple train. A small refracted
            // displacement is shared with the crest, never with the coast.
            [branch] if(marine.y>1 && shallow>0) {
                // The longer folds turn into the slope of the underlying
                // sand bars. The optical ridge stays in phase across tiles.
                float broad=sin(.26*p.x-.108*p.y+1.9*large.x);
                float2 bottom=float2(p.x-.13*p.y,p.y+.66*p.x+1.04*broad)*float2(.080,.112);
                float2 ripple=fieldAt(.026*p+.034*large).rg-.5;
                bottom+=.027*ripple+.048*large;
                float2 offset=(float2(a.g,b.g)-.5)*.015*marine.w;
                offset+=i.pressure*float2(.015,-.038)*marine.w;
                float4 sand=brushAt(bottom+offset);
                float ridge=sand.a-.505;
                float fold=smoothstep(.10,.31,ridge);
                float shoal=smoothstep(.31,.64,body.r);
                float contour=.109*ridge+.032*(sand.g-.5)+.033*(sand.r-.45);
                contour+=.055*(fold-.151)*daylight*marine.z;
                // The shortest path to the bottom resolves crisp fine
                // sand folds. Use soundings so clouds cannot erase them.
                float thin=1-smoothstep(.16,1.19,depth);
                contour*=.60+shoal*(.43+.89*thin+.12*broad+.28*ripple.x);
                float beam=brushAt(bottom*.83+.42*bend+offset+.0016*t).b;
                float beamLight=.031*(beam-.11)*marine.z*daylight;
                water+=light*(contour*focus+beamLight)*shallow*clear;
                [branch] if(abs(i.pressure)>.003) {
                    // Focus light at the shoulder of each passing wake.
                    // This is the same signed pressure already sampled by
                    // the mesh, so a stationary hull needs no new emitter.
                    float q=i.pressure*(.85+.28*micro.g+.42*relief);
                    float ring=1-smoothstep(.004,.035,abs(q-.052+.028*edge));
                    float arc=1-smoothstep(.007,.036,abs(q+.064-.025*relief));
                    float lobe=(.102*ring+.058*arc)*(.39+.86*drift.r+.48*edge);
                    water+=light*lobe*clear*focus*daylight*marine.z;
                }
            }
            [branch] if(marine.y>2 && waves.y>0) {
                float2 screen=i.pos.xy*path.xy;
                float along=screen.x-path.z+(screen.y-.5)*path.w+.044*large.y;
                float cone=rcp(1+along*along*(61-16*wind));
                float glint=smoothstep(.713,.96,whiteA+.38*whiteB+.28*(drift.g-.5));
                water+=sun.rgb*waves.y*glint*glint*(.016+.85*cone*cone)*focus*(1-.76*shallow);
            }
            return lerp(previous,saturate(water),saturate(coverage*marine.x));
        }

        """;
}
#endif
