#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Engine.Native;

internal sealed unsafe partial class DxRenderer
{
    internal bool SupportsVirtualGround { get; private set; }
    internal int TextureSlot(int id) => _images[id].Slot;

    // One projected rectangle per climate. UV is in virtual pages. All physical
    // pages are ordinary fence-retired SRVs, so no tiled-resource tier is required.
    internal void VirtualGround(int table, Vector4 rect, Vector4 region, Vector4 layout,
        Vector4 materials, float zoom)
    {
        Flush();
        _cmd.SetGraphicsRoot32BitConstants(1,layout,0);
        _cmd.SetGraphicsRoot32BitConstants(1,materials,4);
        _cmd.SetGraphicsRoot32BitConstants(1,new Vector4(zoom,_images[table].Tone.Y,0,0),8);
        float x=rect.X,y=rect.Y,r=x+rect.Z,b=y+rect.W;
        float u=region.X,v=region.Y,s=region.Z,t=region.W;
        float slot=TextureSlot(table);
        Quad(GroundBatch,new(x,y,slot,u,v,0),new(r,y,slot,s,v,0),
            new(r,b,slot,s,t,0),new(x,b,slot,u,t,0));
        FlushBatches(Pass.VirtualGround);
    }

    private static readonly string VirtualGroundProgram = SceneResponse.Shader + $$"""
        cbuffer Frame : register(b0) { float4 viewport; };
        cbuffer Terrain : register(b1) { float4 layout; float4 materials; float zoom; float tone; };
        Texture2D pages[{{MaxViews}}] : register(t0,space1);
        struct Tile { float4 pos:SV_POSITION; float2 uv:TEXCOORD; nointerpolation uint slot:TEXCOORD1; };
        Tile VirtualGroundVS(float3 p:POSITION,float2 uv:TEXCOORD,float4 color:COLOR) {
            Tile o; o.pos=float4(p.xy*viewport.xy+float2(-1,1),.5,1);
            o.uv=uv; o.slot=(uint)p.z; return o;
        }
        // Entries store descriptor+1 in RGB (zero = absent). Alpha is metadata.
        uint descriptor(float4 entry) {
            uint3 bytes=(uint3)round(entry.rgb*255);
            return bytes.x+(bytes.y<<8)+(bytes.z<<16);
        }
        float4 readPage(uint index,int2 pos) {
            return pages[NonUniformResourceIndex(index-1)].Load(int3(pos,0));
        }
        float4 rootTap(uint table,int2 cell,uint id,int2 p,int side,int row) {
            int2 adjacent=int2(p.x<0 ? -1 : p.x>=side ? 1 : 0,p.y<0 ? -1 : p.y>=side ? 1 : 0);
            [branch] if(any(adjacent!=0)) {
                float4 entry=pages[table].Load(int3(cell+adjacent*int2(3,1),0));
                uint next=descriptor(entry);
                if(row>0 && (next==0 || entry.a>.5)) return 0;
                if(next) { id=next; p-=adjacent*side; }
                else p=clamp(p,0,side-1);
            }
            float4 c=readPage(id,p+int2(0,row));
            return float4(c.rgb*c.a,c.a);
        }
        float4 baseColor(uint table,int2 cell,uint id,float2 uv,int side,int row) {
            float2 at=uv*side-.5, f=frac(at);
            int2 p=(int2)floor(at);
            float4 top=lerp(rootTap(table,cell,id,p,side,row),rootTap(table,cell,id,p+int2(1,0),side,row),f.x);
            float4 bot=lerp(rootTap(table,cell,id,p+int2(0,1),side,row),rootTap(table,cell,id,p+1,side,row),f.x);
            float4 c=lerp(top,bot,f.y);
            return float4(c.rgb/max(c.a,.0001),c.a);
        }
        float3 material(uint index,int2 xy,int level) {
            return pages[NonUniformResourceIndex(index)].Load(int3(xy>>level,level)).rgb;
        }
        float3 mixSoil(int2 xy,int level,float3 weight) {
            float3 c=material((uint)materials.x,xy,level);
            c=lerp(c,material((uint)materials.y,xy,level),weight.y);
            c=lerp(c,material((uint)materials.z,xy,level),weight.z);
            return lerp(c,material((uint)materials.w,xy,level),weight.x);
        }
        float4 terrainColor(Tile i) {
            int2 key=(int2)floor(i.uv);
            int2 cell=(key-(int2)layout.xy)*int2(3,1);
            float4 entry=pages[i.slot].Load(int3(cell,0));
            uint baseId=descriptor(entry);
            if (!baseId) return 0;
            float2 uv=frac(i.uv);
            float4 color=baseColor(i.slot,cell,baseId,uv,(int)layout.z,0);
            [branch] if(entry.a<.5 && color.a>0) {
                // Match the original alpha exactly. Packed RGB is valid only
                // on the natural face, tapering out across its contact band.
                float4 nativeFace=baseColor(i.slot,cell,baseId,uv,256,(int)layout.z);
                color.rgb=lerp(color.rgb,nativeFace.rgb,nativeFace.a);
            }
            if (color.a==0 || zoom<=1) return color;
            float4 control=pages[i.slot].Load(int3(cell+int2(1,0),0));
            uint controlId=descriptor(control);
            if (controlId) {
                float4 w=readPage(controlId,(int2)(uv*64));
                int2 xy=(int2)floor(i.uv*1024) & int2(2047,1023);
                int lod=layout.w>2 && zoom>2 ? 0 : 1;
                // Add only the detail band missing from the resident projected albedo.
                float3 fine=mixSoil(xy,1,w.rgb);
                if(lod==0) fine=lerp(fine,mixSoil(xy,0,w.rgb),saturate((zoom-2)*.5));
                float3 diff=fine-mixSoil(xy,2,w.rgb);
                color.rgb+=clamp(diff,-.14,.14)*(.65*w.a*saturate(zoom-1));
            }
            float4 leaf=pages[i.slot].Load(int3(cell+int2(2,0),0));
            uint leafId=descriptor(leaf);
            if(leafId) {
                int2 pos=(int2)(uv*(256*layout.w));
                float4 detail=readPage(leafId,pos);
                // Opposite subpixels cancel in pairs. Do not change the silhouette,
                // low frequencies or coverage even while a page enters/leaves the pool.
                float4 opposite=readPage(leafId,pos ^ int2(1,1));
                float gain=leaf.a*saturate(zoom-1)*detail.a*opposite.a;
                float3 band=detail.rgb-opposite.rgb;
                float contrast=max(abs(band.r),max(abs(band.g),abs(band.b)));
                gain*=smoothstep(.04,.12,contrast);
                color.rgb+=clamp(band*.5,-.03,.03)*gain;
            }
            return saturate(color);
        }
        float4 VirtualGroundPS(Tile i):SV_Target {
            return groundColor(terrainColor(i),tone);
        }
        """;
}
#endif
