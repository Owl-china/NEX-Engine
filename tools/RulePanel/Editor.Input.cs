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
                InvalidateRows();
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
                var toggle=SwitchInput(combo,Caption(f),f.Choices()[0],f.Choices()[1]);
                Grid.SetColumn(toggle,1);row.Children.Add(toggle);
                toggle.GotKeyboardFocus+=(_,_)=>Inspect(f);
            }
            else if(combo.Items.Count>12)
            {
                var b=Tool("",()=>Choose(f,combo));b.Content=null;SetSymbol(b,"Search");
                b.ToolTip="按中文、代号或使用者查找";Extra(b);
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
        void Adjust(double delta,string? originalText=null)
        {
            if(!Numeric(box.Text,out var n)){if(box.Text!="")return;n=f.AutoTime?.Invoke()??start;}
            double next=Math.Clamp(n+delta,f.Minimum??double.MinValue,f.Maximum??double.MaxValue);
            var v=FormatNumber(next)+suffix;
            if(originalText!=null)
            {
                double originalValue=Numeric(originalText,out var value)?value:f.AutoTime?.Invoke()??start;
                if(Math.Abs(next-originalValue)<.0000005)v=originalText;
            }
            try{box.Text=f.Check(v);box.CaretIndex=box.Text.Length;}
            catch(ArgumentException ex){Status.Text=ex.Message;}
        }
        box.PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Up or Key.Down){Adjust(e.Key==Key.Up?Step():-Step());e.Handled=true;}};
        var grip=new Thumb{Width=27,Height=32,Focusable=false,IsTabStop=false,Cursor=Cursors.SizeWE,Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(0,0,2,0),ToolTip="左右拖动微调 · Shift 加速 · Esc 取消拖动",Style=(Style)FindResource("AdjustGrip")};
        int wheelCarry=0;
        void Wheel(object sender,MouseWheelEventArgs e)
        {
            if(!box.IsKeyboardFocused||(Keyboard.Modifiers&ModifierKeys.Control)==0)return;
            e.Handled=true;
            int ticks=WheelTicks(ref wheelCarry,e.Delta);
            if(ticks!=0)Adjust(ticks*Step());
        }
        box.PreviewMouseWheel+=Wheel;grip.PreviewMouseWheel+=Wheel;
        box.LostKeyboardFocus+=(_,_)=>wheelCarry=0;
        int priorStep=0;
        string initial="";
        void CancelGesture(object sender,KeyEventArgs e)
        {
            if(e.Key!=Key.Escape||!grip.IsDragging)return;
            e.Handled=true;grip.CancelDrag();
        }
        grip.DragStarted+=(_,_)=>{
            initial=box.Text;priorStep=0;Inspect(f);mergeNext=false;
            dragField=f;PreviewKeyDown+=CancelGesture;
        };
        grip.DragDelta+=(_,e)=>{
            // A stationary WPF Thumb reports displacement from mouse-down, not
            // distance since the last packet. Every position represents one step.
            int current=(int)(e.HorizontalChange/6);
            if(current==priorStep)return;
            Adjust((current-priorStep)*Step(),current==0?initial:null);
            priorStep=current;
        };
        grip.DragCompleted+=(_,e)=>{
            PreviewKeyDown-=CancelGesture;
            if(e.Canceled)box.Text=initial;
            dragField=null;mergeNext=false;
        };
        box.Padding=new Thickness(9,5,29,5);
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
        var panel=new DockPanel();var window=Dialog("查找  /  "+Caption(f),panel,552,605,"Search");
        var query=new TextBox{Height=36,Tag="搜索中文、代号或使用对象",Margin=new Thickness(0,0,0,11)};
        DockAt(panel,query,Dock.Top);
        var list=new ListBox{Background=Brushes.Transparent,BorderThickness=new Thickness(0),Foreground=Ink,
            ItemTemplate=(DataTemplate)FindResource("ChoiceItem")};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        var count=Note("",Grey);
        var choices=combo.Items.Cast<Choice>().Select(c=>{
            var target=Store.Link(f.Key) is {} g?data.Index.Get(g,c.Code):null;
            var names=target==null?"":string.Join("、",data.Index.In(target).Select(e=>e.From.Display).Distinct());
            return new {c.Code,Title=c.Label,Detail=names==""?"":"使用者   "+names};
        }).ToArray();
        var matches=choices;
        void Accept()
        {
            if(list.SelectedIndex<0)return;
            combo.SelectedValue=matches[list.SelectedIndex].Code;
            window.Close();
        }
        var accept=DialogActions(window,panel,"使用所选项",Accept,note:count);
        panel.Children.Add(list);
        void FilterChoices()
        {
            string keyword=query.Text.Trim();
            matches=choices.Where(c=>Contains(c.Title+" "+c.Detail+" "+c.Code,keyword)).ToArray();
            list.ItemsSource=matches;
            int i=Array.FindIndex(matches,c=>Store.Eq.Equals(c.Code,f.Value));
            list.SelectedIndex=matches.Length==0?-1:Math.Max(i,0);
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
            count.Text=matches.Length==0?"没有找到匹配项":$"共 {matches.Length} 项";
            accept.IsEnabled=matches.Length>0;
        }
        query.TextChanged+=(_,_)=>FilterChoices();
        query.PreviewKeyDown+=(_,e)=>{
            if(e.Key is not (Key.Down or Key.Up)||matches.Length==0)return;
            list.SelectedIndex=Math.Clamp(list.SelectedIndex+(e.Key==Key.Down?1:-1),0,matches.Length-1);
            list.ScrollIntoView(list.SelectedItem);e.Handled=true;
        };
        list.MouseDoubleClick+=(_,e)=>{if(ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) is ListBoxItem)Accept();};
        window.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&e.OriginalSource is not Button){e.Handled=true;Accept();}};
        window.Loaded+=(_,_)=>query.Focus();FilterChoices();window.ShowDialog();
    }
    void Components(Field f,TextBox box,bool rgb)
    {
        var body=new DockPanel();
        var w=Dialog(Caption(f),body,482,424,rgb?"Art":"Cube");
        var panel=new StackPanel();
        var chip=new Border{Height=52,CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,0,10),Background=ThemeBrush("Raised")};
        panel.Children.Add(chip);
        var values=f.Value.Split(',');var inputs=new List<TextBox>();
        var error=Note("",ThemeBrush("Error"));
        var swatch=new TextBlock{FontFamily=new FontFamily("Consolas"),FontSize=16,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        if(rgb)chip.Child=swatch;
        else chip.Child=new TextBlock{Text="局部坐标    ·    前、左、高",Foreground=Blue,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,0,0)};
        void PaintChip()
        {
            if(!rgb || inputs.Count!=3)return;
            if(!inputs.All(x=>byte.TryParse(x.Text,out _))){swatch.Text="";return;}
            byte r=byte.Parse(inputs[0].Text),g=byte.Parse(inputs[1].Text),b=byte.Parse(inputs[2].Text);
            chip.Background=new SolidColorBrush(Color.FromRgb(r,g,b));
            swatch.Text=$"#{r:X2}{g:X2}{b:X2}";
            swatch.Foreground=r*.299+g*.587+b*.114>147?Brushes.Black:Brushes.White;
        }
        for(int i=0;i<3;i++)
        {
            var row=new DockPanel{Margin=new Thickness(0,5,0,5)};
            string label=(rgb?"红绿蓝":"前左高")[i].ToString();
            var title=Note(label,Ink,15);title.Width=40;title.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(title);
            var t=new TextBox{Text=i<values.Length?values[i]:"0",Height=35};
            System.Windows.Automation.AutomationProperties.SetName(t,label);
            inputs.Add(t);
            if(rgb)
            {
                t.Width=78;DockAt(row,t,Dock.Right);
                var s=new Slider{Minimum=0,Maximum=255,Value=byte.TryParse(t.Text,out var n)?n:0,IsSnapToTickEnabled=true,
                    Margin=new Thickness(4,0,16,0),Style=(Style)FindResource("WeatherSlider")};
                row.Children.Add(s);s.ValueChanged+=(_,_)=>t.Text=FormatNumber(s.Value);
                t.TextChanged+=(_,_)=>{if(byte.TryParse(t.Text,out var v))s.Value=v;PaintChip();};
            }
            else row.Children.Add(t);
            panel.Children.Add(row);
        }
        PaintChip();
        var accept=DialogActions(w,body,"应用到当前参数",()=>{
            try
            {
                if(rgb&&inputs.Any(b=>!byte.TryParse(b.Text,out _)))throw new ArgumentException("颜色分量需要填写 0 到 255 的整数。");
                box.Text=f.Check(string.Join(",",inputs.Select(t=>t.Text.Trim())));w.Close();
            }
            catch(ArgumentException ex){error.Text=ex.Message;}
        });
        accept.IsDefault=true;
        panel.Children.Add(error);
        body.Children.Add(ScrollBody(panel));w.ShowDialog();
    }
}
