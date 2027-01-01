#if NEX_BETA
using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    internal InlandField? Fresh;
    private InlandField? _visibleFresh;
    internal InlandField? ActiveFresh => Laboratory is not {} lab || lab.Optics && (lab.BasicInland || lab.ViewStage>0)
        ? Fresh : null;
    internal bool MappedSurface;
    private bool CombinedWater => Laboratory?.SinglePass ?? MappedSurface;
    internal void ReleaseInland()
    {
        Fresh?.GravelMap?.Dispose();
        Fresh=_visibleFresh=null;
        MappedSurface=false;
    }

    internal sealed partial class LabFloor
    {
        internal bool BasicInland;
    }

    // All ordinary breakers are pale blue (B=255). Inland water uses the two foam
    // colour bytes for signed velocity and B for seawater fraction. We keep the same
    // 36-byte vertex, triangle indices, projected Z, interaction mask and draw order.
    internal static uint PackCurrent(Vector4 flow,uint foam) =>
        Channel(128f+63*flow.X) | Channel(128f+63*flow.Y)<<8 |
        Channel(.5f+255f*(1-flow.W))<<16 | foam<<24;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float BankDistance(WaterTile tile,Shoreline.Point edge,float depth)
    {
        float inside=tile.OnBank || tile.Kind==WaterKind.None ? float.Lerp(-1.24f,depth+.51f,edge.WetBase) : depth+.51f;
        return float.Lerp(inside,edge.Distance,edge.Weight);
    }

    internal static float FreshOpacity(float d,Shoreline.Point edge)
    {
        float film=Smooth((d+.50f)*1.87f);
        if(edge.Wall<=0) return film;
        // The same clipped sample as the ordinary water pass. Never tint the top of a quay.
        return float.Lerp(film,Smooth((edge.Water-.24f)*2.35f),edge.Wall);
    }

    // Used when the optional combined shader is unavailable. Preserve water and
    // banks even on this path. The short-wave texture remains in its original slot.
    internal static uint BaseFresh(float d,float kind,bool dry,float noise,bool city=false)
    {
        if(city && kind>.13f)
        {
            var tone=new Vector3(30,78,77)+new Vector3(17,12,4)*(1-Smooth(d*.28f))+new Vector3(9*noise);
            return Pack(tone.X*1.16f,tone.Y*1.16f,tone.Z*1.16f);
        }
        if(city)
        {
            float pool=Smooth((d-.015f)/1.175f);
            var tone=Vector3.Lerp(new(62,84,70),new(29,55,63),pool)+new Vector3(noise*12);
            return Pack(tone.X,tone.Y,tone.Z);
        }
        float bottom=Smooth((d-.04f)/float.Lerp(7,2.1f,kind));
        float edge=Smooth(d*1.15f);
        var mud=dry ? new Vector3(141,127,94) : new Vector3(101,107,81);
        var mid=dry ? new Vector3(67,121,111) : new Vector3(58,105,99);
        var dark=dry ? new Vector3(36,80,81) : new Vector3(30,69,76);
        var c=Vector3.Lerp(mud,Vector3.Lerp(mid,dark,bottom*(1-.52f*kind)),edge);
        c*=1.15f;
        c+=new Vector3(noise*(19-12*bottom));
        return Pack(c.X,c.Y,c.Z);
    }

    // DxLabWater packs sand in RG only on the pure freshwater side. Blend
    // that contribution back to the ordinary lake bed at a mixed boundary.
    // Use distance to the neighbouring cell, not a per-cell corner average:
    // even a one-cell sand bar keeps its original centre at every mesh LOD.
    private int LakeBoundary(in PatchInput input,in InlandField.Reach reach,bool enhanced,Vector4 sand)
    {
        if(!enhanced || sand==Vector4.Zero || Laboratory!=null || input.QuaySlant!=0 ||
           _visibleFresh is not { Urban:false } field || !reach.Active || !InlandField.Still(reach))return 0;
        return field.MixedBanks(input.X,input.Y);
    }

    private static float LakeSand(int banks,float u,float v,float wall)
    {
        if(banks==0 || wall>0)return 1;
        // Three rows of three bits, centred on this tile. For a mixed tile
        // only its fully fresh endpoints reach this helper.
        int col=u<.5f ? 0 : 2, row=v<.5f ? 0 : 6;
        float x=MathF.Abs(2*u-1), y=MathF.Abs(2*v-1);
        float fade=(banks & (1<<4))!=0 ? 1 : 0;
        if((banks & (1<<(3+col)))!=0)fade=MathF.Max(fade,x);
        if((banks & (1<<(row+1)))!=0)fade=MathF.Max(fade,y);
        if((banks & (1<<(row+col)))!=0)fade=MathF.Max(fade,MathF.Min(x,y));
        return Smooth(1-fade);
    }

    // The last vertex of a mixed strip is also the first one of a pure river.
    // Both paths must agree on UVs, wall coverage and wake lighting there.
    private WaterVertex FreshVertex(bool enhanced,bool dry,float time,float run,int x,int y,
        float xx,float yy,float z,float glimmer,float damp,float wall,float d,Vector4 flow,uint alpha,uint crest,float cover)
    {
        int p=SeaWaves.Index(x,y);
        // B remains zero, the existing marker for pure inland vertices.
        if(enhanced)
        {
            uint bed=cover>0 ? Channel(255*cover)|(Channel(128+87*BedRelief(p))<<8) : 0;
            return new(xx,yy,z,glimmer*damp,wall,alpha|bed,d,flow.Z,PackCurrent(flow,crest));
        }
        uint rgb=BaseFresh(d,flow.Z,dry,_bed[SeaWaves.Index(x,y)]+glimmer,_visibleFresh?.Urban==true);
        if(cover>0)rgb=SandLight(rgb,cover,BedRelief(p),glimmer*18,optics.Cold);
        float u=((x-y)*2.5f-run*flow.X)/DetailSize;
        float v=((x+y)*1.25f-.5f*run*flow.Y-.72f*time)/DetailSize;
        return new(xx,yy,z,u,v,rgb|alpha,u,v,0x00fff8e4u|(crest<<24));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ProjectFresh(int slot,in PatchInput input,in InlandField.Reach reach,
        ReadOnlySpan<int> nearby,WakeField.Patch? wake,Vector4 sandCorners)
    {
        var lab=Laboratory;
        var (sea,tx,ty,topX,topY,size,tile,shore)=input;
        int n=_resolution,step=Steps/n,first=slot*_grid.VerticesPerTile,vertex=first;
        if(lab!=null) lab.Id[slot]=0;
        _habitats[slot]=0;
        _offshore[slot]=false;
        _groundVisible[slot]=false;
        bool enhanced=CombinedWater,cap=false;
        int banks=LakeBoundary(input,reach,enhanced,sandCorners);
        float inv=1f/n,scale=size*inv,invZ=1/(_center+2048f);
        // The two-layer fallback has a single UV set. Limit local shear
        // even after long sessions and let the constant drift wrap naturally.
        float run=enhanced ? 0 : 5f*MathF.Sin(sea.Time*1.8f);
        bool dry=lab!=null ? tx-ty<=WeatherLabMap.West : _visibleFresh?.Desert==true;
        for(int j=0;j<=n;j++)
        {
            float b=j*inv;
            var left=Vector4.Lerp(reach.A,reach.C,b);
            var right=Vector4.Lerp(reach.B,reach.D,b);
            int y=ty*Steps+j*step;
            for(int i=0;i<=n;i++)
            {
                float a=i*inv;
                var flow=Vector4.Lerp(left,right,a);
                int x=tx*Steps+i*step;
                int p=SeaWaves.Index(x,y);
                float depth=tile.Depth(a,b);
                var edge=shore==null ? default : shore[(j*(Steps+1)+i)*step];
                float d=BankDistance(tile,edge,depth);
                float wet=FreshOpacity(d,edge);
                float xx=topX+(i-j)*scale;
                float level=topY+(i+j)*scale*.5f;
                float damp=Saturate(d*1.25f);
                float impulse=0,foam=0,glimmer=0;
                if (wake!=null)
                {
                    var w=wake.Sample(a,b);
                    impulse=w.Height+.05f*w.Ripple+w.Bow.Z/SeaWaves.HeightScale;
                    glimmer=w.Ripple*.55f+.36f*w.Height;
                    foam=w.Foam;
                }
                if(nearby.Length!=0)
                {
                    var wave=Disturbance(new(tx+a,ty+b),nearby,_bed[p]);
                    impulse+=wave.Lift;
                    foam=MathF.Max(foam,wave.Foam);
                    glimmer+=wave.Light;
                }
                // A swell on one side of a retaining wall opens a subpixel crack at
                // its shared edge. Only local displacements lift inland surfaces.
                float lift=impulse*SeaWaves.HeightScale*size*damp;
                float z=(level+lift/3-_center)*invZ;
                uint alpha=Channel(wet*255f)<<24;
                uint crest=Channel(foam*damp*wet*255f);
                _vertices[vertex++]=FreshVertex(enhanced,dry,sea.Time,run,x,y,xx,level-lift,z,
                    glimmer,damp,edge.Wall,d,flow,alpha,crest,
                    LakeWeight(sandCorners,a,b)*(1-edge.Wall)*LakeSand(banks,a,b,edge.Wall));
                cap|=!enhanced && crest!=0;
            }
        }
        // No marine strata underneath a freshwater cell. In a mixed compute batch
        // this also saves the scan and the entire second vertex stream.
        if (_gpuFrame) PackSpecial(slot,noGround:true);
        else if(!_onlyInland && lab is { Optics:true }) Array.Clear(lab.Ground,first,_grid.VerticesPerTile);
        if(!_gpuCaps)_capLengths[slot]=cap ? CollectCaps(slot,n) : 0;
    }

    // Only the small brackish strip needs both projection models. The endpoint
    // follows the sea exactly, including Z, surf, light, local wakes and coast masks.
    private void MixEstuary(int slot,in PatchInput input,in InlandField.Reach reach,WakeField.Patch? wake,
        ReadOnlySpan<int> nearby,Vector4 sandCorners)
    {
        int n=_resolution,step=Steps/n,k=slot*_grid.VerticesPerTile;
        var lab=Laboratory;
        bool enhanced=CombinedWater;
        var (sea,tx,ty,topX,topY,size,tile,shore)=input;
        int habitat=_habitats[slot];
        int banks=LakeBoundary(input,reach,enhanced,sandCorners);
        float run=enhanced ? 0 : 5f*MathF.Sin(sea.Time*1.8f);
        bool dry=lab!=null ? tx-ty<=WeatherLabMap.West : _visibleFresh?.Desert==true;
        for(int j=0;j<=n;j++)
        for(int i=0;i<=n;i++,k++)
        {
            float a=i/(float)n,b=j/(float)n;
            var flow=reach.Sample(a,b);
            float m=flow.W;
            if(m<=0)continue;
            var edge=shore==null ? default : shore[(j*(Steps+1)+i)*step];
            float d=BankDistance(tile,edge,tile.Depth(a,b)), wet=FreshOpacity(d,edge);
            int p=SeaWaves.Index(tx*Steps+i*step,ty*Steps+j*step);
            var w=wake?.Sample(a,b)??default;
            float damp=Saturate(d*1.25f);
            var disturb=nearby.Length>0 ? Disturbance(new(tx+a,ty+b),nearby,_bed[p]) : default;
            float lift=((w.Height+.05f*w.Ripple+disturb.Lift)*SeaWaves.HeightScale+w.Bow.Z)*size*damp;
            float level=topY+(i+j)*(size/n)*.5f;
            ref var v=ref _vertices[k];
            uint alpha=Channel(float.Lerp(v.Color>>24,255*wet,m));
            uint cap=Channel(float.Lerp(v.FoamColor>>24,255*MathF.Max(w.Foam,disturb.Foam)*damp*wet,m));
            float glimmer=w.Ripple*.55f+.36f*w.Height+disturb.Light;
            if(m>=1)
            {
                v=FreshVertex(enhanced,dry,sea.Time,run,tx*Steps+i*step,ty*Steps+j*step,
                    topX+(i-j)*(size/n),level-lift,(level+lift/3-_center)/(_center+2048),
                    glimmer,damp,edge.Wall,d,flow,alpha<<24,cap,
                    LakeWeight(sandCorners,a,b)*(1-edge.Wall)*LakeSand(banks,a,b,edge.Wall));
            }
            else
            {
                var color=v.Color&0xffffff;
                if(!enhanced)
                {
                    var c=BaseFresh(d,flow.Z,dry,_bed[p]+glimmer,_visibleFresh?.Urban==true);
                    float cover=LakeWeight(sandCorners,a,b)*(1-edge.Wall);
                    if(cover>0)c=SandLight(c,cover,BedRelief(p),glimmer*18,optics.Cold);
                    color=Pack(float.Lerp(color&255,c&255,m),float.Lerp((color>>8)&255,(c>>8)&255,m),
                        float.Lerp(color>>16,c>>16,m));
                }
                v=new(float.Lerp(v.X,topX+(i-j)*(size/n),m),float.Lerp(v.Y,level-lift,m),
                    float.Lerp(v.Z,(level+lift/3-_center)/(_center+2048),m),v.U,v.V,color|alpha<<24,
                    enhanced ? d : v.FoamU,enhanced ? flow.Z : v.FoamV,
                    enhanced ? PackCurrent(flow,cap) : 0x00fff8e4u|cap<<24);
            }
            // Fade the existing marine layers with the same weight as the bed.
            if(lab is {Optics:true})lab.Ground[k].Z*=1-m;
            if ((habitat&(3|RockLayer))!=0)
            {
                _groundLayer[k].Z*=1-m;
                _groundLayer[k].W*=1-m;
            }
            if ((habitat&4)!=0) _wallLayer[k].Z*=1-m;
            if ((habitat&8)!=0) _openingLayer[k].Z*=1-m;
            if ((habitat&16)!=0) _iceLayer[k].Z*=1-m;
        }
    }
}

internal sealed partial class InlandField
{
    // Drainage assigns type zero to still basins and a positive type to rivers.
    internal static bool Still(in Reach r) => r.A.Z==0 && r.B.Z==0 && r.C.Z==0 && r.D.Z==0;

    internal int MixedBanks(int x,int y)
    {
        if(!_mixed)return 0;
        int mask=0;
        for(int j=0;j<3;j++)
        for(int i=0;i<3;i++)
        {
            int u=x+i-1,v=y+j-1;
            if((uint)u<_size && (uint)v<_size && Get(u,v) is { Active:true, Full:false } r && Still(r))
                mask|=1<<(3*j+i);
        }
        return mask;
    }
}
#endif
