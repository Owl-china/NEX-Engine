#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        // One indexed pass. RGB carries the swell/short wave fields, A is the original
        // breaking-crest mask. No scene copy, off-screen buffer, or per-crest dispatch.
        private const string LabWaterProgram = """
        cbuffer Frame : register(b0) { float4 viewport; };
        cbuffer Surface : register(b1) {
            float4 origin;  // projected map origin and inverse grid scale
            float4 motion;  // integrated advection, time, tide
            float4 waves;   // wave contrast, specular, clarity, wind
            float4 sun;     // spectral response and daylight transmission
            float4 path;    // inverse viewport, reflection axis, slant
            float4 weather; // zoom, energy, grazing light, moon
            float4 river;   // quality, bed transmission, gravel, riffles
            float4 bank;    // western climate boundary, lake wind, rain, snow
            float4 setting; // urban, urban turbidity, shade below wall, original map/climate
            float4 waterfront; // diagonal to map UV
            float4 district;   // sediment, reflected environment, wave height, clarity
            float4 marine;     // print weight, sampling tier, caustics, refraction
            float4 brush;      // world scale, contrast, marine tint, jade strength (-1: cold)
        };
        Texture2D atlas : register(t0);
        Texture2D alluvium : register(t2);
        SamplerState linearWrap : register(s0);
        struct Wave {
            float4 pos:SV_POSITION;
            float4 col:COLOR0;
            float4 cap:COLOR1;
            float4 uv:TEXCOORD0;
            float4 film:TEXCOORD1;
            float pressure:TEXCOORD2;
            float2 ebb:TEXCOORD3; // sand weight, premultiplied moisture
        };
        Wave BreakerVS(float3 p:POSITION, float2 uv:TEXCOORD0, float4 c:COLOR0,
                       float2 foam:TEXCOORD1, float4 cap:COLOR1) {
            Wave i;
            i.pos=float4(p.xy * viewport.xy + float2(-1,1), .5 - p.z * .5, 1);
            i.film=0; i.pressure=0; i.ebb=0;
            // Restore the constant salt foam before interpolating velocities
            // at an estuary. G below 64 is outside the signed current range.
            float tag=round(255*cap.g);
            bool lip=tag>=192 && tag<=239;
            if(setting.w>0 && marine.x>0 && tag>=240 && tag<=247) {
                float weight=tag-240;
                float wet=cap.r;
                if(weight>.5) {
                    float w=saturate((weight-1)/6);
                    i.film=float4(max(0,cap.r-.348),w*smoothstep(.36,.67,cap.r),(cap.r-.5)*w,w);
                    wet=.78+.22*smoothstep(0,.31,cap.r);
                }
                i.ebb=cap.b*float2(1,wet);
                cap.rgb=float3(228,248,255)/255;
            } else if(setting.w>0 && marine.x>0 && (cap.g<.25 || lip)) {
                if(lip) {
                    float w=saturate((cap.g*255-192)/47);
                    i.film=float4(max(0,cap.r-.348),w*smoothstep(.36,.67,cap.r),(cap.r-.5)*w,w);
                } else i.film.xy=float2(5*cap.r/max(.0039,1-cap.r),255*cap.g/63);
                i.pressure=cap.b>.9999 ? 0 : (cap.b*255-127)/127;
                cap.rgb=float3(228,248,255)/255;
            } else if(setting.w>0 && cap.b>.9999 && cap.g<.25) {
                i.film.xy=float2(1.5*cap.r,255*cap.g/63);
                cap.rg=float2(228,248)/255;
            }
            i.col=c; i.cap=cap; i.uv=float4(uv,foam); return i;
        }
        """ + SeaPrintProgram + """
        // Two overlapping advected samples let a local current follow a bend without
        // stretching the bed texture over time or restarting on camera movement.
        float4 runWater(float2 p, float2 velocity, float seconds) {
            float phase=frac(seconds*.37);
            float next=frac(phase+.5);
            float2 uv=p*float2(.041,.064);
            float2 stride=velocity*(float2(.041,.064)/.37);
            // Standing water has no downstream crossfade. Wind still moves its
            // capillaries. A still lake must not pulse every half-cycle.
            [branch] if(dot(velocity,velocity)<.000001)
                return fieldAt(uv);
            float4 a=fieldAt(uv-(phase-.5)*stride);
            float4 b=fieldAt(uv+.377-(next-.5)*stride);
            return lerp(b,a,1-abs(2*phase-1));
        }
        """ + UrbanRiverProgram + """
        float4 inlandWater(Wave i,float2 p) {
            [branch] if(setting.x>.5 && i.uv.w>.13)return clearStoneRiver(i,p);
            float clock=motion.z;
            float kind=i.uv.w;
            float wall=i.col.b<.001 ? saturate(i.uv.y) : 0;
            float lake=1-smoothstep(.025,.36,kind);
            float city=setting.x;
            float creek=smoothstep(.48,.92,kind)*(1-city);
            float arid=1-step(bank.x,p.x);
            float2 flow=(255*i.cap.rg-128)/63;
            float speed=length(flow);
            float strength=lerp(.93,bank.y,lake);
            float detail=saturate(weather.x*1.3);
            float2 broad=fieldAt(p*.00265).rg*2-1;
            float2 grain=fieldAt(p*.0108+.005*broad).gr*2-1;
            float d=i.uv.z+.226*grain.x+.31*broad.x;
            d=lerp(d,max(d,1.48),wall);
            float wet=smoothstep(-.36,.39,d);
            float shoal=1-smoothstep(.08,1.36,d);
            float2 wind=(motion.xy-clock*float2(.19,.27))*.31+clock*float2(.085,.026);
            float2 v=flow*(.42+.58*smoothstep(.07,1.7,d));
            float2 advect=v+.12*float2(v.y,-v.x)*grain.x;
            float4 moving=runWater(p-.18*wind*strength+.147*grain,advect,clock);
            // Short broken highlights in riffles. Reflected sky stretches out
            // on still water. The bed, unlike the reflected light, stays put.
            float2 skyScale=lerp(float2(.022,.072),float2(.014,.087),lake);
            skyScale=lerp(skyScale,float2(.029,.086),city);
            float2 skyUV=(p-wind*strength)*skyScale+.007*broad;
            skyUV+=(moving.rg-.5)*(.003+.011*creek);
            float4 sky=fieldAt(skyUV);
            float2 ripples=(moving.rg-.5)*1.57+(sky.rg-.5)*float2(.7,.85);
            float sparkle=(lerp(sky.b,moving.b,.56+.17*creek)-.855)*4.3;
            float facet=(.66*ripples.x+.44*ripples.y+sparkle)*strength;
            float3 sand=lerp(float3(.511,.449,.314),float3(.639,.521,.316),arid);
            float3 mineral=lerp(float3(.241,.272,.186),float3(.417,.384,.241),arid);
            float silt=saturate(.53+.72*grain.y+.39*broad.x+.34*creek);
            float3 bed=lerp(sand,mineral,silt);
            float pressure=saturate(.52+.54*grain.x-.78*broad.y);
            float3 skyColor=lerp(float3(.088,.179,.161),float3(.072,.177,.202),lake);
            skyColor=lerp(skyColor,float3(.124,.243,.216),arid);
            float deep=saturate((d+.62*broad.y+.32*grain.y)*lerp(.178,.089,lake));
            float depth=(.25+max(0,d))*lerp(.395,.358,lake)*lerp(1,.44,creek);
            float thru=saturate(river.y*exp2(-depth*(1.27-.38*broad.x)));
            thru*=1-.75*wall;
            float edge=1-smoothstep(.01,.81,d);
            // A still city pond retains the original muted bed and reflected sky.
            // Follow the clipped bank, even on tiles whose centre belongs to land.
            [branch] if(city>.5) {
                float pond=smoothstep(.015,1.19,max(0,i.uv.z)+.043*grain.x);
                float clearEdge=shoal*(1-wall);
                float siltNoise=.029*broad.x+.014*grain.x;
                float3 basin=lerp(float3(.131,.251,.212),float3(.216,.297,.233),.47*clearEdge)+siltNoise;
                float3 delta=bed;
                [branch] if(river.x>=2 && d<2.8) {
                    float stone=alluvium.SampleLevel(linearWrap,p*.064+.004*ripples,0).r-.47;
                    delta+=float3(.71,.69,.59)*stone*min(1,river.z);
                }
                float transmission=saturate(thru*district.w*(1-setting.y)*.862)*(1-smoothstep(1.2,2.8,d));
                basin=lerp(basin,delta*float3(.53,.65,.64)+float3(.018,.071,.084),transmission*(1-.68*pond));
                basin+=float3(.031,.022,.009)*(1-pond);
                basin=lerp(basin,float3(.056,.145,.157),.58*pond);
                float2 capillary=sky.rg-.5;
                float shortwave=lerp(moving.b,sky.b,.46)-.852;
                [branch] if(river.x>=4) {
                    float2 small=(p-.62*wind*strength)*float2(.069,.175);
                    float4 crosswave=fieldAt(small+.026*ripples);
                    capillary+=(crosswave.rg-.5)*(river.x>=5 ? .47 : .32);
                    shortwave+=(crosswave.b-.852)*.23;
                }
                float chop=dot(capillary,float2(.53,.53))+.33*(moving.g-.5)+.28*shortwave;
                float sheen=saturate(.48+.59*chop+.19*grain.y+.108*broad.y);
                float depthFade=smoothstep(.1,2.7,d);
                float air=wet*(.54+.42*depthFade)*(1-.16*pond);
                float3 cloud=float3(.484,.611,.757);
                float windPower=.76+.3*waves.w;
                float calm=.53+.45*bank.y;
                float breeze=saturate(.68+.51*grain.x-.62*broad.y+.37*capillary.y);
                float skyLight=saturate(.088+.33*sheen+.25*chop*calm*windPower+.103*broad.y+.065*grain.x);
                float3 water=lerp(basin,cloud,air*skyLight);
                float contact=max(wall,1-smoothstep(.03,2.54+.24*grain.x,d));
                float rim=saturate(.8+.18*sky.r+.26*chop);
                water*=1-.125*setting.z*contact*rim-.115*edge;
                [branch] if(river.x>=3 && waterfront.x>0) {
                    float2 wobble=float2(capillary.x*.73+chop*.29,capillary.y*1.59+chop*1.27+shortwave*2.53);
                    float2 bankUV=(p+calm*(wobble+.31*ripples))*waterfront.xy+waterfront.zw;
                    float2 banks=alluvium.SampleLevel(linearWrap,clamp(bankUV,.002,.998),0).ba;
                    float tint=wet*district.y*(.8+.33*sky.g);
                    float3 stoneLight=lerp(float3(.068,.096,.107),float3(.504,.423,.33),
                        smoothstep(.18,.65,chop+.22*grain.x));
                    float3 greenLight=float3(.06,.126,.099)+.053*float3(1,.95,.7)*sheen;
                    water=lerp(water,greenLight,saturate(.49*banks.y*tint));
                    water=lerp(water,stoneLight,saturate(.6*banks.x*tint));
                }
                // The existing blue channel contains actual short wave slopes.
                // Its high-frequency, discontinuous arcs interrupt the reflected sky.
                float facets=shortwave*(.19+.28*breeze)*calm;
                float blaze=smoothstep(.081,.194,shortwave+.073*chop+.044*grain.x);
                water+=float3(.87,.96,1.0)*(wet*facets);
                water+=sun.rgb*(.178*blaze*blaze*air*waves.y*breeze);
                float cap=i.cap.a*(.56+.53*moving.a);
                water+=clamp(i.uv.x,-1,1)*float3(.29,.38,.39);
                water=lerp(water,float3(.781,.843,.827),saturate(cap));
                return float4(saturate(water),i.col.a);
            }
            float ridge=0, stones=0, foam=0, flecks=0;
            [branch] if(river.x>=2) {
                float2 bedPos=p+float2(.17,.132)*grain+.19*broad;
                if(river.x>=3)bedPos+=ripples*(.032+.042*deep)*strength;
                float4 stone=alluvium.SampleLevel(linearWrap,bedPos*.064,0);
                float4 fine=alluvium.SampleLevel(linearWrap,bedPos*float2(.158,.175)+.17,0);
                float clump=saturate(.37+.44*creek+.27*shoal+.72*broad.x-.57*grain.y);
                float exposure=saturate(clump*river.z);
                ridge=stone.g*exposure;
                stones=(stone.r-.462)*(.14+.86*exposure);
                stones+=(fine.r-.492)*(.54-.26*clump)*detail;
                bed+=stones*float3(.96,.932,.86)*min(1,river.z);
                bed=lerp(bed,bed*float3(.82,.95,.87),saturate((grain.x+.88*broad.y)*.84)*(1-arid));
                flecks=stone.a-.5;
                [branch] if(river.x>=3) {
                    float rush=creek*pressure+(.15+.41*pressure)*kind;
                    float turbulence=saturate((ridge-.22)*1.68+(.38+.53*shoal)*rush);
                    float broken=saturate(.17+.76*facet+.76*moving.a+.61*flecks);
                    foam=river.w*saturate(speed)*smoothstep(.31,.83,turbulence)
                        *smoothstep(.64,1.12,broken)*(.41+.42*creek);
                    float caustic=alluvium.SampleLevel(linearWrap,p*.077+.011*ripples+.003*clock*strength,0).b;
                    bed+=(caustic-.068)*float3(.234,.261,.214)*sun.a*strength*wet;
                }
                [branch] if(river.x>=4) {
                    // The relief is static. Downstream of a boulder its influence
                    // travels across a short run of ripples rather than sliding the rock.
                    float4 slab=alluvium.SampleLevel(linearWrap,bedPos*.032+.604,0);
                    float blocks=saturate((slab.g-.25)*2.3)*exposure;
                    bed=lerp(bed,float3(.86,.84,.765)*slab.r,blocks);
                    ridge=max(ridge,slab.g*exposure);
                    float lee=alluvium.SampleLevel(linearWrap,(bedPos-.31*advect)*.032+.604,0).g;
                    float wake=saturate((lee-slab.g)*3.1)*pressure*exposure;
                    float curl=saturate(.18+.68*ripples.x+.33*ripples.y+.79*moving.a);
                    foam+=river.w*min(1,speed)*wake*curl*(.43+.28*creek);
                    if(river.x>=5){
                        float4 slip=fieldAt((p-.092*advect+.073*ripples)*.128+.14*moving.rg);
                        facet+=.33*(slip.g-.5)*strength;
                        foam*=.77+.58*slip.a+.35*slip.r;
                    }
                }
            } else bed+=(grain.x+.32*broad.x)*.072;
            float3 shallow=lerp(float3(.196,.333,.275),float3(.253,.381,.293),arid);
            float3 body=lerp(shallow,skyColor,smoothstep(.024,.79,deep));
            body+=float3(.023,.045,.033)*(broad.x+.45*grain.x);
            // Transmitted light warms the submerged gravel. The bank itself stays
            // darker than the water line, particularly on the upstream side of a bend.
            float3 bottom=bed*(1-float3(.44,.32,.23)*wet)+float3(.023,.085,.096)*wet;
            // Pure stream vertices carry sand coverage and fixed bed relief
            // in R/G. Mixed ocean vertices retain their original RGB.
            float sandWeight=(i.col.b<.001 && city<.5 && i.cap.b<.001) ? i.col.r : 0;
            float sediment=(i.col.g-.502)*.29+.038*grain.x+.023*broad.y+.022*facet;
            float3 shoalBed=lerp(float3(.34,.61,.56),float3(.685,.69,.52),
                smoothstep(0,1,sandWeight))+sediment*float3(1,.93,.76);
            bottom=lerp(bottom,shoalBed,sandWeight);
            thru=lerp(thru,.78,sandWeight);
            float3 result=lerp(body,bottom,thru);
            float skyband=saturate(.47+.65*broad.y+.45*grain.y+.42*facet);
            float reflection=wet*strength*(.44+.56*deep)*(.63+.58*waves.w);
            result+=reflection*(float3(.08,.107,.149)*skyband+facet*float3(.077,.087,.092));
            result+=wet*facet*float3(.045,.05,.055)*(.64+.31*creek);
            float shade=saturate(.57+.71*broad.x+.78*grain.y+facet*.12);
            float contact=1-smoothstep(.10,1.36+2.05*shade,d);
            result*=1-edge*(.19+.068*grain.y)-.12*shoal*pressure-.21*contact*shade;
            result=lerp(result,result*float3(.81,.95,1.09)+float3(.019,.018,.027),saturate(setting.w-1));
            if(wall>0) {
                float footing=wall;
                float shadeLine=saturate(.62+grain.x*.22+.51*facet+sky.r*.21);
                result*=1-.32*setting.z*footing*shadeLine;
                // Cool sky and warmer, interrupted colour beneath a stone wall.
                float broken=smoothstep(.09,.68,facet+.28*broad.y+.25*sky.g);
                result+=float3(.116,.104,.089)*footing*broken*(.58+.32*grain.y);
            }
            float glint=smoothstep(.52,1.01,facet+.25*sky.g+.14*skyband);
            result+=sun.rgb*wet*(glint*glint)*(.12+.16*creek)*waves.y;
            float ripple=i.col.b<.001 ? clamp(i.uv.x,-1,1) : 0;
            result+=ripple*float3(.29,.38,.39);
            float head=smoothstep(.28,.72,ridge)*(1-smoothstep(.22,1.56+.47*creek,d))*(.45+.55*creek);
            result=lerp(result,bed*.86,head);
            float spray=saturate(foam*wet*(1-.82*head)+i.cap.a*(.56+.53*moving.a));
            result=lerp(result,float3(.781,.843,.827),spray);
            result=lerp(result,float3(.59,.675,.702),bank.w*edge*.44);
            return float4(saturate(result),i.col.a);
        }
        // Compile two entry points from one surface function. An offshore
        // view never executes the current decode, samples t2 or mixes biomes.
        float4 waterColor(Wave i, bool streams) {
            // The comparison view uses the original short waves and whitecaps without
            // allocating the old index buffer or compiling a pipeline on a keypress.
            [branch] if(weather.x<0 || (setting.w>0 && i.cap.b>.9999)) {
                float4 micro=fieldAt(i.uv.xy*.5);
                float4 drift=fieldAt(i.uv.zw);
                float3 water=i.col.rgb*lerp(micro.b,218.0/255,marine.x>0 ? 0 : .61*i.film.y);
                [branch] if(marine.x>0 && weather.x>0 && i.film.y>0) {
                    float2 world=(i.pos.xy-origin.xy)*origin.zw;
                    water=paintSea(i,world,water,i.col.rgb*(218.0/255),micro,drift,i.film.x,i.film.y);
                }
                [branch] if(i.ebb.x>0) {
                    float2 world=(i.pos.xy-origin.xy)*origin.zw;
                    water=paintStrand(i,world,water);
                }
                // The mesh supplies only irradiance. Evaluate narrow ray folds
                // per pixel so they cannot trace the edges of a mesh triangle.
                // Only natural alluvium contains caustics in its blue channel.
                [branch] if(marine.x<=0 && streams && river.x>=3 && setting.x<.5 && i.film.x>0) {
                    float2 w=(i.pos.xy-origin.xy)*origin.zw;
                    float2 ray=float2(w.x-.21*w.y,w.y+.51*w.x)*float2(.039,.078);
                    float2 bend=(micro.rg-.5)*float2(.027,.017)+(drift.rg-.5)*.006;
                    float2 lens=ray+bend+motion.z*float2(.002,-.004);
                    float beam=alluvium.SampleLevel(linearWrap,lens,0).b;
                    [branch] if(river.x>=4) {
                        // Filter hairline ridges across the projected short axis.
                        // The same two slow displacements bend and break each train.
                        beam=.5*(beam+alluvium.SampleLevel(linearWrap,lens+float2(.00054,.00155),0).b);
                        float phase=dot(w,float2(8.3,16.7))+dot(bend,float2(161,318))-motion.z*1.17;
                        float ridge=saturate(.53+.60*sin(phase));
                        float packet=saturate(.5+2.8*(micro.g-drift.r));
                        beam=beam*.69+.50*packet*(ridge*ridge*ridge-.23)+.036;
                    }
                    water+=float3(.202,.194,.154)*(beam-.116)*i.film.x;
                }
                float cap=i.cap.a*drift.a;
                [branch] if(i.film.w>.001 && weather.x>0) {
                    float2 p=(i.pos.xy-origin.xy)*origin.zw;
                    float4 cells=fieldAt(.165*p-.009*motion.xy+.013*drift.gr);
                    float d=i.film.z/i.film.w+.053*(cells.g-.5)+.040*(drift.r-.5);
                    float w=.024+.044/max(.55,weather.x);
                    float rim=1-smoothstep(.18*w,1.6*w,abs(d));
                    float lace=smoothstep(.29,.81,.57*cells.a+.43*drift.a);
                    float fray=1-smoothstep(.047,.184,abs(d-.022));
                    float foam=(rim*(.084+.182*drift.a)+fray*lace*.41);
                    cap=lerp(cap,max(.49*cap,saturate(foam)),marine.x*i.film.w);
                }
                float alpha=i.col.a+(1-i.col.a)*cap;
                return float4(lerp(water,i.cap.rgb,cap/max(alpha,.0001)),alpha);
            }
            float2 p=(i.pos.xy-origin.xy)*origin.zw;
            float fresh=streams ? 1-i.cap.b : 0;
            float4 streamColor=0;
            [branch] if(fresh>.0001) {
                streamColor=inlandWater(i,p);
                if(fresh>=.99999) return streamColor;
                i.uv.zw=i.uv.xy*.8;
                i.cap.rgb=float3(228,248,255)/255;
            }
            float2 s=p-motion.xy;
            // Long oblique packets modulate a second, crossing train. Do not rotate the
            // whole texture when the wind changes, or move any coastline vertices.
            float2 a=float2(s.x+.29*s.y, s.y-.29*s.x)*float2(.0051,.0162);
            float2 swell=fieldAt(a).rg*2-1;
            float2 q=p-.46*motion.xy+float2(.135,-.092)*motion.z+.31*swell;
            float2 b=float2(q.x-.19*q.y, q.y+.19*q.x)*float2(.019,.071);
            float2 chop=fieldAt(b).gr*2-1;
            // Vertex UV already contains displacement from the simulated sea.
            float2 micro=i.uv.xy*.5+.0047*chop-.002*motion.xy;
            float4 fine=fieldAt(micro);
            float detail=fine.b-.855;
            float focus=saturate(weather.x*1.27);
            float band=.68*swell.x+.34*swell.y;
            float wind=waves.w, tide=motion.w;
            float level=.56*band+.41*chop.x+.22*chop.y;
            float clear=smoothstep(.12,.44,i.col.g);
            // Exposed wet sand can still carry an opaque vertex. Reject the warm
            // sediment instead of painting a cool glint across the receding tide.
            float sea=(1-smoothstep(.54,.87,i.col.g))*i.col.a*saturate(24*(i.col.b-i.col.r));
            float chopLight=waves.x*sea*(.49+.51*clear+.32*weather.y);
            float slope=level+.28*chop.x+.12*(fine.r-.5);
            float3 water=i.col.rgb*(1.149+detail*(.26+.62*focus));
            // Preserve crest colour. Backlit ridges scatter more cyan than troughs.
            water+=chopLight*(level*(water*.18+float3(.004,.023,.032))
                      +max(0,slope-.16)*float3(.013,.038,.054));
            float patch=swell.y*.66+chop.y*.12+.19*tide;
            water+=waves.z*sea*(float3(.006,.032,.021)*clear*patch+
                    float3(.001,.005,.010)*(1-clear)*band);
            if(waves.y>0) {
                float2 screen=i.pos.xy*path.xy;
                float cross=screen.x-path.z+(screen.y-.5)*path.w+.057*swell.y;
                float cone=rcp(1+cross*cross*(42-13*wind+29*weather.z));
                // A narrow specular lobe broken by small facets and passing wave groups.
                float facet=saturate(.32+.46*chop.x+.25*band+detail*2.37+.24*(fine.g-.5));
                float lobe=facet*facet; lobe*=lobe; lobe*=lobe;
                float gleam=(lobe*(.27+.63*focus)+(.027+.042*weather.w)*max(0,slope+.4));
                float lit=(.048+.952*cone*cone)*(.86+.24*chop.y);
                water+=sun.rgb*waves.y*sea*gleam*lit;
            }
            float4 spray=fieldAt(i.uv.zw);
            [branch] if(marine.x>0) {
                // The independent GPU ocean carries soundings in its existing
                // colour attenuation. Keep its ice, silt and tide masks intact.
                float d=1.3+12*(1-smoothstep(.15,.69,i.col.g));
                float wet=saturate(8*(i.col.b-i.col.r)+.35)*i.col.a;
                water=paintSea(i,p,water,lerp(i.col.rgb*1.149,water,.41),fine,spray,d,wet);
            }
            float foam=spray.a*i.cap.a;
            // A over B in straight alpha, including partially covered shoreline pixels.
            float alpha=i.col.a+(1-i.col.a)*foam;
            float4 salt=float4(lerp(saturate(water),i.cap.rgb,foam/max(alpha,.0001)),alpha);
            return streams ? lerp(salt,streamColor,fresh) : salt;
        }
        float4 BreakerPS(Wave i):SV_Target { return waterColor(i,false); }
        float4 InlandPS(Wave i):SV_Target { return waterColor(i,true); }
        """;
        private readonly InputLayoutDescription _labLayout = new(
            new InputElementDescription("POSITION",0,Format.R32G32B32_Float,0,0),
            new InputElementDescription("TEXCOORD",0,Format.R32G32_Float,12,0),
            new InputElementDescription("COLOR",0,Rgba,20,0),
            new InputElementDescription("TEXCOORD",1,Format.R32G32_Float,24,0),
            new InputElementDescription("COLOR",1,Rgba,32,0));
        private Task<(byte[] Vertex,byte[] Pixel,byte[] Inland)>? _opticsJob;
        private bool _opticsFailed;
        private SurfaceLight _surfaceLight;
        private int _waterImage, _riverImage;
        internal bool LabSurfaceReady {get;private set;}
        internal bool LabSurfaceActive {get;private set;}

        internal void StartLabSurface()
        {
            if (!LabSurfaceReady && !_opticsFailed)
                _opticsJob ??= Task.Run(() => (
                    DxShaders.Compile("BreakerVS","vs_5_1",LabWaterProgram),
                    DxShaders.Compile("BreakerPS","ps_5_1",LabWaterProgram),
                    DxShaders.Compile("InlandPS","ps_5_1",LabWaterProgram)));
        }

        internal bool PrepareLabSurface()
        {
            if (_opticsJob == null) return LabSurfaceReady;
            try
            {
                var shaders=_opticsJob.GetAwaiter().GetResult();
                foreach (var pass in new[] { Pass.LabWater,Pass.InlandWater })
                {
                    _vs[(int)pass]=shaders.Vertex;
                    _ps[(int)pass]=pass==Pass.LabWater ? shaders.Pixel : shaders.Inland;
                    foreach (int d in new[] {1,4})
                    {
                        var key=new Key(pass,0,d,CullMode.None);
                        if (!_states.ContainsKey(key)) _states.Add(key,Own(CreateState(key)));
                    }
                }
                LabSurfaceReady=true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or SharpGen.Runtime.SharpGenException)
            {
                _opticsFailed=true;
                Console.Error.WriteLine($"Lab surface unavailable: {ex.Message}");
            }
            finally { _opticsJob=null; }
            return LabSurfaceReady;
        }

        internal bool SetLabSurface(int texture, SurfaceLight light, int gravel)
        {
            _surfaceLight=light;
            _waterImage=texture;
            _riverImage=gravel;
            return LabSurfaceActive=LabSurfaceReady;
        }
        internal void EndLabSurface() => LabSurfaceActive=false;
        private bool DrawLabSurface(uint indices)
        {
            if (!LabSurfaceActive) return false;
            int sampler=-1;
            BindSprite(_waterImage,ref sampler);
            bool inland=_surfaceLight.River.X>0;
            if(inland) _cmd.SetGraphicsRootDescriptorTable(5,_images[_riverImage].View);
            _cmd.SetGraphicsRoot32BitConstants(1,_surfaceLight,0);
            Pipeline(inland ? Pass.InlandWater : Pass.LabWater,BlendMode,SpriteDepth(1));
            _cmd.DrawIndexedInstanced(indices,1,0,0,0);
            return true;
        }
    }
}

namespace Nex.Engine
{
    public struct SurfaceLight
    {
        public Vector4 Origin,Motion,Waves,Sun,Path,Weather,River,Bank,Setting,Waterfront,District,Marine,Brush;
    }
    public sealed partial class SpriteRenderer
    {
        public bool LabSurfaceReady => DrawList.LabSurfaceReady;
        public void StartInland() => DrawList.StartLabSurface();
        public bool PrepareInland() => DrawList.PrepareLabSurface();
        public bool SetLabSurface(Texture texture,SurfaceLight light,Texture? gravel=null) =>
            DrawList.SetLabSurface(texture.Id,light,gravel?.Id ?? texture.Id);
        public void EndLabSurface() => DrawList.EndLabSurface();
    }
}
#endif
