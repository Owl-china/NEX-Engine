using Nex.App;
using Nex.Engine.Formats;
namespace Nex.NativeGround;
internal static class Survey
{
    public static void Run(string yr)
    {
        using var lib=Ra2AssetLibrary.Open(yr);
        using var maps=MapCatalog.Load(yr);
        foreach(var (id,ext) in new[]{(42,"tem"),(59,"sno"),(55,"des"),(4,"urb"),(11,"ubn"),(-1,"lun")})
        {
            var m=id>0?maps.SkirmishMaps[id-1].Map:maps.CampaignMaps[0].Map;
            var c=TileSetCatalog.Load(lib,"","."+ext)!;
            string Name(int x)=>c.TryResolveTile(x,out var s,out _) ? c.GetSet(s)!.FileName.ToLowerInvariant():"?";
            Console.WriteLine(ext+" "+string.Join(" ",m.Tiles.GroupBy(t=>Name(t.TileIndex)).OrderByDescending(g=>g.Count())
                .Take(16).Select(g=>g.Key+"="+g.Count())));
            foreach(string fam in new[]{"clear","rough","green","sandy","ruff","dlat","glat","clat","water","shore","pave","crtr","crevas"})
            {
                var files=lib.Ground("."+ext).Names.Where(n=>n.StartsWith(fam) && char.IsDigit(n[fam.Length])).ToArray();
                if(files.Length==0)continue;
                var colors=new List<(int r,int g,int b,int mean)>();
                foreach(var file in files)
                foreach(var im in lib.LoadTmp(file)!.Images)
                {
                    if(im.IsEmpty)continue;
                    int r=0,g=0,b=0,n=0;
                    for(int i=0;i<im.TileData.Length;i++)if(im.TileData[i]!=0){
                        r+=im.TileRgba![4*i];g+=im.TileRgba[4*i+1];b+=im.TileRgba[4*i+2];n++;}
                    if(n>0)colors.Add((r/n,g/n,b/n,(r+g*2+b)/(4*n)));
                }
                if(colors.Count>0)
                    Console.WriteLine($"  {fam} {colors.Count} {colors.Average(c=>c.r):F0}/{colors.Average(c=>c.g):F0}/{colors.Average(c=>c.b):F0} span={colors.Min(c=>c.mean)}-{colors.Max(c=>c.mean)}");
            }
        }
    }
}
