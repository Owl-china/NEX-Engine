#if NEX_BETA
using System.Numerics;
using System.Threading.Tasks;
using Vortice.Direct3D12;
using Vortice.DXGI;
namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        private const string LabSeabedShader = """
    Texture2D image : register(t0);
    SamplerState sampling : register(s0);
    struct VSOut { float4 pos:SV_POSITION; float4 col:COLOR; float2 uv:TEXCOORD; };
    cbuffer Seabed : register(b1) {
        float4 mode;  // enhanced, image width, site id, hull count
        float4 light; // sun transmission, low sun, east/west bias, wind
        float4 hull[10];
        float4 optics; // refraction, caustics, shafts, motes
    };
    float4 tex(float2 uv) {
        float h=mode.y*.5;
        float2 p=clamp(uv,.5/float2(mode.y,h),1-.5/float2(mode.y,h));
        return image.SampleLevel(sampling,p*float2(1,h/(h+512)),0);
    }
    float elevation(float2 uv){
        float h=mode.y*.5;
        float2 p=clamp(uv*float2(1024,512),.5,float2(1023.5,511.5));
        return image.SampleLevel(sampling,(p+float2(0,h))/float2(mode.y,h+512),0).r*25.5-15;
    }
    float4 noise4(float2 p){
        int2 q=(int2)floor(p);
        float2 f=frac(p);
        f=f*f*(3-2*f);
        return image.SampleLevel(sampling,(float2(q&511)+f+.5)/float2(4096,1537),0)*2-1;
    }
    float4 wallSample(float2 p){
        float2 at=clamp((p+512)*4,float2(0,0),float2(4094,1022));
        return image.SampleLevel(sampling,(at+float2(.5,513.5))/float2(4096,1537),0);
    }
    // Water-column response in projected world units. Never samples the framebuffer,
    // displaces a silhouette, or creates a second geometry/particle layer.
    float2 lens(float2 p,float t,float2 r) {
        float2 bend=float2(sin(.62*p.x+.24*p.y+.59*t+.58*r.y),
                           cos(.45*p.x-.87*p.y-.66*t+.62*r.x));
        return optics.x*(.038+.024*light.w)*(.76*bend+.54*r.yx);
    }
    float4 curvature(float2 pos) {
        float2 q=frac(pos)*256;
        float2 sampleAt;
        if(mode.z==37) {
            float band=floor(q.y/64);
            sampleAt=(float2(q.x+257*band,q.y-64*band+2049)+.5)/float2(1280,2114);
        } else if(mode.z>38.5) {
            sampleAt=(q+float2(1024.5,.5))/float2(4096,1537);
        } else {
            sampleAt=(q+float2(1024.5,mode.y*.5+.5))/float2(mode.y,mode.y*.5+512);
        }
        return (image.SampleLevel(sampling,sampleAt,0)-128./255.)*2.28;
    }
    float3 waterColumn(float3 bed,float2 p,float t,float2 r,float depth,float sheltered) {
        float transmission=light.x*(1-.58*light.w)*(1-.73*light.y);
        float sunny=transmission*sheltered*(1-smoothstep(.50,.93,depth));
        [branch] if(sunny<.002 || (optics.y+optics.z+optics.w)==0) return bed;

        float2 q=p+.07*r;
        [branch] if(optics.y>.001 && depth<.76) {
            // Sum the Hessians of two moving wave trains (one rotated 90 degrees).
            // A small area determinant is a fold in the refracted ray bundle.
            float4 a=curvature((q-float2(.45,.31)*t)*.054);
            float4 b=curvature((q.yx*float2(1,-1)+float2(.34,.56)*t)*.071);
            float3 h=a.xyz+.68*float3(b.y,b.x,-b.z);
            float det=abs((1-h.x)*(1-h.y)-h.z*h.z);
            float fold=1-smoothstep(.014,.235+.25*depth,det);
            float halo=saturate(1-det);
            float group=saturate(.56+.28*a.w+.2*b.w+.19*r.x-.25*depth);
            float net=(.63*fold+.37*halo*halo)*group;
            float illumination=sunny*optics.y*(1-smoothstep(.14,.76,depth));
            bed+=illumination*(net-.087)*(bed*float3(.31,.26,.21)+float3(.046,.072,.064));
        }
        // Project a broad, soft cone into the water. Each opening has a broken edge
        // and fades to zero below the visible column. No streaks in empty abyssal water.
        [branch] if(optics.z+optics.w>.001) {
            float axis=q.x-(.26+.19*light.z)*q.y;
            float veil=sin(.31*axis+.19*q.y+.18*t)+.52*cos(.59*q.y-.14*t);
            float slit=sin(.77*axis+.27*t+.45*veil)+.44*cos(1.69*axis-.16*t+.24*r.x);
            float pool=smoothstep(.22,1.29,slit)*smoothstep(-.58,1.33,veil);
            float glow=pool*(.88+.13*r.x+.14*r.y)*sunny;
            bed+=float3(.048,.103,.111)*optics.z*glow*(.68+.48*depth);
            [branch] if(optics.w>.001 && glow>.004) {
                // Sparse deterministic motes. The population advects with the water,
                // survives camera returns and never enters the simulation particle list.
                float2 m=(p-float2(.13,-.061)*t+.018*r)*float2(.56,.39);
                float3 h=frac(floor(m).xyx*float3(.1031,.11369,.13787));
                h+=dot(h,h.yxz+19.19);
                float3 rnd=frac((h.xxy+h.yzz)*h.zyx);
                float2 d=(frac(m)-(.15+.70*rnd.xy))*float2(1,.72);
                float size=.00025+.00087*rnd.y;
                float dust=saturate(1-dot(d,d)/size);
                float pulse=.61+.39*sin(.92*t+6.28*rnd.x);
                bed+=float3(.54,.79,.71)*optics.w*dust*glow*pulse*smoothstep(.24,.62,rnd.z);
            }
        }
        return bed;
    }
    float4 boundaryWater(VSOut input){
        float2 p=input.uv;
        float t=mode.y;
        float2 swell=float2(sin(p.y*3.18+p.x*1.42+t),sin(p.y*2.44-p.x*3.8-.89*t));
        p+=.036*swell;
        [branch] if(optics.x>0) p+=.81*lens(p,t,swell);
        float4 rock=noise4(p*float2(2.42,1.68)+42);
        float4 grit=noise4(p*float2(8.19,5.74)+.4*rock.xy);
        float4 facet=wallSample(p+.17*rock.xy+.065*grit.zw);
        if(facet.a<.002)return 0;
        float z=facet.x*255/9-20;
        float down=saturate((3-z)/20);
        float slope=smoothstep(.14,.85,facet.z);
        // Reconstruct the surface coordinate by undoing the vertical projection.
        float2 ground=float2(p.x,p.y+z);
        float4 block=noise4(ground*.82+29);
        float4 grooves=noise4(float2(p.x*3.48,p.y*.39)+.21*rock.xy);
        float4 flint=noise4(float2(p.x*10.1,p.y*1.65)+.51*grooves.xy);
        float4 grain=noise4(p*float2(21.1,12.6));
        float cracks=1-smoothstep(.025,.19,abs(grooves.x+.22*flint.g+.065*grit.y));
        float bedding=sin(4.5*z+1.21*block.x+.67*grit.x);
        float shafts=slope*(.19*grooves.z+.11*flint.b-.35*cracks);
        float k=saturate(facet.y+.16*rock.b+.09*grit.g+.075*grain.z+.064*bedding+shafts);
        float3 mortar=lerp(float3(.018,.09,.151),float3(.207,.42,.475),k*k);
        float3 face=lerp(float3(.006,.035,.083),float3(.113,.317,.414),k*k);
        float3 bed=lerp(mortar,face,saturate(slope+.71*down));
        bed*=.91+.12*block.b+.07*rock.a;
        float lip=smoothstep(1.8,4.4,z)*smoothstep(.38,.89,k);
        bed+=float3(.033,.064,.067)*lip;
        bed=lerp(bed,float3(.003,.026,.073),smoothstep(.04,.95,down));
        [branch] if(optics.y+optics.z>0)
            bed=waterColumn(bed,p,t,swell,.33+.67*down,.63*(1-slope*.47));
        return float4(bed,facet.a*input.col.a*(.82+.095*k)*(1-smoothstep(.72,.995,down)));
    }

    float4 seaNoise(float2 x) { return image.SampleLevel(sampling,x,0)-0.5; }
    float2 turnWater(float2 p,float a) {
        float s,c; sincos(a,s,c); return float2(p.x*c-p.y*s,p.y*c+p.x*s);
    }
    // Two advected parcels cross-fade before shear can stretch them into concentric rings.
    float4 parcel(float2 p,float r,float w,float phase,float stream,float seed) {
        float age=phase*5.0;
        float2 q=turnWater(p,-age*w)*(1+age*.044);
        float4 rough=seaNoise(q*.097+seed);
        float2 adv=q+rough.xy*.25+rough.zw*.084;
        float4 banks=seaNoise(adv*.022+seed);
        float4 froth=seaNoise(adv*.178-seed);
        float2 uv=float2(atan2(q.y,q.x)*.15915494,
                    .068*r+.012*rough.x+.018*banks.y+.003*froth.g+.018*age+stream);
        float4 lines=seaNoise(uv+seed);
        float4 small=seaNoise(uv*float2(2,2.1)+seed+.47+rough.xy*.004);
        return float4(banks.x+.48*banks.y+.18*rough.b,lines.r+.47*lines.g+.27*small.r,
                      lines.b+.48*small.g+.32*froth.b, froth.g+.42*froth.a+.36*small.a);
    }
    float4 current(float2 p,float time,float style,float sense,float seed) {
        float slow=(style<.5)?0:1-step(1.5,style),fast=step(2.5,style),funnel=1-slow-fast;
        float r=max(.003,length(p));
        float2 outwards=p/r;
        float spin=sense*(.095+(1.62-.64*slow+.61*funnel)/(1+.112*r*r));
        float clock=time*.2+seed;
        float t0=frac(clock),t1=frac(clock+.5);
        float sweep=.045*sin(2.0*atan2(p.y,p.x)+.37*r-.64*time)+.016*sin(time*.63-.38*r);
        float4 a=parcel(p,r,spin,t0,sweep,seed);
        float4 b=parcel(p,r,spin,t1,sweep,seed+.403);
        float4 f=lerp(a,b,smoothstep(.22,.78,abs(2*t0-1)));
        float4 water=seaNoise(.047*p+float2(.016,-.008)*time);
        float4 cap=seaNoise(.21*p+float2(.019,.004)*time);
        float d=r+.45*f.x+.31*f.y+.064*f.w;
        float edge=1-smoothstep(6,15,d);
        float width=2.12+1.46*slow-.61*funnel;
        float core=1/(1+(d*d)/(width*width));
        float rim=smoothstep(.12,1.7,d)*(1-smoothstep(3.1,11,d));
        float lean=dot(outwards,float2(.54,-.84));
        float gloss=dot(outwards,float2(.70,-.714));
        float lines=.48*f.y+.33*f.z+.18*water.g+.13*cap.b;
        float streaks=saturate(.38+lines+.34*f.x);
        float3 waterCol=float3(.084,.161,.228)+float3(.035,.085,.103)*streaks;
        float light=saturate(.37+.27*lean+lines+.1*f.x);
        float pitch=rim*(.39+.75*funnel+.17*fast);
        waterCol+=float3(.12,.17,.18)*pitch*(lean*.61+lines+.18*water.r);
        waterCol+=float3(.24,.29,.29)*pow(light,5)*(.23+.65*rim)*saturate(.65+gloss);
        waterCol+=float3(.048,.066,.073)*(f.z+.51*cap.g+.26*water.a);
        float shade=core*(.43+.46*funnel+.12*fast);
        waterCol=lerp(max(.016,waterCol),float3(.019,.049,.082),shade);
        float band=exp(-.42*abs(d-4.2));
        float activity=.67*f.x+.75*f.y+.33*f.z+.34*f.w+.36*water.z+.38*cap.b;
        float windrow=0;
        if(fast>.5) {
            float seamY=p.y+.4*sin(.41*p.x+time*.88)+.68*water.r+.45*water.g;
            windrow=exp(-.32*min(abs(seamY+3.2),abs(seamY-3.7)));
        }
        float threshold=.707+.017*slow-.054*fast-.224*band-.225*windrow+.19*saturate((r-8)*.23);
        float lint=smoothstep(threshold-.24,threshold+.09,activity);
        float fleck=smoothstep(threshold-.03,threshold+.35,activity+.20*f.w+.16*cap.a);
        float foam=(.28*lint+.74*fleck)*smoothstep(.36,2,d);
        float turbidity=fast*(.11+.48*windrow)*saturate(.53+f.x+.3*f.y+.25*cap.b);
        waterCol+=float3(.19,.34,.37)*turbidity;
        float veils=smoothstep(.13,.89,f.x+.63*f.y+.12*water.g);
        float lace=smoothstep(.045,.27,f.z+.26*f.w+.23*cap.a);
        float swell=1-smoothstep(6,13,d);
        foam+=saturate(.36*veils*lace+.055*lace)*swell*smoothstep(.75,3.45,d);
        waterCol+=float3(.045,.086,.092)*slow*swell*(.37+streaks);
        waterCol=lerp(waterCol,float3(.69,.80,.81)+.15*f.w,saturate(foam));
        float opacity=saturate((.48+.41*rim+.36*core+.68*foam-.084*slow+.1*fast)*edge);
        // Project the inner wall onto the same inclined water surface as the B funnel.
        if(style<.5 && r<4.4) {
            float height=1.74*(1+.075*sin(1.47*time));
            float2 q=float2(p.x,1.94*(.5*p.y+height/(1+dot(p,p)/3.4969)-.66*height));
            q.x-=.23*q.y;
            float throat=length(q)+.104*f.x+.075*f.y+.038*f.z+.021*water.g;
            float mouth=1.28+.066*sin(1.65*time);
            float ink=(1-smoothstep(.57*mouth,1.40*mouth,throat))*(1-smoothstep(2.5,3.85,r));
            float skirt=1-smoothstep(.85*mouth,1.86*mouth,throat);
            float3 deep=lerp(float3(.002,.009,.022),float3(.009,.037,.066),smoothstep(.37,1.45,throat));
            waterCol=lerp(waterCol*(1-.34*skirt),deep,ink);
            opacity=lerp(opacity,1,ink);
        }
        return float4(waterCol,opacity);
    }
    // Use continuous world coordinates, so scrolling, LOD changes and batch edges do not reset the bed.
    float3 sediment(float2 cell,float2 local,int zone,float mid) {
        uint key=asuint((int)cell.x)*43933u+asuint((int)cell.y)*103231u;
        key^=key>>15;key*=0x86d15a35u;key^=key>>13;
        float3 choice=image.Load(int3(zone*256+(int)(key&255),2048,0)).rgb;
        // Preserve the up axis of projected colonies and escarpments.
        float2 flip=float2((key&256)?-1:1,(key&512)&&choice.z<.5?-1:1);
        float2 q=clamp(127.5+local*flip*171,0,254.99);
        // Clamp before filtering, so no sample can borrow a neighbour's biome.
        float2 at=(choice.xy*float2(255*256,255*512)+q+.5)/float2(1280,2114);
        float4 material=image.SampleLevel(sampling,at,0);
        [branch] if(mid>0)
            material=lerp(material,image.SampleLevel(sampling,at+float2(0,256./2114.),0),mid);
        return material.rgb*(.68+.64*material.a);
    }
    float3 stratum(float2 p,int zone,float mid){
        float2 cell=floor(p+.5),s=p-cell;
        float2 stepTo=sign(s);
        // A wider solid interior keeps the projected forms intact. The rim
        // still converges to an equal blend on both sides of each shared edge.
        float2 edge=abs(s);
        edge+=(edge-.5)*(zone==3?0:.42*hull[0].w);
        float2 weight=.5*smoothstep(.264,.5,edge);
        float3 a=sediment(cell,s,zone,mid);
        [branch]if(weight.x>0)
            a=lerp(a,sediment(cell+float2(stepTo.x,0),s-float2(stepTo.x,0),zone,mid),weight.x);
        [branch]if(weight.y>0){
            float2 y=float2(0,stepTo.y);
            float3 b=sediment(cell+y,s-y,zone,mid);
            [branch]if(weight.x>0)b=lerp(b,sediment(cell+stepTo,s-stepTo,zone,mid),weight.x);
            a=lerp(a,b,weight.y);
        }
        return a;
    }
    float4 continentalWater(VSOut input){
        if(input.col.a<.002)return 0;
        float2 p=input.uv;
        float t=mode.y;
        float2 ripple=float2(sin(dot(p,float2(2.57,3.76))+t),cos(dot(p,float2(2.8,-2.7))-.85*t));
        float2 shoal=float2(sin(dot(p,float2(.147,.067))),cos(dot(p,float2(.062,-.111))));
        float2 distortion=shoal*2.16+.48*sin(.47*p.yx+shoal)+.042*ripple;
        [branch] if(optics.x>0) distortion+=lens(p,t,ripple)*(.52+input.col.b);
        float2 q=p+distortion;
        float2 local=float2(q.x+.24*q.y,q.y-.38*q.x)/float2(19.7,26.9);
        bool lake=input.col.r>.5;
        float sea=lake?.08:input.col.b;
        float ledge=sin(.14*q.x-.087*q.y+.77*shoal.y)+.69*cos(.163*q.y+.122*q.x);
        float offshore=smoothstep(.19,.67,sea);
        float mid=smoothstep(.24,.82,sea+.18*ledge);
        // Sand stays legible near shore. Only isolated outcrops show through the middle water.
        float glimpses=smoothstep(.57,1.45,ledge+.32*shoal.y);
        float visibility=lerp(1,.042+.206*hull[0].w+.61*glimpses,offshore);
        mid*=lerp(.75+.25*glimpses,1,lake?0:hull[0].w);
        int zone=lake?3:p.x<hull[0].x?0:p.x>hull[0].y?2:1;
        float3 bed=stratum(local,zone,mid);
        // Blend pale sand and low gravel into the shallow biome, keeping the rock patches irregular.
        float sand=(1-offshore)*(.42+.27*shoal.y+.13*shoal.x-(zone==1?.22*hull[0].z:0));
        [branch]if(!lake && offshore<.97 && sand>0){
            bed=lerp(bed,stratum(local*1.29+float2(11.6,-4.3),3,0),sand);
        }
        float border=min(p.x-hull[0].x,hull[0].y-p.x);
        [branch]if(zone==1 && border<6){
            float3 neighbor=stratum(local,p.x<0?0:2,mid);
            bed=lerp(neighbor,bed,smoothstep(0,6,border));
        }
        // Fine scree over the larger formations. Mirrored UVs preserve the edges of the rock sample.
        float2 scree=abs(frac((p+.11*distortion)/float2(12.7,21.3))-.5)*2;
        int2 pebble=int2(512,768)+int2(255*scree);
        float grain=dot(image.Load(int3(pebble,0)).rgb,float3(.28,.5,.22));
        bed*=clamp(.83+.66*grain,.87,1.15);
        float glimmer=sin(dot(p,float2(4.36,3.72))+t*.69+ripple.x);
        float3 filter=lerp(float3(.39,.63,.58),float3(.21,.49,.57),sea);
        float3 fluid=lerp(float3(.01,.19,.24),float3(.005,.098,.203),sea);
        float3 relief=bed*filter*(.89+.116*shoal.x+.097*ledge+.044*ripple.y+.027*glimmer);
        float3 rgb=fluid+relief*(.72+.28*light.x);
        [branch] if(optics.y+optics.z+optics.w>0)
            rgb=waterColumn(rgb,p,t,ripple,sea,lake?.54:1);
        return float4(rgb,input.col.a*visibility*(.76-.067*sea));
    }
    float4 Seafloor(VSOut input):SV_Target {
        if(mode.z==37)return continentalWater(input);
        // Fully transparent borders include the freshwater half of an estuary.
        // No bed, caustic, hull, or refraction term contributes here.
        [branch] if(input.col.a<=0)return 0;
        if(mode.z>38.5)return boundaryWater(input);
        if(mode.z>37.5){
            if(dot(input.uv,input.uv)>275)return 0;
            float4 gyre=current(input.uv,mode.y,0,1,.144);
            gyre.a*=input.col.a;
            return gyre;
        }
        float2 p=(input.uv-.5)*64;
        float2 bytes=round(input.col.rg*255);
        float t=(bytes.x+256*bytes.y)/64.0;
        float a=sin(p.x*1.59+p.y*.78+t*.86)+.57*sin(p.y*3.14-p.x*2.01-t*.58);
        float b=cos(p.y*1.83+p.x*.45-t*.67)+.51*cos(p.x*3.44+p.y*2.07+t*1.17);
        float2 uv=input.uv+float2(a,b)*.00025;
        float4 bed=tex(uv);
        if(bed.a<.005)discard;
        float hot=smoothstep(.09,.31,bed.r-bed.b);
        float glow=sin(2.24*t+.51*p.x+.46*p.y+.68*a+.48*b);
        float waves=sin(5.63*p.x+3.1*p.y+.78*t+1.8*a+2*b);
        float caustic=saturate(1-abs(waves)*4)*saturate(.31*b+.18*a);
        float3 base=bed.rgb*((mode.x>.5?.87:input.col.b)+.019*a+.014*b+.115*caustic);
        if(hot>.01) {
            float2 drift=.00062*float2(a+b,glow-waves);
            float3 vein=tex(uv+drift).rgb;
            base=lerp(base,vein*(.91+.12*glow),hot*.71);
            base+=hot*float3(.066,.057,.014)*(.53+.43*glow);
        }
        if(mode.x<.5)return float4(base,bed.a*input.col.a*(.95+.047*hot));
        // Projected geometric relief and a site-dependent water column, in visual units.
        float z=elevation(uv);
        float level=input.col.b;
        float shoal=1-smoothstep(.018,.182,level);
        float datum=11+min(level,.32)*37-3.75*shoal;
        float depth=clamp(datum-3.15*z,4.4,96);
        float depth01=saturate(depth/35);
        float2 swell=float2(sin(.64*p.y+.43*p.x-t*1.4+b)+a,cos(.52*p.x+.68*p.y+t*1.16+a)+b);
        float ripple=sin(p.y*6.23+p.x*2.1+t*2.18+b+.76*a);
        float2 warped=uv+(.25+saturate(depth*.056))*(.00036+.00024*light.w)*(swell+.27*float2(ripple,waves));
        [branch] if(optics.x>0)
            warped+=lens(p,t,float2(a,b))*(.42+.81*depth01)/64;
        float4 floor=tex(warped);
        if(floor.a<=.002) return 0;
        float2 blur=float2(.00047,.00094)*(.34+depth01*1.57);
        float3 soft=tex(warped+blur).rgb+tex(warped-blur).rgb+
                    tex(warped+blur*float2(-1,1)).rgb+tex(warped+blur*float2(1,-1)).rgb;
        float3 albedo=lerp(floor.rgb,soft*.25,.09+.62*depth01);
        // Anisotropic extinction, shallow moving caustics and blue-green in-scatter.
        float sun=light.x;
        float3 trans=exp(-float3(.058,.030,.017)*depth);
        float beam=saturate(.51+.23*a+.19*b);
        float line1=sin(2.74*p.x+2.03*p.y-.77*t+1.14*a+.6*b);
        float line2=sin(-1.32*p.x+3.92*p.y+t*1.04+b+1.34*a);
        float net=pow(saturate(1-abs(line1+.57*line2)*2.51),2)*(.24+.76*beam);
        float3 water=float3(.029,.152,.234)*(.82+.12*beam+.11*sun);
        float deep=smoothstep(24,65,depth);
        water=lerp(water,float3(.003,.017,.042),deep);
        water=lerp(water,float3(.027,.33,.35),shoal*.88);
        trans*=1-shoal*float3(.38,.12,.026);
        // The warm tips on branching colonies sit closer to the light than the sediment below.
        float tips=smoothstep(.19,.47,albedo.r-albedo.g)*shoal;
        trans.r+=.21*tips;
        float3 benthic=albedo*(.89+.055*beam+sun*exp(-depth*.073)*(.56*net+.13*caustic));
        float3 underwater=trans*benthic+(1-trans)*water;
        float abyssal=smoothstep(34,64,depth);
        underwater=lerp(underwater,water,abyssal);
        // Preserve the penumbra of vertical cliffs across projected height discontinuities.
        bool abyss=mode.z==8 || mode.z==11 || mode.z==10 || mode.z==31 || mode.z==30 || mode.z==22;
        float recess=abyss ? 1-smoothstep(.023,.21,soft.b*.25) : 0;
        underwater=lerp(underwater,benthic*.71+float3(.003,.014,.032),.54*recess*(1-abyssal));
        float emissive=(mode.z==8||(mode.z>=16&&mode.z<=18))?hot:mode.z==11?smoothstep(.1,.55,floor.g-floor.r):0;
        underwater=lerp(underwater,base,emissive*.8*(1-.70*abyssal));

        float glint=pow(saturate(.49*waves+.23*ripple+.18*a+.28),6);
        underwater+=float3(.046,.078,.09)*glint*sun*(1-.76*deep);
        [branch] if(optics.y+optics.z+optics.w>0)
            underwater=waterColumn(underwater,p,t,float2(a,b),depth01,(1-recess)*(1-emissive)*(1-abyssal));
        float alpha=floor.a*input.col.a*lerp(.92-.16*depth01,.96,recess);
        alpha*=1-.64*abyssal;
        return float4(underwater, saturate(alpha+floor.a*input.col.a*.14*emissive));
    }
    """;
        private Task<byte[]>? _seafloorCode;

        internal void StartSeafloor(bool labSurface)
        {
            if (labSurface) StartLabSurface();
            if (_ps[(int)Pass.LabSeabed] == null)
                _seafloorCode ??= Task.Run(() => DxShaders.Compile("Seafloor","ps_5_1",LabSeabedShader));
        }

        // 共用海床管线。只有综合试验场需要额外的合成水面。
        internal void PrepareSeafloor(bool labSurface)
        {
            StartSeafloor(labSurface);
            _ps[(int)Pass.LabSeabed] ??= _seafloorCode!.GetAwaiter().GetResult();
            _seafloorCode = null;
            if (!labSurface || !PrepareLabSurface()) PrepareFoam();
            foreach (int depth in new[] { 2, 5 })
            {
                var key = new Key(Pass.LabSeabed, 0, depth, CullMode.None);
                if (!_states.ContainsKey(key)) _states.Add(key, Own(CreateState(key)));
            }
        }

        // 海床与刚提交的水面共用索引和深度。顶点按精灵布局直接写入，不再扫描或复制索引。
        internal void LabSeabed(WaterGrid grid, int tiles, SeafloorVertex[] vertices, int texture, SeafloorLight light)
        {
            if ((uint)tiles > WaterGrid.BatchSize || vertices.Length < tiles * grid.VerticesPerTile)
                throw new System.ArgumentOutOfRangeException(nameof(tiles));
            if (tiles == 0) return;
            Flush();
            var vb = Stream(vertices, tiles * grid.VerticesPerTile, out int offset, out uint size);
            uint count = (uint)(tiles * grid.IndicesPerTile);
            _cmd.IASetVertexBuffers(0, new VertexBufferView(vb.Address + (ulong)offset, size, (uint)sizeof(SeafloorVertex)));
            _cmd.IASetIndexBuffer(_waterIndices[grid].GPUVirtualAddress, count * sizeof(int), Format.R32_UInt);
            int sampler = -1;
            BindSprite(texture, ref sampler);
            _cmd.SetGraphicsRoot32BitConstants(1,light,0);
            Pipeline(Pass.LabSeabed, BlendMode, SpriteDepth(2));
            _cmd.DrawIndexedInstanced(count, 1, 0, 0, 0);
        }
    }
}
namespace Nex.Engine
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public readonly record struct SeafloorVertex(float X, float Y, float Z, float U, float V, uint Color);

    public struct SeafloorLight
    {
        public Vector4 Mode,Sun;
        private Vector4 a,b,c,d,e,f,g,h,i,j;
        public Vector4 Optics;
        public void Set(int index,Vector4 pos,Vector4 dims)
        {
            switch(index)
            {
                case 0:a=pos;b=dims;break;
                case 1:c=pos;d=dims;break;
                case 2:e=pos;f=dims;break;
                case 3:g=pos;h=dims;break;
                case 4:i=pos;j=dims;break;
            }
        }
    }
    public sealed partial class SpriteRenderer
    {
        public void StartSeafloor() => DrawList.StartSeafloor(labSurface: true);
        public void PrepareSeafloor(bool labSurface = false) => DrawList.PrepareSeafloor(labSurface);
        public void DrawLabSeabed(WaterGrid grid, int tiles, SeafloorVertex[] vertices, Texture texture, SeafloorLight light)
            => DrawList.LabSeabed(grid, tiles, vertices, texture.Id, light);
    }
}
#endif
