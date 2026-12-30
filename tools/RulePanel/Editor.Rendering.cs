using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Nex.Tools;

internal partial class Editor
{
    // Only visible lines get text formatting and WPF controls. The complete
    // selection stays in current for copying and cross-module reviews.
    sealed class PreviewLine(string key,Brush brush):INotifyPropertyChanged
    {
        public string Key {get;private set;}=key;
        public string Text {get;private set;}="";
        public Brush KeyBrush {get;private set;}=brush;
        public Brush Foreground {get;private set;}=Pale;
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Update(Editor editor,Field f)
        {
            Key=(editor.rawView && f.Weather!=null?ScriptKey(f):editor.KeyName(f))+" = ";
            KeyBrush=f.Present?Blue:Grey;
            Text=editor.Show(f,f.Value);
            Foreground=f.Changed?Gold:f.Virtual?Grey:Pale;
            PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
        }
    }
    readonly Dictionary<Field,PreviewLine> spans=new();
    void RenderPreview()
    {
        spans.Clear();
        var lines=new List<PreviewLine>(current.Count+12);
        string? source=null;
        foreach(var group in current.GroupBy(x=>(x.F.File,x.F.Section)))
        {
            if(source!=group.Key.File.Name)
            {
                source=group.Key.File.Name;
                lines.Add(new(rawView?"; "+source:SourceName(source),Grey));
            }
            lines.Add(new("["+(rawView?group.Key.Section:SectionName(group.First().F))+"]",Gold));
            foreach(var (f,_) in group)
            {
                var line=new PreviewLine("",Blue);
                line.Update(this,f);
                spans.Add(f,line);
                lines.Add(line);
            }
            lines.Add(new("",Grey));
        }
        CodeScroll.ItemsSource=lines;
        if(CodeScroll.Template?.FindName("PART_ScrollViewer",CodeScroll) is ScrollViewer viewer)
            viewer.ScrollToTop();
    }

    // Keep at most three recent short, unfiltered pages attached but collapsed.
    // A page stores its own row identities, never a binding to another object's
    // field with a similar key. An edit invalidates all inactive pages.
    StackPanel Fields=new();
    sealed record RowPage(Page Page,StackPanel Panel,List<EditorEntry> Entries,
        Dictionary<Field,Control> Editors,Dictionary<Field,Border> Guides,
        Dictionary<string,Button> Groups,int Shown,Button? More);
    readonly List<RowPage> recentTables=[];
    Page? tableOwner;
    void ClearRecentTables()
    {
        foreach(var entry in recentTables)FieldHost.Children.Remove(entry.Panel);
        recentTables.Clear();
    }
    readonly Dictionary<Field,(Border Row,Control Input)> reusableRows=new(ReferenceEqualityComparer.Instance);
    (Store Data,bool Raw,bool Trial,int Opponent)? rowScope;
    bool rowsEdited;
    void InvalidateRows()
    {
        rowsEdited=true;
        reusableRows.Clear();
        ClearRecentTables();
    }
    bool PrepareRows(bool filtering,List<EditorEntry> entries,Page? page)
    {
        hovered=null;Highlight(null);
        (Store,bool,bool,int)? scope=preview||module==WeatherBook.Module?null:(data,rawView,trialMode,TrialAi.SelectedIndex);
        bool compatible=scope!=null&&rowScope==scope;
        if(!compatible)
            ClearRecentTables();
        if(!compatible || reusableRows.Count+editors.Count>144)
            reusableRows.Clear();
        bool save=compatible&&!filtering&&!rowsEdited&&tableOwner!=null&&page!=tableOwner&&
            rowsShown<=28&&Fields.Children.Count!=0&&weatherInputs.Count==0;
        if(save)
        {
            Fields.Visibility=Visibility.Collapsed;
            recentTables.Add(new(tableOwner!,Fields,rowsToShow,new(editors),new(guideRows),new(groupButtons),rowsShown,moreRows));
        }
        else if(compatible && (!rowsEdited||filtering) && editors.Count<=144)
            foreach(var (field,input) in editors)
                if(field.Weather==null&&guideRows.TryGetValue(field,out var row))
                    reusableRows[field]=(row,input);
        rowScope=scope;rowsEdited=false;
        guideRows.Clear();weatherHelp.Clear();editors.Clear();invalid.Clear();groupButtons.Clear();
        if(!save)Fields.Children.Clear();
        tableOwner=scope!=null&&!movement&&!pinsOnly&&kindFilter==0&&folded.Count==0&&
            Filter.Text.Length==0&&entries.All(e=>e.Weather==null)?page:null;
        RowPage? saved=tableOwner==null?null:recentTables.Find(t=>ReferenceEquals(t.Page,tableOwner));
        if(saved!=null)recentTables.Remove(saved);
        if(recentTables.Count>3){FieldHost.Children.Remove(recentTables[0].Panel);recentTables.RemoveAt(0);}
        if(saved!=null&&saved.Entries.SequenceEqual(entries))
        {
            if(!save)FieldHost.Children.Remove(Fields);
            Fields=saved.Panel;
            foreach(var item in saved.Editors)editors.Add(item.Key,item.Value);
            foreach(var item in saved.Guides)guideRows.Add(item.Key,item.Value);
            foreach(var item in saved.Groups)groupButtons.Add(item.Key,item.Value);
            rowsShown=saved.Shown;moreRows=saved.More;
            Fields.Visibility=Visibility.Visible;
            return true;
        }
        if(saved!=null)FieldHost.Children.Remove(saved.Panel);
        if(save)Fields=new();
        if(Fields.Parent==null)FieldHost.Children.Add(Fields);
        rowsShown=0;moreRows=null;
        return false;
    }

    List<EditorEntry> rowsToShow=[];
    int rowsShown;
    Button? moreRows;
    void AppendRows(int count)
    {
        if(moreRows!=null)Fields.Children.Remove(moreRows);
        moreRows=null;
        int end=Math.Min(rowsToShow.Count,rowsShown+count);
        string tag=rowsShown>0?rowsToShow[rowsShown-1].Tag:"";
        for(;rowsShown<end;rowsShown++)
        {
            var pair=rowsToShow[rowsShown];
            var f=pair.F;
            if(tag!=pair.Tag)
            {
                if(pair.Tag.StartsWith("§"))AddGroup(pair.Tag);
                else if(tag!="" || preview || pair.Weather!=null)
                {
                    string name=rawView||pair.Weather!=null?pair.Tag:
                        (preview?"":pair.Tag.StartsWith("共享")?"共享 · ":"关联 · ")+SectionName(f);
                    Fields.Children.Add(new TextBlock{Text=name,Foreground=Gold,Margin=new Thickness(20,14,12,7),FontWeight=FontWeights.SemiBold});
                }
                tag=pair.Tag;
            }
            if(IsFolded(pair.Tag)){end=Math.Min(rowsToShow.Count,end+1);continue;}
            if(pair.Weather is {} d)AddWeatherRow(f,d);
            else if(reusableRows.Remove(f,out var existing))
            {
                editors[f]=existing.Input;
                guideRows[f]=existing.Row;
                Fields.Children.Add(existing.Row);
            }
            else AddField(f);
        }
        if(rowsShown==rowsToShow.Count)return;
        moreRows=new Button{Content=$"显示更多  ·  还剩 {rowsToShow.Count-rowsShown} 项",Margin=new Thickness(18,10,18,0)};
        moreRows.Click+=(_,_)=>AppendRows(16);
        Fields.Children.Add(moreRows);
    }
    void TestLongPage(Field turn)
    {
        void Layout()
        {
            CanvasRoot.Measure(new Size(1280,800));
            CanvasRoot.Arrange(new Rect(0,0,1280,800));
            CanvasRoot.UpdateLayout();
        }
        static IEnumerable<TextBlock> TextBlocks(DependencyObject root)
        {
            if(root is TextBlock block)yield return block;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var child in TextBlocks(VisualTreeHelper.GetChild(root,i)))yield return child;
        }
        Layout();
        var page=(Page)Objects.SelectedItem;
        var first=editors[turn];
        var visible=string.Join(" ",TextBlocks(CodeScroll).Select(b=>new System.Windows.Documents.TextRange(b.ContentStart,b.ContentEnd).Text));
        if(!visible.Contains("转弯半径"))throw new Exception("右侧预览没有可见文字 "+visible);
        if(rowsShown>=rowsToShow.Count || spans.Count!=current.Count)throw new Exception("长列表预览不完整");
        int start=rowsShown;
        Rows.ScrollToBottom();Layout();
        if(start==rowsShown)throw new Exception("向下滚动未加载后续参数");
        while(moreRows!=null)moreRows.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout();
        if(!ReferenceEquals(first,editors[turn]) || !editors.ContainsKey(rowsToShow[^1].F))throw new Exception("追加属性时覆盖已有输入框");
        var last=rowsToShow.Last(x=>x.F.Pending && x.F.Minimum.HasValue && editors[x.F] is TextBox).F;
        var input=(TextBox)editors[last];
        var original=input.Text;
        const string testValue="1.234567";
        _=SearchText(page);
        input.Text=testValue;
        if(!Contains(SearchText(page),testValue)||spans[last].Text!=testValue)throw new Exception("编辑后的搜索和预览未同步");
        input.Text=original;
        if(Contains(SearchText(page),testValue)||last.Changed)throw new Exception("还原后仍有旧搜索结果");
        Filter.Text="转弯半径";Filter.Clear();
        if(!ReferenceEquals(first,editors[turn]))throw new Exception("筛选没有保留可复用的行");
        TestHover();
    }

    bool rowPrefetchQueued;
    bool NeedsRows()=>Rows.ScrollableHeight-Rows.VerticalOffset<=Math.Clamp(Rows.ViewportHeight*.75,250,650)
        && (Rows.VerticalOffset>0||Rows.ScrollableHeight<=100);
    void QueueRows()
    {
        if(rowPrefetchQueued||moreRows==null||!Rows.IsVisible||Rows.ViewportHeight<=0||!NeedsRows())return;
        rowPrefetchQueued=true;
        var source=rowsToShow;
        Dispatcher.InvokeAsync(()=>{
            rowPrefetchQueued=false;
            if(!Rows.IsVisible||moreRows==null||loading)return;
            if(source==rowsToShow && NeedsRows())AppendRows(4);
            // Extent changes schedule the next batch after WPF measures this one.
            else if(source!=rowsToShow)QueueRows();
        },System.Windows.Threading.DispatcherPriority.ContextIdle);
    }
    void SetUpRows()
    {
        Rows.IsVisibleChanged+=(_,_)=>QueueRows();
        Rows.ScrollChanged+=(_,args)=>{
            if(loading || args.OriginalSource!=Rows || moreRows==null || Rows.ViewportHeight<=0)return;
            // An abrupt jump to the end still reveals more without a second click.
            if(Rows.ScrollableHeight-Rows.VerticalOffset<90 && (args.VerticalChange>0 || args.ViewportHeightChange>0))
                AppendRows(2);
            QueueRows();
        };
    }
}
