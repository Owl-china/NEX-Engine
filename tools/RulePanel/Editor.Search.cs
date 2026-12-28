using System.Diagnostics;
using System.Text;
using System.Windows.Threading;

namespace Nex.Tools;
internal partial class Editor
{
    readonly Dictionary<Page,string> searchText=new(ReferenceEqualityComparer.Instance);
    string SearchText(Page page)
    {
        if(searchText.TryGetValue(page,out var text))return text;
        var buffer=new StringBuilder();
        foreach(var f in page.Fields)
        {
            buffer.Append(f.Section).Append('\n').Append(f.Key).Append('\n').Append(Caption(f)).Append('\n')
                .Append(f.Hint).Append('\n').Append(f.Value).Append('\n');
            var translated=Show(f,f.Value);
            if(translated!=f.Value)buffer.Append(translated).Append('\n');
        }
        return searchText[page]=buffer.ToString();
    }
    void SetUpSearch()
    {
        searchText.Clear();
        foreach(var file in data.Files)file.Edited=field=>{
            data.Index.Invalidate(field);
            if(field.Section is "NexUnitTypes" or "NexSiteTypes")searchText.Clear();
            else if(data.Index.Owner(field) is {} owner)searchText.Remove(owner);
        };
        WarmSearch();
    }
    void WarmSearch()
    {
        // Build between input events on the UI thread. Edits can invalidate
        // one page at a time without taking a second snapshot of the model.
        var source=data;
        bool raw=rawView;
        int next=0;
        void Slice()
        {
            if(!ReferenceEquals(source,data)||raw!=rawView||!IsLoaded)return;
            long start=Stopwatch.GetTimestamp();
            while(next<source.Pages.Count)
            {
                var page=source.Pages[next++];
                if(!page.WeatherPage)SearchText(page);
                if(Stopwatch.GetElapsedTime(start).TotalMilliseconds>=4)
                {
                    Dispatcher.InvokeAsync(Slice,DispatcherPriority.ContextIdle);
                    break;
                }
            }
        }
        Dispatcher.InvokeAsync(Slice,DispatcherPriority.ContextIdle);
    }
}