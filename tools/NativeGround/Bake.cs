using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.IO.Compression;
using Nex.Engine.Formats;
using Nex.App;

namespace Nex.NativeGround;

internal sealed class Bake
{
    internal static readonly Dictionary<string,string> Theaters = new() {
        ["tem"]="temperat", ["sno"]="snow", ["des"]="desert", ["urb"]="urban", ["ubn"]="urbann", ["lun"]="lunar" };
    internal readonly string Root, Climate, Extension;
    internal readonly Palette Palette;
    internal readonly Dictionary<string,PackMigration.Row> Tiles;
    internal readonly int[] Histogram = new int[256];
    readonly Dictionary<string,(string family,int number)> names=new(StringComparer.OrdinalIgnoreCase);
    readonly string work;
    readonly byte[] definition,classic;
    readonly string[] selected;
    long occupied, logical, box, extras, slots, images, imported, rawBytes;
    int maxSize;
    public Bake(string backup,string climate,string work)
    {
        Root=backup;
        this.work=work;
        Climate=climate;
        Extension="."+climate;
        Directory.CreateDirectory(work);
        var source=Path.Combine(Root,"YR");
        var media=PackMigration.Index(source);
        var tiles=JsonSerializer.Deserialize<PackMigration.Row[]>(File.ReadAllText(Path.Combine(backup,"tiles.json")),
            new JsonSerializerOptions{NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString})!;
        Tiles=tiles.ToDictionary(t=>t.File,StringComparer.OrdinalIgnoreCase);
        selected=Tiles.Keys.Where(k=>k.EndsWith(Extension,StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        string Locate(string name)=> Path.Combine(source,"MixFiles",media.First(r=>r.File.Equals(name,StringComparison.OrdinalIgnoreCase)).Path);
        Palette=Palette.LoadFile(Locate("iso"+climate+".pal"));
        var theater=Theaters[climate];
        var ini=IniFile.Parse(File.ReadAllBytes(Locate(theater+"md.ini")));
        definition=Definitions(ini);
        classic=media.Any(r=>r.File==theater+".ini") ? Definitions(IniFile.Parse(File.ReadAllBytes(Locate(theater+".ini")))) : definition;
        int water=ini.GetSection("General")?.ReadShort("WaterSet")??-1;
        for(int set=0; ;set++)
        {
            var section=ini.GetSection($"TileSet{set:D4}");
            if (section==null)break;
            string family=section.ReadString("FileName","")!.ToLowerInvariant();
            int count=section.ReadInt("TilesInSet");
            for(int index=0;index<count;index++)
            {
                var stem=family+(index+1).ToString("D2");
                if(set==water && index>=8 && index<=12 && Import(stem+Extension) is {} src)
                    foreach (var im in src.Images) foreach(var b in im.TileData) Histogram[b]++;
                for(int v=0;v<=26;v++)
                {
                    string name=stem+(v==0?"":((char)('a'+v-1)).ToString())+Extension;
                    if(!Tiles.ContainsKey(name))continue;
                    names.TryAdd(name,(family,index));
                }
            }
        }
    }

    byte[] Definitions(IniFile ini)
    {
        var s=new StringBuilder();
        foreach(var section in ini.Sections.Where(x=>x.Name.Equals("General",StringComparison.OrdinalIgnoreCase)
                    || x.Name.StartsWith("TileSet",StringComparison.OrdinalIgnoreCase)))
        {
            s.Append('[').Append(section.Name).Append("]\n");
            var file=section.ReadString("FileName","");
            // Obsolete height markers have a logical level but no artwork in most theaters.
            // Keep their map numbers and level, and bind the clear ground in this same pack.
            if(section.ReadString("SetName","")=="Obsolete Height Pieces" &&
                !Tiles.ContainsKey(file+"01"+Extension) && ini.GetSection("General") is {} g &&
                ini.GetSection($"TileSet{g.ReadInt("ClearTile"):D4}")?.ReadString("FileName") is {} clear &&
                Tiles.ContainsKey(clear+"01"+Extension))
            {
                s.Append("SetName=NEX level ground\nFileName=").Append(clear).Append("\nNexSingleTemplate=yes\nTilesInSet=")
                    .Append(section.ReadInt("TilesInSet")).Append('\n');
                continue;
            }
            foreach(var pair in section.Values)
                if(section.Name.Equals("General",StringComparison.OrdinalIgnoreCase) ||
                    new[]{"FileName","SetName","TilesInSet"}.Contains(pair.Key,StringComparer.OrdinalIgnoreCase))
                    s.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
        }
        return Encoding.UTF8.GetBytes(s.ToString());
    }

    internal TmpFile? Import(string name)
    {
        if(!Tiles.TryGetValue(name,out var r)) return null;
        var bytes=File.ReadAllBytes(Path.Combine(Root,"YR","MixFiles",r.Path));
        if(Convert.ToHexString(SHA256.HashData(bytes))!=r.SHA256 || !PackMigration.IsTile(bytes))
            throw new InvalidDataException(r.Path);
        return TmpFile.Parse(bytes);
    }

    internal (string family,int number) Identify(string name)
    {
        if(names.TryGetValue(name,out var pair))return pair;
        var m=Regex.Match(Path.GetFileNameWithoutExtension(name),@"^(.+?)(\d{2,3})[a-z]?$");
        return m.Success ? (m.Groups[1].Value.ToLowerInvariant(),Math.Max(0,int.Parse(m.Groups[2].Value)-1)) :
            (Path.GetFileNameWithoutExtension(name).ToLowerInvariant(),0);
    }

    public void Generate()
    {
        string stem=Path.Combine(work,Climate);
        var art=new TerrainArt(this);
        using var file=new FileStream(stem+".body",FileMode.Create,FileAccess.Write);
        using var w=new BinaryWriter(file);
        void Blob(byte[] data){w.Write(data.Length);w.Write(data);}
        Blob(definition);
        Blob(classic);
        foreach(int n in Histogram)w.Write(checked((ushort)n));
        w.Write(selected.Length);
        using var blocks=new FileStream(stem+".blocks",FileMode.Create,FileAccess.Write);
        var (fieldWidth,fieldHeight)=art.LightField(blocks);
        foreach(string name in selected)
        {
            var fileIn=Import(name)!;
            var (family,index)=Identify(name);
            string path=Path.Combine(Root,"terrain","GroundV4",Climate,name);
            var surface=fileIn;
            if(File.Exists(path))
            {
                var tmp=TmpFile.Parse(File.ReadAllBytes(path));
                if(tmp.Images.Count!=fileIn.Images.Count || tmp.Width!=fileIn.Width || tmp.Height!=fileIn.Height)
                    throw new InvalidDataException("Mismatched art "+path);
                surface=tmp;
                imported++;
            }
            var scene=art.Render(name,family,index,fileIn,surface);
            var classes=art.ControlTable(family,index);
            using var record=new MemoryStream();
            using var m=new BinaryWriter(record);
            long start=blocks.Position;
            m.Write(checked((ushort)fileIn.Width));m.Write(checked((ushort)fileIn.Height));
            // Dense, per-material classes separate the stored mask from palette-indexed artwork.
            m.Write(art.SharedLight(family));
            var table=classes.Distinct().Order().ToArray();
            var encoded=new byte[256];
            for(int j=0;j<table.Length;j++)encoded[table[j]]=(byte)j;
            m.Write((byte)(table.Length-1));m.Write(table,1,table.Length-1);
            slots+=fileIn.Images.Count;
            rawBytes+=Tiles[name].Bytes;
            for(int sub=0;sub<fileIn.Images.Count;sub++)
            {
                var im=fileIn.Images[sub];
                if(im.IsEmpty){m.Write((byte)0);continue;}
                images++;
                m.Write((byte)(1+(im.ZData!=null?2:0)+(im.HasExtraData?4:0)+(im.ExtraZData!=null?8:0)));
                m.Write(im.X); m.Write(im.Y); m.Write(im.ExtraX); m.Write(im.ExtraY);
                m.Write(im.ExtraWidth); m.Write(im.ExtraHeight); m.Write(im.Flags);
                m.Write(im.Height); m.Write(im.TerrainType); m.Write(im.RampType);
                m.Write(im.RadarRedLeft);m.Write(im.RadarGreenLeft);m.Write(im.RadarBlueLeft);
                m.Write(im.RadarRedRight);m.Write(im.RadarGreenRight);m.Write(im.RadarBlueRight);
                void Plane(byte[] data,byte[]? depth,int width,int height,bool diamond)
                {
                    if(data.Length!=(diamond?900:width*height) || (depth!=null && depth.Length!=data.Length))
                        throw new InvalidDataException(name);
                    var controls=new byte[data.Length];
                    for(int j=0;j<controls.Length;j++)
                    {
                        byte value=classes[data[j]];
                        if((value==0)!=(data[j]==0) || (Histogram[value]>=2)!=(Histogram[data[j]]>=2))
                            throw new InvalidDataException("control classification "+name);
                        if(value!=0)occupied++;
                        controls[j]=encoded[value];
                    }
                    m.Write(controls);
                    if(depth!=null)m.Write(depth);
                    logical+=data.Length;
                    box+=(long)width*height;
                    var colors=scene.Paint(sub,diamond,im,data);
                    TileFootprint.Pack(controls,width,height,diamond,colors,blocks);
                }
                Plane(im.TileData,im.ZData,60,30,true);
                if(im.HasExtraData)
                {
                    extras++;
                    Plane(im.ExtraData!,im.ExtraZData,Math.Abs(im.ExtraWidth),Math.Abs(im.ExtraHeight),false);
                }
            }
            w.Write(name);
            w.Write(checked((int)record.Length));
            w.Write(checked((int)((blocks.Position-start)/64)));
            maxSize=Math.Max(maxSize,(int)(blocks.Position-start)/64);
            record.WriteTo(file);
        }
        long used=blocks.Position/64;
        int atlasHeight=checked(4*(int)((used+NexTiles.PageWidth/4-1)/(NexTiles.PageWidth/4)));
        if(atlasHeight>16384)throw new InvalidDataException("atlas page overflow");
        var stats=new { climate=Climate, templates=selected.Length, slots, images, extras, imported, 
            sourceBytes=rawBytes, occupied,logical,box, used, maxSize, width=NexTiles.PageWidth,height=atlasHeight,
            fieldWidth,fieldHeight,scenePixels=art.Rendered,materialPixels=art.Graded };
        string json=JsonSerializer.Serialize(stats);
        File.WriteAllText(stem+".json",json);
        Console.WriteLine(json);
    }

    public static void Finish(string work,string output,string climate)
    {
        string input=Path.Combine(work,climate),dest=Path.Combine(output,climate);
        var dds=File.ReadAllBytes(dest+".dds");
        _=new Bc7Dds(dds);
        using var raw=new MemoryStream();
        using var writer=new BinaryWriter(raw);
        writer.Write("."+climate);
        writer.Write(checked((int)(new FileInfo(input+".blocks").Length/64)));
        writer.Write(SHA256.HashData(dds));
        using var stats=JsonDocument.Parse(File.ReadAllBytes(input+".json"));
        writer.Write(stats.RootElement.GetProperty("fieldWidth").GetUInt16());
        writer.Write(stats.RootElement.GetProperty("fieldHeight").GetUInt16());
        using (var metadata=File.OpenRead(input+".body"))metadata.CopyTo(raw);
        if(raw.Length>NexTiles.MaxRaw)throw new InvalidDataException("metadata too large");
        var packed=new byte[BrotliEncoder.GetMaxCompressedLength((int)raw.Length)];
        if(!BrotliEncoder.TryCompress(raw.GetBuffer().AsSpan(0,(int)raw.Length),packed,out int length,8,23))
            throw new InvalidDataException("Brotli encoding failed");
        using (var index=new BinaryWriter(File.Create(dest+".nxt")))
        {
            index.Write(NexTiles.Magic);
            index.Write((int)raw.Length);
            index.Write(SHA256.HashData(packed.AsSpan(0,length)));
            index.Write(packed,0,length);
        }
        var result=new NexTiles(output,"."+climate);
        Console.WriteLine($"{climate} {result.Names.Count()} templates, metadata {raw.Length} -> {length+40}");
    }
}
