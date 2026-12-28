using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Nex.Engine.Native;

internal static unsafe partial class DxShaders
{
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern int D3DCompile(byte[] source, nuint length, string name, nint macros,
        nint includes, string entry, string profile, uint flags, uint flags2, out nint code, out nint errors);

    // ID3DBlob 的内容只在引用有效期间可读。
    private static byte[] Bytes(nint blob)
    {
        var methods = *(nint**)blob;
        var data = ((delegate* unmanaged[Stdcall]<nint, nint>)methods[3])(blob);
        var size = ((delegate* unmanaged[Stdcall]<nint, nuint>)methods[4])(blob);
        return new ReadOnlySpan<byte>((void*)data, checked((int)size)).ToArray();
    }

    internal static byte[] Compile(string entry, string profile, string? source = null, bool largeTable = false)
    {
        var text = Encoding.ASCII.GetBytes(source ?? Source);
        const uint enableUnboundedDescriptorTables = 1u << 20;
        int hr = D3DCompile(text, (nuint)text.Length, "Nex", 0, 0, entry, profile, 0x8000u | (largeTable ? enableUnboundedDescriptorTables : 0), 0, out var code, out var errors);
        try
        {
            if (hr < 0)
                throw new InvalidOperationException(errors == 0 ? $"HLSL {entry}: {hr:X}" : Encoding.UTF8.GetString(Bytes(errors)));
            return Bytes(code);
        }
        finally
        {
            if (errors != 0) Marshal.Release(errors);
            if (code != 0) Marshal.Release(code);
        }
    }

#if NEX_BETA
    private static readonly string Source = SceneResponse.Shader +
#else
    private const string Source =
#endif
    """
    cbuffer Frame : register(b0) { float4 viewport; };
    cbuffer Pose : register(b1) {
        row_major float4x4 modelView;
        row_major float3x4 inverseTranspose;
        float4 ocean; // projected origin, tile height and sea time
        float4 sunPower;
        float4 params0;
        float4 params1;
        float4 incident;
        float4 radiance;
    };
    Texture2D image : register(t0);
    SamplerState sampling : register(s0);
    struct VSOut { float4 pos:SV_POSITION; float4 col:COLOR; float2 uv:TEXCOORD; };
    float4 toClip(float3 p) { return float4(p.xy * viewport.xy + float2(-1,1), 0.5 - p.z * 0.5, 1); }
    VSOut Sprite(float3 p:POSITION, float2 uv:TEXCOORD, float4 c:COLOR) {
        VSOut o; o.pos=toClip(p); o.col=c; o.uv=uv; return o;
    }
    ByteAddressBuffer instanceData : register(t1);
    VSOut LinkedSea(uint index:POSITION, float2 uv:TEXCOORD, float4 c:COLOR) {
        return Sprite(asfloat(instanceData.Load3(index*36)),uv,c);
    }
    VSOut WeatherLines(uint id:SV_InstanceID, uint corner:SV_VertexID) {
        uint k=id*24;
        float4 ends=asfloat(instanceData.Load4(k));
        float2 d=ends.zw-ends.xy;
        float len=length(d);
        float2 off=float2(-d.y,d.x)/max(.001,len)*asfloat(instanceData.Load(k+16))*.5;
        float2 xy=(corner<2?ends.xy:ends.zw)+((corner==0||corner==3)?off:-off);
        uint q=instanceData.Load(k+20);
        float4 c=float4(q&255,(q>>8)&255,(q>>16)&255,q>>24)/255.0;
        return Sprite(float3(len<.001?ends.xy:xy,0),0,c);
    }
    VSOut GlowVS(float3 p:POSITION, float2 uv:TEXCOORD, float4 marker:COLOR, uint id:SV_InstanceID) {
        float4 xywh=asfloat(instanceData.Load4(id*24));
        uint packed=instanceData.Load(id*24+(marker.x>0 ? 16 : 20));
        precise float2 position=xywh.xy+p.xy*xywh.zw;
        VSOut o;
        o.pos=toClip(float3(position,0));
        o.col=float4(packed & 255,(packed >> 8) & 255,(packed >> 16) & 255,packed >> 24)/255.0;
        o.uv=uv;
        return o;
    }
    VSOut FogVS(float3 p:POSITION, float2 uv:TEXCOORD, float4 marker:COLOR, uint id:SV_InstanceID, uint corner:SV_VertexID) {
        float4 xywh=asfloat(instanceData.Load4(id*24));
        uint opacity=(instanceData.Load(id*24+16) >> (corner*8)) & 255;
        precise float2 position=xywh.xy+p.xy*xywh.zw;
        VSOut o;
        o.pos=toClip(float3(position,0));
        o.col=float4(0,0,0,opacity/255.0);
        o.uv=uv;
        return o;
    }
    """ +
#if NEX_BETA
    """
    float4 Surface(VSOut i):SV_Target {
        return i.col * sceneColor(image.Sample(sampling,i.uv),viewport.z,viewport.w);
    }
    """ +
#else
    """
    float4 Surface(VSOut i):SV_Target { return i.col * image.Sample(sampling,i.uv); }
    """ +
#endif
    """
    // Soft cast shadows and the feathered skirt still receive light from
    // the terrain. Stencil tracks just the opaque sprite or atlas coverage.
    float4 Coverage(VSOut i):SV_Target {
        float4 c=image.Sample(sampling,i.uv);
        clip(c.a * i.col.a - .85);
        return 0;
    }
    // Same coverage as VoxelSprite.ShadowPixels. The source always uses point sampling.
    float4 Silhouette(VSOut i):SV_Target {
        float a = image.Sample(sampling,i.uv).a;
        return float4(0,0,0,a > 0 ? i.col.a * (132.0 / 255.0) : 0);
    }
    float4 Screen(VSOut i):SV_Target { return i.col * float4(image.Sample(sampling,float2(i.uv.x,1-i.uv.y)).rgb,1); }
    float skyHash(float2 p) {
        float3 t=frac(p.xyx*float3(.1031,.1030,.0973));
        t+=dot(t,t.yzx+33.33);
        return frac((t.x+t.y)*t.z);
    }
    float skyNoise(float2 p) {
        float2 q=floor(p),f=frac(p);f=f*f*(3-2*f);
        return lerp(lerp(skyHash(q),skyHash(q+float2(1,0)),f.x),
                    lerp(skyHash(q+float2(0,1)),skyHash(q+1),f.x),f.y);
    }
    float lum(float3 c){return dot(c,float3(.235,.68,.085));}
    float4 Sunlight(VSOut i):SV_Target {
        float2 pixel=i.pos.xy;
        float3 c=image.Load(int3(pixel,0)).rgb;
        // Night exposure for the visible molten surface. The input already
        // includes terrain, floating rock, vehicles and the visibility mask.
        // Never reproject an unoccluded terrain texture over the scene.
        [branch] if(sunPower.w<-.5) {
            float2 at=(pixel-params0.xy)*params0.z;
            float zone=1;
            if(params0.z>0) {
                float2 edge=abs(at-float2(-28,64))/float2(723,440);
                zone=1-smoothstep(.92,1,max(edge.x,edge.y));
            }
            float chroma=c.r-c.b;
            float molten=smoothstep(.21,.68,chroma)*smoothstep(.34,.78,c.r);
            float spill=.41*smoothstep(.057,.38,chroma)*smoothstep(.16,.46,c.r)
                       *(1-smoothstep(.55,.94,c.g/max(.001,c.r)));
            float visible=saturate(zone*params0.w*max(molten,spill));
            float3 lit=lerp(sunPower.rgb,1,visible);
            return float4(c*lit+float3(.057,.009,.001)*visible*(1-sunPower.r),1);
        }
        float2 world=(pixel-sunPower.xy)*sunPower.z;
        float2 p=(world-params0.xy)*float2(.0032,.0046);
        float2 q=float2(p.x-.31*p.y,p.y+.38*p.x);
        float f=skyNoise(q)+.51*skyNoise(q*2.22+3)+.24*skyNoise(q*4.8)+.115*skyNoise(q*9.9+13);
        float cloud=smoothstep(.68,1.22,f);
        float sky=cloud*params0.z;
        float shaft=smoothstep(.86,1.37,1.89-f)*params0.w;
        float direct=params1.x, low=params1.y, dawn=params1.z;
        float key=direct*(1-sky);
        float y=lum(c);
        float3 hot=lerp(float3(1.24,1.135,1.015),lerp(float3(1.45,1.18,.875),float3(1.317,1.164,1.15),dawn),low);
        float3 shade=float3(.53,.677,.86);
        float3 light=lerp(1,lerp(shade,hot,1-sky),direct);
        light+=float3(.185,.133,.068)*shaft*direct;
        float3 bounce=float3(.034,.054,.086)*direct*(sky+.38*(1-y));
        // Reinforce sunlit crests on blue-green water.
        float sea=smoothstep(.045,.185,c.b-c.r)*smoothstep(.013,.11,c.g-c.r);
        float shine=smoothstep(.26,.80,y)*sea*key*(.32+shaft);
        float3 color=(c+(y-.42)*.084*direct)*light+bounce;
        float deep=smoothstep(.04,.127,c.b-c.r)*(1-smoothstep(.21,.41,y));
        color+=deep*float3(.018,.053,.075)*(.5+shaft+key)*smoothstep(.01,.11,y);
        color+=float3(.19,.19,.147)*shine;
        color+=float3(.034,.059,.087)*(1-direct)*(1-y)*.63;
        // Soft highlight shoulder retains detail in the snow.
        color=lerp(color,.79+.21*(1-exp(-max(0,color-.79)/.21)),step(.79,color));
        return float4(color*smoothstep(0,.024,y),1);
    }
    float4 CliffLight(VSOut i):SV_Target {
        float4 field=image.Sample(sampling,i.uv);
        float shadow=lerp(field.r,field.g,sunPower.y)*(.21+.79*sunPower.x);
        float rim=field.b*sunPower.x;
        float opacity=saturate(shadow+rim);
        float3 c=(float3(.063,.09,.165)*shadow+float3(1,.82,.56)*rim)/max(.001,opacity);
        return float4(c,opacity);
    }
    float4 Solid(VSOut i):SV_Target { return i.col; }
    float4 materialRamp(int row, float level) {
        int k=min((int)level,30);
        float4 a=image.Load(int3(k,row,0));
        float3 b=image.Load(int3(k+1,row,0)).rgb;
        return float4(lerp(a.rgb,b,level-k)*255,a.a);
    }
    // 保留 VPL 阵营色和接缝遮蔽。昼夜总亮度、天气色调在世界合成时处理一次。
    float3 illuminated(float3 n, float4 paint, int row, out float steel) {
        float3 eye=normalize(float3(1,1,1/1.2247));
        float sky=saturate(.5+.5*n.z);
        float direct=params1.y;
        float ndl=saturate(dot(n,sunPower.xyz));
        float grazing=1-saturate(dot(n,eye));
        float spec=pow(saturate(dot(n,normalize(sunPower.xyz+eye))),8*sunPower.w);
        float3 albedo=paint.rgb*params0.y;
        float3 hemi=lerp(float3(.30,.29,.29),float3(.70,.79,.92),sky);
        float3 key=float3(1.08,1.015,.90)*ndl;
        float3 light=lerp(hemi*1.16,hemi*.81+key*.82,direct)*params0.x/16;
        float level=dot(light,float3(4,9,3));
        // 色阶表已包含单位亮度和阵营重映射。保留部分连续漫反射，让斜面平滑过渡。
        const float vplWeight=.60;
        float4 table=materialRamp(row,clamp(level,0,31));
        steel=table.a;
        float3 base=lerp(albedo*light,table.rgb,vplWeight);
        float reflection=saturate(1-abs(2*dot(n,eye)*n.z-eye.z-.26)*3.5);
        float rim=sky*grazing*grazing*(24+29*direct);
        float3 shine=float3(.77,.89,1)*(rim+reflection*reflection*27);
        shine+=float3(1,.97,.89)*direct*(118*spec+24*ndl*ndl);
        // 降低日照下的亮度和高光，夜间保留暗部细节。局部火光单独叠加。
        float3 c=base*lerp(.94,.835,direct)+paint.a*shine*params0.y*.73/1.5;
        if(any(radiance.rgb>0)) {
            float facing=saturate(dot(n,incident.xyz));
            float spark=pow(saturate(dot(reflect(-incident.xyz,n),eye)),9);
            c+=radiance.rgb*((albedo*.52+36)*facing+spark*paint.a*98);
        }
        c*=1+max(0,params0.z);
        float3 knee=max(0,c-205);
        return floor(c-knee*knee/(knee+50));
    }
    struct ArmorVertex {
        float4 pos : SV_POSITION;
        float4 col : COLOR;
        float4 normalMetal : TEXCOORD0;
        float4 pointAO : TEXCOORD1;
        float filtered : TEXCOORD3;
        float3 water : TEXCOORD2;
    };

    // 反射跟随世界法线，板面细节跟随 HVA 部件的局部坐标。远景不采样细纹。
    float rippleNet(float2 s,float t) {
        s+=.19*sin(s.yx*1.67+t*float2(.73,-.85)+sin(s*1.1-t*.38));
        float2 id=floor(s), f=frac(s);
        float2 nearest=4;
        [unroll] for(int y=-1;y<=1;y++) [unroll] for(int x=-1;x<=1;x++){
            float2 j=float2(x,y);
            float2 n=id+j;
            float2 seed=frac(sin(float2(dot(n,float2(127.1,311.7)),dot(n,float2(269.5,183.3))))*43758.55);
            float2 v=j+.5+.35*sin(t*.88+seed*6.283)-f;
            float dist=dot(v,v);
            nearest=float2(min(nearest.x,dist),min(nearest.y,max(nearest.x,dist)));
        }
        float gap=sqrt(nearest.y)-sqrt(nearest.x);
        return .62*exp(-gap*22)+.38*exp(-gap*6);
    }

    float4 Armor(ArmorVertex i):SV_Target {
        if(params1.x>0 && ocean.z>0) {
            float t=ocean.w;
            float2 q=i.water.xy;
            float z=saturate(i.water.z/1.46);
            float3 n=normalize(i.normalMetal.xyz);
            float open=saturate(.47+.52*n.z+.1*n.y);
            float2 coord=q*3.25+float2(-.10,.14)*t;
            float net=rippleNet(coord,t);
            float sun=.74+.26*sin(dot(q,float2(5.1,6.4))+.83*t+sin(q.x*6-t));
            float top=smoothstep(.08,.30,i.water.z);
            float3 albedo=i.col.rgb;
            float k=dot(albedo,float3(.20,.55,.25));
            float3 pigment=lerp(albedo,k.xxx,.58);
            float3 lit=pigment*float3(.42,.89,.98)*exp(-float3(2.7,1.1,.76)*z);
            lit+=float3(.001,.018,.035)+float3(.005,.041,.051)*open;
            lit+=float3(.44,.81,.83)*net*sun*(.24+.76*open)*exp(-2.0*z)*(.87+1.1*k)*(.48+.52*top);
            float ridge=pow(saturate(1-abs(dot(n,normalize(float3(1,1,.82))))),2);
            float haze=saturate(.15+.85*z);
            lit+=float3(.033,.125,.165)*haze*(.17+open*.42+ridge*.66);
            lit+=float3(.016,.039,.055)*open*(1-z);
            lit=lerp(lit,lit*float3(.80,.84,.87),smoothstep(.66,1,z));
            float angle=dot(q,float2(16,18))+sin(q.x*12+.94*t)*1.55-2*t;
            float radianceBand=sin(angle)*sin(2*angle+q.y*7);
            // The water depth test splits the same mesh at the moving surface.
            // Use the actual depth of each fragment, not the ship's centre.
            if(params1.x>1.5) {
                float depth=max(i.water.z,0);
                float3 transmission=exp(-depth*float3(1.12,.41,.31));
                float3 wet=lerp(albedo,k.xxx,.21)*float3(.62,.91,.99)*transmission;
                wet+=float3(.008,.055,.078)*(1-transmission)*(.58+.42*open);
                wet+=float3(.27,.64,.69)*net*sun*(.18+.70*open)*exp(-1.53*depth);
                float visibility=exp(-.26*depth)*(.84+.14*open+.10*radianceBand);
                return float4(wet,saturate(i.col.a*visibility));
            }
            float a=i.col.a*(.86+.17*radianceBand+.21*open);
            return float4(lit,saturate(a));
        }
        float3 p=i.pointAO.xyz;
        float footprint=max(length(ddx(p)),length(ddy(p)));
        float dx=max(.05,fwidth(p.x));
        float steel=i.normalMetal.w;
        // The moving highlight is evaluated per armour facet. Hull, barrel
        // and turret see the same wave through their own transformed normals.
        [branch] if(params1.x==0 && ocean.x>0) {
            float3 face=i.normalMetal.xyz;
            face*=rsqrt(max(1e-6,dot(face,face)));
            float3 aim=normalize(float3(1,1,.81649));
            float3 dir=incident.xyz;
            float band=.5+.5*sin(dot(p,float3(.142,.123,.077))+ocean.y);
            float lobe=pow(saturate(dot(reflect(-aim,face),dir)),5.6);
            float diffuse=saturate(dot(face,dir));
            float sheen=(.39+.36*band)*lobe+(.21+.23*band)*diffuse;
            float exposure=saturate(ocean.x*sheen*i.pointAO.w)*(1-.36*params1.y);
            float3 heat=float3(1,.294+.078*band,.034);
            i.col.rgb+=heat*exposure*(1-.46*i.col.rgb);
        }
        if(steel < .001) return i.col;
        float3 n=i.normalMetal.xyz;
        n*=rsqrt(max(1e-6,dot(n,n)));
        float3 eye=normalize(float3(1,1,1/1.2247));
        float3 r=reflect(-eye,n);
        float direct=params1.y;
        float ao=i.pointAO.w;
        float facing=saturate(dot(n,eye));
        float fresnel=pow(1-facing,3);
        float peak=saturate(dot(r,sunPower.xyz));
        // Widen reflected bands over reconstructed slopes. Keep the old lobe on untouched faces.
        float widthScale=1+1.35*i.filtered;
        float edge=saturate(1-abs(r.z-.14)*6.5/widthScale);
        float sky=smoothstep(-.20,.58,r.z);
        float strip=saturate(1-abs(r.z-.77)*6.2/widthScale);
        float shadow=saturate(1-abs(r.z+.10)*5.4/widthScale)/widthScale;
        float3 base=i.col.rgb;
        float value=dot(base,float3(.26,.61,.13));
        // 银灰中间调，朝地面的一侧暗，朝天的一侧亮。亮带和暗带相邻，保留原有色阶。
        float3 tint=lerp(float3(.79,.85,.955),float3(1.015,1.01,1.0),sky);
        float env=.69+.33*sky-.21*shadow;
        float exposure=lerp(.58,1,direct);
        float highlight=((.36*edge*edge+.24*strip*strip)/widthScale+.19*fresnel)*exposure;
        highlight+=direct*(.46/(1+.34*i.filtered)*pow(peak,34/(1+.62*i.filtered))+.14*pow(peak,7));
        float3 metal=value*tint*env+float3(.96,.985,1)*highlight*ao*(1-.4*value);
        // 低频滚压纹理，缩小时平滑衰减。
        float grain=sin(dot(p,float3(.24,1.81,.91)))*sin(dot(p,float3(.51,1.17,.37)));
        // 板缝沿局部横截面延伸。用像素覆盖宽度消除远处细线的闪动。
        float join=(frac(p.x/9.0+.5)-.5)*9.0;
        float seam=1-smoothstep(.025,.16+.55*dx,abs(join));
        float lip=1-smoothstep(0,.17+.50*dx,abs(join-.39));
        float fade=(1-smoothstep(.55,1.55,footprint))*saturate(dx*5);
        metal*=1+fade*(.060*grain+.105*lip-.225*seam);
        // 保留附近火光的暖色，最亮处柔和过渡到银白。
        metal+=saturate(base-value)*saturate(radiance.r*2);
        float3 excess=max(0,metal-.75);
        metal-=excess*excess/(excess+.20);
        return float4(lerp(base,metal,steel),i.col.a);
    }

    ArmorVertex ShadeVoxel(float3 p, float3 local, float4 paint, float2 meta, float4x4 view, float3x3 normals) {
        ArmorVertex o;
        float3 px=mul(float4(p,1),view).xyz;
        o.water=0;
        if(params1.x>0 && ocean.z>0) {
            float2 uv=(px.xy-ocean.xy)/ocean.z;
            float2 s=float2(uv.y+uv.x*.5,uv.y-uv.x*.5);
            float t=ocean.w;
            // Undo the depth projection used by TryNavalPose at any resolution.
            float halfHeight=-1.0/viewport.y;
            float plane=px.z*(halfHeight+2048.0)+halfHeight;
            float z=max(0,(px.y-plane)*.75/ocean.z);
            o.water=float3(s,z);
            float a=dot(s,float2(15,18))-.98*t+.87*sin(6*s.x+1.63*t);
            float b=dot(s,float2(-11,7))+.83*t+.67*cos(7*s.y-t);
            float2 bend=float2(.53*sin(a)+sin(b)+.24*sin(3.16*a+t),.58*cos(a)+.44*sin(a+b)+.27*sin(b*2.2+t));
            px.xy+=ocean.z*(.004+.016*saturate(z))*smoothstep(.015,.30,z)*bend;
        }
        o.pos=toClip(px);
        o.filtered=meta.y<0 ? 1.0 : 0.0;
        meta.y=abs(meta.y);
        o.pointAO=float4(p,meta.y);
        float steel=0;
        float3 n=normalize(mul(local,normals));
        float3 color=illuminated(n,paint,(int)meta.x,steel);
        if(params1.x>0 && ocean.z<=0) {
            float lum=floor(dot(color,float3(.25,.5,.25)));
            color=floor(float3(lum/11,17+lum*.4,29+lum*.5));
        }
    """
#if NEX_BETA
    + "\n" + """
        // The fourth radiance component is independent of wind depth and the normal.
        if (radiance.w>0) {
            float w=saturate(radiance.w);
            float l=dot(color,float3(.285,.57,.145));
            float f=pow(1-saturate(dot(n,normalize(float3(1,1,.81649)))),2.7);
            float stripe=smoothstep(102,215,l);
            float3 armor=float3(52+1.45*l+57*f,3+l*.069+42*stripe,7+.079*l+15*stripe);
            armor+=f*float3(24,9,4);
            color=lerp(color,armor,w);
            steel*=1-w*.94;
        }
    """
#endif
    + "\n" + """
        o.normalMetal=float4(n,params1.x>0 ? 0 : steel);
        o.col=float4(floor(color*meta.y)/255,params0.w);
        return o;
    }
    ArmorVertex Voxel(float3 p:POSITION, float3 local:NORMAL, float4 paint:COLOR, float2 meta:TEXCOORD) {
        return ShadeVoxel(p,local,paint,meta,modelView,(float3x3)inverseTranspose);
    }
    ArmorVertex VoxelGroup(float3 p:POSITION, float3 local:NORMAL, float4 paint:COLOR, float2 meta:TEXCOORD, uint id:SV_InstanceID) {
        uint baseOffset=id*112;
        float4x4 view=float4x4(asfloat(instanceData.Load4(baseOffset)),asfloat(instanceData.Load4(baseOffset+16)),
                              asfloat(instanceData.Load4(baseOffset+32)),asfloat(instanceData.Load4(baseOffset+48)));
        float3x3 normals=float3x3(asfloat(instanceData.Load3(baseOffset+64)),asfloat(instanceData.Load3(baseOffset+80)),
                                  asfloat(instanceData.Load3(baseOffset+96)));
        return ShadeVoxel(p,local,paint,meta,view,normals);
    }
    """;
}
