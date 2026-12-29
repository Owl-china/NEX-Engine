using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nex.Core;
using T=Nex.Core.WeatherType;
using C=Nex.Core.WeatherClimate;
namespace Nex.Tools;

sealed partial class WeatherBook
{
    internal bool HasSchedule=>Definitions.ContainsKey("Weather.Schedule/Enabled");

    // Read the draft (including virtual keys), then use the exact same selector as the game.
    internal WeatherTimetable DraftSchedule()
    {
        JsonElement Setting(string key)=>Current["Weather.Schedule/"+key].Value;
        var intervals=new WeatherIntervals(Setting("Enabled").GetBoolean(),
            Setting("FirstGapMin").GetSingle(),Setting("FirstGapMax").GetSingle(),
            Setting("GapMin").GetSingle(),Setting("GapMax").GetSingle(),
            Setting("WarningSeconds").GetInt32(),Setting("VolcanicDry").GetBoolean(),
            Setting("OpenWaterCells").GetInt32(),Setting("Companions").GetBoolean());
        var kinds=Enum.GetValues<T>();
        var data=new WeatherTiming[kinds.Length];
        foreach(var type in kinds)
        {
            string code=type.ToString(),sec="Weather."+code+"/";
            JsonElement V(string key)=>Current[sec+key].Value;
            bool clear=type==T.Clear;
            string labels=string.Join(',',V("Theaters").EnumerateArray().Select(x=>x.GetString()));
            string? ground=Profiles[code].GetProperty("surface").GetString();
            data[(int)type]=new(type,labels,V("Weight").GetInt32(),!clear && V("Warn").GetBoolean(),
                V("MinSeconds").GetSingle(),V("MaxSeconds").GetSingle(),
                clear?0:V("MinIntensity").GetSingle(),clear?0:V("MaxIntensity").GetSingle(),
                clear?0:V("StartHour").GetInt32(),clear?24:V("EndHour").GetInt32())
            {
                Enabled=clear || V("Enabled").GetBoolean(),
                Column=ground is "land" or "water",Water=ground=="water",
                DesertWeight=V("Weight.DES").GetInt32(),SnowWeight=V("Weight.SNO").GetInt32(),
                VolcanicWeight=V("Weight.VOL").GetInt32(),VolcanicAllDay=!clear && V("AllDay.VOL").GetBoolean()
            };
        }
        var pairs=new List<WeatherPair>();
        foreach(var field in Definitions.Values.Where(d=>d.Key.StartsWith("Pair.",StringComparison.Ordinal)))
        {
            var parts=field.Key.Split('.');
            pairs.Add(new(Enum.Parse<T>(field.AppliesTo.Single()),WeatherClimates.From(parts[1]),Enum.Parse<T>(parts[2]),
                Current[field.Id].Value.GetInt32()));
        }
        return new(intervals,data,pairs.ToArray());
    }

    internal string WindowLabel(WeatherTiming t)
    {
        if(t.AllDay(C.Temperate))return "全天";
        string suffix=t.VolcanicAllDay && t.Tickets(C.Volcanic)>0?" · 火山全天":"";
        return $"{t.StartHour:00}–{t.EndHour:00} 时"+(t.StartHour>t.EndHour?"（跨夜）":"")+suffix;
    }
}

internal partial class Editor
{
    int probabilityHour=14,probabilityGround,probabilityRegion;
    bool columnBusy;
    Action? refreshChance;
    static readonly C[] ForecastClimates=[C.Temperate,C.Desert,C.Snow,C.Volcanic,C.Lunar,C.Urban];

    void ProbabilityView(StackPanel host,Page page)
    {
        var title=new TextBlock{Foreground=Gold,FontWeight=FontWeights.SemiBold,FontSize=14,Margin=new(0,11,0,7),
            Text="按出现时刻试算"};
        host.Children.Add(title);
        var controls=new Grid();
        controls.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        controls.ColumnDefinitions.Add(new(){Width=new GridLength(90)});
        var climate=new ComboBox{ItemsSource=ForecastClimates.Select(c=>Book.Option("theaters",c.Code())).ToArray(),
            Height=30,SelectedIndex=probabilityRegion,Margin=new(0,0,5,0),ToolTip="试算地形"};
        var hour=new ComboBox{ItemsSource=Enumerable.Range(0,24).Select(h=>$"{h:00}:00").ToArray(),Height=30,
            SelectedIndex=probabilityHour,ToolTip="游戏内天气出现时刻"};
        Grid.SetColumn(hour,1);
        controls.Children.Add(climate);controls.Children.Add(hour);
        host.Children.Add(controls);
        var ground=new ComboBox{ItemsSource=new[]{"陆地和开阔水面","仅陆地或缺少开阔水面","仅开阔水面"},
            Height=30,SelectedIndex=probabilityGround,Margin=new(0,6,0,6),ToolTip="开阔水面按 3×3 范围和当前水格下限判断"};
        var busy=new CheckBox{Content="其他区域已有风柱",Foreground=Grey,FontSize=12,IsChecked=columnBusy,Margin=new(0,3,0,6)};
        host.Children.Add(ground);host.Children.Add(busy);
        var output=new StackPanel();
        host.Children.Add(output);
        void Update()
        {
            if(hour.SelectedIndex<0 || ground.SelectedIndex<0 || climate.SelectedIndex<0)return;
            probabilityHour=hour.SelectedIndex;probabilityGround=ground.SelectedIndex;
            probabilityRegion=climate.SelectedIndex;columnBusy=busy.IsChecked==true;
            output.Children.Clear();
            var rules=Book.DraftSchedule();
            var c=ForecastClimates[probabilityRegion];
            bool land=probabilityGround!=2,water=probabilityGround!=1;
            var rows=Enum.GetValues<T>().Select(type=>(Type:type,Tickets:rules.Weight(type,c,land,water,
                probabilityHour,!columnBusy))).Where(p=>p.Tickets>0).OrderByDescending(p=>p.Tickets).ToList();
            int sum=rows.Sum(o=>o.Tickets);
            void Note(string content,Brush color,int size=12,int top=5)=>output.Children.Add(new TextBlock{
                Text=content,TextWrapping=TextWrapping.Wrap,Foreground=color,FontSize=size,LineHeight=size+6,Margin=new(0,top,0,1)});
            if(sum==0)
            {
                Note(c==C.Lunar?"月球无大气，始终晴朗。":!rules.Settings.Enabled?"自动排程已关闭。":
                    "当前没有符合条件的候选，保持晴朗。",Gold,13);
                return;
            }
            bool single=Book.Profiles.ContainsKey(page.Code);
            var current=rows.FirstOrDefault(x=>x.Type.ToString()==page.Code);
            if(single && current.Tickets==0)
                Note(Book.WeatherName(page.Code)+" 当前不会自动出现。",Gold,13);
            Note($"共 {sum} 票    ·    {rows.Count} 种候选",Grey);
            foreach(var (type,n) in rows)
            {
                string id=type.ToString();
                var color=id==page.Code?Gold:Ink;
                var line=new DockPanel{Margin=new(0,8,0,0)};
                var chance=new TextBlock{Text=$"{100d*n/sum:0.##}%",Foreground=color,
                    FontWeight=FontWeights.SemiBold,FontSize=13,TextAlignment=TextAlignment.Right};
                DockPanel.SetDock(chance,Dock.Right);
                line.Children.Add(chance);
                line.Children.Add(new TextBlock{Text=Book.WeatherName(id)+"   "+n+" 票",Foreground=color,FontSize=13});
                output.Children.Add(line);
                if(!rules.Settings.Companions || !rules.Pairs.Any(p=>p.Main==type))continue;
                foreach(var item in Enumerable.Range(0,100).Select(i=>rules.Accompany(type,c,land,water,probabilityHour,i,!columnBusy))
                    .Where(x=>x!=T.Clear).GroupBy(x=>x))
                {
                    int p=item.Count();
                    Note($"  ＋{Book.WeatherName(item.Key.ToString())} {p}%  ·  合计 {n*(double)p/sum:0.##}%",Pale,12,1);
                }
            }
            Note("按当前编辑值计算，含尚未保存的修改。晴朗中签会延长晴天。",Grey,12,12);
            Note("＋号后为主天气出现时的伴随概率。合计为单次抽取同时出现两者的概率。",Grey);
            Note($"海龙卷需 3×3 内至少 {rules.Settings.OpenWaterCells} 格水面。同一时间全图最多一根风柱。",Grey);
        }
        climate.SelectionChanged+=(_,_)=>Update();
        hour.SelectionChanged+=(_,_)=>Update();
        ground.SelectionChanged+=(_,_)=>Update();
        busy.Click+=(_,_)=>Update();
        refreshChance=Update;
        Update();
    }
}
