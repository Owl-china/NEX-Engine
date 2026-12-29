using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Nex.Tools;

internal partial class Editor
{
    int weatherInfoIndex;
    void DrawWeatherInfo(Page? page)
    {
        refreshChance=null;
        bool open=showWeatherInfo && page!=null;
        LinkTools.Visibility=Visibility.Collapsed;
        Links.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        CodeScroll.Visibility=open?Visibility.Collapsed:Visibility.Visible;
        PaneTitle.Text=open?"天气资料":"配置预览";
        LinkTab.IsEnabled=page!=null;
        LinkTab.Content=open?"预览":"资料";
        LinkTab.ToolTip=open?"返回正在编辑的配置":"查看天气档案、画质、局内操作与代码参考";
        LinkTab.Foreground=open?Gold:Ink;
        CopyCode.ToolTip="复制当前范围的配置语句，共用行仅保留一份";
        int count=current.Sum(pair=>pair.F.Weather?.Parts.Length??1);
        PreviewTitle.Text=open?"目录快照    /    只读":$"{count} 项参数    /    {current.Count} 行配置";
        Nodes.Children.Clear();
        if(!open)return;
        string[] labels=Book.HasSchedule?["当前页说明","画质与预算","局内操作","代码参考","天气概率试算"]:
            ["当前页说明","画质与预算","局内操作","代码参考"];
        if(weatherInfoIndex>=labels.Length)weatherInfoIndex=0;
        var tabs=new ComboBox{ItemsSource=labels,SelectedIndex=weatherInfoIndex,
            Height=32,FontSize=13,Margin=new Thickness(2,13,5,0)};
        Nodes.Children.Add(tabs);
        var body=new StackPanel{Margin=new Thickness(3,0,5,6)};
        Nodes.Children.Add(body);
        void Detail()
        {
            body.Children.Clear();
            refreshChance=null;
            PreviewTitle.Text=weatherInfoIndex==4?"当前编辑值    /    实时试算":"目录快照    /    只读";
            if(weatherInfoIndex==4 && page!=null)
            {
                ProbabilityView(body,page);
                return;
            }
            void Text(string message,Brush ink,double size=12,int top=5)
            {
                body.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Foreground=ink,FontSize=size,
                    Margin=new Thickness(0,top,0,0),LineHeight=size+7});
            }
            void Section(string name)
            {
                body.Children.Add(new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=Line,Margin=new Thickness(0,12,0,6),Padding=new Thickness(0,9,0,1),
                    Child=new TextBlock{Text=name,Foreground=Gold,FontWeight=FontWeights.SemiBold,FontSize=14,TextWrapping=TextWrapping.Wrap}});
            }
            void Pair(string label,string value,string? tip=null)
            {
                var line=new DockPanel{Margin=new Thickness(0,3,0,3),ToolTip=tip};
                line.Children.Add(new TextBlock{Text=label,Foreground=Grey,FontSize=12,Width=102,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,8,0)});
                line.Children.Add(new TextBlock{Text=value,Foreground=Ink,FontSize=12,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Right});
                body.Children.Add(line);
            }
            var root=Book.Current.Root;
            static string S(JsonElement p,string key)=>p.GetProperty(key).ToString();
            static string Yes(JsonElement p,string key)=>p.GetProperty(key).GetBoolean()?"开":"关";
            static string List(JsonElement p,string key)=>string.Join(" / ",p.GetProperty(key).EnumerateArray().Select(x=>x.ToString()));
            if(weatherInfoIndex==0)
            {
                if(page==null)return;
                if(Book.HasSchedule)
                {
                    var calculate=new Button{Content="按地形和时间试算概率",Height=31,Margin=new(0,9,0,1)};
                    calculate.Click+=(_,_)=>tabs.SelectedIndex=4;
                    body.Children.Add(calculate);
                }
                Text("下方资料为导出快照。试算使用当前编辑值。",Grey,12,9);
                if(Book.Profiles.TryGetValue(page.Code,out var p))
                {
                    Section(rawView?page.Display+"    /    "+page.Code:page.Display);
                    Pair("允许落点",Book.Option("surface",S(p,"surface")));
                    if(rawView)Pair("启动用名称",List(p,"cliNames"));
                    Pair("命令行强度",S(p,"cliIntensity"));
                    if(S(p,"buttonIntensity")!="")Pair("按钮强度",S(p,"buttonIntensity"));
                    if(S(p,"minSeconds")!="")
                    {
                        Pair("自动持续",S(p,"minSeconds")+"–"+S(p,"maxSeconds")+" 秒");
                        if(page.Code!="Clear")
                        {
                            Pair("自动强度",S(p,"minIntensity")+"–"+S(p,"maxIntensity"));
                            Pair("极端天气预警",Yes(p,"warn"));
                        }
                    }
                    Pair("视野惩罚",S(p,"sightPenalty"));
                    Pair("飞行受风系数",S(p,"flightWindFactor"),"风柱卷入、抛落另有独立的交互参数。");
                    Pair("雷达模式",Book.Option("radar",S(p,"radarMode")));
                    Pair("目标海况",S(p,"waveTarget"));
                    Pair("镜头湿度",S(p,"lensMoisture"));
                    foreach(var (key,name) in new[]{("rainDensity","雨线密度"),("rainSpeed","雨速"),("rainImpacts","雨滴落点"),("snowDensity","雪花密度")})
                        if(S(p,key)!="")Pair(name,S(p,key));
                    Section("声光与环境");
                    Pair("环境光红绿蓝",List(p,"ambientRgb"));
                    foreach(var sound in p.GetProperty("soundLayers").EnumerateArray())
                    {
                        string key=S(sound,"key");
                        Pair(rawView?key:key switch{
                            "crickets"=>"虫鸣","dry-air"=>"干燥气流","grit"=>"砂砾","hail"=>"冰雹","magnetic"=>"电磁干扰",
                            "meadow"=>"草地环境","mist"=>"雾气","sizzle"=>"滋响","snow"=>"落雪","wind-blizzard"=>"暴雪风声",
                            "wind-breeze"=>"微风","wind-sand"=>"风沙","wind-storm"=>"风暴",
                            _ when key.StartsWith("rain")=>"雨声 "+key[4..],_=>key},S(sound,"volume"),key);
                    }
                    if(Book.Surfaces.TryGetValue(page.Code,out var surface))
                    {
                        Section("满强度地表采样");
                        Pair("每秒增湿",S(surface,"wetGain"));
                        Pair("每秒积雪",S(surface,"snowGain"));
                        Pair("每秒融雪",S(surface,"melt"));
                        Pair("昼 / 夜干燥",S(surface,"dayLoss")+" / "+S(surface,"nightLoss"));
                        Pair("10 秒水位",S(surface,"pool10"));
                        Pair("30 秒水位",S(surface,"pool30"));
                        Pair("60 秒水位",S(surface,"pool60"));
                        Pair("地表反射",Yes(surface,"reflected"));
                    }
                }
                else
                {
                    Section(page.Display);
                    Text(page.Group switch{
                        WeatherBook.Weights=>"数值越大越难卷起。按机体或单位实际使用的型号匹配。右键选择“恢复默认”可沿用单位自身重量，常规碰撞质量不变。",
                        WeatherBook.Linked=>"这里会修改场景或坠机配置。火山响应按天气拆分显示，同一行的六个值会一起写回。",
                        _=>"此处是多个天气共用的设置。从任意入口修改都会同步到相关天气。"
                    },Ink,13);
                    foreach(var group in Book.For(page).GroupBy(WeatherBook.Group))
                        Pair(group.Key,group.Count(f=>f.Writable)+" 项可调");
                }
                Section("配置来源");
                foreach(string file in Book.For(page).Select(d=>d.File).Distinct())Text(rawView?file:SourceName(System.IO.Path.GetFileName(file)),Pale);
                Text("自动排程包含在 Beta 规则中。导出预设只保存文件。",Grey);
            }
            else if(weatherInfoIndex==1)
            {
                foreach(var p in root.GetProperty("quality").EnumerateArray())
                {
                    Section(rawView?S(p,"level"):Book.Option("quality",S(p,"level")));
                    Pair("粒子比例",S(p,"particlePercent")+"%");
                    Pair("镜头水滴上限",S(p,"lensDropLimit"));
                    Pair("极光 / 风柱采样",S(p,"auroraSamples")+" / "+S(p,"columnSamples"));
                    Pair("雨 / 雪 / 阵风",S(p,"drops")+" / "+S(p,"flakes")+" / "+S(p,"gusts"));
                    Pair("风纹数量 / 细节",S(p,"windShedCount")+" / "+S(p,"windTrailDetail"));
                    Pair("云影 / 穿云光",Yes(p,"cloudShadows")+" / "+Yes(p,"lightShafts"));
                    Pair("云层明暗 / 细节",Yes(p,"cloudRelief")+" / "+Yes(p,"cloudDetail"));
                }
            }
            else if(weatherInfoIndex==2)
            {
                Text("以下是局内控制方式，自动排程使用游戏时钟。",Grey,12,12);
                foreach(var entry in root.GetProperty("runtime").EnumerateArray())
                {
                    Section(S(entry,"label"));
                    Text(S(entry,"description"),Ink);
                    if(S(entry,"min")!="")Pair("范围",S(entry,"min")+"–"+S(entry,"max")+" "+S(entry,"unit"));
                    Text(S(entry,"binding"),Pale);
                }
            }
            else
            {
                Text("这些数值由引擎代码控制，不能写入配置。悬停查看来源。",Grey,12,12);
                foreach(var group in root.GetProperty("codeReferences").EnumerateArray().GroupBy(p=>S(p,"group")))
                {
                    Section(group.Key);
                    foreach(var p in group)Pair(S(p,"label"),S(p,"value")+" "+S(p,"unit"),S(p,"id")+"\n"+S(p,"reader"));
                }
            }
        }
        tabs.SelectionChanged+=(_,_)=>{if(tabs.SelectedIndex>=0){weatherInfoIndex=tabs.SelectedIndex;Detail();}};
        Detail();
        LinkScroll.ScrollToTop();
    }
}
