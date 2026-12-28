#if NEX_BETA
using System;
using System.Numerics;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace Nex.Engine
{
    public sealed partial class SpriteRenderer
    {
        public bool DrawAsh<T>(T[] samples, byte[] heights, Vector4[] bands, Vector4 view,
            Vector4 light, int count, int seed, int emitted) where T:unmanaged =>
            DrawList.Ash(samples, heights, bands, view, light, count, seed, emitted);
    }
}

namespace Nex.Engine.Native
{
    internal sealed unsafe partial class DxRenderer
    {
        // Each group writes a separate ordered command. No atomic append across
        // groups: transparent particles must keep their original painter order.
        private const int BatchLanes = 128, MaxGroups = 256;
        private const string CompactProgram = """
            cbuffer Params : register(b0) { float4 view, light, info; };
            ByteAddressBuffer inputData : register(t0);
            ByteAddressBuffer dem : register(t1);
            ByteAddressBuffer bands : register(t2);
            RWByteAddressBuffer outputData : register(u0);
            RWByteAddressBuffer args : register(u1);
            groupshared uint sums[128];
            uint prefix(uint lane, uint keep) {
                sums[lane]=keep;
                GroupMemoryBarrierWithGroupSync();
                [unroll] for(uint d=1;d<128;d*=2) {
                    uint extra=lane>=d?sums[max(lane,d)-d]:0;
                    GroupMemoryBarrierWithGroupSync();
                    sums[lane]+=extra;
                    GroupMemoryBarrierWithGroupSync();
                }
                return sums[lane]-keep;
            }
            uint color(float4 v) {
                uint4 c=(uint4)clamp(v*255+.5,0,255);
                return c.x|(c.y<<8)|(c.z<<16)|(c.w<<24);
            }
            void vertex(uint p,float2 xy,uint c) {
                outputData.Store4(p,uint4(asuint(xy),0,0));
                outputData.Store2(p+16,uint2(0,c));
            }
            float elev(uint k) { return (dem.Load((k>>1)*4)>>((k&1)*16))&65535; }
            float ground(float x,float y) {
                float2 uv=128+float2(x,y)/8.125;
                if(any(uv<0)||any(uv>=255))return y*.5;
                uint k=(uint)uv.x+256*(uint)uv.y;
                float2 f=frac(uv);
                return y*.5-.8660254*lerp(lerp(elev(k),elev(k+1),f.x),lerp(elev(k+256),elev(k+257),f.x),f.y)/64;
            }
            float curve(float x) { x=saturate(x);return x*x*(3-2*x); }
            [numthreads(128,1,1)]
            void Fallout(uint3 tid:SV_DispatchThreadID,uint lane:SV_GroupIndex,uint3 group:SV_GroupID) {
                uint i=tid.x,b=(i*7)&15,baseAddr=40*((i+(uint)info.y)&8191);
                float4 r=asfloat(inputData.Load4(baseAddr)),s=asfloat(inputData.Load4(baseAddr+16));
                float2 jk=asfloat(inputData.Load2(baseAddr+32));
                float4 origin=asfloat(bands.Load4(32*b)),air=asfloat(bands.Load4(32*b+16));
                float age=origin.z,heavy=r.x*r.x;
                float p=age/(view.w*(.97-.52*heavy-.09*r.y));
                float fall=(p-.094)/.906,spread=curve(p*1.2);
                float sn,cs; sincos(age*(1.7+s.x*1.5)+jk.y*6.28318530718,sn,cs);
                float2 drift=air.xy*(.78+.56*r.w-.45*heavy);
                float dx=origin.x+drift.x+(r.z-.5)*(350+1250*spread)+sn*(7+13*r.w)+(origin.w+11*cs)*spread;
                float foot=drift.y*2+128+1110*s.y;
                float dy=lerp(origin.y-231-jk.x*220+drift.y,foot*.5,fall*(.81+.19*fall))+cs*7+sn*9*jk.y;
                float2 pos=view.xy+float2(dx,dy)*view.z;
                float fade=curve(fall*5.3)*curve((1-p)*7.8);
                if(dy>origin.y-160)fade*=curve((ground(dx,foot)-dy)/58);
                float shield=curve((abs(dx-origin.x)+abs(dy-origin.y)-58)/248);
                float a=min(.96,light.x*fade*(.54+.42*s.w)*(.39+.61*shield));
                uint keep=(i<info.x && b<info.z && p>=.094 && p<1 && all(pos>=-6) && all(pos<=float2(light.w,info.w)) && a>=.018)?1:0;
                uint slot=prefix(lane,keep);
                if(lane==0) {
                    args.Store4(20*group.x,uint4(sums[127]*6,1,0,group.x*512));
                    args.Store(20*group.x+16,0);
                }
                if(!keep)return;
                float radius=max(.79+heavy*.81,min(3.95,view.z*(.73+1.64*heavy+.37*r.y)));
                float w=radius*(.69+.54*abs(sn)),h=radius*(.61+.67*abs(cs)),shear=.48*w*cs;
                float tone=s.z<.58?.088+.205*r.w:.39+.34*s.x+.12*light.y;
                float lum=tone+.075+.085*r.z;
                uint hi=color(float4(lum+.12*light.z,lum*.97,lum*(.89-.28*light.z),a));
                uint lo=color(float4(tone*float3(.69,.64,.60),a*.94));
                uint at=(group.x*128+slot)*96;
                vertex(at,pos+float2(-w+shear,-h*.28),hi);
                vertex(at+24,pos+float2(w*.57+shear,-h),hi);
                vertex(at+48,pos+float2(w-shear,h*.36),lo);
                vertex(at+72,pos+float2(-w*.31-shear,h),lo);
            }
            [numthreads(128,1,1)]
            void CullModels(uint lane:SV_GroupIndex) {
                uint src=112*min(lane,(uint)info.x-1);
                float2 x=asfloat(inputData.Load2(src)),y=asfloat(inputData.Load2(src+16));
                float2 z=asfloat(inputData.Load2(src+32)),t=asfloat(inputData.Load2(src+48));
                precise float2 c=view.x*x+view.y*y+view.z*z+t;
                precise float2 d=abs(x)*light.x+abs(y)*light.y+abs(z)*light.z+1;
                uint keep=(lane<info.x && all(c+d>=0) && all(c-d<=info.zw))?1:0;
                uint dst=112*prefix(lane,keep);
                if(lane==0) { args.Store4(0,uint4((uint)info.y,sums[127],0,0));args.Store(16,0); }
                if(keep) for(uint j=0;j<112;j+=16)outputData.Store4(dst+j,inputData.Load4(src+j));
            }
            """;

        private ID3D12RootSignature? _compactRoot;
        private ID3D12CommandSignature? _indexed;
        private ID3D12PipelineState? _ashCompute, _modelCompute;
        private ID3D12Resource? _compactData, _compactArgs, _ashFaces, _ashSeeds;
        private bool _compactOff = Environment.GetEnvironmentVariable("NEX_GPU_COMPACT")=="0";
        private const ResourceStates CompactRead=ResourceStates.VertexAndConstantBuffer|ResourceStates.NonPixelShaderResource;

        private bool PrepareCompact()
        {
            if (_compactOff) return false;
            if (_indexed!=null) return true;
            try
            {
                var layout=new RootSignatureDescription(RootSignatureFlags.None,[
                    new(new RootConstants(0,0,12),ShaderVisibility.All),
                    new(RootParameterType.ShaderResourceView,new RootDescriptor(0,0),ShaderVisibility.All),
                    new(RootParameterType.ShaderResourceView,new RootDescriptor(1,0),ShaderVisibility.All),
                    new(RootParameterType.ShaderResourceView,new RootDescriptor(2,0),ShaderVisibility.All),
                    new(RootParameterType.UnorderedAccessView,new RootDescriptor(0,0),ShaderVisibility.All),
                    new(RootParameterType.UnorderedAccessView,new RootDescriptor(1,0),ShaderVisibility.All)]);
                _compactRoot=Own(_device.CreateRootSignature(in layout,RootSignatureVersion.Version1));
                ID3D12PipelineState Create(string entry) => Own(_device.CreateComputePipelineState(
                    new ComputePipelineStateDescription {RootSignature=_compactRoot,
                        ComputeShader=DxShaders.Compile(entry,"cs_5_1",CompactProgram)}));
                _ashCompute=Create("Fallout");
                _modelCompute=Create("CullModels");
                _compactData=Own(_device.CreateCommittedResource(HeapType.Default,
                    ResourceDescription.Buffer(MaxGroups*BatchLanes*96,ResourceFlags.AllowUnorderedAccess),CompactRead));
                _compactArgs=Own(_device.CreateCommittedResource(HeapType.Default,
                    ResourceDescription.Buffer(MaxGroups*20,ResourceFlags.AllowUnorderedAccess),ResourceStates.IndirectArgument));
                var desc=new CommandSignatureDescription(20,[new IndirectArgumentDescription {Type=IndirectArgumentType.DrawIndexed}]);
                _indexed=Own(_device.CreateCommandSignature<ID3D12CommandSignature>(desc, null));
                return true;
            }
            catch(Exception ex) when(ex is InvalidOperationException or SharpGen.Runtime.SharpGenException)
            {
                Console.Error.WriteLine($"GPU compaction unavailable: {ex.Message}");
                _compactOff=true;
                return false;
            }
        }

        private void Compact(ID3D12PipelineState state,ulong input,ulong height,ulong bands,
            Vector4 view,Vector4 light,Vector4 info,uint groups)
        {
            _cmd.ResourceBarrierTransition(_compactData!,CompactRead,ResourceStates.UnorderedAccess);
            _cmd.ResourceBarrierTransition(_compactArgs!,ResourceStates.IndirectArgument,ResourceStates.UnorderedAccess);
            _cmd.SetComputeRootSignature(_compactRoot!);
            _cmd.SetPipelineState(state);
            _bound=null;
            _cmd.SetComputeRoot32BitConstants(0,view,0);
            _cmd.SetComputeRoot32BitConstants(0,light,4);
            _cmd.SetComputeRoot32BitConstants(0,info,8);
            _cmd.SetComputeRootShaderResourceView(1,input);
            _cmd.SetComputeRootShaderResourceView(2,height);
            _cmd.SetComputeRootShaderResourceView(3,bands);
            _cmd.SetComputeRootUnorderedAccessView(4,_compactData!.GPUVirtualAddress);
            _cmd.SetComputeRootUnorderedAccessView(5,_compactArgs!.GPUVirtualAddress);
            _cmd.Dispatch(groups,1,1);
            _cmd.ResourceBarrierTransition(_compactData,ResourceStates.UnorderedAccess,CompactRead);
            _cmd.ResourceBarrierTransition(_compactArgs,ResourceStates.UnorderedAccess,ResourceStates.IndirectArgument);
        }

        internal bool Ash<T>(T[] samples, byte[] heights,Vector4[] bands,Vector4 view,Vector4 light,
            int count,int seed,int emitted) where T:unmanaged
        {
            if (_windWriting || _windDebris || count<256 || count>BatchLanes*MaxGroups || heights.Length<131072 ||
                (uint)emitted>16 || (uint)seed>=8192 || sizeof(T)!=40 || samples.Length!=8192 || bands.Length<32 || !PrepareCompact()) return false;
            Flush();
            if (_ashFaces==null)
            {
                int[] faces=new int[BatchLanes*6];
                for(int i=0;i<BatchLanes;i++){
                    int k=i*6,v=i*4;
                    faces[k]=faces[k+3]=v;faces[k+1]=v+1;faces[k+2]=faces[k+4]=v+2;faces[k+5]=v+3;
                }
                _ashFaces=Own(Immutable(faces,ResourceStates.IndexBuffer));
                _ashSeeds=Own(Immutable(samples,ResourceStates.NonPixelShaderResource));
            }
            var dem=Stream(heights,131072,out int h,out _);
            var data=Stream(bands,32,out int b,out _);
            uint groups=(uint)(count+127)/128;
            Compact(_ashCompute!,_ashSeeds!.GPUVirtualAddress,dem.Address+(ulong)h,data.Address+(ulong)b,
                view,light,new(count,seed,emitted,_height+6),groups);
            _cmd.IASetVertexBuffers(0,new VertexBufferView(_compactData!.GPUVirtualAddress,groups*128*96,24));
            _cmd.IASetIndexBuffer(_ashFaces.GPUVirtualAddress,BatchLanes*24,Format.R32_UInt);
            Pipeline(Pass.Solid,BlendMode,SpriteDepth(0));
            _cmd.ExecuteIndirect(_indexed!,groups,_compactArgs!,0,null,0);
            return true;
        }
    }
}
#endif
