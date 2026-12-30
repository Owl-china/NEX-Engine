using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.IO;
using System.Diagnostics;
using Microsoft.Win32;
using System.Windows.Input;
using System.Windows.Media;
using Profile=Nex.Engine.MeshUnitProfile;

namespace LightStudio;
public partial class MainWindow
{
    async Task Scan(string? wanted=null,bool force=false){
        if(busy)return;
        var found=await Task.Run(lib.Scan);
        if(busy||closing)return;
        items.Clear();items.AddRange(found);
        var desired=lib.Preferred(items,wanted??rig?.Asset);
        ShowList();
        if(desired!=null && (force||rig==null||!string.Equals(desired,rig.Asset,StringComparison.OrdinalIgnoreCase)))
            await OpenPath(desired);
        else if(items.Count==0)Say("添加模型或文件夹开始调光。");
        else Say("目录已刷新。");
    }
    void ShowList(){
        if(Models==null||Search==null||Count==null||SearchHint==null)return;
        selecting=true;
        try{
            var term=Search.Text.Trim();SearchHint.Visibility=Show(term.Length==0);
            var choice=items.Where(x=>term.Length==0||x.SearchValue.Contains(term,StringComparison.OrdinalIgnoreCase)).ToArray();
            Models.ItemsSource=choice;
            Models.SelectedItem=choice.FirstOrDefault(f=>string.Equals(f.PathName,rig?.Asset,StringComparison.OrdinalIgnoreCase));
            if(Models.SelectedItem!=null)Models.ScrollIntoView(Models.SelectedItem);
            Count.Text=choice.Length==items.Count?items.Count+" 个":choice.Length+" / "+items.Count;
        }finally{selecting=false;}
    }
    void Filter(object sender,TextChangedEventArgs e)=>ShowList();
    async void Selected(object sender,SelectionChangedEventArgs e){
        if(!selecting&&!busy&&Models.SelectedItem is ModelItem m && m.PathName!=rig?.Asset)await OpenPath(m.PathName);
    }
    async Task OpenPath(string file,bool ask=true){
        if(busy)return;
        if(ask&&!ConfirmSwitch()){ShowList();return;}
        busy=true;generation++;CancelTurns();EnableScreen();hold=false;
        Invite.Text="正在读取 "+Path.GetFileName(file);Say("正在准备模型与贴图…");
        try{
            if(renderTask!=null)await renderTask;
            var next=await Task.Run(()=>{
                var r=new Rig(file);
                var p=r.Initial();
                return (r,p,frame:r.Render(p,new Pose()));
            });
            if(closing)return;
            ClearCache();rig=next.r;current=next.p;
            pose=new Pose();turret=false;
            Tank.EndDrag();Tank.Close=true;Tank.Magnification=1;
            Tank.Update(next.frame);Cache((current,pose),next.frame);
            lib.State.Last=rig.Asset;lib.State.Hidden.RemoveAll(p=>string.Equals(p,rig.Asset,StringComparison.OrdinalIgnoreCase));
            if(compact){hideSide=true;Resize();}
            UpdateControls();
            Say(rig.Config.Exists?"已读取 "+Path.GetFileName(rig.Config.PathName):"正在预览建议光照，保存后才会创建 "+Path.GetFileName(rig.Config.PathName));
            Remember();
        }catch(Exception ex){
            if(testDir!=null)throw;
            Problem(new IOException("无法打开 "+Path.GetFileName(file)+"。\n"+ex.Message,ex));
        }finally{
            busy=false;EnableScreen();UpdateControls();ShowList();PrepareTurns();
        }
    }
    async Task Import(string[] paths){
        if(busy)return;
        try{
            var usable=paths.Where(f=>Directory.Exists(f)||File.Exists(f)&&Library.IsModel(f)).Select(Path.GetFullPath).ToArray();
            if(usable.Length==0){Say("请添加 .glb、.gltf 或包含它们的文件夹。",true);return;}
            lib.AddSources(usable);Search.Clear();Remember();
            var match=usable.FirstOrDefault(f=>File.Exists(f));
            if(match==null){
                var files=await Task.Run(lib.Scan);
                match=files.FirstOrDefault(f=>usable.Any(x=>f.PathName.StartsWith(Path.TrimEndingDirectorySeparator(x)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)))?.PathName;
                if(match==null){Say("所选目录暂无 GLB，添加文件后可点刷新。",true);return;}
            }
            await Scan(match);
        }catch(Exception e){Problem(e);}
    }
    async void OpenModel(object sender,RoutedEventArgs e){
        var picker=new OpenFileDialog{Title="添加 GLB / glTF 模型",Filter="3D 模型|*.glb;*.gltf",Multiselect=true};
        if(picker.ShowDialog(this)==true)await Import(picker.FileNames);
    }
    async void OpenFolder(object sender,RoutedEventArgs e){
        var picker=new OpenFolderDialog{Title="添加模型文件夹及子目录",Multiselect=true};
        if(picker.ShowDialog(this)==true)await Import(picker.FolderNames);
    }
    async void RefreshLibrary(object sender,RoutedEventArgs e){try{await Scan();}catch(Exception ex){Problem(ex);}}
    void RevealClick(object sender,RoutedEventArgs e){
        if(rig==null)return;
        try{Process.Start(new ProcessStartInfo(Path.GetDirectoryName(rig.Asset)!){UseShellExecute=true});}catch(Exception ex){Problem(ex);}
    }
    ContextMenu MenuFor(object sender){
        var target=(Button)sender;
        var m=new ContextMenu{PlacementTarget=target,Placement=PlacementMode.Bottom,Background=Ink.Make("#1B2B39"),BorderBrush=Ink.Make("#496277"),Padding=new Thickness(5),MinWidth=177};
        return m;
    }
    void Entry(ContextMenu menu,string name,Action action,bool enabled=true){
        var item=new MenuItem{Header=name,IsEnabled=enabled,Foreground=White,FontSize=13.5,MinHeight=31,Background=Ink.Make("#1B2B39")};
        item.MouseEnter+=(_,_)=>item.Foreground=DarkText;
        item.MouseLeave+=(_,_)=>item.Foreground=White;
        item.Click+=(_,_)=>{try{action();}catch(Exception e){Problem(e);}};
        menu.Items.Add(item);
    }
    async void RunUi(Func<Task> task){try{await task();}catch(Exception ex){Problem(ex);}}
    void MoreLibrary(object sender,RoutedEventArgs e){
        var m=MenuFor(sender);
        Entry(m,"重新读取当前模型",()=>RunUi(()=>OpenPath(rig!.Asset)),rig!=null);
        Entry(m,"从列表隐藏当前模型",()=>RunUi(async()=>{
            if(rig==null||!ConfirmSwitch())return;
            lib.State.Hidden.Add(rig.Asset);lib.State.Last="";rig=null;current=Profile.Legacy;generation++;ClearCache();
            EnableScreen();Remember();Search.Clear();await Scan();
        }),rig!=null);
        Entry(m,"恢复已隐藏的模型",()=>RunUi(async()=>{lib.State.Hidden.Clear();Remember();await Scan();}),lib.State.Hidden.Count>0);
        Entry(m,"清除手动添加的来源",()=>RunUi(async()=>{
            if(MessageBox.Show(this,"清除手动添加的模型和目录记录？不会删除任何素材。",Caption,MessageBoxButton.OKCancel)!=MessageBoxResult.OK||!ConfirmSwitch())return;
            lib.State.Sources.Clear();lib.State.Last="";rig=null;current=Profile.Legacy;generation++;ClearCache();Remember();EnableScreen();Search.Clear();await Scan();
        }),lib.State.Sources.Count>0);
        m.IsOpen=true;
    }
    void UsePreset(Preset item){
        if(rig==null)return;
        var next=item.Apply(current,rig);
        rig.Config.Serialize(next);
        Apply(next);Say("已预览「"+item.Name+"」，仅套用当前模型支持的打光。");
    }
    void PresetClick(object sender,RoutedEventArgs e)=>UsePreset(presetItems.Single(x=>x.Name==(string)((Button)sender).Content));
    string? AskName(){
        var box=new Window{Owner=this,Title="保存光照预设",Background=Ink.Make("#152330"),Foreground=White,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,Width=386,Height=202};
        var root=new StackPanel{Margin=new Thickness(20)};
        var input=new TextBox{Text=rig!.ID+" 打光",MaxLength=64,Margin=new Thickness(0,9,0,16)};
        root.Children.Add(new TextBlock{Text="预设名称",FontSize=15,Foreground=White});root.Children.Add(input);
        var save=new Button{Content="保存预设",HorizontalAlignment=HorizontalAlignment.Right,IsDefault=true};
        save.Click+=(_,_)=>box.DialogResult=true;
        var cancel=new Button{Content="取消",IsCancel=true,Margin=new Thickness(0,0,8,0)};
        root.Children.Add(new StackPanel{Children={cancel,save},Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right});
        box.Content=root;box.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};
        return box.ShowDialog()==true?input.Text.Trim():null;
    }
    void StorePreset(Preset preset){
        if(string.IsNullOrWhiteSpace(preset.Name))return;
        var found=lib.State.Presets.FirstOrDefault(x=>x.Name==preset.Name);
        if(found!=null){
            if(MessageBox.Show(this,"覆盖同名预设「"+preset.Name+"」吗？",Caption,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            lib.State.Presets.Remove(found);
        }
        lib.State.Presets.Add(preset);Say("已保存预设「"+preset.Name+"」。");Remember();
    }
    void PresetMenu(object sender,RoutedEventArgs e){
        var m=MenuFor(sender);
        Entry(m,"＋  保存当前打光为预设",()=>{if(AskName() is {} name)StorePreset(Preset.From(name,current));});
        Entry(m,"导入预设…",()=>{
            var pick=new OpenFileDialog{Title="导入光照预设",Filter="NEX 光照预设|*.json"};
            if(pick.ShowDialog(this)==true){var p=Library.ImportPreset(pick.FileName);StorePreset(p);UsePreset(p);}
        });
        Entry(m,"导出当前打光…",()=>{
            var save=new SaveFileDialog{Title="导出光照预设",Filter="NEX 光照预设|*.json",FileName=rig!.ID+".light.json"};
            if(save.ShowDialog(this)==true)Library.ExportPreset(Preset.From(Path.GetFileNameWithoutExtension(save.FileName),current),save.FileName);
        });
        if(lib.State.Presets.Count>0){
            m.Items.Add(new Separator());
            foreach(var p in lib.State.Presets)Entry(m,p.Name,()=>UsePreset(p));
            Entry(m,"移除预设…",()=>{
                var x=MenuFor(sender);
                foreach(var p in lib.State.Presets)Entry(x,p.Name,()=>{
                    if(MessageBox.Show(this,"移除预设「"+p.Name+"」？",Caption,MessageBoxButton.YesNo)==MessageBoxResult.Yes){lib.State.Presets.Remove(p);Remember();}
                });
                x.IsOpen=true;
            });
        }
        m.IsOpen=true;
    }
    void CopyLight(){if(rig==null)return;copied=Preset.From(rig.ID,current);Say("已复制打光。切换模型后按 Ctrl + V 预览。");}
    void PasteLight(){if(copied!=null)UsePreset(copied);else Say("请先按 Ctrl + C 复制一套打光。");}
    void ReuseClick(object sender,RoutedEventArgs e){
        var m=MenuFor(sender);
        Entry(m,"复制当前打光      Ctrl + C",CopyLight);
        Entry(m,"粘贴打光             Ctrl + V",PasteLight,copied!=null);
        Entry(m,"应用到其他模型…",()=>RunUi(Batch));
        Entry(m,"预览上次备份",()=>{Apply(rig!.Config.Previous());Say("正在预览历史配置，点保存即可恢复。");},rig!=null&&Directory.Exists(rig.Config.History));
        m.IsOpen=true;
    }
}
