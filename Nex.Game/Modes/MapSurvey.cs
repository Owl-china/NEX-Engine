#if NEX_BETA
using System;
using System.Collections.Generic;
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
    private Texture? Survey(MapEntry entry)
    {
        var map=entry.Map;
        var bounds=Bounds.From(map);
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
        return Texture.FromPixels(w,h,pixels);
    }
}
#endif