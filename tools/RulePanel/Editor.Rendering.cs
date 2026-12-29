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

    // Keep controls for the current object's filters only. Never reuse them
    // across a new store, a navigation, a mode switch, or a changes review.
    readonly Dictionary<Field,(Border Row,Control Input)> reusableRows=new();
    void PrepareRows(bool filtering)
    {
        hovered=null;Highlight(null);
        if(!filtering || preview || module==WeatherBook.Module || reusableRows.Count+editors.Count>128)
            reusableRows.Clear();
        else
            foreach(var (field,input) in editors)
                if(guideRows.TryGetValue(field,out var row))
                {
                    reusableRows[field]=(row,input);
                }
        guideRows.Clear();weatherHelp.Clear();Fields.Children.Clear();editors.Clear();invalid.Clear();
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

    void SetUpRows()
    {
        Rows.ScrollChanged+=(_,args)=>{
            if(loading || args.OriginalSource!=Rows || moreRows==null || Rows.ViewportHeight<=0)return;
            if(Rows.ScrollableHeight-Rows.VerticalOffset<210 && (args.VerticalChange>0 || args.ViewportHeightChange>0))
                AppendRows(8);
        };
    }
}