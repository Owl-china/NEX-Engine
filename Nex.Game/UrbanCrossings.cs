#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

// Preview fallback. Intact high spans occupy a separate packed layer from the
// TMP piers. The two planes are fixed-size 512 by 512, in 8192-byte LCW chunks.
internal static class UrbanCrossings
{
    const int Row=PackedOverlay.Row;
    internal readonly record struct Deck(int X,int Y,int Level,bool AlongX,int Cells,bool First,bool Last,
        bool PierAfter=false,int Width=3,int Gap=-1);

    internal static byte[]? Plane(MapSection? section) => PackedOverlay.Plane(section);

    internal static List<Deck> Find(MapFile map,TileSetCatalog catalog)
    {
        if(map.OverlayPack==null || map.OverlayDataPack==null)return new();
        var types=Plane(map.OverlayPack);
        if(types==null || (Array.IndexOf(types,(byte)24)<0 && Array.IndexOf(types,(byte)25)<0))return new();
        var frames=Plane(map.OverlayDataPack);
        if(frames==null)return new();
        var heads=new Dictionary<int,int>();
        var valid=new HashSet<int>();
        foreach(var t in map.Tiles)
        {
            if((uint)t.X>=Row || (uint)t.Y>=Row)continue;
            int p=t.Y*Row+t.X;
            valid.Add(p);
            if(catalog.TryResolveTile(t.TileIndex,out var number,out _) &&
                "ovrps".Equals(catalog.GetSet(number)?.FileName,StringComparison.OrdinalIgnoreCase))
                heads[p]=t.Level;
        }
        return Sections(types,frames,heads,valid);
    }

    internal static List<Deck> Sections(byte[] types,byte[] frames,Dictionary<int,int> heads,HashSet<int> valid)
    {
        var result=new List<Deck>();
        // 24/0 and 25/9 are the two intact road directions in the original map pack.
        // Never infer missing/damaged pieces from two facing ramps.
        foreach(var (p,level) in heads)
        for(int dir=0;dir<2;dir++)
        {
            int step=dir==0?1:Row;
            int remaining=Row-1-(dir==0?p%Row:p/Row);
            int length=0;
            while(length<remaining)
            {
                int v=p+(length+1)*step;
                if(types[v]!=24+dir || frames[v]!=(dir==0?0:9) || !valid.Contains(v))break;
                length++;
            }
            if(length==0 || length>=remaining || !heads.TryGetValue(p+(length+1)*step,out int end) ||
                end!=level || types[p]==24+dir)continue;
            int next=p+(length+2)*step;
            bool head=(dir==0?p%Row:p/Row)==0 || types[p-step]!=24+dir;
            bool tail=remaining==length+1 || types[next]!=24+dir;
            // Bounded meshes are shared even on long causeways, without binding
            // their pixel density to the current zoom or viewport.
            for(int offset=0;offset<length;offset+=7)
            {
                int start=p+(offset+1)*step;
                int n=Math.Min(7,length-offset);
                result.Add(new Deck(start%Row-dir,start/Row-1+dir,level,dir==0,n,
                    offset==0 && head,offset+n==length && tail,offset+n==length && !tail));
            }
        }
        return result;
    }
}

public sealed partial class Ra2Game
{
    private readonly List<(MapProp Shadow,BridgeSpan? Owner)> _deckShadows=new();
    private readonly List<(BridgeSpan Span,UrbanCrossings.Deck Part,int Offset,int Index,bool Intact,int Gap)> _bridgePieces=new();
    private readonly Dictionary<UrbanCrossings.Deck,CivicMesh.Sprite> _bridgeMesh=new();
    private int _drawnBridgeVersion;
    private int _bridgeTop;
    private bool _moveFlashDeck;

    // Sample the interpolated feet, including batched vehicle poses, never the
    // water surface of the cell just vacated by the simulation.
    private int UnitDeckLevel(Unit u,float x,float y) =>
        _world.OnBridge(u,x,y) && _world.BridgeAt((int)x,(int)y) is {} deck ? deck.Level : -1;

    // Sort the leading half of a unit above the road at either approach.
    // Its actual feet, slope and picking geometry stay at the sampled surface.
    private int UnitDeckOrder(Unit u,float x,float y)
    {
        if(_world.BridgeVersion==0 || _world.UnderBridge(u))return -1;
        int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
        if(_world.BridgeAt(i,j) is {} deck)return _world.OnBridge(u,x,y)?deck.Level:-1;
        BridgeSpan? End(int a,int b,bool alongX) =>
            _world.BridgeAt(a,b) is {} span && span.AlongX==alongX &&
            _world.OnBridge(u,a,b) && _world.CanStep(i,j,a,b)?span:null;
        var approach=(x>=i+.5f?End(i+1,j,true):null) ?? (x<=i+.5f?End(i-1,j,true):null)
            ?? (y>=j+.5f?End(i,j+1,false):null) ?? (y<=j+.5f?End(i,j-1,false):null);
        return approach?.Level ?? -1;
    }

    private float UnitSurfaceLevel(Unit u,float x,float y)
    {
        int level=UnitDeckLevel(u,x,y);
        return level>=0 ? level : GroundLevel(x,y);
    }

    private float UnitSurfaceLift(Unit u,float x,float y) => UnitSurfaceLevel(u,x,y)*TileHeight*Zoom*.5f;

    private (float X,float Y) UnitSurfacePoint(Unit u,float x,float y)
    {
        var p=FlatGroundPoint(x,y);
        return (p.X,p.Y-UnitSurfaceLift(u,x,y));
    }

    private bool AimAtDeck()
    {
        if(_world.Bridges.Count==0)return false;
        if(Input.IsKeyDown(Key.Control) && !Input.IsKeyDown(Key.Shift) || _skillTarget==SkillCommand.Attack)return true;
        foreach(var u in _world.SelectedUnits)
            if(u.Owner==PlayerOwner && !u.IsDead && !u.IsAircraft && !GameWorld.UsesUnderpass(u))return true;
        return false;
    }

    private (float X,float Y) MoveFlashPoint(float x,float y)
    {
        if(!_moveFlashDeck || _world.BridgeAt((int)x,(int)y) is not {} deck)return GroundPointOf(x,y);
        var p=FlatGroundPoint(x,y);
        return (p.X,p.Y-deck.Level*TileHeight*Zoom*.5f);
    }

    // Project onto the actual lower layer in the same sunlight as the buildings.
    // The height buffer keeps this translucent receiver off pylons and approaches.
    private void DeckShadow(UrbanCrossings.Deck d,IsoTileSurface ground,float scale,int px,int py,BridgeSpan? owner=null)
    {
        int floor=TileLevelAtCell(d.X+(d.AlongX?0:d.Width/2),d.Y+(d.AlongX?d.Width/2:0));
        int drop=15*(d.Level-floor);
        if(drop<=0)return;
        var offset=CivicMesh.DeckProjection(drop);
        // A raised pier separates two intact runs by one cell. Its own source
        // art accounts for the masonry, and the same silhouette continues past it.
        int span=d.Cells+(d.PierAfter?1:0);
        float a=30*(d.AlongX?span:d.Width), b=30*(d.AlongX?d.Width:span);
        int x0=(int)MathF.Floor(offset.X-b)-5,y0=(int)MathF.Floor(offset.Y)-5;
        int w=(int)(a+b)+11,h=(int)(a+b)/2+11;
        int left=px+30+x0,top=py-15*floor+y0;
        var data=new byte[w*h*4];
        bool visible=false;
        float band=Math.Clamp(drop*.055f,1.2f,4.3f);
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            float dx=(x+x0+.5f-offset.X)*.5f,dy=y+y0+.5f-offset.Y;
            float u=dy+dx,v=dy-dx;
            float across=d.AlongX?v:u,along=d.AlongX?u:v;
            if(along<0 || along>=span*30 || across<1-band || across>d.Width*30-1+band)continue;
            int sx=(int)((left+x+.5f)*scale)-ground.OffsetX;
            int sy=(int)((top+y+.5f)*scale)-ground.OffsetY;
            if((uint)sx>=ground.Width || (uint)sy>=ground.Height ||
                ground.HeightBuffer[sy*ground.Width+sx]!=floor*15)continue;
            float contact=Math.Clamp(.5f+(Math.Min(across,d.Width*30-across)-1)/(band*2),0,1);
            int p=4*(y*w+x);
            data[p]=12;data[p+1]=23;data[p+2]=36;
            data[p+3]=(byte)MathF.Round(87*contact*ObjectShadow);
            visible=true;
        }
        if(visible)_deckShadows.Add((new("DECKSHADOW",null,left,top,w,h,data,default),owner));
    }

    private MapProp BridgeProp(UrbanCrossings.Deck d,BridgeSpan? owner,int offset,int index)
    {
        var sprite=owner==null ? null : BridgeSprite(owner,offset,d.Cells,!owner.Intact);
        if(sprite==null)
        {
            var key=d with {X=0,Y=0,Level=0};
            if(owner is { Intact:false })
            {
                int gap=owner.Gap-offset;
                key=key with {Gap=(uint)gap<d.Cells?gap:-1,First=offset==0,Last=offset+d.Cells==owner.Cells};
            }
            if(!_bridgeMesh.TryGetValue(key,out sprite))_bridgeMesh[key]=sprite=CivicMesh.Deck(key,GraphicsQuality.Active);
        }
        var (px,py)=TerrainCanvasPosition(d.X,d.Y);
        var layer=new SceneItem(d.X,d.Y,d.AlongX?d.Cells:d.Width,d.AlongX?d.Width:d.Cells,null,null,-1,index,DeckLevel:d.Level);
        // RiverExposure only bakes immutable scenery. Never leave an intact
        // reflection in the water texture after a span has been destroyed.
        return new(owner==null?"URBANDECK":"BRIDGE",null,px+30+sprite.X,py+sprite.Y-d.Level*15,
            sprite.W,sprite.H,sprite.Pixels,layer,sprite.Scale);
    }

    private void RefreshBridgeDecks()
    {
        if(_drawnBridgeVersion==_world.BridgeVersion)return;
        for(int i=0;i<_bridgePieces.Count;i++)
        {
            var (span,d,offset,index,intact,gap)=_bridgePieces[i];
            if(intact==span.Intact && gap==span.Gap)continue;
            var old=_scenery[index];
            _scenery[index]=BridgeProp(d,span,offset,index);
            if(_sceneryTextures.Remove(old.Pixels,out var texture))texture.Dispose();
            _bridgePieces[i]=(span,d,offset,index,span.Intact,span.Gap);
        }
        _drawnBridgeVersion=_world.BridgeVersion;
    }

    private void UrbanDecks(IsoTileSurface ground,float scale)
    {
        void Place(UrbanCrossings.Deck d,BridgeSpan? owner,int offset)
        {
            if(d.X<0 || d.Y<0 || d.X+(d.AlongX?d.Cells:d.Width)>_mapSize || d.Y+(d.AlongX?d.Width:d.Cells)>_mapSize)return;
            if(GraphicsQuality.Active.SceneryShadows)
            {
                var (px,py)=TerrainCanvasPosition(d.X,d.Y);
                DeckShadow(d,ground,scale,px,py,owner);
            }
            int index=_scenery.Count;
            _scenery.Add(BridgeProp(d,owner,offset,index));
            if(owner!=null)_bridgePieces.Add((owner,d,offset,index,owner.Intact,owner.Gap));
        }
        foreach(var span in _world.Bridges)
        {
            _bridgeTop=Math.Max(_bridgeTop,span.Level);
            for(int i=0;i<span.Cells;i+=7)
            {
                var (x,y)=span.At(i,0);
                Place(new(x,y,span.Level,span.AlongX,Math.Min(7,span.Cells-i),false,false,Width:span.Width),span,i);
            }
        }
        if(_world.Bridges.Count==0 && TerrainPreview && _temperateView?.IsUrban==true && _mapTileCatalog!=null && _map!=null)
            foreach(var d in UrbanCrossings.Find(_map,_mapTileCatalog))Place(d,null,0);
        _drawnBridgeVersion=_world.BridgeVersion;
    }
}
#endif
