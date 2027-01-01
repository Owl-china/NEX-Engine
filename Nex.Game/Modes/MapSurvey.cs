#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed partial class MapCatalog
{
    // Use the actual projected cell bounds. Some missions are tall strips and do not
    // fit the old square-world thumbnail. Pins use the very same coordinate system.
    internal readonly record struct Bounds(int West,int North,int Span,int Rows)
    {
        public static Bounds From(MapFile map)
        {
            int l=int.MaxValue,r=int.MinValue,t=int.MaxValue,b=int.MinValue;
            foreach(var tile in map.Tiles)
            {
                int u=tile.X-tile.Y,v=tile.X+tile.Y;
                l=Math.Min(l,u);r=Math.Max(r,u);t=Math.Min(t,v);b=Math.Max(b,v);
            }
            return new(l,t,r-l+2,b-t+2);
        }
    }
    // Same cell coordinates as the game radar and the lobby beacons.
    // Rasterise the tactical survey once, without loading a theater for synthetic tile IDs.
    private static DecodedImage VolcanoSurvey(MapFile map,Bounds bounds,int seed)
    {
        const int sx=4,sy=2;
        int w=bounds.Span*sx,h=bounds.Rows*sy;
        var rgba=new byte[w*h*4];
        var tint=new Dictionary<(int,int),(byte R,byte G,byte B)>();
        foreach(var m in map.Overlays)
            tint[(m.X,m.Y)]=m.Name.StartsWith("GEM",StringComparison.OrdinalIgnoreCase)
                ? ((byte)198,(byte)137,(byte)253) : ((byte)255,(byte)212,(byte)80);
        foreach(var c in map.Tiles)
        {
            int cx=(c.X-c.Y-bounds.West+1)*sx,cy=(c.X+c.Y-bounds.North+1)*sy;
            var kind=(VolcanicTile)c.TileIndex;
            var color=VolcanicTerrain.RadarColor(kind);
            bool ore=tint.TryGetValue((c.X,c.Y),out var mineral);
            if(ore)color=mineral;
            for(int y=-sy;y<sy;y++)
            {
                int span=sx-1-Math.Max(y,-1-y)*2;
                for(int x=-span;x<span;x++)
                {
                    int px=cx+x,py=cy+y,k=4*(py*w+px);
                    float grain=TemperateHd.Chunk.Noise3(px,py,seed);
                    float pools=TemperateHd.Chunk.Noise3(px*.041f,py*.078f,seed^9173);
                    if(kind==VolcanicTile.Lava)
                    {
                        float crust=TemperateHd.Chunk.Noise3(px*.22f+pools,py*.37f,seed^1757);
                        float heat=.5f*pools+.47f*crust+.27f*grain;
                        float cool=Math.Clamp(-heat*2.9f-.86f,0,1);
                        rgba[k]=(byte)Math.Clamp(color.R+66*heat-128*cool,0,255);
                        rgba[k+1]=(byte)Math.Clamp(color.G+142*heat-12*cool,0,255);
                        rgba[k+2]=(byte)Math.Clamp(color.B+48*heat+32*cool,0,255);
                    }
                    else
                    {
                        int shade=(int)(19*pools+14*grain)+(kind==VolcanicTile.Cliff ? (y<0?9:-8) : 0);
                        if(ore)shade=(int)(47*grain);
                        rgba[k]=(byte)Math.Clamp(color.R+shade,0,255);
                        rgba[k+1]=(byte)Math.Clamp(color.G+shade+(kind==VolcanicTile.Ash&&!ore?9:0),0,255);
                        rgba[k+2]=(byte)Math.Clamp(color.B+shade+(!ore?29:0),0,255);
                    }
                    rgba[k+3]=255;
                }
            }
        }
        return new DecodedImage(w,h,rgba);
    }

    // The theater's archive streams and palette cache stay on a single serial worker.
    // Only the calling render thread may upload, cache or dispose a texture.
    private Task<DecodedImage?>? surveyJob;
    private MapEntry? surveying;
    internal bool Pending(MapEntry entry)=>!_thumbnails.ContainsKey(entry);

    internal bool TryPixels(MapEntry entry,out DecodedImage? pixels)
    {
        pixels=null;
        if(surveyJob is { IsCompleted:false })return false;
        if(surveyJob!=null)
        {
            bool matches=surveying==entry;
            var result=FinishSurvey();
            if(matches){pixels=result;return true;}
        }
        // No FIFO of obsolete requests. A fast scroll starts at most one job plus the latest choice.
        surveying=entry;
        surveyJob=Task.Run(()=>Survey(entry));
        return false;
    }

    private DecodedImage? FinishSurvey()
    {
        var job=surveyJob;
        surveyJob=null;
        surveying=null;
        if(job==null)return null;
        try {return job.GetAwaiter().GetResult();}
        catch(Exception error)
        {
            Console.Error.WriteLine("地图预览不可用，"+error.Message);
            return null;
        }
    }

    private bool TrySurvey(MapEntry entry,out Texture? texture)
    {
        texture=null;
        if(!TryPixels(entry,out var pixels))return false;
        if(pixels is {} picture)
            texture=Texture.FromPixels(picture.Width,picture.Height,picture.Rgba);
        return true;
    }

    private DecodedImage? Survey(MapEntry entry)
    {
        var map=entry.Map;
        var bounds=Bounds.From(map);
        if(entry.Volcano!=null)return VolcanoSurvey(map,bounds,entry.Volcano.Material(new VolcanicRules()).Seed);
        if(bounds.Span<=0||bounds.Rows<=0||EnsureLibrary() is not {} lib ||
            TheaterAssets(lib,map.Theater) is not {} assets)return null;
        int scale=Math.Clamp(740/Math.Max(bounds.Span,bounds.Rows),1,6);
        int w=bounds.Span*scale,h=bounds.Rows*scale;
        if(w>2300||h>2300)return null;
        var pixels=new byte[w*h*4];
        var palette=new Dictionary<(int,byte),(byte R,byte G,byte B)>();
        foreach(var tile in map.Tiles)
        {
            var key=(tile.TileIndex,tile.SubTileIndex);
            if(!palette.TryGetValue(key,out var c))
            {
                c=(70,87,85);
                if(assets.Catalog.TryResolveTile(tile.TileIndex,out int set,out int index))
                {
                    var file=assets.Catalog.GetTileVariant(set,index,0);
                    if(file!=null&&file.Images.Count>0)
                    {
                        var image=file.Images[Math.Min(file.Images.Count-1,(int)tile.SubTileIndex)];
                        var data=image.TileData;
                        int n=0,r=0,g=0,b=0;
                        for(int i=0;i<data.Length;i+=7)
                        {
                            if(data[i]==0)continue;
                            var rgb=image.GroundColor(i,assets.Palette);
                            n++;r+=rgb.Item1;g+=rgb.Item2;b+=rgb.Item3;
                        }
                        if(n>0)c=((byte)(r/n),(byte)(g/n),(byte)(b/n));
                    }
                }
                palette[key]=c;
            }
            int cx=(tile.X-tile.Y-bounds.West+1)*scale,cy=(tile.X+tile.Y-bounds.North+1)*scale;
            for(int y=-scale;y<scale;y++)
            {
                int dx=scale-Math.Max(y,-1-y);
                for(int x=-dx;x<dx;x++)
                {
                    int p=((cy+y)*w+cx+x)*4;
                    int light=tile.Level*4+((cx*33+cy*19+x*13+y*7)&7)-4;
                    float luma=(c.R+2*c.G+c.B)*.25f;
                    pixels[p]=(byte)Math.Clamp(c.R*.36f+luma*.25f+light,0,255);
                    pixels[p+1]=(byte)Math.Clamp(c.G*.5f+luma*.25f+light+6,0,255);
                    pixels[p+2]=(byte)Math.Clamp(c.B*.57f+luma*.34f+light+15,0,255);
                    pixels[p+3]=255;
                }
            }
        }
        foreach(var s in map.Structures)
        {
            // The briefing adds disclosed targets separately. Never expose
            // undiscovered bases through the terrain layer beneath those pins.
            if(entry.Campaign&&!s.Owner.StartsWith("Civ",StringComparison.OrdinalIgnoreCase)&&
               !s.Owner.Equals("Neutral",StringComparison.OrdinalIgnoreCase))continue;
            int cx=(s.X-s.Y-bounds.West+1)*scale,cy=(s.X+s.Y-bounds.North+1)*scale;
            for(int y=-scale;y<=scale;y++)
            for(int x=-scale;x<=scale;x++)
            {
                if((uint)(cx+x)>=w||(uint)(cy+y)>=h)continue;
                int p=((cy+y)*w+cx+x)*4;
                byte v=(byte)(y==-scale?220:x==scale||y==scale?46:135);
                pixels[p]=v;pixels[p+1]=(byte)(v+8);pixels[p+2]=(byte)(v+12);pixels[p+3]=255;
            }
        }
        return new DecodedImage(w,h,pixels);
    }
}
#endif
