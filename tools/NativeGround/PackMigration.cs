using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using Nex.Engine.Formats;
using Entry = Nex.Engine.Formats.MixArchive.Entry;

namespace Nex.NativeGround;

// Offline import only. Read through the engine's archive API. Rebuild mixed archives in
// a separate output directory, retaining all non-TMP IDs, including unnamed entries.
static class PackMigration
{
    public sealed record Row(string File, string Archive, string ID, string Kind, int Bytes, string Path, string SHA256);

    public static Row[] Index(string yr)
    {
        var result = new List<Row>();
        using var csv = new TextFieldParser(Path.Combine(yr,"MixFiles","index.csv"));
        csv.SetDelimiters(",");
        _ = csv.ReadFields();
        while (!csv.EndOfData)
        {
            var r = csv.ReadFields()!;
            result.Add(new(r[0],r[1],r[2],r[3],int.Parse(r[4]),r[5],r[6]));
        }
        return result.ToArray();
    }

    public static bool IsTile(ReadOnlySpan<byte> data)
    {
        static int Read(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadInt32LittleEndian(b);
        return data.Length >= 16 && Read(data) is > 0 and < 512 && Read(data[4..]) is > 0 and < 512 &&
            Read(data[8..]) == 60 && Read(data[12..]) == 30;
    }

    static bool IsTile(MixArchive archive, Entry e)
        => e.Length >= 16 && IsTile(archive.ReadEntryRange(e,0,16));

    static byte[] Build(MixArchive pack, Dictionary<uint,byte[]?> edits)
    {
        var keys = pack.Index.Keys.Where(k => !edits.TryGetValue(k,out var bytes) || bytes != null).Order().ToArray();
        int Size(uint k) => edits.TryGetValue(k, out var b) ? b!.Length : checked((int)pack.Index[k].Length);
        var length = keys.Sum(Size);
        var result = new byte[checked(10 + keys.Length*12 + length)];
        using var w = new BinaryWriter(new MemoryStream(result));
        w.Write(0u);
        w.Write(checked((ushort)keys.Length));
        w.Write(length);
        int offset = 0;
        foreach (uint k in keys)
        {
            w.Write(k);
            w.Write(offset);
            w.Write(Size(k));
            offset += Size(k);
        }
        foreach (uint k in keys)
            w.Write(edits.TryGetValue(k,out var bytes) ? bytes! : pack.ReadEntry(pack.Index[k]));
        if (w.BaseStream.Position != result.Length) throw new InvalidDataException("archive length");
        return result;
    }

    static int Compare(MixArchive input, MixArchive output, Dictionary<uint,byte[]?> edits)
    {
        int kept = 0;
        foreach (var (id, e) in input.Index)
        {
            bool changed = edits.TryGetValue(id, out var bytes);
            if (!output.Index.TryGetValue(id,out var target))
            {
                if (!changed || bytes != null) throw new InvalidDataException("unexpected removal");
                continue;
            }
            if (IsTile(output,target)) throw new InvalidDataException($"remaining TMP {id:X8}");
            if (changed && bytes == null) throw new InvalidDataException("expected removal");
            if (!(bytes ?? input.ReadEntry(e)).AsSpan().SequenceEqual(output.ReadEntry(target)))
                throw new InvalidDataException($"bytes differ {id:X8}");
            if (!changed) kept++;
        }
        if (output.Count != input.Count - edits.Count(kv=>kv.Value is null))
            throw new InvalidDataException("extra entry");
        return kept;
    }

    public static void Run(string source, string stage, string report)
    {
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(stage),StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use an empty staging area, never modify the input.");
        var index = Index(source);
        var rows = JsonSerializer.Deserialize<Row[]>(File.ReadAllText(report),
            new JsonSerializerOptions { NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString })!;
        var lookup = rows.ToDictionary(r=>(r.Archive, Convert.ToUInt32(r.ID,16)));
        var removed = new HashSet<(string,uint)>();
        var stats = new List<object>();
        foreach (string file in Directory.GetFiles(source,"*.mix"))
        {
            var name = Path.GetFileName(file);
            using var root = MixArchive.OpenFile(file);
            var changes = new Dictionary<uint,byte[]?>();
            var groups = new List<(string name,Dictionary<uint,byte[]?> edits)>();
            int preserved = 0;
            if(root.Index.Values.Any(e => IsTile(root,e))) throw new InvalidDataException(name+" root TMP");
            foreach (var inner in index.Select(r=>r.Archive.Split('/')).Where(a=>a[0]==name && a.Length>1).Select(a=>a[1]).Distinct())
            {
                string archive = name + "/" + inner;
                if (!root.TryFind(inner,out var entry)) throw new InvalidDataException(archive);
                var key = root.Index.First(p=>p.Value==entry).Key;
                using var sub = root.OpenNested(inner)!;
                var edits = new Dictionary<uint,byte[]?>();
                foreach (var (id,e) in sub.Index)
                {
                    if (!IsTile(sub,e)) continue;
                    var bytes = sub.ReadEntry(e);
                    if (!lookup.TryGetValue((archive,id),out var r) || r.SHA256 != Convert.ToHexString(SHA256.HashData(bytes)))
                        throw new InvalidDataException($"unidentified TMP {archive} {id:X8} ({bytes.Length})");
                    _ = TmpFile.Parse(bytes);
                    removed.Add((archive,id));
                    edits.Add(id,null);
                }
                if (edits.Count>0)
                {
                    changes.Add(key,Build(sub,edits));
                    groups.Add((inner,edits));
                    Console.WriteLine($"{archive} {edits.Count} TMP, {sub.Count-edits.Count} retained");
                }
            }
            string target = Path.Combine(stage,name);
            if (changes.Count>0)
            {
                using var temp = new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                temp.Write(Build(root,changes));
            }
            else if (!File.Exists(target)) File.Copy(file,target);
            using var final = MixArchive.OpenFile(target);
            preserved += Compare(root,final,changes);
            foreach (var (inner,edits) in groups)
            {
                using var before = root.OpenNested(inner)!;
                using var after = final.OpenNested(inner)!;
                preserved += Compare(before,after,edits);
            }
            stats.Add(new {name,before=new FileInfo(file).Length, after=new FileInfo(target).Length,
                removed=groups.Sum(g=>g.edits.Count),preserved});
        }
        if (lookup.Count != removed.Count)
            throw new InvalidDataException($"unaccounted {lookup.Count-removed.Count}");
        Console.WriteLine($"Verified {removed.Count} removed, all other payloads matched.");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(report)!,"archives.json"),
            JsonSerializer.Serialize(stats,new JsonSerializerOptions{WriteIndented=true}));
    }
}
