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
    Field? dragField;
    void Push(Edit edit)
    {
        if(mergeNext&&edit.Target!=null&&undo.LastOrDefault() is {} last&&last.Target==edit.Target&&
            edit.Title==last.Title&&last.To==edit.From&&(dragField==edit.Target||edit.Time-last.Time<850))
        {
            undo.RemoveAt(undo.Count-1);
            edit=edit with{Before=last.Before,From=last.From};
        }
        redo.Clear();
        if(edit.Target==null||edit.From!=edit.To)undo.Add(edit);
        if(undo.Count>150)undo.RemoveAt(0);
        mergeNext=true;QueueInspector(edit.Target);QueueTrial();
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
    void ShowHistory()
    {
        var body=new DockPanel();
        var window=Dialog("操作记录",body,548,566,"History");
        var actions=new DockPanel{Margin=new Thickness(0,0,0,12)};
        DockAt(body,actions,Dock.Top);
        var count=Note("",Grey);count.VerticalAlignment=VerticalAlignment.Center;
        var forward=CommandButton("重做",()=>Travel(true));
        var back=CommandButton("撤销",()=>Travel(false));
        SetSymbol(forward,"Redo");SetSymbol(back,"Undo");
        DockAt(actions,forward,Dock.Right);DockAt(actions,back,Dock.Right);actions.Children.Add(count);
        var note=Note("保留最近 150 步，正式输出或重新载入后清空。",Grey);
        note.Margin=new Thickness(0,14,0,0);DockAt(body,note,Dock.Bottom);
        var list=new StackPanel();
        body.Children.Add(ScrollBody(list));
        void RefreshList()
        {
            back.IsEnabled=undo.Count>0;forward.IsEnabled=redo.Count>0;
            count.Text=$"已执行 {undo.Count} 步  ·  已撤销 {redo.Count} 步";
            list.Children.Clear();
            void Section(List<Edit> source,string title,Brush color)
            {
                if(source.Count==0)return;
                list.Children.Add(Note(title,color,14));
                foreach(var e in source.AsEnumerable().Reverse())
                {
                    var info=new StackPanel();
                    info.Children.Add(Note(e.Title,Ink,15));
                    if(e.Target!=null)info.Children.Add(Note(Show(e.Target,e.From)+"    →    "+Show(e.Target,e.To),Grey));
                    list.Children.Add(new Border{BorderThickness=new Thickness(0,0,0,1),BorderBrush=Line,Child=info,Padding=new Thickness(0,5,8,5)});
                }
            }
            Section(undo,"最近操作",Pale);Section(redo,"可重做",Blue);
            if(undo.Count+redo.Count==0)list.Children.Add(Note("本次还没有编辑记录。",Grey,15));
        }
        forward.Click+=(_,_)=>RefreshList();back.Click+=(_,_)=>RefreshList();
        RefreshList();window.ShowDialog();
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
        var w=Dialog("批量修改  /  "+GroupName(p.Group),root,588,660,"Grid");
        var controls=new UniformGrid{Rows=1,Margin=new Thickness(0,0,0,8)};
        DockAt(root,controls,Dock.Top);
        var first=new StackPanel{Margin=new Thickness(0,0,6,0)};
        var second=new StackPanel{Margin=new Thickness(6,0,0,0)};
        first.Children.Add(DialogLabel("修改属性"));second.Children.Add(DialogLabel("统一设为"));
        var choice=new ComboBox{Height=36,ItemsSource=fields.Select(f=>new Choice(f.Key,Caption(f))).ToList()};
        var value=new TextBox{Height=36};
        var opts=new ComboBox{Height=36,SelectedValuePath="Code"};
        first.Children.Add(choice);second.Children.Add(value);second.Children.Add(opts);
        controls.Children.Add(first);controls.Children.Add(second);
        var selection=new TargetPicker(this,root,w,"预览改动");
        void Build()
        {
            if(choice.SelectedIndex<0)return;
            var f=fields[choice.SelectedIndex];
            var options=data.Options(f);
            opts.ItemsSource=options.Append(f.Value).Distinct().Select(s=>new Choice(s,Show(f,s))).ToList();
            opts.SelectedValue=f.Value;value.Text=f.Value;
            opts.Visibility=ShowIf(options.Length>0);
            value.Visibility=ShowIf(options.Length==0);
            var targets=new List<PickRow>();
            foreach(var peer in Peers(p))
            {
                var found=peer.Fields.Where(x=>x.Key==f.Key&&x.Weather==null&&x.File.Name==f.File.Name).ToArray();
                if(found.Length!=1)continue;
                var target=found[0];
                targets.Add(new(target,peer.Display,rawView?peer.Code:"",Show(target,target.Value),peer==p)
                    {Searchable=peer.Detail+" "+peer.Display+" "+peer.Code});
            }
            selection.Set(targets);
        }
        choice.SelectionChanged+=(_,_)=>Build();
        choice.SelectedIndex=Math.Max(0,fields.IndexOf(activeHelp!));
        if(w.ShowDialog()!=true)return;
        string v=opts.Visibility==Visibility.Visible?(string)opts.SelectedValue:value.Text;
        ApplyBatch("批量修改",selection.Selection.Select(f=>(f,v)));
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
