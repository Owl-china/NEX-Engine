using Nex.Tools.Weather;
using System.Text;
using System.Text.Json;
namespace Nex.Tools;

static class WeatherTests
{
    public static void Run(Store project,string temp,StringBuilder log)
    {
        static void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidDataException("Weather test "+label);
        }
        static WeatherBook Bound(Store store)=>store.Weather??throw new InvalidDataException(store.WeatherError);
        var live=Bound(project);
        string dir=Directory.CreateDirectory(Path.Combine(temp,"weather-"+Guid.NewGuid().ToString("N"))).FullName;
        foreach(var file in project.Files)
        {
            string target=Path.Combine(dir,Path.GetRelativePath(project.Root,file.PathName));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target,file.Bytes);
        }
        string catalog=Path.Combine(dir,WeatherBook.Configuration);
        if(File.Exists(live.CatalogPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(catalog)!);
            File.Copy(live.CatalogPath,catalog);
        }
        var store=new Store(dir);
        var book=Bound(store);
        var defs=book.Definitions.Values;
        var ids=defs.Where(d=>d.Writable).Select(d=>d.Id).ToHashSet(StringComparer.Ordinal);
        Check(book.Pages.SelectMany(book.For).Select(d=>d.Id).ToHashSet().SetEquals(book.Definitions.Keys),"页面覆盖");
        foreach(var choice in book.Current.Weather)
        {
            var page=book.Pages.Single(p=>p.Code==choice.Id && p.Group==WeatherBook.ByType);
            Check(book.For(page).Where(f=>f.Writable).Select(d=>d.Id).ToHashSet().SetEquals(
                book.Current.ForWeather(choice.Id).Select(c=>c.Field.Id)),"天气关联 "+choice.Id);
        }
        string baseline=book.Export();
        Check(book.HasSchedule && book.Pages.Any(p=>p.Code=="Schedule"),"公共排程页面");
        foreach(var name in book.Profiles.Keys)
            Check(book.Definitions.ContainsKey($"Weather.{name}/Weight"),name+" 基础票数");
        book.Import("""{"Weather.Schedule/Enabled":true,"Weather.Schedule/Companions":true,"Weather.Schedule/VolcanicDry":true,"Weather.Rain/Theaters":["TEM","VOL"],"Weather.Rain/Weight":7,"Weather.Rain/Enabled":true,"Weather.Rain/StartHour":22,"Weather.Rain/EndHour":3}""");
        var plan=book.DraftSchedule();
        Check(plan.Weight(Nex.Core.WeatherType.Rain,Nex.Core.WeatherClimate.Temperate,true,true,23)==7 &&
            plan.Weight(Nex.Core.WeatherType.Rain,Nex.Core.WeatherClimate.Temperate,true,true,5)==0 &&
            plan.Weight(Nex.Core.WeatherType.Rain,Nex.Core.WeatherClimate.Volcanic,true,true,23)==0,
            "未保存的跨夜时段与火山禁雨");
        book.Import("""{"Weather.Sandstorm/Mix.DES":100,"Weather.Sandstorm/MixMembers.DES":["Heat","FireWhirl","DustDevil"],"Weather.Sandstorm/Enabled":true,"Weather.Sandstorm/Theaters":["DES"],"Weather.Sandstorm/Weight":10,"Weather.Sandstorm/Weight.DES":10,"Weather.Sandstorm/StartHour":10,"Weather.Sandstorm/EndHour":20}""");
        var mixed=book.DraftSchedule();
        var sand=mixed.GroupFor(Nex.Core.WeatherType.Sandstorm,Nex.Core.WeatherClimate.Desert);
        Check(sand is {Percent:100} && sand.Value.Members.Contains(Nex.Core.WeatherType.Heat) &&
            sand.Value.Members.Contains(Nex.Core.WeatherType.DustDevil) &&
            sand.Value.Members.Contains(Nex.Core.WeatherType.FireWhirl),"多成员名单共享一个概率");
        book.Import("""{"Weather.Sandstorm/MixMembers.DES":["Heat"]}""");
        Check(book.DraftSchedule().GroupFor(Nex.Core.WeatherType.Sandstorm,Nex.Core.WeatherClimate.Desert)?.Members==
            new Nex.Core.WeatherMembers(Nex.Core.WeatherType.Heat),"只勾选一个成员不改组概率");
        book.Import(baseline);
        Check(JsonSerializer.Deserialize<JsonElement>(baseline).EnumerateObject().Select(p=>p.Name).ToHashSet().SetEquals(ids),"预设字段");
        Check(book.Import(baseline)==0 && !store.Changes.Any(),"载入当前预设不产生覆盖");
        foreach(var input in new[]{
            """{"Weather.View/LensStrength":0.32,"Weather.Tornado/HelicopterRecoveryChance":101}""",
            """{"Weather.View/LensStrength":1.2,"AlliedRadar/Clear":"Rain"}""",
            """{"Weather.Tornado/MinSeconds":120,"Weather.Tornado/MaxSeconds":119}""",
            """{"Weather.View/LensStrength":1,"Weather.View/LensStrength":0.1}""",
            """{"Weather.Tornado/Enabled":1}""",
            """{"Weather.Tornado/Theaters":["TEM","TEM"]}""",
            """{"Weather.Tornado/CrashTypes":["abc;injected"]}""",
            """{"Weather.Tornado/Weight":1.75}""",
            """{"Weather.Weight.Vehicle/shad":0}""",
            """{"Weather.Tornado/UnknownKey":true}"""
        })
        {
            bool rejected=false;
            try{book.Import(input);}catch(InvalidDataException){rejected=true;}
            Check(rejected && !store.Changes.Any() && baseline==book.Export(),"非法预设应全部拒绝 "+input);
        }
        log.AppendLine($"PASS  Weather {ids.Count} 项预设往返，{defs.Count-ids.Count} 项只读，分组与无效批处理");

        // The complete set of readers must agree on number, bool, enum, list, weight and tuple encoding.
        var patch=new Dictionary<string,object?>();
        void Put(string id,object? a,object? b)
        {
            var d=book.Definitions[id];
            bool same=WeatherBook.Same(d,book.Initial[id].Value,JsonSerializer.SerializeToElement(a));
            patch.Add(id,same?b:a);
        }
        Put("Weather.DustDevil/HelicopterRecoveryChance",65,55);
        Put("Weather.View/LensStrength",.92,.82);
        Put("Weather.FireWhirl/AircraftCrash",false,true);
        Put("Weather.Weight.Vehicle/shad",4.25,4.5);
        Put("Weather.Weight.Infantry/adog",null,1.2);
        Put("Weather.Tornado/Theaters",new[]{"URB","SNO"},new[]{"TEM"});
        Put("Weather.Tornado/CrashTypes",Array.Empty<string>(),new[]{"mtnk","gtnk"});
        Put("NexClouds/Enabled",0,1);
        Put("climate/Weather/Rain/Steam",.65,.61);
        Put("climate/Weather/Rain/Arc",.2,.25);
        Put("climate/Weather/Aurora/Wind",.2,.24);
        Put("AlliedRadar/Aurora","Sand","Storm");
        Put("terrain/Air/Wind",-27,34);
        Put("pulses/Ash/Grains",701,705);
        Put("ember/Ember/FollowAmbient",false,true);
        Put("death/Defaults/Fall.WindResponse",1.25,1.3);
        string delta=JsonSerializer.Serialize(patch);
        Check(book.Import(delta)==patch.Count,"跨文件改动");
        int lines=store.Changes.Count();
        Check(lines==patch.Count-1 && store.Changes.Select(f=>f.File).Distinct().Count()==6,"同一行合并");
        Check(book.PendingIds.ToHashSet().SetEquals(patch.Keys),"预览改动与预设一致");
        const string rain="climate/Weather/Rain/Steam";
        var row=book.SourceOf(rain);
        Check(row.Value.Split(',').Skip(1).Take(4).SequenceEqual(row.Original.Split(',').Skip(1).Take(4)),"其他分量原文");
        var old=book.Line(rain);
        Check(old.Parts[5].Id=="climate/Weather/Rain/Arc","六项次序");
        string next=book.Export();
        File.WriteAllText(Path.Combine(dir,"expected-weather.json"),next);
        string history=Path.Combine(dir,"history");
        string backup=store.Save(history);
        var saved=new Store(dir);
        var reread=Bound(saved);
        void Equal(WeatherBook actual,WeatherPanelData target,string tag)
        {
            foreach(string id in ids)
                Check(WeatherBook.Same(book.Definitions[id],actual.Current[id].Value,target[id].Value),tag+" "+id);
        }
        Equal(reread,book.Current,"重读");
        Check(!saved.Changes.Any() && reread.Import(next)==0,"写入后无遗留待改动");
        Check(saved.RestorePreview(backup)==lines,"跨表恢复预览");
        Equal(reread,book.Initial,"恢复预览");
        string redo=saved.Save(history);
        Check(store.Files.All(f=>File.ReadAllBytes(f.PathName).AsSpan().SequenceEqual(f.Bytes)),"恢复后原文逐字节匹配");
        var restored=new Store(dir);
        Check(restored.RestorePreview(redo)==lines,"撤销恢复预览");
        restored.Save(history);
        Check(saved.Files.All(f=>File.ReadAllBytes(f.PathName).AsSpan().SequenceEqual(f.Bytes)),"重新应用逐字节匹配");
        log.AppendLine($"PASS  Weather {patch.Count} 项跨 6 份配置，合并为 {lines} 行，实写重读、备份、恢复及重做均一致");
        log.AppendLine("Weather test directory="+dir);
        ExerciseAll(project,temp,log);
    }

    static void ExerciseAll(Store project,string temp,StringBuilder log)
    {
        HashSet<string> touched=new();
        var fields=project.Weather!.Definitions.Values.Where(d=>d.Writable).ToArray();
        foreach(bool high in new[]{false,true})
        {
            string folder=(high?"high-":"low-")+Guid.NewGuid().ToString("N");
            string root=Directory.CreateDirectory(Path.Combine(temp,folder)).FullName;
            foreach(var file in project.Files)
            {
                string dest=Path.Combine(root,Path.GetRelativePath(project.Root,file.PathName));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest,file.Bytes);
            }
            if(!project.Weather.Embedded)
            {
                string dest=Path.Combine(root,WeatherBook.Configuration);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(project.Weather.CatalogPath,dest);
            }
            object? Endpoint(WeatherField d)=>d.Kind switch
            {
                "boolean"=>high,"choice"=>high?d.Options.Last():d.Options.First(),
                "list" when !high=>Array.Empty<string>(),
                "list"=>d.Options.Length==0?new[]{"gtnk","htnk"}:d.Options,
                _=>high?d.Max??35:d.ExclusiveMin?.05:d.Min
            };
            var store=new Store(root);
            var book=store.Weather??throw new InvalidDataException(store.WeatherError);
            var patch=JsonSerializer.Serialize(fields.ToDictionary(f=>f.Id,Endpoint));
            book.Import(patch);
            touched.UnionWith(book.PendingIds);
            string expected=book.Export();
            File.WriteAllText(Path.Combine(root,"expected-weather.json"),expected);
            if(store.Changes.Any())store.Save(Path.Combine(root,"history"));
            var saved=new Store(root);
            var reader=saved.Weather??throw new InvalidDataException(saved.WeatherError);
            foreach(var d in fields)
            {
                if(!WeatherBook.Same(d,book.Current[d.Id].Value,reader.Current[d.Id].Value))
                    throw new InvalidDataException("边界值保存重读不一致 "+d.Id);
            }
            if(reader.Import(expected)!=0 || saved.Changes.Any())throw new InvalidDataException("边界预设重复载入应无改动");
        }
        if(!touched.SetEquals(fields.Select(d=>d.Id)))throw new InvalidDataException("边界值覆盖不完整");
        log.AppendLine($"PASS  Weather {touched.Count} 个参数低值和高值分别写入副本并重读，覆盖全部可写 ID");
    }
}
