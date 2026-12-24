#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed class TemperatePack
{
    private readonly Dictionary<TmpFile,TmpFile> _art = new();
    private readonly bool _hd;
    internal static readonly bool Third = Environment.GetEnvironmentVariable("NEX_GROUND_V3") != "0";
    internal static readonly string Folder = Third ? "GroundV3" : "GroundV2";
    internal static readonly bool Fourth = Third && Environment.GetEnvironmentVariable("NEX_GROUND_V4") != "0" &&
        (Environment.GetEnvironmentVariable("NEX_GROUND_V2") ?? Environment.GetEnvironmentVariable("NEX_TEMPERATE_HD")) != "0" &&
        Directory.Exists(Path.Combine(AppContext.BaseDirectory,"Assets","GroundV4"));
    private readonly string climate;
    private readonly Dictionary<TmpFile,TmpFile> tracks = new();
    private readonly Palette? trackPalette;

    public TmpFile Art(TmpFile original) => _art.GetValueOrDefault(original,original);

    public static TemperatePack? Open(TileSetCatalog? catalog, Ra2AssetLibrary library)
    {
        var mode = Environment.GetEnvironmentVariable("NEX_GROUND_V2") ?? Environment.GetEnvironmentVariable("NEX_TEMPERATE_HD");
        if (mode == "0" || catalog == null || catalog.Extension is not (".tem" or ".sno" or ".des")) return null;
        return new TemperatePack(catalog,library,mode!="tmp");
    }

    private TemperatePack(TileSetCatalog catalog,Ra2AssetLibrary library,bool hd)
    {
        _hd=hd;
        climate=catalog.Extension[1..];
        if(Third && hd && climate=="des")trackPalette=library.LoadPalette("isotem.pal");
        var directory=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../assets/terrain/",Folder,climate));
        if (!Directory.Exists(directory)) directory=Path.GetFullPath(Path.Combine(library.GameDirectory,"../terrain/",Folder,climate));
        if (Fourth)
        {
            string path=Path.Combine(library.GameDirectory,"../terrain/GroundV4",climate);
            string local=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../assets/terrain/GroundV4",climate));
            if(Directory.Exists(local))directory=local;
            else if(Directory.Exists(path))directory=path;
        }
        if (!Directory.Exists(directory)) return;
        foreach(var set in catalog.Sets)
        for(int index=0;index<set.TilesInSet;index++)
        {
            var stem=Path.GetFileName(set.FileName).ToLowerInvariant()+(index+1).ToString("D2");
            if(!File.Exists(Path.Combine(directory,stem+catalog.Extension)))continue;
            int count=catalog.VariantCount(set.Number,index);
            for(int v=0;v<count;v++)
            {
                var name=stem+(v==0?"":((char)('a'+v-1)).ToString())+catalog.Extension;
                var file=Path.Combine(directory,name);
                var src=catalog.GetTileVariant(set.Number,index,v);
                if(src==null||_art.ContainsKey(src)||!File.Exists(file))continue;
                try
                {
                    var art=TmpFile.Parse(File.ReadAllBytes(file));
                    if(art.Width==src.Width && art.Height==src.Height && art.BlockWidth==60 && art.BlockHeight==30)
                        _art[src]=art;
                    // 沙漠底沙和车道共用许多色号。只借同形常温模板的车辙遮罩，
                    // 保留沙漠原图的轮廓、调色板、深度和通行数据。
                    if(trackPalette!=null && stem.StartsWith("droad",StringComparison.Ordinal)
                        && library.ReadFile(Path.ChangeExtension(name,".tem")) is {} bytes)
                    {
                        var guide=TmpFile.Parse(bytes);
                        if(guide.Width==src.Width && guide.Height==src.Height && guide.BlockWidth==60 && guide.BlockHeight==30 &&
                            guide.Images.Count==src.Images.Count && guide.Images.Zip(src.Images).All(pair=>
                                pair.First.TileData.Length==pair.Second.TileData.Length && pair.First.X==pair.Second.X && pair.First.Y==pair.Second.Y))
                            tracks[src]=guide;
                    }
                }
                catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                {
                    Console.WriteLine($"TMP {name}: {ex.Message}");
                }
            }
        }
        Console.WriteLine($"{Directory.GetParent(directory)?.Name} {climate} TMP {_art.Count}, HD {_hd}");
    }
    public TemperateView? CreateView(Palette palette,Shoreline? shore)
    {
        if(!_hd)return null;
        try {return new TemperateView(palette,shore,climate,tracks,trackPalette);}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.WriteLine("HD atlas: "+ex.Message);
            return null;
        }
    }
}
#endif

