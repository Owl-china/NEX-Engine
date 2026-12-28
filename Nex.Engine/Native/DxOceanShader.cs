#if NEX_BETA
namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    // 对应 SeaWaves.LayerAt、OceanMesh.Project 与 LabFloor 的深海分支。
    // 保留水格顺序，特效格直接复制 CPU 结果，共用一套水面和白沫索引。
    private const string OceanProgram = """
cbuffer OceanParams : register(b0)
{
    float4 waves, wind, clouds, view, phases, batch;
};
ByteAddressBuffer tiles : register(t0);
ByteAddressBuffer carrier : register(t1);
StructuredBuffer<float4> corners : register(t2);
StructuredBuffer<float> sine : register(t3);
StructuredBuffer<float> sky : register(t4);
ByteAddressBuffer extra : register(t5);
RWByteAddressBuffer vertices : register(u0);

float smooth01(float x) { x=saturate(x); return x*x*(3-2*x); }
uint channel(float x) { return (uint)clamp(x,0,255); }
float3 quantize(float3 rgb) { return floor(clamp(rgb,0,255)); }

void writeBed(int target, uint local, float3 xyz, uint packed, float4 layer, uint alpha)
{
    uint dst=(uint)batch.y*36+(target*(uint)batch.z+local)*24;
    vertices.Store3(dst,asuint(xyz));
    vertices.Store2(dst+12,asuint(layer.xy));
    vertices.Store(dst+20,packed|(channel(layer.z*alpha)<<24));
}

[numthreads(64,1,1)]
void ProjectOcean(uint index : SV_DispatchThreadID)
{
    if(index>=(uint)batch.y) return;
    uint tile=index/(uint)batch.z, local=index-tile*(uint)batch.z;
    uint src=tile*56, dst=index*36;
    int4 slots=(int4)asfloat(tiles.Load4(src+32));
    float3 xyz;
    uint alpha;
    float4 ground=0, layer=0;
    if(slots.x>=0)
    {
        uint ptr=(uint)slots.x+local*36;
        uint plane=(uint)slots.x+(uint)batch.z*36+local*16;
        uint4 a=extra.Load4(ptr), b=extra.Load4(ptr+16);
        vertices.Store4(dst,a);
        vertices.Store4(dst+16,b);
        vertices.Store(dst+32,extra.Load(ptr+32));
        xyz=asfloat(a.xyz);
        alpha=b.y>>24;
        if(slots.y>=0) { ground=asfloat(extra.Load4(plane)); plane+=(uint)batch.z*16; }
        if(slots.z>=0) layer=asfloat(extra.Load4(plane));
    }
    else
    {
        float4 pos=asfloat(tiles.Load4(src)), depth4=asfloat(tiles.Load4(src+16));
        int n=(int)batch.x, i=local%(n+1), j=local/(n+1);
        float u=(float)i/n, v=(float)j/n;
        int tx=(int)pos.x, ty=(int)pos.y, stride=(int)view.w;
        int x=tx*16+i*(16/n), y=ty*16+j*(16/n);
        int k=tx+ty*stride;
        float4 bed=lerp(lerp(corners[k],corners[k+1],u),lerp(corners[k+stride],corners[k+stride+1],u),v);
        float depth=lerp(lerp(depth4.x,depth4.y,u),lerp(depth4.z,depth4.w,u),v);
        // Flat interior of an exhibit. The CPU has verified all four corners
        // are past the last shore colour ramp before reusing the depth vector.
        if (slots.x==-2) { bed.x=depth; bed.w=1; depth=18; }
        float d=saturate(bed.x)*smooth01((depth-3.5)*.09);
        uint pitch=16*n;
        uint ptr=((tx*n+i)&(pitch-1))+pitch*((ty*n+j)&(pitch-1));
        ptr*=32;
        uint4 wave=carrier.Load4(ptr);
        float h=asfloat(wave.x), offset=asfloat(wave.y), spec=asfloat(wave.z);
        float4 data=asfloat(carrier.Load4(ptr+16));
        int4 phase=(int4)phases;
        float group=.89+.17*sine[(107*x-151*y-phase.x)&65535]+.105*sine[(57*x+93*y-phase.y)&65535];
        float swell=sine[(241*x-307*y-phase.z)&65535];
        float oblique=sine[(817*x+463*y-phase.w)&65535];
        float fine=sine[(1307*x-2509*y-(int)view.z+(int)(oblique*4500))&65535];
        float ripple=.066*oblique+.021*fine;
        float level=clamp(group*(h+waves.y*(.18*swell+ripple)),-1,1);
        float band=smooth01((d-.104)/.076)+smooth01((d-.29)/.49);
        float height=level+level*((1+.30*band*waves.w)-1);
        float cap=data.y*saturate((group-.52)*1.92+waves.z*(3.6*(level-h)+1.9*ripple));
        float lift=height*.49*view.y, curl=data.z*group*view.y*.083, px=view.y/n;
        float levelY=pos.w+(i+j)*px*.5+curl*.32;
        xyz=float3(pos.z+(i-j)*px-curl,levelY-lift,(levelY+lift/3-wind.z)/(wind.z+2048));
        float2 warp=float2(offset,height);
        float2 uv=(float2((x-y)*2.5,(x+y)*1.25)+warp*(6/waves.x)-float2(0,wind.x))/256;
        float2 foam=(float2((x-y)*4,(x+y)*2)+warp*(3.2/waves.x)-float2(0,wind.y))/512;

        // 与 CPU 一样，在各次调色之间量化到 8 位。
        float3 rgb=float3(wave.w&255,(wave.w>>8)&255,wave.w>>16);
        rgb=quantize(rgb+(.5+19*(height-h)+22*ripple));
        rgb=quantize(rgb*(1-float3(.27,.35,.21)*saturate((depth-4)/10)));
        float deep=smooth01((d-.28)*1.51), clearWater=1-smooth01((d-.021)*6.92);
        float mix=smooth01((depth-3.6)*.27)*(1-.79*smooth01((rgb.g-67)*.016))*(1-.8*saturate(cap));
        float3 tint=rgb*(float3(.57,.85,.91)-float3(.444,.59,.58)*deep)
                  +float3(1,8*(1-deep)+2+21*clearWater,7+11*clearWater);
        rgb=quantize(lerp(rgb,tint,mix));
        if(view.x>0)
        {
            int2 at=(int2)((xyz.xy-clouds.xy)/clouds.z);
            if(all(at>=0)&&at.x<(int)clouds.w&&at.y<(int)view.x)
            {
                float delta=sky[at.x+at.y*(int)clouds.w]*(spec+max(0,data.x-.24)*28);
                if(abs(delta)>=.5) rgb=quantize(rgb+delta*float3(1,.94,.74));
            }
        }
        alpha=255;
        uint color=(uint)rgb.x|((uint)rgb.y<<8)|((uint)rgb.z<<16)|0xff000000u;
        vertices.Store3(dst,asuint(xyz));
        vertices.Store2(dst+12,asuint(uv));
        vertices.Store(dst+20,color);
        vertices.Store2(dst+24,asuint(foam));
        vertices.Store(dst+32,0x00fff8e4u|(channel(cap*255)<<24));

        float2 world=float2(tx-ty+u-v,tx+ty+u+v-(stride-2));
        if(slots.y>=0)
        {
            float cover=smooth01((bed.y-.35)*1.54)*smooth01((depth-1.6)/4.5)*smooth01((-bed.z-1)/10)
                       *(1-smooth01((d-.228)*4.5))*(1-saturate(data.y*1.4));
            ground=float4(world,cover,saturate(d*4.1));
        }
        if(slots.z>=0 && slots.w==39)
        {
            float edge=smooth01((depth-4.5)*.105)*smooth01((bed.z+18)*.16)*(1-smooth01((bed.z-24)*.12));
            layer=float4(world,edge*(1-saturate(data.y))*bed.y,0);
        }
        else if(slots.z>=0)
        {
            float2 site=asfloat(tiles.Load2(src+48));
            float2 coords=saturate(.5+(world-site+.107*(warp+float2(.35,.33)*data.w))/64);
            layer=float4(coords,bed.w*(1-saturate(data.y))*smooth01((depth-1)*.56)*(1-smooth01((d-.60)/.18)),d*255);
        }
    }
    if(slots.y>=0)
        writeBed(slots.y,local,xyz,ground.w<0?255u:channel(ground.w*255)<<16,ground,alpha);
    if(slots.z>=0)
    {
        uint packed=slots.w==39?(uint)layer.w:((uint)(wind.w*64)&65535u)|(channel(layer.w)<<16);
        writeBed(slots.z,local,xyz,packed,layer,alpha);
    }
}
""";
}
#endif
