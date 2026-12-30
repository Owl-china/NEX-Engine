using System.IO;
using System.Windows;
using System.Windows.Controls;
using Profile=Nex.Engine.MeshUnitProfile;

namespace LightStudio;
internal static class BatchLighting
{
    // Prepare first, then recheck all targets before writing. No model activation or geometry edits.
    public sealed record Plan(string Asset,ProfileFile Config,Profile Desired);
    public static Plan[] Validate(Preset preset,IEnumerable<string> selected,string source,Action<string>? report=null)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Path.GetFullPath(Path.ChangeExtension(source,".mesh.ini"))};
        var plans=new List<Plan>();
        foreach(var path in selected){
            var full=Path.GetFullPath(path);
            if(!seen.Add(Path.ChangeExtension(full,".mesh.ini")))throw new IOException("选择了共用同一份配置的模型。请分开处理。");
            report?.Invoke(full);
            var r=new Rig(full);
            var p=preset.Apply(r.Config.Original,r);
            r.Config.Serialize(p);
            if(r.Config.Original!=p||!r.Config.Exists)plans.Add(new(full,r.Config,p));
        }
        return plans.ToArray();
    }
    public static int Commit(Plan[] plans)
    {
        foreach(var p in plans)p.Config.CheckExternal();
        int n=0;
        foreach(var p in plans){
            try{p.Config.Save(p.Desired);n++;}
            catch(Exception e){throw new IOException($"已写入 {n} 个模型，在 {Path.GetFileName(p.Asset)} 停止。已修改的旧配置有独立备份。\n"+e.Message,e);}
        }
        return n;
    }
}
public partial class MainWindow
{
    async Task Batch(){
        if(rig==null||busy)return;
        var original=rig;
        var preset=Preset.From(rig.ID,current);
        var available=items.Where(x=>!string.Equals(Path.ChangeExtension(x.PathName,".mesh.ini"),rig.Config.PathName,StringComparison.OrdinalIgnoreCase)).ToList();
        if(available.Count==0){Say("请先在模型库添加其他模型。",true);return;}
        var dialog=new Window{Owner=this,Title="复用当前打光",Width=640,Height=Math.Min(580,ActualHeight-20),MinWidth=480,MinHeight=360,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Ink.Make("#162330"),Foreground=White,FontFamily=FontFamily};
        var layout=new DockPanel{Margin=new Thickness(23)};dialog.Content=layout;
        var intro=new TextBlock{Text="把「"+original.ID+"」的打光应用到所选模型",FontWeight=FontWeights.SemiBold,FontSize=18,TextTrimming=TextTrimming.CharacterEllipsis};
        DockPanel.SetDock(intro,Dock.Top);layout.Children.Add(intro);
        var help=new TextBlock{Text="只写支持的光照项。保留尺寸、采样、阵营蒙版和轴心。会为已有配置保存备份。",TextWrapping=TextWrapping.Wrap,Foreground=Ink.Make("#B4C8D6"),Margin=new Thickness(0,8,0,17)};
        DockPanel.SetDock(help,Dock.Top);layout.Children.Add(help);
        var bottom=new DockPanel{Margin=new Thickness(0,15,0,0)};DockPanel.SetDock(bottom,Dock.Bottom);layout.Children.Add(bottom);
        var ok=new Button{Content="检查并应用",IsEnabled=false,Padding=new Thickness(20,9,20,9)};
        ok.Click+=(_,_)=>dialog.DialogResult=true;DockPanel.SetDock(ok,Dock.Right);bottom.Children.Add(ok);
        var cancel=new Button{Content="取消",IsCancel=true,Margin=new Thickness(0,0,9,0)};DockPanel.SetDock(cancel,Dock.Right);bottom.Children.Add(cancel);
        var count=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Text="未选择"};bottom.Children.Add(count);
        var rows=new StackPanel();layout.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var options=new List<CheckBox>();
        foreach(var m in available){
            var contents=new StackPanel();contents.Children.Add(new TextBlock{Text=m.Caption,FontWeight=FontWeights.SemiBold,Foreground=White});
            contents.Children.Add(new TextBlock{Text=m.PathName,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Ink.Make("#A9BBC9"),FontSize=12,Margin=new Thickness(0,3,0,0)});
            var box=new CheckBox{Content=contents,Tag=m.PathName,ToolTip=m.PathName,Margin=new Thickness(2,8,8,8),Padding=new Thickness(8,0,0,0),VerticalContentAlignment=VerticalAlignment.Center};
            box.Click+=(_,_)=>{int n=options.Count(v=>v.IsChecked==true);count.Text="已选 "+n+" 个模型";ok.IsEnabled=n>0;};
            options.Add(box);rows.Children.Add(box);
        }
        if(dialog.ShowDialog()!=true)return;
        var list=options.Where(x=>x.IsChecked==true).Select(x=>(string)x.Tag).ToArray();
        busy=true;generation++;CancelTurns();Invite.Text="正在检查目标模型…";EnableScreen();
        int success=0;
        try{
            var plans=await Task.Run(()=>BatchLighting.Validate(preset,list,original.Asset,path=>Dispatcher.BeginInvoke(new Action(()=>Invite.Text="检查 "+Path.GetFileName(path)))));
            if(!closing)success=await Task.Run(()=>BatchLighting.Commit(plans));
        }finally{
            busy=false;EnableScreen();PrepareTurns();
            if(!closing){await Scan(original.Asset);Say("已写入 "+success+" 份模型配置，跳过内容相同的模型。");Queue();}
        }
    }
}
