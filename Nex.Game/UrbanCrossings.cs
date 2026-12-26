#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Text;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

// Decorations only. Intact high spans occupy a separate packed layer from the
// TMP piers. The two planes are fixed-size 512 by 512, in 8192-byte LCW chunks.
internal static class UrbanCrossings
{
    const int Row=512, Area=Row*Row;
    internal readonly record struct Deck(int X,int Y,int Level,bool AlongX,int Cells,bool First,bool Last,bool PierAfter=false);

    static int U16(ReadOnlySpan<byte> data,int offset)=>data[offset]|(data[offset+1]<<8);
    static bool Block(ReadOnlySpan<byte> data,Span<byte> output)
    {
        int i=0,n=0;
        while(i<data.Length)
        {
            int tag=data[i++];
            if(tag==128)return n==output.Length && i==data.Length;
            int length,source;
            if(tag<128)
            {
                if(i==data.Length)return false;
                length=(tag>>4)+3;
                source=n-(((tag&15)<<8)+data[i++]);
            }
            else if(tag<192)
            {
                length=tag&63;
                if(i+length>data.Length || n+length>output.Length)return false;
                data.Slice(i,length).CopyTo(output.Slice(n));
                i+=length;n+=length;continue;
            }
            else
            {
                if(i+2>data.Length)return false;
                if(tag==254)
                {
                    length=U16(data,i);i+=2;
                    if(i==data.Length || n+length>output.Length)return false;
                    output.Slice(n,length).Fill(data[i++]);n+=length;continue;
                }
                if(tag==255)
                {
                    length=U16(data,i);i+=2;
                    if(i+2>data.Length)return false;
                }
                else length=(tag&63)+3;
                source=U16(data,i);i+=2;
            }
            if(source<0 || source>=n || n+length>output.Length)return false;
            // Dictionary copies may overlap at short repeat distances.
            for(int k=0;k<length;k++)output[n++]=output[source++];
        }
        return n==output.Length;
    }

    internal static byte[]? Plane(MapSection? section)
    {
        if(section==null)return null;
        var text=new StringBuilder();
        foreach(string line in section.Values)
        {
            if(line.Length>Area*2-text.Length)return null;
            text.Append(line);
        }
        if(text.Length==0)return null;
        byte[] packed;
        try{packed=Convert.FromBase64String(text.ToString());}
        catch(FormatException){return null;}
        var result=new byte[Area];
        int pos=0,at=0;
        while(pos+4<=packed.Length)
        {
            int input=U16(packed,pos),output=U16(packed,pos+2);
            pos+=4;
            if(input==0 || output is <=0 or >8192 || pos+input>packed.Length || at+output>Area ||
                !Block(packed.AsSpan(pos,input),result.AsSpan(at,output)))return null;
            pos+=input;at+=output;
        }
        return at==Area && pos==packed.Length?result:null;
    }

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
