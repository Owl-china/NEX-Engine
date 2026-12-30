using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Nex.Tools;

internal partial class Editor
{
    static void DockAt(DockPanel panel,FrameworkElement child,Dock location)
    {
        DockPanel.SetDock(child,location);
        panel.Children.Add(child);
    }
    static ScrollViewer ScrollBody(UIElement item)=>new(){Content=item,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(0,0,3,0)};
    TextBlock DialogLabel(string title)=>new(){Text=title,FontSize=13,Foreground=Grey,Margin=new Thickness(0,0,0,6)};
    Button CommandButton(string text,Action action,bool primary=false)
    {
        var b=Tool(text,action);
        b.Height=36;b.MinWidth=88;b.Margin=new Thickness(8,0,0,0);
        if(primary)b.Style=(Style)FindResource("Primary");
        return b;
    }
    Button DialogActions(Window window,DockPanel body,string action,Action accept,bool cancel=true,UIElement? note=null)
    {
        var commands=new DockPanel{LastChildFill=note!=null,Margin=new Thickness(0,16,0,0)};
        DockAt(body,commands,Dock.Bottom);
        var done=CommandButton(action,accept,true);
        DockAt(commands,done,Dock.Right);
        if(cancel)DockAt(commands,CommandButton("取消",window.Close),Dock.Right);
        if(note!=null)commands.Children.Add(note);
        return done;
    }
    Window Dialog(string title,UIElement body,double width=470,double height=460,string icon="Tools",bool canvas=false)
    {
        var work=WorkSize();
        var chrome=new DockPanel{Background=ThemeBrush("Surface"),LastChildFill=true};
        if(!canvas)
        {
            var heading=new DockPanel{Margin=new Thickness(20,0,20,0)};
            var mark=new System.Windows.Shapes.Path{Style=(Style)FindResource("StrokeIcon"),Width=19,Height=19,
                Data=Symbol(icon),Stroke=Gold,Margin=new Thickness(0,0,11,0)};
            heading.Children.Add(mark);
            heading.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=18,Foreground=Ink,
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=title});
            DockAt(chrome,new Border{Background=Deep,BorderBrush=Line,BorderThickness=new Thickness(0,0,0,1),Child=heading,Height=57},Dock.Top);
        }
        chrome.Children.Add(new Border{Child=body,Padding=canvas?new Thickness(12):new Thickness(20,16,20,18)});
        var window=new Window{Title="NEX 调试台    /    "+title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Deep,Foreground=Ink,Width=Math.Min(width,work.Width),Height=Math.Min(height,work.Height),
            MinWidth=Math.Min(canvas?850:Math.Min(416,width),work.Width),MinHeight=Math.Min(canvas?470:Math.Min(375,height),work.Height),
            FontFamily=FontFamily,FontSize=14,Content=chrome,UseLayoutRounding=true,SnapsToDevicePixels=true,ShowInTaskbar=false};
        UseStudioCaption(window);
        if(IsLoaded)window.Owner=this;
        TextOptions.SetTextFormattingMode(window,TextFormattingMode.Display);
        // Leave operating system caption, snapping, resize and per-monitor DPI intact.
        window.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape||Keyboard.FocusedElement is ComboBox {IsDropDownOpen:true})return;
            e.Handled=true;window.Close();
        };
        return window;
    }

    bool Question(string title,string text,string? accept=null,bool warning=false)
    {
        var body=new DockPanel();
        var window=Dialog(title,body,488,Math.Clamp(250+text.Length/40*22,250,438),warning?"Warn":"Info");
        var done=DialogActions(window,body,accept??"知道了",()=>window.DialogResult=true,accept!=null);
        if(warning&&accept!=null)
        {
            done.Background=ThemeBrush("Error");done.BorderBrush=done.Background;
        }
        var message=Note(text,Ink,15);message.LineHeight=25;
        body.Children.Add(ScrollBody(message));
        return window.ShowDialog()==true;
    }

    // One model supports both the batch selector and promoting a subset from a trial.
    // Selection belongs to the data, so recycling cells and filtering never discard it.
    sealed class PickRow(Field field,string title,string detail,string value,bool selected=false):INotifyPropertyChanged
    {
        internal readonly Field Target=field;
        public string Title {get;}=title;
        public string Detail {get;}=detail;
        public string Value {get;}=value;
        internal string Searchable {get;init;}=title+" "+detail+" "+field.Section+" "+field.Key;
        bool picked=selected;
        public bool Picked
        {
            get=>picked;
            set{if(value==picked)return;picked=value;PropertyChanged?.Invoke(this,new(nameof(Picked)));}
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    ListBox Entries(string template)
    {
        var result=new ListBox{
        Background=Brushes.Transparent,Foreground=Ink,BorderThickness=new Thickness(0),Padding=new Thickness(0),
        ItemContainerStyle=(Style)FindResource("SimpleListItem"),ItemTemplate=(DataTemplate)FindResource(template),
        HorizontalContentAlignment=HorizontalAlignment.Stretch
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(result,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(result,VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(result,ScrollUnit.Pixel);
        return result;
    }
    sealed class TargetPicker
    {
        readonly ListBox list;
        readonly TextBox query;
        readonly TextBlock summary;
        readonly Button accept,mark,clear;
        PickRow[] all=[],visible=[];
        bool changing;
        internal IEnumerable<Field> Selection=>all.Where(row=>row.Picked).Select(row=>row.Target);
        internal TargetPicker(Editor editor,DockPanel pane,Window window,string action)
        {
            summary=Note("",Grey,13);summary.VerticalAlignment=VerticalAlignment.Center;
            accept=editor.DialogActions(window,pane,action,()=>window.DialogResult=true,note:summary);
            var bar=new DockPanel{Margin=new Thickness(0,4,0,10)};
            query=new TextBox{Tag="筛选名称或代号",Height=34,FontSize=13};
            void Check(bool value)
            {
                changing=true;
                foreach(var row in visible)row.Picked=value;
                changing=false;Update();
            }
            Button Command(string text,bool value)
            {
                var b=new Button{Content=text,Style=(Style)editor.FindResource("Tool"),Margin=new Thickness(5,0,0,0)};
                b.Click+=(_,_)=>Check(value);
                DockAt(bar,b,Dock.Right);return b;
            }
            clear=Command("取消勾选",false);mark=Command("全选",true);
            bar.Children.Add(query);
            DockAt(pane,bar,Dock.Top);
            list=editor.Entries("PickItem");pane.Children.Add(list);
            query.TextChanged+=(_,_)=>Filter();
        }
        internal void Set(IEnumerable<PickRow> choices)
        {
            foreach(var row in all)row.PropertyChanged-=OnChanged;
            all=choices.ToArray();
            foreach(var row in all)row.PropertyChanged+=OnChanged;
            Filter();
        }
        void OnChanged(object? sender,PropertyChangedEventArgs e){if(!changing)Update();}
        void Filter()
        {
            string q=query.Text.Trim();
            visible=q.Length==0?all:all.Where(row=>Contains(row.Searchable,q)).ToArray();
            list.ItemsSource=visible;
            mark.Content=q.Length==0?"全选":"全选匹配项";
            clear.Content=q.Length==0?"全不选":"取消匹配项";
            Update();
        }
        void Update()
        {
            int n=all.Count(row=>row.Picked),inside=visible.Count(row=>row.Picked);
            summary.Text=$"已选 {n} / {all.Length}"+(n>inside?$"  ·  含 {n-inside} 项未显示":visible.Length==0?"  ·  无匹配":"");
            mark.IsEnabled=inside<visible.Length;clear.IsEnabled=inside>0;
            accept.IsEnabled=n>0;
        }
    }

    string BeforeValue(Field f)=>Show(f,f.Original) is {Length:>0} shown?shown:"空";
    string AfterValue(Field f)=>!f.Present?"移除覆盖":Show(f,f.Value) is {Length:>0} shown?shown:"空";
    PickRow ChangedRow(Field f)=>new(f,SectionName(f)+"  /  "+Caption(f),BeforeValue(f),AfterValue(f));
    bool ConfirmChanges(IReadOnlyCollection<Field> fields,bool fromTrial)
    {
        var body=new DockPanel();
        var warnings=StudioWarnings(fields).Distinct().ToList();
        if(fromTrial)warnings.Insert(0,"写入后将断开本次测试，重新构建的遭遇战也会使用这些值。");
        double extra=warnings.Count==0?0:Math.Min(94,32+warnings.Count*24);
        var dialog=Dialog("输出到 NEX",body,708,Math.Clamp(268+fields.Count*48+extra,338,712),"Export");
        DockAt(body,Note($"将写入 {fields.Count} 项改动，原文件会自动备份。",Ink,16),Dock.Top);
        var project=Note(data.Root,Grey);project.Margin=new Thickness(0,2,0,11);
        DockAt(body,project,Dock.Top);
        if(warnings.Count!=0)
        {
            var alerts=Note(string.Join("\n",warnings),Gold);alerts.LineHeight=21;
            var scroll=ScrollBody(alerts);scroll.MaxHeight=84;scroll.Margin=new Thickness(0,0,0,10);
            DockAt(body,scroll,Dock.Top);
        }
        DialogActions(dialog,body,"确认输出",()=>dialog.DialogResult=true);
        var list=Entries("ReviewItem");
        list.ItemsSource=fields.Select(ChangedRow).ToList();
        body.Children.Add(list);
        return dialog.ShowDialog()==true;
    }
}
