#if NEX_BETA
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Nex.App;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class TerrainSurfaceTests
{
    internal static void Run(TestRunner t)
    {
        string root=Path.Combine(AppContext.BaseDirectory,"Assets");
        var ocean=Path.Combine(root,"WeatherOcean");
        static bool Pair(string folder,string file)=>File.Exists(Path.Combine(folder,file+".dds"))
            && File.Exists(Path.Combine(folder,file+".coverage"));
        foreach(var area in OceanRegion.Installed)
        {
            string file=Path.Combine(ocean,$"basin{area.Anchor}");
            t.Check(File.Exists(file+".dds") && File.Exists(file+".far.dds") &&
                new FileInfo(file+".depth").Length==1024*512 && new FileInfo(file+".mask").Length==67*67,
                area.Name+" 远近景、独立水深及地形遮罩");
        }
        foreach(var area in OceanRegion.All)
            t.Check(Bc7Dds.Ground(Path.Combine(ocean,$"basin{area.Anchor}.coast.dds"),256,512).Levels==1,
                area.Name+" 双层岸线色图");
        var mountains=Path.Combine(root,"LabMountains");
        for(int id=0;id<LabRanges.Count;id++)
            t.Check(Pair(mountains,id+".small") &&
                Enumerable.Range(0,8).All(i=>Pair(mountains,$"{id}-{i/2}-{i%2}")),
                $"山体 {id} 远景、双面光照、四档积雪");
        t.Check(Pair(ocean,"StoneGardens") && ShelfHabitats.Available &&
            Enumerable.Range(0,3).All(i=>Pair(Path.Combine(root,"IceArt"),"berg"+i)) &&
            Enumerable.Range(0,12).All(i=>Pair(mountains,"ash"+i)) &&
            Enumerable.Range(12,4).All(i=>Pair(mountains,i+"-lava")),"礁床、冰山和共用火山序列");
        string surface=LabRanges.Asset("0-3-0.dds");
        var cap=Bc7Dds.MaskedPanel(surface);
        using var input=File.OpenRead(Path.ChangeExtension(surface,".coverage"));
        input.Position=48;
        using var z=new ZLibStream(input,CompressionMode.Decompress);
        var mask=new byte[cap.Width*cap.Height];
        z.ReadExactly(mask);
        bool exact=true,soft=false;
        for(int i=0;i<mask.Length;i++)
        {
            exact &= mask[i]==cap.Rgba[4*i+3] && (mask[i]!=0 ||
                (cap.Rgba[4*i]|cap.Rgba[4*i+1]|cap.Rgba[4*i+2])==0);
            soft |= mask[i] is >0 and <255;
        }
        t.Check(exact && soft,"积雪增量保留半透明像素且空洞不写入山体");
        bool reject=false;
        try { _=Bc7Dds.MaskedPanel(surface,cap.Width+1,cap.Height); }
        catch(InvalidDataException){ reject=true; }
        t.Check(reject,"拒绝错误的稀疏图尺寸");
        var temp=Directory.CreateTempSubdirectory("nex-coverage-");
        try
        {
            var path=Path.Combine(temp.FullName,"pair.dds");
            File.Copy(LabRanges.Asset("0.small.dds"),path);
            File.Copy(LabRanges.Asset("1.small.coverage"),Path.ChangeExtension(path,".coverage"));
            reject=false;
            try { _=Bc7Dds.MaskedPanel(path); }
            catch(InvalidDataException){ reject=true; }
            t.Check(reject,"覆盖图与 DDS 错配时拒绝读取");
        }
        finally { temp.Delete(true); }
    }
}
#endif
