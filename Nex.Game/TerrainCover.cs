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

    // One stencil range per pixel column, even where several cliffs project onto it.
    internal static void AddLip(Span<int> tops, int left, int top, float mid, float step,
        float originY, int depth, int height, float actorDepth)
    {
        int first=Math.Max(left,(int)Floor(mid-step)),end=Math.Min(left+tops.Length,(int)Ceiling(mid+step));
        for(int px=first;px<end;px++)
        {
            float v=Lip((px+.5f-mid)/step,depth,height,actorDepth);
            if (!float.IsFinite(v)) continue;
            int y=Math.Max(top,(int)Ceiling(originY+v*step*.5f-.5f));
            tops[px-left]=Math.Min(tops[px-left],y);
        }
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
    private readonly Dictionary<int,List<(int Depth,int Level,bool Contoured)>> _rockColumns = new();
    private byte[]? _indexedLevels;
    private float _terrainX,_terrainY;
    private int[] _cliffTop = [];
    private readonly List<(CliffPixels Page,float X,float Y)> _visibleFaces=new();
    private bool HasTerrainCover => _rockColumns.Count!=0 || _ridges.Count!=0 || _visibleFaces.Count!=0;

    // Only the vertical lips are candidates. A slope's shared corners are
    // already accounted for by GroundLevel; it must never clip its occupants.
    private void BeginTerrainCover()
    {
        _ridges.Clear();
        var p = TileToScreen(0,0);
        _terrainX=p.X+30*Zoom;
        _terrainY=p.Y;
        _visibleFaces.Clear();
        float oy=p.Y+15*Zoom;
        if(_map==null || MixedGround)
        {
            foreach(var view in _groundViews)
                view?.VisibleFaces(_visibleFaces,_terrainX,oy,Zoom,Width,Height);
        }
        else _temperateView?.VisibleFaces(_visibleFaces,_terrainX,oy,Zoom,Width,Height);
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
            // Only replace the coarse lip for a cell registered by this map's cliff renderer.
            bool contoured=_temperateView?.Contoured(x,y)==true;
            if(MixedGround && !contoured)
                foreach(var view in _groundViews)
                    if(view?.Contoured(x,y)==true){contoured=true;break;}
            list.Add((x+y,h,contoured));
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

    private void CliffSpans(float x,float y,float ground,int left,int right,int top,int bottom,bool contours)
    {
        if (_rockColumns.Count==0 || ground>=_maxTileLevel) return;
        float z=Zoom, unit=x+y, step=30*z;
        // 地基、阴影、履带会越过落脚中心。用可见范围下沿作粗筛，前后关系仍由脚点决定。
        float limit=(bottom-_terrainY)/(15*z);
        Span<int> tops=default;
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
                var (depth,height,contoured)=edges[k];
                if(depth>=limit+_maxTileLevel)break;
                if (height<=ground || depth-height>=limit || (contours && contoured))continue;
                if (tops.IsEmpty)
                {
                    if (_cliffTop.Length < right-left) _cliffTop = new int[Width];
                    tops=_cliffTop.AsSpan(0,right-left);
                    tops.Fill(bottom);
                }
                TerrainCover.AddLip(tops,left,top,mid,step,_terrainY,depth,height,unit);
            }
        }
        for(int i=0;i<tops.Length;i++)
            if(tops[i]<bottom)Span(left+i,tops[i],1,bottom-tops[i]);
    }

    private (float Left,float Top,float Right,float Bottom) StructureViewBounds(Structure structure,BuildingArt art)
    {
        var (center,baseY) = StructureAnchor(structure.X,structure.Y,structure.Width,structure.Height,art);
        float radius = (art.CanvasWidth*.5f + TileWidth)*Zoom;
        float left = center-radius, right = center+radius;
        float top = baseY-(art.CanvasHeight+TileHeight)*Zoom, bottom = baseY+TileHeight*Zoom;
        return (left,top,right,bottom);
    }

    private bool ClipTerrain(float x,float y,float radius,float above,float below, IDamageable? actor=null,int deckLevel=-1)
    {
        if (!HasTerrainCover) return false;
        float z=Zoom,ground=deckLevel>=0 ? deckLevel : actor is Structure s
            ? StructureLevel(s.X,s.Y,s.Width,s.Height) : actor is Unit u ? UnitSurfaceLevel(u,x,y) : GroundLevel(x,y);
        float cx=_terrainX+30*z*(x-y),cy=_terrainY+15*z*(x+y-ground);
        int left=Math.Max(0,(int)Floor(cx-radius*z)),right=Math.Min(Width,(int)Ceiling(cx+radius*z));
        int top=Math.Max(0,(int)Floor(cy-above*z)),bottom=Math.Min(Height,(int)Ceiling(cy+below*z));
        // Use the same padded canvas as view culling, avoiding unrelated rock elsewhere in a large search square.
        if(actor is Structure site && _buildingArt.TryGetValue(site.Type,out var art))
        {
            var box=StructureViewBounds(site,art);
            left=Math.Max(0,(int)Floor(box.Left));
            right=Math.Min(Width,(int)Ceiling(box.Right));
            top=Math.Max(0,(int)Floor(box.Top));
            bottom=Math.Min(Height,(int)Ceiling(box.Bottom));
        }
        if (right<=left || bottom<=top)return false;
        _terrainSpans.Clear();
        // 地面物件共用岩壁与台面轮廓。保留未登记地形、旧样式和空中物件的原有纵深判断。
        bool grounded=actor is not Unit { IsAirborne:true } and not Unit { ExternallyLifted:true };
        if(grounded)
            foreach(var face in _visibleFaces)
                face.Page.Clip(_terrainSpans,face.X,face.Y,z,left,top,right,bottom,ground,_terrainY+15*z*(x+y),unit:actor is Unit);
        CliffSpans(x,y,ground,left,right,top,bottom,grounded);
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
        return BeginTerrainClip(spans);
    }

    private bool BeginTerrainClip(ReadOnlySpan<Vector4> spans)
    {
        if (spans.IsEmpty) return false;
        Renderer.BeginOcclusion(spans);
        return true;
    }

    private bool ClipSceneItem(in SceneItem item)
    {
        if (!HasTerrainCover) return false;
        float radius = (item.W+item.H+2)*30;
        return ClipTerrain(item.X+item.W*.5f,item.Y+item.H*.5f,radius,
            radius+120,radius,item.Structure,item.DeckLevel);
    }

    // 统一在地面层准备裁切。主体稍后按场景顺序复用，避免重复搜索、错层或遗漏施工地基。
    private void DrawTerrainFoundation(in SceneItem item, Structure building)
    {
        bool clipped=ClipSceneItem(item);
        try { DrawStructure(building, true); }
        finally { if (clipped) Renderer.EndOcclusion(); }
    }

    // 步兵类也有大画布。按当前动作的锚点和画布扩展范围，不能把露出旧范围的图像留在岩壁上。
    private float FootArtRadius(Unit unit)
    {
        const float minimum=38;
        if (TryGetSequenceArt(InfantryVisual(unit),out var sequence))
        {
            var (action,frame)=SelectSequenceFrame(unit,sequence);
            int dir=SequenceDirection(unit.Facing,sequence.Directions);
            float x=action.AnchorX(frame,dir),y=action.AnchorY(frame,dir);
            float extent=Max(Max(x,action.CellWidth-x),Max(y,action.CellHeight-y));
            return Max(minimum,extent*ShadowScale+(1+Abs(ShadowOffsetX))/Zoom);
        }
        var art=GetArt(unit);
        return Max(minimum,Max(art.CanvasWidth*.5f,art.CanvasHeight)+.5f/Zoom);
    }

    private bool ClipUnitShadow(Unit unit)
    {
        if (!HasTerrainCover) return false;
        var (x,y)=unit.RenderPosition(_battleClock.Fraction);
        float r=unit.IsAircraft?160:unit.IsVehicle?96:FootArtRadius(unit);
        float lift=unit.IsAircraft?AircraftHoverLift(unit)/Zoom:
            unit.HasJetpack?unit.Altitude*TileHeight:unit.RenderWindHeight(_battleClock.Fraction);
        return ClipTerrain(x,y,r,r+Math.Max(30,lift),r,unit);
    }

    // 所有单位先提交地面投影，随后按场景顺序提交本体；二者只需搜索一次崖沿。
    private void DrawTerrainUnit(Unit unit,int slot,bool shadow)
    {
        bool clipped=shadow ? ClipUnitShadow(unit) : BeginTerrainClip(_unitPicks.TerrainSpans(unit));
        try
        {
            if(shadow)DrawUnitShadow(unit,slot);
            else DrawUnit(unit,slot);
        }
        finally { if(clipped)Renderer.EndOcclusion(); }
    }
}
#endif
