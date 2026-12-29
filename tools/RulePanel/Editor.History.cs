using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using System.Text.Json;
namespace Nex.Tools;

internal partial class Editor
{
    sealed record State(Field F,string Value,bool? Presence)
    {
        public void Restore(){F.Value=Value;F.RestorePresence=Presence;}
    }
    static State Snapshot(Field f)=>new(f,f.Value,f.RestorePresence);
    sealed record Edit(string Title,Action Before,Action After,long Time,Field? Target=null,string From="",string To="");
    readonly List<Edit> undo=[],redo=[];
    bool mergeNext;
    void Push(Edit edit)
    {
        if(mergeNext&&edit.Target!=null&&undo.LastOrDefault() is {} last&&last.Target==edit.Target&&
            edit.Title==last.Title&&last.To==edit.From&&edit.Time-last.Time<850)
        {
            undo.RemoveAt(undo.Count-1);
            edit=edit with{Before=last.Before,From=last.From};
        }
        redo.Clear();
        if(edit.Target==null||edit.From!=edit.To)undo.Add(edit);
        if(undo.Count>150)undo.RemoveAt(0);
        mergeNext=true;QueueInspector();QueueTrial();
    }
    void RecordEdit(Field f,State before)
    {
        var after=Snapshot(f);
        if(before==after)return;
        string Text(State s)=>s.Value+((s.Presence??(!f.Virtual||s.Value!=f.Original))?"":"（继承）");
        Push(new(SectionName(f)+" · "+Caption(f),before.Restore,after.Restore,Environment.TickCount64,f,Text(before),Text(after)));
    }
    void WeatherEdit(string name,Action change,Field? f=null)
    {
        var before=Book.Checkpoint(f);var panel=Book.Current;string old=f?.Value??"";
        change();
        if(panel==Book.Current||f!=null&&old==f.Value)return;
        Push(new(name,before,Book.Checkpoint(f),Environment.TickCount64,f,old,f?.Value??""));
    }
    void Travel(bool forward)
    {
        var src=forward?redo:undo;
        if(!CanLeave()||src.Count==0)return;
        mergeNext=false;
        var e=src[^1];src.RemoveAt(src.Count-1);
        if(forward)e.After();else e.Before();QueueTrial();
        (forward?undo:redo).Add(e);
        var offset=Rows.VerticalOffset;int limit=rowsShown;
        Render();
        while(moreRows!=null&&rowsShown<limit)AppendRows(12);
        Rows.ScrollToVerticalOffset(offset);
        Status.Text=(forward?"已重做  ":"已撤销  ")+e.Title;
    }
    Window Dialog(string title,UIElement body,double width=470,double height=460)
    {
        var window=new Window{Owner=this,Title="NEX  /  "+title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Deep,Foreground=Ink,Width=width,Height=height,MinWidth=340,MinHeight=225,
            FontFamily=FontFamily,FontSize=14,Content=new Border{Padding=new Thickness(18),Child=body},Resources=Resources};
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)window.Close();};
        return window;
    }
    void ShowHistory()
    {
        var panel=new StackPanel();
        var w=Dialog("操作记录",new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        panel.Children.Add(Note("本次载入以来   ·   最近 150 步   ·   输出后清空",Gold));
        var actions=new UniformGrid{Rows=1};
        actions.Children.Add(Tool("↶  撤销",()=>{w.Close();Travel(false);}));
        actions.Children.Add(Tool("↷  重做",()=>{w.Close();Travel(true);}));
        panel.Children.Add(actions);
        foreach(var e in redo.AsEnumerable().Reverse())panel.Children.Add(Note("可重做   "+e.Title,Grey));
        foreach(var e in undo.AsEnumerable().Reverse())
        {
            panel.Children.Add(Note(e.Title,Blue,15));
            if(e.Target!=null)panel.Children.Add(Note(Show(e.Target,e.From)+"   →   "+Show(e.Target,e.To)));
        }
        w.ShowDialog();
    }
    void ApplyBatch(string name,IEnumerable<(Field Field,string Value)> updates)
    {
        var pairs=updates.Select(t=>{
            var f=t.Field;
            if(f.Weather!=null)throw new ArgumentException("请使用天气预设。");
            var v=f.Check(t.Value);var options=data.Options(f);
            if(options.Length>0&&v!=f.Original&&!options.Contains(v,Store.Eq))throw new ArgumentException("无效选项 · "+Caption(f));
            return new State(f,v,null);
        }).Where(s=>s.F.Value!=s.Value).ToList();
        if(pairs.Count==0){Status.Text="没有数值差异";return;}
        if(pairs.DistinctBy(s=>s.F).Count()!=pairs.Count)throw new ArgumentException("预设包含重复字段。");
        var before=pairs.Select(x=>Snapshot(x.F)).ToArray();
        void Backward(){foreach(var item in before)item.Restore();}
        void Forward(){foreach(var item in pairs)item.Restore();}
        try
        {
            Forward();
            foreach(var file in pairs.Select(p=>p.F.File).Distinct())Tuning.Validate(file);
        }
        catch{Backward();throw;}
        Push(new(name+"   ·   "+pairs.Count+" 项",Backward,Forward,Environment.TickCount64));
        preview=true;loading=true;Filter.Clear();loading=false;Render();
    }
    IEnumerable<Page> Peers(Page p)=>data.Pages.Where(x=>x.Module==p.Module&&x.Group==p.Group);
    void BatchEdit()
    {
        if(studioPage is not {} p||p.WeatherPage||preview)return;
        var fields=p.Fields.Where(f=>f.Weather==null).GroupBy(f=>f.Key).Where(g=>g.Count()==1).Select(g=>g.Single()).ToList();
        if(fields.Count==0)return;
        var root=new DockPanel();
        var w=Dialog("批量修改 · "+GroupName(p.Group),root,520,600);
        var controls=new StackPanel();
        DockPanel.SetDock(controls,Dock.Top);root.Children.Add(controls);
        controls.Children.Add(Note("勾选目标后统一赋值。可在改动预览中整批撤销。",Pale));
        var choice=new ComboBox{Height=35,ItemsSource=fields.Select(f=>new Choice(f.Key,Caption(f))).ToList()};
        controls.Children.Add(choice);
        var value=new TextBox{Height=36,Margin=new Thickness(0,7,0,7)};
        var opts=new ComboBox{Height=36,SelectedValuePath="Code",Margin=value.Margin};
        controls.Children.Add(value);controls.Children.Add(opts);
        var query=new TextBox{Height=35,Tag="筛选单位或代号"};
        controls.Children.Add(query);
        var list=new StackPanel();
        var targets=new Dictionary<CheckBox,Field>();
        var apply=Tool("预览这批改动",()=>{w.DialogResult=true;});
        DockPanel.SetDock(apply,Dock.Bottom);root.Children.Add(apply);
        root.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void Build()
        {
            var f=fields[choice.SelectedIndex];
            var options=data.Options(f);
            opts.ItemsSource=options.Append(f.Value).Distinct().Select(s=>new Choice(s,Show(f,s))).ToList();
            opts.SelectedValue=f.Value;value.Text=f.Value;
            opts.Visibility=options.Length>0?Visibility.Visible:Visibility.Collapsed;
            value.Visibility=options.Length==0?Visibility.Visible:Visibility.Collapsed;
            targets.Clear();list.Children.Clear();
            foreach(var peer in Peers(p))
            {
                var found=peer.Fields.Where(x=>x.Key==f.Key&&x.Weather==null&&x.File.Name==f.File.Name).ToArray();
                if(found.Length!=1)continue;
                var target=found[0];
                var cb=new CheckBox{Tag=peer.Detail,IsChecked=peer==p,Foreground=Ink,Padding=new Thickness(6,2,4,4),Margin=new Thickness(2,5,0,1),
                    Content=peer.Display+"     ·     "+Show(target,target.Value)};
                targets[cb]=target;list.Children.Add(cb);
            }
            SearchTargets();
        }
        void SearchTargets()
        {
            foreach(var cb in targets.Keys)cb.Visibility=Contains((string)cb.Tag,query.Text.Trim())?Visibility.Visible:Visibility.Collapsed;
        }
        choice.SelectionChanged+=(_,_)=>Build();query.TextChanged+=(_,_)=>SearchTargets();
        choice.SelectedIndex=Math.Max(0,fields.IndexOf(activeHelp!));
        if(w.ShowDialog()!=true)return;
        string v=opts.Visibility==Visibility.Visible?(string)opts.SelectedValue:value.Text;
        ApplyBatch("批量修改",targets.Where(t=>t.Key.IsChecked==true).Select(t=>(t.Value,v)));
    }
    Dictionary<string,string> Patch()
    {
        var changes=data.Changes.Where(f=>f.Weather==null).ToArray();
        if(changes.Any(f=>!f.Present||f.RestorePresence!=null))throw new ArgumentException("恢复备份涉及原始语句的增删，请使用备份功能。");
        return changes.ToDictionary(FieldId,f=>f.Value);
    }
    void SavePatch()
    {
        var patch=Patch();
        if(patch.Count==0){Status.Text="暂无规则、图像或电脑行为改动。天气请在天气页导出。";return;}
        var d=new SaveFileDialog{Title="保存规则、图像与电脑行为改动（天气单独导出）",Filter="NEX 预设|*.json",FileName="NEX-改动.json"};
        if(d.ShowDialog(this)==true)File.WriteAllText(d.FileName,JsonSerializer.Serialize(patch,new JsonSerializerOptions{WriteIndented=true}));
    }
    void ImportPatch(string json)
    {
        var patch=JsonSerializer.Deserialize<Dictionary<string,string>>(json)??throw new ArgumentException("预设格式错误");
        var wanted=patch.Keys.Select(k=>k[..Math.Max(0,k.LastIndexOf('|'))]).ToHashSet();
        var known=data.Files.SelectMany(x=>x.Fields).Where(f=>f.Weather==null&&wanted.Contains(f.Address)).ToDictionary(FieldId);
        if(patch.Any(t=>t.Value==null||!known.ContainsKey(t.Key)))throw new ArgumentException("预设字段与本工程不匹配，未应用。");
        ApplyBatch("导入预设",patch.Select(t=>(known[t.Key],t.Value)));
    }
    void LoadPatch()
    {
        var d=new OpenFileDialog{Title="载入规则、图像与电脑行为改动",Filter="NEX 预设|*.json"};
        if(d.ShowDialog(this)==true)ImportPatch(File.ReadAllText(d.FileName));
    }
}
