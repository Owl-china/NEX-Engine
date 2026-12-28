global using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Text;
using System.Text.RegularExpressions;
namespace Nex.Tools;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        bool test=args.Contains("--self-test");
        try
        {
            string root=Path.GetFullPath(args.Length>0?args[0]:Environment.CurrentDirectory);
            if(args.Length==0)
                for(var d=new DirectoryInfo(AppContext.BaseDirectory);d!=null;d=d.Parent)
                    if(File.Exists(Path.Combine(d.FullName,"rules","OriginalUnits.beta.ini"))){root=d.FullName;break;}
            if(!test && !File.Exists(Path.Combine(root,"rules","OriginalUnits.beta.ini")))
            {
                string desktop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"NEX Engine");
                if(File.Exists(Path.Combine(desktop,"rules","OriginalUnits.beta.ini")))root=desktop;
                else
                {
                    var pick=new OpenFolderDialog{Title="选择 NEX Engine 工程根目录"};
                    if(pick.ShowDialog()!=true)return 0;
                    root=pick.FolderName;
                }
            }
            if(!File.Exists(Path.Combine(root,"rules","OriginalUnits.beta.ini")))throw new DirectoryNotFoundException("请选择 NEX Engine 工程目录。");
            if(args.Length==3 && args[1]=="--benchmark"){Editor.Benchmark(root,args[2]);return 0;}
            var store=new Store(root);
            if(test)
            {
                string log=args[2];
                File.WriteAllText(log,Tests(store,Path.GetDirectoryName(Path.GetFullPath(log))!,args.Length>3?args[3]:null));
                return 0;
            }
            app.ShutdownMode=ShutdownMode.OnMainWindowClose;app.Run(new Editor(store));
            return 0;
        }
        catch(Exception e)
        {
            if(test || args.Contains("--benchmark"))File.WriteAllText(args[2],e.ToString());
            else MessageBox.Show(e.Message,"规则面板",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
    static string Tests(Store store,string temp,string? preview)
    {
        var log=new StringBuilder();
        var index=store.Index;
        if(store.Weather==null)throw new InvalidDataException(store.WeatherError);
        log.AppendLine($"Weather pages={store.Weather.Profiles.Count} fields={store.Weather.Definitions.Count} inherited={store.Files.Sum(f=>f.Fields.Count(x=>x.Virtual && x.Weather!=null))}");
        string Line(Page p)
        {
            string Names(IEnumerable<Page> objects)=>string.Join("、",objects.Distinct().Select(x=>x.Display+" ["+x.Module+"/"+x.Code+"]"));
            return string.Join("\t",p.Module,p.Group,p.Code,p.Display,p.English.Replace("\t"," "),p.SourceName,
                Names(index.In(p).Where(e=>e.From.Group!="坠毁与死亡").Select(e=>e.From)),Names(index.Out(p).Select(e=>e.To)),Names(index.In(p).Where(e=>e.From.Group=="坠毁与死亡").Select(e=>e.From)));
        }
        File.WriteAllLines(Path.Combine(temp,"objects.tsv"),store.Pages.Select(Line).Prepend("模块\t分类\t对象代号\t中文名称\t原名\t数据源\t使用者\t引用对象\t关联判定"),Encoding.UTF8);
        log.AppendLine($"links={store.Pages.Sum(p=>index.Out(p).Count)} bilingual={store.Pages.Count(p=>Catalog.Chinese(p.Display))}");
        var missing=store.Pages.Where(p=>!Catalog.Chinese(p.Display)).Select(p=>p.Code);
        Test(!missing.Any(),"中文对象覆盖 "+string.Join(", ",missing));
        var gun=index.Get("武器","20mmRapid")!;
        Test(index.In(gun).Where(e=>e.Key=="Primary").Select(e=>e.From.Code).ToHashSet().SetEquals(["HARV","BFRT"]) &&
            index.Out(gun).Any(e=>e.To.Code=="HARVWH") && index.Out(gun).Any(e=>e.To.Code=="InvisibleLow") &&
            index.Shared(gun).Contains("战斗要塞"),"采矿车机枪的双向引用及共享提示");
        Test(index.Out(index.Get("载具","HARV")!).Any(e=>e.To.Code=="GAREFN" && e.Key=="Prerequisite · PROC") &&
            index.Out(index.Get("建筑","GATECH")!).Any(e=>e.To.Code=="ForceShieldSpecial"),"科技组前置与超级武器关联");
        Test(index.Out(index.Get("载具","FV")!).Any(e=>e.Key=="EliteWeapon17" && e.To.Code=="CRMissileLauncher"),"精英多功能步兵车第 17 武器槽");
        Test(index.Out(index.Get("AI 指挥","Soviet","AI")!).Any(e=>e.Key=="SquadCore.Assault" && e.To.Code=="APOC") &&
            index.Get("共用规则","MTNK")!.Display.Contains("天启") && index.Get("载具","MTNK")!.Display.Contains("灰熊"),"AI、通用和原版代号区分");
        Test(index.Out(index.Get("美术与动画","GI","Art")!).Any(e=>e.To.Code=="GISequence"),"步兵序列关联");
        void Test(bool ok,string name)
        { if(!ok)throw new Exception(name);log.AppendLine("PASS  "+name); }
        log.AppendLine($"sources={store.Files.Count} pages={store.Pages.Count} fields={store.Files.Sum(f=>f.Fields.Count)}");
        Test(store.Files.SelectMany(s=>s.Fields).ToHashSet().SetEquals(store.Pages.SelectMany(p=>p.Fields)),"每个源字段都有面板入口");
        foreach(var group in store.Pages.GroupBy(p=>p.Group))log.AppendLine($"{group.Key} {group.Count()}");
        var dir=Directory.CreateDirectory(Path.Combine(temp,"panel-"+Guid.NewGuid().ToString("N"))).FullName;
        foreach(var file in store.Files)
        {
            var path=Path.Combine(dir,Path.GetRelativePath(store.Root,file.PathName));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.Copy(file.PathName,path);
        }
        var sidebar=Path.Combine(store.Root,@"Nex.Game\CommandSidebar.cs");
        if(File.Exists(sidebar))File.Copy(sidebar,Path.Combine(dir,@"Nex.Game\CommandSidebar.cs"));
        WeatherTests.Run(store,temp,log);
        var copy=new Store(dir);
        var tank=copy.Pages.Single(p=>p.Module=="Rules" && p.Code=="MTNK" && p.Group=="载具");
        Field Tank(string k)=>tank.Fields.Single(f=>f.Key==k);
        Test(tank.Title.Contains("灰熊") && copy.Pages.Any(p=>p.Code=="APOC" && p.Title.Contains("天启")),"灰熊与天启映射");
        Test(Tank("FireRecovery").Section=="GTNK" && Tank("Strength").Section=="MTNK","属性来源合并");
        Test(copy.Related(Tank("Primary"))?.Fields.Any(f=>f.Key=="Damage")==true && copy.Options(Tank("Primary")).Length>10,"武器关联与下拉框");
        bool invalid=false;
        try{Tank("Strength").Check("-1");}catch(ArgumentException){invalid=true;}
        Test(invalid,"无效生命值拦截");
        var form=new Editor(copy);
        log.AppendLine(form.Audit(temp));
        form.TestHover();
        log.AppendLine("PASS  连续跨行即时高亮、说明独立锁定、移出取消旧任务");
        {
            
            Test(form.TestSelection(preview),"双语检索、下拉更换与还原、双向更新、跨栏返回、编组增删、属性显示");
            log.AppendLine("PASS  Weather 天气全页导航、联动、表格与 INI 同步、局部预设及单项撤销");
        }
        Test(Tank("Strength").Value=="487","表格输入通过校验并进入保存队列");
        Tank("FireRecovery").Value=Tank("FireRecovery").Check("0.23");
        var ai=copy.Pages.Single(p=>p.Code=="Nightmare" && p.Group=="AI 指挥").Fields.Single(f=>f.Key=="OpeningSeconds");
        ai.Value=ai.Check("53");
        var walk=copy.Files.Single(s=>s.Name=="artmd.ini").Fields.Single(f=>f.Section=="GISequence" && f.Key=="Walk");
        walk.Value=walk.Check("8,5,6");
        Tank("Primary").Value=Tank("Primary").Check("20mmRapid");
        var members=copy.Index.Get("AI 指挥","Soviet","AI")!.Fields.Single(f=>f.Key=="SquadCore.Assault");
        members.Value=members.Check("htnk,mtnk");
        var night=copy.Index.Get("载具","SHAD")!;
        Field Flight(string name)=>night.Fields.Single(f=>f.Key==name);
        Flight("Flight.TurnRadius").Value=Flight("Flight.TurnRadius").Check("3.25");
        Flight("FlightAltitude").Value=Flight("FlightAltitude").Check("6.75");
        var helix=copy.Index.Get("向量轨迹","NexHelix")!;
        var grow=helix.Fields.Single(f=>f.Key=="Motion.RadiusGrow");
        grow.Value=grow.Check("0.7");
        var attach=copy.Index.Get("向量轨迹","Motion.Projectiles")!.Fields.Single(f=>f.Key=="MedusaProjectile");
        attach.Value=attach.Check("NexHelix");
        bool rejected=false;
        try{Flight("Flight.TurnRadius").Check("-2");}catch(ArgumentException){rejected=true;}
        Test(rejected,"拒绝负转弯半径");
        rejected=false;
        try{helix.Fields.Single(f=>f.Key=="Motion.NormalVector").Check("0,0,0");}catch(ArgumentException){rejected=true;}
        Test(rejected,"拒绝零法向量");
        const string recovery="Weather.Tornado/HelicopterRecoveryChance";
        var climate=copy.Weather!;
        var chance=climate.Text(climate.Definitions[recovery])=="58"?"57":"58";
        climate.Set(recovery,chance);
        string snapshot=copy.Export(dir);
        Test(Store.Modules.All(m=>File.Exists(Path.Combine(snapshot,m+".ini"))) &&
          File.ReadAllText(Path.Combine(snapshot,"Rules.ini")).Contains("Strength=487") &&
          File.ReadAllText(Path.Combine(snapshot,"Rules.ini")).Contains("Primary=20mmRapid") &&
          File.ReadAllText(Path.Combine(snapshot,"AI.ini")).Contains("SquadCore.Assault=htnk,mtnk") &&
          File.ReadAllText(Path.Combine(snapshot,"Art.ini")).Contains("Walk=8,5,6") &&
          File.ReadAllText(Path.Combine(snapshot,"AI.ini")).Contains("OpeningSeconds=53"),"三份 INI 快照与所选值一致");
        var json=copy.Files.First(s=>s.Name=="FlightCrash.json").Fields.First(f=>f.Key=="Rear");
        json.Value=json.Check("0.367");
        string backup=copy.Save(Path.Combine(dir,"history"));
        string export=Path.Combine(temp,"trial-config","rules");
        Directory.CreateDirectory(export);
        foreach(var source in copy.Files.Where(f=>f.Name=="OriginalBuildings.beta.ini" || f.Fields.Any(k=>k.Changed)))
            File.Copy(source.PathName,Path.Combine(export,source.Name),true);
        var after=new Store(dir);
        Test(after.Files.SelectMany(f=>f.Fields).Count(f=>f.Section=="MTNK" && f.Key=="Strength" && f.Value=="487")==1,"重新读取单位属性");
        Test(after.Index.Out(after.Index.Get("载具","MTNK")!).Any(e=>e.To.Code=="20mmRapid") &&
             after.Index.Get("AI 指挥","Soviet","AI")!.Fields.Any(f=>f.Key=="SquadCore.Assault" && f.Value=="htnk,mtnk"),"英文武器和编组代号写回重读");
        Test(after.Index.Get("载具","SHAD")!.Fields.Single(f=>f.Key=="Flight.TurnRadius").Value=="3.25" &&
             after.Index.Get("向量轨迹","NexHelix")!.Fields.Single(f=>f.Key=="Motion.RadiusGrow").Value=="0.7" &&
             after.Index.Get("向量轨迹","Motion.Projectiles")!.Fields.Single(f=>f.Key=="MedusaProjectile").Value=="NexHelix","飞行及向量新参数重读");
        Test(after.Weather!.Text(after.Weather.Definitions[recovery])==chance,"天气和单位参数共同写入并重读");
        Test(after.RestorePreview(backup)==12,"跨表恢复预览");
        after.Save(Path.Combine(dir,"history"));
        Test(copy.Files.All(f=>f.Bytes.SequenceEqual(File.ReadAllBytes(f.PathName))),"注释、编码与未改数据逐字节还原");
        File.AppendAllText(ai.File.PathName,"\n; external\n");
        bool blocked=false;
        try{copy.Save(Path.Combine(dir,"history"));}catch(IOException){blocked=true;}
        Test(blocked && File.ReadAllBytes(Tank("Strength").File.PathName).SequenceEqual(Tank("Strength").File.Bytes),"冲突中止多文件保存");
        return log.ToString();
    }
}
