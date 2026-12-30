#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Nex.Core;
using Table=System.Collections.Generic.Dictionary<string,System.Collections.Generic.Dictionary<string,string>>;

namespace Nex.App;

// 仅供交互入口。开局时将有变化的键交给与项目 INI 相同的读取器，保留未展示的调试参数。
internal sealed class FrontierOptions
{
    internal const string Section="Frontier", ArtSection="SkirmishArt.Frontier";
    internal const string View="StartView", Side="StartFaction", Sky="StartWeather";
    internal static readonly WeatherType[] Weather=Enum.GetValues<WeatherType>();
    internal MenuAction Action {get;}
    internal FrontierVolcano? Volcano {get;}
    internal string Title=>Action switch
    {
        MenuAction.OpenFrontierVolcano=>FrontierVolcano.Name,
        MenuAction.OpenProvingGround=>WeatherLabMap.DisplayName,
        MenuAction.OpenPerfTest=>"性能测试",
        _=>FrontierMap.DisplayName
    };
    internal int ViewCount=>Action switch
    {
        MenuAction.OpenProvingGround=>WeatherLabMap.Sites.Count,
        MenuAction.OpenPerfTest=>0,
        MenuAction.OpenFrontierVolcano=>Volcano!.Looks.Length,
        _=>FrontierMap.LandViews.Length+3
    };
    private string MapSection=>Action switch
    {
        MenuAction.OpenProvingGround=>"ProvingGroundSetup",
        MenuAction.OpenPerfTest=>"PerformanceSetup",
        _=>Section
    };
    internal static string PathFor(MenuAction action)=>Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"NexEngine","Beta",action switch
        {
            MenuAction.OpenProvingGround=>"provingground.ini",
            MenuAction.OpenFrontierVolcano=>"frontier-volcano.ini",
            MenuAction.OpenPerfTest=>"performance.ini",
            MenuAction.OpenFrontier=>"frontier.ini",
            _=>throw new ArgumentOutOfRangeException(nameof(action))
        });
    internal string SavePath=>PathFor(Action);
    private readonly FrontierRules baseline;
    private FrontierRules Apply(FrontierRules rules,Table sections)=>
        rules.Apply(sections,MapSection,Math.Max(0,ViewCount-1));
    internal FrontierRules Selection()=>Apply(baseline,UnitRules.ParseSections(Overrides()));

    private readonly Dictionary<string,int> defaults;
    private readonly Dictionary<string,int> values;
    internal int this[string key] { get=>values[key]; set=>values[key]=value; }
    internal int StartView=>values.GetValueOrDefault(View);
    internal Faction Faction=>values[Side]==1?Faction.Soviet:Faction.Allied;
    internal string? WeatherName=>values[Sky]==0?null:Weather[values[Sky]-1].ToString();
    internal bool Changed(string key)=>values[key]!=defaults[key];
    internal void Reset(){foreach(var (k,v) in defaults)values[k]=v;}

    private string Group(string k)=>k is "AnimalLimit" or "OceanSites"?ArtSection:MapSection;

    // 显式白名单。用户配置不能覆盖其他地图、调试台或全局战斗规则。
    private Dictionary<string,int> Values(FrontierRules r,SkirmishArtProfile art)
    {
        var all=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(r.StressPerSide)]=r.StressPerSide,[nameof(r.PerformanceHud)]=r.PerformanceHud?1:0,
            [nameof(r.LabHour)]=r.LabHour,[nameof(r.LockHour)]=r.LockHour?1:0,
            [nameof(r.HideWeatherPanel)]=r.HideWeatherPanel?1:0,[nameof(r.LabAnimalLimit)]=r.LabAnimalLimit,
            [View]=r.StartView,[Side]=(int)r.StartFaction,
            [Sky]=r.StartWeather is {} w ? Array.IndexOf(Weather,w)+1:0,
            [nameof(r.Credits)]=r.Credits,[nameof(r.TechLevel)]=r.TechLevel,
            [nameof(r.Opponent)]=r.Opponent,
            [nameof(r.OpponentSide)]=r.OpponentSide,
            [nameof(r.OpponentCredits)]=r.OpponentCredits,
            [nameof(r.OpponentDistance)]=r.OpponentDistance,
            [nameof(r.ShortGame)]=r.ShortGame?1:0,
            [nameof(r.GameSpeed)]=r.GameSpeed,
            [nameof(r.BuildSpeed)]=r.BuildSpeed,
            [nameof(r.AllowSuperWeapons)]=r.AllowSuperWeapons?1:0,
            [nameof(r.AllowMcvRedeploy)]=r.AllowMcvRedeploy?1:0,
            [nameof(r.AllowStolenTech)]=r.AllowStolenTech?1:0,
            [nameof(r.AllowNavalCombat)]=r.AllowNavalCombat?1:0,
            [nameof(r.MultiEngineer)]=r.MultiEngineer?1:0,
            [nameof(r.ExploreMap)]=r.ExploreMap?1:0,
            [nameof(r.Blackout)]=r.Blackout?1:0,
            [nameof(r.Tanks)]=r.Tanks,[nameof(r.Base)]=r.Base?1:0,
            [nameof(r.Fleet)]=r.Fleet?1:0,[nameof(r.Reveal)]=r.Reveal?1:0,
            [nameof(r.Seed)]=r.Seed,[nameof(r.Trees)]=r.Trees,
            [nameof(art.AnimalLimit)]=art.AnimalLimit,[nameof(art.OceanSites)]=art.OceanSites,
            [nameof(r.MountainScale)]=r.MountainScale,[nameof(r.VolcanoScale)]=r.VolcanoScale,
            [nameof(r.LavaRate)]=r.LavaRate,[nameof(r.AshDensity)]=r.AshDensity,
            [nameof(r.Gyre)]=r.Gyre?1:0,[nameof(r.NavalTrials)]=r.NavalTrials?1:0,
            [nameof(r.TrialSurface)]=r.TrialSurface?1:0,[nameof(r.TrialSpacing)]=r.TrialSpacing,
            [nameof(r.TrialDelayMs)]=r.TrialDelayMs
        };

        return FrontierSetup.Keys(Action).ToDictionary(key=>key,key=>all[key],StringComparer.OrdinalIgnoreCase);
    }

    internal FrontierOptions(IEnumerable<Table> layers,string? personal=null,
        MenuAction action=MenuAction.OpenFrontier,FrontierVolcano? volcano=null)
    {
        Action=action;
        Volcano=action==MenuAction.OpenFrontierVolcano
            ? volcano??FrontierVolcano.Load()??throw new InvalidDataException("无法读取烬冠火山布局。")
            : null;
        var rules=action switch
        {
            MenuAction.OpenProvingGround=>new FrontierRules {Credits=10000,Tanks=3},
            MenuAction.OpenPerfTest=>new FrontierRules {Reveal=false},
            _=>new FrontierRules()
        };
        var art=new SkirmishArtRules();
        foreach(var layer in layers)
        {
            rules=Apply(rules,layer);
            if(action==MenuAction.OpenFrontier)art.Merge(layer);
        }
        if(Volcano!=null)rules=Apply(rules with {StartView=FrontierVolcano.SummitView},Volcano.Sections);
        baseline=rules;
        defaults=Values(rules,art.Resolve("tem",Section,rules.Seed));
        if(!string.IsNullOrEmpty(personal))
        {
            var saved=UnitRules.ParseSections(personal);
            var allowed=new Table(StringComparer.OrdinalIgnoreCase);
            foreach(string key in defaults.Keys)
            {
                string group=Group(key);
                if(!saved.TryGetValue(group,out var row)||!row.TryGetValue(key,out var raw))continue;
                if(!allowed.ContainsKey(group))allowed[group]=new(StringComparer.OrdinalIgnoreCase);
                allowed[group][key]=raw;
            }
            rules=Apply(rules,allowed);
            art.Merge(allowed);
        }
        values=Values(rules,art.Resolve("tem",Section,rules.Seed));
    }

    internal string Overrides()
    {
        var text=new StringBuilder();
        foreach(var group in values.Keys.Where(Changed).GroupBy(Group))
        {
            text.Append('[').Append(group.Key).AppendLine("]");
            foreach(var key in group)
            {
                string value=key switch
                {
                    Sky=>WeatherName??"Auto",Side=>Faction.ToString(),
                    "Fleet" or "Base" or "Reveal" or "Gyre" or "NavalTrials" or "TrialSurface"
                    or "PerformanceHud" or "LockHour" or "HideWeatherPanel"
                    or "ShortGame" or "AllowSuperWeapons" or "AllowMcvRedeploy" or "AllowStolenTech" or "AllowNavalCombat"
                    or "MultiEngineer" or "ExploreMap" or "Blackout"
                        =>values[key]==1?"yes":"no",
                    _=>values[key].ToString(System.Globalization.CultureInfo.InvariantCulture)
                };
                text.Append(key).Append('=').AppendLine(value);
            }
        }
        return text.ToString();
    }

    internal void Save(string path)
    {
        var text=Overrides();
        if(text.Length==0 && !File.Exists(path))return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Environment.ProcessId+".tmp";
        File.WriteAllText(temp,text);
        File.Move(temp,path,true);
    }
}

public sealed partial class Ra2Game
{
    private FrontierOptions? _frontierSession;
    private Faction _frontierPreviousFaction;

    private bool _previousPerfHud;

    internal static FrontierOptions ReadFrontierOptions(bool personal,MenuAction action=MenuAction.OpenFrontier)
    {
        // 菜单只读配置，避免在进入对局前调用 LoadRules 改变全局规则。
        var layers=new List<Table>();
        foreach(var file in new[]{"rulesmd.ini","rulesmd.beta.ini"})
            if(FindLocalRules(file) is {} source)layers.Add(UnitRules.ParseSections(File.ReadAllText(source)));
        string? saved=null;
        var path=FrontierOptions.PathFor(action);
        if(personal && File.Exists(path))
        {
            try {saved=File.ReadAllText(path);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            {Console.Error.WriteLine($"测试图设置读取失败，使用项目默认值。{e.Message}");}
        }
        return new FrontierOptions(layers,saved,action);
    }

    private void CloseFrontierSession()
    {
        if(_frontierSession==null)return;
        if(_frontierSession.Action==MenuAction.OpenPerfTest)_performance.Visible=_previousPerfHud;
        _frontierSession=null;
        _playerFaction=_frontierPreviousFaction;
    }
}
#endif
