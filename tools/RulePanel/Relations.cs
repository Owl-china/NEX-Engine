using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace Nex.Tools;

internal partial class Editor
{
    bool showLinks;
    readonly Stack<Page> path=new();
    void SetUpLinks()
    {
        LinkTab.Click+=(_,_)=>{if(CanLeave()){if(module==WeatherBook.Module)showWeatherInfo=!showWeatherInfo;else {showLinks=true;toolTab="";}DrawLinks();}};
        LinkFilter.TextChanged+=(_,_)=>{if(!loading && showLinks)DrawLinks();};
        GoBack.Click+=(_,_)=>Back();
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.Modifiers==ModifierKeys.Alt && e.SystemKey==Key.Left && (showLinks || module==WeatherBook.Module) && !preview)
            {Back();e.Handled=true;}
        };
    }
    void Back()
    {
        if(CanLeave() && path.TryPop(out var target))Navigate(target,false);
    }
    void Navigate(Page target,bool remember=true)
    {
        if(!CanLeave())return;
        if(remember && Objects.SelectedItem is Page p)path.Push(p);
        Switch(target.Module,target);
    }
    static string RelationName(string key)
    {
        var parts=key.Split('.');
        string basic=Labels.GetValueOrDefault(key)??parts[0] switch
        {
            "SquadCore"=>"核心成员","SquadSupport"=>"支援成员","Weight"=>"生产权重","Cap"=>"数量上限",
            "Target"=>"目标价值","Need"=>"需求条件","Plan"=>"战术权重","SquadSize"=>"编制人数",_=>Catalog.FieldNames.GetValueOrDefault(key)??key
        };
        if(key.StartsWith("Prerequisite · "))return "前置选项 · "+key.Split(' ')[^1];
        if(parts.Length<2)return basic;
        return basic+" · "+(parts[1] switch{"Assault"=>"正面强攻","Raid"=>"突袭","Flank"=>"侧翼","Siege"=>"攻城",
            "Hunter"=>"猎杀","Decoy"=>"诱敌","AntiAir"=>"防空","Cutoff"=>"截击",_=>parts[1]});
    }
    void DrawLinks(){BuildLinks();DrawInspector();}
    void BuildLinks()
    {
        var p=Objects.SelectedItem as Page;
        LinkTools.Visibility=Visibility.Visible;
        if(module==WeatherBook.Module && !preview){DrawWeatherInfo(p);return;}
        LinkTab.ToolTip="查看使用者、武器、科技、图像和编组";
        bool open=showLinks && !preview && p!=null;
        Links.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        CodeScroll.Visibility=open?Visibility.Collapsed:Visibility.Visible;
        PaneTitle.Text=open?"对象关联":rawView?"配置原文":"配置预览";
        LinkTab.IsEnabled=p!=null && !preview;
        LinkTab.Foreground=open?Gold:Ink;
        CopyCode.ToolTip="复制当前字段的配置原文";
        GoBack.IsEnabled=path.Count>0;
        var graph=data.Index;
        int count=p==null||preview?0:graph.In(p).Select(e=>e.From).Distinct().Count()+graph.Out(p).Select(e=>e.To).Distinct().Count();
        var weight=!preview?WeightForRules(p):null;
        if(weight!=null)count++;
        LinkTab.Content=open?"预览":$"关联 {count}";
        PreviewTitle.Text=open?p!.Display+"   ·   "+GroupName(p.Group):$"{(preview?"改动":ModuleName(module))}     /     {current.Count} 项";
        Nodes.Children.Clear();
        if(!open)return;
        LinkScroll.ScrollToTop();
        string query=LinkFilter.Text.Trim();
        if(weight!=null && (Contains("天气 抗风重量",query)||Book.Match(weight,query)))DrawWeightLink(weight);
        void Section(string title,IEnumerable<IGrouping<Page,Edge>> groups,Brush color)
        {
            var rows=groups.Where(g=>Contains(g.Key.Detail,query)||g.Any(e=>Contains(e.Key,query)||Contains(RelationName(e.Key),query))).ToList();
            if(rows.Count==0)return;
            Nodes.Children.Add(new TextBlock{Text=title+"    "+rows.Count,Foreground=color,Margin=new Thickness(3,8,0,8),FontWeight=FontWeights.SemiBold});
            foreach(var row in rows)
            {
                Page target=row.Key;
                var labels=row.Select(e=>Tuning.Titles.GetValueOrDefault(e.Key)??(e.Via!=null?Caption(e.Via):RelationName(e.Key))).Distinct().ToArray();
                var block=new StackPanel();
                block.Children.Add(new TextBlock{Text=target.Display,FontSize=14,Foreground=Ink,TextWrapping=TextWrapping.Wrap});
                block.Children.Add(new TextBlock{Text=ModuleName(target.Module)+"  /  "+GroupName(target.Group)+(rawView?"  /  "+target.Code:""),FontSize=12,Foreground=Grey,Margin=new Thickness(0,3,0,1),TextWrapping=TextWrapping.Wrap});
                block.Children.Add(new TextBlock{Text=labels[0]+(labels.Length>1?"  +"+(labels.Length-1):""),Foreground=color,FontSize=12,TextWrapping=TextWrapping.Wrap});
                var button=new Button{HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=block,Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,0,0,5),
                    ToolTip=target.Detail+"\n"+string.Join("\n",row.Select(e=>e.Key).Distinct())};
                button.Click+=(_,_)=>Navigate(target);
                Nodes.Children.Add(button);
            }
        }
        Section("被谁使用",graph.In(p!).Where(e=>e.From.Group!="坠毁与死亡").GroupBy(e=>e.From),Gold);
        Section("使用了什么",graph.Out(p!).GroupBy(e=>e.To).OrderBy(g=>g.Key.Module==module?0:1),Pale);
        Section("关联判定",graph.In(p!).Where(e=>e.From.Group=="坠毁与死亡").GroupBy(e=>e.From),Blue);
        if(Nodes.Children.Count==0)Nodes.Children.Add(new TextBlock{Text=query.Length>0?"没有匹配的关联":"未找到可跳转的关联",Foreground=Grey,Margin=new Thickness(6,12,0,0)});
    }

    static string ComposeMembers(string currentValue,string code,bool included)
    {
        var ids=currentValue.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).ToList();
        if(!included)ids.RemoveAll(x=>Store.Eq.Equals(x,code));
        else if(!ids.Contains(code,Store.Eq))ids.Add(code);
        if(ids.Count==0)throw new ArgumentException("请至少选择一个成员。");
        return string.Join(",",ids);
    }
    void EditRoster(Field f,TextBox box)
    {
        var list=new ContextMenu{Background=Deep,BorderBrush=Line,Foreground=Ink,PlacementTarget=box,
            Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,MaxHeight=360};
        foreach(var item in data.Index.Members(f))
        {
            bool active=f.Value.Split(',',StringSplitOptions.TrimEntries).Contains(item.Code,Store.Eq);
            var toggle=new MenuItem{Header=rawView?item.Label:item.Label.Split("  ·  ")[0],IsCheckable=true,IsChecked=active,StaysOpenOnClick=true,Foreground=Ink,Background=Deep};
            toggle.Click+=(_,_)=>{
                try{box.Text=ComposeMembers(box.Text,item.Code,toggle.IsChecked);}
                catch(ArgumentException ex){toggle.IsChecked=true;Tip.Text=ex.Message;}
            };
            list.Items.Add(toggle);
        }
        list.Closed+=(_,_)=>{if(showLinks)DrawLinks();};
        list.IsOpen=true;
    }
}
