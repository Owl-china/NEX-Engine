using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Nex.Tools;

// The model and weather links already use Tag. Keep glyphs separate from editor data.
public static class StudioGlyph
{
    public static readonly DependencyProperty IconProperty=DependencyProperty.RegisterAttached(
        "Icon",typeof(Geometry),typeof(StudioGlyph),new PropertyMetadata(null));
    public static Geometry? GetIcon(DependencyObject item)=>(Geometry?)item.GetValue(IconProperty);
    public static void SetIcon(DependencyObject item,Geometry? value)=>item.SetValue(IconProperty,value);
}

internal partial class Editor
{
    Brush ThemeBrush(string name)=>(Brush)FindResource(name);
    Geometry Symbol(string name)=>(Geometry)FindResource("Icon"+name);
    void SetSymbol(Button button,string? name)=>StudioGlyph.SetIcon(button,name==null?null:Symbol(name));
    static Visibility ShowIf(bool visible)=>visible?Visibility.Visible:Visibility.Collapsed;

    // All dimensions are in device-independent units except for the initial monitor rectangle.
    // A narrow window keeps the editor reachable, with the side panes taking turns.
    const double MinimumCanvasWidth=762,MinimumCanvasHeight=506;
    const double RailGap=6,MinEditor=414,MinBrowser=201,MinInspector=270;
    double workspaceWidth=1280,workspaceHeight=800,editorSpace=580;
    double? browserRequest,inspectorRequest;
    bool hideBrowser,hideInspector,preferInspector,guideFolded;
    bool WideEnough=>workspaceWidth>=Rail.Width.Value+MinBrowser+MinInspector+MinEditor+2*RailGap;
    bool BrowserOpen=>LibraryPane.Visibility==Visibility.Visible;
    bool InspectorOpen=>InspectorPane.Visibility==Visibility.Visible;

    void SetupWorkspace()
    {
        // A ContextMenu opened programmatically has no logical parent. Share one
        // dictionary so its templates also work when a different popup owns focus.
        if(Application.Current is {} app && !app.Resources.Contains("StudioMenus"))
        {
            app.Resources.MergedDictionaries.Add(Resources.MergedDictionaries[0]);
            app.Resources.Add("StudioMenus",true);
        }
        void Clear(Button command,TextBox target)
        {
            command.Click+=(_,_)=>{if(target.IsEnabled){target.Clear();target.Focus();}};
            command.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=target});
        }
        Clear(ClearSearch,Search);Clear(ClearFilter,Filter);Clear(ClearLinkFilter,LinkFilter);
        AllObjects.Click+=(_,_)=>{
            if(!CanLeave())return;
            if(preview){Review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;}
            loading=true;Search.Clear();Groups.SelectedIndex=0;loading=false;Browse();
        };
        ShowAllFields.Click+=(_,_)=>{
            if(!CanLeave())return;
            var page=Objects.SelectedItem as Page;
            loading=true;Filter.Clear();
            if(!preview)
            {
                pinsOnly=movement=false;kindFilter=0;
                if(page?.WeatherPage==true)
                {
                    WeatherScope.SelectedIndex=0;Search.Clear();loading=false;Browse(target:page);return;
                }
            }
            loading=false;Render();
        };
        Objects.SizeChanged+=(_,e)=>{
            if(!e.HeightChanged||e.NewSize.Height<=0||!BrowserOpen)return;
            // Preserve a manual scroll away from the selection when the window shrinks.
            if(e.PreviousSize.Height>0)
            {
                if(e.NewSize.Height>=e.PreviousSize.Height || Objects.ItemContainerGenerator.ContainerFromIndex(Objects.SelectedIndex) is not ListBoxItem row)return;
                var y=row.TranslatePoint(new Point(),Objects).Y;
                if(y<0||y>=e.PreviousSize.Height||y+row.ActualHeight<=e.NewSize.Height)return;
            }
            QueueReveal();
        };
        void Resize(Thumb grip,bool browser)
        {
            var resizeFrame=new PointerFrame(grip);
            // The grip itself moves with the column. Base each packet on the
            // last arranged position and apply the newest request once per frame.
            double requested=0;
            void ApplyWidth()
            {
                if(browser)browserRequest=requested;else inspectorRequest=requested;
                ArrangeWorkspace(workspaceWidth,workspaceHeight,browser);
            }
            grip.DragDelta+=(_,e)=>{
                requested=browser?Side.ActualWidth+e.HorizontalChange:CodeCol.ActualWidth-e.HorizontalChange;
                resizeFrame.Request(ApplyWidth);
            };
            grip.DragCompleted+=(_,_)=>resizeFrame.Flush();
            grip.MouseDoubleClick+=(_,e)=>{
                resizeFrame.Cancel();
                if(browser)browserRequest=null;else inspectorRequest=null;
                ArrangeWorkspace(workspaceWidth,workspaceHeight,browser);e.Handled=true;
            };
        }
        Resize(LibrarySplitter,true);Resize(InspectorSplitter,false);
        ToggleLibrary.Click+=(_,_)=>TogglePane(true);
        ToggleInspector.Click+=(_,_)=>TogglePane(false);
        FoldHelp.Click+=(_,_)=>FoldGuide(!guideFolded);
        Shortcuts.Click+=(_,_)=>ShowKeys();
        MenuPop.Opened+=(_,_)=>History.Focus();
        MenuPop.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape)return;
            MenuPop.IsOpen=false;More.Focus();e.Handled=true;
        };
        PreviewKeyDown+=(_,e)=>{
            if(AppearanceShortcut(e))return;
            if(MaterialShortcut(e)){e.Handled=true;return;}
            if(Keyboard.Modifiers==ModifierKeys.None && e.Key==Key.F1)
            {
                e.Handled=true;MenuPop.IsOpen=false;ShowKeys();return;
            }
            if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && e.Key==Key.F)
            {
                if(!materialOpen&&Filter.IsEnabled){Filter.Focus();Filter.SelectAll();}e.Handled=true;return;
            }
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            switch(e.Key)
            {
                case Key.D1: case Key.D2: case Key.D3: case Key.D4: case Key.D5:
                    var tab=new[]{Rules,Art,AI,WeatherNav,MaterialNav}[(int)e.Key-(int)Key.D1];
                    tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));break;
                case Key.B:TogglePane(true);break;
                case Key.J:TogglePane(false);break;
                case Key.D0:ResetWorkspace();break;
                default:return;
            }
            e.Handled=true;
        };
        ArrangeWorkspace(workspaceWidth,workspaceHeight);
    }
    void UpdateEmptyState(Page? page)
    {
        bool empty=current.Count==0;
        bool blank=preview?empty&&!data.Changes.Any():page==null;
        CopyCode.IsEnabled=!empty;
        ContextBar.Visibility=ShowIf(!empty);
        EmptyLibrary.Visibility=ShowIf(blank);
        EditorPane.IsEnabled=InspectorPane.IsEnabled=!blank;
        EmptyFields.Visibility=ShowIf(empty&&!blank);
        if(!empty)return;
        if(blank)
        {
            BlankMark.Data=Symbol(preview?"Changes":"Search");
            BlankTitle.Text=preview?"尚无改动":"没有匹配的对象";
            BlankHint.Text=preview?"编辑参数后，可以在这里核对原值与新值。":"试试更短的名称、对象代号，或放宽分类。";
            AllObjects.Content=preview?"返回编辑":"清除搜索与分类";
            SetSymbol(AllObjects,preview?"Back":"Reset");
            return;
        }
        bool filtered=Filter.Text.Length>0 || !preview && (kindFilter!=0||pinsOnly||movement||
            page?.WeatherPage==true && (WeatherScope.SelectedIndex>0||Search.Text.Length!=0));
        FieldHint.Text=!filtered?"此对象没有可编辑的属性":pinsOnly&&library.Pins.Count==0?
            "右键单击属性行，可将参数添加到常用。":"没有符合筛选条件的属性";
        ShowAllFields.Visibility=ShowIf(filtered);
        ShowAllFields.Content=pinsOnly?"显示全部属性":"清除属性筛选";
    }

    bool pendingReveal,centerSelection;
    void QueueReveal(bool center=false)
    {
        centerSelection|=center;
        if(pendingReveal)return;
        pendingReveal=true;
        Dispatcher.InvokeAsync(()=>{
            pendingReveal=false;
            RevealSelection();
            centerSelection=false;
        },System.Windows.Threading.DispatcherPriority.Loaded);
    }
    void RevealSelection()
    {
        var index=Objects.SelectedIndex;
        if(!BrowserOpen||index<0||Objects.Visibility!=Visibility.Visible)return;
        static ScrollViewer? FindScroll(DependencyObject root)
        {
            if(root is ScrollViewer viewer)return viewer;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                if(FindScroll(VisualTreeHelper.GetChild(root,i)) is {} found)return found;
            return null;
        }
        // Logical row offsets also work for mixed-height cards and unrealized entries.
        if(FindScroll(Objects) is not {ViewportHeight:>0} scroll)
        {
            Objects.ScrollIntoView(Objects.SelectedItem);return;
        }
        if(!centerSelection && index>=scroll.VerticalOffset && index<scroll.VerticalOffset+scroll.ViewportHeight)return;
        scroll.ScrollToVerticalOffset(Math.Max(0,index-Math.Floor(scroll.ViewportHeight*.36)));
    }
    void TogglePane(bool browser)
    {
        bool opening=!(browser?BrowserOpen:InspectorOpen);
        if(browser)hideBrowser=!opening;else hideInspector=!opening;
        preferInspector=browser?!opening:opening;
        ArrangeWorkspace(workspaceWidth,workspaceHeight);
        if(BrowserOpen)QueueReveal();
    }
    void ResetWorkspace()
    {
        browserRequest=inspectorRequest=null;
        hideBrowser=hideInspector=preferInspector=false;
        FoldGuide(false);
        ArrangeWorkspace(workspaceWidth,workspaceHeight);
        QueueReveal();
    }
    void FoldGuide(bool fold)
    {
        guideFolded=fold;
        HelpScroll.Visibility=ShowIf(!fold);
        SetSymbol(FoldHelp,fold?"Down":"Up");
        FoldHelp.ToolTip=fold?"展开用法":"收起用法";
        Guide.Padding=new Thickness(14,fold?4:8,10,fold?4:10);
    }
    void ArrangeWorkspace(double width,double height,bool? movingLibrary=null)
    {
        workspaceWidth=width;workspaceHeight=height;FitMaterialHeader();
        bool compact=width<1120,shortView=height<660;
        HeaderHeight.Height=new(shortView?50:60);DockHeight.Height=new(shortView?48:56);
        Rail.Width=new(compact?72:84);
        bool left=!hideBrowser&&(WideEnough||hideInspector||!preferInspector);
        bool right=!hideInspector&&(WideEnough||hideBrowser||preferInspector);
        double usable=width-Rail.Width.Value-(left?RailGap:0)-(right?RailGap:0);
        double budget=usable-MinEditor;
        double leftWidth=left?Math.Clamp(browserRequest??Math.Round(width*.186),MinBrowser,Math.Min(440,width*.39)):0;
        double rightWidth=right?Math.Clamp(inspectorRequest??Math.Round(width*.27),MinInspector,Math.Min(700,width*.5)):0;
        void TrimLeft(){if(left)leftWidth=Math.Max(MinBrowser,Math.Min(leftWidth,budget-rightWidth));}
        void TrimRight(){if(right)rightWidth=Math.Max(MinInspector,Math.Min(rightWidth,budget-leftWidth));}
        if(movingLibrary==true || movingLibrary==null && inspectorRequest.HasValue){TrimLeft();TrimRight();}
        else {TrimRight();TrimLeft();}
        Side.Width=new(leftWidth);CodeCol.Width=new(rightWidth);
        LibraryGap.Width=new(left?RailGap:0);InspectorGap.Width=new(right?RailGap:0);
        LibraryPane.Visibility=LibrarySplitter.Visibility=ShowIf(left);
        InspectorPane.Visibility=InspectorSplitter.Visibility=ShowIf(right);
        ToggleLibrary.Foreground=left?Ink:Grey;ToggleInspector.Foreground=right?Ink:Grey;
        ToggleLibrary.ToolTip=left?"收起对象栏   Ctrl+B":"展开对象栏   Ctrl+B";
        ToggleInspector.ToolTip=right?"收起检查栏   Ctrl+J":"展开检查栏   Ctrl+J";
        ToggleLibrary.Background=left?ThemeBrush("Raised"):Brushes.Transparent;
        ToggleInspector.Background=right?ThemeBrush("Raised"):Brushes.Transparent;
        BrandName.Visibility=ShowIf(width>=910);
        Appearance.Content=width<1030?null:"风格";
        Brand.Margin=new Thickness(0,0,width<910?9:20,0);
        SetSymbol(Mode,width<962?null:"Code");SetSymbol(Review,width<962?null:"Changes");
        SetSymbol(Output,width<880?null:"Export");
        double center=editorSpace=usable-leftWidth-rightWidth;
        FilterBox.Width=Math.Clamp(Math.Round(center*.25),132,204);
        FieldCount.Visibility=ShowIf(center>=480);
        Heading.MaxWidth=Math.Max(96,center-FilterBox.Width-168);
        Heading.FontSize=shortView?20:23;
        ObjectHeader.Margin=new Thickness(20,shortView?6:14,18,shortView?6:13);
        Guide.Margin=new Thickness(17,0,17,shortView?6:12);
        WeatherSummary.Visibility=ShowIf(!shortView);
        if(width<980)FieldCount.Visibility=Visibility.Collapsed;
        UpdateFooterLayout();
        SizeGuide();
    }

    void UpdateFooterLayout()
    {
        bool testing=trialMode||trialCancel!=null;
        TrialActions.Visibility=ShowIf(testing);
        bool twoRows=workspaceWidth<(testing?1340:976);
        SessionCol.Width=new GridLength(1,GridUnitType.Star);
        StatusCol.Width=new GridLength(twoRows?0:1,GridUnitType.Star);
        Grid.SetColumn(Status,twoRows?0:1);
        SessionBox.VerticalAlignment=twoRows?VerticalAlignment.Top:VerticalAlignment.Center;
        FooterMessages.Height=twoRows?38:34;
        Status.VerticalAlignment=twoRows?VerticalAlignment.Bottom:VerticalAlignment.Center;
        Status.TextAlignment=twoRows?TextAlignment.Left:TextAlignment.Right;
        TrialAi.Width=workspaceWidth<930?118:132;
    }

    void ShowKeys()
    {
        var list=new StackPanel();
        foreach(var (name,keys) in new[]{
            ("切换规则、图像、电脑行为、天气","Ctrl + 1 / 2 / 3 / 4"),
            ("素材操作图","Ctrl + 5"),("搜索对象或素材","Ctrl + F"),("筛选当前属性","Ctrl + Shift + F"),
            ("显示或收起对象栏","Ctrl + B"),("检查栏或操作图参数","Ctrl + J"),
            ("切换界面风格","Ctrl + ,"),("恢复默认布局","Ctrl + 0"),("返回关联对象","Alt + ←"),
            ("撤销 / 重做","Ctrl + Z / Y"),("微调数值","↑ ↓  或  Ctrl + 滚轮"),
            ("拖动数值箭头","Shift 加速 · Esc 取消"),("操作图平移与复位","中键拖动 · 双击中键"),
            ("还原输入或返回上一层","Esc"),("核对改动后输出","Ctrl + S")})
        {
            var row=new DockPanel{Margin=new Thickness(0,6,0,6)};
            var key=new Border{Background=ThemeBrush("Raised"),CornerRadius=new CornerRadius(4),Padding=new Thickness(9,1,9,1),Child=Note(keys,Blue)};
            DockPanel.SetDock(key,Dock.Right);row.Children.Add(key);row.Children.Add(Note(name,Ink,14));
            list.Children.Add(row);
        }
        list.Children.Add(Note(materialOpen?"操作图中按 Ctrl + B 选素材，按 Ctrl + J 展开或收起右侧参数。":"拖动分隔线可调节栏宽，双击恢复默认宽度。",Grey));
        var body=new DockPanel();
        var dialog=Dialog("快捷键与布局",body,485,710,"Keyboard");
        var reset=Tool("恢复默认布局",()=>{ResetWorkspace();dialog.Close();});
        DockPanel.SetDock(reset,Dock.Bottom);body.Children.Add(reset);
        body.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.ShowDialog();
    }
}
