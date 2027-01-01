#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Engine
{
    public enum WeatherEffect { Column, Aurora, Air, Fall, GroundAir, Lens, Glass, Wake, Canopy }

    // Position and radius in viewport pixels. The last three parameters are normalized.
    public readonly record struct LensDrop(float X, float Y, float Radius, float Phase, float Tail, float Alpha);

    public sealed partial class SpriteRenderer
    {
        // 树冠到根部的三段弯曲。相邻条带共用完全一致的端点，不挪动树根、占地或拾取坐标。
        public void DrawCrown(Texture texture, float x, float y, float width, float height,
            float root, float push, float bow, float alpha)
        {
            if (height<=0) return;
            float baseV=Math.Clamp(root/height,.24f,1);
            float u0=0, x0=x+push, y0=y+bow;
            uint c=Alpha(alpha);
            for (int row=1;row<=4;row++)
            {
                float f=row/3f, a=row<3 ? (1-f)*(1-f) : 0;
                float u1=row==4 ? 1 : baseV*f;
                if (u1<=u0) continue;
                float x1=x+push*a, y1=y+height*u1+bow*a;
                DrawList.Quad(texture.Id,new(x0,y0,0,0,u0,c),new(x0+width,y0,0,1,u0,c),
                    new(x1+width,y1,0,1,u1,c),new(x1,y1,0,0,u1,c));
                x0=x1;
                y0=y1;
                u0=u1;
            }
        }

        // 线芯两侧的透明度连续降到零。与实线共用无纹理批次，不逐节切换材质。
        public void ArcLight(float x, float y, float ex, float ey, float radius,
            float red,float green,float blue,float power)
        {
            float dx=ex-x, dy=ey-y;
            float length=MathF.Sqrt(dx*dx+dy*dy);
            if (length<.01f) return;
            float nx=-dy*radius/length, ny=dx*radius/length;
            float overlap=MathF.Min(.35f,radius*.26f/length);
            float ax=x-dx*overlap, ay=y-dy*overlap, bx=ex+dx*overlap, by=ey+dy*overlap;
            uint c=Color(red,green,blue,power), fade=Color(red,green,blue,0);
            DrawList.Quad(0,Point(ax,ay,c),Point(bx,by,c),
                Point(bx+nx,by+ny,fade),Point(ax+nx,ay+ny,fade));
            DrawList.Quad(0,Point(ax-nx,ay-ny,fade),Point(bx-nx,by-ny,fade),
                Point(bx,by,c),Point(ax,ay,c));
        }

        public void DrawLensDrops(Texture frame, ReadOnlySpan<LensDrop> drops, Vector4 settings,
            Vector4 motion, bool acid, float wind)
            => DrawList.DrawLensDrops(frame.Id, drops, settings, motion, acid, wind);

        // 同一张无缝噪声纹理供所有天气共用，使用固定大小的局部画幅。
        public void WeatherQuad(Texture noise, WeatherEffect effect, Vector4 rect, Vector4 settings,
            Vector4 motion, Vector4 shape, Vector4 medium, Vector4 light, Texture? regionMap = null, Vector2 depthTransform=default)
            => DrawList.WeatherQuad(noise.Id, effect, rect, settings, motion, shape, medium, light, regionMap?.Id, depthTransform);
    }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        // A single batch, a single copy of the back buffer, no GPU readback.
        // Each vertex carries the same four extra values so the PS can shade
        // only the small rectangle swept by a drop and its trailing film.
        internal void DrawLensDrops(int id, ReadOnlySpan<LensDrop> drops, Vector4 settings,
            Vector4 motion, bool acid, float wind)
        {
            if (drops.IsEmpty) return;
            Flush();
            var pose = new Pose(default, default, settings, motion, default,
                new Vector4(acid?1:0,0,0,0), new Vector4(wind,0,0,0));
            _cmd.SetGraphicsRoot32BitConstants(1, pose, 0);
            static uint Pack(float x) => (uint)Math.Clamp((int)(x*255+.5f),0,255);
            foreach (ref readonly var drop in drops)
            {
                float r=drop.Radius;
                float low=1.81f, high=-low-8.25f*drop.Tail, side=1.68f;
                float x=drop.X-r*side, t=drop.Y+r*high, b=drop.Y+r*low, right=drop.X+r*side;
                uint v=Pack(r/64) | (Pack(drop.Phase)<<8) | (Pack(drop.Tail)<<16) | (Pack(drop.Alpha)<<24);
                Quad(id,new(x,t,0,-side,high,v),new(right,t,0,side,high,v),
                    new(right,b,0,side,low,v),new(x,b,0,-side,low,v));
            }
            FlushBatches(Pass.DropOptics);
        }

        internal void WeatherQuad(int id, WeatherEffect effect, Vector4 rect, Vector4 settings,
            Vector4 motion, Vector4 shape, Vector4 medium, Vector4 light, int? regionMap, Vector2 depthTransform)
        {
            Flush();
            // t2 is shared with the inland material. Rebind it after other scene passes.
            if (effect is WeatherEffect.Fall or WeatherEffect.GroundAir)
                _cmd.SetGraphicsRootDescriptorTable(5, _images[regionMap ?? id].View);
            else if (effect is WeatherEffect.Column or WeatherEffect.Canopy or WeatherEffect.Lens)
                _cmd.SetGraphicsRootDescriptorTable(5, _windReady ? _windSurface!.View : _images[id].View);
            // A single wind depth texture serves every column. Supply the local
            // affine conversion through two previously unused root constants.
            Matrix4x4 space=default;
            space.M11=depthTransform.X>0?depthTransform.X:1;
            space.M12=depthTransform.Y;
            var pose = new Pose(space, default, settings, motion, shape, medium, light);
            _cmd.SetGraphicsRoot32BitConstants(1, pose, 0);
            float x = rect.X, y = rect.Y, r = x + rect.Z, b = y + rect.W;
            Quad(id, new(x,y,0,0,0,0), new(r,y,0,1,0,0), new(r,b,0,1,1,0), new(x,b,0,0,1,0));
            FlushBatches(effect switch
            {
                WeatherEffect.Column => Pass.WeatherColumn,
                WeatherEffect.Wake => Pass.Wake,
                WeatherEffect.Canopy => Pass.Canopy,
                WeatherEffect.Aurora => Pass.PolarSky,
                WeatherEffect.Fall => Pass.Fall,
                WeatherEffect.GroundAir => Pass.GroundAir,
                WeatherEffect.Lens => Pass.Lens,
                WeatherEffect.Glass => Pass.Glass,
                _ => Pass.Atmosphere
            });
        }

        private const string WeatherProgram = """
        cbuffer Weather : register(b1)
        {
            row_major float4x4 windSpace;
            row_major float4x4 unused1;
            float4 settings; // seconds, intensity, daylight, quality
            float4 motion;
            float4 shape;
            float4 medium;
            float4 light;
        };
        Texture2D noiseLut : register(t0);
        SamplerState wrapLinear : register(s0);
        struct Fragment { float4 pos:SV_POSITION; float4 col:COLOR; float2 uv:TEXCOORD; };
        Texture2D<float2> sceneWind : register(t2);

        // Resolve signed depth only on covered pixels. Filtering across an edge
        // would smear a near surface into the empty sky around a barrel or leaf.
        float2 windStop(float2 pixel) {
            float2 cover=sceneWind.Load(int3(pixel,0));
            return float2(cover.x/max(cover.y,.0001),saturate(cover.y));
        }
        float2 columnStop(float2 pixel) {
            float2 hit=windStop(pixel);
            hit.x=hit.x*windSpace[0][0]+windSpace[0][1];
            return hit;
        }
        // Debris vertices arrive in common scene coordinates already.
        float4 DebrisPS(Fragment i):SV_Target {
            float2 stop=windStop(i.pos.xy);
            float z=(.5-2*i.pos.z)*5;
            float w=saturate(1-dot(i.uv,i.uv));
            return float4(i.col.rgb,w*w*i.col.a*(1-stop.y*smoothstep(-.004,.004,stop.x-z)));
        }
        float4 noiseAt(float2 p) { return noiseLut.SampleLevel(wrapLinear,(p+.5)/256,0); }
        float n2(float2 p) {
            float2 f=frac(p);
            return noiseAt(floor(p)+f*f*(3-2*f)).r;
        }
        float n3(float3 p) {
            float3 cell=floor(p), f=frac(p);
            f=f*f*(3-2*f);
            float2 pair=noiseAt(cell.xy+cell.z*float2(37,17)+f.xy).rg;
            return lerp(pair.x,pair.y,f.z);
        }
        float cloud(float2 q) {
            return n2(q)*.53 + n2(q*2.13+14)*.26 + n2(q*4.43)*.14 + n2(q*9.2+5)*.07;
        }
        float2 spin(float2 p, float angle) {
            float s,c; sincos(angle,s,c);
            return float2(c*p.x-s*p.y,s*p.x+c*p.y);
        }
        float gauss(float x) { return exp2(-x*x); }

        // A small, fixed substep per raster pixel breaks up long ray-march bands.
        // The tiled blue channel is independent of the 3D density field.
        float rayPhase(float2 pixel) {
            float amplitude=settings.w<3 ? .27 : .154;
            return .5+amplitude*(noiseAt(floor(pixel)).b-.5);
        }

        // Altitude, depth and angular motion are in the same basis as the CPU
        // path and debris. Positive depth is towards us, projected half as long.
        float2 axisAt(float h) {
            h=clamp(h,0,1.07);
            return h*(medium.xy+h*(medium.zw+h*light.xy));
        }

        // Use a local cloud bank with an eroded, backlit underside. The ragged
        // inflow continues past the top of the tube, without a circular lid.
        float4 CanopyPS(Fragment i):SV_Target {
            float2 p=float2((i.uv.x-.5)*3.92,1.63-i.uv.y*1.06);
            float t=settings.x, sun=settings.z, seed=shape.w;
            float x=p.x, y=p.y;
            bool sea=shape.x==3;
            float edge=(1-smoothstep(.86,1.96,abs(x)))*(1-smoothstep(1.13,1.63,y))*smoothstep(.57,.86,y);
            if(edge<.002) return 0;
            float wind=.036*sin(t*.41+seed)+motion.x*.059;
            float2 uv=float2((x-wind)*1.6+seed,2.74*y+.061*t);
            float field=n2(uv);
            float billows=n2(uv*2.47+1.86*field-float2(0,t*.137));
            float base=1.08-.16*gauss(x*2.34)+.086*x+.18*(field-.5)+.107*(billows-.5);
            float thickness=smoothstep(-.214,.049,y-base+.108*(n2(uv*5.83+billows*2)-.5));
            if(thickness<.001) return 0;
            float3 rgb=0;
            float transmit=1, visible=0;
            float2 stop=shape.y>0 ? columnStop(i.pos.xy) : 0;
            int count=settings.w>=4 ? 6 : settings.w>=2 ? 4 : 2;
            [loop] for(int j=0;j<count;j++) {
                float z=.61-1.19*(j+.5)/count;
                float2 r=float2(x,z);
                float radius=length(r);
                float2 uvw=spin(r,-.61*motion.z+.94*radius);
                float vertical=y+.175*z-base;
                float3 q=float3(uvw*5.13+float2(seed,1.53),vertical*8.6-.277*t);
                float cloudlet=n3(q);
                float curl=n3(q*2.37+cloudlet*2.13);
                float tendril=n3(q*5.92+1.7*curl);
                float fog=cloudlet*.422+curl*.368+.21*tendril;
                float curtain=0;
                if (settings.w>=3) {
                    // Low ragged cloud is pulled into the throat from one side.
                    float2 turn=spin(r,-.36*motion.z+2.77*radius+.66*(cloudlet-.5));
                    float baseFold=n3(float3(19*turn.x+1.81*curl,turn.y*6.15+shape.w,
                        vertical*13.9-.36*t+1.77*tendril));
                    curtain=light.w*gauss((radius-.44)*2.82)*(baseFold-.43);
                    fog+=.26*curtain;
                }
                if(settings.w>=3) fog+=.194*(n3(q*15.72+tendril*2)-.5);
                float cap=smoothstep(-.19,.11,vertical+(fog-.49)*.55+.085*curtain);
                float thick=smoothstep(.18,.69,fog+.23*vertical)*cap;
                float shadow=n3(q+float3(-.57,.13,.73));
                float phase=saturate(.33+1.21*(cloudlet-shadow)+.76*vertical-.14*x+.82*(curl-.5)+.54*(tendril-.5));
                float3 shade=lerp(float3(.088,.111,.131),float3(.744,.751,.771),saturate(phase+.36*curtain));
                shade*=.38+.62*sun;
                if(sea) shade=shade*float3(1,1.086,1.16)+.123*sun;
                float a=1-exp2(-thick*6.21/count);
                float open=1-stop.y*saturate((stop.x-light.y-z)*count/1.19+.5);
                rgb+=transmit*a*shade*open;
                visible+=transmit*a*open;
                transmit*=1-a;
            }
            float opacity=visible;
            float bulk=1-smoothstep(.28,1.48,abs(x)+.56*(field-.45));
            float alpha=edge*settings.y*thickness*(.29+.71*bulk)*(sea?.74:.92);
            return float4(rgb/max(.0001,opacity),alpha*opacity);
        }

        // Clip the actual length of each stratum at the first visible surface.
        // Keep the sampling lattice fixed on both sides of the silhouette.
        // Coverage blends the complete ray and the truncated ray for thin edges.
        float rayCoverage(float2 stop, float nearZ, float ds) {
            return 1-stop.y*saturate((stop.x-nearZ)/ds+1);
        }

        // The droplets have a ballistic envelope. Lifted debris rolls up in lobes.
        float4 contactCloud(float2 uv,float2 pixel) {
            float x=(uv.x-.5)*1.1, y=.48-uv.y*.75;
            float t=settings.x, kind=shape.x, sun=settings.z;
            bool sea=kind==3, dust=kind==1, fire=kind==2;
            float radius=sea?.442:dust?.328:fire?.245:.452;
            if(abs(x)>=radius || y>.445) return 0;
            float zn=min(radius,2*(.389-y)), zf=max(-radius,-2*y);
            if (zn<=zf) return 0;
            int count=min(21,5+(int)(shape.y*.5));
            float stepZ=(zn-zf)/count;
            float trans=1;
            float3 rgb=0;
            float phase=rayPhase(pixel);
            float2 stop=motion.w>1.5 ? columnStop(pixel) : 0;
            float alpha=0;
            [loop] for(int j=0;j<count;j++) {
                float coverage=rayCoverage(stop,zn-j*stepZ,stepZ);
                if (coverage<=0) break;
                float z=zn-(j+phase)*stepZ;
                float h=y+.5*z;
                float2 p=float2(x,z)-axisAt(h)*lerp(.14,1,smoothstep(.0,.182,h));
                float d=length(p);
                if (d>=radius || h>=.385) continue;
                float2 curl=spin(p,-4.62*motion.z+d*6.8+3.3*h);
                float away=saturate(d/radius);
                float boundary=(1-smoothstep(.49,.999,away))*(1-smoothstep(.25,.385,h));
                if (boundary<.001) continue;
                float3 q=float3(curl*12.6+float2(shape.w,11),h*14-t*(fire?5.57:1.93));
                if(sea) {
                    float2 spray=spin(p,-1.1*motion.z+5*h);
                    q.xy+=1.178*(n2(spray*13.34+float2(0,-.43*t))-.5);
                    q.z-=2.06*t;
                }
                float a=n3(q), b=n3(q*2.43+2.08*a), c=n3(q*5.84+2.31*b);
                float rough=.51*a+.33*b+.16*c;
                if(settings.w>=3) rough+=.104*(n3(q*12.31+2*c)-.5);
                float grain=1.47*(rough-.5);
                float source=gauss(d*6.3)*gauss(h*7.24);
                float lit=saturate(.46+1.12*(a-n3(q+float3(-.44,.08,.63)))-x+.49*h+1.2*grain);
                // A tightening inlet breaks into shredded sheets at the edge.
                // Shear is spatial, so the spiral never winds up as a storm ages.
                float material=light.w;
                float2 radial=p/max(.007,d);
                float2 intake=spin(radial,-motion.z*(sea?2.57:fire?5.63:3.81)+9.1*d+4.6*h+1.33*grain);
                float inlet=saturate(.5+.24*intake.x+.13*intake.y+.72*(a-.5)+.79*(b-.5));
                float ridge=b;
                if(settings.w>=3) {
                    float3 stretch=float3(d*38,h*33-t*(fire?10.9:3.43),intake.y*1.76+shape.w);
                    ridge=n3(stretch+float3(2.8*grain,1.83*grain,intake.x));
                    if(settings.w>=4) ridge+=.32*(n3(stretch*2.67+3.2*c)-.5);
                    if(settings.w>=5) ridge+=.17*(n3(stretch*5.91+2.6*b)-.5);
                }
                float wisp=smoothstep(.27,.78,ridge+.46*grain);
                float slope=dot(radial,motion.xy);
                float billow=lerp(.5,saturate(inlet+.42*(ridge-.5)),material);
                float torn=lerp(.5,wisp,material);
                float density=0;
                float3 col;
                if(sea) {
                    // Spray carries up into a thin hooked lip. The broken curtain
                    // has open water between the wave crests and the main rope.
                    float height=.026+.117*billow+.066*grain+.025*slope;
                    float sprayR=.117+.55*h+.026*grain-.023*slope;
                    float sheet=gauss((d-sprayR)*29)*gauss((h-.62*height)*12);
                    float lace=gauss((d-.193-.052*grain-.038*billow)*20)*gauss((h-height)*31);
                    float trough=gauss((d-.127)*12)*gauss((h-.023)*15);
                    float plume=gauss((d-.042-.41*h+.06*grain)*28)*gauss((h-.112)*9);
                    float spray=smoothstep(.27,.72,rough+.36*(billow-.5));
                    density=(sheet*(11+21*torn)+lace*(8+28*torn)+5.4*trough)*spray
                          +plume*(3.8+7*billow)+1.11*source;
                    float lightness=saturate(.12+.75*lit+.27*torn+.22*lace-.11*sheet);
                    col=lerp(float3(.196,.354,.43),float3(.956,.994,1),lightness);
                    col+=float3(.11,.11,.09)*torn*lace;
                }
                else if(fire) {
                    // Low tongues pull away in the intake before joining the plume.
                    float skin=gauss((d-.086-.04*billow+.127*h+.073*grain)*27);
                    float heat=saturate(.84+grain*1.77-.58*away-6.83*h+
                        .45*(billow-.5)+.19*(torn-.5));
                    float tongue=skin*gauss(h*10.9)*smoothstep(.38,.72,billow)*(.47+torn);
                    density=(source*7.4+33*heat)*smoothstep(.26,.76,rough)+20*tongue;
                    float front=heat+.22*tongue;
                    col=lerp(float3(.152,.061,.042),float3(1.13,.188,.012),smoothstep(.062,.48,front));
                    col+=float3(.22,.72,.226)*smoothstep(.49,.95,front);
                    col+=float3(.17,.221,.182)*torn*tongue;
                }
                else {
                    // Blobs of soil race in from separate patches of the ground.
                    // Keep gaps through the front wall instead of a uniform shell.
                    float reach=dust?.107:.14;
                    float strand=gauss((d-reach-.32*h+.23*grain+.03*slope)*(dust?13.2:9.1));
                    float top=(dust?.054:.069)+.157*(billow-.5)+.21*grain;
                    float loft=gauss((h-top)*(dust?13.6:10.61));
                    float wall=strand*loft;
                    float band=gauss((d-reach*.54-.49*h+.037*(a-.5)+grain*.115)*(dust?36:26));
                    float sweep=gauss((h-.015-.034*billow)*27)*gauss((d-reach*1.7)*9.65);
                    float soil=smoothstep(.19,.72,rough+.21*(billow-.5));
                    float base=1-smoothstep(.073,.238,h);
                    float detail=.53*billow+.47*torn;
                    float filaments=band*gauss((h-.131)*8.84)*torn*billow;
                    density=(wall*(4.32+11.24*detail)+source*2.6+sweep*7.21*detail)*soil
                          +filaments*(dust?14:11)+base*strand*.81;
                    // Narrow roll-ups on the inflow edge, each fed from a
                    // different patch of ground. They interrupt the broad skirt.
                    float banded=smoothstep(.37,.71,.55*b+.45*inlet);
                    float jets=gauss((d-.19-.064*grain-.053*intake.y)*25)*
                        gauss((h-.069-.053*intake.x)*17.36)*banded;
                    density*=dust?1.03:lerp(.99,.56,smoothstep(.103,.263,d));
                    density+=material*jets*(2.6+6.2*torn);
                    lit=saturate(lit*.88+.17*torn+.07*band-.064*wall);
                    col=dust ? lerp(float3(.438,.224,.088),float3(.966,.745,.449),lit) :
                        lerp(float3(.159,.131,.106),float3(.758,.676,.557),lit);
                    col*=.84+.22*detail+.125*filaments;
                }
                float opacity=1-exp2(-density*light.z*boundary*stepZ);
                float visible=trans*opacity*coverage;
                alpha+=visible;
                rgb+=visible*col;
                trans*=1-opacity;
                if(trans<.02) break;
            }
            float exposure=fire?1:.61+.39*sun;
            return float4(exposure*rgb/max(.0001,alpha),alpha*settings.y);
        }


        float funnelRadius(float h, float kind) {
            float h2=h*h, dome=h2*h2;
            if(kind==3) return .019+.016*h+.174*dome*h2;
            if(kind==1) return .039+.05*h+.099*h2;
            if(kind==2) return .053+.034*gauss(h*11)+.169*h2*h;
            return .052+.086*h+.207*dome;
        }

        // Solve for the displaced centre line, then clip a local ray to the
        // ground and top. A thin rope keeps its samples even at low quality.
        float4 ColumnPS(Fragment i):SV_Target {
            [branch] if(((int)motion.w&1)!=0) return contactCloud(i.uv,i.pos.xy);
            float x=(i.uv.x-.5)*1.84, y=1.46-i.uv.y*1.66;
            float t=settings.x, sun=settings.z, seed=shape.w, kind=shape.x;
            bool dust=kind==1, fire=kind==2, sea=kind==3;
            bool storm=kind==0 || sea;
            float2 axis=axisAt(y);
            axis=axisAt(y+.5*axis.y);
            float u=saturate(y+.5*axis.y);
            float width=funnelRadius(u,kind);
            float span=(storm ? 2.48 : 2.64)*width+.032;
            if(abs(x-axis.x)>span || y<-.5*(axis.y+span)) return 0;
            // The chord shortens off axis. In the roof, increase the concentration
            // of strata towards the viewer where the funnel flares into cloud.
            float dx=(x-axis.x)/span;
            float chord=span*sqrt(saturate(1-.77*dx*dx));
            float zn=min(axis.y+chord,2*(1.23-y)), zf=max(axis.y-chord,-2*y);
            if(zn<=zf) return 0;
            int count=(int)shape.y;
            float stepZ=(zn-zf)/count;
            float drift=t*(sea?.136:fire?.417:dust?.183:.139);
            float angle=6.2831853*motion.z;
            float phase=rayPhase(i.pos.xy);
            float wide=storm?smoothstep(.38,.91,u):.0;
            float warpRay=n2(float2(x,y)*28+seed);
            float jitter=n2(float2(x,y)*68+warpRay*1.31);
            float2 stop=motion.w>1.5 ? columnStop(i.pos.xy) : 0;
            float alpha=0;
            phase+=wide*(.39*(warpRay-.5)+.54*(jitter-.5));
            float trans=1;
            float3 rgb=0;
            [loop] for(int j=0;j<count;j++) {
                float sampleU=(j+phase)/count;
                float bend=.32*wide;
                float z=lerp(zn,zf,sampleU*(1-bend+bend*sampleU));
                float ds=stepZ*(1-bend+2*bend*sampleU);
                float start=j/(float)count;
                float end=(j+1)/(float)count;
                float nearZ=lerp(zn,zf,start*(1-bend+bend*start));
                float coverage=rayCoverage(stop,nearZ,stepZ*(1-bend+bend*(start+end)));
                if (coverage<=0) break;
                float h=y+.5*z;
                float2 p=float2(x,z)-axisAt(h);
                float radius=funnelRadius(min(1,h),kind);
                float d=length(p), unit=d/radius;
                if(unit>2.68) continue;
                float twist=(fire?11.2:dust?6.24:sea?4.11:5.82)*h;
                float2 radial=spin(p/radius,-angle+twist+.61*unit);
                // Two scales of helical advection. Time is only a translation
                // or rotation. Shear does not accumulate over the lifetime.
                float3 q=float3(radial*1.43+float2(seed,13), (h-drift)*(fire?5.49:6.31));
                // Eddies remain metres across as the main tube broadens. This
                // avoids stretching a handful of noise cells over the roof.
                float2 whirl=spin(p,-.61*angle+3.24*h+2.76*d);
                float3 flow=float3(whirl*(storm?13.81:27.3),(h-drift)*10.72);
                float chop=n3(flow+seed);
                float shred=n3(flow*2.85+chop*1.91);
                float detail=chop*.57+shred*.43-.5;
                if(settings.w>=3) detail+=.224*(n3(flow*6.42+shred+1.35*chop)-.5);
                q+=float3(.95,-.72,.31)*detail;
                float roll=n3(q);
                float3 inner=q*2.37+float3(1.7*roll,.16*t,roll*2.08);
                float billow=n3(inner);
                float fringe=n3(q*5.53+1.53*billow+.71*roll);
                float noise=.52*roll+.32*billow+.16*fringe;
                if(settings.w>=3) noise+=.102*(n3(q*11.74+2*fringe)-.5);
                if(settings.w>=5) noise+=.065*(n3(q*20.32+billow)-.5);
                float v=(noise-.5)*(fire?1.14:1.03)+(fire?.66:.49)*detail;
                float warp=unit-(fire?1.27:dust?1.28:sea?.94:1.17)*v;
                float fil=gauss((warp-1.21)*2.66);
                float edge=1-smoothstep(1.61,2.54,unit);
                float under=1-smoothstep(storm?.873:.704,storm?1.126:1.061,h-.19*v);
                // Stretch turbulent cells along a rising helix. The doubled
                // angle leaves two unequal, broken strands, free of an atan seam.
                float signedTwist=motion.z<0 ? -1:1;
                float2 sideFlow=spin(p/max(d,radius*.09),-.71*angle+signedTwist*
                    (h*(fire?12.87:sea?6.8:dust?9.23:6.49)+unit*.74+.98*detail));
                float2 fold=float2(sideFlow.x*sideFlow.x-sideFlow.y*sideFlow.y,2*sideFlow.x*sideFlow.y);
                float ribbon=fold.y+.46*sideFlow.x+.54*v+.25*detail;
                float sheet=gauss((ribbon-.25)*2.67)*gauss((warp-1.2)*2.13);
                float fine=fringe;
                if(settings.w>=3) {
                    float3 fray=float3((unit+v*.57)*5.1,fold.x*2.86+seed,(h-drift)*4.86);
                    fine=n3(fray+float3(roll,billow,1.16*chop));
                    if(settings.w>=4) fine+=.32*(n3(fray*2.39+2.12*detail+shred)-.5);
                    if(settings.w>=5) fine+=.26*(n3(fray*4.51+1.43*fringe)-.5);
                }
                float threads=smoothstep(.23,.68,fine+detail*.56);
                float fiber=sheet*threads;
                float tendril=gauss((unit-1.5+.22*ribbon-.54*v)*5.19)*smoothstep(.31,.74,fine+.32*v);
                float extra=light.w;
                float3 col;
                float optical=0;
                if(fire) {
                    // Bright intermittent tongues disappear into incandescent
                    // soot and expand into optically thick smoke above them.
                    float wick=n3(float3(radial*1.46+roll*1.61,(h-drift)*8.91+seed));
                    // The brightest reacting sheet winds around the core and
                    // periodically tears away into a second, cooler tongue.
                    float2 tongue=spin(p/radius,-.842*angle+13*h+.39*sin(9*h+.98*t));
                    float lobe=gauss((length(tongue-float2(.789,.073))-.086)*2.18);
                    float shed=gauss(length(tongue+float2(1.07,.27))*2.41)*smoothstep(.281,.675,wick);
                    float bias=length(radial-float2(.295,.064))-unit;
                    float flare=.15*gauss(h*6.11)+.57*lobe+.079*sin(3.32*t+seed+6*h);
                    float heat=.992-.765*unit-h*1.54+1.07*v+.65*(wick-.5)+flare+.835*shed-.507*bias;
                    float reaction=extra*(.19*fiber+.096*tendril+.19*(threads-.57)*gauss((unit-.89)*1.64));
                    heat+=reaction;
                    float flame=smoothstep(-.087,.28,heat);
                    float peel=.64*extra*sheet*smoothstep(.13,.65,noise+.44*detail)*
                            gauss((h-.31)*3.47)*(.23+threads);
                    flame+=.84*peel;
                    float smoke=smoothstep(.181,.512,h-.26*v)*smoothstep(.2,.62,noise+.38*detail)*
                                (1-smoothstep(.14,1.67,warp));
                    smoke*=1+extra*(.195+.32*(fine-.5));
                    smoke+=extra*.37*gauss((h-.656)*3.82)*(tendril+fiber);
                    float3 ash=lerp(float3(.027,.034,.042),float3(.324,.296,.274),
                        saturate(.53+1.76*v-.32*radial.x+.4*detail));
                    float3 hot=lerp(float3(.55,.045,.012),float3(1.22,.296,.027),smoothstep(-.12,.228,heat));
                    hot=lerp(hot,float3(1.42,.94,.27),smoothstep(.143,.552,heat));
                    // Let the orange reaction front fold over the white core.
                    hot+=float3(.17,.27,.52)*smoothstep(.62,.98,heat);
                    hot=lerp(hot,float3(1.39,.423,.039)+float3(.15,.42,.104)*threads,
                        saturate(peel*1.44));
                    hot*=1-.19*smoothstep(.74,1.73,unit);
                    ash+=float3(.36,.084,.012)*gauss((h-.541)*5.04)*threads;
                    float glow=gauss((unit-.66)*1.3)*gauss((h-.161)*3.61);
                    optical=flame*1.72+smoke*2.53+.175*glow;
                    col=(hot*flame*2.04+ash*smoke*2.53+float3(1.33,.312,.034)*glow*.175)/max(.0001,optical);
                    col+=float3(.39,.089,.014)*gauss((h-.4)*5.4)*smoke;
                    // Preserve a white-hot seam on individual folds, with
                    // darker holes between them. Smoke retains its own hue.
                    float incandescent=smoothstep(.26,.82,heat)*gauss((h-.178)*4.2);
                    col+=extra*float3(.078,.195,.212)*incandescent*(.46+.81*threads);
                    col=col/(1+.135*max(0,col-.79));
                }
                else {
                    // Local optical depth towards the light and the sunward
                    // gradient of the rotating field give each fold a dark face.
                    float2 key=spin(float2(-.49,.157),-angle+twist+.61*unit);
                    float neighbor=n3(q+float3(key,.32));
                    float side=saturate(.52-.51*p.x/radius+.16*p.y/radius);
                    float rim=gauss((warp-1.06)*2.8);
                    float lightDepth=n3(flow+seed+float3(key,.38));
                    float cavities=(.64*(chop-lightDepth)+.52*(billow-.5)+.41*detail);
                    float sunward=saturate(-.063+.776*side+.289*rim+.93*(roll-neighbor)+.21*v+cavities);
                    float wrap=smoothstep(.39,.714,.5+v)*fil;
                    float2 shear=spin(p/radius,-.68*angle+7.2*h+detail);
                    float wisp=gauss(length(shear-float2(1.21,.17))*2.62)*smoothstep(.27,.68,noise+.26*detail);
                    float core=(1-smoothstep(.35,1.19,warp))*(.61+.39*smoothstep(.08,.56,.5+v));
                    if(dust) {
                        float innerWall=gauss((warp-.69)*3.27);
                        float holes=smoothstep(.18,.68,noise+.068*radial.y);
                        // Fine suspended sand separates from the fast, hollow tube.
                        float scud=gauss((warp-1.37)*3.64)*(.36+.64*sideFlow.x)*threads;
                        optical=(.37*core+1.32*innerWall+.82*wrap+.63*wisp)*holes;
                        optical+=extra*(.83*fiber+.58*tendril+.49*scud)*(1-.4*h);
                        optical*=max(.2,1+extra*(.67*(threads-.48)+.21*sideFlow.y));
                        optical*=1-.63*smoothstep(.23,.94,h);
                        float glow=saturate(sunward+.17*extra*threads-.11*innerWall);
                        col=lerp(float3(.413,.243,.137),float3(1.031,.842,.547),glow);
                        col=lerp(col,col*float3(1.06,.894,.793),.57*gauss(h*4.1));
                    }
                    else {
                        float join=smoothstep(.61,1,h);
                        float moisture=.83+.4*noise+.12*radial.y;
                        float reach=smoothstep(-.088,.112,h-(1-shape.z)*.94+.109*v);
                        optical=(core*(sea?1.92:2.53)*moisture+wrap*(.604+join*1.05)+.48*wisp)*reach;
                        float dirt=(1-smoothstep(.061,.34,h+.16*v));
                        float3 dark=sea?float3(.267,.386,.465):float3(.079,.097,.119);
                        float3 bright=sea?float3(.97,1,1):float3(.716,.741,.75);
                        col=lerp(dark,bright,sunward);
                        if(!sea) col=lerp(col,lerp(float3(.16,.123,.086),float3(.72,.597,.489),sunward),dirt);
                        float peel=extra*reach*(.71*fiber+.55*tendril)*(.57+.65*rim+.43*join);
                        if(sea) {
                            // Thin sunlit filaments spin up through a translucent
                            // collar of spray. Keep the waterline hollow.
                            float spray=gauss((unit-1.54+.28*v)*2.47)*gauss((h-.186)*5.71);
                            optical+=1.41*peel+extra*spray*threads*reach*.97;
                            optical*=1+extra*(.21*(threads-.53)-.21*gauss(h*6.2));
                            col=lerp(col,float3(.639,.799,.835),.19*gauss(h*4.2));
                            col+=float3(.155,.201,.219)*peel;
                        } else {
                            // Cool condensation joins warm inflow. Torn outer
                            // filaments cast a short self-shadow into the folds.
                            float shroud=gauss((warp-1.57)*2.31)*gauss((h-.241)*3.7)*reach;
                            optical+=peel+extra*.56*shroud*threads;
                            optical*=max(.4,1+extra*(.25*(threads-.5)-.069*rim));
                            float curl=extra*(.18*(fine-.5)+.14*sheet-.103*(1-threads));
                            col*=1+curl;
                            col+=float3(.128,.143,.141)*peel*(1-dirt*.48);
                        }
                        col*=1-.189*join;
                    }
                    col*=float3(.39,.438,.517)+float3(.61,.562,.483)*sun;
                }
                float density=max(0,optical)*edge*under;
                float opacity=1-exp2(-density*ds/radius);
                float visible=trans*opacity*coverage;
                alpha+=visible;
                rgb+=visible*col;
                trans*=1-opacity;
                if(trans<.012) break;
            }
            float fade=(1-smoothstep(.69,.92,abs(x)))*(1-smoothstep(1.13,1.46,y));
            fade*=1-smoothstep(span*.78,span,abs(x-axis.x));
            return float4(rgb/max(.0001,alpha),settings.y*fade*alpha);
        }

        // A folded luminous sheet seen along a shallow oblique path. Multiple intersections
        // give bright folds without evenly spaced stripes. The green underside is sharper
        // than the diffuse red tops. u and v span the sky region only.
        float4 PolarPS(Fragment i):SV_Target {
            float t=settings.x*.26;
            float2 uv=i.uv;
            float night=1-settings.z, power=settings.y;
            float x=(uv.x-.5)*motion.x;
            float v=uv.y;
            float d=n2(float2(uv.x*3.67+t*.14,t*.15));
            float edge=1-smoothstep(.35,.996,v);
            float3 emission=0;
            float stream=x+.052*sin(6*x+t*.47)+.021*sin(16*x-.62*t+d*1.4);
            float main=.498+.148*sin(4.17*stream+t*.54)
                +.077*sin(10.7*stream-t*.59+d*1.8)+.073*(d-.5);
            
            int count=(int)shape.x;
            [loop] for(int k=0; k<count; k++) {
                float z=(k+.5)/count;
                float p=x+.55*(z-.5)+.035*v*(x-.2);
                float wave=sin(p*5.87-t*.54+z*2);
                float bend=sin(p*9.32+3*z+t*.29+wave*1.34);
                float rz=z-.49-.20*wave-.085*bend;
                float ray=d+.15*wave+.125*bend;
                float hem=main+.25*rz+.052*sin(13.5*p+t+2.1*z)+.012*ray;
                float path=p*1.4+.38*wave+.17*bend+.12*t;
                // Small, irregular filaments ride the moving fold instead of flickering.
                float fil=n2(float2(path*49+t*.41,z*4));
                float filament=(.67+.65*fil);
                if(settings.w>=3) filament*=.74+.5*n2(float2(177*path+t,z*2));
                float activity=(.32+.84*n2(float2(6*path,t*.69+z)))*filament;
                float w=gauss(rz*11.2)*activity;
                float altitude=hem-v;
                float tail=smoothstep(-.023,.018,altitude);
                float filamentLine=gauss((altitude-.011)*36);
                float body=tail*exp(-max(altitude,0)*7.9);
                float red=gauss((altitude-.226)*5.8)*tail;
                float curtain=gauss((altitude-.076)*5.25)*tail;
                float3 color=float3(.076,.93,.29)*body+float3(.19,.89,.43)*filamentLine*.52
                    +float3(.242,.028,.194)*red+float3(.012,.206,.125)*curtain;
                color+=float3(.38,.066,.235)*gauss((altitude+.009)*72)*smoothstep(.44,.85,fil);
                emission+=color*w;

            }
            float s=x-(.036*x+.026)*v+.031*sin(5*x+.46*t);
            float ribbons=n2(float2(29*s+t*.52,t*.44));
            float rays=n2(float2(178*s+t,t*.8+1.84*ribbons));
            float glint=n2(float2(507*s+2*t,t*.61+3*rays));
            emission*=(.53+.42*ribbons+.38*rays+.14*glint)*7.33/count;
            // Fine bright rim near the point where the sheet doubles back.
            float fold=main+.043*sin(12.38*stream+1.17*t)+.032*(ribbons-.5);
            float low=gauss((v-fold)*43)*smoothstep(.23,.67,d);
            emission+=float3(.129,.66,.281)*low*(.4+rays);
            float back=.273-.126*sin(4.7*stream+t*.42)+.044*sin(12*x+1.35*d-t*.31);
            float haze=gauss((v-back+.077)*8.17)*(.29+d*.74);
            emission+=float3(.039,.178,.176)*haze;
            emission+=float3(.061,.422,.188)*gauss((v-back)*35)*smoothstep(.23,.81,d);
            emission+=float3(.15,.046,.236)*gauss((v-back+.145)*8.1)*ribbons;
            float3 sky=lerp(float3(.014,.028,.077),float3(.033,.116,.16),v);
            float2 starPos=uv*motion.yz/13;
            float2 starId=floor(starPos);
            float4 stars=noiseAt(starId);
            float star=length(frac(starPos)-(.14+.72*stars.ba));
            sky+=float3(.72,.82,1)*smoothstep(.936,1,stars.g)*gauss(star*16)*night*(1-v);
            sky+=float3(.045,.062,.063)*cloud(float2(x,v)*4+motion.w*.005);
            float3 aurora=1-exp(-emission*1.45);
            float brightness=.85+.15*sin(.7*t+1.8*x);
            float a=(.66+.22*night)*edge*power;
            return float4(sky+aurora*brightness,a*(.64+.36*night));
        }

        // Advect several populations in map space. Jittering the start of every
        // column avoids aligning the flakes or periodically emptying the upwind edge.
        // Keep the particles that can hit a surface in the existing simulation.
        float fallingLayer(float2 world, float2 cellSize, float depth, float lod, float randomSeed) {
            float2 cellPos=(world-shape.xy*depth)/cellSize;
            float column=floor(cellPos.x);
            cellPos.y+=noiseAt(float2(column,randomSeed)).a;
            float4 rand=noiseAt(floor(cellPos)+randomSeed);
            float2 offset=frac(cellPos)-(.5+(rand.xy-.5)*float2(.54,.50));
            float distanceToEye=motion.z;
            bool snow=motion.w==1, hail=motion.w==2;
            float level=shape.z;
            float select=shape.w*(snow ? .23+.241*level : .326+.204*level);
            float keep=smoothstep(rand.a-.084,rand.a+.084,select);
            float2 d=offset*cellSize;
            float size=(.70+.61*rand.b)*lod;
            float alpha;
            if(snow) {
                float sway=settings.x*(.88+rand.g)+rand.r*63;
                d.x+=sin(sway)*cellSize.x*.091;
                d.y+=cos(sway*1.3)*cellSize.y*.057;
                float blur=.86+.84*size+.34*level;
                // Motion blur belongs to a single flake. It disappears as gravity and
                // an updraft cancel, including the exact zero-velocity crossing.
                float speed2=dot(light.xy,light.xy);
                float lines=light.z*smoothstep(1024,18900,speed2);
                float2 axis=speed2>1 ? light.xy*rsqrt(max(1,speed2)) : float2(0,1);
                float2 m=float2(dot(axis,d),dot(float2(axis.y,-axis.x),d));
                m.x*=1/(1+lines*size);
                float radius=dot(m,m)/max(.42,blur*blur);
                alpha=(exp2(-radius*2.81)+.18*exp2(-radius*.58))*(.39+.29*rand.b);
                alpha*=.88+.12*cos(2*sway);
            }
            else {
                d.x-=d.y*medium.w;
                float radius=(hail ? 1.38 : .38+.039*level)*size;
                float width=max(radius,distanceToEye*.61);
                float len=(hail ? 2.4 : 4.2+1.75*level)*(.58+.54*rand.b)*lod;
                float lengthwise=d.y/len;
                float shaft=gauss(d.x/width);
                float profile=gauss((lengthwise+.08)*1.46)*(1+.29*lengthwise);
                alpha=profile*shaft*min(radius/width+.08,1)*(.23+.16*rand.b);
                if(hail) alpha+=gauss((d.y-.55*len)/width)*shaft*.65;
                else alpha+=.054*gauss(d.x/(width*2.37))*gauss(lengthwise*1.76);
            }
            return alpha*keep;
        }
        float4 FallPS(Fragment i):SV_Target {
            float2 world=(i.pos.xy-motion.xy)*motion.z;
            // Fall uses t2 for the static grid (level, climate + 1). Unmapped cells
            // and out-of-bounds loads read zero. Flat single-climate maps skip it.
            if(settings.z>0) {
                float2 tile=world.y/30+float2(1,-1)*(world.x-30)/60;
                float2 info=sceneWind.Load(int3(floor(tile),0));
                if(info.x>0)info=sceneWind.Load(int3(floor(tile+round(info.x*255)*.5),0));
                if(abs(info.y*255-settings.z)>.25)discard;
            }
            float z=1/motion.z;
            float nearView=smoothstep(.82,2.37,z);
            float2 grid=motion.w==0 ? float2(34,63) : float2(39,43);
            float a=fallingLayer(world,grid,.71,.87,27);
            if(settings.w>=2) a+=fallingLayer(world,grid*1.37,1.05,1.18,109);
            if(settings.w>=3) a+=fallingLayer(world,grid*.82,.54,.64,137)*(.61+.29*nearView);
            if(settings.w>=4 && nearView>.001)
                a+=fallingLayer(world,grid*.69,.39,.53,179)*nearView*.76;
            float2 front=(world-shape.xy*.037)*float2(.0041,.0022);
            float showers=n2(front+light.w);
            float mask=lerp(.63,1.28,showers);
            return float4(medium.rgb,saturate(a*mask*settings.y));
        }


        // Local relief: height, water, playable cell, fixed noise. Screen-space
        // projections recover the same terrain sample after panning and zooming.
        float reliefNoise(float2 p) {
            float2 f=frac(p);
            return noiseLut.SampleLevel(wrapLinear,(floor(p)+f*f*(3-2*f)+.5)*medium.xy,0).a;
        }
        // Footprint is evaluated in the ground plane, before sprites and fog.
        // Water and land share the advection but have disjoint coverage.
        float4 WakePS(Fragment i):SV_Target {
            float2 p=(i.uv-.5)*1.82;
            float2 world=(i.pos.xy-motion.xy)*motion.z;
            float2 cell=world.y/30+float2(1,-1)*(world.x-30)/60;
            cell+=127.5*noiseLut.SampleLevel(wrapLinear,cell*medium.xy,0).r;
            float4 terrain=noiseLut.SampleLevel(wrapLinear,cell*medium.xy,0);
            if(terrain.b<.02 || any(cell<0) || any(cell>=medium.zw)) return 0;
            float sea=smoothstep(.28,.73,terrain.g), t=settings.x, sun=settings.z;
            float r=length(p), k=shape.x, turn=shape.y, power=settings.y;
            if(r>.9) return 0;
            float2 q=spin(p,5.46*r-2.34*turn);
            float gust=reliefNoise(q*8+float2(shape.w,-t*.43));
            float grit=reliefNoise(q*25+2.12*gust);
            float fine=reliefNoise(q*62+3.2*grit);
            float billow=.49*gust+.3*grit+.21*fine;
            float fade=power*terrain.b*(1-smoothstep(.57,.9,r));
            float3 color=float3(.028,.037,.055);
            float shadow=gauss(length(p-.12*light.xy)*2.54);
            if(k==3) {
                // The darker dimple and its foaming rim stretch into a broken
                // wake behind a moving spout. Wind wrinkles the reflection.
                float rip=reliefNoise((p+float2(.02*t,-.084*t))*float2(65,224));
                float edge=.097+.048*gust+.053*grit;
                float3 spray=float3(.84,.947,1)*(.44+.56*sun);
                // Keep the wave train in water coordinates, letting young
                // crests outrun the inward flow and break independently.
                float2 normal=p/max(.001,r);
                float2 wave=p-.018*t*float2(.68,-.91)-.036*normal*sin(t*2.39-r*12.6);
                float flow=reliefNoise(wave*27.41+1.67*gust);
                float shelf=gauss((r-edge+.032*fine)*19.3);
                float shear=gauss((r-edge-.079+.063*gust)*9.2);
                float lace=reliefNoise(113*wave+3.31*fine+float2(.47*t,0));
                float foam=saturate(shelf*(.27+grit)+shear*(.44*gust+.19)*smoothstep(.31,.7,fine));
                float2 past=p+.31*light.zw;
                float wake=gauss(length(past)*4.31)*smoothstep(.48,.77,billow);
                float radii=frac((r-.054*flow)*11.51-t*.83+grit*.14);
                float crest=gauss((radii-.5)*7.21);
                float ring=crest*gauss((r-.257)*6.32)*smoothstep(.36,.74,.5*billow+.5*flow);
                float spark=smoothstep(.43,.736,.27*fine+.33*lace+.17*rip+.23*flow);
                float2 rippling=spin(p,-turn*1.7+4.26*r+.73*grit);
                float strands=reliefNoise(rippling*float2(37,89)+2.31*flow);
                float feather=gauss((r-.238+.041*(billow-.5))*22.2)*smoothstep(.48,.8,.58*strands+.42*lace);
                float milk=saturate((foam+.63*wake+ring*.52)*(.16+1.34*spark)+motion.w*feather*.51);
                milk*=.79+.21*grit;
                float streak=gauss((p.x+.072*(rip-.5))*12)*smoothstep(.02,.36,p.y);
                float glint=streak*smoothstep(.45,.83,rip)*.4;
                float under=.51*gauss(r*5.1)+.216*shadow+motion.w*.21*gauss(r*13.8);
                color=lerp(float3(.018,.079,.092),spray,saturate(1.6*milk+glint));
                return float4(color,fade*sea*saturate(under+milk*.82+glint));
            }
            if(k==2) {
                float w=gauss(length(p+.03*light.xy)*3.87);
                float scorch=smoothstep(.35,.83,billow)*gauss(r*5.8);
                float radiant=w*(.68+.24*gust+.15*sin(9.7*t+2.3*fine));
                float glitter=reliefNoise(p*float2(48,145)+float2(0,t*3.15));
                color=lerp(float3(.98,.194,.014),float3(1,.69,.117),scorch+.22*w);
                color*=lerp(1,.31+glitter*1.36,sea);
                return float4(color,fade*saturate(radiant*.79+scorch*.33));
            }
            float dirt=gauss((r-.087+billow*.065)*4.42);
            // Broken, terrain-relative source patches. The wind crosses
            // bare ground and picks up material again on the next patch.
            float soil=reliefNoise(cell*2.31+shape.w);
            float gravel=reliefNoise(cell*6.83+float2(0,.39*t));
            float mottled=.28+.72*smoothstep(.19,.74,.69*soil+.31*gravel);
            float band=smoothstep(.47,.77,billow)*gauss(r*2.88)*mottled;
            float weight=k==1?.22:.495;
            float drift=reliefNoise(q*float2(16,72)+float2(3*gust,t*.39));
            float flute=gauss((r-.219+.088*(billow-.5))*15.4)*smoothstep(.42,.77,.6*drift+.4*grit);
            color=lerp(color,float3(.51,.362,.223),band*(.59+.59*drift));
            flute*=mottled;
            color=lerp(color,float3(.618,.44,.236),motion.w*flute*.69);
            return float4(color,(1-sea)*fade*saturate(weight*(.77*shadow+.69*dirt)+.20*band+.132*motion.w*flute));
        }

        // Never rotate or rescale a map coordinate by a changing direction.
        // Fixed 0, 45, 90 and 135 degree streak fields share a world-space
        // displacement. A turn changes only their weights. Reversal passes
        // through still air without orbiting the map origin.
        float4 windWeights(float2 velocity) {
            float a=velocity.x*velocity.x-velocity.y*velocity.y;
            float b=2*velocity.x*velocity.y;
            return max(0,float4(a,-a,b,-b))/max(1,abs(a)+abs(b));
        }
        float fixedGrain(float2 p,bool ground) {
            if(ground) return reliefNoise(p);
            return n2(p);
        }
        float streakField(float2 p,float2 frequency,float2 warp,float4 w,bool ground) {
            float2 diagonals=float2(p.x+p.y,p.y-p.x)*.70710678;
            float value=.5*(1-dot(w,1.0));
            [branch] if(w.x>.0001) value+=w.x*fixedGrain(p*frequency+warp,ground);
            [branch] if(w.y>.0001) value+=w.y*fixedGrain(p.yx*frequency+warp,ground);
            [branch] if(w.z>.0001) value+=w.z*fixedGrain(diagonals*frequency+warp,ground);
            [branch] if(w.w>.0001) value+=w.w*fixedGrain(diagonals.yx*frequency+warp,ground);
            return value;
        }
        float4 GroundAirPS(Fragment i):SV_Target {
            float t=settings.x, strength=settings.y, sun=settings.z;
            float kind=motion.w;
            float2 world=(i.pos.xy-motion.xy)*motion.z;
            float2 cell=world.y/30+float2(1,-1)*(world.x-30)/60;
            float2 uv=cell*medium.xy;
            float height=noiseLut.SampleLevel(wrapLinear,uv,0).r*255;
            cell+=.5*height;
            float4 land=noiseLut.SampleLevel(wrapLinear,cell*medium.xy,0);
            if(land.b<.02 || any(cell<0) || any(cell>=medium.zw)) return 0;
            float level=.5*(height+255*land.r);
            float water=smoothstep(.32,.74,land.g);
            float2 q=(world-shape.xy)*float2(.00178,.0037);
            float fog=reliefNoise(q);
            float band=reliefNoise(q*2.7+float2(13.7,fog*1.68+.033*t));
            float fil=reliefNoise(q*float2(7,9)+band*2.31-.055*t);
            float large=fog*.45+band*.36+fil*.19;
            float glow=.28+.72*sun;
            float3 col=0;
            float opacity=0;
            if(kind==1) {
                float roll=reliefNoise(q*float2(8.5,20)+float2(band*4+.084*t,fil));
                float density=large+.09*(roll-.5)+.034*water;
                float depth=.67+.88*(1-i.uv.y);
                float optical=(.102+.99*density*density)*depth/(1+.113*level);
                opacity=1-exp(-strength*optical);
                col=lerp(float3(.71,.774,.811),float3(.924,.887,.764),.22+band*.58)*glow;
            } else if(kind==2) {
                // The folds are reflected in broken horizontal patches, never drawn
                // as a second curtain. Snow picks up only diffuse skylight.
                float tx=i.uv.x;
                float x=(tx-.5)*light.x;
                float wave=reliefNoise(world*float2(.017,.116)+float2(.38*t,-t*.84));
                float ripple=reliefNoise(world*float2(.041,.258)+t*.73);
                float p=x+.029*(wave-.5)+.042*sin(6*x+.116*t);
                float rays=reliefNoise(float2(36*p+t*.129,t*.097));
                float pulse=.57+.33*sin(10.7*p-.162*t+1.7*band);
                col=lerp(float3(.125,.473,.591),float3(.169,.94,.548),rays);
                float broken=smoothstep(.39,.76,wave*.77+ripple*.23);
                opacity=(.30*water*broken+.072*(1-water)*large)*pulse*(1-.83*sun)*strength;
            } else if(kind==3 || kind==4) {
                float4 w=windWeights(shape.zw);
                float2 plowed=world-shape.xy*2.3;
                float brush=streakField(plowed,float2(.0067,.038),.73*fil+.33*band,w,true);
                float sand=kind==4 ? 1 : 0;
                float patches=smoothstep(.26,.86,large+brush*.24);
                float stream=smoothstep(.27,.81,brush)*patches;
                float glint=streakField(plowed,float2(.01541,.19),fil+.34*t,w,true);
                float streaks=smoothstep(.54,.89,glint);
                col=lerp(float3(1,.897,.627),float3(.994,.657,.319),sand);
                col=lerp(col,float3(.855,.96,1),water*(1-.74*sand))*glow;
                opacity=strength*(stream*(.119+.188*sand)+streaks*stream*.21);
                opacity*=1-.65*water+.23*sand*water;
            } else if(kind==5) {
                float flow=reliefNoise(world*float2(.015,.032)+float2(-.12*t,.59*t)+band);
                float vapor=smoothstep(.39,.76,large+.43*(flow-.5));
                col=lerp(float3(.652,.751,.499),float3(.847,.911,.629),flow)*glow;
                opacity=strength*vapor*(.079+water*.077);
            } else if(kind==6 || kind==7) {
                // Daylight across moving water breaks up into short specular streaks.
                float shimmer=reliefNoise(world*float2(.028,.183)+float2(-.81*t,t*1.57));
                float micro=reliefNoise(world*float2(.088,.43)+t*.96);
                float flares=smoothstep(.794,.98,shimmer*.69+micro*.31);
                float low=smoothstep(.36,.72,large);
                float heat=kind==7 ? 1 : 0;
                col=lerp(float3(1,.847,.586),float3(.98,.981,.891),water);
                float glints=1-light.z*saturate((1-land.g)*(255.0/55.0));
                float reflection=glints*(.93*flares+.084*shimmer);
                [branch] if(light.y>=1 && water>0) {
                    // RG is weighted by water coverage just like land.g.
                    // Normalize at the wet edge so broad white highlights do
                    // not leak back through the dry side of a bilinear sample.
                    float2 mask=sceneWind.SampleLevel(wrapLinear,
                        clamp(cell,.5,medium.zw-.5)*medium.xy,0);
                    float marine=saturate(mask.x/max(.001,land.g));
                    float shoal=saturate(mask.y/max(.001,mask.x))*light.w;
                    // Reuse the moving, world-locked slope and solar envelope.
                    // Only overlapping short facets make a bright reflection.
                    float2 drift=world-.17*shape.xy;
                    float slope=reliefNoise(drift*float2(.049,.24)+float2(.67*band,.57*shimmer-.44*t));
                    float facet=smoothstep(.835,.978,.63*shimmer+.37*micro);
                    float peak=facet*facet*smoothstep(.31,.78,.68*slope+.32*micro);
                    float ripple=smoothstep(.53,.91,slope)*shimmer;
                    float broken=(.55+.09*heat)*peak+.027*ripple;
                    float specular=broken*(light.y-1)*(1-.81*shoal)*water;
                    reflection=lerp(reflection,specular,marine);
                }
                opacity=water*reflection*(.16+.88*low)
                    +(1-water)*(.029+heat*.062)*low;
                opacity*=strength*sun;
            } else if(kind==8) {
                float blush=smoothstep(.34,.72,large)*(.88+.12*sin(t*1.35+band*3));
                float glow=reliefNoise(world*float2(.012,.085)+t*.75);
                col=lerp(float3(.277,.18,.55),float3(.216,.56,.97),water*glow);
                float shear=streakField(world-shape.xy*2.37,float2(.0047,.051),
                    float2(.11*t+.65*fil,band+fil),windWeights(shape.zw),true);
                float wash=smoothstep(.42,.85,shear)*smoothstep(.21,.63,large);
                col+=float3(.29,.31,.42)*wash+.17*light.w;
                opacity=strength*(.117*blush+.269*water*glow*blush+.235*wash*light.z);
            } else {
                float2 p=world-shape.xy*1.83;
                float drift=streakField(p,float2(.0057,.042),fil*2,windWeights(shape.zw),true);
                float sheet=smoothstep(.41,.92,drift)*smoothstep(.29,.67,large);
                col=float3(.825,.906,1)*glow;
                opacity=strength*sheet*(1-.74*water)*(.043+.048*light.y);
            }
            return float4(col,opacity*land.b);
        }

        // Refraction uses the unmodified frame. One small rectangle per wet point,
        // so a clear part of the screen never samples the back buffer.
        float3 sceneAt(float2 uv) {
            float2 halfPixel=.6*motion.xy;
            uv=clamp(uv,halfPixel,float2(motion.w,1)-halfPixel);
            return noiseLut.SampleLevel(wrapLinear,uv,0).rgb;
        }
        float4 DropPS(Fragment i):SV_Target {
            float2 uv=i.pos.xy*motion.xy;
            float radius=max(1,i.col.r*64);
            float phase=i.col.g*6.283185;
            float run=i.col.b;
            float2 p=i.uv;
            float width=.94+.094*cos(phase);
            // Gravity gives a pinned edge, a broad lower meniscus and a thinning
            // trailing film. A moving bead leaves smaller beads in its wake.
            float wavy=sin(p.y*1.68+phase)+.53*sin(p.y*3.5-phase);
            float2 s=p;
            s.x+=.045*wavy+.03*sin(phase*3)*p.y;
            s.x/=width*max(.72,1+.12*p.y*run);
            s.y/=(1.06+.134*cos(phase*5)+run*.34);
            float d=length(s);
            float wobble=sin(s.x*5.2+phase)*sin(s.y*4.4+phase*2);
            d+=(.037+.043*run)*wobble;
            float antialias=clamp(1.27/radius,.052,.56);
            float volume=1-smoothstep(.96-antialias,1+antialias,d);
            float2 offset=uv;
            float bead=0,tail=0;
            if(run>.06 && p.y<-.28) {
                float h=-p.y;
                float trailLen=.81+8.1*run;
                float fade=smoothstep(.36,.92,h)*(1-smoothstep(.49,1,h/trailLen));
                float dx=p.x+wavy*.071+run*h*(.049*sin(phase*8)+light.x*.081);
                float wet=.5+.5*sin(h*(1.94+.64*cos(phase))+phase+1.1*sin(3.7*h+phase));
                float r=.064+.572*exp(-max(0,h-.71)*1.38)+.093*wet;
                float film=gauss(dx/(r+.029));
                tail=fade*film*(.69+.26*wet);
                bead=fade*gauss((dx+.47*r)/(.046+r*.26))*(.11+.25*wet*wet);
                offset.x-=motion.x*radius*3.2*dx;
            }
            if(volume+.6*tail<.002 && d>1.27) return 0;
            float depth=sqrt(saturate(1-d*d));
            float2 normal=s*(.60+.67*depth);
            float2 deflect=radius*(normal*(1.39+1.22*depth)+float2(.16,-.53)*depth);
            float2 bend=lerp(offset,uv-deflect*motion.xy,volume);
            float3 scene=sceneAt(bend);
            if(settings.w>=3) {
                float2 soft=motion.xy*clamp(radius*.13,.6,2.6);
                scene=.50*scene+.125*(sceneAt(bend+soft)+sceneAt(bend-soft)
                  +sceneAt(bend+float2(-soft.x,soft.y))+sceneAt(bend+float2(soft.x,-soft.y)));
            }
            float3 sky=lerp(float3(.37,.50,.78),float3(.84,.92,1),.21+.79*settings.z);
            if(medium.x>.5)sky*=float3(.921,1,.567);
            float rim=gauss((d-.867)/(.083+antialias*.35));
            float glint=gauss((s.x+.26+.166*sin(phase))/.285)*gauss((s.y+.546-.077*cos(phase))/.158);
            glint+=.56*gauss((s.x+.526)/.118)*gauss((s.y+.291)/.142);
            float top=saturate(-.58*s.x-.91*s.y);
            float bottom=saturate(.34*s.x+.81*s.y);
            float caustic=gauss((d-.714)/(.095+.12*antialias))*bottom*bottom;
            float shadow=gauss((length(s-float2(.05,.11))-1.01)/(.105+.35*antialias));
            float3 water=scene*(.995-.296*rim+.036*depth);
            water=lerp(water,sky,.076+.075*depth);
            water+=sky*(glint*(.526+.241*sin(phase*4))+.47*caustic+.23*rim*top);
            water=lerp(scene*.834+sky*(bead*.77+tail*.097),water,volume);
            water*=1-.32*shadow;
            float cover=max(volume*.922,max(.759*tail,.362*shadow));
            return float4(water,saturate(i.col.a*settings.y*cover));
        }

        // Frost crystals and the particulate film are anchored to the lens.
        // Changing a camera transform cannot move them across the battlefield.
        // A curved spine and two orders of oblique side branches. Independent
        // origins, directions and growth lengths prevent a regular crosshatch.
        float iceFern(float2 p, float seed, float growth, float grain) {
            float2 cell=floor(p);
            float4 rng=noiseAt(cell+seed);
            float2 uv=frac(p)-.5;
            float spread=1-smoothstep(.29,.5,max(abs(uv.x),abs(uv.y)));
            float2 local=spin(uv-.195*(rng.rg-.5),rng.a*6.2832);
            float s=local.x+.32;
            float arc=local.y+.42*local.x*local.x*(rng.b-.44)+.009*sin(s*14+seed);
            float width=abs(arc);
            float tip=.33+.47*growth+.12*(rng.g-.5);
            float reach=smoothstep(-.02,.132,s)*(1-smoothstep(tip-.16,tip,s));
            float feather=.026+.14*reach*(1.31-s)*(.71+.62*rng.r);
            float mask=1-smoothstep(.23*feather,1.16*feather,width);
            float along=s-(.49+.45*rng.b)*width;
            float teeth=along*(22+9*rng.g)+.23*sin(17*along+seed)+.106*grain;
            float rib=abs(frac(teeth)-.5);
            float vein=gauss(width*153);
            float fan=gauss(8.4*rib)*(.96-2.17*width);
            float barb=gauss(6.8*(frac(width*87-rib*.96)-.5))*gauss(rib*3.3);
            float needles=vein+.78*fan+.62*barb+.147*grain;
            return spread*reach*mask*needles*(.53+.62*rng.a);
        }
        float4 GlassPS(Fragment i):SV_Target {
            float2 uv=i.uv;
            float2 corner=abs(uv*2-1);
            float rim=max(corner.x,corner.y);
            float edge=max(rim*.71,dot(corner,corner)*.49);
            float t=settings.x;
            float2 p=uv*float2(motion.x,1);
            float power=settings.y;
            float cursor=dot((i.pos.xy-light.xy),(i.pos.xy-light.xy));
            power*=smoothstep(520,6120,cursor);
            float3 tint=medium.rgb;
            float bright=.31+.69*settings.z;
            float opacity=0;
            if(motion.w==1) {
                // Ice starts in the corners and dissolves into flecks on warm glass.
                if(edge<.423) return 0;
                float mask=smoothstep(.414,.85,edge);
                float wet=cloud(p*11.5+float2(.023*t,0));
                float2 q=p*24+.27*float2(n2(p*18),n2(p*23+3.11));
                float f=n2(q*2.7+wet*2.3);
                float grain=n2(q*13.77+.74*f);
                float fill=smoothstep(.856,1.36,edge+wet*.5+f*.138+.095*grain+power*.07);
                float2 seed=p+.0037*float2(n2(p*53),n2(p*49+2.1));
                float ice=iceFern(seed*5.8,17.1,fill,grain)+iceFern(seed*8.9+.41,57,fill,f);
                if(settings.w>=3) ice+=iceFern(spin(seed,1.34)*6.92,127,fill,grain);
                float flakes=smoothstep(.64,.96,grain+.22*f);
                opacity=mask*(.034+.077*f)+fill*(.07+.163*grain+.18*flakes+.73*ice);
                tint=lerp(tint,float3(.977,.994,1),saturate(.21+.68*ice))*bright;
            } else if(motion.w==2) {
                if(edge<.326) return 0;
                float2 q=p*float2(29,38);
                float grit=n2(q*5.34+.19*n2(q));
                float flecks=n2(q*14+.26*sin(.47*t+q.y));
                float dirt=cloud(p*12+.14*n2(q)+float2(.017*t,0));
                float ring=smoothstep(.333,.797,edge);
                float drift=sin(t*1.16+dirt*7);
                float mask=smoothstep(.38,.85,dirt+.09*drift);
                float grains=smoothstep(.76,.93,grit)+smoothstep(.815,.96,flecks);
                tint=lerp(tint,float3(.273,.213,.137),saturate(grains))*bright;
                opacity=ring*(grains*(.226+.238*mask)+mask*.21+mask*grit*.12);
            } else {
                // The fine moisture halo fades well before the central play area.
                if(edge<.494)return 0;
                float wet=smoothstep(.495,.93,edge);
                float m=cloud(p*12+t*.021);
                float s=n2(p*185);
                opacity=wet*(m*.186+pow(saturate(s),9)*.224);
                tint*=bright;
            }
            return float4(tint,saturate(power*opacity));
        }

        // Screen copy is sampled in D3D top-left coordinates. All distortion tends
        // continuously to zero on the edge of a thermal, without a grid of slices.
        float4 LensPS(Fragment i):SV_Target {
            float t=settings.x;
            float2 pixel=motion.xy;
            float2 uv=i.pos.xy*pixel;
            float2 p=i.uv*2-1;
            if(motion.w>0) {
                float attenuation=saturate(1-dot(p,p));
                if(shape.y>0) {
                    float2 hit=columnStop(i.pos.xy);
                    attenuation*=1-hit.y*smoothstep(shape.z-.04,shape.z+.084,hit.x);
                }
                float phase=t*3.4+shape.x;
                float wave=p.y*13+phase+1.33*sin(p.x*7-phase*.47);
                float wobble=sin(wave)+.55*sin(wave*2.7+.67*sin(4*p.x-phase));
                float distortion=sin(p.x*17-wave*.7)+.55*sin(p.y*66+phase*2.37);
                float2 shift=float2(1.78*wobble+.94*distortion,1.28+.59*distortion);
                float2 source=uv+pixel*shift*motion.z*settings.y*attenuation*attenuation;
                float3 heat=noiseLut.SampleLevel(wrapLinear,source,0).rgb;
                return float4(heat,smoothstep(0,.16,attenuation));
            }
            float2 scene=(i.pos.xy-shape.xy)*motion.z-shape.zw;
            float f=.43+.21*sin(.007*scene.x+.008*scene.y)+.23*cos(.004*scene.x-.013*scene.y);
            float scale=medium.x*(.65+.49*f);
            float2 u=float2(.783,.364)*pixel*scale;
            float2 v=float2(.364,-.783)*pixel*scale;
            float3 c=noiseLut.SampleLevel(wrapLinear,uv,0).rgb*.32;
            c+=.17*(noiseLut.SampleLevel(wrapLinear,uv-u,0).rgb+noiseLut.SampleLevel(wrapLinear,uv+u,0).rgb
                +noiseLut.SampleLevel(wrapLinear,uv-v,0).rgb+noiseLut.SampleLevel(wrapLinear,uv+v,0).rgb);
            if(settings.w>=3) {
                c*=.68;
                c+=.08*(noiseLut.SampleLevel(wrapLinear,uv+(u+v)*.52,0).rgb+noiseLut.SampleLevel(wrapLinear,uv-(u+v)*.52,0).rgb
                    +noiseLut.SampleLevel(wrapLinear,uv+(u-v)*.52,0).rgb+noiseLut.SampleLevel(wrapLinear,uv-(u-v)*.52,0).rgb);
            }
            return float4(c,f*settings.y);
        }


        // Charged aerosols on two planes. The cell moves with integrated wind;
        // only the local streak of each particle is oriented by its velocity.
        float ionMotes(float2 xy,float2 wind,float scale,float seed,float t) {
            float2 u=xy/(float2(49,43)*scale);
            float4 rn=noiseAt(floor(u)+seed);
            float2 d=(frac(u)-lerp(.27,.73,rn.rg))*float2(49,43);
            float strength=saturate(length(wind));
            d+=2.07*float2(cos(rn.g*11+t*1.78),sin(rn.b*12+t*2.43));
            float2 axis=strength>.012 ? wind/max(strength,.012) : float2(1,0);
            float along=dot(d,axis),side=dot(d,float2(axis.y,-axis.x));
            side+=.068*along*(rn.b-.5);
            float width=max((.48+.54*rn.b),.51*motion.z/scale);
            float fleck=gauss(side/width)*gauss(along/(.85+strength*(4.9+4.2*rn.g)));
            float head=gauss((along-3*strength)/1.4)*gauss(side/1.02);
            float lit=.59+.41*sin(t*(4.21+2*rn.a)+rn.g*44);
            return (.54*fleck+.46*head)*lit*smoothstep(.18,.63,rn.a);
        }
        float4 chargedFront(Fragment i) {
            float t=settings.x;
            float2 w=(i.pos.xy-motion.xy)*motion.z;
            float2 travel=shape.xy;
            float4 weights=windWeights(shape.zw);
            float flow=saturate(medium.x);
            float2 low=w-travel*1.12;
            float2 q=low*float2(.00193,.0030);
            float a=n2(q+float2(.021*t,0));
            float mid=n2(q*2.14+1.19*a-.042*t);
            float2 x=w-travel*2.23;
            float2 shear=37*(float2(mid,a)-.5)+26*(n2(x*.0067+.081*t)-.5);
            float lace=streakField(x+shear,float2(.00331,.032),float2(a,.84*mid),weights,false);
            float warp=n2(x*.011+lace*.91+.16*t);
            float torn=streakField(w-travel*3.54+shear*.37,float2(.0062,.091),
                float2(.36*mid,.74*lace+warp*.83),weights,false);
            float gust=streakField(w-travel*2.88+shear*1.46,float2(.00297,.011),float2(.47*warp,.77*a),weights,false);
            float scud=n2(x*float2(.017,.023)+warp*1.894+float2(.074*t,0));
            float tornEdge=.45*n2(x*.043+scud*2.21)+.55*scud;
            float front=smoothstep(.247,.78,.36*mid+.34*gust+.19*warp+.205*tornEdge);
            float wind=front*(.26+.91*lace+.35*torn);
            float highlight=smoothstep(.53,.927,torn)*smoothstep(.29,.77,lace)*(.48+.85*scud);
            float2 v=(i.pos.xy-light.xy)*motion.z;
            float flash=light.z*(gauss((v.y+260)/452)*gauss(v.x/585)+.34*gauss(v.y/156)*gauss(v.x/133));
            float vapor=saturate(.25*a+.26*warp+.44*lace+.174*mid+.206*tornEdge);
            float3 deep=float3(.096,.126,.221);
            float3 lit=float3(.431,.522,.698);
            float3 col=lerp(deep,lit,smoothstep(.32,1,vapor));
            col*=.58+.42*settings.z;
            col+=float3(.209,.235,.284)*(.39*wind+.52*highlight)*flow;
            col+=float3(.31,.48,.92)*flash*(.42+.73*gust);
            float sun=.49+.51*settings.z;
            float opacity=(.11+.12*a+.08*(1-i.uv.y))+(.196*wind+.165*highlight+.128*front)*flow+.193*flash;
            float motes=ionMotes(w-travel*4.69,shape.zw,1,31,t);
            if(settings.w>=3)motes+=ionMotes(w-travel*3.11,shape.zw,.72,115,t)*.77;
            if(settings.w>=4)motes+=ionMotes(w-travel*6.17,shape.zw,1.56,87,t)*.68;
            motes*=medium.y*(.44+.97*front)*(.79+.58*flash);
            col+=float3(.49,.87,1.29)*motes;
            opacity+=.37*motes;
            return float4(col,saturate(opacity*settings.y));
        }

        // The front drifts in world coordinates. The pattern remains continuous through
        // camera movement and the two scales have different advection speeds.
        float4 AirPS(Fragment i):SV_Target {
            if (motion.w>1.5) return chargedFront(i);
            float t=settings.x;
            float2 uv=i.uv;
            float2 world=(i.pos.xy-motion.xy)*motion.z;
            float2 q=(world-shape.xy)*float2(.00186,.0032);
            float2 p=q*float2(1-.15*motion.w,1+.17*motion.w);
            float large=n2(p-float2(.012,.006)*t);
            float2 mid=p*3.1+large*1.85+float2(.031,-.071)*t;
            float a=n2(mid);
            float b=n2(mid*2.23+float2(a*.9,t*.19));
            float f=large*.47+a*.32+b*.21;
            if(settings.w>2.5) f+=.125*(n2(mid*5.1+float2(b,t*.26))-.5);
            float bank=smoothstep(.31,.83,f);
            float horizon=(1-uv.y);
            horizon*=horizon;
            float opacity=bank*(.58+.48*horizon)+.21*horizon;
            float3 col=medium.rgb*(.74+.31*a+.12*large);
            if(light.w>0) {
                // Streaks of illuminated vapor, and veils of fine rain or spindrift.
                float2 streak=world-shape.xy*1.64;
                float stria=streakField(streak,float2(.0026,.038),
                    float2(t*.08,b*1.6),windWeights(shape.zw),false);
                float filamentLine=smoothstep(.49,.93,stria)*smoothstep(.26,.68,a);
                opacity+=light.w*filamentLine;
            }
            if(light.x>0) {
                // A brighter rim on the leeward side, staying below the combat HUD.
                float band=gauss((f-.57)*12);
                col=lerp(col,light.rgb,.43*band);
            }
            return float4(col,saturate(opacity*medium.a*settings.y));
        }
        """;
    }
}
#endif
