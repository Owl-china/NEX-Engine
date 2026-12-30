using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;

namespace Nex.Tools;
internal partial class Editor
{
    void EnhanceRow(Field f,Control input,Border line,Grid row,StackPanel label)
    {
        var fav=new TextBlock{Text="★  常用",FontSize=11,Foreground=Gold};
        label.Children.Add(fav);
        void RefreshStar()=>fav.Visibility=library.Pins.Contains(f.Key)?Visibility.Visible:Visibility.Collapsed;
        RefreshStar();
        line.ContextMenuOpening+=(_,e)=>{
            e.Handled=true;
            var m=new ContextMenu{PlacementTarget=line,Placement=PlacementMode.MousePoint};
            m.Items.Add(Item(library.Pins.Contains(f.Key)?"取消收藏此参数":"收藏此参数",()=>{
                if(!library.Pins.Add(f.Key))library.Pins.Remove(f.Key);
                RefreshStar();if(pinsOnly)Render();
            }));
            m.Items.Add(Item("锁定 / 解锁说明",()=>ToggleGuide(f)));
            m.Items.Add(Item("复制配置语句",()=>RunAction(()=>Clipboard.SetText(f.Key+"="+f.Value))));
            m.IsOpen=true;
        };
        line.ContextMenu=new ContextMenu();
        label.ToolTip=label.ToolTip+"\n右键收藏参数或复制语句";
        void Extra(Button b)
        {
            b.Width=32;b.Height=32;b.Margin=new Thickness(0);b.Padding=new Thickness(0);
            b.HorizontalAlignment=HorizontalAlignment.Right;b.Foreground=Blue;
            foreach(FrameworkElement x in row.Children)if(Grid.GetColumn(x)==1)x.Margin=new Thickness(0,0,36,0);
            Grid.SetColumn(b,1);row.Children.Add(b);
        }
        if(input is ComboBox combo)
        {
            if(f.Boolean&&f.Choices().Contains(f.Value,Store.Eq)&&!rawView&&combo.Items.Cast<Choice>().All(c=>f.Choices().Contains(c.Code,Store.Eq)))
            {
                combo.Visibility=Visibility.Collapsed;
                var toggle=Tool("",()=>{combo.SelectedValue=f.Choices()[Store.Eq.Equals(f.Value,f.Choices()[0])?1:0];});
                toggle.Height=33;Grid.SetColumn(toggle,1);row.Children.Add(toggle);
                void Refresh()
                {
                    bool on=Store.Eq.Equals(f.Value,f.Choices()[0]);
                    toggle.Foreground=on?Pale:Grey;toggle.BorderBrush=f.Changed?Gold:Line;
                    toggle.Background=on?ColorOf("#193934"):Deep;toggle.Content=on?"●   已开启":"○   已关闭";
                }
                combo.SelectionChanged+=(_,_)=>Refresh();toggle.GotKeyboardFocus+=(_,_)=>Inspect(f);Refresh();
            }
            else if(combo.Items.Count>12)
            {
                var b=Tool("⌕",()=>Choose(f,combo));b.ToolTip="按中文、代号或使用者查找";b.FontSize=21;Extra(b);
            }
            return;
        }
        if(input is not TextBox box||Catalog.IsRoster(f))return;
        bool rgb=ColorTriplet(f);
        if(rgb||f.Vector)
        {
            var b=Tool(rgb?"■":"…",()=>Components(f,box,rgb));b.ToolTip=rgb?"混合红、绿、蓝三色":"分别编辑前、左、高";
            Extra(b);
            if(rgb)
            {
                b.FontSize=20;
                void Tint(){var v=f.Value.Split(',');if(v.Length==3&&v.All(x=>byte.TryParse(x,out _)))b.Foreground=new SolidColorBrush(Color.FromRgb(byte.Parse(v[0]),byte.Parse(v[1]),byte.Parse(v[2])));}
                Tint();box.TextChanged+=(_,_)=>Tint();
            }
            return;
        }
        if(!Numeric(f.Original,out var start)&&!f.Minimum.HasValue)return;
        box.ToolTip=box.ToolTip+"\n↑ ↓ 或 Ctrl + 滚轮微调，拖动右侧箭头也能改值。";
        if(f.Original==""&&Numeric(f.DefaultText,out var def))start=def;
        var suffix=f.Original.EndsWith('%')?"%":"";
        bool fraction=!f.Whole && (f.Original.Contains('.')||f.Minimum.HasValue&&f.Key is not ("Motion.LandingSearch" or "FootprintWidth" or "FootprintLength" or "Strength" or "Passengers" or "Ammo"));
        double Step()
        {
            double step=!fraction?1:f.File.Name==Nex.Core.VolcanoTuning.FileName
                ? f.Maximum switch { <=1=>.001, <=16=>.01, _=>.1 } : .1;
            return Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?step*10:step;
        }
        void Adjust(double delta)
        {
            if(!Numeric(box.Text,out var n)){if(box.Text!="")return;n=f.AutoTime?.Invoke()??start;}
            var v=FormatNumber(Math.Clamp(n+delta,f.Minimum??double.MinValue,f.Maximum??double.MaxValue))+suffix;
            try{box.Text=f.Check(v);box.CaretIndex=box.Text.Length;}
            catch(ArgumentException ex){Status.Text=ex.Message;}
        }
        box.PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Up or Key.Down){Adjust(e.Key==Key.Up?Step():-Step());e.Handled=true;}};
        box.PreviewMouseWheel+=(_,e)=>{if(box.IsKeyboardFocused&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){Adjust(Math.Sign(e.Delta)*Step());e.Handled=true;}};
        var grip=new Thumb{Width=18,Height=26,Cursor=Cursors.SizeWE,Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(0,0,6,0),ToolTip="左右拖动微调 · ↑ ↓ 或 Ctrl + 滚轮 · Shift 加速",Style=(Style)FindResource("AdjustGrip")};
        double carry=0;
        grip.DragStarted+=(_,_)=>{carry=0;Inspect(f);mergeNext=false;};
        grip.DragDelta+=(_,e)=>{carry+=e.HorizontalChange;int units=(int)(carry/6);if(units==0)return;carry-=units*6;Adjust(units*Step());};
        grip.DragCompleted+=(_,_)=>mergeNext=false;
        box.Padding=new Thickness(9,5,25,5);
        Grid.SetColumn(grip,1);row.Children.Add(grip);
        if(suffix=="%"||f.Key.EndsWith("Percent")||f.Key.EndsWith("Ratio"))
        {
            double max=f.Maximum??(f.Key.EndsWith("Ratio")&&suffix==""?1:100);
            var slider=new Slider{Style=(Style)FindResource("WeatherSlider"),Minimum=f.Minimum??Math.Min(0,start),Maximum=Math.Max(max,start),
                Value=start,TickFrequency=max<=1?.01:1,IsSnapToTickEnabled=true,Margin=new Thickness(0,0,8,0)};
            bool busy=false;
            slider.ValueChanged+=(_,_)=>{if(!busy)box.Text=FormatNumber(slider.Value)+suffix;};
            box.TextChanged+=(_,_)=>{if(Numeric(box.Text,out var v)){busy=true;slider.Value=v;busy=false;}};
            label.Children.Add(slider);
        }
    }
    static bool ColorTriplet(Field f)=>Contains(f.Key,"Color")&&f.Original.Split(',') is {Length:3} parts&&parts.All(s=>byte.TryParse(s,out _));
    void Choose(Field f,ComboBox combo)
    {
        var panel=new DockPanel();var window=Dialog("查找 · "+Caption(f),panel,485,536);
        var query=new TextBox{Height=36,Tag="中文、代号、使用对象"};
        DockPanel.SetDock(query,Dock.Top);panel.Children.Add(query);
        var list=new ListBox{Background=Deep,BorderThickness=new Thickness(0),Foreground=Ink};
        void Accept(){if(list.SelectedItem is Choice c){combo.SelectedValue=c.Code;window.Close();}}
        var accept=Tool("使用所选项",Accept);DockPanel.SetDock(accept,Dock.Bottom);panel.Children.Add(accept);
        panel.Children.Add(list);
        var choices=combo.Items.Cast<Choice>().Select(c=>{
            var target=Store.Link(f.Key) is {} g?data.Index.Get(g,c.Code):null;
            var names=target==null?"":string.Join("、",data.Index.In(target).Select(e=>e.From.Display).Distinct());
            return new Choice(c.Code,c.Label+(names==""?"":"\n使用者   "+names));
        }).ToArray();
        void FilterChoices(){list.ItemsSource=choices.Where(c=>Contains(c.Label+" "+c.Code,query.Text.Trim())).ToList();list.SelectedIndex=0;}
        query.TextChanged+=(_,_)=>FilterChoices();list.MouseDoubleClick+=(_,_)=>Accept();
        window.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)Accept();};
        window.Loaded+=(_,_)=>query.Focus();FilterChoices();window.ShowDialog();
    }
    void Components(Field f,TextBox box,bool rgb)
    {
        var panel=new StackPanel();var w=Dialog(Caption(f),panel,420,345);
        var chip=new Border{Height=34,CornerRadius=new CornerRadius(4),Margin=new Thickness(0,0,0,6)};panel.Children.Add(chip);
        var values=f.Value.Split(',');var inputs=new List<TextBox>();
        var error=Note("",Gold);
        void Paint()
        {
            if(rgb&&inputs.Count==3&&inputs.All(x=>byte.TryParse(x.Text,out _)))
                chip.Background=new SolidColorBrush(Color.FromRgb(byte.Parse(inputs[0].Text),byte.Parse(inputs[1].Text),byte.Parse(inputs[2].Text)));
            if(!rgb)chip.Child=Note("局部坐标    ·    前、左、高",Pale);
        }
        for(int i=0;i<3;i++)
        {
            var row=new DockPanel{Margin=new Thickness(0,4,0,4)};
            row.Children.Add(Note((rgb?"红绿蓝":"前左高")[i]+"    ",Blue,15));
            var t=new TextBox{Text=i<values.Length?values[i]:"0",Height=34,Width=rgb?89:280};
            inputs.Add(t);row.Children.Add(t);
            if(rgb)
            {
                var s=new Slider{Minimum=0,Maximum=255,Value=byte.TryParse(t.Text,out var n)?n:0,IsSnapToTickEnabled=true,
                    Margin=new Thickness(13,0,4,0),Style=(Style)FindResource("WeatherSlider")};
                row.Children.Add(s);s.ValueChanged+=(_,_)=>t.Text=FormatNumber(s.Value);
                t.TextChanged+=(_,_)=>{if(byte.TryParse(t.Text,out var v))s.Value=v;Paint();};
            }
            panel.Children.Add(row);
        }
        Paint();
        panel.Children.Add(Tool("应用到当前参数",()=>{
            try{box.Text=f.Check(string.Join(",",inputs.Select(t=>t.Text.Trim())));w.Close();}
            catch(ArgumentException ex){error.Text=ex.Message;}
        }));
        panel.Children.Add(error);w.ShowDialog();
    }
}
