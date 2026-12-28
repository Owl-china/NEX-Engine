using Nex.Tools.Weather;
using System.Windows;
using System.Windows.Controls;
namespace Nex.Tools;

internal partial class Editor
{
    Page? RulesForWeight(WeatherField d)
    {
        if(d.Codec!="weight" || !d.Writable)return null;
        var actor=data.Index.RuntimeActor(d.Key);
        if(d.Section=="Weather.Weight.Vehicle")return actor?.Group is "载具" or "海军" or "飞机"?actor:null;
        return actor?.Group=="步兵"?actor:null;
    }

    WeatherField? WeightForRules(Page? actor)
    {
        if(actor?.Module!="Rules" || actor.Group is not ("步兵" or "载具" or "海军" or "飞机") || data.Weather==null)return null;
        // Use the same runtime mapping as AI. MTNK maps to gtnk while APOC maps to mtnk.
        return Book.Definitions.Values.FirstOrDefault(f=>f.Codec=="weight" && RulesForWeight(f)==actor);
    }

    void DrawWeightLink(WeatherField weight)
    {
        var panel=new StackPanel();
        var name="抗风重量    "+DescribeWeatherValue(weight,Book.Current[weight.Id].Value);
        panel.Children.Add(new TextBlock{Text=name,Foreground=Pale,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(new TextBlock{Text="天气   /   "+(rawView?weight.Key:weight.Label)+"    ↗",Foreground=Grey,FontSize=12,Margin=new Thickness(0,4,0,0)});
        var button=new Button{Tag=weight.Id,Content=panel,HorizontalContentAlignment=HorizontalAlignment.Left,
            Padding=new Thickness(10,9,10,9),Margin=new Thickness(2,3,5,8),ToolTip=weight.Label+"\n"+weight.Description};
        button.Click+=(_,_)=>{
            if(!CanLeave())return;
            var target=Book.Pages.Single(p=>p.Group==WeatherBook.Weights && p.Fields.Contains(Book.SourceOf(weight.Id)));
            Navigate(target);
            WeatherScope.SelectedIndex=0;
            Filter.Text=weight.Id;
        };
        Nodes.Children.Add(button);
    }
}
