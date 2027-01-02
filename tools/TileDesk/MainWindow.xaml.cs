using System.Windows.Controls;
using System.ComponentModel;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Reflection;

namespace TileDesk;

public partial class MainWindow:Window
{
    static string MetaPath(string key)=>Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().Single(a=>a.Key==key).Value!;
    internal static readonly string ToolRoot=MetaPath("ToolRoot");
    internal static readonly string OriginalFile=Path.Combine(ToolRoot,"Maps","SK003.map");
    static readonly string HdmMaps=Path.GetFullPath(Environment.GetEnvironmentVariable("NEX_HDM_MAPS")??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Codex","NEX-References","handama","FA2sp-HDM-6db8e951","Supplementary","Maps"));
    static string GameAssets=>Path.Combine(MetaPath("NexRoot"),"assets","YR");
    readonly Ra2AssetLibrary assets;
    readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(2.7)};
    TileBoard board=null!;
    TileLibrary art=>board.Art;
    string file="",group="常用";
    byte[] lastRead=[];
    bool ready,draft;
    readonly Dictionary<string,Button> tabs=new();
    readonly Dictionary<int,Button> cards=new();
    HashSet<int> used=[];
    static SolidColorBrush Ink(string hex)=>new((Color)ColorConverter.ConvertFromString("#"+hex));
    static void Mark(Button b,bool active,bool card=false){
        b.Background=Ink(active?"17443F":card?"202C39":"151D27");
        b.Foreground=Ink(active?"69F0D5":"CBD7E2");
        b.BorderBrush=active?Ink("42BEAE"):Brushes.Transparent;
    }
    public MainWindow(){
        InitializeComponent();
        assets=Ra2AssetLibrary.Open(GameAssets);
        toastTimer.Tick+=(_,_)=>{toastTimer.Stop();Toast.Visibility=Visibility.Collapsed;};
        View.Warning=Say; View.Moved=Locate; View.Edited=Refresh;
        View.Hovered=Info; View.Sample=Sample;
        BrushBtn.Click+=(_,_)=>Mode(Tool.Paint);RestoreBtn.Click+=(_,_)=>Mode(Tool.Erase);
        PickBtn.Click+=(_,_)=>Mode(Tool.Pick);PanBtn.Click+=(_,_)=>Mode(Tool.Pan);
        NewFile.Click+=(_,_)=>NewMap();
        Variants.Click+=(_,_)=>ShowVariants();
        ChosenImage.MouseDown+=(_,e)=>{
            var t=View.Stamp!;
            if(t.Parts.Length<=1)return;
            int slot=(Array.IndexOf(t.Parts,View.Sub)+(e.ChangedButton==MouseButton.Right?-1:1)+t.Parts.Length)%t.Parts.Length;
            SelectStamp(t,t.Parts[slot],true);
        };
        GridBtn.Click+=(_,_)=>ToggleGrid();
        Undo.Click+=(_,_)=>History(false);Redo.Click+=(_,_)=>History(true);
        One.Click+=(_,_)=>SizeBrush(0);Three.Click+=(_,_)=>SizeBrush(1);
        Five.Click+=(_,_)=>SizeBrush(2);Whole.Click+=(_,_)=>SizeBrush(-1);
        Search.TextChanged+=(_,_)=>{if(ready)Gallery();};
        Scale.Click+=(_,_)=>View.ScaleAt(1);
        More.Click+=(_,_)=>View.ScaleAt(View.Zoom*1.25);Less.Click+=(_,_)=>View.ScaleAt(View.Zoom*.8);
        Fit.Click+=(_,_)=>View.Fit();
        Radar.MouseLeftButtonDown+=(_,e)=>{Radar.CaptureMouse();Navigate(e.GetPosition(Radar));};
        Radar.MouseMove+=(_,e)=>{if(Radar.IsMouseCaptured)Navigate(e.GetPosition(Radar));};
        Radar.MouseLeftButtonUp+=(_,_)=>Radar.ReleaseMouseCapture();
        Radar.SizeChanged+=(_,_)=>Locate();
        SendHdm.ToolTip="导出独立 .map 副本到 "+HdmMaps;
        SendHdm.IsEnabled=Directory.Exists(HdmMaps);
        SendHdm.Click+=(_,_)=>{
            View.Finish();
            try{
                var path=ExportHdm(HdmMaps);
                Say("已导出到 HDM / Maps    "+Path.GetFileName(path));
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"导出失败");}
        };
        Save.Click+=(_,_)=>SaveMap(false);SaveAs.Click+=(_,_)=>SaveMap(true);
        OpenFile.Click+=(_,_)=>Open(null);
        Original.Click+=(_,_)=>Open(OriginalFile);
        PreviewKeyDown+=Shortcut;
        Drop+=(_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] paths&&paths.Length==1)Open(paths[0]);};
        Closing+=ConfirmClose;
        Closed+=(_,_)=>{toastTimer.Stop();assets.Dispose();};
        RenderOptions.SetBitmapScalingMode(View,BitmapScalingMode.Linear);
        RenderOptions.SetBitmapScalingMode(Overview,BitmapScalingMode.HighQuality);
    }
    static bool IsOriginal(string path)=>StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(path),OriginalFile)
        || StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(path),Path.Combine(HdmMaps,"SK003.map"));
    internal void LoadMap(string path)
    {
        string full=Path.GetFullPath(path);
        if(Path.GetExtension(full).ToLowerInvariant() is not (".map" or ".yrm" or ".mpr")||new FileInfo(full).Length>24*1024*1024)
            throw new InvalidDataException("请选择 24 MB 以内的 .map、.yrm 或 .mpr 地图。");
        var bytes=File.ReadAllBytes(full);
        LoadDocument(new MapDocument(bytes),full,bytes);
    }
    void LoadDocument(MapDocument doc,string full,byte[]? bytes)
    {
        var lib=ready&&art.Theater==doc.Map.Theater?art:new TileLibrary(assets,doc.Map.Theater);
        var next=new TileBoard(doc,lib);
        if(lib.Items.Count==0)throw new InvalidDataException("剧场没有可用的地形块。");
        View.Finish();ready=false;
        board=next;lastRead=bytes??[];file=full;draft=bytes==null;
        CatalogTitle.Text=$"NEX  ·  {lib.Spec.Title}地形";

        Search.Clear();group="常用";
        Groups.Children.Clear();tabs.Clear();cards.Clear();
        foreach(var name in new[]{"常用","图内","地表","海岸","水域","坡崖","道路","过渡","其他","框架","全部"}){
            if(name is not ("常用" or "图内" or "全部")&&!lib.Items.Values.Any(t=>t.Group==name))continue;
            var b=new Button{Content=name,FontSize=12,Padding=new Thickness(5,2,5,2),Width=43,MinHeight=25,Margin=new Thickness(0,1,3,2)};
            b.Click+=(_,_)=>{group=name;Search.Clear();Gallery();};
            tabs.Add(name,b);Groups.Children.Add(b);
        }
        View.Attach(next);
        ready=true;
        var first=lib.Items.GetValueOrDefault(0)??lib.Items.Values.First();
        SelectStamp(first,first.Parts[0]);
        Gallery();Refresh();
        Mark(GridBtn,View.ShowGrid);
        if(next.Missing.Count>0)Say($"{next.Missing.Count} 格缺少图像，以紫色标出，保留原编号");
    }
    void NewMap(){
        var chooser=new NewTerrain(this,assets,art.Spec);
        if(chooser.ShowDialog()!=true || !Leave())return;
        try{NewDraft(chooser.Selected,chooser.Columns,chooser.Rows);}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"新建失败");}
    }
    void NewDraft(TheaterSpec spec,int width,int height){
        var doc=MapDocument.Blank(spec.Id,width,height);
        string path=Path.Combine(ToolRoot,"Maps",$"NEX-{spec.Extension}-{width}x{height}.map");
        LoadDocument(doc,path,null);
        View.Fit();
    }
    void ShowVariants(){
        var stamp=View.Stamp!;
        var panel=new WrapPanel{Margin=new Thickness(12)};
        for(int i=0;i<stamp.Variants;i++){
            var stack=new StackPanel{Margin=new Thickness(5),Background=Ink("22313F"),Width=110};
            stack.Children.Add(new Image{Source=art.Preview(stamp,i),Height=70,Margin=new Thickness(5)});
            stack.Children.Add(new TextBlock{Text=stamp.Code+(i==0?"":((char)('a'+i-1)).ToString()),HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,7)});
            panel.Children.Add(stack);
        }
        var win=new Window{Owner=this,Title=$"{art.Spec.Title}   /   {stamp.Name}  #{stamp.Id}     ·     变体由引擎统一选取",
            Background=Background,Foreground=Foreground,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=540,Height=Math.Min(600,92+118*Math.Ceiling(stamp.Variants/4d)),
            Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)win.Close();};
        win.ShowDialog();
    }
    void Say(string message){
        ToastText.Text=message;Toast.Visibility=Visibility.Visible;
        toastTimer.Stop();toastTimer.Start();
    }
    void Info(int i){
        if(i<0 ||!ready){Hover.Text="地形图层    ·    等距视图";return;}
        var c=board.Cells[i];
        Hover.Text=$"X {c.X}    Y {c.Y}    高度 {c.Level}    #{c.TileIndex}  /  {c.SubTileIndex}   "+(art.Items.GetValueOrDefault(c.TileIndex)?.Name??"缺图");
    }
    void Locate(){
        if(!ready)return;
        Scale.Content=View.Zoom.ToString("0%");
        var b=board.Bounds;var v=Rect.Intersect(View.Region,b);
        if(v.IsEmpty)return;
        double sx=Radar.ActualWidth/b.Width,sy=Radar.ActualHeight/b.Height;
        Canvas.SetLeft(Viewport,(v.X-b.X)*sx);Canvas.SetTop(Viewport,(v.Y-b.Y)*sy);
        Viewport.Width=v.Width*sx;Viewport.Height=v.Height*sy;
    }
    void Navigate(Point p){
        if(!ready)return;
        var box=board.Bounds;
        View.SetCamera(new(box.X+box.Width*p.X/Radar.ActualWidth,box.Y+box.Height*p.Y/Radar.ActualHeight));
    }
    void Refresh(){
        View.InvalidateVisual();Locate();
        var d=board.Document.Map;
        string label=draft?"新地图":IsOriginal(file)?"SK003    零点阵地":Path.GetFileName(file);
        MapName.Text=label+(draft||board.Changed!=0?"   •":"");
        Title="NEX 地形编辑器   /   "+MapName.Text;
        Meta.Text=$"{d.Width} × {d.Height}   /   "+art.Spec.Title;
        Status.Text=(board.Changed>0?$"{board.Changed:N0} 格未保存":draft?"未保存的草稿":IsOriginal(file)?"原图保护":"已保存")+$"     ·     {board.Cells.Length:N0} 格";
        Save.Content=IsOriginal(file)?"保存副本":"保存";
        Undo.IsEnabled=board.CanUndo;Redo.IsEnabled=board.CanRedo;
        board.Flush();
        if(group=="图内"&&Search.Text.Length==0&&!used.SetEquals(board.Cells.Select(c=>c.TileIndex)))Gallery();
        Overview.Source=board.Image;
    }
    void History(bool redo){View.Finish();board.History(redo);Refresh();}
    void ToggleGrid(){View.ShowGrid=!View.ShowGrid;Mark(GridBtn,View.ShowGrid);View.InvalidateVisual();}
    void Mode(Tool tool){
        View.Finish();View.Tool=tool;View.Cursor=tool==Tool.Pan?Cursors.Hand:Cursors.Cross;
        Mark(PickBtn,tool==Tool.Pick);Mark(BrushBtn,tool==Tool.Paint);
        Mark(RestoreBtn,tool==Tool.Erase);Mark(PanBtn,tool==Tool.Pan);
        Help.Text=tool switch{
            Tool.Pick=>"单击取样并切换到画笔    右键随时取样",
            Tool.Erase=>"左键还原为打开时的地形    Ctrl + Z 撤销",
            Tool.Pan=>"拖动画布    滚轮缩放    F 查看全图",
            _ when View.Whole=>"单击放置完整模板    右键取样    中键平移",
            _=>"左键绘制    右键取样    中键平移    滚轮缩放"
        };
        View.InvalidateVisual();
    }
    void SizeBrush(int radius){
        View.Whole=radius<0;View.Radius=Math.Max(0,radius);
        Mark(One,radius==0);Mark(Three,radius==1);Mark(Five,radius==2);Mark(Whole,radius<0);
        Mode(View.Tool==Tool.Erase && radius>=0?Tool.Erase:Tool.Paint);
    }
    void SelectStamp(Stamp stamp,int sub,bool sample=false){
        if(View.Stamp!=null&&cards.TryGetValue(View.Stamp.Id,out var old))Mark(old,false,true);
        View.Stamp=stamp;View.Sub=sub;
        ChosenImage.Source=art.Preview(stamp);
        Chosen.Text=$"{stamp.Name}   #{stamp.Id}";
        Shape.Text=$"{stamp.Tmp.Width}×{stamp.Tmp.Height} 模板    ·    子块 {sub}"+(stamp.Parts.Length>1?"   ⇄":"");
        Variants.Visibility=stamp.Variants>1?Visibility.Visible:Visibility.Collapsed;
        Variants.Content=stamp.Variants+" 变体";
        Whole.IsEnabled=stamp.Parts.Length>1;
        Mode(Tool.Paint);
        SizeBrush(!sample&&Whole.IsEnabled?-1:sample?0:View.Radius);
        if(cards.TryGetValue(stamp.Id,out var current))Mark(current,true,true);
    }
    void Sample(int i){
        var c=board.Cells[i];
        if(!art.Items.TryGetValue(c.TileIndex,out var st)||!st.Fits(c.SubTileIndex)){Say("该格缺少素材，无法取样");return;}
        SelectStamp(st,c.SubTileIndex,true);
        if(!cards.ContainsKey(st.Id)){group=st.Group;Search.Clear();Gallery();}
        cards[st.Id].BringIntoView();
    }
    void Gallery(){
        var query=Search.Text.Trim();bool search=query.Length!=0;
        Hint.Visibility=search?Visibility.Hidden:Visibility.Visible;
        foreach(var (s,b) in tabs)Mark(b,!search&&s==group);
        if(group=="图内")used=board.Cells.Select(c=>c.TileIndex).ToHashSet();
        IEnumerable<Stamp> items=art.Items.Values;
        if(search)items=items.Where(t=>int.TryParse(query.TrimStart('#'),out int n)?t.Id==n:
            $"{t.Name} {t.Group} {t.Code} {t.Set.SetName}".Contains(query,StringComparison.OrdinalIgnoreCase));
        else items=group switch {
            "图内"=>items.Where(t=>used.Contains(t.Id)),
            "全部"=>items,
            "常用"=>items.Where(t=>t.Group!="框架"&&t.Group!="过渡").GroupBy(t=>t.Name).Select(g=>g.First())
                    .OrderBy(t=>Array.IndexOf(new[]{"地表","水域","海岸","坡崖","道路","其他"},t.Group)),
            _=>items.Where(t=>t.Group==group)
        };
        Tiles.Children.Clear();cards.Clear();
        foreach(var t in items){
            var stack=new StackPanel();
            stack.Children.Add(new Image{Source=art.Preview(t),Height=43,Width=72,Stretch=Stretch.Uniform});
            stack.Children.Add(new TextBlock{Text=t.Name,FontSize=11.5,TextAlignment=TextAlignment.Center,Width=73,TextTrimming=TextTrimming.CharacterEllipsis});
            stack.Children.Add(new TextBlock{Text="#"+t.Id,FontFamily=new FontFamily("Consolas"),FontSize=11,Foreground=Ink("ABBBD0"),HorizontalAlignment=HorizontalAlignment.Center});
            var btn=new Button{Content=stack,Width=82,Height=87,Padding=new Thickness(2),Margin=new Thickness(0,0,5,5),
                ToolTip=$"{t.Set.SetName}   ·   {t.Code}   ·   {t.Parts.Length} 格   ·   {t.Variants} 变体"};
            btn.Click+=(_,_)=>SelectStamp(t,t.Parts[0]);
            Mark(btn,t==View.Stamp,true);Tiles.Children.Add(btn);cards.Add(t.Id,btn);
        }
        Count.Text=$"{cards.Count} / {art.Items.Count}";Scroller.ScrollToTop();
        if(cards.Count==0)Tiles.Children.Add(new TextBlock{Text="没有匹配的地形块",Margin=new Thickness(5,15,0,0)});
    }
    bool Leave(){
        View.Finish();
        if(!ready||(!draft&&board.Changed==0))return true;
        var choice=MessageBox.Show(this,draft?"新地图尚未保存，是否先保存？":$"有 {board.Changed} 格未保存，是否先保存？","NEX 地形编辑器",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        return choice==MessageBoxResult.No||choice==MessageBoxResult.Yes&&SaveMap(false);
    }
    void ConfirmClose(object? sender,CancelEventArgs args){if(!Leave())args.Cancel=true;}
    const string Filters="红警地图|*.map;*.yrm;*.mpr";
    void Open(string? path){
        if(path==null){
            var dlg=new OpenFileDialog{Filter=Filters,InitialDirectory=Path.GetDirectoryName(file)};
            if(dlg.ShowDialog(this)!=true)return;
            path=dlg.FileName;
        }
        if(!Leave())return;
        try{LoadMap(path);}catch(Exception e){MessageBox.Show(this,e.Message,"无法打开地图");}
    }
    bool SaveMap(bool saveAs){
        View.Finish();
        string dest=file;
        if(saveAs||draft||IsOriginal(file)){
            var dlg=new SaveFileDialog{Filter="地图 (*.map)|*.map|尤里的复仇 (*.yrm)|*.yrm|遭遇战 (*.mpr)|*.mpr",
                InitialDirectory=Path.GetDirectoryName(file),FileName=Path.GetFileNameWithoutExtension(file)+(draft?"":"-编辑"),DefaultExt=".map",OverwritePrompt=true};
            if(dlg.ShowDialog(this)!=true)return false;
            dest=dlg.FileName;
        }
        try {WriteMap(dest);Say("已保存并回读校验   "+Path.GetFileName(file));return true;}
        catch(Exception e){MessageBox.Show(this,e.Message,"保存失败");return false;}
    }
    string ExportHdm(string folder){
        var dest=Path.Combine(folder,Path.GetFileNameWithoutExtension(file)+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".map");
        Persist(dest,false);
        return dest;
    }
    internal void WriteMap(string dest)=>Persist(dest,true);
    void Persist(string dest,bool adopt){
        dest=Path.GetFullPath(dest);
        if(IsOriginal(dest))throw new IOException("SK003 原图已保护，请另存为其他名称。");
        if(Path.GetExtension(dest).ToLowerInvariant() is not(".map" or ".yrm" or ".mpr"))throw new IOException("请选择地图扩展名。");
        var data=board.Document.Encode(board.Cells);
        var temp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllBytes(temp,data);
            if(!File.ReadAllBytes(temp).AsSpan().SequenceEqual(data))throw new IOException("临时文件校验失败。");
            if(!adopt){File.Move(temp,dest);return;}
            if(File.Exists(dest)){
                if(!draft&&string.Equals(dest,file,StringComparison.OrdinalIgnoreCase)&&!File.ReadAllBytes(file).AsSpan().SequenceEqual(lastRead))
                    throw new IOException("磁盘文件已被其他编辑器修改，请另存为新文件。");
                File.Replace(temp,dest,dest+".bak");
            } else File.Move(temp,dest);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        file=dest;draft=false;lastRead=data;board.MarkSaved();Refresh();
    }
    void Shortcut(object sender,KeyEventArgs e){
        bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if(e.Key==Key.Escape){View.Finish();View.Focus();Mode(Tool.Paint);return;}
        if(Search.IsKeyboardFocusWithin&&!(ctrl&&e.Key is Key.S or Key.O or Key.N))return;
        if(ctrl){
            switch(e.Key){
                case Key.Z:History(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));break;
                case Key.Y:History(true);break;
                case Key.O:Open(null);break;
                case Key.N:NewMap();break;
                case Key.S:SaveMap(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));break;
                case Key.F:Search.Focus();Search.SelectAll();break;
                default:return;
            }
        }else switch(e.Key){
            case Key.B:Mode(Tool.Paint);break;case Key.H:Mode(Tool.Pan);break;
            case Key.I:Mode(Tool.Pick);break;case Key.E:Mode(Tool.Erase);break;
            case Key.G:ToggleGrid();break;case Key.F:View.Fit();break;
            case Key.Space:e.Handled=true;return;
            case Key.D1:SizeBrush(0);break;case Key.D3:SizeBrush(1);break;case Key.D5:SizeBrush(2);break;
            default:return;
        }
        e.Handled=true;
    }
}