using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nex.Tools;

sealed class Field(Source src,string section,string key,string value,int offset,int size,string hint="",JsonTokenType token=JsonTokenType.None)
{
    public readonly Source File=src;
    public readonly string Section=section,Key=key,Original=value,Hint=hint;
    public string Value=value;
    public readonly int Offset=offset,Size=size;
    public readonly JsonTokenType Token=token;
    public bool Changed=>Value!=Original;
    public string Module
    {
        get
        {
            if(File.Name=="SkirmishAi.beta.ini")return "AI";
            if(File.Name is "artmd.ini" or "idle.json" or "layout.json" || Key is "Image" or "Sequence" or "Cameo" or "AltCameo" or "Voxel" or "Anim" or "Trailer" or "EliteImage" or "TurretAnim" ||
                Visual.IsMatch(Section))return "Art";
            return "Rules";
        }
    }
    static readonly Regex Visual=new(@"^(SkirmishArt\.|NexDamageSmoke|SmallGrey|WildlifeShadows|Allied(Drawer|Radar|PowerMeter|Avionics|Console|Presentation|Actors|WeaponMedia)|NexClouds|LunarDaylight|Weather\.View|OceanOptics|Weapon(Presentation|Rack|MissileArc|SuperSites|Actors|Art|SiteFallbacks|Aliases|Death|Defenses|Warheads|DefaultImpacts|Ports|ClipScale|Projectiles|ProjectileScale|IgnoreHva|Sprite|Contact|UnitClips|UnitRamps)|Motion\.|UnitHealthBar|UnitDetails|RankInsignia|AudioVisual|SuperPowerFX|NexHazardDisplay|InlandWater|WadingStyle|ScenePalette|CliffArt|Landscape)",RegexOptions.IgnoreCase);

    public string Address=>$"{File.Name}  [{Section}]  {Key}";
    public bool Boolean=>Token is JsonTokenType.True or JsonTokenType.False ||
        Token==JsonTokenType.None && Regex.IsMatch(Original,"^(yes|no|true|false|on|off)$",RegexOptions.IgnoreCase);
    static bool Number(string v)=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&double.IsFinite(n);
    public string Check(string input)
    {
        string s=Token==JsonTokenType.String?input:input.Trim();
        if(s==Original)return s;
        if(s.IndexOfAny(['\r','\n','\0'])>=0 || Token==JsonTokenType.None && s.Contains(';'))
            throw new ArgumentException("值中不能含有换行、空字符或注释符。");
        if(Boolean && !Choices().Contains(s,StringComparer.OrdinalIgnoreCase))throw new ArgumentException("请选择开关值。");
        if(Token==JsonTokenType.String)return s;
        if(Token==JsonTokenType.Number || Token==JsonTokenType.None && Number(Original.TrimEnd('%')))
        {
            if(Original.EndsWith('%') && !s.EndsWith('%'))s+="%";
            var num=s.EndsWith('%') && Original.EndsWith('%')?s[..^1]:s;
            if(!Number(num))throw new ArgumentException("请输入有效数字，小数点使用 .");
            if(Token==JsonTokenType.Number)
            {
                using var test=JsonDocument.Parse(s);
                if(test.RootElement.ValueKind!=JsonValueKind.Number)throw new ArgumentException("需要 JSON 数值。");
            }
            if(Key is "Strength" or "Cost" or "TechLevel" or "ForceLimit" or "ConcurrentTeams" or "WaveMax" or "WaveMin" or "Ammo" or "Passengers" or "BuildLimit" or "Burst" &&
                !int.TryParse(s,out _))throw new ArgumentException("此项要求整数。");
            if(Key is "Cost" or "ForceLimit" or "ConcurrentTeams" or "OpeningSeconds" or "Speed" or "Sight" && double.Parse(num,CultureInfo.InvariantCulture)<0)
                throw new ArgumentException("此项不能为负数。");
            if(Key is "Strength" or "ThinkSeconds" or "WaveMin" or "WaveMax" && double.Parse(num,CultureInfo.InvariantCulture)<=0)
                throw new ArgumentException("此项必须大于零。");
        }
        return s;
    }
    public string[] Choices()=>Original.ToLowerInvariant() switch
    {
        "true" or "false"=>["true","false"],"on" or "off"=>["on","off"],_=>["yes","no"]
    };
    public byte[] Render()=>File.Codec.GetBytes(Token==JsonTokenType.String?JsonSerializer.Serialize(Value):Value);
}

sealed class Source
{
    public readonly string PathName,Name;
    public readonly byte[] Bytes;
    public readonly List<Field> Fields=[];
    public readonly Encoding Codec;
    public readonly bool Json;
    public Source(string path)
    {
        PathName=path;Name=Path.GetFileName(path);Bytes=File.ReadAllBytes(path);
        Json=path.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
        int skip=Bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble)?3:0;
        Codec=new UTF8Encoding(false,true);
        try{Codec.GetCharCount(Bytes);}catch(DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Codec=Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
        }
        if(Json)
        {
            var reader=new Utf8JsonReader(Bytes.AsSpan(skip));
            if(reader.Read())ReadJson(ref reader,[],skip);
            return;
        }
        string section="通用",hint="";
        for(int start=skip;start<Bytes.Length;)
        {
            int end=Array.IndexOf(Bytes,(byte)10,start);
            if(end<0)end=Bytes.Length;
            string line=Codec.GetString(Bytes,start,end-start).TrimEnd('\r');
            int at=start;start=end+1;
            string trim=line.Trim();
            if(trim.StartsWith(';')){hint=trim.TrimStart(';',' ');continue;}
            if(trim.StartsWith('[') && trim.IndexOf(']') is int close && close>1)
            {section=trim[1..close].Trim();hint="";continue;}
            int eq=line.IndexOf('=');
            if(eq<=0){hint="";continue;}
            string key=line[..eq].Trim();
            int c=line.IndexOf(';',eq);
            if(c>=0)hint=line[(c+1)..].Trim();
            string rest=line[(eq+1)..(c<0?line.Length:c)];
            string value=rest.Trim();
            int prefix=eq+1+rest.Length-rest.TrimStart().Length;
            Fields.Add(new(this,section,key,value,at+Codec.GetByteCount(line.AsSpan(0,prefix)),Codec.GetByteCount(value),hint));
            hint="";
        }
    }

    void ReadJson(ref Utf8JsonReader r,List<string> path,int skip)
    {
        if(r.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
        {
            bool array=r.TokenType==JsonTokenType.StartArray;
            int index=0;
            while(r.Read() && r.TokenType is not (JsonTokenType.EndArray or JsonTokenType.EndObject))
            {
                var name=array?$"[{index++}]":r.GetString()!;
                if(!array)r.Read();
                path.Add(name);ReadJson(ref r,path,skip);path.RemoveAt(path.Count-1);
            }
            return;
        }
        int pos=(int)r.TokenStartIndex+skip,n=(int)(r.BytesConsumed-r.TokenStartIndex);
        Fields.Add(new(this,path.FirstOrDefault()??"通用",string.Join(".",path.Skip(1)),
            r.TokenType==JsonTokenType.String?r.GetString()!:Encoding.UTF8.GetString(Bytes,pos,n),pos,n,"",r.TokenType));
    }
    public byte[] Build()
    {
        using var result=new MemoryStream();
        int last=0;
        foreach(var f in Fields.Where(f=>f.Changed))
        {
            f.Check(f.Value);
            result.Write(Bytes,last,f.Offset-last);
            result.Write(f.Render());last=f.Offset+f.Size;
        }
        result.Write(Bytes,last,Bytes.Length-last);
        var data=result.ToArray();
        if(Json)using(JsonDocument.Parse(data)){}
        return data;
    }
}

sealed record Page(string Group,string Title,string Code,List<Field> Fields)
{
    public string Module=>Fields[0].Module;
    public override string ToString()=>Title;
}

sealed class Store
{
    public readonly string Root;
    public readonly List<Source> Files=[];
    public readonly List<Page> Pages=[];
    public IEnumerable<Field> Changes=>Files.SelectMany(f=>f.Fields).Where(f=>f.Changed);
    public static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
    public readonly Dictionary<string,Page> References=new(Eq);
    public readonly Dictionary<string,string[]> Lists=new(Eq);
    static readonly Dictionary<string,string> Titles=new(Eq)
    {
        ["Easy"]="简单",["Normal"]="中等",["Hard"]="困难",["Nightmare"]="噩梦",["Skirmish"]="全局策略",
        ["Allied"]="盟军编制",["Soviet"]="苏军编制",["Allied.Nightmare"]="盟军 · 噩梦",["Soviet.Nightmare"]="苏军 · 噩梦",
        ["Allied.Easy"]="盟军 · 简单",["Soviet.Easy"]="苏军 · 简单",["Frontier"]="五境前哨",
        ["NexEconomy"]="经济",["NexCombat"]="战斗",["NexVeterancy"]="晋升",["NexService"]="维修",
        ["NexIntel"]="情报",["NexDefense"]="防御",["NexSupport"]="支援",["NexMotion"]="单位运动",
        ["NexAbilities"]="特殊能力",["NexBuildingRepair"]="建筑维修",["BattlePointer"]="战场指令",
        ["NexDamageSmoke"]="受损烟雾",["NexClouds"]="云层",["WildlifeShadows"]="动物阴影"
    };
    public Store(string root)
    {
        Root=Path.GetFullPath(root);
        foreach(string sub in new[]{"rules",@"Nex.Game\Assets\Volcanic",@"Nex.Game\Assets\Wildlife",@"Nex.Game\Assets\AlliedV1"})
        {
            var dir=Path.Combine(Root,sub);
            if(Directory.Exists(dir))
                foreach(string file in Directory.EnumerateFiles(dir).Where(f=>Path.GetExtension(f).ToLowerInvariant() is ".ini" or ".json").Order())
                    Files.Add(new(file));
        }
        string keyboard=Path.Combine(Root,@"assets\YR\MixFiles\langmd\keyboardmd.ini");
        if(File.Exists(keyboard))Files.Add(new(keyboard));
        var all=Files.SelectMany(s=>s.Fields).ToList();
        var lookup=all.ToLookup(f=>f.File.Name+"|"+f.Section,Eq);
        const string beta="rulesmd.beta.ini",units="OriginalUnits.beta.ini",sites="OriginalBuildings.beta.ini";
        IEnumerable<Field> Local(string s)=>lookup[beta+"|"+s];
        string Map(string list,string id)=>Local(list).LastOrDefault(f=>Eq.Equals(f.Key,id))?.Value??id;
        var names=new Dictionary<string,string>(Eq);
        string sidebar=Path.Combine(Root,@"Nex.Game\CommandSidebar.cs");
        if(File.Exists(sidebar))
            foreach(Match m in Regex.Matches(File.ReadAllText(sidebar),"\"([a-z0-9_]+)\"\\s*=>\\s*\"([^\"\\r\\n]+)\""))
                names[m.Groups[1].Value]=m.Groups[2].Value;
        names["harv"]="超时空采矿车";names["warminer"]="武装采矿车";names["lcrf"]=names["sapc"]="两栖运输艇";
        var families=new Dictionary<string,string>{
            ["VehicleTypes"]="载具",["InfantryTypes"]="步兵",["AircraftTypes"]="飞机",
            ["OriginalBuildingTypes"]="建筑",["OriginalMissionSites"]="建筑",["OriginalSuperWeapons"]="超级武器",
            ["OriginalWeaponTypes"]="武器",["OriginalSiteWeapons"]="武器",["OriginalWarheadTypes"]="弹头",
            ["OriginalSiteWarheads"]="弹头",["OriginalProjectileTypes"]="弹体",["OriginalSiteProjectiles"]="弹体"
        };
        var indexed=new HashSet<Field>();
        foreach(var f in all.Where(f=>(f.File.Name is units or sites)&&families.ContainsKey(f.Section)))
        {
            string id=f.Value,category=families[f.Section];
            bool unit=category is "载具" or "步兵" or "飞机";
            string type=Map(unit?"NexUnitTypes":"NexSiteTypes",id);
            string local=unit?Map("NexUnitSections",id):id;
            var rows=lookup[f.File.Name+"|"+id].Concat(Local(local)).GroupBy(r=>r.Key,Eq).Select(g=>g.Last()).ToList();
            if(rows.Count==0)continue;
            if(unit && rows.Any(r=>r.Key=="Naval"&&r.Value.Equals("yes",StringComparison.OrdinalIgnoreCase)))category="海军";
            string label=names.GetValueOrDefault(type)??rows.FirstOrDefault(r=>r.Key=="Name")?.Value??id;
            var page=new Page(category,label==id?id:$"{label}   ·   {id}",id,rows);
            Pages.Add(page);indexed.UnionWith(rows);
            References.TryAdd(category+"|"+id,page);
        }
        foreach(var set in all.Where(f=>!indexed.Contains(f)).GroupBy(f=>(f.File,f.Section)))
        {
            var (file,section)=set.Key;
            string category=file.Name switch{
                "SkirmishAi.beta.ini"=>"AI 指挥","Skills.ini"=>"技能","KeyCommands.ini" or "keyboardmd.ini"=>"操作与键位",
                "DeathTypes.ini" or "DeathTypes.json" or "DeathEvents.ini" or "DeathConditions.ini" or "CrashSurfaces.ini" or "FlightCrash.json"=>"坠毁与死亡",
                "species.json"=>"生态","layout.json" or "idle.json" or "artmd.ini"=>"美术与动画",
                "rulesmd.ini"=>"共用规则",beta=>"世界与系统",sites or units=>"基础索引",_=>"地形与火山"};
            string name=Titles.GetValueOrDefault(section)??set.FirstOrDefault(f=>f.Key=="Name")?.Value??section;
            if(name!=section)name+="   ·   "+section;
            if(category is "坠毁与死亡" or "地形与火山" or "美术与动画")name+="  /  "+file.Name;
            Pages.Add(new Page(category,name,section,set.ToList()));
        }
        var split=Pages.SelectMany(p=>p.Fields.GroupBy(f=>f.Module).Select(g=>p with { Fields=g.ToList() })).ToList();
        Pages.Clear();
        foreach(var page in split)
        {
            if(page.Group=="美术与动画" && Eq.Equals(page.Fields[0].File.Name,"artmd.ini") &&
               names.TryGetValue(page.Code,out string? display))
                Pages.Add(page with {Title=display+"   ·   "+page.Code});
            else Pages.Add(page);
        }
        foreach(string key in new[]{"Armor","MovementZone","SpeedType","Category","ArmorType","Locomotor","LandTargeting","NavalTargeting","Targets","TechnoType","BuildCat","Country","Owner","SizeLimit","AIBasePlanningSide"})
            Lists[key]=all.Where(f=>f.Key==key && f.Value.Length>0).Select(f=>f.Value).Distinct(Eq).Order().ToArray();
        Lists["Sequence"]=all.Where(f=>f.Key=="Sequence").Select(f=>f.Value).Concat(
            all.Where(f=>f.Section.EndsWith("Sequence")).Select(f=>f.Section)).Distinct(Eq).Order().ToArray();
        Lists["Personality"]=["Balanced","Rush","Fortress","Economy","Tech"];
    }

    public static string? Link(string k)=>k switch{
        "Primary" or "Secondary" or "ElitePrimary" or "EliteSecondary" or "DeathWeapon" or "Weapon1" or "Weapon2"=>"武器",
        "Warhead"=>"弹头","Projectile"=>"弹体",_=>null};
    public Page? Related(Field f)=>References.GetValueOrDefault(Link(f.Key)+"|"+f.Value);
    public string[] Options(Field f)
    {
        if(f.Boolean)return f.Choices().Append(f.Original).Distinct().ToArray();
        if(Link(f.Key) is {} group)return Pages.Where(p=>p.Group==group).Select(p=>p.Code).Append("none").Append(f.Original).Distinct().Order().ToArray();
        return Lists.GetValueOrDefault(f.Key)??[];
    }

    public static readonly string[] Modules=["Rules","Art","AI"];
    public static string Script(IEnumerable<Field> fields)
    {
        var text=new StringBuilder();
        foreach(var group in fields.Distinct().GroupBy(f=>(f.File,f.Section)))
        {
            text.AppendLine("; "+group.Key.File.Name);
            text.AppendLine("["+group.Key.Section+"]");
            foreach(var f in group)
            {
                if(f.Hint.Length>0)text.AppendLine("; "+f.Hint);
                string value=f.Token==JsonTokenType.String ? JsonSerializer.Serialize(f.Value) : f.Value;
                text.Append(f.Key).Append('=').AppendLine(value);
            }
            text.AppendLine();
        }
        return text.ToString();
    }
    public string Export(string folder,bool changesOnly=false)
    {
        string dest=Path.Combine(folder,"NEX-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..5]);
        Directory.CreateDirectory(dest);
        var fields=Files.SelectMany(s=>s.Fields).Where(f=>!changesOnly||f.Changed).ToArray();
        foreach(string module in Modules)
            File.WriteAllText(Path.Combine(dest,module+".ini"),"; NEX Studio / "+module+"   "+
                (changesOnly?"本次输出的改动":"完整参数快照")+"\r\n; 同名段按注释中的来源区分，导入游戏请使用调试台的输出功能。\r\n\r\n"+
                Script(fields.Where(f=>f.Module==module)),new UTF8Encoding(false));
        return dest;
    }
    public string Save(string backupRoot)
    {
        var sets=Changes.GroupBy(f=>f.File).Select(g=>(File:g.Key,New:g.Key.Build())).ToArray();
        if(sets.Length==0)throw new InvalidOperationException("没有改动。");
        string folder=Path.Combine(backupRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..6]);
        var handles=new List<(Source File,FileStream Stream)>();
        try
        {
            foreach(var item in sets)
            {
                var stream=new FileStream(item.File.PathName,FileMode.Open,FileAccess.ReadWrite,FileShare.Read);
                handles.Add((item.File,stream));
                byte[] current=new byte[stream.Length];stream.ReadExactly(current);
                if(!current.AsSpan().SequenceEqual(item.File.Bytes))throw new IOException(item.File.Name+" 已被外部修改，请重新载入。");
            }
            foreach(var item in sets)
            {
                var to=Path.Combine(folder,Path.GetRelativePath(Root,item.File.PathName));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.WriteAllBytes(to,item.File.Bytes);
                File.WriteAllBytes(to+".saved",item.New);
            }
            static void Write(FileStream stream,byte[] data)
            {stream.Position=0;stream.Write(data);stream.SetLength(data.Length);stream.Flush(true);}
            Export(folder,true);
            try{for(int i=0;i<sets.Length;i++)Write(handles[i].Stream,sets[i].New);}
            catch{foreach(var h in handles)Write(h.Stream,h.File.Bytes);throw;}
        }
        finally{foreach(var h in handles)h.Stream.Dispose();}
        return folder;
    }

    public int RestorePreview(string folder)
    {
        var edits=new List<(Field f,string value)>();
        foreach(var file in Files)
        {
            var original=Path.Combine(folder,Path.GetRelativePath(Root,file.PathName));
            if(!File.Exists(original+".saved"))continue;
            if(!File.ReadAllBytes(original+".saved").AsSpan().SequenceEqual(file.Bytes))
                throw new IOException(file.Name+" 保存后另有变动，已阻止覆盖。");
            var prior=new Source(original);
            if(prior.Fields.Count!=file.Fields.Count)throw new InvalidDataException(file.Name);
            foreach(var (a,b) in file.Fields.Zip(prior.Fields))
            {
                if(a.Key!=b.Key || a.Section!=b.Section)throw new InvalidDataException(file.Name);
                if(a.Value!=b.Original)edits.Add((a,a.Check(b.Original)));
            }
        }
        foreach(var edit in edits)edit.f.Value=edit.value;
        return edits.Count;
    }
}
