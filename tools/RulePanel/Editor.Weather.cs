using Microsoft.Win32;
using Nex.Tools.Weather;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Nex.Tools;

internal partial class Editor
{
    sealed record EditorEntry(Field F,string Tag,WeatherField? Weather=null);
    readonly Dictionary<string,WeatherInput> weatherInputs=new(StringComparer.Ordinal);
    readonly HashSet<string> weatherInvalid=new(StringComparer.Ordinal);
    Page? scopePage;
    bool showWeatherInfo;
    WeatherBook Book=>data.Weather??throw new InvalidDataException(data.WeatherError);
    void WeatherProblem()=>MessageBox.Show(this,"无法加载天气参数。\n"+data.WeatherError+"\n检查目录与工程规则后，使用「重新载入」。",
        "NEX 调试台 · 天气",MessageBoxButton.OK,MessageBoxImage.Warning);
    void SetUpWeather()
    {
        WeatherNav.Click+=(_,_)=>{
            if(data.Weather==null){WeatherProblem();return;}
            Switch(WeatherBook.Module);
        };
        WeatherBack.Click+=(_,_)=>Back();
        WeatherUndoButton.Click+=(_,_)=>RunAction(()=>{
            WeatherEdit("撤销导入",Book.UndoPreset);
            loading=true;Filter.Clear();loading=false;
            Render();
            Status.Text="已撤销本次天气导入，之前的改动已保留";
        });
        WeatherImport.Click+=(_,_)=>RunAction(LoadWeatherValues);
        WeatherExport.Click+=(_,_)=>RunAction(SaveWeatherValues);
        WeatherScope.SelectionChanged+=(_,_)=>{
            if(loading || module!=WeatherBook.Module || !CanLeave())return;
            loading=true;Filter.Clear();loading=false;
            Render();
        };
        WeatherNav.ToolTip=data.WeatherError??"天气、抗风重量与环境联动";
    }

    void RevealSelection()
    {
        if(Objects.SelectedItem==null)return;
        Objects.ScrollIntoView(Objects.SelectedItem);
        if(module!=WeatherBook.Module)
        {
            if(FindScroll(Objects) is {ViewportHeight:>0} list)
            {
                double index=Objects.SelectedIndex;
                if(index<list.VerticalOffset||index>=list.VerticalOffset+list.ViewportHeight)
                    list.ScrollToVerticalOffset(Math.Max(0,index-3));
            }
            return;
        }
        static ScrollViewer? FindScroll(DependencyObject root)
        {
            if(root is ScrollViewer viewer)return viewer;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                if(FindScroll(VisualTreeHelper.GetChild(root,i)) is {} found)return found;
            return null;
        }
        // Keep the initial tornado selection and cross-module jumps visible in the virtualized list.
        if(FindScroll(Objects) is not {ViewportHeight:>0,ExtentHeight:>0} scroll)return;
        double unit=scroll.ExtentHeight/Objects.Items.Count,top=unit*Objects.SelectedIndex;
        if(top<scroll.VerticalOffset || top+unit>scroll.VerticalOffset+scroll.ViewportHeight)
            scroll.ScrollToVerticalOffset(Math.Max(0,top-.4*scroll.ViewportHeight));
    }

    void FitNavigation(double width)
    {
        bool small=width<1120;
        UndoEdit.Visibility=RedoEdit.Visibility=width<1030?Visibility.Collapsed:Visibility.Visible;
        Multi.Visibility=width<1040?Visibility.Collapsed:Visibility.Visible;
        Pins.Visibility=width<990?Visibility.Collapsed:Visibility.Visible;
        Rules.Content=small?"规则":"⚙  规则";Art.Content=small?"图像":"▧  图像";
        Brand.Margin=new Thickness(0,0,small?12:28,0);
        foreach(var b in new[]{Rules,Art,AI,WeatherNav})b.Margin=new Thickness(0,2,small?12:17,0);
        WeatherNav.Content=small?"天气":"☁  天气";
        AI.Content=width<1000?"行为":small?"电脑行为":"◎  电脑行为";
    }
    Page[] BrowseWeather(string q)
    {
        if(data.Weather==null)return [];
        var pages=Book.Pages.Where(p=>Groups.SelectedIndex<=0 || p.Group==Groups.SelectedItem?.ToString());
        if(q=="")return pages.ToArray();
        int Score(Page p)
        {
            if(Store.Eq.Equals(p.Code,q)||Store.Eq.Equals(p.Display,q))return 0;
            if(Contains(p.Title,q))return 1;
            var rows=Book.For(p);
            if(p.Group==WeatherBook.Weights && rows.Any(d=>Book.Match(d,q)))return 2;
            if(p.Group==WeatherBook.ByType && rows.Any(d=>Book.IsDirect(p.Code,d)&&Book.Match(d,q)))return 3;
            return rows.Any(d=>Book.Match(d,q))?4:5;
        }
        return pages.Select(p=>(Page:p,Rank:Score(p))).Where(x=>x.Rank<5).OrderBy(x=>x.Rank).Select(x=>x.Page).ToArray();
    }
    
    static string ScriptKey(Field f)=>f.Present?f.Key:(f.Changed?"; 移除覆盖  ":"; 继承  ")+f.Key;
    string WeatherScopeName=>WeatherScope.SelectedItem is Choice choice?choice.Code:WeatherBook.All;
    string? searchHint;
    void UpdateWeatherUndo()=>WeatherUndoBar.Visibility=(module==WeatherBook.Module || preview) &&
        data.Weather?.CanUndoPreset==true?Visibility.Visible:Visibility.Collapsed;
    void SetWeatherPage(Page? page)
    {
        UpdateWeatherUndo();
        WeatherBack.Visibility=path.Count>0?Visibility.Visible:Visibility.Collapsed;
        bool show=!preview && page?.WeatherPage==true;
        WeatherBar.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(!show)return;
        if(page!=scopePage)
        {
            string old=scopePage?.Code==page!.Code?WeatherScopeName:"";
            scopePage=page;
            var all=Book.For(page).ToList();
            List<Choice> scopes=[];
            if(page.Group==WeatherBook.ByType)
            {
                int n=all.Count(d=>Book.IsDirect(page.Code,d));
                scopes.Add(new(WeatherBook.Direct,$"本天气与镜头    {n}"));
            }
            scopes.Add(new(WeatherBook.All,$"全部相关参数    {all.Count}"));
            foreach(var g in all.GroupBy(WeatherBook.Group))
                scopes.Add(new(g.Key,g.Key+"    "+g.Count()));
            WeatherScope.ItemsSource=scopes;
            WeatherScope.SelectedIndex=Math.Max(0,scopes.FindIndex(c=>c.Code==old));
        }
    }
    int weatherVisibleCount;
    void RefreshWeatherSummary()
    {
        if(module!=WeatherBook.Module || scopePage is not {} page || preview)return;
        var all=Book.For(page).ToList();
        int enabled=all.Count(f=>f.Writable);
        string caption=$"{enabled} 项可调";
        if(Book.Profiles.TryGetValue(page.Code,out var p))
        {
            string sec="Weather."+page.Code+"/";
            if(Book.HasSchedule)
            {
                var plan=Book.DraftSchedule();
                var row=plan[Enum.Parse<Nex.Core.WeatherType>(page.Code)];
                string sites=string.Join("、",Book.Current[sec+"Theaters"].Value.EnumerateArray().Select(x=>x.GetString()!)
                    .Where(site=>plan.Weight(row.Type,Nex.Core.WeatherClimates.From(site),true,true)>0)
                    .Select(code=>Book.Option("theaters",code)));
                string state=!row.Enabled?"已停用":!plan.Settings.Enabled?"自动排程已关闭":
                    sites.Length==0?"仅手动":sites;
                caption=state+"    ·    "+Book.WindowLabel(row)+$"    ·    {row.MinSeconds}–{row.MaxSeconds} 秒";
                if(row.Warn && plan.Settings.WarningSeconds>0)caption+=$"    ·    提前 {plan.Settings.WarningSeconds} 秒预警";
            }
            else if(Book.Definitions.ContainsKey(sec+"Enabled"))
            {
                string V(string key)=>Book.Current[sec+key].Value.ToString();
                string sites=string.Join("、",Book.Current[sec+"Theaters"].Value.EnumerateArray().Select(x=>Book.Option("theaters",x.GetString()!)));
                string state=Book.Current[sec+"Enabled"].Value.GetBoolean()?
                    (sites.Length==0||V("Weight")=="0"?"仅手动":sites):"已停用";
                caption=state+"    ·    "+V("MinSeconds")+"–"+V("MaxSeconds")+" 秒    ·    "+
                    (Book.Current[sec+"Warn"].Value.GetBoolean()?"提前预警":"无预警")+"    ·    "+Book.Option("surface",p.GetProperty("surface").GetString()!);
            }
            else if(page.Code=="Clear")caption="晴朗间隔    ·    云影从中档启用    ·    穿云光从高档启用";
            else caption="自动 "+p.GetProperty("minSeconds")+"–"+p.GetProperty("maxSeconds")+" 秒    ·    强度 "+
                p.GetProperty("minIntensity")+"–"+p.GetProperty("maxIntensity")+"    ·    请更新天气目录以编辑排程";
        }
        else if(page.Code=="Schedule")caption="自动排程与地形    ·    「资料」可试算每种天气的出现概率";
        else caption+="    ·    "+page.Group+"    ·    "+(page.Group==WeatherBook.Weights?"右键恢复默认可沿用单位自身重量":"打开右侧资料查看说明");
        string term=Filter.Text.Trim().Length>0?Filter.Text.Trim():searchHint??"";
        if(term.Length>0)caption="「"+term+"」    "+weatherVisibleCount+" 项    ·    "+caption;
        WeatherSummary.Text=caption;
        WeatherSummary.ToolTip=caption;
        refreshChance?.Invoke();
    }
    List<EditorEntry> EditorRows(Page? page,string q)
    {
        SetWeatherPage(page);
        var view=new List<EditorEntry>();
        if(!preview && page?.WeatherPage==true)
        {
            string scope=WeatherScopeName;
            string term=Search.Text.Trim();
            searchHint=null;
            if(q.Length==0 && term!="" && !Contains(page.Title,term) && Book.For(page).Any(d=>Book.Match(d,term)))
                searchHint=term;
            string query=q.Length>0?q:searchHint??"";
            foreach(var d in Book.For(page))
            {
                if(scope==WeatherBook.Direct && query=="" && !Book.IsDirect(page.Code,d))continue;
                if(scope!=WeatherBook.All && scope!=WeatherBook.Direct && scope!=WeatherBook.Group(d))continue;
                if(!Book.Match(d,query))continue;
                view.Add(new(Book.SourceOf(d.Id),Book.Category(d,page,false),d));
            }
            return view;
        }
        var source=preview?data.Changes.Select(f=>(F:f,Tag:(data.Index.Owner(f)?.Display??f.Section)+"   /   "+f.Section)):
            page==null?[]:Attributes(page);
        foreach(var (field,tag) in source)
        {
            if(field.Weather is {} line)
            {
                var modified=line.Parts.Where(d=>!WeatherBook.Same(d,Book.Initial[d.Id].Value,Book.Current[d.Id].Value)).ToList();
                foreach(var d in line.Parts)
                {
                    if(preview && modified.Count>0 && !modified.Contains(d))continue;
                    if(q.Length>0 && !Book.Match(d,q) && !Contains(tag,q))continue;
                    view.Add(new(field,preview && !rawView?WeatherBook.Group(d):Book.Category(d,page,preview),d));
                }
            }
            else if(q.Length==0||Match(field,q)||Contains(data.Index.Explain(field),q))
                view.Add(new(field,tag));
        }
        return view;
    }

    void LoadWeatherValues()
    {
        var pick=new OpenFileDialog{Title="选择天气预设或部分改动",Filter="天气预设 (*.json)|*.json",CheckFileExists=true};
        if(pick.ShowDialog(this)!=true)return;
        ApplyWeatherPreset(File.ReadAllText(pick.FileName));
    }
    int ApplyWeatherPreset(string json)
    {
        int n=0;WeatherEdit("天气预设",()=>n=Book.ImportForReview(json));
        if(n==0){Status.Text="预设与当前天气参数一致";return 0;}
        loading=true;preview=true;Filter.Clear();loading=false;
        Render();
        Status.Text=$"已读取 {n} 项天气改动    ·    尚未写入工程";
        return n;
    }
    void SaveWeatherValues()
    {
        var pick=new SaveFileDialog{Title="导出天气预设",Filter="天气预设 (*.json)|*.json",AddExtension=true,
            DefaultExt=".json",FileName="NEX-天气-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json",OverwritePrompt=true};
        if(pick.ShowDialog(this)!=true)return;
        ExportWeatherPreset(pick.FileName);
    }
    void ExportWeatherPreset(string path)
    {
        string target=Path.GetFullPath(path);
        if(!target.EndsWith(".json",StringComparison.OrdinalIgnoreCase) ||
            Store.Eq.Equals(target,Book.CatalogPath) || data.Files.Any(file=>Store.Eq.Equals(target,file.PathName)) ||
            Store.Eq.Equals(target,Path.Combine(Path.GetDirectoryName(Book.CatalogPath)!,"weather-values.schema.json")))
            throw new IOException("请另选 JSON 文件，不能覆盖天气目录、校验规则或游戏数据源。");
        File.WriteAllText(target,Book.Export(),new UTF8Encoding(false));
        Status.Text="已导出天气预设    ·    "+Path.GetFileName(target);
    }
}
