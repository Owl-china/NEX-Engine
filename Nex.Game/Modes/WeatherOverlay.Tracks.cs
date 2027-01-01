#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Nex.Core;
using Nex.Engine;
using static Nex.Engine.SpriteRenderer;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    private SnowImprints? _plainTracks;
    private bool SnowTerrain=>_surfaceWorld?.Climates?.Default.Climate==WeatherClimate.Snow;
    private void ResetTracks()=>_plainTracks=null;

    private static void AdvanceTracks(ref SnowImprints? tracks,bool snow,float cover,float dt,float deposit)
    {
        if(tracks==null)return;
        var style=SnowTrackStyle.Active;
        if(style.Cover(snow,cover)<style.Threshold||!tracks.Matches(style))tracks=null;
        else tracks.Advance(dt,deposit);
    }

    internal Vector2 TrackPoint(float x,float y)=>new((x-_originX)/_zoom,(y-_originY)/(_zoom*GroundSquash));
    internal Vector2 ProjectTrack(Vector2 p)=>new(_originX+p.X*_zoom,_originY+p.Y*(_zoom*GroundSquash));

    // Resolve the contact's actual region, independently of the sky selected
    // by the camera. Permanent snow remains compressible under a clear sky.
    internal SnowImprints? SnowAt(int x,int y,float sx,float sy,int id)
    {
        if(_surfaceWorld is not {} world||!world.IsInside(x,y))return null;
        var style=SnowTrackStyle.Active;
        RegionSurface? area=null;
        if(_areas!=null)
        {
            var region=world.Climates!.At(x,y);
            foreach(var a in _areas)
            {
                if(a.Region==region)area=a;
                else a.Tracks?.Break(id);
            }
        }
        bool snow=area==null?SnowTerrain:area.Region.Climate==WeatherClimate.Snow;
        if(style.Cover(snow,area?.Soil.Cover??_cover)<style.Threshold)return null;
        ref var tracks=ref (area==null?ref _plainTracks:ref area.Tracks);
        if(world.TerrainAt(x,y)==TerrainType.Water||WaterProbe?.Invoke(sx,sy)==true)
        {
            tracks?.Break(id);
            return null;
        }
        return tracks??=new(style);
    }

    private readonly List<Vector4> _trackSpans=new();
    private readonly List<(int Index,int Level,Vector2 Point)> _trackBatch=new();

    // Group visible imprints by contact level, never by the unit's current location.
    // One stencil pass per occupied level, restricted to that batch's screen bounds.
    internal void DrawTracks(SpriteRenderer r,int width,int height,List<(CliffPixels Page,float X,float Y)> faces)
    {
        if(_surfaceWorld==null)return;
        bool cliffs=false;
        foreach(var face in faces)if(face.Page.Solid){cliffs=true;break;}
        var style=SnowTrackStyle.Active;
        if(_areas==null)Draw(_plainTracks,style.Cover(SnowTerrain,_cover));
        else foreach(var area in _areas)Draw(area.Tracks,style.Cover(area.Region.Climate==WeatherClimate.Snow,area.Soil.Cover));

        void Draw(SnowImprints? tracks,float cover)
        {
            if(tracks==null||tracks.Count==0||cover<style.Threshold)return;
            var quality=GraphicsQuality.Active;
            bool rim=quality.SnowRims,detail=quality.SnowTread;
            float radius=style.FootRadius*_zoom;
            _trackBatch.Clear();
            int next=int.MaxValue;
            float left=width,top=height,right=0,bottom=0;
            for(int i=0;i<tracks.Count;i++)
            {
                ref readonly var mark=ref tracks.At(i);
                var point=ProjectTrack(mark.A);
                float margin=(mark.Size.Outer*.6f+style.Pitch+style.FootRadius)*_zoom;
                if(point.X< -margin||point.X>width+margin||point.Y< -margin||point.Y>height+margin)continue;
                if(!cliffs){Stamp(mark,point);continue;}
                int level=(int)MathF.Floor(mark.Lift/SpanY);
                next=Math.Min(next,level);
                _trackBatch.Add((i,level,point));
                left=Math.Min(left,point.X-margin);right=Math.Max(right,point.X+margin);
                top=Math.Min(top,point.Y-margin);bottom=Math.Max(bottom,point.Y+margin);
            }
            while(next<int.MaxValue)
            {
                int level=next;
                next=int.MaxValue;
                _trackSpans.Clear();
                foreach(var face in faces)
                    if(face.Page.Solid)
                        face.Page.Clip(_trackSpans,face.X,face.Y,_zoom,
                            Math.Max(0,(int)MathF.Floor(left)),Math.Max(0,(int)MathF.Floor(top)),
                            Math.Min(width,(int)MathF.Ceiling(right)),Math.Min(height,(int)MathF.Ceiling(bottom)),
                            level,float.NegativeInfinity);
                bool clip=_trackSpans.Count>0;
                if(clip)r.BeginOcclusion(CollectionsMarshal.AsSpan(_trackSpans));
                try
                {
                    foreach(var entry in _trackBatch)
                    {
                        if(entry.Level==level)Stamp(tracks.At(entry.Index),entry.Point);
                        else if(entry.Level>level)next=Math.Min(next,entry.Level);
                    }
                }
                finally {if(clip)r.EndOcclusion();}
            }

            void Stamp(in SnowImprints.Mark mark,Vector2 point)
            {
                float alpha=cover*tracks.Fade(mark.Born)*style.Opacity;
                if(mark.Size==default)
                {
                    // Round in screen space. Do not squash the radius a second time.
                    if(rim)r.FillGlow(point.X,point.Y+radius*.57f,radius*1.32f,radius*1.32f,.96f,.98f,1,alpha*.53f,12);
                    r.AddCircle(point.X,point.Y,radius,radius,.21f,.30f,.39f,alpha*.48f,16);
                    if(rim)r.FillGlow(point.X,point.Y-radius*.18f,radius,radius,.13f,.20f,.28f,alpha*.43f,12);
                    return;
                }
                TirePair(r,mark,point,ProjectTrack(mark.B),alpha,rim,detail);
            }
        }
    }

    private void TirePair(SpriteRenderer r,in SnowImprints.Mark mark,Vector2 a,Vector2 b,float alpha,bool rim,bool detail)
    {
        var scale=new Vector2(_zoom,_zoom*GroundSquash);
        Vector2 ua=mark.SideA*scale,ub=mark.SideB*scale;
        float outer=mark.Size.Outer*.5f,inner=outer-mark.Size.Tire;
        // Sample only in ground space. The highlights must not shimmer as
        // the camera moves, and neither they nor the treads use gameplay RNG.
        static float Grain(Vector2 pos)
        {
            uint x=unchecked((uint)((int)(pos.X*8)*73856093^(int)(pos.Y*8)*19349663));
            x^=x>>13;
            return (x&255)/255f;
        }
        for(int sign=-1;sign<=1;sign+=2)
        {
            var p=a+ua*(inner*sign);var q=a+ua*(outer*sign);
            var s=b+ub*(inner*sign);var t=b+ub*(outer*sign);
            float g=Grain(mark.A+mark.SideA*(outer*sign));
            float h=Grain(mark.B+mark.SideB*(outer*sign));
            // The two end vertices match the following strip, including on a turn.
            uint packed=Tint(.31f,.40f,.49f,alpha*(.24f+.13f*g));
            uint dark=Tint(.23f,.31f,.40f,alpha*(.35f+.16f*h));
            r.DrawGradientQuad(null,0,0,0,0,p,q,t,s,packed,dark);
            if(rim)
            {
                float edge=sign*Math.Min(1.8f,mark.Size.Tire*.22f);
                uint snow=Tint(.98f,.99f,1,alpha*(.24f+.22f*h));
                uint shade=Tint(.18f,.26f,.35f,alpha*.24f);
                r.DrawGradientQuad(null,0,0,0,0,q,t,t+ub*(edge*(.35f+h)),q+ua*(edge*(.35f+g)),snow,0);
                r.DrawGradientQuad(null,0,0,0,0,p,s,s+ub*edge,p+ua*edge,shade,0);
            }
            if(!detail)continue;
            // Offset the halves of each cleat. Leave a little loose snow in
            // the center and vary the shoulder so the ruts read as depressions.
            uint press=Tint(.16f,.24f,.32f,alpha*(.31f+.17f*h));
            uint lift=Tint(.91f,.95f,.99f,alpha*(.18f+.16f*g));
            float cut=.30f+.09f*g;
            var c0=Vector2.Lerp(p,q,.45f);var c1=Vector2.Lerp(s,t,.45f);
            var d0=Vector2.Lerp(p,q,.55f);var d1=Vector2.Lerp(s,t,.55f);
            var v=Vector2.Lerp(p,s,.10f+.07f*g);var w=Vector2.Lerp(c0,c1,.28f);
            var k=Vector2.Lerp(d0,d1,.52f);var l=Vector2.Lerp(q,t,.32f+.06f*h);
            var z=Vector2.Lerp(c0,c1,.28f+cut);var y=Vector2.Lerp(p,s,.10f+cut);
            r.DrawGradientQuad(null,0,0,0,0,v,w,z,y,press,press);
            r.DrawGradientQuad(null,0,0,0,0,k,l,Vector2.Lerp(q,t,.32f+cut),Vector2.Lerp(d0,d1,.52f+cut),press,press);
            r.DrawGradientQuad(null,0,0,0,0,y,z,Vector2.Lerp(z,c1,.38f),Vector2.Lerp(y,s,.21f),lift,0);
        }
    }
}
#endif
