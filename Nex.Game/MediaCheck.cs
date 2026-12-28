#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal static class MediaCheck
{
    public static void Run(string path)
    {
        var dir=Ra2AssetLibrary.FindGameDirectory() ?? throw new DirectoryNotFoundException();
        using var lib=Ra2AssetLibrary.Open(dir);
        var media=lib.Media;
        var unit=lib.LoadPalette("unittem.pal")!;
        using var log=new StreamWriter(path);
        var counts=new Dictionary<string,int>();
        int failures=0,frames=0,hashes=0;
        foreach(var e in media.Entries)
        {
            try
            {
                var b=lib.ReadFile(e.Path) ?? throw new FileNotFoundException();
                if(e.Hash.Length>0 && !Convert.ToHexString(SHA256.HashData(b)).Equals(e.Hash,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("hash mismatch");
                if(e.Hash.Length>0)hashes++;
                var kind=e.Format;
                if(kind is "sno" or "ubn" or "des" or "tem" or "urb" or "lun")
                    kind=MediaDecoder.IsSprite(b)?"shp":throw new InvalidDataException("Unexpected legacy theater asset");
                switch(kind)
                {
                    case "bik":
                        using(var movie=new MediaMovie(dir,e,b)) movie.Read(movie.Frames-1);
                        break;
                    case "fnt":
                        var font=new MediaFont(b);
                        for(int i=0;i*128<font.Count;i++) font.Page(i);
                        break;
                    case "mrf":case "sha": case "shp":
                        var shp=ShpFile.Parse(b);
                        foreach(var frame in shp.Frames) { _=frame.Pixels; frames++; }
                        break;
                    case "pal": Palette.Load(b); break;
                    case "pcx": MediaDecoder.Pcx(b); break;
                    case "vpl": VplFile.Parse(b);break;
                    case "vxl":
                        foreach(var limb in VxlFile.Parse(b).Limbs)
                            VoxelSprite.BakeFacingPixels(limb,unit,24,0,8);
                        break;
                    case "hva":
                        if(b.Length==24 && BitConverter.ToInt32(b,20)==0)
                        {kind="static-fallback"; break;}
                        HvaFile.Parse(b);break;
                    case "wav":MediaDecoder.Wave(b); break;
                    case "aud":MediaDecoder.Aud(b); break;
                    default:kind="raw-"+kind;break;
                }
                counts[kind]=counts.GetValueOrDefault(kind)+1;
            }
            catch(Exception ex) { failures++;log.WriteLine($"FAIL {e.Path} {ex.Message}"); }
        }
        log.WriteLine($"total={media.Entries.Count} hash={hashes} failed={failures} frames={frames}");
        foreach(var (key,count) in counts.OrderBy(p=>p.Key)) log.WriteLine($"{key}={count}");
        int nativeCount=0,subtiles=0;
        foreach(var name in lib.GroundNames())
        {
            var file=lib.LoadTmp(name) ?? throw new InvalidDataException(name);
            nativeCount++;
            foreach(var tile in file.Images)
            {
                if(tile.IsEmpty)continue;
                if(tile.TileRgba?.Length!=3600 || (tile.HasExtraData && tile.ExtraRgba?.Length!=tile.ExtraData?.Length*4))
                    throw new InvalidDataException(name);
                subtiles++;
            }
        }
        log.WriteLine($"NexTiles BC7 templates={nativeCount} subtiles={subtiles}");
        var zones=new Dictionary<string,TileSetCatalog>();
        int maps=0,tiles=0,missing=0;
        var gaps=new Dictionary<string,int>();
        foreach(var e in media.Entries.Where(x=>x.Format=="map"))
        {
            var map=MapFile.TryParse(media.Read(e.Path)!)!;
            if(!zones.TryGetValue(map.Theater,out var catalog))
            {
                var (name,ext)=map.Theater switch
                {
                    "SNOW"=>("snow",".sno"),"DESERT"=>("desert",".des"),"LUNAR"=>("lunar",".lun"),
                    "URBAN"=>("urban",".urb"),"NEWURBAN"=>("urbann",".ubn"),_=>("temperat",".tem")
                };
                zones[map.Theater]=catalog=TileSetCatalog.Load(lib,name+".ini",ext)!;
            }
            maps++;
            foreach(var t in map.Tiles)
            {
                tiles++;
                if(catalog.TryResolveTile(t.TileIndex,out var set,out var idx) &&
                    catalog.GetTileVariant(set,idx,0) is {} tmp && t.SubTileIndex<tmp.Images.Count &&
                    !tmp.Images[t.SubTileIndex].IsEmpty)continue;
                var key=$"{map.Theater}/{t.TileIndex}/{t.SubTileIndex}";
                gaps[key]=gaps.GetValueOrDefault(key)+1;
                missing++;
            }
        }
        log.WriteLine($"maps={maps} zones={zones.Count} cells={tiles} unresolved={missing}");
        foreach(var gap in gaps.OrderByDescending(x=>x.Value).Take(15)) log.WriteLine($"tile {gap.Key} count={gap.Value}");
        var registry=new MediaRules(media);
        foreach(var g in registry.Items.GroupBy(i=>i.Group))
        {
            var resolved=0;
            foreach(var item in g)
            {
                var possible=new List<string>{item.Image+".shp",item.Image+".vxl"};
                if(item.Image.Length>=2 && item.Group is "BuildingTypes" or "Animations")
                    foreach(var c in "gatuldn") possible.Add(item.Image[0]+c.ToString()+item.Image[2..]+".shp");
                if(g.Key=="Animations")
                    foreach(var ext in new[]{".tem",".sno",".urb",".des",".lun",".ubn"})
                        if(media.Read(item.Image+ext) is {} data && MediaDecoder.IsSprite(data))
                            possible.Add(item.Image+ext);
                if(possible.Any(lib.Contains))resolved++;
                else log.WriteLine($"UNRESOLVED {g.Key} {item.Id} -> {item.Image}");
            }
            log.WriteLine($"{g.Key} candidates={resolved}/{g.Count()}");
        }
        using var bank=SoundBank.Create(lib,dir,false);
        if(bank!=null)
        {
            bank.LoadAnnouncer(false);
            foreach(var cue in new[]{"EVA_UnitReady","EVA_ConstructionComplete","EVA_LowPower","MenuClick","GuardianGISelect"})
                log.WriteLine($"{cue} clips={bank.FilesOf(cue).Count(f=>bank.ReadClip(f)!=null)}");
        }
        if(failures!=0 || hashes==0) Environment.ExitCode=1;
    }
}
#endif
