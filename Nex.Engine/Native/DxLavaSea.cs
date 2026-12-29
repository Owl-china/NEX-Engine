#if NEX_BETA
using System;
using System.Numerics;
using Vortice.Direct3D12;

namespace Nex.Engine
{
    // A single upload per map. Keep the narrow authored strip separate from
    // the current, the fixed shoreline and the volcano's temperature palette.
    public static class LavaSeaAtlas
    {
        public const int Width=256, Rows=2048, Overlap=32;
        public const int DefaultSeed=0x5ac3;
        public const int SpanX=Width-Overlap, SpanY=Rows-Overlap;
        public const int Flow=Rows+Rows/2, Coast=Flow+Width+1, Tones=Coast+Width, Height=Tones+1;

        // Cross-fade two adjacent periods. The last sample in each direction
        // duplicates the first for bilinear filtering inside the atlas.
        public static byte[] Create(ReadOnlySpan<byte> skin,int seed=DefaultSeed)
        {
            if(skin.Length!=Width*Rows*4)throw new ArgumentException(nameof(skin));
            var dst=new byte[Width*Height*4];
            skin.CopyTo(dst);
            static float Fade(int i)
            {
                float t=i/(float)(Overlap-1);
                return t*t*(3-2*t);
            }
            static void Blend(byte[] d,int a,int b,float t,int n)
            {
                for(int k=0;k<n;k++)d[a+k]=(byte)(float.Lerp(d[b+k],d[a+k],t)+.5f);
            }
            for(int j=0;j<Rows;j++)
            for(int i=0;i<Overlap;i++)
            {
                int k=4*(j*Width+i);
                Blend(dst,k,k+SpanX*4,Fade(i),4);
            }
            for(int j=0;j<Overlap;j++)
                Blend(dst,j*Width*4,(j+SpanY)*Width*4,Fade(j),Width*4);

            // Store 1/2 and 1/4 strips side by side. Distant views need the
            // average heat of fine cracks instead of isolated sparkling pixels.
            void Reduce(int x,int y,int w,int h,int output)
            {
                for(int j=0;j<=h/2;j++)
                for(int i=0;i<=w/2;i++)
                {
                    int a=4*((y+2*j%h)*Width+x+2*i%w);
                    int b=4*((Rows+j)*Width+output+i);
                    for(int c=0;c<4;c++,a++)
                        dst[b+c]=(byte)((dst[a]+dst[a+4]+dst[a+Width*4]+dst[a+Width*4+4]+2)/4);
                }
            }
            Reduce(0,0,SpanX,SpanY,0);
            Reduce(0,Rows,SpanX/2,SpanY/2,Width/2);
            var flow=SpriteRenderer.LavaNoise(seed);
            flow.CopyTo(dst,Flow*Width*4);
            flow.AsSpan(0,Width*4).CopyTo(dst.AsSpan((Coast-1)*Width*4));
            return dst;
        }
    }

    public sealed partial class SpriteRenderer
    {
        /// <summary>Periodic auxiliary field. RG stores curl, B stores broad heat variation, A stores folded detail.</summary>
        public static byte[] LavaNoise(int seed=LavaSeaAtlas.DefaultSeed)
        {
            const int side = 256;
            var bytes = new byte[side * side * 4];
            var rng = new Random(seed);

            // Wrap the gradient lattice itself, so the value and slope agree across the seam.
            float[] Field(int period)
            {
                var gradients = new Vector2[period * period];
                for (int i = 0; i < gradients.Length; i++)
                {
                    var (s, c) = MathF.SinCos(rng.NextSingle() * MathF.Tau);
                    gradients[i] = new(c, s);
                }
                static float Fade(float t) => t*t*t*(t*(t*6 - 15) + 10);
                float At(int x, int y, float u, float v)
                    => Vector2.Dot(gradients[(x % period) + (y % period) * period], new(u, v));
                var field = new float[side * side];
                for (int j = 0; j < side; j++)
                for (int i = 0; i < side; i++)
                {
                    float u = (i + .5f) * period / side, v = (j + .5f) * period / side;
                    int x = (int)u, y = (int)v;
                    u -= x;
                    v -= y;
                    float a = Fade(u);
                    field[j*side+i] = float.Lerp(
                        float.Lerp(At(x,y,u,v), At(x+1,y,u-1,v), a),
                        float.Lerp(At(x,y+1,u,v-1), At(x+1,y+1,u-1,v-1), a), Fade(v));
                }
                return field;
            }

            float[] stream = Field(8), heat = Field(8), folds = Field(16),
                streaks = Field(32), cracks = Field(64), grit = Field(128);
            static byte Pack(float v) => (byte)Math.Clamp((int)(128 + v*255), 0, 255);
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int k = y*side + x;
                // Rotate the central difference of a stream function into a circulation field.
                bytes[k*4] = Pack(3.45f*(stream[((y+1)&255)*side+x] - stream[((y-1)&255)*side+x]));
                bytes[k*4+1] = Pack(3.45f*(stream[y*side+((x-1)&255)] - stream[y*side+((x+1)&255)]));
                bytes[k*4+2] = Pack(.87f*heat[k]);
                bytes[k*4+3] = Pack(.68f*folds[k] + .34f*streaks[k] + .17f*cracks[k] + .085f*grit[k]);
            }
            return bytes;
        }

        /// <summary>Draw behind ground at its projected bounds. Time is in seconds. Returns false to request the base material.</summary>
        public bool DrawLavaSea(Texture material, Vector4 rect, float time, int quality, float scale, Vector2 drift, Vector4 activity = default, Vector4 surface = default)
            => material.Id != 0 && material.Width == LavaSeaAtlas.Width && material.Height == LavaSeaAtlas.Height &&
                scale > 0 && rect.Z > 0 && rect.W > 0 &&
                DrawList.LavaSea(material.Id, rect, new(rect.Z/scale, rect.W/scale, time, Math.Clamp(quality, 1, 5)), new(drift,0,0), activity, surface);

        public bool DrawLavaBank(Texture terrain,Vector4 rect,Vector4 bounds,float time,float level,float light,
            Texture? previous=null,float blend=1)
            => terrain.Id!=0 && rect.Z>0 && rect.W>0 && DrawList.LavaSea(terrain.Id,rect,
                new(bounds.Z,bounds.W,time,0),new(bounds.X,bounds.Y,-1,0),new(level,light,previous==null?0:1-blend,0),previous:previous?.Id??0);

        // Same atlas, same blend and same pass. A vertical jet uses four
        // delayed pressure samples instead of the sea's advected coordinates.
        public bool DrawLavaJet(Texture material,Vector4 rect,float seed,float time,float lean,Vector4 pressure)
            => material.Id!=0 && material.Width==LavaSeaAtlas.Width && material.Height==LavaSeaAtlas.Height &&
                rect.Z>0 && rect.W>0 &&
                DrawList.LavaSea(material.Id,rect,new(seed,time,lean,0),new(0,0,1,0),pressure);
    }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        private bool? _lavaReady, _windLavaReady;
        private bool PrepareLavaSea(bool wind)
        {
            try
            {
                var programs = wind ? _windPs : _ps;
                programs[(int)Pass.LavaSea] = DxShaders.LavaShader(wind);
                var key = new Key(Pass.LavaSea, 0, 0, CullMode.None, Wind: wind);
                _states.Add(key, Own(CreateState(key)));
                return true;
            }
            catch (Exception error) when (error is InvalidOperationException or SharpGen.Runtime.SharpGenException)
            {
                Console.Error.WriteLine($"LavaSea shader unavailable (wind={wind}): {error.Message}");
                return false;
            }
        }

        internal bool LavaSea(int id, Vector4 rect, Vector4 parameters, Vector4 state, Vector4 activity, Vector4 surface = default, int previous = 0)
        {
            if (BlendMode != 0 || WaterPass != 0 || _windDebris ||
                (_images[id].Sampler != 1 && !(state.Z<-.5f && _images[id].Sampler==2)))
                return false;
            // Wind adds a depth attachment, preserving the same colour and
            // coverage. A failed optional variant must not disable the other.
            bool ready = _windWriting
                ? (_windLavaReady ??= PrepareLavaSea(true))
                : (_lavaReady ??= PrepareLavaSea(false));
            if (!ready) return false;
            EffectQuad(id, Pass.LavaSea, rect, parameters, state, activity, surface, previous==0?id:previous);
            return true;
        }
    }

    internal static unsafe partial class DxShaders
    {
        internal static byte[] LavaShader(bool wind) => Compile(wind ? "WindLava" : "LavaPS", "ps_5_1",
            Source + "\n" + WindOutputs + "\n" + $$"""
        static const float2 atlasSize = float2({{LavaSeaAtlas.Width}},{{LavaSeaAtlas.Height}});
        static const float2 basaltSize = float2({{LavaSeaAtlas.SpanX}},{{LavaSeaAtlas.SpanY}});
        float4 currentField(float2 p) {
            return image.SampleLevel(sampling,(frac(p)*atlasSize.x + float2(.5,{{LavaSeaAtlas.Flow}}.5))/atlasSize,0)-.5;
        }
        float4 basaltField(float2 p, float lod) {
            float2 uv=frac(p/basaltSize)*basaltSize;
            float4 a=image.SampleLevel(sampling,(.5+uv)/atlasSize,0);
            [branch] if (lod>0) {
                float4 b=image.SampleLevel(sampling,(.5+uv*.5+float2(0,{{LavaSeaAtlas.Rows}}))/atlasSize,0);
                a=lerp(a,b,saturate(lod));
                [branch] if (lod>1) {
                    float4 c=image.SampleLevel(sampling,(.5+uv*.25+float2({{LavaSeaAtlas.Width/2}},{{LavaSeaAtlas.Rows}}))/atlasSize,0);
                    a=lerp(a,c,saturate(lod-1));
                }
            }
            return a;
        }
        // A fragment samples the material released at the foot of the jet.
        // The rising stream slows, fans out and tears into separate clumps.
        float4 LavaJet(float2 uv) {
            float x=(uv.x-.5)*2.45, y=(.946-uv.y)*1.18;
            float age=sunPower.y, seed=sunPower.x;
            float z=saturate(y);
            float flight=1-sqrt(max(.012,1-z));
            float layer=saturate(flight*.86+z*.31)*3;
            float pressure=lerp(params1.x,params1.y,saturate(layer));
            pressure=lerp(pressure,params1.z,saturate(layer-1));
            pressure=lerp(pressure,params1.w,saturate(layer-2));
            float2 jet=float2(71*x,163*flight+103*y-335*age)+float2(seed,seed*.758);
            float4 strand=currentField(jet*float2(.0097,.0054));
            float4 eddy=currentField((jet+14*strand.rg)*float2(.019,.012));
            float4 skin=basaltField(jet*float2(1.09,.65)+strand.rg*19+eddy.rg*8,0);
            float4 pore=basaltField(jet*float2(2.7,1.72)+12*skin.ab+eddy.rg*18,0);
            float grit=skin.r*.32+skin.a*.24+skin.g*.25+pore.g*.25+.11*pore.r-.37;
            float curl=.065*sin(age*7-6*z+seed)+.16*strand.b+.19*eddy.a;
            float axis=x-(.13+1.33*z)*curl-sunPower.z*z*z;
            float spread=.225+.47*sqrt(z)+.09*pressure;
            float cloud=(.61*strand.b+.56*eddy.b+.59*eddy.a+grit*1.22);
            float d=abs(axis)/spread;
            float foam=.93-.67*z-d + cloud*(.42+1.19*z);
            foam-=(1-pressure)*(.54+.8*z)+smoothstep(.59,1.0,z)*.55;
            float alpha=smoothstep(-.10,.085,foam)*smoothstep(.002,.18,pressure);
            alpha*=smoothstep(-.044,.004,y-.033*abs(x)-grit*.045)*(1-smoothstep(.93,1.033,y));
            float heat=.63+.17*pressure+.26*(1-saturate(d+.33*z))-.26*z;
            heat+=.44*grit+.25*eddy.a+.13*strand.b+.15*skin.g+.04*sin(59*axis+eddy.b*6);
            heat-=.21*(1-smoothstep(-.05,.38,foam));
            float3 rgb=image.SampleLevel(sampling,float2(.5+255*clamp(heat,.46,1),{{LavaSeaAtlas.Tones}}.5)/atlasSize,0).rgb;
            rgb+=float3(.15,.19,.07)*smoothstep(.91,1.18,heat);
            return float4(rgb,alpha);
        }
        // The colour, coverage and depth come from the same orthographic bake.
        // A raised pool exposes a different part of each rock, without moving
        // the volcanic field or a vehicle standing on the dry bank.
        Texture2D priorBank : register(t2);
        float4 LavaBank(float2 uv) {
            float2 tc=float2(uv.x,uv.y*.5);
            // Clamp independently to each half to keep neighbouring masks
            // out of the colour samples on chunk boundaries at high zoom.
            uint rw,rh;
            image.GetDimensions(rw,rh);
            float2 halfStep=.5/float2(rw,rh);
            tc=clamp(tc,halfStep,float2(1,.5)-halfStep);
            float4 c=image.SampleLevel(sampling,tc,0);
            float4 m=image.SampleLevel(sampling,tc+float2(0,.5),0);
            // 岩岸颜色和高度遮罩使用同一个过渡系数，避免潮线和石面分离。
            [branch] if(params1.z>0) {
                uint pw,ph;
                priorBank.GetDimensions(pw,ph);
                float2 stepP=.5/float2(pw,ph);
                float2 prev=clamp(float2(uv.x,uv.y*.5),stepP,float2(1,.5)-stepP);
                c=lerp(c,priorBank.SampleLevel(sampling,prev,0),params1.z);
                m=lerp(m,priorBank.SampleLevel(sampling,prev+float2(0,.5),0),params1.z);
            }
            if(m.a<.0001) return c;
            float2 p=uv*sunPower.xy+params0.xy;
            float t=sunPower.z;
            float wave=.76+.29*sin(dot(p,float2(.039,.055))+2.16*t)
                            +.19*sin(dot(p,float2(.081,-.026))-3.77*t);
            float level=params1.x*(.9+.1*sin(.068*p.x+.051*p.y+2.3*t));
            float gap=64*(m.r+1-m.a)-level;
            float contact=1-smoothstep(1,8,gap);
            float wet=1-smoothstep(.3,2.2,gap);
            float glint=(.52+.72*wave)*params1.y;
            float lamp=m.g*glint*(.44+.56*m.b);
            c.rgb+=float3(.45,.131,.019)*lamp;
            c.rgb+=float3(.68,.205,.016)*contact*glint*(.25+.75*m.b);
            c.rgb=lerp(c.rgb,float3(1,.34+.19*wave,.039),wet*min(.85,glint*.61));
            c.a*=smoothstep(-.55,.61,gap);
            return c;
        }

        float4 LavaPS(VSOut i) : SV_Target {
            [branch] if(params0.z<-.5) return LavaBank(i.uv);
            [branch] if(params0.z>.5) return LavaJet(i.uv);
            // Unproject into terrain coordinates. A fixed map carries shore
            // temperatures while material travels across it with the current.
            float2 uv=(i.uv-.5)*max(1,incident.w)+.5;
            float2 p=uv*sunPower.xy*float2(1,2);
            float t=sunPower.z, quality=sunPower.w;
            float4 mask=image.SampleLevel(sampling,(saturate(uv)*(atlasSize.x-1)+float2(.5,{{LavaSeaAtlas.Coast}}.5))/atlasSize,0);
            float coverage=incident.z>.5?mask.g:1;
            [branch] if(coverage<=0) discard;
            if(incident.z>.5)mask.g=0;
            float2 q=p-params0.xy*t;
            float4 basin=currentField((q+float2(2.4,-.45)*t)/1689);
            // Integrated advection and a local overturning wave. The coast
            // stays fixed while the molten folds accelerate during each pulse.
            float surge=params1.x, retained=params1.y, cooling=params1.z;
            float roll=params1.w*(.46+surge*1.28)*(1-.61*cooling);
            float2 arc=q+84*basin.rg;
            float2 overturn=sin(arc.yx*float2(.037,.046)+float2(1.34,-1.13)*t+5*basin.gb);
            arc+=roll*overturn*float2(2.4,3.2);
            float4 drift=currentField((arc+float2(-1.7,1.1)*t)/753+float2(.31,.79));
            arc+=32*drift.rg;
            arc+=15*currentField((arc+float2(-1.7,1.1)*t)/753+float2(.31,.79)).rg;
            float4 fold=currentField((arc+float2(.74,-1.07)*t)/427);
            float2 u=arc+10*fold.rg;
            float2 stone=float2(dot(u,float2(-.416,.909)),dot(u,float2(.909,.416)));
            float lod=log2(max(.001,abs(ddx(p.x))*1.77));
            // The alpha channel of the original basalt strip controls shear.
            float swirl=21.16*(basaltField(stone*float2(.89,1.74)+float2(116,-1.07*t),lod-.55).a-.49);
            float h=.45*sin(dot(arc,float2(.069,.035))+t*1.43)
                   +.32*cos(arc.y*.105+t*1.99+swirl*.49)
                   +.47*sin(arc.x*.074+t*1.29);
            // Give the three layers distinct axes. A single narrow strip
            // repeated at one angle otherwise reads as rows at overview zoom.
            float2 bodyUV=float2(.793*u.x+.609*u.y,.793*u.y-.609*u.x);
            float2 poreUV=float2(.931*u.x-.365*u.y,.931*u.y+.365*u.x);
            float4 body=basaltField(bodyUV*float2(1.49,1.89)+float2(63+swirl,237-.93*t+2.3*h),lod-.16);
            float4 crust=basaltField(stone*float2(2.19,1.97)+float2(40+swirl+6.6*h,988+3*h+1.95*fold.a),lod);
            float4 pore=basaltField(poreUV*float2(4.58,4.49)+float2(109+10*body.a,1.25*t),lod+1.1);
            // MoltenLake base heat and open fissure term. The 256 original
            // temperature tones already contain the configured crust threshold.
            float hot=smoothstep(0,1,(.55*crust.r+.27*pore.r+.32*body.r-.30)*2.46);
            float heat=.092+.48*hot+.1*pore.r+.84*crust.g+.13*pore.g+.066*h;
            // As in Channel.Shade, bare liquid hides the glowing outlines.
            heat+=hot*(.093-.46*crust.g);
            heat+=.43*basin.b+.205*drift.b-.097*mask.r+.155*mask.g;
            float grit=.25*(crust.b-.58)+.45*(pore.b-.52)+.28*(body.a-.49);
            [branch] if(quality>=2) {
                heat+=.096*fold.a;
                if(quality>=3) heat+=.057*(.73-crust.b)+.10*pore.g*(1-hot);
                [branch] if(quality>=4) {
                    float4 fine=basaltField(7.96*stone+float2(1.7*t+5*pore.a,12*crust.b),lod+2.1);
                    grit+=.38*(fine.b-.68);
                    heat+=.146*(fine.r-.39);
                    if(quality>=5) heat+=.17*(fine.g-.135);
                }
            }
            // The same surface accelerates over the lip and stretches into
            // vertical strands. Red-hot impact gives way to drifting crust.
            [branch] if(mask.b>0) {
                float2 chute=p*float2(3.2,.59)-float2(0,41*t);
                float4 sheet=basaltField(chute+float2(2.1*fold.a,0),lod);
                float4 rill=basaltField(chute*float2(2.53,1.76)+float2(4*sheet.a+1.2*sin(4*t+p.x*.43),106),lod+1);
                float fall=.286+.394*sheet.r+.217*rill.r+.37*sheet.g+.157*rill.g+.19*sheet.a;
                heat=lerp(heat,fall,mask.b);
            }
            heat+=mask.a*(.37+.12*pore.r);
            float cell=.5+.5*sin(6.1*basin.b+4.5*drift.b+2.7*fold.r-1.25*t);
            heat+=roll*(cell-.5)*.083+surge*(.034+.043*cell)+retained*(.028+.051*mask.r);
            heat-=cooling*(.13+.14*(1-hot)+.038*mask.r);
            // Advect the shell with the slower lava. Cooling grows rough
            // islands from the centre, then the pressure front separates the
            // plates at the joints of the original basalt texture.
            [branch] if(incident.x>0) {
                float2 film=p-params0.xy*(t*.78);
                // Two independent, bent flow samples form a local clock.
                // Their angle wraps smoothly. No projected world-coordinate
                // ramp survives to synchronize broad diagonal freezing bands.
                float2 region=float2(.854*film.x-.52*film.y,.52*film.x+.854*film.y);
                float4 eddies=currentField(region/2179+float2(.21,.73));
                float2 sheet=film+94*eddies.rg+31*basin.rg;
                float4 bed=currentField(sheet/897+float2(.72,.18));
                float2 cellsUV=float2(.61*sheet.x+.792*sheet.y,.61*sheet.y-.792*sheet.x);
                float4 pools=currentField((cellsUV+47*bed.rg)/1153+float2(.49,.35));
                float2 phase=float2(bed.b,pools.b)+.48*eddies.ba+.16*float2(pools.a,bed.a);
                float stage=frac(t/max(4,incident.y)+atan2(phase.y,phase.x+.00001)*.159154943);
                float4 skin=basaltField(sheet*float2(.94,.86)+12*bed.rg, lod-.5);
                float4 vein=basaltField(cellsUV*float2(.52,.59)+13*pools.rg+float2(7,42), lod-1);
                float growth=smoothstep(.02,.62,stage)*(1-smoothstep(.71,.99,stage));
                float rupture=smoothstep(.57,.82,stage)*(1-smoothstep(.89,.99,stage));
                float cells=smoothstep(.05,.36,growth*.66+.22*mask.r+.31*bed.a+.23*pools.a+.12*skin.b-.34);
                float fracture=smoothstep(.13,.47,skin.g+vein.g*(.33+1.30*rupture));
                float amount=saturate(incident.x*cells*(1-mask.b)*(1-.83*mask.a)*(1-.58*surge));
                float coldFilm=.069+.17*skin.r+.053*bed.b+.099*vein.r;
                heat=lerp(heat,.735+.16*body.r+.14*fold.b+.069*h,.25*(1-mask.b)*(1-mask.r)*(1-cells));
                heat=lerp(heat,coldFilm,amount*(1-fracture)*.91);
                heat+=amount*fracture*(.075+.20*rupture)+.046*rupture*fracture*incident.x;
                grit+=amount*(skin.b-.5)*.7;
            }
            float2 tone=float2(.5+255*saturate(heat),{{LavaSeaAtlas.Tones}}.5);
            float3 col=image.SampleLevel(sampling,tone/atlasSize,0).rgb;
            // As on the volcano's flanks, preserve rough stone in cooled areas.
            float plate=1-smoothstep(.33,.83,col.r);
            float rock=(.049+.32*grit)*plate;
            col+=rock+float3(.145,.012,.0)*pore.g*plate;
            // Cool the open sea gradually outside the authored shoreline.
            if(incident.w>1) {
                float2 edge=abs(2*uv-1);
                col*=1-.46*smoothstep(.81,1.22,max(edge.x,edge.y)+.11*basin.b);
            }
            return float4(col,coverage);
        }
        WindOutput WindLava(VSOut i) {
            // Keep the discard in LavaPS out of the call arguments. FXC can
            // otherwise lose the colour value when inlining the two outputs.
            float4 color=LavaPS(i);
            return windSpriteSurface(i,color);
        }
        """);
    }
}
#endif
