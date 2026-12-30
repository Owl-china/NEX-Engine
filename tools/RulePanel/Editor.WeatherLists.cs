using Nex.Tools.Weather;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace Nex.Tools;

internal partial class Editor
{
    IEnumerable<Choice> WeatherChoices(WeatherField d)
    {
        if(d.Key.StartsWith("MixMembers."))return d.Options.Select(x=>new Choice(x,Book.WeatherName(x)+(rawView?"    "+x:"")));
        if(d.Options.Length>0)return d.Options.Select(x=>new Choice(x,Book.Option("theaters",x)+(rawView?"    "+x:"")));
        bool vehicle=d.Key=="CrashTypes";
        var names=Book.Definitions.Values.Where(f=>f.Codec=="weight" && f.Writable &&
            vehicle==(f.Section=="Weather.Weight.Vehicle")).DistinctBy(f=>f.Key,Store.Eq);
        // Keep custom profile/type names that have no matching Weight record.
        return names.Select(f=>new Choice(f.Key,f.Label+(rawView?"    "+f.Key:""))).OrderBy(x=>x.Label);
    }
    ContextMenu MakeWeatherList(WeatherField d,TextBox box)
    {
        var selected=Book.Current[d.Id].Value.EnumerateArray().Select(v=>v.GetString()!).ToList();
        var popup=new ContextMenu{MaxHeight=410};
        var all=WeatherChoices(d).ToList();
        var custom=selected.Where(v=>!all.Any(c=>Store.Eq.Equals(c.Code,v))).Select(v=>new Choice(v,v+"    自定义"));
        foreach(var option in custom.Concat(all).OrderByDescending(x=>selected.Contains(x.Code,Store.Eq)))
        {
            var item=new MenuItem{Header=option.Label,Tag=option.Code,IsCheckable=true,StaysOpenOnClick=true,
                IsChecked=selected.Contains(option.Code,Store.Eq)};
            item.Click+=(_,_)=>{
                selected.RemoveAll(code=>Store.Eq.Equals(code,option.Code));
                if(item.IsChecked)selected.Add(option.Code);
                box.Text=string.Join(',',selected);
            };
            popup.Items.Add(item);
        }
        return popup;
    }
    void OpenWeatherList(WeatherField d,TextBox box,Button anchor)
    {
        var popup=MakeWeatherList(d,box);
        popup.Placement=PlacementMode.Bottom;
        popup.PlacementTarget=anchor;
        popup.IsOpen=true;
    }
}
