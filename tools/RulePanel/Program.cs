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
        bool weatherOnly=args.Length>=3 && args[1]=="--weather-test";
        bool gyreOnly=args.Length>=3 && args[1]=="--gyre-test";
        bool test=gyreOnly || weatherOnly || args.Contains("--self-test");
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
                File.WriteAllText(log,Tests(store,Path.GetDirectoryName(Path.GetFullPath(log))!,args.Length>3?args[3]:null,weatherOnly,gyreOnly));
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
    static string TrialCopy(Store store,string temp)
    {
        var dir=Directory.CreateDirectory(Path.Combine(temp,"panel-"+Guid.NewGuid().ToString("N"))).FullName;
        foreach(var file in store.Files)
        {
            var path=Path.Combine(dir,Path.GetRelativePath(store.Root,file.PathName));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.Copy(file.PathName,path);
        }
        var sidebar=Path.Combine(store.Root,@"Nex.Game\CommandSidebar.cs");
        if(File.Exists(sidebar))File.Copy(sidebar,Path.Combine(dir,@"Nex.Game\CommandSidebar.cs"));
        return dir;
    }

    static string Tests(Store store,string temp,string? preview,bool weatherOnly,bool gyreOnly)
    {
        var log=new StringBuilder();
        if(gyreOnly)
        {
            var trial=TrialCopy(store,temp);
            GyrePanelTests.RoundTrip(trial,log);
            var editor=new Editor(new Store(trial),store.Root);
            if(!editor.TestSelection(preview,gyreOnly:true))throw new InvalidDataException("漩涡界面自测失败");
            log.AppendLine("PASS  漩涡刷新、移动、受力与音效页面，全部实时调音字段可见");
            return log.ToString();
        }
        var index=store.Index;
        if(store.Weather==null)throw new InvalidDataException(store.WeatherError);
        log.AppendLine($"Weather pages={store.Weather.Profiles.Count} fields={store.Weather.Definitions.Count} inherited={store.Files.Sum(f=>f.Fields.Count(x=>x.Virtual && x.Weather!=null))}");
        if(weatherOnly)
        {
            WeatherTests.Run(store,temp,log);
            var editor=new Editor(store,store.Root);
            if(!editor.TestSelection(preview,weatherOnly:true))throw new InvalidDataException("天气界面自测失败");
            log.AppendLine("PASS  Weather 天气全页导航、试算、同场成员、参数编辑、预设与撤销");
            return log.ToString();
        }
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
        var unmatched=store.Files.SelectMany(s=>s.Fields).Where(f=>f.InStudio).ToHashSet();
        unmatched.SymmetricExceptWith(store.Pages.SelectMany(p=>p.Fields).ToHashSet());
        Test(unmatched.Count==0,"每个面板可编辑字段都有入口"+(unmatched.Count==0?"":" · "+string.Join(", ",unmatched.Take(12).Select(x=>x.Address))));
        Test(!store.Pages.Any(p=>p.Fields.Any(f=>Store.Eq.Equals(f.Section,"SnowTracks")))&&
            store.Files.Where(f=>f.Fields.Any(x=>Store.Eq.Equals(x.Section,"SnowTracks"))).All(f=>f.Build().SequenceEqual(f.Bytes)),
            "车辙宽度只编辑车型，保留全局雪地渲染原文");
        foreach(var group in store.Pages.GroupBy(p=>p.Group))log.AppendLine($"{group.Key} {group.Count()}");
        var dir=TrialCopy(store,temp);
        WeatherTests.Run(store,temp,log);
        GyrePanelTests.RoundTrip(dir,log);
        VolcanoPanelTests.RoundTrip(dir,log);
        var copy=new Store(dir);
        var maps=copy.Files.SelectMany(file=>file.Fields).Where(f=>f.Layout).ToArray();
        Test(maps.Length>0&&maps.Select(f=>f.Key).Distinct(Store.Eq).Count()==maps.Length,"素材操作图按运行时代号去重，共 "+maps.Length+" 条");
        var draft=maps.Single(f=>f.Key=="shad");
        try
        {
            const string testValue="B:0,0.55,0/E:-0.75,0,0/P:1,0,0.1/S:-0.1,0,0/3:0,0|0.3,0|0,1/N:B1|0.05,0,0|0,0,20|0,0,0|0.1,0,0|-|0.2,0,0";
            draft.Value=draft.Check(testValue);
            File.WriteAllBytes(draft.File.PathName,draft.File.Build());
            var rebound=new Store(dir).Index.Get("载具","SHAD")!.Fields.Single(x=>x.Layout);
            Test(rebound.Present&&rebound.Value==testValue,"操作图写入副本并重新打开");
            rebound.Value="";
            Test(!new UTF8Encoding().GetString(rebound.File.Build()).Contains("shad="+testValue),"恢复默认移除操作图覆盖");
        }
        finally{draft.Value=draft.Original;File.WriteAllBytes(draft.File.PathName,draft.File.Bytes);}
        Test(!copy.Pages.SelectMany(p=>p.Fields).Any(f=>Store.Eq.Equals(f.Section,"SnowTracks")),"全局雪地胎纹参数不进入调试板");
        var widths=maps.Single(f=>f.Key=="gtnk");
        try
        {
            var shape=Nex.Core.ModelLayout.Parse(widths.Value);
            shape.SnowTracks=new(.92f,.23f);
            widths.Value=widths.Check(shape.Encode());
            File.WriteAllBytes(widths.File.PathName,widths.File.Build());
            var loaded=new Store(dir).Index.Get("载具","MTNK")!.Fields.Single(x=>x.Layout);
            Test(loaded.Value==shape.Encode(),"灰熊车辙宽度写入与重读");
        }
        finally{widths.Value=widths.Original;File.WriteAllBytes(widths.File.PathName,widths.File.Bytes);}
        var tank=copy.Pages.Single(p=>p.Module=="Rules" && p.Code=="MTNK" && p.Group=="载具");
        Field Tank(string k)=>tank.Fields.Single(f=>f.Key==k);
        Test(tank.Title.Contains("灰熊") && copy.Pages.Any(p=>p.Code=="APOC" && p.Title.Contains("天启")),"灰熊与天启映射");
        Test(Tank("FireRecovery").Section=="GTNK" && Tank("Strength").Section=="MTNK","属性来源合并");
        Test(copy.Related(Tank("Primary"))?.Fields.Any(f=>f.Key=="Damage")==true && copy.Options(Tank("Primary")).Length>10,"武器关联与下拉框");
        bool invalid=false;
        try{Tank("Strength").Check("-1");}catch(ArgumentException){invalid=true;}
        Test(invalid,"无效生命值拦截");
        var timers=copy.Files.SelectMany(s=>s.Fields).Where(x=>x.AutoTime!=null).ToArray();
        Test(timers.Count(f=>f.Key=="BuildTimeSeconds")==Nex.Core.ProductCatalog.All.Count+Nex.Core.BuildingCatalog.All.Length+3 &&
            timers.Count(f=>f.Key=="DeploySeconds")==2,"生产目录、阵营分支、建筑和两座建造场的秒数入口");
        var timer=Tank("BuildTimeSeconds");
        Test(timer.Section=="GTNK" && timer.Check("0.1")=="0.1" && timer.Check("86400")=="86400","工期段名与边界");
        foreach(var s in new[]{"-1","0","86401","NaN","Infinity","1s"})
        {
            bool bad=false;
            try{timer.Check(s);}catch(ArgumentException){bad=true;}
            Test(bad,"工期输入拦截 "+s);
        }
        var clockDir=Path.Combine(temp,"clock-test");
        Directory.CreateDirectory(clockDir);
        File.WriteAllLines(Path.Combine(clockDir,"expected.tsv"),timers.Select((x,i)=>string.Join("\t",x.Section,x.Key,
            x.Value.Length>0?x.Value:x.DefaultText,(i+1.25).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        for(int i=0;i<timers.Length;i++)timers[i].Value=timers[i].Check((i+1.25).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var overlay=timer.File;
        string outfile=Path.Combine(clockDir,overlay.Name);
        File.WriteAllBytes(outfile,overlay.Build());
        var parsed=new Source(outfile);
        Test(timers.All(x=>parsed.Fields.Single(y=>y.Section==x.Section && y.Key==x.Key).Value==x.Value),"全部工期写入副本并逐项重读");
        foreach(var f in timers)f.Value=f.Original;
        Test(overlay.Build().SequenceEqual(overlay.Bytes),"工期重置无写入");
        var options=copy.Files.SelectMany(x=>x.Fields).Where(f=>f.Simple).ToList();
        Test(options.All(f=>!f.Virtual || !f.Present) && options.All(f=>f.Switch || f.Minimum.HasValue),"简单参数默认继承");
        log.AppendLine($"数值 {options.Count(f=>!f.Switch)}，开关 {options.Count(f=>f.Switch)}，字段类型 {options.Select(f=>f.Key.Split('.').Last()).Distinct().Count()}");
        Field ToolParam(string section,string key)=>options.Single(f=>f.Section==section&&f.Key==key);
        foreach(var (f,v) in new[]{(ToolParam("NexDamageSmoke","Threshold"),"2"),(ToolParam("Orders","UI.Spacing"),"0.2"),
            (ToolParam("GUNFIRE","FrameSeconds"),"NaN"),(ToolParam("GUNFIRE","Crater"),"x")})
        {
            bool invalidValue=false;
            try{f.Check(v);}catch(ArgumentException){invalidValue=true;}
            Test(invalidValue,"输入校验 "+f.Caption);
        }
        var min=ToolParam("Laser","MinDamage");var max=ToolParam("Laser","MaxDamage");
        min.Value="5";max.Value="1";
        bool conflicting=false;
        try{SimpleOptions.Validate(min.File);}catch(ArgumentException){conflicting=true;}
        Test(conflicting,"死亡条件上下限冲突");
        min.Value=min.Original;max.Value=max.Original;
        var scratch=Path.Combine(temp,"simple-test");
        Directory.CreateDirectory(scratch);
        foreach(var f in options.Where(f=>f.Virtual))
        {
            var value=f.Switch?"yes":f.Key switch{
                "Threshold"=>"0.65","FrameSeconds"=>"0.05","MinAltitude"=>"0.1","MinDamage" or "MinEnergy" or "MinDamageRatio"=>"0",
                "MaxHeight" or "MaxDamage" or "MaxDamageRatio" or "MaxOverkill" or "MaxEnergy"=>"1000",_=>"1"};
            f.Value=f.Check(value);
        }
        foreach(var group in options.GroupBy(f=>f.File))
        {
            var file=group.Key;
            SimpleOptions.Validate(file);
            string filepath=Path.Combine(scratch,file.Name);
            File.WriteAllBytes(filepath,file.Build());
            var readback=new Source(filepath);
            var lookup=readback.Fields.ToLookup(f=>(f.Section,f.Key));
            Test(group.All(f=>lookup[(f.Section,f.Key)].Single().Value==f.Value),file.Name+" 数值开关重读");
            foreach(var f in group)f.Value=f.Original;
            Test(file.Build().SequenceEqual(file.Bytes),file.Name+" 清空无残留");
        }
        var form=new Editor(copy,store.Root);
        log.AppendLine(form.Audit(temp));
        form.TestHover();
        log.AppendLine("PASS  连续跨行即时高亮、说明独立锁定、移出取消旧任务");
        {
            
            Test(form.TestSelection(preview),"双语检索、下拉更换与还原、双向更新、跨栏返回、编组增删、属性显示");
            log.AppendLine("PASS  八款风格即时切换与经典还原、控件和渐变同步、偏好重读、无效偏好、未保存输入和夜鹰操作点保留");
            log.AppendLine("PASS  启动工作区面积 75%、居中、多屏坐标、窄屏切栏、分栏限幅、说明和开关同步");
            log.AppendLine("PASS  数值拖动与事件密度无关，反向、取消、停顿、整段撤销及草稿计数");
            log.AppendLine("PASS  高精度滚轮、关闭的下拉框保护、连续浏览、页缓存失效及输入校验");
            log.AppendLine("PASS  相机平移、指针缩放、视图独立、坐标往返、复位与拾取同步");
            log.AppendLine("PASS  主窗口素材页、对象搜索、跨模块保留、输入校验、切换保护、甲板与炮塔往返、画布扩展、草稿与撤销");
            log.AppendLine("PASS  素材操作图与调试草稿（本地素材可用时检查三视图、透视与反向拖动、部件移动与旋转、中心与挂点、红色所属色、炮塔和炮管、甲板和格纳库、夜鹰分件、步兵、建筑叠图、巨炮炮管和车辙宽度）");
            log.AppendLine("PASS  前哨调试内存快照、正式输出勾选、地图权限隔离与未写盘检查");
            log.AppendLine("PASS  调试台分组、收藏、同类对比、批量校验、预设往返、撤销重做、模型映射及可用素材预览");
            log.AppendLine("PASS  Weather 天气全页导航、联动、表格与 INI 同步、局部预设及单项撤销");
        }
        Test(Tank("Strength").Value=="487","表格输入通过校验并进入保存队列");
        timer.Value=timer.Check("12.75");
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
        var airPages=copy.Pages.Where(p=>p.Fields.Any(f=>f.DriveOwner!=null)).ToArray();
        bool HasFlightControls(Page page)
        {
            var controls=page.Fields.Where(f=>f.OptionalFlight).ToArray();
            bool rotor=page.Fields.Any(f=>f.Key=="Helicopter" && FlightControls.On(f.Value));
            var specs=Nex.Core.FlightTuning.Settings.Concat(Nex.Core.FlightDriveTuning.Settings)
                .Where(s=>s.Kind=="全"||s.Kind==(rotor?"旋":"固"));
            return specs.All(s=>controls.Count(f=>f.Key==s.Key)==1) &&
                controls.All(f=>Tuning.IsMovement(f) && Nex.Studio.StudioProtocol.Live(f.File.Name,f.Section,f.Key));
        }
        Test(airPages.Contains(night) && airPages.All(HasFlightControls),"固定翼与直升机的飞行动力、姿态、进近与掉头字段可检索并实时发送");
        Field Jet(string key)=>copy.Index.Get("飞机","ORCA")!.Fields.Single(f=>f.Key==key);
        var turnRate=Jet("Flight.TurnRate");
        Test(Jet("Flight.TurnRadius").DefaultText=="4.5" && Jet("Flight.BankGain").DefaultText=="0.38" &&
            Jet("TurnRampSeconds").Section=="Drive.orca","入侵者采用动力段中的实际转弯和倾侧参数");
        turnRate.Value=turnRate.Check("90");
        Test(Jet("Flight.TurnRadius").DefaultText=="0","转速覆盖不会显示失效的默认半径");
        turnRate.Value=turnRate.Original;
        Field Deck(string key)=>copy.Index.Get("飞机","ORCA_CV")!.Fields.Single(f=>f.Key==key);
        Test(Deck("Flight.TurnRadius").DefaultText=="0" && Deck("Enabled").Section=="Drive.orca_cv",
            "舰载机保持独立动力参数");
        foreach(var value in new[]{"-0.1","5.01","NaN","Infinity"})
        {
            bool bad=false;
            try{Flight("Flight.HelicopterReversePauseSeconds").Check(value);}catch(ArgumentException){bad=true;}
            Test(bad,"拒绝非法掉头停顿 "+value);
        }
        var edits=new (Field f,string value)[]{
            (Flight("Flight.HelicopterReversePauseSeconds"),"0.4"),
            (Flight("Flight.HelicopterReverseBrakeSeconds"),"0.2"),
            (Flight("Flight.HelicopterReverseAngle"),"160"),
            (Flight("DriftSeconds"),"0.32"),(Flight("SlideDistance"),"2.75"),
            (Jet("TurnRampSeconds"),"0.55"),(Deck("Enabled"),"yes"),(Deck("TurnRampSeconds"),"0.65")};
        foreach(var (f,value) in edits)f.Value=f.Check(value);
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
        Test(edits.All(edit=>after.Files.Single(s=>s.Name==edit.f.File.Name).Fields
            .Single(f=>Store.Eq.Equals(f.Section,edit.f.Section)&&f.Key==edit.f.Key).Value==edit.value),
            "直升机掉头、侧移和固定翼、舰载机动力分段保存重读");
        var pause=after.Index.Get("载具","SHAD")!.Fields.Single(f=>f.Key=="Flight.HelicopterReversePauseSeconds");
        pause.Value=pause.Check("");
        Test(!pause.Present && pause.DefaultText=="0.3" &&
            !pause.File.Codec.GetString(pause.File.Build()).Contains("Flight.HelicopterReversePauseSeconds="),"删除掉头停顿覆盖后恢复默认");
        pause.Value=pause.Original;
        Test(after.Files.SelectMany(f=>f.Fields).Count(f=>f.Section=="MTNK" && f.Key=="Strength" && f.Value=="487")==1,"重新读取单位属性");
        Test(after.Index.Out(after.Index.Get("载具","MTNK")!).Any(e=>e.To.Code=="20mmRapid") &&
             after.Index.Get("AI 指挥","Soviet","AI")!.Fields.Any(f=>f.Key=="SquadCore.Assault" && f.Value=="htnk,mtnk"),"英文武器和编组代号写回重读");
        Test(after.Index.Get("载具","SHAD")!.Fields.Single(f=>f.Key=="Flight.TurnRadius").Value=="3.25" &&
             after.Index.Get("向量轨迹","NexHelix")!.Fields.Single(f=>f.Key=="Motion.RadiusGrow").Value=="0.7" &&
             after.Index.Get("向量轨迹","Motion.Projectiles")!.Fields.Single(f=>f.Key=="MedusaProjectile").Value=="NexHelix","飞行及向量新参数重读");
        Test(after.Weather!.Text(after.Weather.Definitions[recovery])==chance,"天气和单位参数共同写入并重读");
        var savedTimer=after.Index.Get("载具","MTNK")!.Fields.Single(x=>x.Key=="BuildTimeSeconds");
        Test(savedTimer.Value=="12.75","建造时间正式保存副本重读");
        savedTimer.Value=savedTimer.Check("");
        Test(!savedTimer.Present&&!new System.Text.UTF8Encoding().GetString(savedTimer.File.Build()).Contains("[GTNK]"+Environment.NewLine+"BuildTimeSeconds="),"清空秒数移除覆盖");
        savedTimer.Value=savedTimer.Original;
        Test(after.RestorePreview(backup)==(timer.Changed?13:12)+edits.Count(e=>e.f.Changed),"跨表恢复预览");
        after.Save(Path.Combine(dir,"history"));
        Test(copy.Files.All(f=>f.Bytes.SequenceEqual(File.ReadAllBytes(f.PathName))),"注释、编码与未改数据逐字节还原");
        File.AppendAllText(ai.File.PathName,"\n; external\n");
        bool blocked=false;
        try{copy.Save(Path.Combine(dir,"history"));}catch(IOException){blocked=true;}
        Test(blocked && File.ReadAllBytes(Tank("Strength").File.PathName).SequenceEqual(Tank("Strength").File.Bytes),"冲突中止多文件保存");
        return log.ToString();
    }
}
