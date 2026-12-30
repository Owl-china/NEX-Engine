using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Nex.Core;
using System.Numerics;
namespace Nex.Tools;

public sealed class CardConverter:System.Windows.Data.IValueConverter
{
    internal Func<Page,bool,object?>? Get;
    internal Func<Page,Geometry?>? Glyph;
    public object? Convert(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)=>
        value is Page p?(parameter as string=="glyph"?Glyph?.Invoke(p):Get?.Invoke(p,parameter!=null)):null;
    public object ConvertBack(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)=>throw new NotSupportedException();
}
internal partial class Editor
{
    string toolTab="auto";
    Page? compare;
    double heading=45;
    bool banked,outline,queued;
    static bool Actor(Page p)=>p.Group is "载具" or "步兵" or "海军" or "飞机" or "建筑";
    Page ArtOf(Page p)=>p.Module=="Rules"?data.Index.Get(p.Group,p.Code,"Art")??p:p;
    string ArtId(Page p)=>Value(ArtOf(p),"Image") is {Length:>0} image?image:p.Code;
    ImageSource? Cameo(Page p)
    {
        var art=ArtOf(p);
        string code=Value(art,"Cameo");
        return assets.Icon(code)??assets.Icon(p.Code+"icon")??assets.Icon(ArtId(p)+"icon");
    }
    Geometry? TypeMark(Page p)=>Actor(p)?Symbol(MaterialClass(p) switch{
        "载具"=>"Vehicle","步兵"=>"Infantry","海军"=>"Fleet","飞行器"=>"Air",_=>"Station"}):null;
    object? Card(Page p,bool label)
    {
        if(!Actor(p))return label?"":null;
        if(!label)return Cameo(p);
        var owner=Value(data.Index.Get(p.Group,p.Code)??p,"Owner");
        bool allies=owner.Split(',').Any(x=>x is "Americans" or "Alliance" or "British" or "French" or "Germans");
        bool soviet=owner.Split(',').Any(x=>x is "Russians" or "Arabs" or "Confederation" or "Africans");
        return (allies&&soviet?"共用 · ":allies?"盟军 · ":soviet?"苏军 · ":"")+(materialOpen?MaterialClass(p):GroupName(p.Group));
    }
    // Diagrams track the fields they read. Comparison and trajectory pages use
    // whole records (including referenced plans) and retain full invalidation.
    HashSet<Field>? diagramFields;
    void Watch(Page p,params string[] keys)
    {
        if(diagramFields==null)return;
        foreach(var f in p.Fields)if(keys.Contains(f.Key,Store.Eq))diagramFields.Add(f);
    }
    void QueueInspector(Field? changed=null)
    {
        if(queued||Inspector.Visibility!=Visibility.Visible)return;
        if(changed!=null && diagramFields!=null && !diagramFields.Contains(changed) &&
            changed.Section is not ("NexUnitTypes" or "NexSiteTypes" or "HvaUnitsPerVoxel"))return;
        queued=true;
        Dispatcher.InvokeAsync(()=>{
            queued=false;
            if(!IsLoaded||Inspector.Visibility!=Visibility.Visible)return;
            var offset=Inspector.VerticalOffset;DrawInspector();Inspector.ScrollToVerticalOffset(offset);
        },DispatcherPriority.Background);
    }
    void DrawInspector()
    {
        diagramFields=null;
        var p=Objects.SelectedItem as Page;
        bool weather=module=="Weather"&&!preview;
        bool links=Links.Visibility==Visibility.Visible;
        bool enabled=p!=null&&!preview&&!weather;
        bool diagram=enabled&&(Actor(p!)||p!.Group is "武器" or "弹头"||p.Fields.Any(f=>f.Key=="Motion.Mode")||p.Module=="Art"&&p.Fields.Any(f=>f.Key=="Image"));
        VisualTab.IsEnabled=diagram;DiffTab.IsEnabled=enabled;
        VisualTab.Content=diagram&&Actor(p!)?"模型":"图示";
        bool diff=enabled&&!links&&toolTab=="diff";
        bool view=diagram&&!links&&toolTab is "view" or "auto";
        LinkTab.Content=weather?"资料":"关联";
        foreach(var b in new[]{ScriptTab,LinkTab,DiffTab,VisualTab})
        {
            bool active=b==(diff?DiffTab:view?VisualTab:links?LinkTab:ScriptTab);
            b.Foreground=active?Blue:Grey;
            b.BorderBrush=active?Blue:Brushes.Transparent;
            b.Visibility=ShowIf(b.IsEnabled);
        }
        InspectorBody.Children.Clear();
        Inspector.Visibility=diff||view?Visibility.Visible:Visibility.Collapsed;
        CodeScroll.Visibility=links||view||diff?Visibility.Collapsed:Visibility.Visible;
        if(!diff&&!view)return;
        Inspector.ScrollToTop();
        PreviewTitle.Text=p!.Display+"    /    "+(diff?"同类对比":"参数预览");
        if(diff){ComparePages(p);return;}
        if(p.Fields.Any(f=>f.Key=="Motion.Mode")){Trajectory(p);return;}
        diagramFields=new(ReferenceEqualityComparer.Instance);
        if(p.Group is "武器" or "弹头")Ranges(p);
        else ModelView(p);
    }
    void ComparePages(Page p)
    {
        var candidates=Peers(p).Where(x=>x!=p).ToList();
        if(candidates.Count==0){InspectorBody.Children.Add(Note("当前分类没有第二个对象。",Grey));return;}
        if(compare==null||!candidates.Contains(compare))compare=candidates.FirstOrDefault(x=>x.Code=="APOC")??candidates[0];
        var pick=new ComboBox{ItemsSource=candidates.Select(x=>new Choice(x.Code,x.Display)).ToList(),SelectedIndex=candidates.IndexOf(compare),Height=34};
        pick.SelectionChanged+=(_,_)=>{if(pick.SelectedIndex>=0){compare=candidates[pick.SelectedIndex];DrawInspector();}};
        InspectorBody.Children.Add(pick);
        var headers=new UniformGrid{Rows=1,Margin=new Thickness(0,9,0,0)};
        headers.Children.Add(Note(p.Display,Blue,14));headers.Children.Add(Note(compare.Display,Pale,14));
        InspectorBody.Children.Add(headers);
        var fields=compare.Fields.ToLookup(f=>f.Key,Store.Eq);
        var matches=Attributes(p).Where(e=>e.Tag==p.Code&&fields[e.F.Key].Count()==1).Select(e=>(a:e.F,b:fields[e.F.Key].Single())).ToList();
        var differences=matches.Where(x=>x.a.Value!=x.b.Value).ToList();
        InspectorBody.Children.Add(Note($"共有 {matches.Count} 项  ·  其中 {differences.Count} 项不同",Grey));
        foreach(var (a,b) in differences)
        {
            var line=new StackPanel();
            line.Children.Add(Note(Caption(a),Ink,14));
            var cells=new UniformGrid{Rows=1};
            cells.Children.Add(Note(Show(a,a.Value),Blue,14));cells.Children.Add(Note(Show(b,b.Value),Pale,14));
            line.Children.Add(cells);
            if(Numeric(a.Value,out double x)&&Numeric(b.Value,out double y)&&x>=0&&y>=0&&Math.Max(x,y)>0&&a.Value.EndsWith('%')==b.Value.EndsWith('%'))
            {
                // Scales are local to a row. A longer bar represents a larger number, not necessarily a benefit.
                var bars=new UniformGrid{Rows=1,Margin=new Thickness(0,2,0,4)};
                foreach(var (number,colour) in new[]{(x,Blue),(y,Pale)})
                {
                    var track=new Grid{Height=3,Background=Line,Margin=new Thickness(0,0,9,0)};
                    double ratio=number/Math.Max(x,y);
                    track.ColumnDefinitions.Add(new(){Width=new(ratio,GridUnitType.Star)});
                    track.ColumnDefinitions.Add(new(){Width=new(1-ratio,GridUnitType.Star)});
                    track.Children.Add(new Border{Background=colour,CornerRadius=new CornerRadius(1.5)});
                    bars.Children.Add(track);
                }
                line.Children.Add(bars);
            }
            var block=new Border{Child=line,BorderThickness=new Thickness(0,0,0,1),BorderBrush=Line,Padding=new Thickness(1,5,1,7)};
            InspectorBody.Children.Add(block);
        }
    }
    static readonly Brush ChartSurface=CreateChartSurface();
    static Brush CreateChartSurface()
    {
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open())
        {
            var glow=new RadialGradientBrush{RadiusX=.69,RadiusY=.76};
            foreach(var (role,offset) in new[]{("GraphCore",0d),("GraphEdge",1d)})
            {
                var stop=new GradientStop{Offset=offset};
                System.Windows.Data.BindingOperations.SetBinding(stop,GradientStop.ColorProperty,StudioPalette.Role(role).Binding());
                glow.GradientStops.Add(stop);
            }
            dc.DrawRectangle(glow,null,new Rect(0,0,300,200));
            var grid=new Pen(ColorOf("ChartGrid"),.7);
            for(int x=10;x<300;x+=20)dc.DrawLine(grid,new Point(x,0),new Point(x,200));
            for(int y=0;y<=200;y+=20)dc.DrawLine(grid,new Point(0,y),new Point(300,y));
        }
        return new DrawingBrush(drawing);
    }
    Canvas Chart(double height)
    {
        var c=new Canvas{Width=300,Height=height,ClipToBounds=true,Background=ChartSurface};
        var stage=new Border{Background=Deep,BorderBrush=Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7),
            Child=new Viewbox{Child=c,Stretch=Stretch.Uniform,MaxHeight=height*1.65},Margin=new Thickness(0,4,0,7)};
        InspectorBody.Children.Add(stage);
        return c;
    }
    static void Place(Canvas c,UIElement el,double x,double y){Canvas.SetLeft(el,x);Canvas.SetTop(el,y);c.Children.Add(el);}
    static void Stroke(Canvas c,double x,double y,double u,double v,Brush color,double width=1)=>
        c.Children.Add(new System.Windows.Shapes.Line{X1=x,Y1=y,X2=u,Y2=v,Stroke=color,StrokeThickness=width});
    static Ellipse Ring(Canvas c,double x,double y,double r,Brush color,double aspect=1)
    {
        var e=new Ellipse{Width=2*r,Height=2*r*aspect,Stroke=color,StrokeThickness=1.4};
        Place(c,e,x-r,y-r*aspect);return e;
    }
    static void Stamp(Canvas c,string text,double x,double y,Brush color)=>Place(c,new TextBlock{Text=text,FontSize=12,Foreground=color},x,y);
    void ModelView(Page p)
    {
        Watch(ArtOf(p),"Image","Cameo");
        Watch(p,"Primary","FootprintWidth","FootprintLength","Image","Cameo");
        string id=ArtId(p);
        var c=Chart(213);
        bool flying=p.Fields.Any(f=>f.Key is "FlightAltitude" or "Flight.TurnRadius" or "JetHeight");
        if(flying)Watch(p,"FlightAltitude","JetHeight","Speed","ROT","Flight.BankDegrees","Flight.PitchDegrees","Flight.TurnRadius","Flight.TurnRate");
        if(flying)Watch(p,"Enabled","HoldPosition","AccelerationSeconds","BrakeSeconds","TurnRampSeconds",
            "Flight.HelicopterReverseAngle","Flight.HelicopterReverseBrakeSeconds","Flight.HelicopterReversePauseSeconds");
        double alt=Number(p,"FlightAltitude",Number(p,"JetHeight"));
        var y=flying?120-Math.Clamp(alt,0,8)*7:105;
        Ring(c,150,171,99,ColorOf("GroundEdge"),.24).Fill=ColorOf("GroundShade");
        foreach(int x in new[]{14,286})foreach(int edge in new[]{14,199})
        {
            if(edge==14&&x==14&&flying)continue;
            Stroke(c,x,edge,x+(x==14?9:-9),edge,ColorOf("ChartCorner"));
            Stroke(c,x,edge,x,edge+(edge==14?9:-9),ColorOf("ChartCorner"));
        }
        if(flying)
        {
            Stroke(c,25,175,25,y,Gold);Stroke(c,19,175,31,175,Gold);Stroke(c,19,y,31,y,Gold);
            Stamp(c,$"高度  {alt:0.##} 格",12,9,Gold);
        }
        var img=new Image{Width=235,Height=148};Place(c,img,32.5,Math.Max(0,y-74));
        var info=Note("",Grey);
        void Paint()
        {
            var units=data.Pages.FirstOrDefault(x=>x.Code=="HvaUnitsPerVoxel");
            var scale=units?.Fields.FirstOrDefault(f=>Store.Eq.Equals(f.Key,id))?.Value;
            var model=assets.Model(id,heading,float.TryParse(scale,out var divisor)&&divisor>0?divisor:0,flying&&banked?Number(p,"Flight.BankDegrees"):0,flying&&banked?Number(p,"Flight.PitchDegrees"):0);
            img.Source=model??Cameo(p);
            if(model==null){img.Width=128;img.Height=82;Canvas.SetLeft(img,86);Canvas.SetTop(img,y-41);}
            info.Text=model!=null?"本地体素模型   ·   等距预览":img.Source!=null?"本地图标   ·   未找到体素模型":"未找到本地模型或图标";
        }
        Paint();
        if(img.Source==null)Stamp(c,"暂无图像",121,94,Grey);
        if(outline)
        {
            double w=Number(p,"FootprintWidth"),l=Number(p,"FootprintLength");
            if(w>0&&l>0)
            {
                var a=70*l/Math.Max(l,w);var b=34*w/Math.Max(l,w);
                c.Children.Add(new Polygon{Points=new(){new(150-a,169),new(150,169-b),new(150+a,169),new(150,169+b)},Stroke=Pale,StrokeThickness=2});
                Stamp(c,$"占地 {w:0.##} × {l:0.##} 格",10,189,Pale);
            }
            else
            {
                Place(c,new Rectangle{Width=img.Width,Height=img.Height,Stroke=Pale,StrokeDashArray=new(){4,3}},Canvas.GetLeft(img),Canvas.GetTop(img));
                Stamp(c,"图像边框 · 未设置占地宽长",10,189,Pale);
            }
        }
        InspectorBody.Children.Add(info);
        if(img.Width>200&&img.Source!=null)
        {
            var dock=new DockPanel();var read=Note("朝向 "+heading.ToString("0")+"°",Blue);read.Width=88;
            read.VerticalAlignment=VerticalAlignment.Center;
            dock.Children.Add(read);
            var slider=new Slider{Minimum=0,Maximum=360,Value=heading,Height=36,Tag="ModelHeading",Style=(Style)FindResource("WeatherSlider")};
            System.Windows.Automation.AutomationProperties.SetName(slider,"模型朝向（度）");
            var frame=new PointerFrame(slider);
            slider.ValueChanged+=(_,_)=>{heading=slider.Value;read.Text="朝向 "+heading.ToString("0")+"°";frame.Request(Paint);};
            slider.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler((_,_)=>frame.Flush()));
            dock.Children.Add(slider);InspectorBody.Children.Add(dock);
        }
        if(LayoutField(p) is {} layout)
        {
            var launch=Tool("素材操作图",()=>RunAction(()=>OpenLayout(layout)));
            SetSymbol(launch,"Cube");launch.Style=(Style)FindResource("MaterialAction");
            launch.Height=37;launch.Margin=new Thickness(0,7,0,3);
            InspectorBody.Children.Add(launch);
        }
        var options=new UniformGrid{Rows=1};
        options.Children.Add(Tool(outline?"隐藏边界":"显示边界",()=>{outline=!outline;DrawInspector();}));
        if(flying)options.Children.Add(Tool(banked?"平飞姿态":"极限姿态",()=>{banked=!banked;DrawInspector();}));
        foreach(Button b in options.Children){b.Style=(Style)FindResource("Tool");b.Foreground=Blue;b.Margin=new Thickness(1,3,1,2);}
        InspectorBody.Children.Add(options);
        if(flying)
        {
            double bank=Number(p,"Flight.BankDegrees"),pitch=Number(p,"Flight.PitchDegrees");
            InspectorBody.Children.Add(Note($"倾侧上限 {bank:0.#}°    俯仰上限 {pitch:0.#}°",Pale));
            FlightReadout(p);
            double r=Math.Clamp(turnRadius*15,0,61);
            var chart=Chart(148);
            Ring(chart,78,74,r,Pale);
            Stroke(chart,78,74,78+r,74,Gold,2);
            Stamp(chart,$"转弯  {turnRadius:0.##} 格",153,36,Gold);
            Stamp(chart,$"{turnSpeed:0.#} 度 / 秒",153,61,Blue);
            Stamp(chart,"平地转向示意",153,96,Grey);
        }
        var gun=data.Index.Out(p).FirstOrDefault(e=>e.Key=="Primary")?.To;
        if(gun!=null)Ranges(gun);
        else if(!flying)InspectorBody.Children.Add(Note("边界仅用于核对图像和占地参数，实际碰撞以引擎为准。",Grey));
    }
    void FlightReadout(Page p)
    {
        var drive=p.Fields.FirstOrDefault(f=>f.DriveOwner!=null && f.Key=="Enabled");
        if(drive==null)return;
        var master=data.Index.Get("世界与系统","NexDrive")?.Fields.FirstOrDefault(f=>f.Key=="Enabled");
        if(master!=null)diagramFields?.Add(master);
        bool active=FlightControls.On(drive.Value)&&FlightControls.On(master?.Value);
        var rotor=p.Fields.Any(f=>f.Key=="Flight.HelicopterReverseAngle");
        var hold=active && p.Fields.Any(f=>f.Key=="HoldPosition"&&FlightControls.On(f.Value));
        string mode=rotor?(active?"动力悬停":"常规旋翼"):hold?"定点悬空":active?"动力前飞":"常规前飞";
        string start=active?$"    起步 {Number(p,"AccelerationSeconds"):0.##} 秒":"";
        InspectorBody.Children.Add(Note(mode+start,Blue));
        if(rotor)
        {
            double angle=Number(p,"Flight.HelicopterReverseAngle");
            double stop=Number(p,"Flight.HelicopterReverseBrakeSeconds",-1);
            double pause=Number(p,"Flight.HelicopterReversePauseSeconds");
            if(stop<0 && pause==0 && !active)return;
            if(stop<0)stop=active?Number(p,"BrakeSeconds"):0;
            InspectorBody.Children.Add(Note($"满速掉头 ≥ {angle:0.#}°    制动 {stop:G5} 秒    停顿 {pause:G5} 秒",Pale));
        }
        else if(active)
        {
            bool direct=p.Fields.Any(f=>f.Present && f.Key is "Flight.TurnRate" or "Flight.TurnRadius");
            InspectorBody.Children.Add(Note(direct?"已指定转速或半径，直接转向":$"转向渐入 {Number(p,"TurnRampSeconds"):0.##} 秒",Pale));
        }
    }
    void Ranges(Page p)
    {
        bool gun=p.Group=="武器";
        var head=gun?data.Index.Out(p).FirstOrDefault(e=>e.Key=="Warhead")?.To:p;
        if(gun)Watch(p,"Warhead","Range","MinimumRange");
        if(head!=null)Watch(head,"CellSpread","PercentAtMax");
        var r=Math.Clamp(Number(p,"Range"),0,10000);
        var min=Math.Clamp(Number(p,"MinimumRange"),0,10000);
        var blast=head==null?0:Math.Clamp(Number(head,"CellSpread"),0,10000);
        double unit=Math.Min(20,87/Math.Max(.1,Math.Max(Math.Max(r,min),blast)));
        var label=Note(p.Display,Ink,15);label.FontWeight=FontWeights.SemiBold;
        label.Margin=new Thickness(0,13,0,4);InspectorBody.Children.Add(label);
        var c=Chart(204);
        if(r>0)Ring(c,150,100,r*unit,Pale).Fill=ColorOf("AreaTint");
        if(min>0)Ring(c,150,100,min*unit,Blue).StrokeDashArray=new(){3,3};
        if(blast>0)for(int n=3;n>0;n--)Ring(c,150,100,blast*unit*n/3,Gold).Fill=ColorOf("BlastTint");
        Ring(c,150,100,3,Ink).Fill=Ink;Stroke(c,10,186,10+unit,186,Grey,2);Stamp(c,"1 格",15+unit,176,Grey);
        if(gun)InspectorBody.Children.Add(Note($"射程 {r:0.##} 格    最小射程 {min:0.##} 格",min>r?Gold:Pale));
        if(min>r)InspectorBody.Children.Add(Note("请核对最小射程，当前已超过最大射程。",Gold));
        if(head!=null)
        {
            InspectorBody.Children.Add(Note(head.Display+"   ·   爆炸半径 "+FormatNumber(blast)+" 格",Gold));
            if(Value(head,"PercentAtMax") is {Length:>0} edge)InspectorBody.Children.Add(Note("边缘伤害系数  "+edge,Blue));
        }
        InspectorBody.Children.Add(Note("同心圆对照射程和爆炸范围。内圈仅作距离参考。",Grey));
    }
    void Trajectory(Page p)
    {
        var rules=p.Fields.First().File.Fields.Where(f=>f.Present&&f.Key.StartsWith("Motion.")).GroupBy(f=>f.Section,Store.Eq)
            .ToDictionary(g=>g.Key,g=>g.GroupBy(f=>f.Key,Store.Eq).ToDictionary(k=>k.Key,k=>k.Last().Value,Store.Eq),Store.Eq);
        MotionPaths.Reset();MotionPaths.Apply(rules);
        if(MotionPaths.Get(p.Code) is not {} plan){InspectorBody.Children.Add(Note("轨迹尚未生效，请检查参数或循环引用。",Gold));return;}
        double duration=Number(p,"Motion.FlightTime");
        if(duration<=0)duration=Number(p,"Motion.Duration",1);
        if(duration<=0)duration=1;
        var frame=new MotionFrame(new Vector3(5,0,0),Vector3.Zero,0,0);
        var path=new MotionPath(plan,Vector3.Zero,frame,(float)duration);
        var chart=Chart(235);
        var samples=new List<Vector3>{Vector3.Zero};
        int count=(int)Math.Clamp(Math.Ceiling(duration*120),120,600);
        for(int i=0;i<count&&!path.Finished;i++)
        {
            path.Step((float)(duration/count),frame);
            if(!float.IsFinite(path.Position.LengthSquared())){InspectorBody.Children.Add(Note("数值过大，无法绘制。",Gold));return;}
            samples.Add(path.Position);
        }
        double scale=230/Math.Max(5,samples.Max(v=>v.Length()));
        Point Project(Vector3 v)=>new(32+scale*(v.X+.4*v.Y),133-scale*(v.Z+.3*v.Y));
        Stroke(chart,32,133,282,133,Grey);Stamp(chart,"前",276,139,Blue);
        Stroke(chart,32,133,32,25,Grey);Stamp(chart,"高",23,6,Blue);
        Stroke(chart,32,133,98,83,Grey);Stamp(chart,"左",98,68,Blue);
        var curve=new Polyline{Stroke=Pale,StrokeThickness=2,Points=new(samples.Select(Project))};
        var radius=Number(p,"Motion.CollisionRadius");
        if(radius>0)chart.Children.Add(new Polyline{Points=curve.Points,Stroke=ColorOf("PathTint"),StrokeThickness=2*scale*radius});
        chart.Children.Add(curve);
        var dot=Ring(chart,0,0,4,Gold);dot.Fill=Gold;
        var move=new TranslateTransform(curve.Points[0].X,curve.Points[0].Y);dot.RenderTransform=move;
        void Animate(bool x,DependencyProperty prop)
        {
            var a=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(Math.Clamp(duration,.25,12)),RepeatBehavior=RepeatBehavior.Forever};
            for(int i=0;i<curve.Points.Count;i++)a.KeyFrames.Add(new LinearDoubleKeyFrame(x?curve.Points[i].X:curve.Points[i].Y,KeyTime.FromPercent((double)i/(curve.Points.Count-1))));
            move.BeginAnimation(prop,a);
        }
        Animate(true,TranslateTransform.XProperty);Animate(false,TranslateTransform.YProperty);
        chart.Unloaded+=(_,_)=>{move.BeginAnimation(TranslateTransform.XProperty,null);move.BeginAnimation(TranslateTransform.YProperty,null);};
        InspectorBody.Children.Add(Note($"旋转半径 {plan.Radius:0.###} 格    角速度 {Number(p,"Motion.CircleAngle"):0.##}°/秒",Pale));
        InspectorBody.Children.Add(Note($"扫掠半径 {radius:0.###} 格    弧高 {plan.ArcHeight:0.##} 格",Blue));
        InspectorBody.Children.Add(Note($"引擎轨迹采样   ·   静止目标位于正前方 5 格，演示时长 {duration:0.###} 秒。未模拟命中。",Grey));
    }
}
