#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Nex.Engine.Formats;
using static Nex.App.MediaRules;

namespace Nex.App;

// A menu visit only reads the media identifiers. No simulation state is shared between visits.
internal static class CampaignReferences
{
    internal static IniFile Metadata(ReadOnlySpan<byte> data)
    {
        using var input=new StringReader(Encoding.Latin1.GetString(data));
        var fields=new StringBuilder();
        bool take=false;
        while(input.ReadLine() is {} raw)
        {
            var line=raw.AsSpan().Trim();
            if(line.StartsWith("[",StringComparison.Ordinal))
                take=line.Equals("[Basic]",StringComparison.OrdinalIgnoreCase) ||
                    line.Equals("[Actions]",StringComparison.OrdinalIgnoreCase);
            if(take)fields.AppendLine(raw);
        }
        return IniFile.ParseText(fields.ToString());
    }

    public static IEnumerable<(int Kind,int Type,string Value)> Read(IniFile map)
    {
        foreach(var action in CampaignTriggers.ReadActions(map))
            yield return (action.Kind,action.Type,action.Value);
    }
}

internal sealed record CampaignFilm(string Name,string Path,MixArchive.Entry Entry,int Width,int Height,float Duration);
internal sealed record CampaignReel(string Role,CampaignFilm Film,bool Opening=false);

internal sealed record CampaignMission(string Scenario,CampaignEdition Edition,string Title,string Heading,
    string Description,string Briefing,string Objectives,string Location,string? Site,
    IReadOnlyList<KeyValuePair<string,string>> Messages,IReadOnlyList<CampaignReel> Reels,
    IReadOnlyList<CampaignVoice> Voices)
{
    internal string Code => (Edition.Expansion?"YR":"RA2")+"-"+Scenario[0]+Scenario.Substring(3,2);
    internal string Group => (Edition.Expansion?"尤里的复仇":"红色警戒 2")+"  /  "+
        (Scenario[0] switch {'A'=>"盟军",'S'=>"苏军",_=>"训练"})+"  "+Scenario.Substring(3,2);
    internal string ShortTitle => Title.Split(['：',':'],2)[^1].Trim();
    internal ReadOnlyMemory<byte> Source {get;init;}
    internal IniFile ReadScenario()=>CampaignBinding.Load(Scenario,Edition.Expansion,Source.Span,false);
}

internal sealed class CampaignLibrary
{
    private readonly Dictionary<uint,string> names=new();
    private readonly Dictionary<string,CampaignEdition> editions=new(StringComparer.OrdinalIgnoreCase);
    private readonly IniSection? config;
    private readonly string? library;
    internal readonly string Root;
    internal string? InstalledLibrary=>library;
    internal readonly bool PlayOpening;
    internal readonly float Volume;
    internal readonly CampaignEdition Base,Expansion;

    internal CampaignLibrary(string root,string? settings=null)
    {
        Root=root;
        if(settings==null)
        {
            try {settings=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","CampaignMedia.ini"));}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){settings="";}
        }
        var ini=IniFile.ParseText(settings);
        config=ini.GetSection("CampaignMedia");
        library=Folder(config,"Library");
        PlayOpening=config?.ReadBool("PlayOpening",true)??true;
        Volume=float.TryParse(Field(config,"Volume"),NumberStyles.Float,CultureInfo.InvariantCulture,out float v)
            && float.IsFinite(v) ? Math.Clamp(v,0,1) : 1;
        var media=MediaCatalog.Open(root);
        Base=new CampaignEdition(this,media,false,ini);
        Expansion=new CampaignEdition(this,media,true,ini);
        foreach(var edition in new[]{Base,Expansion})
        foreach(var section in edition.Scenarios)
        {
            var name=section.Name.ToUpperInvariant();
            names[MixArchive.HashCrc32(name)]=name;
            names[MixArchive.HashClassic(name)]=name;
            editions[name]=edition;
        }
    }

    internal static string? Folder(IniSection? section,string key)
    {
        if(Field(section,key) is not {} value)return null;
        string path=Environment.ExpandEnvironmentVariables(value);
        return Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\",StringComparison.Ordinal)
            && Directory.Exists(path) ? path : null;
    }
    public string? ExternalMap(string file) =>
        (config?.ReadBool("IncludeExternalMaps",true)??true) && library!=null ? Path.Combine(library,file) : null;
    public string? Scenario(uint id)=>names.GetValueOrDefault(id);
    public CampaignMission Describe(string name,byte[] data) =>
        editions[name].Describe(name,CampaignBinding.Load(name,editions[name].Expansion,data,true)) with {Source=data};

    // Explicit secondary button. Never launch a process on selection or on a map action.
    internal string StartInstalledClient(bool expansion)
    {
        if(library==null)return "未配置本机游戏目录";
        string path=Path.Combine(library,expansion?"gamemd.exe":"game.exe");
        try
        {
            if(!File.Exists(path) || !File.Exists(Path.Combine(library,"steam_appid.txt")) ||
                System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription is not {} title ||
                !title.Contains(expansion?"Yuri":"Red Alert 2",StringComparison.OrdinalIgnoreCase))
                return "未找到对应版本的原版客户端";
            using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                {UseShellExecute=false,WorkingDirectory=library});
            return process==null?"启动失败，请检查 Steam":"已请求启动，请在原版菜单选择战役";
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {return "启动失败，请检查 Steam 和安装目录";}
    }
    internal IEnumerable<string> Sources(string name)
    {
        if(Path.GetFileName(name)!=name || !name.EndsWith(".mix",StringComparison.OrdinalIgnoreCase))yield break;
        yield return Path.Combine(Root,name);
        if(library!=null)yield return Path.Combine(library,name);
    }
}

internal sealed class CampaignEdition
{
    private readonly IniFile missions;
    private readonly IniSection? positions;
    private readonly string[] openings,others;
    private readonly Dictionary<string,string> strings=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string> descriptions=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,CampaignFilm> films=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> order=new();
    internal readonly CampaignVoices Voices;
    internal readonly bool Expansion;
    internal readonly IReadOnlyList<KeyValuePair<string,string>> Texts;
    internal readonly IReadOnlyList<CampaignReel> Gallery;
    internal readonly Lazy<IniFile> Rules;
    internal CampaignFilm? Film(int index)=> (uint)index<(uint)order.Count ? films.GetValueOrDefault(order[index]) : null;
    internal IEnumerable<IniSection> Scenarios=>missions.Sections.Where(s=>s.Name.EndsWith(".MAP",StringComparison.OrdinalIgnoreCase)
        && s.Name.Length>=9 && Field(s,"UIName")!=null);
    internal string? Text(string? id)=>id!=null ? strings.GetValueOrDefault(id) : null;
    internal string? Caption(CampaignVoice v)=>Text("VOX:"+v.File)??Voices.Text(v.Event);

    internal CampaignEdition(CampaignLibrary owner,MediaCatalog media,bool expansion,IniFile ini)
    {
        Expansion=expansion;
        var config=ini.GetSection("CampaignMedia");
        positions=ini.GetSection("Coordinates");
        string[] Fields(string key,string fallback)=>(Field(config,key)??fallback)
            .Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        openings=Fields("OpeningFields","Intro,Brief");
        others=Fields("OtherFields","Action,Win,Lose,PreMapSelect,PostScore");
        IniFile Read(string stem)=>IniFile.Parse(media.Read(stem+(expansion?"md.ini":".ini"))??[]);
        Rules=new Lazy<IniFile>(()=>Read("rules"));
        missions=Read("mission");
        foreach(var section in Read("battle").Sections)
            if(Field(section,"Scenario") is {} key && Field(section,"Description") is {} desc && desc.Contains(':'))
                descriptions[key]=desc;
        Voices=new CampaignVoices(media,expansion,ini.GetSection("CampaignDialogue"));
        string csf=expansion?"ra2md.csf":"ra2.csf";
        void AddTable(Func<byte[]?> read)
        {
            try
            {
                if(read() is not {} bytes)return;
                foreach(var (label,values) in CsfTable.Parse(bytes).Labels)
                    if(values.Length>0 && !string.IsNullOrWhiteSpace(values[0].Text))
                        strings.TryAdd(label,values[0].Text.Replace("\r","").Trim());
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
            {Console.Error.WriteLine($"{csf}: {e.Message}");}
        }
        foreach(var dir in new[]{owner.Root,CampaignLibrary.Folder(config,"Localization")})
            if(dir!=null && File.Exists(Path.Combine(dir,csf)))AddTable(()=>File.ReadAllBytes(Path.Combine(dir,csf)));
        AddTable(()=>media.Read(csf));
        var groups=Fields("TextGroups","Brief,LoadBrief,LoadMsg,Mission,Desc,VOX,Coop,LoadBriefShort")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Texts=strings.Where(p=>groups.Contains(p.Key.Split(':',2)[0]) ||
                p.Key.StartsWith("Name:CoopDesc",StringComparison.OrdinalIgnoreCase))
            .Concat(Voices.TextOnly).OrderBy(p=>p.Key,StringComparer.OrdinalIgnoreCase).ToArray();
        if(Read("art").GetSection("Movies") is {} movies)
            foreach(var value in movies.Values.Values)order.Add(Clean(value)??"");
        var names=new Dictionary<uint,string>();
        foreach(var id in order)
            names[MixArchive.HashCrc32(id+".bik")]=id;
        var packs=expansion?Fields("ExpansionMovies","movmd03.mix"):Fields("BaseMovies","movies01.mix,movies02.mix");
        foreach(string pack in packs)
        foreach(string path in owner.Sources(pack))
        {
            if(!File.Exists(path))continue;
            try
            {
                using var mix=MixArchive.OpenFile(path);
                foreach(var (id,entry) in mix.Index)
                {
                    if(entry.Length<44 || !mix.TryGetFileRange(entry,out _,out _))continue;
                    var h=mix.ReadEntryRange(entry,0,44);
                    if(h.Length!=44 || !h.AsSpan(0,3).SequenceEqual("BIK"u8) || BitConverter.ToUInt32(h,4)+8L!=entry.Length)continue;
                    int Number(int offset)=>BitConverter.ToInt32(h,offset);
                    float rate=Number(28)/(float)Number(32);
                    if(!(rate>=1 && rate<=120) || Number(8) is <1 or >9000)continue;
                    string name=names.GetValueOrDefault(id)??$"#{id:X8}";
                    films.TryAdd(name,new(name,path,entry,Number(20),Number(24),Number(8)/rate));
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {Console.Error.WriteLine($"{pack}: {e.Message}");}
        }
        Gallery=films.Values.OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase)
            .Select(f=>new CampaignReel(f.Width<=160?"通讯":"影片",f)).ToArray();
    }

    internal CampaignMission Describe(string name,IniFile map)
    {
        var section=missions.GetSection(name);
        string Resolve(string key)=>Text(Field(section,key))??"";
        string heading=Resolve("LSLoadMessage");
        string location=heading.Contains(" - ",StringComparison.Ordinal)?heading.Split(" - ",2)[1]:"";
        location=location.Split(['：',':'],2)[^1].Trim();
        if(location.StartsWith("地点",StringComparison.Ordinal))location=location[2..];
        string? coords=Field(positions,name);
        string? site=coords==null?null:(location.Length==0?name:location.Replace(',','，'))+","+coords;
        if(!descriptions.TryGetValue(name,out var description))
            description=descriptions.FirstOrDefault(p=>p.Key.StartsWith(name[..3]+"01",
                StringComparison.OrdinalIgnoreCase)).Value;
        var basic=map.GetSection("Basic");
        var messages=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var reels=new List<CampaignReel>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? id,string role,bool opening=false)
        {
            if(id!=null && films.TryGetValue(id,out var film) && seen.Add(id))reels.Add(new(role,film,opening));
        }
        foreach(string key in openings)Add(Field(basic,key),"开场",true);
        var linked=new List<string>();
        foreach(var (kind,type,value) in CampaignReferences.Read(map))
        {
            if(type==4 && Text(value) is {} message)messages.TryAdd(value,message);
            // Movie numbers index the declared sequence, not the INI keys (YR skips one key).
            if(kind==100 && int.TryParse(value,out int index) && (uint)index<(uint)order.Count)
                linked.Add(order[index]);
        }
        foreach(string key in others)Add(Field(basic,key),key.ToUpperInvariant() switch
            {"WIN"=>"胜利","LOSE"=>"失败","POSTSCORE"=>"结局",_=>"过场"});
        foreach(string id in linked)Add(id,"通讯");
        foreach(var item in Gallery)
            if(item.Film.Name.StartsWith(name[0]+name.Substring(3,2)+"_",StringComparison.OrdinalIgnoreCase))
                Add(item.Film.Name,item.Role);
        var title=Resolve("UIName");
        return new(name,this,title.Length>0?title:name,heading,Text(description)??"",Resolve("Briefing"),
            Resolve("LSLoadBriefing"),location,site,messages.ToArray(),reels,Voices.ForMap(map,name));
    }
}
#endif
