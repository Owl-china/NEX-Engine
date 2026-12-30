using Nex.Tools.Weather;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace Nex.Tools;

internal partial class Editor
{
    sealed record WeatherInput(Control Input,Slider? Slider,Button Reset,Button? Pick,Action Refresh);
    static readonly Brush WeatherRed=ColorOf("Invalid"),WeatherEdge=ColorOf("WeatherEdge");
    static string WeatherNumber(double n)=>n.ToString("G8",CultureInfo.InvariantCulture);

    string WeatherRange(WeatherControl c)
    {
        var d=c.Field;
        string unit=d.Unit;
        if(!d.Writable)return "仅供参考";
        if(d.Editor=="switch")return "";
        if(d.Kind=="list")return d.Key=="Theaters"?"地形":d.Key.StartsWith("MixMembers.")?"天气":"型号";
        if(d.Kind=="choice")return "";
        if(c.Lower is double x && c.Upper is double y)
            return (d.ExclusiveMin?"> ":"")+WeatherNumber(x)+"–"+WeatherNumber(y)+" "+unit;
        if(c.Lower is double min)return (d.ExclusiveMin?"> ":"≥ ")+WeatherNumber(min)+" "+unit;
        if(c.Upper is double max)return "≤ "+WeatherNumber(max)+" "+unit;
        return unit;
    }
    string DescribeWeatherValue(WeatherField f,JsonElement value)
    {
        string v=WeatherBook.Encode(f,value);
        if(value.ValueKind==JsonValueKind.Null)return "单位自身重量";
        if(f.Editor=="switch")return v is "1" or "yes"?"开启":"关闭";
        if(f.Kind=="choice")return Book.Option("radar",v);
        if(f.Key=="Theaters")return v==""?"仅手动":string.Join("、",v.Split(',').Select(x=>Book.Option("theaters",x)));
        if(f.Key.StartsWith("MixMembers.") && !rawView)return v==""?"不伴随":string.Join("＋",v.Split(',').Select(x=>Book.WeatherName(x)));
        if(f.Kind=="list" && !rawView && v.Length>0)
        {
            var labels=WeatherChoices(f).ToDictionary(x=>x.Code,x=>x.Label,Store.Eq);
            return string.Join("、",v.Split(',').Select(k=>labels.GetValueOrDefault(k.Trim())??ObjectWord(k.Trim(),true)??k));
        }
        return v==""?"空":v;
    }
    ComboBox WeatherChoiceBox(WeatherField d)
    {
        Choice[] choices=d.Editor=="switch"?
            [new(d.Codec=="bit"?"1":"yes","开启"),new(d.Codec=="bit"?"0":"no","关闭")]:
            d.Options.Select(x=>new Choice(x,Book.Option("radar",x)+(rawView?"    "+x:""))).ToArray();
        return new ComboBox{ItemsSource=choices,SelectedValuePath="Code",SelectedValue=Book.Text(d),Height=32,FontSize=13};
    }

    void AddWeatherRow(Field field,WeatherField d)
    {
        var row=new Grid{Margin=new Thickness(20,6,9,6),MinHeight=36};
        SetFieldColumns(row,d.Key.StartsWith("MixMembers.")?212:188);
        var line=new Border{Child=row,BorderBrush=RowLine,BorderThickness=new Thickness(0,0,0,1)};
        Fields.Children.Add(line);
        var caption=new StackPanel{Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center};
        // A climate line can have six separate descriptions, one per control.
        var help=new Field(field.File,field.Section,field.Key,field.Value,field.Offset,field.Size){Caption=Book.Label(d)};
        weatherHelp.Add(help,d);RegisterGuide(help,line);
        caption.Cursor=Cursors.Hand;caption.Background=Brushes.Transparent;
        var title=new TextBlock{Text=Book.Label(d),FontSize=15,TextTrimming=TextTrimming.CharacterEllipsis};
        var sub=new TextBlock{FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,3,0,0)};
        caption.Children.Add(title);caption.Children.Add(sub);row.Children.Add(caption);
        if(trialMode&&d.Writable&&!SupportsTrial(field))caption.Children.Add(Note("仅编辑 · 未实时发送",Gold,11));
        string original=DescribeWeatherValue(d,Book.Initial[d.Id].Value);
        string fallback=d.Reset=="required"?"":DescribeWeatherValue(d,d.Default);
        string info=(d.Reserved??d.Description)+"    原值 "+original+(fallback.Length>0?"    默认 "+fallback:"");
        if(preview)caption.Children.Add(new TextBlock{Text="原值   "+original,Foreground=Gold,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis});
        var reset=ResetButton("撤销本项改动，恢复至 "+original);
        Grid.SetColumn(reset,2);row.Children.Add(reset);
        var controls=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(controls,1);row.Children.Add(controls);
        TextBox? box=null;
        Control input;
        if(d.Kind is "boolean" or "choice" || d.Editor=="switch")input=WeatherChoiceBox(d);
        else input=box=new TextBox{Text=Book.Text(d),Height=32,FontSize=13,FontFamily=new FontFamily("Consolas, Microsoft YaHei UI")};
        Button? pick=null;
        Slider? slider=null;
        if(d.Kind=="list")
        {
            pick=new Button{Content="⋯",Height=32,Width=33,FontSize=16,Padding=new Thickness(0),Margin=new Thickness(6,0,0,0),ToolTip="勾选或取消多个选项"};
            DockPanel.SetDock(pick,Dock.Right);controls.Children.Add(pick);
            pick.Click+=(_,_)=>OpenWeatherList(d,box!,pick);
        }
        if(d.Editor=="slider" && Book.Current[d.Id] is {Lower:not null,Upper:not null})
        {
            slider=new Slider{Style=(Style)FindResource("WeatherSlider"),Width=99,Height=32,Margin=new Thickness(0,0,10,0),
                SmallChange=d.SuggestedStep??1,LargeChange=(d.SuggestedStep??1)*5,IsMoveToPointEnabled=true};
            DockPanel.SetDock(slider,Dock.Left);controls.Children.Add(slider);
        }
        if(!rawView && box!=null && (d.Kind=="list" || d.Codec=="weight"))
        {
            var host=new Grid();
            host.Children.Add(box);
            var label=new TextBlock{Foreground=Ink,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13};
            var cover=new Border{Background=Deep,Margin=new Thickness(3,4,3,4),Padding=new Thickness(7,0,7,0),Child=label,IsHitTestVisible=false};
            host.Children.Add(cover);
            void Localize()
            {
                label.Text=DescribeWeatherValue(d,Book.Current[d.Id].Value);
                cover.Visibility=box.IsKeyboardFocusWithin||box.Text==label.Text||weatherInvalid.Contains(d.Id)?Visibility.Collapsed:Visibility.Visible;
            }
            box.IsKeyboardFocusWithinChanged+=(_,_)=>Localize();
            box.TextChanged+=(_,_)=>Dispatcher.InvokeAsync(()=>{if(weatherInputs.TryGetValue(d.Id,out var entry)&&entry.Input==box)Localize();});
            Localize();
            controls.Children.Add(host);
        }
        else controls.Children.Add(input);
        System.Windows.Automation.AutomationProperties.SetName(input,Book.Label(d));
        System.Windows.Controls.Primitives.ToggleButton? toggle=null;
        if(!rawView&&d.Editor=="switch"&&input is ComboBox switchBox)
        {
            toggle=SwitchInput(switchBox,Book.Label(d),d.Codec=="bit"?"1":"yes",d.Codec=="bit"?"0":"no");
            controls.Children.Add(toggle);
        }
        bool syncing=false;
        bool Active()=>!syncing && !loading && weatherInputs.TryGetValue(d.Id,out var live) && live.Input==input;
        void Explain()
        {
            if(!Active())return;
            Inspect(field);
            ExplainField(help);
            SourceTitle.Text=rawView?field.File.Name+"   /   "+d.Id:SourceName(field.File.Name)+"   /   "+Book.Label(d);
            SourceTitle.ToolTip=d.File+"\n"+d.Id+"\n"+d.Reader;
            Tip.Text=weatherInvalid.Contains(d.Id)?input.ToolTip?.ToString()??info:info;
            Tip.ToolTip=Tip.Text;
        }
        void RefreshRow()
        {
            var c=Book.Control(d.Id);
            bool bad=weatherInvalid.Contains(d.Id),changed=!WeatherBook.Same(d,c.Value,Book.Initial[d.Id].Value);
            string blocked=c.Available || !d.Writable?"":Book.Gates(d);
            string range=WeatherRange(c);
            string key=d.ComponentName??d.Key;
            string detail=blocked.Length>0?"需开启 "+blocked:range;
            string hint=d.Id+"\n"+info+"\n"+detail+"\n"+d.File;
            caption.ToolTip=hint;
            if(!bad)input.ToolTip=hint;
            title.Foreground=c.Available?Ink:Grey;
            sub.Text=(rawView?key+"    ·    ":"")+detail+(field.Present?"":"    ·    继承");
            sub.Foreground=!d.Writable?Blue:changed?Gold:Grey;
            input.IsEnabled=c.Available||bad;
            input.BorderBrush=bad?WeatherRed:changed?Gold:WeatherEdge;
            reset.IsEnabled=bad || changed || (field.Changed && field.RestorePresence!=null);
            SetResetState(reset,reset.IsEnabled);
            sub.Visibility=ShowIf(!string.IsNullOrWhiteSpace(sub.Text));
            input.Opacity=c.Available||bad?1:.55;
            if(pick!=null)pick.IsEnabled=input.IsEnabled;
            if(slider==null)return;
            syncing=true;
            try
            {
                slider.Minimum=c.Lower!.Value;slider.Maximum=c.Upper!.Value;
                bool numeric=c.Value.ValueKind==JsonValueKind.Number;
                slider.Value=numeric?c.Value.GetDouble():slider.Minimum;
                slider.IsEnabled=c.Available && slider.Maximum>slider.Minimum;
                slider.Opacity=slider.IsEnabled && numeric?1:.4;
                slider.ToolTip=DescribeWeatherValue(d,c.Value)+"    ·    "+range;
            }
            finally{syncing=false;}
        }
        void ShowValue()
        {
            syncing=true;
            try
            {
                if(box!=null)box.Text=Book.Text(d);
                else ((ComboBox)input).SelectedValue=Book.Text(d);
            }
            finally{syncing=false;}
        }
        void Edit(string raw,bool normalize=false)
        {
            if(!Active() || !d.Writable)return;
            try
            {
                WeatherEdit(Book.Label(d),()=>Book.Set(d.Id,raw),field);
                weatherInvalid.Remove(d.Id);
                if(activeHelp==help)ExplainField(help,true);
                if(normalize)ShowValue();
                if(spans.TryGetValue(field,out var span))span.Update(this,field);
                foreach(var id in Book.Affected(d.Id))if(weatherInputs.TryGetValue(id,out var view))view.Refresh();
                if(d.Section=="Weather.Schedule" || d.Group is "自动排程" or "地形票数" or "伴随天气" ||
                    d.Key is "Enabled" or "Weight" or "Warn" or "Theaters" or "MinSeconds" or "MaxSeconds")RefreshWeatherSummary();
                UpdateWeatherUndo();
                Tip.Text=info;Tip.ToolTip=info;
            }
            catch(Exception ex) when(ex is ArgumentException or InvalidDataException or FormatException or OverflowException)
            {
                weatherInvalid.Add(d.Id);
                Tip.Text=ex.Message+"    "+WeatherRange(Book.Control(d.Id))+"    Esc 取消本次输入";
                input.ToolTip=Tip.ToolTip=Tip.Text;GuideError(help,Tip.Text);
                RefreshRow();
            }
            Summary();
        }
        void Cancel()
        {
            weatherInvalid.Remove(d.Id);
            if(activeHelp==help)ExplainField(help,true);
            ShowValue();RefreshRow();Summary();Explain();
        }
        row.GotKeyboardFocus+=(_,_)=>Explain();
        caption.MouseLeftButtonDown+=(_,_)=>{ToggleGuide(help);if(input.IsEnabled)(toggle as Control??input).Focus();Explain();};
        reset.Click+=(_,_)=>Edit(WeatherBook.Encode(d,Book.Initial[d.Id].Value),true);
        input.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape && Active())
            {
                if(!weatherInvalid.Contains(d.Id))Edit(WeatherBook.Encode(d,Book.Initial[d.Id].Value),true);
                Cancel();e.Handled=true;
            }
            if(e.Key==Key.Enter && box!=null && Active() && !weatherInvalid.Contains(d.Id)){ShowValue();box.SelectAll();e.Handled=true;}
        };
        if(box!=null)
        {
            box.TextChanged+=(_,_)=>Edit(box.Text);
            box.LostKeyboardFocus+=(_,_)=>{if(Active() && !weatherInvalid.Contains(d.Id))ShowValue();};
        }
        else if(input is ComboBox combo)
            combo.SelectionChanged+=(_,_)=>{if(combo.SelectedValue is string code)Edit(code);};
        if(slider!=null)slider.ValueChanged+=(_,e)=>{
            if(!Active())return;
            double step=d.SuggestedStep??1;
            double value=Math.Clamp(Math.Round(e.NewValue/step,MidpointRounding.AwayFromZero)*step,slider.Minimum,slider.Maximum);
            Edit(WeatherNumber(value),true);
        };
        if(d.Writable)
        {
            var menu=new ContextMenu();
            if(box!=null)
            {
                menu.Items.Add(new MenuItem{Header="复制",Command=ApplicationCommands.Copy,CommandTarget=box});
                menu.Items.Add(new MenuItem{Header="粘贴",Command=ApplicationCommands.Paste,CommandTarget=box});
                menu.Items.Add(new Separator());
            }
            if(fallback.Length>0)
            {
                var restore=new MenuItem{Header="恢复默认    "+fallback};
                restore.Click+=(_,_)=>Edit(WeatherBook.Encode(d,d.Default),true);menu.Items.Add(restore);
            }
            var revert=new MenuItem{Header="撤销本项改动"};
            revert.Click+=(_,_)=>Edit(WeatherBook.Encode(d,Book.Initial[d.Id].Value),true);
            menu.Items.Add(revert);
            if(RulesForWeight(d) is {} actor)
            {
                var jump=new MenuItem{Header="查看单位规则    "+actor.Display};
                jump.Click+=(_,_)=>{if(CanLeave()){showLinks=true;Navigate(actor);}};
                menu.Items.Add(new Separator());menu.Items.Add(jump);
            }
            input.ContextMenu=caption.ContextMenu=menu;
            if(toggle!=null)toggle.ContextMenu=menu;
        }
        weatherInputs.Add(d.Id,new(input,slider,reset,pick,RefreshRow));
        RefreshRow();
    }
}
