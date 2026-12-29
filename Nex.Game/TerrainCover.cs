#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

// A column of the isometric diamond at horizontal distance u spans
// [x+y+|u|, x+y+2-|u|]. Only the part in front of the actor can hide it.
internal static class TerrainCover
{
    internal static float Lip(float distance, float cellDepth, float height, float actorDepth)
    {
        float u = Abs(distance);
        if (u >= 1 || cellDepth + 2 - u <= actorDepth) return float.PositiveInfinity;
        return Max(actorDepth, cellDepth + u) - height;
    }

    // Same source grid and projection as RangeFlightTerrain. Looking from
    // the near edge to the rear records a horizon for each possible depth.
    internal sealed class Ridge
    {
        const int Size = 256;
        const float Pitch = 8.125f;
        private readonly float[] _top = new float[Size * Size];

        internal Ridge(byte[] dem)
        {
            for (int x = 0; x < Size; ++x)
            {
                float top = float.PositiveInfinity;
                for (int y = Size-1; y >= 0; --y)
                {
                    int k = (y*Size+x)*2;
                    float h = (dem[k]+256*dem[k+1])*(.8660254f/64);
                    if (h > 0) top = Min(top, (y-127.6f)*Pitch*.5f-h);
                    _top[x*Size+y] = top;
                }
            }
        }

        internal float Horizon(float x, float depth)
        {
            float u=x/Pitch+127.6f;
            int col=(int)Floor(u), row=Math.Max(0,(int)Floor(depth*2/Pitch+127.6f)+1);
            if ((uint)col>=Size-1 || row>=Size) return float.PositiveInfinity;
            float a=_top[col*Size+row], b=_top[(col+1)*Size+row];
            if (!float.IsFinite(a) || !float.IsFinite(b)) return u-col<.5f?a:b;
            return float.Lerp(a,b,u-col);
        }
    }
}

internal sealed partial class CalderaLandscape
{
    // One height per native texel; keep open space under arches. Do not
    // retain the full material/lighting buffer after the bake.
    private ushort[]? _coverHeights;
    internal void ClipColumns(List<Vector4> spans, float ox, float oy, float zoom, float depth,
        int left, int right, int top, int bottom)
    {
        if (_coverHeights is not {} heights) return;
        ox+=Anchor.X*zoom; oy+=Anchor.Y*zoom;
        float scale=Anchor.Scale*zoom;
        float x0=ox+Left*scale,y0=oy+Top*scale;
        if (right<=x0 || left>=x0+Width*scale || bottom<=y0 || top>=y0+Height*scale) return;
        int x1=Math.Max(0,(int)Floor((left-x0)/scale)),x2=Math.Min(Width,(int)Ceiling((right-x0)/scale));
        int y1=Math.Max(0,(int)Floor((top-y0)/scale)),y2=Math.Min(Height,(int)Ceiling((bottom-y0)/scale));
        float local=(depth-Anchor.Y)/Anchor.Scale-Top;
        for(int x=x1;x<x2;++x)
        {
            int start=-1;
            int l=(int)Round(x0+x*scale),r=(int)Round(x0+(x+1)*scale);
            if (l>=r) continue;
            for(int y=y1;y<=y2;++y)
            {
                ushort h=y<y2 ? heights[x*Height+y] : (ushort)0;
                if(h!=0 && y+.5f+h/32f>local)
                {
                    if(start<0)start=y;
                    continue;
                }
                if(start<0)continue;
                float a=Round(y0+start*scale),b=Round(y0+y*scale);
                if(b>a)spans.Add(new(l,a,r-l,b-a));
                start=-1;
            }
        }
    }
}

public sealed partial class Ra2Game
{
    private readonly record struct VisibleRidge(float X, float Y, float Scale, float Depth,
        TerrainCover.Ridge Profile, CalderaLandscape? Caldera);
    private readonly List<VisibleRidge> _ridges = new();
    private readonly List<Vector4> _terrainSpans = new();
    private readonly Dictionary<int,List<(int Depth,int Level)>> _rockColumns = new();
    private byte[]? _indexedLevels;
    private float _terrainX,_terrainY;

    // Only the vertical lips are candidates. A slope's shared corners are
    // already accounted for by GroundLevel; it must never clip its occupants.
    private void BeginTerrainCover()
    {
        _ridges.Clear();
        var p = TileToScreen(0,0);
        _terrainX=p.X+30*Zoom;
        _terrainY=p.Y;
        if (ReferenceEquals(_indexedLevels,_tileLevel)) return;
        _rockColumns.Clear();
        _indexedLevels=_tileLevel;
        if (_tileLevel==null || _map==null || _maxTileLevel==0) return;
        foreach(var cell in _map.Tiles)
        {
            int x=cell.X,y=cell.Y;
            int h=TileLevelAtCell(x,y);
            if (h<=0 || _world.TerrainAt(x,y)!=TerrainType.Rock || CellSurface(x,y).Mask!=0) continue;
            if (!_rockColumns.TryGetValue(x-y,out var list))
                _rockColumns.Add(x-y,list=new());
            list.Add((x+y,h));
        }
        foreach (var list in _rockColumns.Values)
            list.Sort(static (a,b)=>a.Depth.CompareTo(b.Depth));
    }

    private void AddRidge(RangeArt art, float x, float y, float scale, float depth, CalderaLandscape? lava=null)
    {
        art.Horizon ??= new TerrainCover.Ridge(art.Heights);
        _ridges.Add(new(x,y,scale,depth,art.Horizon,lava));
    }

    // Merge adjacent columns into integer screen rectangles shared by
    // the depth/stencil pass and the previous-frame hit test.
    private void Span(int x,int y,int w,int h)
    {
        if(w<=0 || h<=0) return;
        if(_terrainSpans.Count>0)
        {
            ref var last=ref CollectionsMarshal.AsSpan(_terrainSpans)[^1];
            if(last.X+last.Z==x && last.Y==y && last.W==h){last.Z+=w;return;}
        }
        _terrainSpans.Add(new(x,y,w,h));
    }

    private void CliffSpans(float x,float y,float ground,int left,int right,int top,int bottom)
    {
        if (_rockColumns.Count==0 || ground>=_maxTileLevel) return;
        float z=Zoom, unit=x+y, step=30*z;
        int u1=(int)Floor((left-_terrainX)/step),u2=(int)Ceiling((right-_terrainX)/step);
        for(int u=u1;u<=u2;u++)
        {
            if(!_rockColumns.TryGetValue(u,out var edges))continue;
            float mid=_terrainX+u*step;
            int first=0, last=edges.Count;
            while(first<last)
            {
                int middle=first+(last-first)/2;
                if (edges[middle].Depth+2<=unit) first=middle+1;
                else last=middle;
            }
            for(int k=first;k<edges.Count;k++)
            {
                var (depth,height)=edges[k];
                if(depth>=unit-ground+_maxTileLevel)break;
                if (height<=ground || depth-height>=unit-ground)continue;
                int l=Math.Max(left,(int)Floor(mid-step)),r=Math.Min(right,(int)Ceiling(mid+step));
                for(int px=l;px<r;++px)
                {
                    float v=TerrainCover.Lip((px+.5f-mid)/step,depth,height,unit);
                    if(v>=unit-ground)continue;
                    int t=Math.Max(top,(int)Ceiling(_terrainY+v*15*z-.5f));
                    Span(px,t,1,bottom-t);
                }
            }
        }
    }

    private bool ClipTerrain(float x,float y,float radius,float above,float below, Unit? actor=null)
    {
        if (_ridges.Count==0 && _rockColumns.Count==0) return false;
        float z=Zoom,ground=GroundLevel(x,y);
        float cx=_terrainX+30*z*(x-y),cy=_terrainY+15*z*(x+y-ground);
        int left=Math.Max(0,(int)Floor(cx-radius*z)),right=Math.Min(Width,(int)Ceiling(cx+radius*z));
        int top=Math.Max(0,(int)Floor(cy-above*z)),bottom=Math.Min(Height,(int)Ceiling(cy+below*z));
        if (right<=left || bottom<=top)return false;
        _terrainSpans.Clear();
        CliffSpans(x,y,ground,left,right,top,bottom);
        foreach(var ridge in _ridges)
        {
            float d=(x+y-ridge.Depth)*15;
            float scale=z*ridge.Scale;
            if (ridge.Caldera is {} lava)
                lava.ClipColumns(_terrainSpans,ridge.X,ridge.Y,z,d,left,right,top,bottom);
            const int half=1040; // half the 256-sample DEM extent
            if (Abs(cx-ridge.X)>half*scale+radius*z || d>half*.5f*ridge.Scale ||
                bottom<ridge.Y-half*scale || top>ridge.Y+half*.5f*scale) continue;
            for(int px=left;px<right;++px)
            {
                float h=ridge.Profile.Horizon((px+.5f-ridge.X)/scale,d/ridge.Scale);
                if(!float.IsFinite(h))continue;
                int t=Math.Max(top,(int)Ceiling(ridge.Y+h*scale-.5f));
                Span(px,t,1,bottom-t);
            }
        }
        if (_terrainSpans.Count==0) return false;
        var spans=CollectionsMarshal.AsSpan(_terrainSpans);
        if(actor!=null)_unitPicks.Occlude(actor,spans);
        Renderer.BeginOcclusion(spans);
        return true;
    }

    private bool ClipSceneItem(in SceneItem item)
    {
        if (_ridges.Count==0 && _rockColumns.Count==0) return false;
        float radius = (item.W+item.H+2)*30;
        return ClipTerrain(item.X+item.W*.5f,item.Y+item.H*.5f,radius,
            radius+120,radius);
    }

    private void DrawTerrainUnit(Unit unit,int slot,bool shadow)
    {
        var (x,y)=unit.RenderPosition(_battleClock.Fraction);
        float r=unit.IsAircraft?160:unit.IsVehicle?96:38;
        float lift=unit.IsAircraft?AircraftHoverLift(unit)/Zoom:
            unit.HasJetpack?unit.Altitude*TileHeight:unit.RenderWindHeight(_battleClock.Fraction);
        bool clipped=ClipTerrain(x,y,r,r+Math.Max(30,lift),r,shadow?null:unit);
        try
        {
            if(shadow)DrawUnitShadow(unit,slot);
            else DrawUnit(unit,slot);
        }
        finally { if(clipped)Renderer.EndOcclusion(); }
    }
}
#endif
