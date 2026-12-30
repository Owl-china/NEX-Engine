using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

internal static class Program
{
    static int Main(string[] args)
    {
        try
        {
            var asm=Assembly.GetExecutingAssembly();
            string Meta(string name)=>asm.GetCustomAttributes<AssemblyMetadataAttribute>().Single(m=>m.Key==name).Value!;
            var root=Meta("NexRoot");
            var bin=Path.GetFullPath(Meta("NexBin"));
            if(!File.Exists(Path.Combine(bin,"Nex.dll")))throw new FileNotFoundException("未找到战役版 Nex.dll，请检查 "+bin);
            string path=Path.GetFullPath(args.FirstOrDefault()??"地图编辑器.html");
            if(!path.EndsWith(".html",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("输出文件应为 HTML");
            AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",bin+Path.DirectorySeparatorChar);
            AssemblyLoadContext.Default.Resolving+=(context,name)=>
            {
                string f=Path.Combine(bin,name.Name+".dll");
                return File.Exists(f)?context.LoadFromAssemblyPath(f):null;
            };
            using var reader=new StreamReader(asm.GetManifestResourceStream("Viewer.html")!);
            var template=reader.ReadToEnd();
            if(!template.Contains("/*DATA*/"))throw new InvalidDataException("缺少数据插槽");
            string json=Export(root);
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(tmp,template.Replace("/*DATA*/",json),new UTF8Encoding(false));
            File.Move(tmp,path,true);
            Console.WriteLine(path);
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string Export(string root)
    {
        var log=new StringWriter();
        var err=Console.Error;
        Console.SetError(log);
        try {
        Ra2Game.LoadRules(null);
        var settings=CampaignSession.Settings();
        var options=settings.GetSection("CampaignTriggers")!;
        var content=Path.Combine(root,"assets","YR");
        using var catalog=MapCatalog.Load(content);
        var maps=new List<object>();
        int total=0;
        foreach(var entry in catalog.CampaignMaps.Where(m=>m.Mission!=null)
            .OrderBy(m=>m.Mission!.Edition.Expansion).ThenBy(m=>m.Mission!.Scenario,StringComparer.Ordinal))
        {
            var m=entry.Mission!;
            var d=m.ReadScenario();
            var baseIni=IniFile.ParseText(Encoding.Latin1.GetString(m.Source.Span));
            var world=new GameWorld(entry.WorldSize,entry.WorldSize);
            var session=new CampaignSession(world,entry.Map,m,settings,m.Scenario.StartsWith("SOV")?Faction.Soviet:Faction.Allied,AiDifficulty.Normal);
            var ts=session.Triggers;
            total+=ts.Count;
            var typeLookup=typeof(CampaignSession).GetMethod("Type",BindingFlags.Instance|BindingFlags.NonPublic);
            string? Type(int kind,int num)=>typeLookup?.Invoke(session,[kind,num]) as string;
            var state=Enumerable.Range(0,3).Select(i=>new CampaignTriggers(d,i,options).Items).ToArray();
            Dictionary<string,string> Rows(string s)=>new(d.GetSection(s)?.Values??new Dictionary<string,string>(),StringComparer.OrdinalIgnoreCase);
            var tags=Rows("Tags");
            var vars=Rows("VariableNames");
            var points=Rows("Waypoints");
            var cells=Rows("CellTags");
            var objects=new List<object>();
            foreach(var (sec,col) in new[]{("Structures",6),("Units",7),("Infantry",8),("Aircraft",7)})
            foreach(var (id,row) in Rows(sec)){
                var p=row.Split(',',StringSplitOptions.TrimEntries);
                string tag=d.ReadString("ObjectTags",sec+"."+id)??p.ElementAtOrDefault(col)??"";
                if(p.Length>=5 && tags.ContainsKey(tag))objects.Add(new {sec,id,tag,house=p[0],code=p[1],x=p[3],y=p[4]});
            }
            var teams=new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
            foreach(var id in Rows("TeamTypes").Values.Distinct(StringComparer.OrdinalIgnoreCase)){
                var def=Rows(id);
                if(def.Count==0)continue;
                string F(string k)=>def.GetValueOrDefault(k)??"";
                var force=Rows(F("TaskForce"));
                var script=Rows(F("Script"));
                teams[id]=new{name=F("Name"),house=F("House"),tag=F("Tag"),wp=CampaignTeams.Waypoint(F("Waypoint")),forceId=F("TaskForce"),scriptId=F("Script"),force,script};
            }
            var rows=ts.Items.Select((t,i)=>{
                string R(string s)=>d.ReadString(s,t.Id)??"";
                var raw=new[]{R("Triggers"),R("Events"),R("Actions")};
                bool changed=new[]{"Triggers","Events","Actions"}.Where((s,k)=>baseIni.ReadString(s,t.Id)!=raw[k]).Any();
                var next=raw[0].Split(',',StringSplitOptions.TrimEntries)[1];
                return new {
                    id=t.Id,name=t.Name,house=t.House,tag=t.Tag,mode=t.Mode,next,raw,changed,
                    state=state.Select(a=>a[i].Enabled?2:a[i].Allowed?1:0),
                    e=t.Events.Select(e=>new object?[]{e.Kind,e.Type,e.Value,e.Extra,
                        e.Kind is 19 or 20 or 21 or 22 or 32 or 57?Type(e.Kind,e.Number):session.Opening.House(e.Number)}),
                    a=t.Actions.Select(a=>new object?[]{a.Kind,a.Type,a.Value,a.P3,a.P4,a.P5,a.P6,a.Waypoint,
                        CampaignTeams.Waypoint(a.Waypoint),session.Opening.House(a.Number),a.Kind switch{
                        11 or 103=>m.Edition.Text(a.Value),
                        10 or 100 or 117=>m.Edition.Film(a.Number)?.Name,
                        19 or 21=>m.Voices.FirstOrDefault(v=>v.Event.Equals(a.Value,StringComparison.OrdinalIgnoreCase)) is {} voice?m.Edition.Caption(voice):null,
                        _=>null}})
                };
            }).ToArray();
            maps.Add(new {ed=m.Edition.Expansion?"YR":"RA2",file=m.Scenario,title=m.ShortTitle,player=session.Opening.PlayerHouse,
                size=d.ReadString("Map","Size"),tags,vars,points,cells,objects,teams,rows,errors=ts.InvalidRows});
        }
        if(maps.Count!=40||total==0)throw new InvalidDataException($"未读到完整战役库（{maps.Count} 关），保留上一次的查看文件。");
        Console.WriteLine($"{maps.Count} 关 / {total} 条触发");
        var warnings=log.ToString().Split('\n').Where(s=>s.Contains("Campaign patch ignored")).Distinct().ToArray();
        return JsonSerializer.Serialize(new{maps,created=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            unit=options.ReadString("TimeUnitSeconds"),any=options.ReadInt("AnyHouse",-1),jitter=options.ReadInt("RandomDelayPercent",50),
            scripts=settings.GetSection("CampaignScripts")!.Values,warnings});
        } finally {Console.SetError(err);}
    }
}
