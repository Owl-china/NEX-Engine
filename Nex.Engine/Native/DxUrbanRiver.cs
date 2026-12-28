#if NEX_BETA
namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    // Only moving city water uses this material. Standing ponds and natural
    // channels keep their own optics, shared clipping and surface inputs.
    private const string UrbanRiverProgram = """
        float4 clearStoneRiver(Wave i, float2 p) {
            float clock=motion.z;
            float wall=saturate(i.uv.y);
            float width=1-smoothstep(.27,.54,i.uv.w);
            float level=river.x;
            float2 broad=atlas.SampleLevel(linearWrap,p*.0031,0).rg*2-1;
            float2 turn=atlas.SampleLevel(linearWrap,p*.0137+.009*broad,0).gr*2-1;
            float depth=max(.05,lerp(i.uv.z+.11*turn.x+.20*broad.y,max(.68,i.uv.z),wall));
            float edge=1-smoothstep(.25,3.35,depth);
            float openness=saturate(depth*.20+.16*width);
            // Wind bands move through an area of water, never across the visible
            // river bed. Different wavelengths advance at different velocities.
            float2 air=float2(.38,.47);
            float2 q=p-.38*air*clock+float2(32.7,-19.1)*3.0;
            float4 field=atlas.SampleLevel(linearWrap,q*.0096+.007*broad,0);
            float gust=smoothstep(-.41,.59,(field.r-.5)*1.64+.67*turn.y-.35*broad.x);
            float deepWind=(.49+.44*openness)*(1-.35*wall);
            float amp=district.z*(.98+.46*waves.w)*(.32+.71*gust)*deepWind;
            amp*=.79;

            // Stochastic wave packets. The broad train refracts the crests
            // of the shorter one, so two rigid periodic grids never meet.
            float2 curl=turn*.31+broad*.66+.19*(field.gr-.5);
            float2 pos=p-air*clock+curl;
            float yaw=.23;
            float2 uv0=pos+float2(-pos.y,pos.x)*yaw;
            float2 pitch=float2(.034,.128);
            float4 swell=atlas.SampleLevel(linearWrap,uv0*pitch,0);
            float2 sk=(swell.gr-.5)*2;
            float2 w=p-.74*clock*air+.32*curl+.042*sk;
            float2 wrinkles=(w+float2(-w.y,w.x)*(yaw-.21))*float2(.092,.365);
            float4 capillary=atlas.SampleLevel(linearWrap,wrinkles,0);
            float2 ripples=(capillary.gr-.5)*2;
            float2 surfaceUV=p-.54*clock*air+.44*curl+.059*ripples;
            float4 fine=atlas.SampleLevel(linearWrap,surfaceUV*float2(.036,.081),0);
            float micro=(fine.b-.849)*2.16;
            // The shortest ripples break up the skyline without broadening the wind bands.
            float fringe=(swell.b-.854)*2.73;
            float xwind=ripples.x+.44*sk.y;
            float ywind=.62*sk.x+.55*ripples.y+.22*(fine.r-.5);
            [branch] if(level>=4) {
                float2 capUV=(p-.71*clock*air+.26*curl+.036*sk.yx)*float2(.119,.48);
                float2 r=atlas.SampleLevel(linearWrap,capUV,0).gr-.5;
                xwind+=.66*r.x; ywind+=.63*r.y;
            }
            float2 slope=amp*float2(.57*xwind+.15*micro,.83*ywind+.17*xwind+.21*micro)
                +district.z*float2(.021,.082)*fringe;
            // Microfacet light is integrated into the same pixel as the column.
            // A glint only appears at the right inclination, not at every crest.
            float3 zenith=float3(.517,.595,.616);
            float3 body=float3(.051,.220,.211);
            float3 baseTint=float3(.131,.325,.269);
            float silt=clamp(.82+district.x*.56,.72,1.38);
            float distanceBand=.37*turn.x+.63*broad.y;
            float3 scatter=lerp(body,baseTint,saturate(.34*edge+.16+.37*distanceBand));
            scatter+=float3(.039,.033,.018)*(.59*broad.x+.23*turn.y+.16*openness);
            scatter+=float3(.090,.041,-.031)*(district.x-.32);
            float extinction=.56;
            float visible=saturate(exp2(-depth*extinction*(.76+setting.y)*silt)*river.y*district.w);
            visible*=.89;
            float3 water=scatter;
            [branch] if(visible>.015) {
                float3 bed=lerp(float3(.282,.326,.258),float3(.409,.466,.337),.5+.36*turn.y+.31*broad.x);
                float2 bottom=p+.12*turn+.24*broad;
                if(level>=3)bottom+=float2(.16,.29)*slope*min(1.45,depth);
                [branch] if(level>=2) {
                    float rocks=alluvium.SampleLevel(linearWrap,bottom*.087,0).r-.49;
                    float rockStrength=.76+.24*smoothstep(-.24,.33,.69*turn.y-.41*broad.x);
                    bed+=float3(.71,.73,.59)*rocks*rockStrength*min(1.7,river.z);
                    if(level>=4) {
                        float rays=saturate(.98-abs(.68*ywind+.33*xwind)*3.87);
                        bed+=float3(.065,.095,.067)*(rays*rays-.29)*sun.a*amp;
                    }
                }
                water=lerp(water,bed,visible);
            }
            float2 offset=float2(1.57,6.19)*slope+.064*(field.rg-.5);
            float silhouette=0;
            float2 banks=0;
            [branch] if(level>=3 && waterfront.x>0) {
                float2 mirror=p+offset+.20*turn+float2(0,-.59);
                float2 st=mirror*waterfront.xy+waterfront.zw;
                float3 scene=alluvium.SampleLevel(linearWrap,clamp(st,.002,.998),0).gba;
                silhouette=scene.x;
                banks=scene.yz;
            }
            float fresnel=saturate(.118+.146*openness-.045*edge+
                .034+.111*broad.x-.048*turn.y+.122*(field.r-.5)
                +.25*slope.y+.09*slope.x);
            float3 sky=zenith+(field.g-.52)*float3(.11,.096,.080)+.082*broad.y;
            float halfVec=slope.y-.14*slope.x+.085*micro;
            float flash=smoothstep(.15,.49,halfVec)*saturate(.64+.97*micro);
            float fleck=(capillary.b-.855)*2.42;
            float sparkle=smoothstep(.146,.39,halfVec+amp*(.52*micro+.47*fleck))
                         *saturate(1-abs(slope.x+.061)*3.1);
            float surface=clamp(.98+.18*slope.y-.068*abs(slope.x),.76,1.18);
            float contact=saturate(max(.76*edge*edge,wall*.68));
            float surround=saturate(district.y*(1.43*silhouette+.15*banks.x+.51*banks.y));
            float facets=.5+.44*sk.x+.32*ripples.y+.23*fringe;
            float3 stone=lerp(float3(.115,.122,.113),float3(.355,.316,.252),
                              saturate(.31+.26*turn.x+.67*slope.y+.91*(facets-.48)));
            float3 reflected=lerp(stone,float3(.092,.163,.122),banks.y);
            sky=lerp(sky,reflected,surround);
            water=lerp(water*surface,sky,fresnel);
            water*=1-setting.z*(.19*contact+.19*surround);
            water+=float3(.19,.235,.248)*slope.y*(.25+.19*gust);
            float mica=smoothstep(.16,.46,.58*fringe+.27*micro+.33*halfVec);
            water+=float3(.86,.96,1)*district.z*(.021*fringe+.014*micro+.066*mica*mica)
                *(.81+.42*gust)*(.92-.49*surround);
            float3 daylight=max(sun.rgb,.56*zenith);
            water+=daylight*(flash*flash*(.22+.07*width)+.43*sparkle*sparkle)
                *saturate(2.3*amp)*(.96-.79*surround);
            water+=clamp(i.uv.x,-1,1)*float3(.31,.39,.41);
            water=lerp(water,float3(.79,.85,.84),saturate(i.cap.a*(.47+.67*fine.a)));
            return float4(saturate(water),i.col.a);
        }
        """;
}
#endif
