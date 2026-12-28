#if NEX_BETA
using System;
using System.Numerics;
using Vortice.Direct3D12;

namespace Nex.Engine
{
    public enum PowerField { Cloud, Plume, Lens }

    public sealed partial class SpriteRenderer
    {
        public bool PowerFieldsReady => DrawList.PowerFieldsReady;

        // All inputs are screen-pixel apertures and bounded local shader data. Scene is
        // optional, GPU-resident and shared by every lens in the same world pass.
        public void DrawPowerField(PowerField field, Texture noise, Texture? scene,
            Vector4 rect, Vector4 clock, Vector4 data, Vector4 extra, Vector4 flash)
            => DrawList.PowerQuad(field,noise.Id,scene?.Id ?? 0,rect,clock,data,extra,flash);
    }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        internal bool PowerFieldsReady => _ps[(int)Pass.PowerCloud] != null &&
            _ps[(int)Pass.PowerPlume] != null && _ps[(int)Pass.PowerLens] != null;

        private void CompilePowerPass(Pass pass,string name)
        {
            try { _ps[(int)pass]=DxShaders.Compile(name,"ps_5_1",FieldProgram); }
            catch (InvalidOperationException e)
            {
                // A driver/compiler without this optional path keeps the existing game sprites.
                Console.Error.WriteLine("SuperPowerFX "+name+": "+e.Message);
            }
        }

        internal void PowerQuad(PowerField field,int id,int frame,Vector4 rect,
            Vector4 clock,Vector4 data,Vector4 extra,Vector4 flash)
        {
            float x=rect.X,y=rect.Y,r=x+rect.Z,b=y+rect.W;
            if (!PowerFieldsReady || r<=0 || b<=0 || x>=_width || y>=_height ||
                rect.Z<=0 || rect.W<=0 || clock.W<=0) return;
            Flush();
            _cmd.SetGraphicsRootDescriptorTable(5,_images[frame==0?id:frame].View);
            var pose=new Pose(default,default,clock,data,extra,flash,
                new Vector4(1f/_width,1f/_height,frame!=0?1:0,0));
            _cmd.SetGraphicsRoot32BitConstants(1,pose,0);
            Quad(id, new(x,y,0,0,0,0),new(r,y,0,1,0,0),new(r,b,0,1,1,0),new(x,b,0,0,1,0));
            FlushBatches(field switch
            {
                PowerField.Cloud => Pass.PowerCloud,
                PowerField.Plume => Pass.PowerPlume,
                _ => Pass.PowerLens
            });
        }

        // A 3-D lattice in a wrapped RG texture. The neighbouring Z slice is in G.
        // One bilinear fetch + Z interpolation per octave, no per-frame uploads.
        private const string FieldProgram = """
        cbuffer Instance : register(b1) {
            row_major float4x4 unused0;
            row_major float4x4 unused1;
            float4 state;  // elapsed seconds, B variant, detail 0..4, opacity
            float4 data;
            float4 extra;
            float4 sparks;
            float4 pixel;
        };
        Texture2D lattice : register(t0);
        Texture2D background : register(t2);
        SamplerState linearWrap : register(s0);
        struct Frag {float4 pos:SV_POSITION;float4 col:COLOR;float2 uv:TEXCOORD;};
        float sq(float v){return v*v;}
        float bell(float x,float w){return exp2(-sq(x/max(.0001,w)));}
        float2 spin(float2 v,float a) {
            float c=cos(a),s=sin(a);
            return float2(c*v.x-s*v.y,s*v.x+c*v.y);
        }
        float noise3(float3 p) {
            float3 i=floor(p),f=frac(p);f=f*f*(3-2*f);
            float2 uv=i.xy+f.xy+float2(37,17)*i.z;
            float2 rg=lattice.SampleLevel(linearWrap,(uv+.5)/256,0).rg;
            return lerp(rg.x,rg.y,f.z);
        }
        float fb(float3 p) {
            float v=.52*noise3(p)+.267*noise3(p*2.07+2.1)+.137*noise3(p*4.26-5.2);
            return v+(state.z>=2 ? .076*noise3(p*8.68+4.66) : .038);
        }
        float fil(float3 p) {
            return .58*abs(noise3(p)*2-1)+.29*abs(noise3(p*2.12)*2-1)+.13*abs(noise3(p*4.35)*2-1);
        }
        float jitter(float2 p){return frac(52.982*frac(dot(p,float2(.06711056,.00583715))));}
        float softmax2(float a,float b,float s){float v=max(s-abs(a-b),0);return max(a,b)+v*v*.25/s;}
        float3 bend(float2 screen,float2 delta,float3 glow,float gain) {
            float2 q=screen*pixel.xy;
            float2 d=delta*pixel.xy;
            float2 edge=pixel.xy*1.5;
            float3 rgb=background.SampleLevel(linearWrap,clamp(q+d,edge,1-edge),0).rgb;
            if(state.z>3.5)rgb.b=background.SampleLevel(linearWrap,clamp(q+d*.62,edge,1-edge),0).b;
            return rgb*gain+glow;
        }

        // Ellipsoids sculpt the anvil. The continuous version rotates around a hollow
        // eye, the classic version advances three separate illuminated cloud cells.
        float4 CloudPS(Frag i):SV_Target {
            float t=state.x;
            bool classic=state.y>.5;
            float2 xy=(i.uv-.5)*float2(2,-1.06);
            float edge=saturate((.5-max(abs(i.uv.x-.5),abs(i.uv.y-.5)))*18);
            float cover=0;float3 color=0;
            int samples=12+5*(int)state.z;
            float ds=1.12/samples;
            float z=.56-jitter(i.pos.xy)*ds;
            float enter=data.x;
            float2 L=extra.xy,R=extra.zw;
            float2 strike=sparks.xy;
            float lx=dot(xy-L,xy-L),rx=dot(xy-R,xy-R);
            float charge=(sparks.z*exp(-16*lx)+sparks.w*exp(-19*rx)+data.z*exp(-13*dot(xy-strike,xy-strike)));
            [loop]for(int j=0;j<samples;j++,z-=ds) {
                if(cover>.985)break;
                float3 p=float3(xy.x,z*.90-xy.y*.51,.858*xy.y+.48*z);
                float2 plane=p.xy*float2(1,1.42);
                float rad=length(plane);
                float d,realZ=p.z;
                if(classic) {
                    float P=.487+.14*(1-enter);
                    float3 a=float3(p.x+P,p.y+.08,p.z+.035-.038*sin(t*.91));
                    float3 b=float3(p.x-.052*sin(t*.81),p.y-.07,p.z-.072);
                    float3 c=float3(p.x-P,p.y+.024,p.z+.048-.043*cos(t*.82));
                    d=.26-min(min(length(a*float3(.84,.94,1.38)),length(b*float3(.695,.76,1.083))),
                                      length(c*float3(.78,.94,1.32)));
                    d+=.062*(data.y-.55);
                    p.x-=t*.076;
                }else{
                    float l=atan2(plane.y,plane.x+.0001)*3+rad*4.8-t*1.04;
                    p.z+=.060*sin(l)*smoothstep(.02,.37,rad);
                    d=.247-length(float2(.272*rad,p.z))-.125*bell(rad,.19)+.028*cos(l);
                    p.xy=spin(plane,rad*1.96-.42*t);
                }
                d-=.26*(1-enter);
                if(d<-.15)continue;
                float3 u=p*float3(6.31,6.31,9.89);u.z-=.78*t;
                float3 warp=float3(noise3(u*.69+2.74),noise3(u*.78+5.37),noise3(u*.73));
                float f=fb(u+(warp-.5)*2.03);
                float r=fil(u*1.80+warp);
                float rho=d+.43*(f-.49)+.112*(r-.41);
                if(rho<-.032)continue;
                float absorb=1-exp(-ds*(classic?23:17)*smoothstep(-.029,.112,rho));
                float top=smoothstep(-.19,.34,realZ);
                float light=saturate(.43+.35*top+.84*(f-.5)+.24*(r-.42)-rho*2.1);
                float shade=light*light;
                float lip=bell(rho,.04)*(.14+top*.37);
                float3 rgb=classic ? lerp(float3(.11,.082,.135),float3(.875,.828,.862),shade):
                                      lerp(float3(.022,.062,.142),float3(.52,.72,.89),shade);
                rgb+=lip*(classic?float3(.16,.126,.121):float3(.057,.141,.24));
                float flick=classic?0:.11*pow(saturate(.5+.5*sin(t*6.12+7*rad+f*6)),5);
                rgb+=(classic?float3(.78,.681,1.0):float3(.38,.768,1.19))*(charge*(1.07+f*.57)+(1-top)*flick)*data.w;
                color+=(1-cover)*absorb*rgb;
                cover+=(1-cover)*absorb;
            }
            return float4(color/max(cover,.0001),saturate(cover*edge*state.w));
        }
        // The cap rolls on a torus, the column advects upward. Z is in the same
        // isometric projection as the battlefield. Front-to-back optical integration.
        float4 PlumePS(Frag i):SV_Target {
            float2 pn=float2((i.uv.x-.5)*24,24-32*i.uv.y);
            float t=state.x;
            bool classic=state.y>.5;
            float lift=classic?smoothstep(.34,1.59,t):1-exp(-max(0,t-.25)*1.16);
            float h=classic ? lerp(1.31,9.15+6.02*data.z,lift)+.23*max(t-1.35,0) :
                               1.51+2.63*smoothstep(.014,.49,t)+lift*10.9+max(0,t-2.67)*.31;
            float r=classic ? lerp(1.35+3.21*data.x,3.25+4.48*data.w,smoothstep(.36,1.28,t)) :
                               1.50+2.67*smoothstep(0,.368,t)+3.72*(1-exp(-.78*max(0,t-.39)));
            float widen=1+.043*max(t-3,0);
            r*=widen;
            float capH=r*lerp(.83,.502,lift)+.347;
            float stemF=lift*(1-smoothstep(4.26,6.38,t));
            float ember=classic?(.29+.96*data.y)*(1-smoothstep(3.65,6.38,t)):
                                  (1-smoothstep(.44,4.81,t))*.955;
            float fracture=smoothstep(3.88,7.2,t);
            float lo=max(-11.,-1.73205*pn.y),hi=min(21.,(h+capH+2.38-.866025*pn.y)*2);
            if(hi<=lo)return 0;
            int budget=28+(int)state.z*10;
            float stepSize=(hi-lo)/budget;
            float ray=hi-jitter(i.pos.xy)*stepSize;
            float cover=0;float3 outColor=0;
            [loop]for(int k=0;k<budget;k++) {
                if(cover>.992||ray<lo)break;
                float3 p=float3(pn.x,.866025*ray-.5*pn.y,.866025*pn.y+.5*ray);
                float2 q=p.xy-float2(.022,.009)*p.z*max(0,t-1.4);
                float rho=length(q)+.001;
                float z=p.z-h;
                float ring=capH*.807-length(float2((rho-r*.532)*.911,z));
                float core=capH*.974-length(float2(rho*.779,z-capH*.114));
                float orb=(1-length(float2(rho/r,z/capH)))*capH;
                float cap=lerp(orb,softmax2(ring,core,r*.285),lift);
                float u=saturate(p.z/max(.01,h));
                float column=(1.416+1.79*u*u*u+1.38*exp(-p.z*.78)+.22*cos(1.48*p.z-2.61*t))*stemF;
                float stem=stemF<.02?-7:min(column-rho,h-p.z);
                float root=(1-length((p-float3(0,0,.73))/float3(4.88,4.88,1.66)))*1.51-2.18*saturate(t*.56);
                float d=softmax2(softmax2(cap,stem,1.12),root,.71)-fracture*2.52;
                if(d< -2.14){ray-=max(stepSize,-d*.47);continue;}
                float capMix=smoothstep(-1.17,1.666,cap-stem);
                float2 crossSec=float2(rho-.548*r,z*.972);
                float2 vort=spin(crossSec,(classic?.883:1.117)*t+length(crossSec)*.28);
                float swirl=lift*.255*smoothstep(.8,4.6,rho);
                float3 up=float3(q+q/rho*(vort.x-crossSec.x)*swirl,z+(vort.y-crossSec.y)*swirl);
                up.xy=spin(up.xy,.079*t);
                float3 low=float3(spin(q,.15*p.z-.45*t),p.z-5.06*t);
                float3 uvw=lerp(low*float3(.8,.8,.53),up*(classic?.792:.711)+float3(2.46,-5.11,-t*.31),capMix);
                float3 a=uvw*.714-t*.212;
                float3 perturb=float3(noise3(a),noise3(a+9.13),noise3(a+21.05));
                uvw+=(perturb-.5)*1.66;
                float f=fb(uvw);
                float ridges=fil(uvw*1.58);
                float curr=(f-.485)*4.51+(ridges-.46)*1.51;
                float sd=d+curr;
                ray-=stepSize;
                if(sd<-.233)continue;
                float dens=smoothstep(-.207,.903,sd)*(classic?2.82:2.12);
                float absorb=1-exp(-stepSize*dens);
                float height=saturate(.53+.533*z/capH);
                float lit=saturate(.545+.23*height+.542*(f-.49)-sd*.207-.117*q.x/r);
                float3 smoke=lerp(float3(.115,.092,.084),float3(.77,.721,.64),lit*lit);
                float ratio=classic?1:.59;
                float glow=.318+.368*curr+.33*ridges+.17*sd+.25*(1-height);
                float heat=glow*ember+(1-capMix)*stemF*.9+1.08*(1-smoothstep(.05,.51,t));
                heat+=ratio*.14*bell(t-1.08,.897);
                float3 flame=lerp(float3(.32,.044,.014),float3(.99,.135,.012),smoothstep(.017,.605,heat));
                flame=lerp(flame,float3(1.16,.603,.028),smoothstep(.55,1.18,heat));
                flame=lerp(flame,float3(1.36,1.18,.708),smoothstep(1.02,1.75,heat));
                flame=lerp(flame,float3(1.67,1.47,1.3),smoothstep(1.63,2.11,heat));
                float hot=smoothstep(classic?.075:.218,classic?.34:.78,heat)*extra.x;
                float3 local=lerp(smoke,flame,saturate(hot))+.18*hot*flame;
                local+=float3(.46,.147,.038)*ember*saturate(1.08-u)*f;
                outColor+=local*absorb*(1-cover);
                cover+=(1-cover)*absorb;
            }
            float edge=saturate((.5-max(abs(i.uv.x-.5),abs(i.uv.y-.5)))*17);
            return float4(outColor/max(.0001,cover),saturate(cover*edge*state.w));
        }

        float hexEdge(float2 p) {
            float2 sc=float2(1,1.73205);
            float2 a=(frac(p/sc+.5)-.5)*sc, b=(frac(p/sc)-.5)*sc;
            float2 v=abs(dot(a,a)<dot(b,b)?a:b);
            return .5-max(v.x,dot(v,float2(.5,.866025)));
        }
        float4 LensPS(Frag i):SV_Target {
            float2 xy=(i.uv-.5)*2.2;
            float t=state.x;
            bool classic=state.y>.5;
            float dist=length(xy);
            float2 dir=xy/max(dist,.001);
            float radius=1;
            float3 rgb;
            float opacity;
            float2 disp;
            if(data.x>1.5) {
                // Shock front or white condensation ring. A tiny local ripple offsets
                // only the previous world color. No UI is sampled.
                float lobe=noise3(float3(xy*8,t*1.48));
                float lo=fb(float3(xy*4,-t*1.04));
                float d=dist-.835+(lo-.5)*.065;
                float stretch=data.x>2.5?.021:.045;
                float fine=bell(d,stretch*.31);
                float band=bell(d+.052,stretch*1.84)*(.55+.57*lobe);
                float trailing=bell(d+.101,.19)*lo;
                float wave=bell(d,.053);
                rgb=extra.rgb*(.55*fine+.73*band+.36*trailing);
                opacity=saturate(fine+.81*band+.5*trailing);
                disp=dir*wave*data.y;
                if(pixel.z>.5) {
                    rgb=bend(i.pos.xy,disp,rgb*.82,1-.62*opacity);
                    opacity=saturate(opacity+wave);
                }else rgb/=max(.42,opacity);
            } else {
                bool iron=data.x>.5;
                float z=sqrt(saturate(1-dist*dist));
                float2 surface=xy/(.57+.43*z);
                float field=fb(float3(surface*3.42+.24*float2(-t,t),1.25*t));
                float frost=noise3(float3(surface*13,-1.83*t));
                float rim=bell(dist-1,.013+(4-state.z)*.002);
                float halo=bell(dist-.977,.070);
                float edge=pow(1-z,2.52);
                float inside=1-smoothstep(.979,1.014,dist);
                float sweep=bell(dot(xy,float2(.24,.948))-.8*sin(t*4.04),.041);
                float latticeMask=0;
                float strands=0;
                if(iron){
                    float cell=hexEdge(surface*data.y+float2(.19,.11)*t);
                    latticeMask=bell(cell,.028+.011*(4-state.z))*(.24+.56*frost);
                    float veins=fil(float3(surface*5.21+field,t*1.11));
                    if(classic)latticeMask=bell(veins-.329,.035)*(.54+.47*frost);
                    strands=data.z*(.44+1.4*frost)+.27*sweep;
                }else{
                    float3 p=float3(surface*3.82,t*.83);
                    p.xy=spin(p.xy,-t*.63+.32*dist);
                    float line0=fb(p+field*.61);
                    strands=(bell(line0-.495,.008)+.31*bell(line0-.495,.052))*(.24+.65*frost);
                    float v=sin(atan2(xy.y,xy.x+.0001)*(classic?12:3)+dist*16-7.8*t+field*3.8);
                    strands+=.092*pow(saturate(v),3)+.219*sweep;
                    latticeMask=.29*bell(frac(z*3.2+field*.71+1.77*t)-.51,.092);
                }
                float body=(.09+.46*edge+.42*field*field+.08*frost)*inside;
                float texturePower=(strands+latticeMask)*inside;
                float emission=(.82*rim+.44*halo+texturePower+.87*body)*data.w;
                rgb=extra.rgb*emission+sparks.rgb*(.61*rim+.25*texturePower+.073*halo);
                opacity=saturate(.67*halo+.97*rim+.63*texturePower+body*1.21);
                disp=dir*extra.w*(.16+edge*.87)*inside+float2(1,-.4)*(field-.5)*data.z*3;
                if(pixel.z>.5 && !iron){
                    opacity=saturate(opacity+.77*inside);
                    rgb=bend(i.pos.xy,disp,rgb,1-.28*emission);
                }else rgb/=max(.46,opacity);
            }
            float edgeFade=saturate((.5-max(abs(i.uv.x-.5),abs(i.uv.y-.5)))*26);
            return float4(rgb,saturate(opacity*edgeFade*state.w));
        }
        """;
    }
}
#endif
