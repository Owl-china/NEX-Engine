#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>按原包路径区分同名素材。索引只存元数据，解码留到实际使用时。</summary>
public sealed class MediaCatalog
{
    public sealed record Entry(string Path, string Name, string Format, string Id, string Hash);
    private readonly string _root;
    private readonly Dictionary<string,Entry> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Entry> _byName = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<Entry> Entries => _byPath.Values;
    private static readonly Dictionary<string,(DateTime Stamp,MediaCatalog Catalog)> Shared = new(StringComparer.OrdinalIgnoreCase);
    public static MediaCatalog Open(string directory)
    {
        var root = Path.GetFullPath(Path.Combine(directory, "MixFiles"));
        var file = Path.Combine(root,"index.csv");
        var stamp = File.GetLastWriteTimeUtc(file);
        lock (Shared)
        {
            if (Shared.TryGetValue(root,out var pair) && pair.Stamp==stamp) return pair.Catalog;
            var catalog = new MediaCatalog(root,file);
            Shared[root]=(stamp,catalog);
            return catalog;
        }
    }
    private static int Priority(string path) => path.Split('/')[0].ToLowerInvariant() switch
    {
        "@local" => 6, "expandmd01" => 5, "langmd" => 4, "ra2md" => 3, "language" => 2, _ => 1
    };
    private MediaCatalog(string root,string file)
    {
        _root=root;
        var dir=Directory.GetParent(root)!.FullName;
        foreach(var sub in new[]{"","extracted"})
        {
            var folder=Path.Combine(dir,sub);
            if(!Directory.Exists(folder)) continue;
            foreach(var f in Directory.EnumerateFiles(folder))
            {
                var ext=Path.GetExtension(f).ToLowerInvariant().TrimStart('.');
                if(ext is not ("vxl" or "hva" or "shp" or "pal" or "pcx" or "aud" or "wav" or "vpl")) continue;
                var key="@local/"+Path.GetRelativePath(dir,f).Replace('\\','/');
                var e=new Entry(key,Path.GetFileName(f),ext,"","");
                _byPath[key]=e;
                _byName.TryAdd(e.Name,e);
            }
        }
        if (!File.Exists(file)) return;
        using var reader = new Microsoft.VisualBasic.FileIO.TextFieldParser(file);
        reader.SetDelimiters(",");
        reader.ReadFields();
        while(!reader.EndOfData)
        {
            var r=reader.ReadFields();
            if (r is not {Length:7}) continue;
            var p=r[5].Replace('\\','/');
            if(p.Length==0 || p.Contains(':') || p.StartsWith('/') || p.StartsWith('@') || p.Contains("..") ||
                p.IndexOfAny(Path.GetInvalidPathChars())>=0 || Path.GetFileName(p)!=r[0]) continue;
            var e=new Entry(p,r[0],Path.GetExtension(p).TrimStart('.').ToLowerInvariant(),r[2],r[6]);
            _byPath[p]=e;
            if(!_byName.TryGetValue(e.Name,out var old) || Priority(p)>Priority(old.Path)) _byName[e.Name]=e;
        }
    }
    public Entry? Find(string name) => _byPath.GetValueOrDefault(name.Replace('\\','/')) ?? _byName.GetValueOrDefault(name);
    public byte[]? Read(string name)
    {
        var e=Find(name);
        if(e==null) return null;
        try
        {
            var file=e.Path.StartsWith("@local/",StringComparison.Ordinal)
                ? Path.Combine(Directory.GetParent(_root)!.FullName,e.Path[7..])
                : Path.Combine(_root,e.Path);
            return File.ReadAllBytes(file);
        }
        catch (IOException) {return null;}
        catch (UnauthorizedAccessException) {return null;}
    }
    public bool CanSupply(string name) => Find(name) is { } e &&
        (name.Contains('/') || e.Format is "shp" or "sha" or "pal" or "vxl" or "hva" or "vpl"
        or "tem" or "sno" or "urb" or "ubn" or "des" or "lun" or "pcx" or "wav" or "aud" or "bik" or "fnt" or "mrf");
}
#endif
