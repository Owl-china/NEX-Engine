using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Automation;
using Microsoft.Win32;
using Profile=Nex.Engine.MeshUnitProfile;
using Unit=Nex.Core.Unit;

namespace LightStudio;
internal static class Program
{
    [STAThread] static int Main(string[] args){
        string? test=null;
        try{
#if STUDIO_QA
            bool verify=args.Length==3 && args[0]=="--verify";
#else
            bool verify=false;
#endif
            if(verify)test=Path.GetFullPath(args[2]);
            var app=new Application();
            var folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,".."));
            if(verify)folder=Path.GetFullPath(args[1]);
            if(!verify && args.Length>=2 && args[0]=="--workspace"){
                folder=Path.GetFullPath(args[1]);args=args[2..];
            }
            var lib=new Library(folder);
            var window=new MainWindow(lib,verify?[]:args,test);
            if(verify){window.ShowInTaskbar=false;window.ShowActivated=false;window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-5500;window.Top=-5500;}
            return app.Run(window);
        }
        catch(Exception ex){
            if(test!=null)File.WriteAllText(Path.Combine(test,"error.txt"),ex.ToString());
            else MessageBox.Show(ex.Message,"NEX GLB 调光器",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
}
public partial class MainWindow:Window
{
    readonly Library lib;
    readonly string? testDir;
    readonly List<ModelItem> items=[];
    const string Caption="NEX    /    GLB 调光器    /    等距 30°";
    Rig? rig;
    Profile current=Profile.Legacy;
    Profile Saved=>rig?.Config.Original??Profile.Legacy;
    bool Dirty=>rig!=null && current!=Saved;
    bool ignore,selecting,busy,closing,hold,turret,rendering,hideSide,compact,detailPage;
    int generation;
    Pose pose;
    Task? renderTask;
    Preset? copied;
    readonly Dictionary<(Profile,Pose),Preview> cache=[];
    readonly Queue<(Profile,Pose)> lru=[];
    long cacheBytes;
    static readonly Brush Blue=Ink.Make("#8FDCF1"),DarkText=Ink.Make("#102531"),Dark=Ink.Make("#283A49"),White=Ink.Make("#E8F0F7");
    internal MainWindow(Library library,string[] requested,string? test)
    {
        lib=library;testDir=test;InitializeComponent();
        if(test==null){
            var screen=SystemParameters.WorkArea;
            MinWidth=Math.Min(MinWidth,screen.Width-12);MinHeight=Math.Min(MinHeight,screen.Height-12);
            Width=Math.Min(Width,screen.Width-12);Height=Math.Min(Height,screen.Height-12);
        }
        SetupControls();
        Sun.Changed=n=>Apply(current with{BuildingLight=true,LightDirection=n});
        Tank.Rotate=delta=>SetPose(pose.Turn(delta,turret));
        Tank.ZoomAction=dir=>{
            Tank.Magnification=Math.Clamp((Tank.Close?Tank.Magnification:.75)*Math.Pow(1.16,Math.Sign(dir)),.48,3.6);
            Tank.Close=true;Tank.InvalidateVisual();UpdateControls();
        };
        Angle.ValueChanged+=(_,_)=>{if(!ignore)SetPose(pose.At((int)Angle.Value,turret));};
        Recoil.ValueChanged+=(_,_)=>{if(!ignore)SetPose(pose with{Phase=(int)Recoil.Value});};
        Hold.PreviewMouseLeftButtonDown+=(_,e)=>{Hold.CaptureMouse();Compare(true);e.Handled=true;};
        Hold.PreviewMouseLeftButtonUp+=(_,e)=>{Hold.ReleaseMouseCapture();Compare(false);e.Handled=true;};
        Hold.LostMouseCapture+=(_,_)=>Compare(false);Deactivated+=(_,_)=>Compare(false);
        Closing+=WindowClosing;
        StateChanged+=(_,_)=>PrepareTurns();
        PreviewKeyDown+=HandleKeys;
        PreviewKeyUp+=(_,e)=>{if(e.Key==Key.Space && hold){Compare(false);e.Handled=true;}};
        PreviewDragOver+=(_,e)=>{e.Effects=CanDrop(e)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        PreviewDrop+=async(_,e)=>{
            if(CanDrop(e)&&e.Data.GetData(DataFormats.FileDrop) is string[] paths){
                e.Handled=true;await Import(paths);
            }
        };
        SizeChanged+=(_,_)=>Resize();
        Loaded+=async(_,_)=>{
            try{
                Resize();EnableScreen();
                if(requested.Length>0)lib.AddSources(requested);
                string? wanted=requested.FirstOrDefault(f=>File.Exists(f)&&Library.IsModel(f));
                await Scan(wanted);
#if STUDIO_QA
                if(testDir!=null){await Verify(testDir);return;}
#endif
                if(requested.Length>0)Remember();
            }catch(Exception e){
#if STUDIO_QA
                if(testDir!=null){FailTest(e);return;}
#endif
                Problem(e);
            }
        };
    }
    static bool CanDrop(DragEventArgs e)=>e.Data.GetDataPresent(DataFormats.FileDrop);
    void FitStageTools(object sender, SizeChangedEventArgs e){
        Actual.Visibility=Show(e.NewSize.Width>=475);
        CameraPanel.Visibility=Show(e.NewSize.Width>=380);
    }
    void Resize(){
        bool narrow=ActualWidth<1230;
        StageTools.SizeChanged-=FitStageTools;
        StageTools.SizeChanged+=FitStageTools;
        if(narrow!=compact){compact=narrow;hideSide=compact;}
        SideCol.Width=new GridLength(hideSide?0:(compact?209:238));
        Side.Visibility=Show(!hideSide);
        ControlCol.Width=new GridLength(ActualWidth<1100?306:342);
        Settings.Visibility=Show(!compact||hideSide||ActualWidth>=1110);
        if(Settings.Visibility!=Visibility.Visible)ControlCol.Width=new GridLength(0);
    }
    void ToggleLibrary(object sender,RoutedEventArgs e){hideSide=!hideSide;Resize();}
    void HandleKeys(object sender,KeyEventArgs e){
        if(busy)return;
        bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if(ctrl&&e.Key==Key.S){SaveChanges();e.Handled=true;return;}
        if(ctrl&&e.Key==Key.O){OpenModel(this,new RoutedEventArgs());e.Handled=true;return;}
        if(ctrl&&e.Key==Key.F){hideSide=false;Resize();Search.Focus();Search.SelectAll();e.Handled=true;return;}
        if(e.OriginalSource is TextBox)return;
        if(ctrl && e.Key is Key.C or Key.V){if(e.Key==Key.C)CopyLight();else PasteLight();e.Handled=true;}
        if(e.Key==Key.Space && (e.OriginalSource==Hold||e.OriginalSource is not Button)){Compare(true);e.Handled=true;}
        if(e.Key==Key.Escape && hold)Compare(false);
        if(e.Key is Key.Left or Key.Right && e.OriginalSource is not (Slider or SunPad or ListBoxItem)){
            SetPose(pose.Turn(e.Key==Key.Left?-1:1,turret));e.Handled=true;
        }
    }
    static void Mark(Button b,bool on){b.Background=on?Blue:Dark;b.Foreground=on?DarkText:White;}
    static Visibility Show(bool visible)=>visible?Visibility.Visible:Visibility.Collapsed;
    void Say(string message,bool warning=false){
        Status.Text=message;Status.ToolTip=message;Status.Foreground=warning?Ink.Make("#FFCD82"):Ink.Make("#B8CBD8");
    }
    void Problem(Exception e){
        Say(e.Message,true);
        if(testDir==null)MessageBox.Show(this,e.Message,"NEX GLB 调光器",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    void EnableScreen(){
        bool ok=rig!=null&&!busy;
        StageTools.IsEnabled=Settings.IsEnabled=PresetBar.IsEnabled=PoseTools.IsEnabled=Footer.IsEnabled=Tank.IsEnabled=Reveal.IsEnabled=ok;
        Models.IsEnabled=!busy;
        Empty.Visibility=Show(busy||rig==null);
        InviteButton.Visibility=Show(!busy);
        if(!busy&&rig==null)Invite.Text="拖入 GLB 或选择一个模型目录";
        if(!busy&&rig==null){if(compact){hideSide=false;Resize();}Description.Text="支持 GLB 和 glTF";SelectedName.Text="选择一个模型";Mode.Text="";Tank.Clear();}
    }
    void Remember(){
        try{lib.Remember();}catch(Exception ex){Say("无法保存模型库偏好，模型配置不受影响。"+ex.Message,true);}
    }
    bool ConfirmSwitch(){
        if(!Dirty || rig!=null&&!rig.Config.Exists&&current==rig.Initial())return true;
        if(testDir!=null)throw new InvalidOperationException("Unresolved changes on model switch");
        var answer=MessageBox.Show(this,"要保存「"+rig!.ID+"」的调整吗？\n选择“否”将放弃本次未保存的调整。",Caption,
            MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        return answer==MessageBoxResult.No || (answer==MessageBoxResult.Yes&&SaveChanges());
    }
    void WindowClosing(object? sender,CancelEventArgs e){
        if(testDir==null&&!ConfirmSwitch()){e.Cancel=true;return;}
        closing=true;generation++;CancelTurns();
    }
    void Apply(Profile p){
        if(rig==null||busy)return;
        current=p;UpdateControls();
        Say(Dirty?"正在预览，尚未保存":rig.Config.Exists?"已读取当前模型配置":"未配置光照，显示引擎原效果");
        Queue();
    }
    void SetPose(Pose next){
        if(next==pose||busy||rig==null)return;
        pose=next;UpdatePoseControls();Queue();
    }
    void UpdatePoseControls(){
        if(rig==null)return;
        ignore=true;
        try{
            Mark(Together,!turret);Mark(HeadOnly,turret);
            int count=turret?Unit.TurretFacings:Unit.Facings;
            int i=turret?pose.Aim:pose.Hull;
            Angle.TickFrequency=1;Angle.SmallChange=1;Angle.Maximum=count-1;Angle.LargeChange=count/8;Angle.Value=i;
            TurnDegrees.Text=(360d*i/count).ToString("0.#")+"°";
            TurnDegrees.ToolTip="同一前轴在 NEX Studio 参数预览中的方位约为 "+((360d*i/count+45)%360).ToString("0.##")+"°。";
            Recoil.Maximum=current.RecoilSteps;Recoil.Value=pose.Phase;
            Tank.Turret=turret;
        }finally{ignore=false;}
    }
    void Queue(){
        if(rig==null||busy||closing)return;
        generation++;
        PrepareTurns();
        if(cache.TryGetValue((hold?Saved:current,pose),out var image)){
            Tank.Update(image);return;
        }
        if(!rendering)renderTask=RefreshAsync();
    }
    void ClearCache(){CancelTurns();cache.Clear();lru.Clear();cacheBytes=0;}
    static long Cost(Preview p)=>p.Layers.Sum(a=>(long)a.Image.Pixels.Length)+(p.Shadow?.Pixels?.Length??0);
    void Cache((Profile,Pose) key,Preview p){
        if(!cache.TryAdd(key,p))return;
        lru.Enqueue(key);cacheBytes+=Cost(p);
        while(lru.Count>144 || cacheBytes>48L*1024*1024){
            var k=lru.Dequeue();cacheBytes-=Cost(cache[k]);cache.Remove(k);
        }
    }
    async Task RefreshAsync(){
        rendering=true;
        try{
            while(!closing&&!busy&&rig is {} source){
                var ticket=generation;
                var key=(hold?Saved:current,pose);
                if(!cache.TryGetValue(key,out var image)){
                    image=await Task.Run(()=>source.Render(key.Item1,key.Item2));
                    if(closing||busy||source!=rig)break;
                    Cache(key,image);
                }
                // 各层共用一份姿态快照。拖动时只取最新请求，避免过期帧跨模型或跨设置回写。
                if(ticket!=generation && cache.TryGetValue((hold?Saved:current,pose),out var latest)){
                    Tank.Update(latest);break;
                }
                if(ticket==generation || (pose!=key.Item2 && !hold && current==key.Item1))Tank.Update(image);
                if(ticket==generation)break;
            }
        }catch(Exception ex){Say("预览失败，"+ex.Message,true);if(testDir!=null)throw;}
        finally{rendering=false;}
    }
    void Compare(bool down){if(rig==null||hold==down||busy)return;hold=down;UpdateControls();Queue();}
    void PartClick(object sender,RoutedEventArgs e){turret=sender==HeadOnly;Tank.EndDrag();UpdateControls();PrepareTurns();}
    void ZeroClick(object sender,RoutedEventArgs e){Tank.EndDrag();SetPose(new(Enemy:pose.Enemy));}
    void ZoomClick(object sender,RoutedEventArgs e){
        Tank.Close=sender==Near;
        if(!Tank.Close)Tank.GameZoom=sender==NativeSize?1:sender==CompareSize?3.25:1.37;
        Tank.Magnification=1;Tank.InvalidateVisual();UpdateControls();
    }
    void GridClick(object sender,RoutedEventArgs e){Tank.ShowGrid=!Tank.ShowGrid;Tank.InvalidateVisual();UpdateControls();}
    void AxesClick(object sender,RoutedEventArgs e){Tank.ShowAxes=!Tank.ShowAxes;Tank.InvalidateVisual();UpdateControls();}
    void FloorClick(object sender,RoutedEventArgs e){Tank.Ground=Tank.Ground=="石板"?"草地":"石板";Floor.Content=Tank.Ground;Tank.InvalidateVisual();}
    void FactionClick(object sender,RoutedEventArgs e){pose=pose with{Enemy=!pose.Enemy};UpdateControls();Queue();}
    void CenterClick(object sender,RoutedEventArgs e)=>Apply(current with{CenterBody=!current.CenterBody});
    void UndoClick(object sender,RoutedEventArgs e)=>Apply(Saved);
    void TabClick(object sender,RoutedEventArgs e){detailPage=sender==ModelTab;UpdateControls();RightScroll.ScrollToTop();}
    void LinkClick(object sender,RoutedEventArgs e)=>Apply(current with{LightDirection=null,BuildingLight=true});
    bool SaveChanges(){
        if(rig==null||busy)return false;
        try{
            rig.CheckAsset();rig.Config.Save(current);UpdateControls();
            var i=items.FindIndex(m=>m.PathName==rig.Asset);
            if(i>=0)items[i]=items[i] with{State=items[i].State.Replace("待配置","已配置")};
            ShowList();Say("已保存至 "+Path.GetFileName(rig.Config.PathName)+"，下次加载生效");return true;
        }catch(Exception ex){if(testDir!=null)throw;Problem(ex);return false;}
    }
    void SaveClick(object sender,RoutedEventArgs e)=>SaveChanges();
}
