using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nex.Tools;

sealed class Field(Source src,string section,string key,string value,int offset,int size,string hint="",JsonTokenType token=JsonTokenType.None)
{
    public readonly Source File=src;
    public readonly string Section=section,Key=key,Original=value,Hint=hint;
    string current=value;
    public string Value
    {
        get=>current;
        set
        {
            if(current==value)return;
            current=value;
            File.Edited?.Invoke(this);
        }
    }
    public readonly int Offset=offset,Size=size;
    public readonly JsonTokenType Token=token;
    // A missing INI key has a value inherited from its reader until the user edits it.
    public WeatherLine? Weather;
    public bool Virtual=offset<0;
    public bool Tunable;
    public NavalTuning.Entry? Naval;
    public bool Pending=>Virtual && Weather==null;
    public bool Included=>Present;
    public string Caption="";
    public string? DriveOwner;
    public Func<string>? FlightFallback;
    public bool OptionalFlight => FlightFallback!=null || DriveOwner!=null;
    string defaultText="";
    public string DefaultText
    {
        get=>FlightFallback?.Invoke() ?? (AutoTime==null?defaultText:AutoTime().ToString("0.#####",CultureInfo.InvariantCulture));
        set=>defaultText=value;
    }
    public string[]? Menu;
    public double? Minimum,Maximum;
    public bool Vector;
    bool? restorePresence;
    public bool? RestorePresence
    {
        get=>restorePresence;
        set
        {
            if(restorePresence==value)return;
            restorePresence=value;
            File.Edited?.Invoke(this);
        }
    }
    public string SimpleGroup="", SimpleHelp="", SimpleTitle="";
    public bool Whole,Switch;
    public bool InStudio=>!Store.Eq.Equals(Section,"SnowTracks");
    public bool Layout=>Section==Nex.Core.ModelLayout.Section;
    public bool Simple=>SimpleGroup!="";
    public Func<float>? AutoTime;
    public bool Present=>RestorePresence??(AutoTime!=null||Simple||Layout||OptionalFlight?Value.Length!=0:!Virtual || Value!=Original);
    public bool Changed=>Value!=Original || Virtual==Present;
    string? module;
    public string Module=>module??=Classify();
    string Classify()
    {
            if(SimpleGroup=="开火表现")return "Art";
            if(File.Name=="SkirmishAi.beta.ini")return "AI";
            if(Section.StartsWith("Motion.") || Key.StartsWith("Motion."))return "Rules";
            if(File.Name is "artmd.ini" or "idle.json" or "layout.json" || Key is "Image" or "Sequence" or "Cameo" or "AltCameo" or "Voxel" or "Anim" or "Trailer" or "EliteImage" or "TurretAnim" ||
                Visual.IsMatch(Section))return "Art";
            return "Rules";
    }
    static readonly Regex Visual=new(@"^(SkirmishArt\.|NexDamageSmoke|SmallGrey|WildlifeShadows|Allied(Drawer|Radar|PowerMeter|Avionics|Console|Presentation|Actors|WeaponMedia)|NexClouds|LunarDaylight|Weather\.View|OceanOptics|Weapon(Presentation|Rack|MissileArc|SuperSites|Actors|Art|SiteFallbacks|Aliases|Death|Defenses|Warheads|DefaultImpacts|Ports|ClipScale|Projectiles|ProjectileScale|IgnoreHva|Sprite|Contact|UnitClips|UnitRamps)|Motion\.|UnitHealthBar|UnitDetails|RankInsignia|AudioVisual|SuperPowerFX|NexHazardDisplay|InlandWater|WadingStyle|ScenePalette|CliffArt|Landscape)",RegexOptions.IgnoreCase);

    public string Address=>$"{File.Name}  [{Section}]  {Key}";
    public readonly bool Boolean=token is JsonTokenType.True or JsonTokenType.False ||
        token==JsonTokenType.None && Regex.IsMatch(value,"^(yes|no|true|false|on|off)$",RegexOptions.IgnoreCase);
    static bool Number(string v)=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&double.IsFinite(n);
    public string Check(string input)
    {
        string s=Token==JsonTokenType.String?input:input.Trim();
        if(Layout){Nex.Core.ModelLayout.Parse(s);return s;}
        if(s==Original || (AutoTime!=null||Simple||OptionalFlight) && s.Length==0)return s;
        if(Switch)
        {
            if(s.Equals("yes",StringComparison.OrdinalIgnoreCase)||s.Equals("no",StringComparison.OrdinalIgnoreCase))return s.ToLowerInvariant();
            throw new ArgumentException("请选择沿用默认、是或否。");
        }
        if(Whole&&!int.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out _))throw new ArgumentException("请填写整数。");
        if(Minimum is double min && (!double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out var numValue) ||
            !double.IsFinite(numValue) || numValue<min || numValue>Maximum))
            throw new ArgumentException($"请输入 {min} 到 {Maximum} 之间的数字。");
        if(Key.Contains("Color",StringComparison.OrdinalIgnoreCase)&&Original.Split(',') is {Length:3} parts&&parts.All(v=>byte.TryParse(v,out _))&&
            (s.Split(',') is not {Length:3} rgb||rgb.Any(v=>!byte.TryParse(v,out _))))throw new ArgumentException("颜色需填写三个 0 至 255 的整数。");
        if(Vector)
        {
            var v=s.Split(',');
            if(v.Length!=3 || v.Any(x=>!double.TryParse(x,NumberStyles.Float,CultureInfo.InvariantCulture,out double n) ||
                 !double.IsFinite(n) || Math.Abs(n)>10000) || Key=="Motion.NormalVector" && v.All(x=>Math.Abs(double.Parse(x,CultureInfo.InvariantCulture))<.00001))
                throw new ArgumentException("请输入前、左、高三个数字，使用英文逗号分隔。法向量不能为零。");
        }
        if((Key is "Strength" or "Ammo" or "AirAmmo" or "Passengers" or "Salvo" or "ScatterTargets" or "SpawnsNumber" or "EdgePixels" or "FootShadowIndex") && !int.TryParse(s,out _))throw new ArgumentException("此项要求整数。");
        if(Key=="Motion.LandingSearch" && !int.TryParse(s,out _))throw new ArgumentException("落点搜索半径必须是整数。");
        if(s.IndexOfAny(['\r','\n','\0'])>=0 || Token==JsonTokenType.None && s.Contains(';'))
            throw new ArgumentException("值中不能含有换行、空字符或注释符。");
        if(Weather!=null){Weather.Validate(s);return s;}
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

sealed partial class Source
{
    internal Action<Field>? Edited;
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
            if(trim.StartsWith(';') || trim.StartsWith('#')){hint=trim.TrimStart(';','#',' ');continue;}
            if(trim.StartsWith('[') && trim.IndexOf(']') is int close && close>1)
            {section=trim[1..close].Trim();headers[section]=Math.Min(start,Bytes.Length);hint="";continue;}
            int eq=line.IndexOf('=');
            if(eq<=0){hint="";continue;}
            string key=line[..eq].Trim();
            int c=HashComments ? line.IndexOfAny([';','#'],eq) : line.IndexOf(';',eq);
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
        var data=BuildChanges();
        if(Json)using(JsonDocument.Parse(data)){}
        return data;
    }
}

sealed record Page(string Group,string Title,string Code,List<Field> Fields)
{
    public bool WeatherPage {get;init;}
    public string Module=>WeatherPage?"Weather":Fields[0].Module;
    public string Display
    {
        get
        {
            int i=Title.IndexOf("   ·   ",StringComparison.Ordinal);
            int j=Title.IndexOf("  /  ",StringComparison.Ordinal);
            int end=j<0?i:i<0?j:Math.Min(i,j);
            return end<0?Title:Title[..end];
        }
    }
    public string ListName=>Group=="共用规则"?Display+" · 共用":Display;
    public string ShortCode=>Display!=Code && Code.Length<=10?Code:"";
    public string SourceName=>WeatherPage?"天气参数":Fields[0].File.Name;
    public string English=>Fields.FirstOrDefault(f=>f.Key=="Name")?.Value??"";
    public string Detail=>Title+"\n"+SourceName+(English.Length>0?"   /   "+English:"");
    public override string ToString()=>Title;
}

sealed class Store
{
    public readonly string Root;
    public readonly List<Source> Files=[];
    public readonly List<Page> Pages=[];
    public readonly Catalog Index;
    public readonly WeatherBook? Weather;
    public readonly string? WeatherError;
    public IEnumerable<Field> Changes=>Files.SelectMany(f=>f.Fields).Where(f=>f.Changed);
    public static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
    public readonly Dictionary<string,Page> References=new(Eq);
    public readonly Dictionary<string,string[]> Lists=new(Eq);
    readonly Dictionary<string,string[]> linkedCodes=new(Eq);
    static readonly Dictionary<string,string> Titles=new(Eq)
    {
        ["GyreSpawn"]="漩涡随机刷新",["GyreDrift"]="漩涡移动与停留",["GyreAudio"]="漩涡音效",
        ["Easy"]="简单",["Normal"]="中等",["Hard"]="困难",["Nightmare"]="噩梦",["Skirmish"]="全局策略",
        ["Allied"]="盟军编制",["Soviet"]="苏军编制",["Allied.Nightmare"]="盟军 · 噩梦",["Soviet.Nightmare"]="苏军 · 噩梦",
        ["Allied.Easy"]="盟军 · 简单",["Soviet.Easy"]="苏军 · 简单",["Frontier"]="五境前哨",
        ["NexMineralMap"]="矿区与初始储量",["NexMineralGrowth"]="矿物生长与扩散",["NexHarvest"]="矿车调度与采集",["NexLedger"]="资金明细",
        ["NexEconomy"]="经济",["NexCombat"]="战斗",["NexVeterancy"]="晋升",["NexService"]="维修",
        ["NexIntel"]="情报",["NexDefense"]="防御",["NexSupport"]="支援",["NexMotion"]="单位运动",
        ["NexDrive"]="载具动力总开关",["DriveBindings"]="水面动力绑定",
        ["CampaignMedia"]="战役媒体",["CampaignDialogue"]="战役对白",["Coordinates"]="战役地图坐标",
        ["CampaignPlay"]="战役运行",["CampaignEffects"]="战役效果",["CampaignOpening"]="战役开局",
        ["CampaignSupplies"]="战役补给",
        ["CampaignLayout"]="战役页面布局",["CampaignSides"]="战役所属阵营",
        ["CampaignParticles"]="战役粒子效果",["CampaignMissions"]="战役任务指令",["Orrery"]="日月轨道",["FlightRoutes"]="战役航线",
        ["CampaignTeams"]="战役小队",["CampaignTeamActions"]="小队动作",["CampaignScripts"]="战役脚本",
        ["CampaignTargetClasses"]="战役目标类别",["CampaignTriggers"]="战役触发器",["CampaignPresentation"]="战役演出",
        ["NexAbilities"]="特殊能力",["NexBuildingRepair"]="建筑维修",["BattlePointer"]="战场指令",
        ["NexDamageSmoke"]="受损烟雾",["NavalAudio"]="舰船音效",["NexClouds"]="云层",["WildlifeShadows"]="动物阴影"
    };
    public Store(string root)
    {
        Root=Path.GetFullPath(root);
        foreach(string sub in new[]{"rules",@"Nex.Game\Assets\Volcanic",@"Nex.Game\Assets\Wildlife",@"Nex.Game\Assets\AlliedV1"})
        {
            var dir=Path.Combine(Root,sub);
            if(Directory.Exists(dir))
                foreach(string file in Directory.EnumerateFiles(dir).Where(f=>Path.GetExtension(f).ToLowerInvariant() is ".ini" or ".json").Order())
                {
                    if(sub==@"Nex.Game\Assets\Volcanic" && VolcanoPanel.IsAtlas(file))continue;
                    Files.Add(new(file));
                }
        }
        string keyboard=Path.Combine(Root,@"assets\YR\MixFiles\langmd\keyboardmd.ini");
        if(File.Exists(keyboard))Files.Add(new(keyboard));
        Tuning.Extend(Files);
        BuildTimes.Extend(Files);
        SimpleOptions.Extend(Files);
        // Only per-vehicle dimensions are editable in Studio. Keep the game's
        // global snow rendering settings intact when writing the original INI.
        var all=Files.SelectMany(s=>s.Fields).Where(f=>f.InStudio).ToList();
        var drives=all.Where(f=>f.DriveOwner!=null).ToLookup(f=>f.DriveOwner!,Eq);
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
        var layoutSource=Files.First(s=>s.Name==beta);
        var layouts=new Dictionary<string,Field>(Eq);
        foreach(var f in Local(Nex.Core.ModelLayout.Section))
        {
            f.Tunable=true;f.Caption="素材操作图";
            layouts[f.Key]=f;
        }
        Field LayoutFor(string id)
        {
            if(layouts.TryGetValue(id,out var layout))return layout;
            layout=new(layoutSource,Nex.Core.ModelLayout.Section,id.ToLowerInvariant(),"",-1,0){Tunable=true,Caption="素材操作图"};
            layoutSource.Fields.Add(layout);
            layouts.Add(id,layout);
            return layout;
        }
        foreach(var f in all.Where(f=>(f.File.Name is units or sites)&&families.ContainsKey(f.Section)))
        {
            string id=f.Value,category=families[f.Section];
            bool unit=category is "载具" or "步兵" or "飞机";
            string type=Map(unit?"NexUnitTypes":"NexSiteTypes",id);
            string local=unit?Map("NexUnitSections",id):id;
            var rows=lookup[f.File.Name+"|"+id].Concat(Local(local)).GroupBy(r=>r.Key,Eq).Select(g=>g.Last()).ToList();
            if(unit)rows.AddRange(drives[local]);
            if(rows.Count==0)continue;
            if(unit && rows.Any(r=>r.Key=="Naval"&&r.Value.Equals("yes",StringComparison.OrdinalIgnoreCase)))category="海军";
            if(unit||category=="建筑")rows.Add(LayoutFor(type));
            string label=names.GetValueOrDefault(type)??rows.FirstOrDefault(r=>r.Key=="Name")?.Value??id;
            var page=new Page(category,label==id?id:$"{label}   ·   {id}",id,rows);
            page=Catalog.Translate(page);Pages.Add(page);indexed.UnionWith(rows);
            References.TryAdd(category+"|"+id,page);
        }
        foreach(var set in all.Where(f=>f.DriveOwner==null && !indexed.Contains(f)).GroupBy(f=>(f.File,f.Section)))
        {
            var (file,section)=set.Key;
            string category=file.Name switch{
                beta when section=="GAGUN"=>"建筑",
                beta when NavalTuning.Owns(section)=>NavalTuning.Category,
                beta when section.StartsWith("Motion.") || set.Any(f=>f.Key.StartsWith("Motion."))=>"向量轨迹",
                beta when Local("NexUnitVariants").Any(f=>Eq.Equals(f.Key,section)) && set.Any(f=>f.Key.StartsWith("Flight."))=>"飞机",
                "SkirmishAi.beta.ini"=>"AI 指挥","Skills.ini"=>"技能","KeyCommands.ini" or "keyboardmd.ini" or "CommandInterface.ini"=>"操作与键位",
                "DeathTypes.ini" or "DeathTypes.json" or "DeathEvents.ini" or "DeathConditions.ini" or "CrashSurfaces.ini" or "FlightCrash.json"=>"坠毁与死亡",
                "species.json"=>"生态","layout.json" or "idle.json" or "artmd.ini"=>"美术与动画",
                "rulesmd.ini"=>"共用规则",beta=>"世界与系统",sites or units=>"基础索引",_=>"地形与火山"};
            string name=section=="GAGUN"?"机枪塔":Titles.GetValueOrDefault(section)??set.FirstOrDefault(f=>f.Key=="Name")?.Value??section;
            if(file.Name=="CampaignPlay.ini" && section.EndsWith(".MAP.BuildingTypes",StringComparison.OrdinalIgnoreCase))
                name="任务建筑索引 · "+section.Split('.')[0];
            if(name!=section)name+="   ·   "+section;
            if(category is "坠毁与死亡" or "地形与火山" or "美术与动画")name+="  /  "+file.Name;
            var loose=set.ToList();
            if(category=="飞机")loose.AddRange(drives[section]);
            if(category is "飞机" or "建筑")loose.Add(LayoutFor(section));
            if(section==Nex.Core.ModelLayout.Section)name="素材操作图";
            Pages.Add(new Page(category,name,section,loose));
        }
        var split=Pages.SelectMany(p=>p.Fields.GroupBy(f=>f.Module).Select(g=>p with { Fields=g.ToList() })).ToList();
        Pages.Clear();
        foreach(var page in split)
        {
            if(page.Group=="美术与动画" && page.Fields.FirstOrDefault(x=>x.SimpleTitle!="") is {} title)
                Pages.Add(page with {Title=title.SimpleTitle+"   ·   "+page.Code+"  /  "+page.SourceName});
            else if(page.Group=="美术与动画" && Eq.Equals(page.Fields[0].File.Name,"artmd.ini") &&
               names.TryGetValue(page.Code,out string? display))
                Pages.Add(Catalog.Translate(page with {Title=display+"   ·   "+page.Code}));
            else Pages.Add(Catalog.Translate(page));
        }
        foreach(string key in new[]{"Armor","MovementZone","SpeedType","Category","ArmorType","Locomotor","LandTargeting","NavalTargeting","Targets","TechnoType","BuildCat","Country","Owner","SizeLimit","AIBasePlanningSide"})
            Lists[key]=all.Where(f=>f.Key==key && f.Value.Length>0).Select(f=>f.Value).Distinct(Eq).Order().ToArray();
        Lists["Sequence"]=all.Where(f=>f.Key=="Sequence").Select(f=>f.Value).Concat(
            all.Where(f=>f.Section.EndsWith("Sequence")).Select(f=>f.Section)).Distinct(Eq).Order().ToArray();
        Lists["Personality"]=["Balanced","Rush","Fortress","Economy","Tech"];
        // The weather pages refer to the same physical fields as Rules and Art.
        try
        {
            Weather=new WeatherBook(this);
            Pages.AddRange(Weather.Pages);
        }
        catch(Exception e)
        {
            WeatherError=e.GetBaseException().Message;
            foreach(var src in Files)
            {
                src.Fields.RemoveAll(f=>f.Virtual && !f.Tunable);
                foreach(var f in src.Fields)f.Weather=null;
            }
        }
        Index=new Catalog(Pages,Local("NexUnitTypes"),Local("NexSiteTypes"));
    }

    public static string? Link(string k)=>k switch{
        "Primary" or "Secondary" or "ElitePrimary" or "EliteSecondary" or "DeathWeapon" or "ShrapnelWeapon" or "OccupyWeapon" or "EliteOccupyWeapon"=>"武器",
        _ when (k.StartsWith("Weapon",StringComparison.Ordinal)||k.StartsWith("EliteWeapon",StringComparison.Ordinal)) && Regex.IsMatch(k,@"^(Elite)?Weapon[1-9]\d*$")=>"武器",
        "SuperWeapon" or "SuperWeapon2"=>"超级武器",
        "Warhead" or "DeathExplosionWarhead" or "C4Warhead" or "LightningWarhead" or "RadSiteWarhead" or "IvanWarhead"=>"弹头","Projectile"=>"弹体",_=>null};
    public Page? Related(Field f)=>f.File.Name=="rulesmd.ini"?null:References.GetValueOrDefault(Link(f.Key)+"|"+f.Value);
    public string[] Options(Field f)
    {
        if(f.Layout)return [];
        if(f.Menu!=null)return f.Menu;
        if(f.Key=="Sequence" && f.File.Name!="artmd.ini")return [];
        if(f.Key=="Warhead" && f.Original.Contains(','))return [];
        if(f.Boolean)return f.Choices().Append(f.Original).Distinct().ToArray();
        if(Link(f.Key) is {} group && f.File.Name!="rulesmd.ini")
        {
            if(!linkedCodes.TryGetValue(group,out var ids))
                linkedCodes[group]=ids=References.Values.Where(p=>p.Group==group).Select(p=>p.Code).Append("none").Distinct(Eq).Order().ToArray();
            return ids.Contains(f.Original,Eq)?ids:ids.Append(f.Original).Order().ToArray();
        }
        return Lists.GetValueOrDefault(f.Key)??[];
    }

    public static readonly string[] Modules=["Rules","Art","AI"];
    public static string Script(IEnumerable<Field> fields)
    {
        var text=new StringBuilder();
        foreach(var group in fields.Where(f=>!f.Pending||f.Present).Distinct().GroupBy(f=>(f.File,f.Section)))
        {
            text.AppendLine("; "+group.Key.File.Name);
            text.AppendLine("["+group.Key.Section+"]");
            foreach(var f in group)
            {
                if(!f.Present)
                {
                    text.AppendLine(f.Changed?"; 移除覆盖 "+f.Key:"; 继承 "+f.Key+"="+f.Value);
                    continue;
                }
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
        var fields=Files.SelectMany(s=>s.Fields).Where(f=>changesOnly?f.Changed:f.Present).ToArray();
        foreach(string module in Modules)
            File.WriteAllText(Path.Combine(dest,module+".ini"),"; NEX Studio / "+module+"   "+
                (changesOnly?"本次输出的改动":"完整参数快照")+"\r\n; 同名段按注释中的来源区分，导入游戏请使用调试台的输出功能。\r\n\r\n"+
                Script(fields.Where(f=>f.Module==module)),new UTF8Encoding(false));
        return dest;
    }
    public string Save(string backupRoot)
    {
        foreach(var file in Files){Tuning.Validate(file);SimpleOptions.Validate(file);}
        Weather?.ValidateForSave();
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
        var restore=new List<RestoreSet>();
        foreach(var file in Files)
        {
            var original=Path.Combine(folder,Path.GetRelativePath(Root,file.PathName));
            if(!File.Exists(original+".saved"))continue;
            if(!File.ReadAllBytes(original+".saved").AsSpan().SequenceEqual(file.Bytes))
                throw new IOException(file.Name+" 保存后另有变动，已阻止覆盖。");
            restore.Add(file.PlanRestore(new Source(original)));
        }
        // Check the complete batch before touching any pending value, including dependent limits.
        var edits=restore.SelectMany(s=>s.Edits).ToList();
        Weather?.Restore(edits);
        foreach(var edit in edits)
        {
            edit.Field.Value=edit.Value;
            edit.Field.RestorePresence=edit.Present;
        }
        foreach(var plan in restore)plan.Track();
        return edits.Count;
    }
}
