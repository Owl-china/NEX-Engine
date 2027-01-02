using Nex.App;
using Nex.Engine.Formats;
using System.Security.Cryptography;
var game=Path.GetFullPath(args[0]);
var path=Path.GetFullPath(args[1]);
using var catalog=MapCatalog.Load(game);
var entry=catalog.SkirmishMaps[2];
var m=entry.Map;
Console.WriteLine($"{entry.Source} {entry.Label} {m.Name} {m.CellCount} {m.Tiles.Count} levels {m.Tiles.Min(t=>t.Level)}..{m.Tiles.Max(t=>t.Level)}");
using var mix=MixArchive.OpenFile(Path.Combine(game,entry.Source));
var source=mix.Index.Select(p=>(p.Key,data:mix.ReadEntry(p.Value))).First(p=>
   MapFile.ReadSummary(p.data) is {} s && s.Count==m.Tiles.Count && s.Width==m.Width && s.Height==m.Height &&
   s.Theater==m.Theater && MapFile.TryParse(p.data)!.Tiles.SequenceEqual(m.Tiles));
Console.WriteLine($"{source.Key:X8} {source.data.Length} {Convert.ToHexString(SHA256.HashData(source.data))}");
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
if(!File.Exists(path))File.WriteAllBytes(path,source.data);
if(!File.ReadAllBytes(path).SequenceEqual(source.data))throw new IOException("Existing map differs. Choose a new path.");