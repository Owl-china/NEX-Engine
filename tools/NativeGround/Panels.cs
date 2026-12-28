using System.Text.Json;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.NativeGround;

// Additional, independently sampled NEX surface materials. Portrait sheets, cutout
// objects, masks, profile maps, depth grids and animations are not color terrain.
internal static class Panels
{
    internal sealed record Panel(string File,int Width,int Height,int PaddedWidth,int PaddedHeight,int Levels,long OriginalBytes);
    static IEnumerable<string> Sources(string game)
    {
        var v3=Path.Combine(game,"Assets","GroundV3");
        var cliff=Path.Combine(game,"Assets","GroundV4","CliffFaces");
        foreach(char c in "ABCJ")yield return Path.Combine(v3,"UrbanV2","City"+c+".png");
        foreach(string f in Directory.GetFiles(Path.Combine(v3,"Harbor03"),"*.png"))yield return f;
        foreach(string f in Directory.GetFiles(cliff,"*.png"))yield return f;
        foreach(string f in Directory.GetFiles(Path.Combine(cliff,"Relief"),"*_Color.png"))yield return f;
        foreach(string name in new[]{"city","desert","forest","grass","mud","ocean","rock","swamp"})
            yield return Path.Combine(game,"Modes","Terrain",name+".png");
    }

    public static void Prepare(string game,string work)
    {
        Directory.CreateDirectory(work);
        var panels=new List<Panel>();
        foreach(string file in Sources(game).Order(StringComparer.Ordinal))
        {
            var src=PngDecoder.Decode(file);
            int w=src.Width,h=src.Height;
            var path=Path.GetRelativePath(game,file).Replace('\\','/');
            int levels=1;
            var panel=new Panel(path,w,h,(w+3)&~3,(h+3)&~3,levels,new FileInfo(file).Length);
            using var stream=File.Create(Path.Combine(work,$"{panels.Count:D3}.rgba"));
            byte[] pixels=src.Rgba;
            for(int level=0;level<levels;level++)
            {
                int pw=(w+3)&~3,ph=(h+3)&~3;
                var plane=new byte[pw*ph*4];
                for(int y=0;y<ph;y++)
                for(int x=0;x<pw;x++)
                {
                    int k=4*(Math.Min(y,h-1)*w+Math.Min(x,w-1));
                    int d=4*(y*pw+x);
                    pixels.AsSpan(k,3).CopyTo(plane.AsSpan(d));
                    plane[d+3]=255;
                }
                stream.Write(plane);
            }
            panels.Add(panel);
        }
        File.WriteAllText(Path.Combine(work,"panels.json"),JsonSerializer.Serialize(panels));
        Console.WriteLine($"Prepared {panels.Count} surface maps.");
    }

    public static void VerifyAll(string game,string work)
    {
        var panels=JsonSerializer.Deserialize<Panel[]>(File.ReadAllText(Path.Combine(work,"panels.json")))!;
        long bytes=0,pixels=0,sad=0,sq=0;
        foreach(var panel in panels)
        {
            var path=Path.Combine(game,panel.File);
            var dds=Bc7Dds.ForPng(path,panel.PaddedWidth,panel.PaddedHeight,panel.Levels)
                ?? throw new InvalidDataException(panel.File);
            var decoded=dds.DecodeColor(panel.Width,panel.Height);
            var src=PngDecoder.Decode(path);
            if(src.Width!=decoded.Width || src.Height!=decoded.Height)throw new InvalidDataException(panel.File);
            for(int j=0;j<src.Rgba.Length;j+=4)
            {
                for(int c=0;c<3;c++)
                {
                    int err=Math.Abs(src.Rgba[j+c]-decoded.Rgba[j+c]);sad+=err;sq+=err*err;
                }
                pixels++;
            }
            bytes+=new FileInfo(Path.ChangeExtension(path,".dds")).Length;
        }
        var report=new {count=panels.Length,pixels,bytes,sad,sq,mae=sad/(pixels*3.0),psnr=10*Math.Log10(255*255*pixels*3.0/sq)};
        Console.WriteLine(JsonSerializer.Serialize(report));
        File.WriteAllText(Path.Combine(work,"panels-verified.json"),JsonSerializer.Serialize(report));
    }
}
