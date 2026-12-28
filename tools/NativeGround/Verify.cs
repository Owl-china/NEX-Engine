using System.Text.Json;
using Nex.Engine.Formats;
using Nex.App;

namespace Nex.NativeGround;

internal static class Verify
{
    static void Require(bool condition,string message)
    {
        if(!condition)throw new InvalidDataException(message);
    }

    public static void Run(string backup,string work,string yr)
    {
        using var library=Ra2AssetLibrary.Open(yr);
        var output=new List<object>();
        var extensionByName=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            ["TEMPERATE"]="tem",["SNOW"]="sno",["DESERT"]="des",["URBAN"]="urb",
            ["NEWURBAN"]="ubn",["LUNAR"]="lun" };
        var sets=new Dictionary<string,TileSetCatalog>();
        foreach(var (key,theater) in Bake.Theaters)
        {
            var original=new Bake(backup,key,work);
            var catalog=TileSetCatalog.Load(library,theater+".ini","."+key)!;
            sets.Add(key,catalog);
            var pack=library.Ground("."+key);
            var hist=catalog.WaterHistogram();
            Require(hist.SequenceEqual(original.Histogram),key+" water");
            int cursor=0,images=0,empty=0,parts=0,extras=0,rawEquals=0;
            long pixels=0,sad=0,squares=0;
            long[] errors=new long[256];
            byte[] raw=File.ReadAllBytes(Path.Combine(work,key+".blocks"));
            using var stats=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(work,key+".json")));
            cursor=4*stats.RootElement.GetProperty("fieldWidth").GetInt32()*stats.RootElement.GetProperty("fieldHeight").GetInt32();
            foreach(string name in pack.Names.Order(StringComparer.Ordinal))
            {
                var input=original.Import(name)!;
                var result=library.LoadTmp(name)!;
                Require(result.Width==input.Width && result.Height==input.Height &&
                    result.Images.Count==input.Images.Count && result.BlockWidth==60 && result.BlockHeight==30,name);
                var bytes=library.ReadFile(name);
                Require(bytes==null || !PackMigration.IsTile(bytes),"residual "+name);
                parts++;
                for(int k=0;k<input.Images.Count;k++)
                {
                    var a=input.Images[k];var b=result.Images[k];
                    Require(a.IsEmpty==b.IsEmpty && a.X==b.X && a.Y==b.Y && a.Height==b.Height &&
                        a.TerrainType==b.TerrainType && a.RampType==b.RampType && a.Flags==b.Flags &&
                        a.ExtraX==b.ExtraX && a.ExtraY==b.ExtraY && a.ExtraWidth==b.ExtraWidth &&
                        a.ExtraHeight==b.ExtraHeight && a.RadarRedLeft==b.RadarRedLeft && a.RadarRedRight==b.RadarRedRight &&
                        a.RadarGreenLeft==b.RadarGreenLeft && a.RadarGreenRight==b.RadarGreenRight &&
                        a.RadarBlueLeft==b.RadarBlueLeft && a.RadarBlueRight==b.RadarBlueRight,name+" geometry");
                    if(a.IsEmpty){empty++;continue;}
                    images++;
                    void Check(byte[]? before,byte[]? after,byte[]? z,byte[]? zz,byte[]? color,int w,int h,bool main)
                    {
                        Require((before==null)==(after==null) && (after==null)==(color==null) &&
                             (z==null)==(zz==null) && (z==null || z.AsSpan().SequenceEqual(zz)),name+" plane");
                        if(before==null)return;
                        if(!main)extras++;
                        Require(before.Length==after!.Length && color!.Length==before.Length*4,name+" size");
                        var reference=TileFootprint.Unpack(before,w,h,main,raw,ref cursor);
                        if(before.AsSpan().SequenceEqual(after) && before.Distinct().Count()>2)rawEquals++;
                        for(int i=0;i<before.Length;i++)
                        {
                            if((before[i]!=0)!=(after[i]!=0) || (hist[before[i]]>=2)!=(hist[after[i]]>=2)
                                || color![4*i+3]!=(before[i]==0?0:255))throw new InvalidDataException(name+" mask");
                            if(before[i]==0)continue;
                            pixels++;
                            for(int c=0;c<3;c++)
                            {
                                int at=i*4+c,d=Math.Abs(color[at]-reference[at]);
                                sad+=d;squares+=d*d;errors[d]++;
                            }
                        }
                    }
                    Check(a.TileData,b.TileData,a.ZData,b.ZData,b.TileRgba,60,30,true);
                    Check(a.ExtraData,b.ExtraData,a.ExtraZData,b.ExtraZData,b.ExtraRgba,Math.Abs(a.ExtraWidth),Math.Abs(a.ExtraHeight),false);
                }
            }
            Require(cursor==raw.Length && parts==original.Tiles.Keys.Count(n=>n.EndsWith("."+key)),key+" all templates");
            int Percentile(double fraction)
            {
                long sum=0;
                for(int i=0;i<256;i++)if((sum+=errors[i])>=fraction*pixels*3)return i;
                return 255;
            }
            var row=new {theater=key,templates=parts,images,empty,extras,pixels,rawEquals,sad,squares,
                mae=sad/(pixels*3.0),psnr=10*Math.Log10(255*255*pixels*3.0/squares),
                p95=Percentile(.95),p99=Percentile(.99),max=Percentile(1)};
            output.Add(row);
            Console.WriteLine(JsonSerializer.Serialize(row));
        }
        File.WriteAllText(Path.Combine(work,"quality.json"),JsonSerializer.Serialize(output));
        using var maps=MapCatalog.Load(yr);
        var mapStats=new List<object>();
        var totals=new Dictionary<string,int>();
        var bad=new Dictionary<string,int>();
        long cells=0;
        int absent=0,emptySlots=0;
        foreach(var campaign in new[]{false,true})
        {
            var list=campaign?maps.CampaignMaps:maps.SkirmishMaps;
            for(int j=0;j<list.Count;j++)
            {
                var entry=list[j];
                string id=(campaign?"c":"")+(j+1);
                string ext=extensionByName.GetValueOrDefault(entry.Map.Theater,"tem");
                var set=sets[ext];
                totals[ext]=totals.GetValueOrDefault(ext)+1;
                var templates=new Dictionary<int,TmpFile?>();
                int misses=0,holes=0;
                foreach(var t in entry.Map.Tiles)
                {
                    cells++;
                    if(!templates.TryGetValue(t.TileIndex,out var tile))
                    {
                        tile=set.TryResolveTile(t.TileIndex,out int number,out int idx)?set.GetTileVariant(number,idx,0):null;
                        templates.Add(t.TileIndex,tile);
                    }
                    if(tile==null || t.SubTileIndex>=tile.Images.Count)
                    {
                        string missing=$"{ext}/{t.TileIndex}/{t.SubTileIndex}";
                        bad[missing]=bad.GetValueOrDefault(missing)+1;
                        absent++;misses++;
                    }
                    else if(tile.Images[t.SubTileIndex].IsEmpty){holes++;emptySlots++;}
                }
                mapStats.Add(new { id,ext, entry.Label, count=entry.Map.Tiles.Count, misses,holes });
            }
        }
        var summary=new {maps=mapStats.Count,cells,absent,emptySlots,totals};
        Console.WriteLine(JsonSerializer.Serialize(summary));
        File.WriteAllText(Path.Combine(work,"maps.json"),JsonSerializer.Serialize(new {summary, bad,mapStats}));
    }
}
