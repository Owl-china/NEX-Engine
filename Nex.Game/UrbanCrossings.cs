#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

// Decorations only. Intact high spans occupy a separate packed layer from the
// TMP piers. The two planes are fixed-size 512 by 512, in 8192-byte LCW chunks.
internal static class UrbanCrossings
{
    const int Row=PackedOverlay.Row;
    internal readonly record struct Deck(int X,int Y,int Level,bool AlongX,int Cells,bool First,bool Last,bool PierAfter=false);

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
    private readonly List<MapProp> _deckShadows=new();

    // Project onto the actual lower layer in the same sunlight as the buildings.
    // The height buffer keeps this translucent receiver off pylons and approaches.
    private void DeckShadow(UrbanCrossings.Deck d,IsoTileSurface ground,float scale,int px,int py)
    {
        int floor=TileLevelAtCell(d.X+(d.AlongX?0:1),d.Y+(d.AlongX?1:0));
        int drop=15*(d.Level-floor);
        if(drop<=0)return;
        var offset=CivicMesh.DeckProjection(drop);
        // A raised pier separates two intact runs by one cell. Its own source
        // art accounts for the masonry, and the same silhouette continues past it.
        int span=d.Cells+(d.PierAfter?1:0);
        float a=30*(d.AlongX?span:3), b=30*(d.AlongX?3:span);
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
            if(along<0 || along>=span*30 || across<1-band || across>89+band)continue;
            int sx=(int)((left+x+.5f)*scale)-ground.OffsetX;
            int sy=(int)((top+y+.5f)*scale)-ground.OffsetY;
            if((uint)sx>=ground.Width || (uint)sy>=ground.Height ||
                ground.HeightBuffer[sy*ground.Width+sx]!=floor*15)continue;
            float contact=Math.Clamp(.5f+(Math.Min(across,90-across)-1)/(band*2),0,1);
            int p=4*(y*w+x);
            data[p]=12;data[p+1]=23;data[p+2]=36;
            data[p+3]=(byte)MathF.Round(87*contact*ObjectShadow);
            visible=true;
        }
        if(visible)_deckShadows.Add(new("DECKSHADOW",null,left,top,w,h,data,default));
    }

    private void UrbanDecks(IsoTileSurface ground,float scale)
    {
        if(_temperateView?.IsUrban!=true || _mapTileCatalog==null || _map==null)return;
        var parts=UrbanCrossings.Find(_map,_mapTileCatalog);
        if(parts.Count==0)return;
        var tiles=new Dictionary<(int,bool,bool,bool),CivicMesh.Sprite>();
        var q=GraphicsQuality.Active;
        int total=0;
        foreach(var d in parts)
        {
            if(d.X<0 || d.Y<0 || d.X+(d.AlongX?d.Cells:3)>_mapSize || d.Y+(d.AlongX?3:d.Cells)>_mapSize)continue;
            var key=(d.Cells,d.AlongX,d.First,d.Last);
            if(!tiles.TryGetValue(key,out var sprite))tiles[key]=sprite=CivicMesh.Deck(d,q);
            var (px,py)=TerrainCanvasPosition(d.X,d.Y);
            if(q.SceneryShadows)DeckShadow(d,ground,scale,px,py);
            var layer=new SceneItem(d.X,d.Y,d.AlongX?d.Cells:3,d.AlongX?3:d.Cells,null,null,-1,_scenery.Count);
            _scenery.Add(new("URBANDECK",null,px+30+sprite.X,py+sprite.Y-d.Level*15,
                sprite.W,sprite.H,sprite.Pixels,layer,sprite.Scale));
            total+=d.Cells;
        }
        Console.WriteLine($"Urban bridge art {total} cells | {tiles.Count} sections");
    }
}
#endif
