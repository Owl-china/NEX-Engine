using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using System.Security.Cryptography;

namespace LightStudio;

public sealed record ModelItem(string PathName,string Caption,string Source,string State)
{
    public string SearchValue=>Caption+" "+PathName+" "+Source;
}
internal sealed record Location(string Path,string Name="",bool Recursive=true);
internal sealed class StudioSettings
{
    public string EngineRoot {get;set;}="";
    public string BetaRoot {get;set;}="";
    public List<Location> Sources {get;set;}=[];
    public string First {get;set;}="";
}
internal sealed class Workspace
{
    public List<Location> Sources {get;set;}=[];
    public List<Preset> Presets {get;set;}=[];
    public List<string> Hidden {get;set;}=[];
    public string Last {get;set;}="";
}
internal sealed class Library
{
    internal readonly string Root,Engine;
    internal readonly string? SpecifiedBin;
    internal readonly StudioSettings Settings;
    internal readonly Workspace State;
    internal string StateFile=>Path.Combine(Root,"local","workspace.json");
    static readonly StringComparer Same=StringComparer.OrdinalIgnoreCase;
    static readonly JsonSerializerOptions JsonOpts=new(){WriteIndented=true,PropertyNameCaseInsensitive=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public static bool IsModel(string path)=>Same.Equals(Path.GetExtension(path),".glb")||Same.Equals(Path.GetExtension(path),".gltf");
    static T Read<T>(string file) where T:new(){
        if(!File.Exists(file))return new();
        return JsonSerializer.Deserialize<T>(File.ReadAllText(file),JsonOpts)??new();
    }
    public string Absolute(string p)=>Path.GetFullPath(Environment.ExpandEnvironmentVariables(p),Root);
    public Library(string root)
    {
        Root=Path.GetFullPath(root);
        // 本机的旧工具入口可指向同一份模型库与预设。搬走时回退到当前目录。
        var pointer=Path.Combine(Root,"local-workspace.txt");
        if(File.Exists(pointer)){
            var name=File.ReadAllText(pointer).Trim();
            if(name.Length>0){
                var shared=Path.GetFullPath(name,Root);
                if(File.Exists(Path.Combine(shared,"library.json")))Root=shared;
            }
        }
        Settings=Read<StudioSettings>(Path.Combine(Root,"library.json"));
        var desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Engine=string.IsNullOrWhiteSpace(Settings.EngineRoot)?Path.Combine(desktop,"NEX Engine"):Absolute(Settings.EngineRoot);
        if(!string.IsNullOrWhiteSpace(Settings.BetaRoot))SpecifiedBin=Absolute(Settings.BetaRoot);
        State=Read<Workspace>(StateFile);
    }
    public IEnumerable<string> BetaCandidates()
    {
        if(SpecifiedBin!=null)yield return SpecifiedBin;
        yield return Path.Combine(Engine,"Nex.Game","bin","FrontierBuild","current","bin","Nex.Game","beta");
        yield return Path.Combine(Engine,"Nex.Game","bin","Beta","net10.0");
    }
    IEnumerable<Location> Sources()
    {
        foreach(var x in Settings.Sources)yield return x;
        if(Environment.GetEnvironmentVariable("NEX_ASSETS") is {Length:>0} env)yield return new(env,"NEX_ASSETS");
        yield return new(Path.Combine(Engine,"assets","mesh"),"引擎素材");
        foreach(string bin in BetaCandidates())yield return new(Path.Combine(bin,"assets","mesh","units"),"Beta");
        yield return new(Path.Combine(Root,"models"),"随附示例");
        foreach(var x in State.Sources)yield return x;
    }
    public List<ModelItem> Scan()
    {
        var files=new List<ModelItem>();
        var seen=new HashSet<string>(Same);
        var hidden=new HashSet<string>(State.Hidden,Same);
        var manifest=new Dictionary<string,HashSet<string>>(Same);
        bool Registered(string dir,string id){
            if(!manifest.TryGetValue(dir,out var entries)){
                entries=new(Same);
                var path=Path.Combine(dir,"mesh-units.txt");
                if(File.Exists(path)){
                    try{foreach(var line in File.ReadLines(path))entries.Add(line.Split('#')[0].Trim());}catch(IOException){}catch(UnauthorizedAccessException){}
                }
                manifest[dir]=entries;
            }
            return entries.Contains(id);
        }
        void Add(string name,Location src){
            var path=Path.GetFullPath(name);
            if(!IsModel(path)||hidden.Contains(path)||!seen.Add(path))return;
            var dir=Path.GetDirectoryName(path)!;
            var id=Path.GetFileNameWithoutExtension(path);
            var sub=Path.GetFileName(dir);
            var origin=string.IsNullOrWhiteSpace(src.Name)?sub:src.Name;
            if(src.Recursive && src.Name.Length>0 && !Same.Equals(Absolute(src.Path),dir) && Directory.Exists(Absolute(src.Path)))origin+=" / "+sub;
            var status=File.Exists(Path.ChangeExtension(path,".mesh.ini"))?"已配置":"待配置";
            if(Registered(dir,id))status+=" · 有清单";
            files.Add(new(path,id,origin,status));
        }
        foreach(var src in Sources()){
            if(string.IsNullOrWhiteSpace(src.Path))continue;
            try{
                var item=Absolute(src.Path);
                if(File.Exists(item))Add(item,src);
                else if(Directory.Exists(item)){
                    var options=new EnumerationOptions{RecurseSubdirectories=src.Recursive,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.System};
                    foreach(var file in Directory.EnumerateFiles(item,"*",options).Where(IsModel).OrderBy(f=>f,Same))Add(file,src);
                }
            }catch(Exception ex)when(ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException){continue;}
        }
        foreach(var group in files.GroupBy(f=>f.Caption,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).ToList()){
            if(group.GroupBy(f=>f.Source,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1)){
                foreach(var f in group.ToArray()){
                    var parent=Path.GetDirectoryName(f.PathName)!;
                    files[files.IndexOf(f)]=f with{Source=Path.GetFileName(Path.GetDirectoryName(parent))+" / "+Path.GetFileName(parent)+" · "+Path.GetExtension(f.PathName).TrimStart('.')};
                }
            }
        }
        return files;
    }
    public string? Preferred(IReadOnlyList<ModelItem> items,string? requested=null)
    {
        foreach(var file in new[]{requested,State.Last,Settings.First})
            if(!string.IsNullOrWhiteSpace(file)){
                var full=Absolute(file);
                if(items.Any(x=>Same.Equals(full,x.PathName)))return full;
            }
        return items.FirstOrDefault()?.PathName;
    }
    public void AddSources(IEnumerable<string> paths){
        foreach(var name in paths){
            var full=Path.GetFullPath(name);
            bool folder=Directory.Exists(full);
            if(!folder&&(!File.Exists(full)||!IsModel(full)))continue;
            if(!State.Sources.Any(x=>Same.Equals(x.Path,full)))State.Sources.Add(new(full));
            State.Hidden.RemoveAll(f=>Same.Equals(f,full)||folder&&f.StartsWith(Path.TrimEndingDirectorySeparator(full)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
        }
    }
    public void Remember()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
        var label=StateFile+"-"+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(label,JsonSerializer.Serialize(State,JsonOpts),new UTF8Encoding(false));
            File.Move(label,StateFile,true);
        }finally{if(File.Exists(label))File.Delete(label);}
    }
    public static void ExportPreset(Preset item,string path)=>File.WriteAllText(path,JsonSerializer.Serialize(item,JsonOpts),new UTF8Encoding(false));
    public static Preset ImportPreset(string path)
    {
        var item=JsonSerializer.Deserialize<Preset>(File.ReadAllText(path),JsonOpts)??throw new InvalidDataException("无法识别预设");
        if(string.IsNullOrWhiteSpace(item.Name)||item.Name.Length>64||item.Sun is {Length:not 3}||
            item.Direct is <0 or >2||item.Normal is <0 or >2||new[]{item.GearFill,item.Gloss,item.Fill,item.Contrast,item.Occlusion,item.Shade,item.Length}.Any(x=>x<0||x>1||!float.IsFinite(x)))throw new InvalidDataException("预设数据超出引擎范围。");
        if(item.Sun is {} v && !(System.Numerics.Vector3.Normalize(new(v[0],v[1],v[2])).Z>=.32f))throw new InvalidDataException("预设光源角度超出引擎范围。");
        return item;
    }
}
