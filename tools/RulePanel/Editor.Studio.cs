using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Text.Json;
using System.Globalization;
using Microsoft.Win32;
namespace Nex.Tools;

internal partial class Editor
{
    readonly StudioAssets assets;
    sealed record Library(HashSet<string> Stars,HashSet<string> Pins,List<string> Recent);
    Library library=new([],[],[]);
    // Preserve the existing favourites and history when moving naval rows out of the systems list.
    static string PageId(Page p)=>string.Join("|",p.Module,p.Group==NavalTuning.Category?"世界与系统":p.Group,p.SourceName,p.Code);
    string FieldId(Field f)=>f.Address+"|"+f.File.Fields.Where(x=>x.Section==f.Section&&x.Key==f.Key).TakeWhile(x=>x!=f).Count();
    IEnumerable<Page> AllPages()=>data.Pages.Concat(data.Weather?.Pages??[]);
    static Button Tool(string name,Action? action=null)
    {
        var b=new Button{Content=name,Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,3,0,3)};
        if(action!=null)b.Click+=(_,_)=>action();return b;
    }
    static TextBlock Note(string msg,Brush? color=null,double size=13)=>new(){Text=msg,Foreground=color??Ink,FontSize=size,
        TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,4)};
    static MenuItem Item(string name,Action action)
    {
        var item=new MenuItem{Header=name,Padding=new Thickness(9,6,9,6)};
        item.Click+=(_,_)=>action();return item;
    }
    static void Menu(FrameworkElement target,IEnumerable<MenuItem> items)
    {
        var m=new ContextMenu{PlacementTarget=target,Placement=PlacementMode.Bottom};
        foreach(var i in items)m.Items.Add(i);
        if(m.Items.Count==0)m.Items.Add(new MenuItem{Header="还没有记录",IsEnabled=false});
        m.IsOpen=true;
    }
    void SetUpStudio(bool persist)
    {
        string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NexEngine","RulePanel","library.json");
        if(persist)
        {
            try{if(File.Exists(file)&&JsonSerializer.Deserialize<Library>(File.ReadAllText(file)) is {Stars:not null,Pins:not null,Recent:not null} saved)library=saved;}
            catch(Exception ex) when(ex is JsonException or IOException or UnauthorizedAccessException){}
            Closed+=(_,_)=>{
                try{Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllText(file,JsonSerializer.Serialize(library));}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){System.Diagnostics.Debug.WriteLine(ex);}
            };
        }
        Star.Click+=(_,_)=>{
            if(Objects.SelectedItem is not Page p)return;
            if(!library.Stars.Add(PageId(p)))library.Stars.Remove(PageId(p));RefreshStudio();
        };
        IEnumerable<MenuItem> Bookmarks(bool starred)
        {
            var map=AllPages().DistinctBy(PageId).ToDictionary(PageId);
            IEnumerable<string> ids=starred?library.Stars:library.Recent;
            return ids.Where(map.ContainsKey).Select(id=>Item(ModuleName(map[id].Module)+"  /  "+map[id].Display,()=>Navigate(map[id])));
        }
        StarList.Click+=(_,_)=>Menu(StarList,Bookmarks(true));
        Recent.Click+=(_,_)=>Menu(Recent,Bookmarks(false));
        KindPicker.Click+=(_,_)=>Menu(KindPicker,new[]{"全部类型","数值","开关"}.Select((text,i)=>
            Item((i==kindFilter?"✓  ":"     ")+text,()=>SelectKind(i))));
        Jump.Click+=(_,_)=>Menu(Jump,groupFields.Select(pair=>Item(pair.Key[1..]+"    "+pair.Value.Count,()=>JumpTo(pair.Key))));
        Pins.Click+=(_,_)=>{
            if(!CanLeave())return;
            pinsOnly=!pinsOnly;Render();
            if(pinsOnly&&current.Count==0)Status.Text="右键属性行，选择「收藏此参数」。再点一次「常用」查看全部。";
        };
        UndoEdit.Click+=(_,_)=>Travel(false);RedoEdit.Click+=(_,_)=>Travel(true);
        History.Click+=(_,_)=>RunAction(ShowHistory);
        Multi.Click+=(_,_)=>RunAction(BatchEdit);Batch.Click+=(_,_)=>RunAction(BatchEdit);
        PresetOpen.Click+=(_,_)=>RunAction(LoadPatch);PresetSave.Click+=(_,_)=>RunAction(SavePatch);
        PreviewKeyDown+=(_,e)=>{
            if(materialOpen||Keyboard.Modifiers!=ModifierKeys.Control || e.Key is not (Key.Z or Key.Y))return;
            if(Search.IsKeyboardFocusWithin||Filter.IsKeyboardFocusWithin||LinkFilter.IsKeyboardFocusWithin||!CanLeave())return;
            e.Handled=true;Travel(e.Key==Key.Y);
        };
        void Select(string tab)
        {
            if(!CanLeave())return;
            showLinks=showWeatherInfo=false;toolTab=tab;DrawLinks();
        }
        ScriptTab.Click+=(_,_)=>Select("script");VisualTab.Click+=(_,_)=>Select("view");DiffTab.Click+=(_,_)=>Select("diff");
    }
    Page? studioPage;
    int kindFilter;
    void SelectKind(int kind)
    {
        if(!CanLeave())return;
        kindFilter=kind;
        Render(true);
    }
    bool MatchesKind(EditorEntry e)
    {
        if(kindFilter==0)return true;
        if(e.Weather is {} weather)
            return kindFilter==2 ? weather.Kind=="boolean" || weather.Editor=="switch" :
                weather.Editor!="switch" && weather.Kind is "integer" or "number";
        var f=e.F;
        bool flag=f.Switch||f.Boolean||f.Menu is {Length:>0} opts && opts.All(v=>v is "yes" or "no" or "true" or "false" or "on" or "off");
        if(kindFilter==2)return flag;
        if(f.Layout||flag||f.Vector||data.Options(f).Length>0)return false;
        return f.Minimum.HasValue || f.Token==JsonTokenType.Number || Numeric(f.Original,out _) ||
            f.Simple && !f.Switch;
    }
    bool pinsOnly;
    readonly HashSet<string> folded=[];
    readonly Dictionary<string,List<Field>> groupFields=[];
    readonly Dictionary<string,Button> groupButtons=[];
    bool IsFolded(string name)=>Filter.Text.Length==0&&!pinsOnly&&folded.Contains(name);
    static readonly Dictionary<string,string> AiGroups=Catalog.ReadNames("AiGroups");
    // Order the AI categories by first appearance in the same metadata table.
    static readonly Dictionary<string,int> AiGroupOrder=AiGroups.Values.Distinct()
        .Select((name,index)=>(name,index)).ToDictionary(x=>"§"+x.name,x=>x.index);
    string GroupFor(Field f)
    {
        if(f.Layout)return "常用属性";
        if(f.Simple)return f.SimpleGroup+(f.Switch?" · 开关":" · 数值");
        if(f.Naval is {} naval)return naval.Group;
        if(f.File.Name==Nex.Core.VolcanoTuning.FileName)return VolcanoPanel.Group(f);
        string k=f.Key;
        if(f.DriveOwner!=null)return k switch
        {
            "SlideDistance" or "SlideSpeed" or "SlideBank" or "DriftSeconds"=>"悬空与平移",
            "BobHeight" or "BobPeriod"=>"空中起伏",
            _=>"飞行动力"
        };
        if(k.StartsWith("Flight.HelicopterReverse"))return "直升机掉头";
        if(k.StartsWith("Flight.Orbit")||k=="LoiterSeconds")return "盘旋与等待";
        if(k.StartsWith("Flight.Landing")||k is "Flight.ParkingTurnRate" or "Flight.HelicopterManualLandingRate")return "进近与着陆";
        if(k is "BombRunDistance" or "BombReleaseCone")return "攻击航线";
        if(k is "Flight.HelicopterArriveRadius" or "Flight.CaptureFactor" or "Flight.ApproachFactor")return "常规旋翼进近";
        if(f.Module=="AI")
        {
            int dot=k.IndexOf('.');
            return AiGroups.GetValueOrDefault(dot<0?k:k[..dot],"其他指挥参数");
        }
        if(k is "BuildTimeSeconds" or "DeploySeconds" or "Strength" or "Cost" or "Speed" or "Armor" or "Primary" or "Secondary" or "Sight" or "Power" or "TechLevel" or "Damage" or "Range" or "ROF" or "BuildTimeMultiplier" or "Prerequisite")return "常用属性";
        if(k.Contains("Rotor"))return "旋翼";
        if(k.StartsWith("Flight.")||k is "FlightAltitude" or "JetHeight")return "飞行运动";
        if(Tuning.IsMotion(f))return "向量与轨迹";
        if(k is "FootprintWidth" or "FootprintLength" or "CollisionScale")return "占地与碰撞";
        if(Tuning.IsMovement(f))return "移动与转向";
        if(k.Contains("Passenger")||k is "Size" or "SizeLimit" or "OpenTopped" or "PipScale")return "运输与载员";
        if(k.StartsWith("Weapon")||k.Contains("Turret")||Store.Link(k)!=null||k is "Burst" or "Ammo" or "MinimumRange" or "FireWindup" or "FireRecovery" or "Warhead" or "Occupier")return "武器与开火";
        if(k.Contains("Immune")||k.Contains("Armor")||k is "Crushable" or "Cloakable" or "SelfHealing" or "Explodes" or "Crusher")return "防御与生存";
        if(k.Contains("Owner")||k.Contains("Prerequisite")||k is "BuildLimit" or "Soylent" or "AllowedToStartInMultiplayer" or "TechLevel" or "RequiredHouses")return "生产与科技";
        if(k.Contains("Image")||k.Contains("Anim")||k.Contains("Voxel")||k.Contains("Cameo")||k.Contains("Sequence"))return "图像与动画";
        if(k.Contains("Sound")||k.Contains("Voice"))return "声音";
        if(k.StartsWith("Squad"))return "小队编组";
        if(k.Contains("Seconds")||k.StartsWith("Wave"))return "决策与出击";
        if(k.StartsWith("Plan.")||k.StartsWith("Weight."))return "策略权重";
        return "高级参数";
    }
    List<EditorEntry> ArrangeEntries(List<EditorEntry> entries,Page? p)
    {
        groupFields.Clear();
        if(studioPage!=p){mergeNext=false;pinsOnly=false;folded.Clear();studioPage=p;}
        if(p!=null&&!preview)
        {
            var id=PageId(p);
            library.Recent.Remove(id);library.Recent.Insert(0,id);
            if(library.Recent.Count>20)library.Recent.RemoveRange(20,library.Recent.Count-20);
        }
        bool normal=!preview&&p!=null&&!p.WeatherPage;
        if(!normal)pinsOnly=false;
        Pins.IsEnabled=Multi.IsEnabled=Batch.IsEnabled=normal;
        Pins.Foreground=pinsOnly?Gold:Grey;
        if(normal && pinsOnly)entries.RemoveAll(e=>!library.Pins.Contains(e.F.Key));
        Jump.IsEnabled=normal&&entries.Count>0;
        if(!normal)return entries;
        string Group(EditorEntry e)=>"§"+(e.Tag==p!.Code?GroupFor(e.F):rawView?e.Tag:
            (e.Tag.StartsWith("共享")?"共享 · ":"关联 · ")+SectionName(e.F));
        int Priority(IGrouping<string,EditorEntry> group)
        {
            if(group.First().Tag!=p!.Code)return 100;
            if(movement && group.Key=="§直升机掉头")return -1;
            if(p.Module=="AI")return AiGroupOrder.GetValueOrDefault(group.Key,AiGroupOrder.Count);
            return group.Key=="§高级参数"?2:group.Key=="§常用属性"&&!movement?0:1;
        }
        var groups=entries.GroupBy(Group).OrderBy(Priority);
        List<EditorEntry> result=[];
        foreach(var group in groups)
        {
            groupFields.Add(group.Key,group.Select(e=>e.F).ToList());
            result.AddRange(group.Select(e=>e with {Tag=group.Key}));
        }
        return result;
    }
    void AddGroup(string group)
    {
        var b=Tool("",()=>{
            if(!CanLeave())return;
            if(Filter.Text.Length>0||pinsOnly){Status.Text="筛选期间自动展开全部匹配分组";return;}
            var top=groupButtons[group].TranslatePoint(new Point(),Rows).Y;
            if(!folded.Add(group))folded.Remove(group);
            Render(true);ScrollGroup(group,top);
        });
        b.Background=ColorOf("Bookmark");b.Foreground=Pale;b.BorderThickness=new Thickness(0);
        b.Margin=new Thickness(6,3,6,0);b.Padding=new Thickness(10,5,6,5);
        b.HorizontalContentAlignment=HorizontalAlignment.Left;b.FontSize=13;
        groupButtons[group]=b;UpdateGroup(group,b);Fields.Children.Add(b);
    }
    void UpdateGroup(string group,Button b)
    {
        var fields=groupFields[group];int n=fields.Count(f=>f.Changed);
        var title=(IsFolded(group)?"▸   ":"▾   ")+group[1..]+"    "+fields.Count+(n>0?"   ·   已改 "+n:"");
        if(!Equals(b.Content,title))b.Content=title;
        b.Foreground=n>0?Gold:Pale;
    }
    void JumpTo(string group)
    {
        if(!CanLeave())return;
        if(folded.Remove(group))Render(true);
        ScrollGroup(group,0);
    }
    void ScrollGroup(string group,double y)
    {
        while(!groupButtons.ContainsKey(group)&&moreRows!=null)AppendRows(16);
        if(groupButtons.TryGetValue(group,out var header))
        {
            Rows.UpdateLayout();
            Rows.ScrollToVerticalOffset(Math.Max(0,header.TranslatePoint(new Point(),Fields).Y-y));
        }
    }
    void RefreshStudio()
    {
        foreach(var (group,b) in groupButtons)UpdateGroup(group,b);
        Star.IsEnabled=studioPage!=null&&!preview;
        bool fav=studioPage!=null&&library.Stars.Contains(PageId(studioPage));
        Star.ToolTip=fav?"取消收藏当前对象":"收藏当前对象";
        Star.Foreground=fav?Gold:Grey;Star.Background=fav?ThemeBrush("Selected"):Brushes.Transparent;
        UndoEdit.IsEnabled=undo.Count>0;RedoEdit.IsEnabled=redo.Count>0;
    }
    IEnumerable<string> StudioWarnings(IEnumerable<Field> changed)
    {
        foreach(var p in changed.Select(data.Index.Owner).OfType<Page>().Distinct())
        {
            bool Touched(params string[] keys)=>p.Fields.Any(f=>f.Changed&&keys.Contains(f.Key));
            if(Touched("MinimumRange","Range")&&Value(p,"Range")!=""&&Number(p,"MinimumRange")>Number(p,"Range"))
                yield return p.Display+" · 最小射程大于最大射程";
            if(Touched("WaveMin","WaveMax")&&Number(p,"WaveMax")>0&&Number(p,"WaveMin")>Number(p,"WaveMax"))
                yield return p.Display+" · 出击门槛超过队伍上限";
            if(Touched("Flight.TurnRadius","Flight.TurnRate")&&Number(p,"Flight.TurnRadius")>0&&Number(p,"Flight.TurnRate")>0)
                yield return p.Display+" · 设置转弯半径后，转速由半径和速度决定";
            if(Touched("Motion.CircleAngle","Motion.CircleRadius")&&Number(p,"Motion.CircleAngle")!=0&&Number(p,"Motion.CircleRadius")==0&&Number(p,"Motion.RadiusGrow")==0)
                yield return p.Display+" · 旋转半径和增速均为零，无法形成螺旋";
            if(Touched("FootprintWidth","FootprintLength")&&(Value(p,"FootprintWidth")=="")!=(Value(p,"FootprintLength")==""))
                yield return p.Display+" · 占地宽度和长度需要一起填写";
            if(data.Index.Shared(p) is {Length:>0} shared)yield return shared;
        }
    }
    void ClearStudio()
    {
        ClearMaterials();undo.Clear();redo.Clear();studioPage=null;compare=null;assets.Clear();
    }
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    static bool Numeric(string s,out double n)=>double.TryParse(s.TrimEnd('%'),NumberStyles.Float,Invariant,out n)&&double.IsFinite(n);
    static string FormatNumber(double n)=>n.ToString("0.######",Invariant);
    static string Value(Page p,string key)=>p.Fields.LastOrDefault(x=>x.Key==key)?.Value??"";
    static double Number(Page p,string key,double fallback=0)
    {
        var f=p.Fields.LastOrDefault(x=>x.Key==key);
        return f==null?fallback:Numeric(f.Value,out var n)||Numeric(f.DefaultText,out n)?n:fallback;
    }
}
