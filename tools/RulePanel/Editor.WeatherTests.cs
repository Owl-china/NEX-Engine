using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
namespace Nex.Tools;

internal partial class Editor
{
    void TestWeatherUi(Action<string,int,int> shot)
    {
        static void Check(bool ok,string msg){if(!ok)throw new InvalidDataException("Weather UI "+msg);}
        static void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Scope(string name)=>WeatherScope.SelectedItem=WeatherScope.Items.Cast<Choice>().Single(c=>c.Code==name);
        void Go(string name)=>Objects.SelectedItem=Book.Pages.Single(p=>p.Code==name);
        var preset=Book.Export();
        const string V="Weather.Tornado/",H=V+"HelicopterRecoveryChance",Crash=V+"AircraftCrash";
        Book.Import("""{"Weather.Tornado/Enabled":true,"Weather.Tornado/Interaction":true,"Weather.Tornado/Aircraft":true,"Weather.Tornado/AircraftCrash":true}""");
        Press(WeatherNav);
        Check(module=="Weather" && Heading.Text=="龙卷风" && WeatherBar.Visibility==Visibility.Visible && weatherInputs.ContainsKey(V+"Enabled"),"进入天气");
        TestHover();
        shot("weather",1366,840);
        Check(weatherInputs[V+"MinSeconds"].Slider!.Maximum==Book.Current[V+"MaxSeconds"].Value.GetDouble()
            && weatherInputs[V+"MaxSeconds"].Slider!.Minimum==Book.Current[V+"MinSeconds"].Value.GetDouble(),"双向约束");
        var theaters=weatherInputs[V+"Theaters"];
        var menu=MakeWeatherList(Book.Definitions[V+"Theaters"],(TextBox)theaters.Input);
        var option=(MenuItem)menu.Items[0];
        bool has=option.IsChecked;
        option.IsChecked=!has;
        option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(Book.Current[V+"Theaters"].Value.EnumerateArray().Any(v=>v.GetString()==option.Tag?.ToString())!=has,"剧场勾选");
        Press(theaters.Reset);
        Check(!Book.SourceOf(V+"Theaters").Changed,"剧场撤销");
        Scope("飞行器");
        var chance=weatherInputs[H];
        var value=(TextBox)chance.Input;
        string old=value.Text;
        value.Text="101";
        Check(!CanLeave() && !Search.IsEnabled && Book.Text(Book.Definitions[H])==old,"不合法输入");
        value.Text=old=="36"?"34":"36";
        Check(CanLeave() && Book.SourceOf(H).Changed && chance.Slider!.Value==double.Parse(value.Text),"手动输入");
        chance.Slider!.Value=old=="45"?47:45;
        Check(spans[Book.SourceOf(H)].Text==value.Text && value.Text==WeatherNumber(chance.Slider.Value),"滑杆与 INI 同步");
        shot("weather-air-edit",1366,840);
        Press(chance.Reset);
        Check(!Book.SourceOf(H).Changed && value.Text==old,"单项还原");
        var lost=(ComboBox)weatherInputs[Crash].Input;
        lost.SelectedValue="no";
        Check(!value.IsEnabled && !chance.Slider.IsEnabled && value.Text==old,"父项关闭保留子项");
        lost.SelectedValue="yes";
        Check(value.IsEnabled && value.Text==old,"子项恢复");
        Filter.Text="复飞";
        Check(weatherInputs.ContainsKey(H),"属性筛选");
        Filter.Clear();
        Press(LinkTab);
        ExplainField(weatherHelp.Single(pair=>pair.Value.Id==H).Key);
        Check(HelpExample.Text.Contains("60%"),"复飞率案例");
        shot("weather-air",1366,840);
        var tabs=(ComboBox)Nodes.Children[0];
        for(int i=1;i<4;i++)tabs.SelectedIndex=i;
        tabs.SelectedIndex=0;
        Scope("动物");
        Check(!weatherInputs[V+"AnimalHealth"].Input.IsEnabled,"保留项");
        Book.Import(preset);
        foreach(var w in Book.Current.Weather)
        {
            Go(w.Id);
            Check(Heading.Text==w.Label && weatherInputs.Count>0,"天气目录 "+w.Id);
            Scope(WeatherBook.All);
            Check(current.Count==Book.Pages.Single(p=>p.Code==w.Id).Fields.Count,"天气适用范围 "+w.Id);
        }
        Go("Rain");shot("weather-rain",1260,810);
        Press(LinkTab);
        Go("ElectromagneticStorm");shot("weather-em",940,620);
        Search.Text="shad";
        const string heli="Weather.Weight.Vehicle/shad";
        Check((Objects.SelectedItem as Page)?.Group==WeatherBook.Weights && weatherInputs.ContainsKey(heli),"定位机体重量");
        shot("weather-weight",1150,710);
        Search.Clear();
        Go("View");
        const string lens="Weather.View/LensStrength";
        var fx=Book.SourceOf(lens);
        var focus=Book.Text(Book.Definitions[lens])=="0.84"?"0.83":"0.84";
        ((TextBox)weatherInputs[lens].Input).Text=focus;
        Check(fx.Value==focus,"镜头编辑");
        var shared=data.Pages.First(p=>!p.WeatherPage && p.Fields.Contains(fx));
        Switch(shared.Module,shared);
        Filter.Text="LensStrength";
        Check(((TextBox)weatherInputs[lens].Input).Text==focus,"跨栏共享字段");
        string previous=Book.Export();
        Switch("Weather");
        ApplyWeatherPreset(preset);
        Check(Book.CanUndoPreset && WeatherUndoBar.Visibility==Visibility.Visible && !data.Changes.Any(),"导入可撤销");
        Press(WeatherUndoButton);
        Check(Book.Export()==previous && fx.Value==focus && !Book.CanUndoPreset,"撤回导入并保留之前的改动");
        Book.Reset(lens);
        Switch("Weather");
        Go("Rain");
        const string steam="climate/Weather/Rain/Steam",arc="climate/Weather/Rain/Arc";
        double a=Book.Current[steam].Value.GetDouble()==.62?.63:.62;
        double b=Book.Current[arc].Value.GetDouble()==.24?.25:.24;
        int n=ApplyWeatherPreset(JsonSerializer.Serialize(new Dictionary<string,double>{{steam,a},{arc,b}}));
        Check(n==2 && preview && current.Count==1 && weatherInputs.Count==2 && spans.Count==1,"六分量改动预览");
        shot("weather-changes",1250,750);
        Press(weatherInputs[steam].Reset);
        Check(Book.Current[arc].Value.GetDouble()==b && Book.SourceOf(arc).Changed,"分量单独撤销");
        Press(weatherInputs[arc].Reset);
        Check(!data.Changes.Any() && preset==Book.Export(),"全部撤销");
        Press(Review);
        var tank=data.Index.Get("载具","MTNK")!;
        var apocalypse=data.Index.Get("载具","APOC")!;
        Check(WeightForRules(tank)?.Key=="gtnk" && WeightForRules(apocalypse)?.Key=="mtnk","单位型号映射");
        showLinks=true;
        Switch("Rules",apocalypse);
        const string weight="Weather.Weight.Vehicle/mtnk";
        shot("weather-related",1180,760);
        var button=Nodes.Children.OfType<Button>().Single(b=>b.Tag as string==weight);
        Press(button);
        Check(module=="Weather" && weatherInputs.Count==1 && weatherInputs.ContainsKey(weight),"抗风重量入口");
        Press(WeatherBack);
        Check(Objects.SelectedItem as Page==apocalypse,"返回原单位");
        showLinks=false;
        Switch("Rules");
    }
}
