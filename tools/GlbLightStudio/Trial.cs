using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Profile=Nex.Engine.MeshUnitProfile;

namespace LightStudio;

// 只回收本次试装复制且未被改动的文件。日志、未登记文件和用户原件均保留。
internal sealed class TrialRun(string folder,ProcessStartInfo info):IDisposable
{
    public string Folder {get;}=folder;
    public ProcessStartInfo Info {get;}=info;
    readonly Dictionary<string,(long size,long time)> owned=new(StringComparer.OrdinalIgnoreCase);
    private void Track(string path){
        var file=new FileInfo(path);
        owned.Add(file.FullName,(file.Length,file.LastWriteTimeUtc.Ticks));
    }
    public void Copy(string source,string target){
        File.Copy(source,target,false);Track(target);
    }
    public void Write(string path,byte[] content){
        using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))f.Write(content);
        Track(path);
    }
    public void Dispose(){
        foreach(var (path,stamp) in owned){
            try{
                var file=new FileInfo(path);
                if(file.Exists&&(file.Attributes&FileAttributes.ReparsePoint)==0&&
                    (file.Length,file.LastWriteTimeUtc.Ticks)==stamp&&!file.IsReadOnly)
                    file.Delete();
            }catch(Exception e)when(e is UnauthorizedAccessException or IOException){}
        }
        owned.Clear();
    }
}
internal static class Trial
{
    public static bool IsUnit(string id)=>Regex.IsMatch(id,@"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,62}\z");
    public static string FindEngine(Library lib){
        foreach(var folder in lib.BetaCandidates()){
            string dll=Path.Combine(folder,"Nex.Engine.dll");
            if(!File.Exists(dll)||!File.Exists(Path.Combine(folder,"Nex.exe"))||!File.Exists(Path.Combine(folder,"rules","rulesmd.beta.ini")))continue;
            var names=Encoding.ASCII.GetString(File.ReadAllBytes(dll));
            if(names.Contains("get_CenterBody")&&names.Contains("get_LightDirection")&&names.Contains("get_MeshShift"))return folder;
        }
        throw new IOException("未找到带模型居中支持的 NEX Beta。请用当前 NEX 源码构建 Beta，或在 library.json 中指定 BetaRoot。");
    }
    public static string[] SideFiles(string asset){
        using var stream=File.OpenRead(asset);
        bool glb=Path.GetExtension(asset).Equals(".glb",StringComparison.OrdinalIgnoreCase);
        JsonDocument doc;
        if(glb){
            using var br=new BinaryReader(stream,Encoding.UTF8,true);
            if(br.ReadUInt32()!=0x46546C67||br.ReadUInt32()!=2)throw new InvalidDataException("无法读取 GLB 文件头。");
            br.ReadUInt32();int len=br.ReadInt32();if(len<2 || len>stream.Length-20 || br.ReadUInt32()!=0x4E4F534A)throw new InvalidDataException("GLB 元数据不完整。");
            doc=JsonDocument.Parse(br.ReadBytes(len));
        }else doc=JsonDocument.Parse(stream);
        using(doc){
            var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dir=Path.GetDirectoryName(Path.GetFullPath(asset))!;
            foreach(string key in new[]{"buffers","images"}){
                if(!doc.RootElement.TryGetProperty(key,out var items))continue;
                foreach(var elem in items.EnumerateArray()){
                    if(!elem.TryGetProperty("uri",out var uri))continue;
                    var s=uri.GetString();if(string.IsNullOrWhiteSpace(s)||s.StartsWith("data:",StringComparison.OrdinalIgnoreCase))continue;
                    string relative=Uri.UnescapeDataString(s);
                    if(Path.IsPathRooted(relative)||relative.Contains(':'))throw new IOException("隔离试装需要模型目录内的相对资源路径。");
                    var full=Path.GetFullPath(relative,dir);var clean=Path.GetRelativePath(dir,full);
                    if(Path.IsPathRooted(clean)||clean==".."||clean.StartsWith(".."+Path.DirectorySeparatorChar))throw new IOException("外部依赖超出模型文件夹，请将资源打包成 GLB 后试装。");
                    if(File.Exists(full))files.Add(clean);
                }
            }
            return files.ToArray();
        }
    }
    public static TrialRun Prepare(Library lib,Rig r,Profile p,string id,string? shot=null){
        if(!IsUnit(id))throw new InvalidDataException("需要有效的 NEX 单位编号。");
        r.CheckAsset();
        string bin=FindEngine(lib);
        string yr=Path.Combine(lib.Engine,"assets","YR");
        if(!File.Exists(Path.Combine(yr,"ra2.mix")))throw new IOException("没有找到本机 NEX 游戏资源。请核对引擎目录。");
        string folder=Path.Combine(lib.Root,"local","trials",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..7]);
        string source=Path.GetDirectoryName(r.Asset)!;
        string dir=Path.Combine(folder,"mesh");
        string dst=Path.Combine(dir,id+Path.GetExtension(r.Asset).ToLowerInvariant());
        var info=new ProcessStartInfo(Path.Combine(bin,"Nex.exe")){UseShellExecute=false,WorkingDirectory=bin};
        var run=new TrialRun(folder,info);
        try{
            Directory.CreateDirectory(dir);
            run.Copy(r.Asset,dst);
            foreach(var suffix in new[]{".png",".mask.png",".orm.png"}){
                string side=Path.ChangeExtension(r.Asset,suffix);
                if(File.Exists(side))run.Copy(side,Path.ChangeExtension(dst,suffix));
            }
            foreach(string name in SideFiles(r.Asset)){
                var target=Path.Combine(dir,name);
                var original=Path.Combine(source,name);
                if(File.Exists(target)){
                    if(!File.ReadAllBytes(original).SequenceEqual(File.ReadAllBytes(target)))throw new IOException("模型引用的贴图与试装名称冲突。");
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                run.Copy(original,target);
            }
            run.Write(Path.ChangeExtension(dst,".mesh.ini"),r.Config.Serialize(p));
            run.Write(Path.Combine(dir,"mesh-units.txt"),Encoding.UTF8.GetBytes(id+"\n"));
            if(Profile.Load(dst)!=p)throw new InvalidDataException("试装配置回读失败。");
            if(shot!=null){
                foreach(var arg in new[]{"--shot",shot,"24","12"})info.ArgumentList.Add(arg);
                info.WindowStyle=ProcessWindowStyle.Hidden;
            }
            foreach(var arg in new[]{"--mode","frontier","--map","0","--faction","allied"})info.ArgumentList.Add(arg);
            info.Environment["NEX_ASSETS"]=dir;info.Environment["RA2_DIR"]=yr;
            info.Environment["NEX_QUALITY"]="Low";info.Environment["TEMP"]=folder;info.Environment["TMP"]=folder;
            info.Environment.Remove("NEX_FRONTIER_STUDIO_SESSION");info.Environment.Remove("NEX_FRONTIER_STUDIO_OPPONENT");
            return run;
        }catch{run.Dispose();throw;}
    }
}
public partial class MainWindow
{
    void PlayClick(object sender,RoutedEventArgs e){
        if(rig==null)return;
        var m=MenuFor(sender);
        Entry(m,"五境前哨  ·  借用灰熊位看模型",()=>RunUi(()=>Launch("gtnk")));
        if(!rig.ID.Equals("gtnk",StringComparison.OrdinalIgnoreCase))
            Entry(m,"按原编号 "+rig.ID+" 试装",()=>RunUi(()=>Launch(rig!.ID)),Trial.IsUnit(rig.ID));
        m.IsOpen=true;
    }
    async Task Launch(string type){
        if(rig==null||busy)return;
        var p=current;var r=rig;
        Play.IsEnabled=false;
        try{
            Say("正在建立隔离试装目录…");
            using var run=await Task.Run(()=>Trial.Prepare(lib,r,p,type));
            if(closing)return;
            using var process=Process.Start(run.Info)??throw new IOException("游戏没有启动。");
            Say("五境前哨试装已启动，槽位 "+type+"。原模型和清单未改变。");
            await process.WaitForExitAsync();
            var log=Path.Combine(run.Folder,"nex-mesh.log");
            if(!closing&&rig==r&&(!File.Exists(log)||!File.ReadLines(log).Any(t=>t.Contains(type+" <- ",StringComparison.OrdinalIgnoreCase))))
                Say("这次进图没有记录该单位，请用灰熊位试装。",true);
        }finally{Play.IsEnabled=true;}
    }
}
