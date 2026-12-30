using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text;
using Microsoft.Win32;

namespace Nex.Tools;

internal partial class Editor:Window
{
    static readonly Dictionary<string,string> Labels=new(Store.Eq)
    {
        ["OccupyWeapon"]="驻楼武器",["EliteOccupyWeapon"]="精英驻楼武器",["DeathWeapon"]="死亡武器",
        ["SuperWeapon"]="超级武器",["SuperWeapon2"]="第二超级武器",["Spawns"]="释放单位",["FreeUnit"]="附赠单位",
        ["DeploysInto"]="部署为",["UndeploysInto"]="收起为",["Dock"]="停靠设施",["Roster"]="生产名单",
        ["Skills"]="可用技能",["UI.Skill"]="对应技能",["PrerequisiteOverride"]="替代前置",["Prerequisite.Negative"]="互斥前置",
        ["SiegeTargets"]="攻城目标",["FlankTargets"]="侧翼目标",["StrikePriority"]="打击优先级",["CapturePriority"]="占领优先级",
        ["SpyPriority"]="渗透优先级",["RaidPriority"]="突袭优先级",["WindowFacilities"]="时机判定设施",["BlastUnits"]="爆炸单位",
        ["EnergyTargets"]="能源目标",["IndustryTargets"]="工业目标",["AirTargets"]="空军目标",["SupportArmor"]="支援装甲",["AmphibiousLeaders"]="登陆先导",
        ["InterceptSpecialists"]="优先拦截渗透兵",["SalvageDry"]="矿尽时回收冗余矿厂",["CounterBonus"]="兵种反制权重",
        ["RapidResponse"]="机动应援",["Kite"]="利用射程后撤",["Disperse"]="分散躲避打击",["RetreatCover"]="撤退掩护",
        ["Outposts"]="远矿扩张",["SquadReinforce"]="小队补员",["HoldReserves"]="预留后备兵力",["SequenceAttacks"]="多线进攻",
        ["Down"]="卧倒过渡",["Up"]="起身",["FireProne"]="卧射",["Crawl"]="匍匐前进",["Deploy"]="部署",
        ["Idle1"]="待机动作 1",["Idle2"]="待机动作 2",["Die1"]="倒地动作 1",["Die2"]="倒地动作 2",
        ["Sequence"]="动作序列",["Image"]="图像代号",["Walk"]="行走",["Ready"]="站立",["Guard"]="警戒",["Prone"]="卧倒",["FireUp"]="射击",
        ["Strength"]="生命值",["Armor"]="装甲",["Primary"]="主武器",["Secondary"]="副武器",["ElitePrimary"]="精英主武器",
        ["EliteSecondary"]="精英副武器",["Cost"]="造价",["Power"]="电力",["Speed"]="移动速度",["Sight"]="视野",
        ["ROT"]="转向速度",["Damage"]="伤害",["ROF"]="射击间隔",["Range"]="射程",["MinimumRange"]="最小射程",
        ["Projectile"]="弹体",["Warhead"]="弹头",["Burst"]="连射数量",["Ammo"]="弹药",["Passengers"]="载员",
        ["Prerequisite"]="建造前置",["BuildLimit"]="建造上限",["BuildTimeMultiplier"]="生产时间倍率",
        ["TechLevel"]="科技等级",["Owner"]="所属国家",["Turret"]="炮塔",["Crusher"]="碾压",["Trainable"]="可晋升",
        ["FireRecovery"]="开火后摇",["FireWindup"]="开火前摇",["RollingTurnDegrees"]="移动转向角",
        ["Name"]="名称",["Targets"]="攻击目标",["SpeedType"]="移动类型",["CellSpread"]="爆炸半径",["Verses"]="装甲伤害倍率",
        ["ThinkSeconds"]="决策间隔（秒）",["WaveSeconds"]="出击间隔（秒）",["OpeningSeconds"]="首波下限（秒）",
        ["ForceLimit"]="兵力上限",["Omniscient"]="全图情报",["ConcurrentTeams"]="并行进攻队",
        ["Squads"]="作战小队",["IncomePercent"]="采矿收益百分数",["WaveMin"]="出击门槛",["WaveMax"]="队伍上限",
        ["RefineryLimit"]="矿厂上限",["WarLimit"]="重工上限",["Personality"]="指挥风格",["SquadPlans"]="可用编组",
        ["StrategySeconds"]="战略评估间隔",["GuardMiners"]="护矿",["AdaptiveStrategy"]="动态战略",
        ["UseInfiltration"]="间谍渗透",["UseCapture"]="工程师占领",["UseRaidTransport"]="运输突袭",
        ["UseLanding"]="两栖登陆",["CombinedArms"]="联合行动",["LearnRoutes"]="战局学习",
        ["HarvestersPerRefinery"]="每矿厂矿车数",["SquadReformRatio"]="重组比例",["HomeGuard"]="留守兵力",
        ["RetreatBelow"]="撤退血量",["ConcurrentRepairs"]="维修并发数",["Enabled"]="启用"
    };
    internal static string LabelFor(Field f)=>Labels.GetValueOrDefault(f.Key)??Catalog.FieldNames.GetValueOrDefault(f.Key)??(f.Key switch
    {
        _ when f.Key.StartsWith("EliteWeapon") && Store.Link(f.Key)!=null=>"精英武器槽 "+f.Key[11..],
        _ when f.Key.StartsWith("Weapon") && Store.Link(f.Key)!=null=>"武器槽 "+f.Key[6..],
        _ when Catalog.IsRoster(f) || f.Key.StartsWith("Plan.") || f.Key.StartsWith("SquadSize.")=>RelationName(f.Key),
        _=>f.Key.Split('.')[0] switch
    {"SquadCore"=>"核心成员","Weight"=>"生产权重","Cap"=>"数量上限","Target"=>"目标价值","Need"=>"需求条件","Plan"=>"战术权重",
     "SquadSupport"=>"支援成员","SquadSize"=>"编制人数",_=>""}});
    static string[] Categories=["全部对象","载具","步兵","飞机","海军",NavalTuning.Category,"建筑","武器","弹头","弹体","超级武器","向量轨迹","AI 指挥","技能",
        "世界与系统","地形与火山","生态","坠毁与死亡","美术与动画","操作与键位","共用规则","基础索引"];

    IEnumerable<(Field F,string Tag)> Attributes(Page p)
    {
        int Order(Field field)
        {
            if(p.Group==NavalTuning.Category || p.SourceName==Nex.Core.VolcanoTuning.FileName)return 0;
            if(p.Module=="Rules")
            {
                if(!movement && field.Layout)return 3;
                if(!movement && field.AutoTime!=null)return 2;
                if(!movement && field.Pending)return 40;
                if(movement && (field.Key=="FlightAltitude"||field.Key=="JetHeight"))return -10;
                if(movement && field.Key.StartsWith("Flight.HelicopterReverse"))return -9;
                if(movement && field.DriveOwner!=null)return -3;
                if(movement && field.Key.StartsWith("Flight."))return -4;
                if(movement && field.Pending)return 40;
                if(field.Key=="FlightAltitude")return 1;
                string[] priorities=["Strength","Cost","BuildTimeSeconds","ModelLayout","Speed","Armor","Primary","Secondary","Range","Damage","ROF","Sight","Power","TechLevel","BuildTimeMultiplier","Prerequisite"];
                int rank=Array.IndexOf(priorities,field.Key);
                if(rank>=0)return rank;
            }
            return Labels.ContainsKey(field.Key)?20:30;
        }
        foreach(var f in p.Fields.OrderBy(Order))yield return(f,p.Code);
        if(p.Module=="Art")
        {
            if(p.Fields.LastOrDefault(f=>f.Key=="Sequence") is {} action &&
                data.Pages.FirstOrDefault(link=>link.Module=="Art" && Store.Eq.Equals(link.Code,action.Value)) is {} seq)
                foreach(var f in seq.Fields)yield return(f,action.Value);
            yield break;
        }
        if(p.Module=="Rules")
            foreach(var edge in data.Index.Out(p).Where(e=>e.Key.StartsWith("Motion.") && e.To.Code==e.Key))
            {
                var bind=edge.To.Fields.FirstOrDefault(v=>v.Section switch{
                    "Motion.Projectiles" or "Motion.Impacts"=>Store.Eq.Equals(v.Key,p.Code),
                    _=>data.Index.Runtime(v.Key)==p});
                if(bind!=null)yield return(bind,"绑定 · "+edge.To.Display);
            }
        if(p.Group is not ("步兵" or "载具" or "飞机" or "海军" or "建筑" or "武器"))yield break;
        var shown=new HashSet<Page>();
        foreach(var f in p.Fields)
            if(data.Related(f) is {} related && shown.Add(related))
                foreach(var field in related.Fields.Where(x=>x.Module==p.Module).OrderByDescending(x=>Labels.ContainsKey(x.Key)))
                    yield return(field,"共享 · "+related.Display+"   /   "+related.Code);
    }

    static SolidColorBrush ColorOf(string hex)
    {
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;
    }
    static readonly Brush Gold=ColorOf("#EDC88D"),Grey=ColorOf("#9AAEC6"),Ink=ColorOf("#EDF3FC"),
        Line=ColorOf("#26354A"),Pale=ColorOf("#7EDFC7"),Blue=ColorOf("#9FCBFF"),Deep=ColorOf("#0C1422");
    Store data;
    readonly string backups;
    string module="Rules";
    bool loading,preview,movement;
    string KeyName(Field f)=>rawView?f.Key:Caption(f);
    readonly Dictionary<Field,Control> editors=new();
    readonly HashSet<Field> invalid=new();
    List<(Field F,string Tag)> current=[];
    public Editor(Store store,string? previewRoot=null)
    {
        data=store;assets=new(previewRoot??data.Root);
        InitializeComponent();SetupWorkspace();SetupMaterials();
        var cards=(CardConverter)Resources["CardData"];
        cards.Get=Card;cards.Glyph=TypeMark;
        SetUpLinks();SetUpGuide();SetUpWeather();SetUpRows();SetUpSearch();SetUpStudio(previewRoot==null);SetUpTrial();
        Mode.Click+=(_,_)=>{
            if(!CanLeave())return;
            rawView=!rawView;searchText.Clear();WarmSearch();Tag=rawView?Visibility.Visible:Visibility.Collapsed;
            Mode.Content=rawView?"返回中文":"查看原文";
            Render();
        };
        MoveOnly.Click+=(_,_)=>{
            if(!CanLeave())return;
            movement=!movement;loading=true;Filter.Clear();loading=false;Render();
        };
        UseStudioCaption(this);
        EnablePointerScroll(this);
        SourceInitialized+=(_,_)=>PlaceStartupWindow();
        Project.Text="NEX 测试版    ·    "+data.Files.Count+" 份配置";
        Project.ToolTip=data.Root;Title="NEX 调试台    /    "+data.Root;
        backups=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NexEngine","RulePanel","History",
            data.Root.Replace(':','_').Replace(Path.DirectorySeparatorChar,'_'));
        Rules.Click+=(_,_)=>Switch("Rules");Art.Click+=(_,_)=>Switch("Art");AI.Click+=(_,_)=>Switch("AI");
        Groups.SelectionChanged+=(_,_)=>Browse();Search.TextChanged+=(_,_)=>Browse();
        Filter.TextChanged+=(_,_)=>Render(filtering:true);
        Objects.SelectionChanged+=(_,_)=>{if(!loading && CanLeave()){movement=false;path.Clear();preview=false;loading=true;Filter.Clear();LinkFilter.Clear();loading=false;Render();}};
        CopyCode.Click+=(_,_)=>RunAction(()=>{Clipboard.SetText(Store.Script(current.Select(pair=>pair.F)));Status.Text="已复制当前配置原文";});
        Review.Click+=(_,_)=>ReviewChanges();
        More.Click+=(_,_)=>MenuPop.IsOpen=true;
        Export.Click+=(_,_)=>RunAction(ExportIni);
        Reload.Click+=(_,_)=>RunAction(()=>Refresh(true));
        Restore.Click+=(_,_)=>RunAction(Recover);
        Output.Click+=(_,_)=>RunAction(Save);
        Closing+=(_,e)=>{if(!Discard())e.Cancel=true;};
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.F&&!materialOpen){if(!BrowserOpen)TogglePane(true);Search.Focus();Search.SelectAll();e.Handled=true;}
            if(e.Key==Key.S){RunAction(Save);e.Handled=true;}
        };
        LayoutHost.SizeChanged+=(_,e)=>FitWorkspace(e.NewSize);
        Switch("Rules");
    }
    bool CanLeave()
    {
        if(invalid.Count==0 && weatherInvalid.Count==0)return true;
        Status.Text="请先修正红框中的值，或按 Esc 还原。";return false;
    }
    void RunAction(Action a)
    {
        MenuPop.IsOpen=false;
        try{if(CanLeave())a();}
        catch(Exception ex){Question("操作未完成",Friendly(ex),warning:true);}
    }
    void Switch(string key,Page? target=null)
    {
        if(!CanLeave())return;
        if(materialOpen)
        {
            LeaveMaterials();
            if(key==module&&target==null&&!preview)return;
        }
        loading=true;movement=false;kindFilter=0;module=key;preview=false;LinkFilter.Clear();if(target==null)path.Clear();
        UpdateNavigation();
        SectionTitle.Text=key switch{"Art"=>"图像资源","AI"=>"指挥策略","Weather"=>"天气与环境",_=>"规则对象"};
        WeatherBar.Visibility=Visibility.Collapsed;
        Filter.Tag="筛选属性";
        Search.Tag=key=="Weather"?"天气 / 型号 / 参数":"中文 / 代号 / 用途";
        Search.Clear();Filter.Clear();
        var available=data.Pages.Where(p=>p.Module==module).Select(p=>p.Group).ToHashSet();
        Groups.ItemsSource=key=="Weather" && data.Weather!=null?data.Weather.Categories:Categories.Where(g=>g==Categories[0]||available.Contains(g)).Select(GroupName).ToArray();
        Groups.SelectedIndex=0;loading=false;
        Browse(key switch{"Rules"=>"MTNK","Art"=>"GI","Weather"=>"Tornado",_=>"Nightmare"},target);
    }
    static bool Contains(string value,string term)=>value.Contains(term,StringComparison.OrdinalIgnoreCase);
    bool Match(Field f,string term)=>Contains(f.Key,term)||Contains(Caption(f),term)||Contains(Show(f,f.Value),term)||Contains(f.Section,term)||Contains(f.Value,term)||Contains(f.Hint,term);
    void Browse(string? keep=null,Page? target=null)
    {
        if(loading || !CanLeave())return;
        var previous=Objects.SelectedItem as Page;
        bool reuse=!preview && module!=WeatherBook.Module && target==null && keep==null && previous!=null && !showLinks;
        loading=true;preview=false;LinkFilter.Clear();if(target==null)path.Clear();
        string term=Search.Text.Trim();
        if(module==WeatherBook.Module && term.Length==0)keep??=(Objects.SelectedItem as Page)?.Code;
        var pages=module==WeatherBook.Module?BrowseWeather(term):data.Pages.Where(p=>p.Module==module && (Groups.SelectedIndex<=0 || GroupName(p.Group)==Groups.SelectedItem?.ToString()))
            .Where(p=>term.Length==0||Contains(data.Index.Keywords(p),term)||Contains(SearchText(p),term))
            .OrderByDescending(p=>Store.Eq.Equals(p.Code,term)||Store.Eq.Equals(p.Display,term))
            .ThenByDescending(p=>Contains(p.Title,term)).ThenByDescending(p=>Contains(p.English,term)).ThenBy(p=>Array.IndexOf(Categories,p.Group))
            .ThenBy(p=>Array.IndexOf(new[]{"Skirmish","Easy","Normal","Hard","Nightmare"},p.Code) is int i && i>=0?i:10)
            .ThenBy(p=>p.Group==NavalTuning.Category?NavalTuning.Order(p.Code):0)
            .ThenBy(p=>p.SourceName==Nex.Core.VolcanoTuning.FileName?VolcanoPanel.Order(p.Code):0)
            .ThenBy(p=>p.Title).ToArray();
        Total.Text=pages.Length.ToString();Objects.ItemsSource=pages;
        Objects.Visibility=ShowIf(pages.Length!=0);
        if(pages.Length>0)Objects.SelectedItem=target??pages.FirstOrDefault(p=>p.Code==keep)??pages[0];
        loading=false;
        if(!reuse || !ReferenceEquals(previous,Objects.SelectedItem))Render();
        else GoBack.IsEnabled=false;
        QueueReveal(!ReferenceEquals(previous,Objects.SelectedItem)||target!=null);
    }
    void Summary()
    {
        int problemCount=invalid.Count+weatherInvalid.Count;
        if(problemCount==0&&retryTrial)QueueTrial();
        WeatherScope.IsEnabled=WeatherImport.IsEnabled=WeatherExport.IsEnabled=Objects.IsEnabled=Groups.IsEnabled=Search.IsEnabled=Filter.IsEnabled=problemCount==0;
        RefreshStudio();
        int count=editedFields.Count;
        Review.Content=preview&&!materialOpen?"返回编辑":count==0?"查看改动":$"改动   {count}";
        Review.Foreground=count>0||preview?Gold:Ink;
        Mode.Foreground=rawView?Gold:Ink;
        UpdateStatus(problemCount,count);
    }
    void UpdateStatus(int problemCount,int count)
    {
        bool waiting=MaterialDot.Visibility==Visibility.Visible;
        Status.Foreground=problemCount>0?ThemeBrush("Error"):count>0||waiting?Gold:Grey;
        Status.Text=problemCount>0?$"{problemCount} 个输入待修正":
            waiting?(count>0?$"{count} 项草稿   ·   ":"")+"素材修改待应用":count==0?"已就绪":$"{count} 项改动尚未输出";
    }
    void Render(bool filtering=false)
    {
        if(loading || !CanLeave())return;
        loading=true;
        Page? page=Objects.SelectedItem as Page;
        Crumb.Text=preview?"调试台   /   待输出":page==null?ModuleName(module):ModuleName(module)+"   /   "+GroupName(page.Group)+(rawView?"   /   "+page.Code:"");
        MoveOnly.Visibility=!preview && page?.Group is ("载具" or "步兵" or "海军" or "飞机" or "共用规则" or "世界与系统") && (page.Code=="NexMotion" || page.Fields.Any(f=>f.Key is "Speed" or "FlightAltitude" or "JetHeight" or "ROT"))?Visibility.Visible:Visibility.Collapsed;
        if(MoveOnly.Visibility!=Visibility.Visible)movement=false;
        MoveOnlyLabel.Text=movement?"仅运动":"运动";MoveOnly.Foreground=movement?Blue:Ink;
        MoveOnly.Background=movement?ThemeBrush("Selected"):Brushes.Transparent;
        UpdateMotionSummary();
        Heading.ToolTip=page?.Detail;
        Heading.Text=preview?"改动预览":page?.Display??"没有匹配的对象";
        string q=Filter.Text.Trim();
        var entries=EditorRows(page,q);
        KindPicker.Visibility=preview?Visibility.Collapsed:Visibility.Visible;
        KindPicker.Content=kindFilter switch{1=>"数值 ▾",2=>"开关 ▾",_=>"全部类型 ▾"};
        KindPicker.Foreground=kindFilter==0?Ink:Blue;
        if(!preview && kindFilter!=0)entries.RemoveAll(e=>!MatchesKind(e));
        if(movement)entries.RemoveAll(r=>!Tuning.IsMovement(r.F) || !(page!.Fields.Contains(r.F)||r.Tag.StartsWith("绑定")));
        entries=ArrangeEntries(entries,page);
        FieldCount.Text=entries.Count+" 项";
        Jump.Visibility=Multi.Visibility=Pins.Visibility=ShowIf(page!=null&&!preview&&!page.WeatherPage);
        Star.Visibility=ShowIf(!preview&&page!=null);
        Pins.Background=pinsOnly?ThemeBrush("Selected"):Brushes.Transparent;
        current=entries.DistinctBy(e=>e.F).Select(e=>(e.F,e.Tag)).ToList();
        bool restored=PrepareRows(filtering,entries,page);
        weatherInputs.Clear();weatherInvalid.Clear();
        rowsToShow=entries;spans.Clear();
        if(!restored)AppendRows(!preview && page?.SourceName==Nex.Core.VolcanoTuning.FileName ? entries.Count : module=="Weather"?16:12);
        RenderPreview();
        UpdateEmptyState(page);
        Rows.ScrollToTop();
        if(module==WeatherBook.Module && !preview && page!=null)
        {
            weatherVisibleCount=entries.Count;
            RefreshWeatherSummary();
        }
        if(!filtering||Inspector.Visibility!=Visibility.Visible)DrawLinks();
        QueueRows();
        SourceTitle.Text=SourceName(current.FirstOrDefault().F?.File.Name??"");
        Tip.ToolTip=null;SourceTitle.ToolTip=null;
        Tip.Text=preview?"核对改动后，点击输出到 NEX。":module switch{
            "Weather"=>"输入数值或拖动滑杆。右键可恢复默认，↶ 撤销本行。标为共用的参数影响多个天气。",
            "Art"=>"动作序列通常依次填写起始帧、帧数和方向步长。",
            "AI"=>"按全局、阵营、难度、阵营专项、个性的顺序覆盖。",_=>"悬停查看用法，单击参数名锁定或解锁说明。共享武器影响所有使用者。"};
        if(preview)
        {
            var warnings=StudioWarnings(data.Changes).Take(4).ToArray();
            if(warnings.Length>0){Tip.Text=string.Join("  ·  ",warnings);Tip.ToolTip=string.Join("\n",warnings);}
        }
        if(!preview && data.Index.Shared(page) is {Length:>0} warning)Tip.Text=warning;
        if(module==WeatherBook.Module && !preview && page!=null && searchHint!=null)
            Tip.Text="已按左侧搜索词筛选参数。清空左侧搜索可查看本页其他参数。";
        loading=false;RefreshGuide();Summary();
    }
    void Inspect(Field f)
    {
        SourceTitle.Text=rawView?f.File.Name+"   /   "+f.Section:SourceName(f.File.Name)+"   /   "+Caption(f);
        if(showLinks && !preview && !loading) data.Index.Ensure();
        string info=data.Index.Explain(f);
        string used=data.Index.Shared(data.Index.Owner(f));
        ExplainField(f);
        Tip.Text=(used.Length>0?used+"  ":"")+(info.Length>0?info+"  ":"")+"原值    "+Show(f,f.Original);
        Tip.ToolTip=Tip.Text;
        if(CodeScroll.Visibility==Visibility.Visible && spans.TryGetValue(f,out var line))CodeScroll.ScrollIntoView(line);
    }
    readonly Dictionary<(string[] Codes,bool Raw),Choice[]> choiceLabels=new();
    Choice[] ChoicesFor(Field f,string[] options)
    {
        if(options.Length==0)return [];
        // Weapon and projectile pickers have the same stable catalog across units.
        // Unknown or differently cased authored IDs must still round-trip.
        bool share=options.Length>12 && f.Menu==null && f.Weather==null && !f.Boolean &&
            Store.Link(f.Key)!=null && !options.Contains("") &&
            options.Contains(f.Original) && options.Contains(f.Value);
        if(share && choiceLabels.TryGetValue((options,rawView),out var choices))return choices;
        choices=options.Append(f.Original).Append(f.Value).Distinct().Select(id=>new Choice(id,Show(f,id))).ToArray();
        if(share&&choiceLabels.Count<48)choiceLabels[(options,rawView)]=choices;
        return choices;
    }
    void AddField(Field f)
    {
        var row=new Grid{Margin=new Thickness(20,6,9,6),MinHeight=36};
        SetFieldColumns(row);
        var line=new Border{Child=row,BorderBrush=RowLine,BorderThickness=new Thickness(0,0,0,1)};
        var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,9,0)};
        RegisterGuide(f,line);
        label.Cursor=Cursors.Hand;
        label.Background=Brushes.Transparent;
        label.MouseLeftButtonDown+=(_,_)=>{ToggleGuide(f);Inspect(f);};
        string alias=Caption(f);
        if(trialMode && !SupportsTrial(f))label.Children.Add(Note("仅编辑 · 未实时发送",Gold,11));
        if(f.Key=="Speed" && data.Index.Owner(f)?.Group is "武器" or "弹体")alias="弹速";
        string explanation=data.Index.Explain(f);
        if(f.Pending && f.DefaultText.Length>0)explanation="默认值 "+f.DefaultText;
        label.ToolTip=(rawView?f.Address:alias)+"\n单击参数名锁定或解锁说明";
        if(alias.Length>0)label.Children.Add(new TextBlock{Text=alias,Foreground=Ink,FontSize=15,TextTrimming=TextTrimming.CharacterEllipsis});
        if(rawView)label.Children.Add(new TextBlock{Text=f.Key,Foreground=alias.Length==0?Ink:Grey,FontFamily=new FontFamily("Consolas"),FontSize=alias.Length==0?14:12,TextTrimming=TextTrimming.CharacterEllipsis});
        var difference=new TextBlock{Foreground=Gold,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12};
        label.Children.Add(difference);
        TextBlock? memberNames=null;
        if(Catalog.IsRoster(f))
        {
            memberNames=new TextBlock{Foreground=Pale,FontSize=12,TextWrapping=TextWrapping.Wrap,Text=explanation,Margin=new Thickness(0,3,0,0)};
            label.Children.Add(memberNames);
        }
        row.Children.Add(label);
        var reset=ResetButton("还原至 "+Show(f,f.Original));
        if(f.Layout)
        {
            var open=Tool(f.Value.Length==0?"打开操作图":"编辑操作图",()=>RunAction(()=>OpenLayout(f)));
            SetSymbol(open,"Cube");
            open.Style=(Style)FindResource("MaterialAction");
            if(f.Changed)open.Foreground=Gold;
            open.Height=34;
            Grid.SetColumn(open,1);row.Children.Add(open);
            reset.Click+=(_,_)=>RunAction(()=>SaveLayout(f,f.Original));
            Grid.SetColumn(reset,2);row.Children.Add(reset);
            difference.Text=f.Value==""?"默认位置和分件":Show(f,f.Value);
            difference.Foreground=f.Changed?Gold:Grey;
            SetResetState(reset,f.Changed);editors[f]=open;Fields.Children.Add(line);
            return;
        }
        var options=data.Options(f);
        var choices=ChoicesFor(f,options);
        Control input=options.Length>0?new ComboBox{ItemsSource=choices,IsSynchronizedWithCurrentItem=false,SelectedValuePath="Code",SelectedValue=f.Value}:
            new TextBox{Text=f.Value,Tag=Show(f,""),FontFamily=new FontFamily("Consolas, Microsoft YaHei UI")};
        input.Height=34;input.FontSize=14;
        System.Windows.Automation.AutomationProperties.SetName(input,alias);
        input.VerticalAlignment=VerticalAlignment.Center;input.ToolTip=alias+"\n"+Hint(f)+"\n原值   "+Show(f,f.Original);
        editors[f]=input;
        void StyleRow()
        {
            input.BorderBrush=invalid.Contains(f)?ColorOf("#FFA1A6"):f.Changed?Gold:ColorOf("#323E48");
            difference.Text=f.Changed||preview?"原值  "+Show(f,f.Original):"";
            difference.Visibility=f.Changed||preview?Visibility.Visible:Visibility.Collapsed;
            SetResetState(reset,f.Changed||invalid.Contains(f));
            if(spans.TryGetValue(f,out var r))r.Update(this,f);
        }
        void Change(string raw)
        {
            if(loading)return;
            try
            {
                bool rel=(Store.Link(f.Key)!=null || f.Key=="Sequence") && f.Value!=raw;
                var value=f.Check(raw);
                var before=Snapshot(f);
                f.Value=value;f.RestorePresence=null;
                RecordEdit(f,before);invalid.Remove(f);
                if(f.Key is "Flight.TurnRadius" or "Flight.TurnRate" || f.DriveOwner!=null && f.Key=="Enabled")
                    foreach(var (other,control) in editors)
                        if(other.FlightFallback!=null && control is TextBox number)
                            number.Tag=Show(other,"");
                if(f.Key is "Cost" or "BuildTimeMultiplier" or "Wall")
                    foreach(var (timer,control) in editors)
                        if(timer.AutoTime!=null && control is TextBox timeBox)
                        {
                            timeBox.Tag=Show(timer,"");
                            if(spans.TryGetValue(timer,out var span))span.Update(this,timer);
                        }
                if(memberNames!=null)memberNames.Text=data.Index.Explain(f);
                if(Tuning.IsMovement(f))UpdateMotionSummary();
                if(invalid.Count==0 && (activeHelp==f || !pinned&&input.IsKeyboardFocusWithin))ExplainField(f,true);
                if(input is ComboBox cb)input.ToolTip=cb.SelectedItem+"\n"+alias+"\n原值   "+Show(f,f.Original);
                if(rel && input is ComboBox)Dispatcher.InvokeAsync(()=>{
                    if(editors.GetValueOrDefault(f)==input && input.IsLoaded)Render();
                });
            }
            catch(Exception ex){invalid.Add(f);Tip.Text=Friendly(ex);GuideError(f,Tip.Text);}
            StyleRow();Summary();
        }
        void Reset()
        {
            if(input is ComboBox combo)combo.SelectedValue=f.Original;
            else ((TextBox)input).Text=f.Original;
            Change(f.Original);
        }
        reset.Click+=(_,_)=>Reset();
        input.GotKeyboardFocus+=(_,_)=>Inspect(f);
        input.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){Reset();e.Handled=true;}};
        if(input is ComboBox c)c.SelectionChanged+=(_,_)=>{if(c.SelectedItem is Choice s)Change(s.Code);};
        else if(input is TextBox box)
        {
            box.TextChanged+=(_,_)=>Change(box.Text);
            box.LostKeyboardFocus+=(_,_)=>{if(!invalid.Contains(f))box.Text=f.Value;
                if(showLinks && !loading && f.Changed)Dispatcher.InvokeAsync(DrawLinks);};
            box.KeyDown+=(_,e)=>{if(e.Key==Key.Enter && !invalid.Contains(f))box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));};
        }
        StyleRow();Grid.SetColumn(reset,2);row.Children.Add(reset);
        if(input is ComboBox selected)input.ToolTip=selected.SelectedItem+"\n"+alias+"\n原值   "+Show(f,f.Original);
        if(Catalog.IsRoster(f) && input is TextBox memberBox)
        {
            var slot=new DockPanel();
            var add=new Button{Content="编组",FontSize=12,Padding=new Thickness(6,2,6,2),Height=34,Margin=new Thickness(4,0,0,0),ToolTip="勾选中文成员，保留其他代号和顺序"};
            add.Click+=(_,_)=>EditRoster(f,memberBox);
            DockPanel.SetDock(add,Dock.Right);slot.Children.Add(add);slot.Children.Add(input);
            Grid.SetColumn(slot,1);row.Children.Add(slot);
        }
        else if(!rawView && input is TextBox edit)
        {
            Grid.SetColumn(edit,1);row.Children.Add(edit);
            var caption=new TextBlock{Foreground=Ink,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            var cover=new Border{Background=Deep,Margin=new Thickness(3,4,3,4),Padding=new Thickness(8,0,8,0),Child=caption,IsHitTestVisible=false};
            void UpdateCover()
            {
                caption.Text=Show(f,f.Value);
                cover.Visibility=edit.IsKeyboardFocusWithin||edit.Text==caption.Text||edit.Text.Length==0||invalid.Contains(f)?Visibility.Collapsed:Visibility.Visible;
                edit.ToolTip=alias+"\n"+caption.Text+"\n"+Hint(f);
            }
            edit.IsKeyboardFocusWithinChanged+=(_,_)=>UpdateCover();
            edit.TextChanged+=(_,_)=>UpdateCover();
            Grid.SetColumn(cover,1);row.Children.Add(cover);UpdateCover();
        }
        else {Grid.SetColumn(input,1);row.Children.Add(input);}
        EnhanceRow(f,input,line,row,label);
        Fields.Children.Add(line);
    }
    bool Discard()=>!PendingMaterials&&!data.Changes.Any() && invalid.Count==0 && weatherInvalid.Count==0 ||
        Question("放弃草稿",PendingMaterials?"继续会丢失未应用的素材编辑及所有未输出的草稿。":"继续会丢失当前未输出的改动。","放弃改动",true);
    void Refresh(bool ask)
    {
        if(ask&&!Discard())return;
        string? code=(Objects.SelectedItem as Page)?.Code;
        var fresh=new Store(data.Root);path.Clear();data=fresh;ClearStudio();SetUpSearch();loading=true;Filter.Clear();loading=false;
        if(module==WeatherBook.Module && data.Weather==null){Switch("Rules");WeatherProblem();return;}
        Browse(code);QueueTrial();
    }
    void Save()
    {
        if(!ResolveMaterials("核对输出",Save))return;
        if(trialMode){PromoteTrial();return;}
        if(!data.Changes.Any()){Status.Text="当前没有待输出的改动";return;}
        if(!materialOpen){preview=true;loading=true;Filter.Clear();loading=false;Render();}
        var changed=data.Changes.ToList();
        if(!ConfirmChanges(changed,false))return;
        data.Save(backups);Refresh(false);Status.Text="已输出并备份   ·   通过 run-beta.cmd 重新构建并开局";
    }
    void ExportIni()
    {
        var dialog=new OpenFolderDialog{Title="选择快照导出目录"};
        if(dialog.ShowDialog(this)!=true)return;
        string folder=data.Export(dialog.FolderName);
        Question("已导出配置","规则、图像、电脑行为三份快照已保存到\n"+folder+"\n\n如需让游戏读取改动，请使用「输出到 NEX」。");
    }
    void Recover()
    {
        if(PendingMaterials){Status.Text="请先在素材操作图中应用或放弃当前修改。";return;}
        if(data.Changes.Any())throw new Exception("请先输出改动或重新载入。");
        if(!Directory.Exists(backups))throw new Exception("暂无备份。");
        var dialog=new OpenFolderDialog{InitialDirectory=backups,Title="选择时间戳备份目录"};
        if(dialog.ShowDialog(this)!=true)return;
        if(!Store.Eq.Equals(Path.GetDirectoryName(dialog.FolderName),backups))throw new Exception("请选择备份目录中的一个版本。");
        int n=data.RestorePreview(dialog.FolderName);ClearStudio();data.Index.Rebuild();
        preview=true;loading=true;Filter.Clear();loading=false;Render();Status.Text=$"恢复预览   ·   {n} 项，点击输出到 NEX 后生效。";
    }
    internal string Audit(string dir)
    {
        var fields=data.Files.SelectMany(s=>s.Fields).ToList();
        var keys=fields.Where(f=>!Catalog.Chinese(Caption(f))).Select(f=>f.Address).ToArray();
        var missing=fields.Where(f=>data.Options(f).Length>0)
            .SelectMany(f=>data.Options(f).Append(f.Value).Distinct().Where(x=>!Catalog.Chinese(Show(f,x))).Select(x=>f.Key+"="+x)).Distinct().ToList();
        File.WriteAllLines(Path.Combine(dir,"translation-gaps.tsv"),keys.Concat(missing));
        File.WriteAllLines(Path.Combine(dir,"localized.tsv"),fields.Select(f=>{
            var (body,example)=Usage(f);
            if(!Catalog.Chinese(body))throw new Exception("缺少中文说明 "+f.Address);
            return string.Join("\t",ModuleName(f.Module),SectionName(f),Caption(f),Show(f,f.Value),f.Section,f.Key,f.Value,
                body.Replace('\t',' '),example.Replace('\t',' '),f.File.Name,f.Pending?"可选覆盖":f.Virtual?"继承值":"已有值");
        })
            .Prepend("模块\t对象\t参数\t显示值\t原始段名\t原始键名\t原始值\t用法\t案例或提示\t数据源\t状态"),System.Text.Encoding.UTF8);
        if(keys.Length+missing.Count>0)throw new Exception("未翻译字段或选项 "+string.Join(",",keys.Concat(missing).Take(10)));
        return $"中文字段 {fields.Count}，未翻译键名 {keys.Length}，未翻译选项 {missing.Count}，可选覆盖 {fields.Count(f=>f.Pending)}";
    }
    internal bool TestSelection(string? folder,bool weatherOnly=false,bool gyreOnly=false)
    {
        void Shot(string id,int w,int h)
        {
            if(folder==null)return;
            Directory.CreateDirectory(folder);
            ArrangeWorkspace(w,h);
            CanvasRoot.Measure(new Size(w,h));CanvasRoot.Arrange(new Rect(0,0,w,h));CanvasRoot.UpdateLayout();
            RevealSelection();CanvasRoot.UpdateLayout();
            var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bmp.Render(CanvasRoot);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var stream=File.Create(Path.Combine(folder,id+".png"));encoder.Save(stream);
        }
        string Contents()=>string.Join("\n",CodeScroll.Items.Cast<PreviewLine>().Select(l=>l.Key+l.Text));
        if(gyreOnly){TestGyreUi(Shot);return true;}
        if(weatherOnly){TestWeatherUi(Shot);return true;}
        TestVolcanoUi(Shot);
        TestGyreUi(Shot);
        TestWeatherUi(Shot);
        TestStudio(Shot,folder);
        TestWorkspace(Shot);
        TestMaterialWorkspace(Shot);
        TestPointerInput();
        Shot("rules",1300,820);
        if(!Contents().Contains("生命值 = ")||Contents().Contains("Strength ="))throw new Exception("中文预览失败");
        Mode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(!Contents().Contains("Strength = ")||data.Changes.Any())throw new Exception("原文切换失败");
        Mode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Search.Text="夜鹰直升机";movement=true;Render();var turn=editors.Keys.Single(f=>f.Key=="Flight.TurnRadius");
        var pause=editors.Keys.Single(f=>f.Key=="Flight.HelicopterReversePauseSeconds");
        if(GroupFor(pause)!="直升机掉头" || !SupportsTrial(pause) ||
            !current.Any(x=>x.F.DriveOwner=="SHAD" && x.F.Key=="DriftSeconds" && SupportsTrial(x.F)))
            throw new Exception("仅运动页面遗漏直升机停顿或平移");
        ExplainField(pause);
        if(!HelpExample.Text.Contains("0.4"))throw new Exception("掉头停顿说明缺失");
        ExplainField(turn);
        if(!current.Any(x=>x.F.Section=="Motion.Skills"))throw new Exception("单位页未显示位移绑定");
        if(!HelpExample.Text.Contains("3")  || !HelpBody.Text.Contains("半径"))throw new Exception("转弯说明缺失");
        PinHelp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ExplainField(editors.Keys.First());
        if(activeHelp!=turn)throw new Exception("说明锁定失效");
        PinHelp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ToggleGuide(turn);ExplainField(editors.Keys.First());
        if(!pinned || activeHelp!=turn)throw new Exception("行内锁定失效");
        ToggleGuide(turn);
        ExplainField(pause,true);
        Shot("flight",1280,800);
        ExplainField(turn,true);
        ScriptTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TestLongPage(turn);
        VisualTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Search.Text="螺旋运动";movement=false;Render();ExplainField(editors.Keys.Single(f=>f.Key=="Motion.CircleAngle"));
        FontHelp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Shot("vector",1280,800);
        FontHelp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Search.Clear();
        Search.Text="20mmRapid";
        var gun=data.Index.Get("武器","20mmRapid")!;
        if(Objects.SelectedItem as Page!=gun || !Heading.Text.Contains("机枪"))throw new Exception("武器精确定位失败");
        showLinks=true;Render();ExplainField(editors.Keys.First(f=>f.Key=="Damage"));Shot("weapon",1280,780);
        var miner=data.Index.Get("载具","HARV")!;
        Navigate(miner);Shot("miner",1040,680);
        var primary=editors.Single(e=>e.Key.Key=="Primary");
        var menu=(ComboBox)primary.Value;
        if(menu.SelectedItem is not Choice option || !option.Label.Contains("机枪"))throw new Exception("双语武器下拉失败");
        menu.SelectedValue="105mm";
        if(primary.Key.Value!="105mm" || data.Index.In(gun).Any(e=>e.From==miner) || !data.Index.In(data.Index.Get("武器","105mm")!).Any(e=>e.From==miner))
            throw new Exception("共享关系更新失败");
        menu.SelectedValue="20mmRapid";
        if(!Contents().Contains("主武器 = 武装采矿车机枪") || primary.Key.Changed || !data.Index.In(gun).Any(e=>e.From==miner))throw new Exception("武器还原失败");
        Back();if(Objects.SelectedItem as Page!=gun)throw new Exception("关联返回失败");
        Navigate(data.Index.Get("武器","20mmRapid","Art")!);if(module!="Art")throw new Exception("跨栏切换失败");
        Back();if(module!="Rules" || Objects.SelectedItem as Page!=gun)throw new Exception("跨栏返回失败");
        showLinks=false;
        Switch("AI");Search.Text="苏军编制";Filter.Text="核心成员";Shot("squad",1260,780);
        var group=editors.First(x=>x.Key.Key=="SquadCore.Assault");
        var source=group.Key;
        if(!data.Index.Members(source).Any(c=>c.Code=="mtnk"&&c.Label.Contains("天启")))throw new Exception("编组代号失败");
        var entry=(TextBox)group.Value;
        entry.Text=ComposeMembers(source.Value,"mtnk",false);
        if(source.Value.Contains("mtnk") || data.Index.Explain(source).Contains("天启"))throw new Exception("成员未移除");
        entry.Text=ComposeMembers(source.Value,"mtnk",true);
        if(!source.Value.EndsWith("mtnk") || !data.Index.Explain(source).Contains("天启"))throw new Exception("成员未加入");
        entry.Text=source.Original;
        Switch("Rules");Search.Text="苏军采矿车机枪";
        if(!Objects.Items.Contains(gun))throw new Exception("用途搜索失败");
        Search.Text="War Miner";if(!Objects.Items.Contains(miner))throw new Exception("英文原名搜索失败");
        Search.Clear();
        Switch("Art");ExplainField(editors.Keys.First(f=>f.Key=="Walk"));Shot("art",1050,675);
        if(!HelpExample.Text.Contains("8,5,6") || !Contents().Contains("[美国大兵动作]"))throw new Exception("Art 关联失败");
        Switch("AI");ExplainField(editors.Keys.First(f=>f.Key=="OpeningSeconds"));Shot("ai",1260,760);
        if(!HelpExample.Text.Contains("90") || !Contents().Contains("[噩梦]"))throw new Exception("AI 页面缺失");
        Switch("Rules");Search.Text="灰熊坦克";Filter.Text="伤害";
        bool ok=Heading.Text.Contains("灰熊") && current.Any(r=>r.F.Key=="Damage");
        Filter.Clear();
        var duration=editors.Single(pair=>pair.Key.Key=="BuildTimeSeconds");
        var seconds=(TextBox)duration.Value;
        var price=editors.Single(pair=>pair.Key.Key=="Cost");
        var oldPrice=price.Key.Value;
        string auto=duration.Key.DefaultText;
        ((TextBox)price.Value).Text="2500";
        if(duration.Key.DefaultText==auto || !seconds.Tag.ToString()!.Contains(duration.Key.DefaultText))throw new Exception("工期没有跟随造价");
        ((TextBox)price.Value).Text=oldPrice;
        seconds.Text="12.5";
        if(duration.Key.Value!="12.5" || !SupportsTrial(duration.Key))throw new Exception("建造时间编辑或实时支持失败");
        seconds.Text="";
        if(duration.Key.Present)throw new Exception("未恢复自动工期");
        seconds.Text=duration.Key.Original;
        var armor=editors.Single(pair=>pair.Key.Key=="Armor");
        var choices=(ComboBox)armor.Value;
        string original=armor.Key.Value;
        choices.SelectedItem=choices.Items.Cast<Choice>().First(x=>x.Code!=original);
        if(armor.Key.Value==original || !Contents().Contains("装甲 = "+Show(armor.Key,armor.Key.Value)))throw new Exception("下拉选项未同步");
        choices.SelectedValue=original;
        var hp=editors.Single(pair=>pair.Key.Key=="Strength");
        ((TextBox)hp.Value).Text="487";
        preview=true;Render();
        return ok && current.Count==1 && current[0].F.Value=="487";
    }
}
