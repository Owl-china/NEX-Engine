#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed class TemperatePack
{
    // GroundV3 supplies the live base materials and GroundV4 supplies their fine detail.
    internal const string Folder = "GroundV3";
    internal static readonly bool Fourth = Directory.Exists(Path.Combine(AppContext.BaseDirectory,"Assets","GroundV4"));
    private readonly string climate;
    private readonly Dictionary<TmpFile,TmpFile> tracks = new();
    private readonly Palette? trackPalette;

    public static TemperatePack? Open(TileSetCatalog? catalog, Ra2AssetLibrary library)
    {
        if (catalog == null || catalog.Extension is not (".tem" or ".sno" or ".des")) return null;
        return new TemperatePack(catalog,library);
    }

    private TemperatePack(TileSetCatalog catalog,Ra2AssetLibrary library)
    {
        climate=catalog.Extension[1..];
        if(climate=="des")trackPalette=library.LoadPalette("isotem.pal");
        if(trackPalette==null) return;
        // Desert roads share the temperate pressure mask, never a second copy of the artwork.
        foreach(var set in catalog.Sets.Where(s=>s.FileName.StartsWith("droad",StringComparison.OrdinalIgnoreCase)))
        for(int index=0;index<set.TilesInSet;index++)
        {
            int count=catalog.VariantCount(set.Number,index);
            for(int v=0;v<count;v++)
            {
                var name=set.FileName+(index+1).ToString("D2")+(v==0?"":((char)('a'+v-1)).ToString())+".tem";
                var src=catalog.GetTileVariant(set.Number,index,v);
                if(src!=null && library.LoadTmp(name) is {} guide && guide.Width==src.Width && guide.Height==src.Height &&
                    guide.Images.Zip(src.Images).All(pair=>pair.First.TileData.Length==pair.Second.TileData.Length &&
                        pair.First.X==pair.Second.X && pair.First.Y==pair.Second.Y))
                    tracks[src]=guide;
            }
        }
    }
    public TemperateView? CreateView(Palette palette,Shoreline? shore)
    {
        try {return new TemperateView(palette,shore,climate,tracks,trackPalette);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.WriteLine("HD atlas: "+ex.Message);
            return null;
        }
    }
}
#endif

