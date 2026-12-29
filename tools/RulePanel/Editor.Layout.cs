using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Nex.Core;
namespace Nex.Tools;

internal partial class Editor
{
    Field? LayoutField(Page p)=>!Actor(p)?null:(p.Module=="Rules"?p:data.Index.Get(p.Group,p.Code,"Rules"))?.Fields.FirstOrDefault(x=>x.Layout);
    void SaveLayout(Field f,string raw)
    {
        if(!CanLeave()||raw==f.Value)return;
        var before=Snapshot(f);
        f.Value=f.Check(raw);f.RestorePresence=null;
        mergeNext=false;RecordEdit(f,before);Render();
        Status.Text="素材操作图已应用到草稿，可撤销。";
    }
    void OpenLayout(Field f)
    {
        var p=data.Index.Owner(f)!;
        var area=SystemParameters.WorkArea;
        var body=new DockPanel();
        var w=Dialog("素材操作图  /  "+p.Display,body,Math.Min(1130,area.Width),Math.Min(760,area.Height));
        w.MinWidth=Math.Min(780,area.Width);
        w.MinHeight=Math.Min(480,area.Height);
        BuildLayout(body,p,f,raw=>{if(raw!=null)SaveLayout(f,raw);w.Close();});
        w.ShowDialog();
    }
    string LayoutSetting(string file,string section,string key)=>
        data.Files.FirstOrDefault(s=>s.Name==file)?.Fields.LastOrDefault(x=>Store.Eq.Equals(x.Section,section)&&Store.Eq.Equals(x.Key,key))?.Value??"";
    static float LayoutNumber(string s,float fallback)=>
        float.TryParse(s,NumberStyles.Float,Invariant,out float n)&&float.IsFinite(n)?n:fallback;
    static bool Rotor(Page p)=>Value(p,"Helicopter").ToLowerInvariant() is "yes" or "true" or "1";
    StudioAssets.Plan LayoutAsset(Page p,Field f)
    {
        string id=ArtId(p);
        float Art(string key,float fallback)=>LayoutNumber(LayoutSetting("artmd.ini",p.Code,key),
            LayoutNumber(LayoutSetting("artmd.ini",id,key),fallback));
        var plan=assets.OperationAsset(id,p.Group=="建筑",p.Group=="步兵",
            Art("ModelScale",.6f),Art("HvaUnitsPerVoxel",0),f.Key is "harv" or "gtnk"||LayoutSetting("rulesmd.beta.ini","WeaponIgnoreHva",f.Key).ToLowerInvariant() is "yes" or "true" or "1");
        bool heli=Rotor(p);
        bool own=data.Files.FirstOrDefault(s=>s.Name=="FlightCrash.json")?.Fields.Any(x=>Store.Eq.Equals(x.Section,f.Key))==true;
        float Crash(string key,float fallback)=>LayoutNumber(LayoutSetting("FlightCrash.json",own?f.Key:heli?"$rotor":"$fixed",key),fallback);
        plan.Rear=Crash("Rear",!own&&heli?.32f:.25f);plan.Front=Crash("Front",.64f);
        plan.Half=Crash("HalfWidth",.18f);plan.Sweep=Crash("RootSweep",0);
        return plan;
    }
    List<Vector3> LayoutDefaults(Page p,Field f,int mode)
    {
        if(mode<2)
        {
            string door=Value(p,"CargoDoor");
            bool sides=Store.Eq.Equals(door,"Sides")||door==""&&Rotor(p);
            float d=(float)Number(p,"CargoDoorOffset",p.Group=="海军"?.94:sides?.45:.57);
            return sides?[new(0,-d,0),new(0,d,0)]:[new(-d,0,0)];
        }
        string key=mode==2?"PrimaryFireFLH":"SecondaryFireFLH";
        var flh=LayoutSetting("rulesmd.beta.ini","WeaponPorts",f.Key+"."+key);
        if(flh=="")flh=Value(p,key);
        if(flh=="")flh=Value(ArtOf(p),key);
        if(flh.Split(',') is [var x,var y,var z])
            return [new Vector3(LayoutNumber(x,0),LayoutNumber(y,0),LayoutNumber(z,0))/256];
        return [];
    }

    void BuildLayout(DockPanel body,Page p,Field f,Action<string?> finish,Action<string>? checkView=null)
    {
        var plan=LayoutAsset(p,f);
        var model=ModelLayout.Parse(f.Value);
        bool carrier=(Number(p,"Passengers")>0&&p.Group!="建筑")||model.Points.Take(2).Any(x=>x.Count>0);
        bool aircraft=Rotor(p)||p.Group=="飞机"||Number(p,"FlightAltitude")>0||Number(p,"JetHeight")>0;
        int mode=carrier?0:2,selected=-1,part=3;
        string[] titles=["上车点","下车点","主武器","副武器","坠毁分件"];
        string[] pieces=["机头","左翼","右翼","机尾","机身"];
        Brush[] colors=StudioAssets.Plan.Colors.Select(x=>(Brush)ColorOf("#"+x.ToString("X6"))).ToArray();
        var defaults=Enumerable.Range(0,4).Select(i=>LayoutDefaults(p,f,i)).ToArray();
        List<Vector3> Shown()=>model.Points[mode].Count>0?model.Points[mode]:defaults[mode];
        var history=new Stack<(int Mode,string Text)>();
        var polygon=new List<Vector2>();
        var top=new DockPanel{Margin=new Thickness(0,0,0,12)};
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
        var side=new StackPanel();
        var sidebar=new ScrollViewer{Width=257,Content=side,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(16,0,0,0)};
        void Attach(FrameworkElement child,Dock edge){DockPanel.SetDock(child,edge);body.Children.Add(child);}
        Attach(top,Dock.Top);Attach(footer,Dock.Bottom);Attach(sidebar,Dock.Right);
        var frame=new Grid{Width=800,Height=540,ClipToBounds=true,Background=ColorOf("#101A22")};
        var grid=new Canvas();var art=new Image{Stretch=Stretch.Fill};
        var layer=new Canvas{Background=Brushes.Transparent,Cursor=Cursors.Cross};
        frame.Children.Add(grid);frame.Children.Add(art);frame.Children.Add(layer);
        body.Children.Add(new Border{Background=frame.Background,BorderBrush=Line,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Child=new Viewbox{Child=frame}});
        for(int x=0;x<800;x+=40)Stroke(grid,x,0,x,540,Line);
        for(int y=30;y<540;y+=40)Stroke(grid,0,y,800,y,Line);
        Stroke(grid,0,270,800,270,Grey);Stroke(grid,400,0,400,540,Grey);
        var tabs=new UniformGrid{Rows=1};
        var tabButtons=new Dictionary<int,Button>();
        top.Children.Add(tabs);
        var message=Note("",Gold,14);
        var spr=plan.Sprite;
        double fit=plan.Voxel?Math.Min(336/Math.Max(.7,Math.Max(-plan.Low.X,plan.High.X)),
            212/Math.Max(.7,Math.Max(-plan.Low.Y,plan.High.Y))):spr==null?150:
            Math.Min(345/Math.Max(40,Math.Max(-plan.SpriteX,plan.SpriteX+spr.PixelWidth)),
                     213/Math.Max(36,Math.Max(-plan.SpriteY,plan.SpriteY+spr.PixelHeight)));
        double scale=1;
        double Zoom()=>scale*fit;
        double lift=Math.Clamp(LayoutNumber(LayoutSetting("rulesmd.beta.ini","WeaponPresentation","HeightPerCell"),36.742f),1,256);
        double pivotX=0,pivotY=p.Group=="步兵"?15:0;
        if(p.Group=="建筑"&&LayoutSetting("rulesmd.beta.ini","WeaponSiteMounts",f.Key).Split(',') is [var px,var py])
        {pivotX=LayoutNumber(px,0);pivotY=LayoutNumber(py,0);}
        Point Project(Vector3 v)=>spr==null?new(400+v.X*Zoom(),270+v.Y*Zoom()):
            new(400+(pivotX+30*(v.X-v.Y))*Zoom(),270+(15*(v.X+v.Y)-pivotY-lift*v.Z)*Zoom());
        Vector3 Local(Point q,float z)
        {
            double x=(q.X-400)/Zoom(),y=(q.Y-270)/Zoom();
            if(spr!=null){x-=pivotX;y+=pivotY+lift*z;(x,y)=(x/60+y/30,y/30-x/60);}
            return new((float)Math.Round(x,4),(float)Math.Round(y,4),z);
        }
        Point Vertex(Vector2 v)=>Project(plan.Low+(plan.High-plan.Low)*new Vector3(v,0));
        int[] counts=new int[5];
        double lastZoom=-1;bool lastCuts=false;
        var apply=Tool("应用到草稿");
        apply.Foreground=Pale;apply.Background=ColorOf("#153B38");
        void Footer(Button b){DockPanel.SetDock(b,Dock.Right);b.MinWidth=96;b.Margin=new Thickness(8,0,0,0);footer.Children.Add(b);}
        Footer(apply);Footer(Tool("取消",()=>finish(null)));
        var undoStep=Tool("撤销一步");Footer(undoStep);footer.Children.Add(message);
        var heading=Note("",Pale,18);side.Children.Add(heading);
        var help=Note("",Grey,14);side.Children.Add(help);
        var pointPanel=new StackPanel();side.Children.Add(pointPanel);
        var selector=new ComboBox{Margin=new Thickness(0,9,0,6),MinHeight=34};
        pointPanel.Children.Add(selector);
        var inputs=new TextBox[3];
        string[] names=["前后","侧向","高度"];
        bool updating=false,dirty=false;
        for(int i=0;i<3;i++)
        {
            var line=new DockPanel{Margin=new Thickness(0,3,0,3)};
            var title=Note(names[i]+"  ·  格",Blue,14);title.Width=90;line.Children.Add(title);
            var box=inputs[i]=new TextBox{FontSize=15,Padding=new Thickness(6,4,6,4)};
            box.TextChanged+=(_,_)=>{if(!updating)dirty=true;};

            line.Children.Add(box);pointPanel.Children.Add(line);
        }
        var set=Tool("更新坐标");pointPanel.Children.Add(set);
        var delete=Tool("移除选中点");pointPanel.Children.Add(delete);
        var cutPanel=new StackPanel();side.Children.Add(cutPanel);
        var parts=new Button[5];
        for(int i=0;i<5;i++)
        {
            var button=parts[i]=Tool("");
            button.Foreground=colors[i];cutPanel.Children.Add(button);
        }
        var complete=Tool("完成切割");cutPanel.Children.Add(complete);
        var hint=Note("",Blue,13);
        var gestures=Note("",Grey);
        apply.Click+=(_,_)=>{if(ApplyCoordinates())finish(model.Encode());};
        undoStep.Click+=(_,_)=>UndoStep();
        foreach(var box in inputs)box.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){ApplyCoordinates();e.Handled=true;}};
        set.Click+=(_,_)=>ApplyCoordinates();delete.Click+=(_,_)=>Remove();
        foreach(var button in parts)button.Click+=(_,_)=>{part=Array.IndexOf(parts,button);Refresh();};
        complete.Click+=(_,_)=>CompleteCut();
        selector.SelectionChanged+=(_,_)=>{
            if(updating||selector.SelectedIndex<0)return;
            int next=selector.SelectedIndex;
            if(!ApplyCoordinates()){updating=true;selector.SelectedIndex=selected;updating=false;return;}
            selected=next;
            Refresh();
        };
        cutPanel.Children.Add(Tool("放弃轮廓",()=>{polygon.Clear();Refresh();}));
        side.Children.Add(Tool("恢复本页默认",ResetChannel));
        side.Children.Add(hint);
        side.Children.Add(gestures);
        foreach(int i in Enumerable.Range(0,5))
        {
            if(i<2&&!carrier||i==4&&(!plan.Voxel||!aircraft))continue;
            var button=Tool(titles[i],()=>SwitchMode(i));button.Margin=new Thickness(2,2,2,2);button.FontSize=15;button.Height=40;tabs.Children.Add(button);tabButtons[i]=button;
        }
        void Draw()
        {
            layer.Children.Clear();
            if(plan.Voxel&&(lastZoom!=Zoom()||lastCuts!=(mode==4)))
            {
                lastZoom=Zoom();lastCuts=mode==4;art.Source=plan.Draw(model,Zoom(),lastCuts,out counts);
            }
            else if(spr!=null)
            {
                art.Source=spr;art.HorizontalAlignment=HorizontalAlignment.Left;art.VerticalAlignment=VerticalAlignment.Top;
                art.Width=spr.PixelWidth*Zoom();art.Height=spr.PixelHeight*Zoom();
                art.RenderTransform=new TranslateTransform(400+plan.SpriteX*Zoom(),270+plan.SpriteY*Zoom());
            }
            string label=spr!=null?"等距参考  ·  前方 ↘":plan.Voxel?"俯视  ·  前方 →":"未找到图像  ·  坐标参考 →";
            Place(layer,Note(label,Blue,16),18,10);
            Place(layer,Note(scale.ToString("0%"),Grey,16),726,10);
            if(mode==4)
            {
                void Outline(IReadOnlyList<Vector2> v,Brush color,bool closed)
                {
                    for(int i=0;i<v.Count;i++)
                    {
                        var a=Vertex(v[i]);var b=Vertex(v[(i+1)%v.Count]);
                        if(closed||i+1<v.Count)Stroke(layer,a.X,a.Y,b.X,b.Y,color,closed?1:2.5);
                        if(!closed)Ring(layer,a.X,a.Y,5,color).Fill=Deep;
                    }
                }
                foreach(var cut in model.Cuts)Outline(cut.Vertices,colors[cut.Part],true);
                Outline(polygon,colors[part],false);
                return;
            }
            for(int i=0;i<Shown().Count;i++)
            {
                var a=Project(Shown()[i]);
                Brush color=selected==i?Gold:model.Points[mode].Count==0?Blue:Pale;
                if(i==selected)Ring(layer,a.X,a.Y,21,color);
                Ring(layer,a.X,a.Y,15,color).Fill=Deep;
                Place(layer,new TextBlock{Width=30,TextAlignment=TextAlignment.Center,Text=(i+1).ToString(),Foreground=color,FontSize=16,FontWeight=FontWeights.Bold},a.X-15,a.Y-11);
            }
        }

        void LoadInputs()
        {
            updating=true;
            Vector3 v=selected>=0?Shown()[selected]:default;
            for(int i=0;i<3;i++)
            {
                inputs[i].Text=v[i].ToString("0.######",Invariant);
                inputs[i].IsEnabled=selected>=0&&(mode>=2||i!=2);
            }
            dirty=false;updating=false;
        }
        void Refresh()
        {
            foreach(var (i,b) in tabButtons)
            {
                b.Foreground=i==mode?Pale:Grey;
                b.Background=i==mode?ColorOf("#153B38"):Line;
            }
            bool cuts=mode==4;
            gestures.Text=cuts?"滚轮缩放 · 右键撤回顶点\n不会修改原始素材":"滚轮缩放 · 左键添加或拖动\n右键移除 · 原素材保持不变";
            pointPanel.Visibility=cuts?Visibility.Collapsed:Visibility.Visible;
            cutPanel.Visibility=cuts?Visibility.Visible:Visibility.Collapsed;
            undoStep.IsEnabled=history.Count>0||polygon.Count>0;
            apply.IsEnabled=polygon.Count==0;
            if(!cuts)
            {
                selected=Math.Clamp(selected,-1,Shown().Count-1);
                if(selected<0&&Shown().Count>0)selected=0;
                updating=true;
                selector.ItemsSource=Enumerable.Range(1,Shown().Count).Select(i=>titles[mode]+"   /   "+i.ToString("00")).ToArray();
                selector.SelectedIndex=selected;selector.IsEnabled=delete.IsEnabled=set.IsEnabled=selected>=0;
                updating=false;LoadInputs();
                bool custom=model.Points[mode].Count>0;
                heading.Text=titles[mode]+(Shown().Count==0?"  ·  自动":"  /  "+Shown().Count+" 个");
                help.Text=mode switch
                {
                    0=>"乘员靠近时选择最近的上车点。门位离中心 0.1 至 1.8 格。",
                    1=>"从各门附近选择可用落脚点，受地形和占位限制。门位离中心 0.1 至 1.8 格。",
                    _=>"单发逐次轮换，齐射按弹序取点。仅调整发射表现，不增加弹数或赋予武器。"
                };
                hint.Text=(mode<2?"前方为正，右侧为正。":"三个坐标范围为 −8 至 8 格。")+
                    (spr==null?"":"\n等距图按固定朝向估算，实际发射方向随瞄准变化。");
                message.Text=custom?"自定义 · 删除最后一个点将恢复默认":Shown().Count>0?"默认参考 · 编辑后单独覆盖本页":"引擎自动定位 · 点击图像设置第一个点";
            }
            Draw();
            if(cuts)
            {
                heading.Text=model.Cuts.Count>0?"坠毁分件  /  "+model.Cuts.Count+" 处":"坠毁分件  /  默认";
                help.Text="选择部件，沿轮廓逐点单击。完成后，轮廓内整列体素归入该部件。";
                for(int i=0;i<5;i++)
                {
                    parts[i].Background=i==part?ColorOf("#354353"):Line;
                    parts[i].Content=(i==part?"●   ":"    ")+pieces[i]+"     "+counts[i].ToString("N0")+" 体素";
                }
                complete.IsEnabled=polygon.Count>=3;
                hint.Text="未覆盖处沿用默认分件，重叠处以后画的为准。";
                message.Text=polygon.Count>0?$"{pieces[part]} · 已放置 {polygon.Count} 个顶点，右键撤回顶点":"沿用五个预制部件 · 只改变体素归属";
            }
        }
        void SwitchMode(int target)
        {
            if(target==mode||!ApplyCoordinates())return;
            if(polygon.Count>0){message.Text="请先完成切割或放弃当前轮廓。";return;}
            mode=target;selected=-1;Refresh();
        }
        void UndoStep()
        {
            if(polygon.Count>0)polygon.RemoveAt(polygon.Count-1);
            else if(history.TryPop(out var previous))
            {model=ModelLayout.Parse(previous.Text);mode=previous.Mode;lastZoom=-1;selected=-1;}
            Refresh();
        }
        void ResetChannel()
        {
            var old=model.Encode();
            if(mode==4){polygon.Clear();model.Cuts.Clear();lastZoom=-1;}
            else model.Points[mode].Clear();
            if(old!=model.Encode())history.Push((mode,old));
            selected=-1;Refresh();
        }
        void CompleteCut()
        {
            if(polygon.Count<3)return;
            var old=model.Encode();
            model.Cuts.Add((part,polygon.ToArray()));
            try{ModelLayout.Parse(model.Encode());}
            catch(InvalidDataException ex){model=ModelLayout.Parse(old);message.Text=ex.Message;return;}
            history.Push((mode,old));polygon.Clear();lastZoom=-1;Refresh();
        }
        List<Vector3> Materialize()
        {
            var list=model.Points[mode];
            if(list.Count==0)list.AddRange(defaults[mode]);
            return list;
        }
        void Remove()
        {
            if(mode==4){if(polygon.Count>0)UndoStep();return;}
            if(selected<0)return;
            history.Push((mode,model.Encode()));Materialize().RemoveAt(selected);Refresh();
        }
        bool Put(Vector3 v,bool add,bool moving=false)
        {
            if(!float.IsFinite(v.LengthSquared())||Math.Max(Math.Abs(v.X),Math.Max(Math.Abs(v.Y),Math.Abs(v.Z)))>8||
                mode<2&&(v.Length() is <.1f or >1.8f||v.Z!=0))
            {message.Text=mode<2?"门位距离应为 0.1 至 1.8 格。":"坐标应为 −8 至 8 格。";return false;}
            if(add&&Shown().Count>=ModelLayout.MaxPoints){message.Text="每页最多 32 个点。";return false;}
            if(!add&&Shown()[selected]==v)return true;
            if(!moving)history.Push((mode,model.Encode()));
            var list=Materialize();
            if(add){selected=list.Count;list.Add(v);}
            else list[selected]=v;
            if(moving){LoadInputs();Draw();}else Refresh();
            return true;
        }
        bool ApplyCoordinates()
        {
            if(mode==4||selected<0||!dirty)return true;
            return Put(new(LayoutNumber(inputs[0].Text,float.NaN),LayoutNumber(inputs[1].Text,float.NaN),
                LayoutNumber(inputs[2].Text,float.NaN)),false);
        }
        int Hit(Point q)
        {
            for(int i=Shown().Count-1;i>=0;i--)if((Project(Shown()[i])-q).Length<=17)return i;
            return -1;
        }
        string? dragStart=null;Point start=default;
        void Left(Point q)
        {
            if(!ApplyCoordinates())return;
            if(mode==4)
            {
                if(polygon.Count>=ModelLayout.MaxVertices||model.Cuts.Count>=ModelLayout.MaxCuts)
                {message.Text="最多 48 处切割，每处最多 96 个顶点。";return;}
                polygon.Add(Vector2.Clamp(plan.UV(Local(q,0)),Vector2.Zero,Vector2.One));Refresh();return;
            }
            int index=Hit(q);
            if(index<0){Put(Local(q,selected<0?0:Shown()[selected].Z),true);return;}
            selected=index;start=q;dragStart=model.Encode();Refresh();
        }
        layer.MouseLeftButtonDown+=(_,e)=>{Left(e.GetPosition(layer));if(dragStart!=null)layer.CaptureMouse();};
        layer.MouseMove+=(_,e)=>{
            if(dragStart==null||e.LeftButton!=MouseButtonState.Pressed)return;
            Point pos=e.GetPosition(layer);
            if((pos-start).Length>2)Put(Local(pos,Shown()[selected].Z),false,true);
        };
        layer.MouseLeftButtonUp+=(_,_)=>layer.ReleaseMouseCapture();
        layer.LostMouseCapture+=(_,_)=>{
            if(dragStart!=null&&dragStart!=model.Encode())history.Push((mode,dragStart));
            dragStart=null;Refresh();
        };
        layer.MouseRightButtonDown+=(_,e)=>{
            if(dragStart!=null)return;
            if(mode==4){Remove();return;}
            int index=Hit(e.GetPosition(layer));
            if(index>=0){selected=index;Remove();}
        };
        layer.MouseWheel+=(_,e)=>{scale=Math.Clamp(scale*Math.Pow(1.12,e.Delta/120.0),.12,4);Draw();e.Handled=true;};
        Refresh();
        if(checkView!=null)
        {
            if(spr!=null)
            {
                var probe=new Vector3(.52f,.27f,.12f);
                if(Vector3.Distance(Local(Project(probe),probe.Z),probe)>.001f)throw new InvalidDataException("等距投影往返失败");
                Left(Project(new(.5f,.2f,0)));
                checkView(p.Code);
                return;
            }
            if(!plan.Voxel||!carrier||!tabButtons.ContainsKey(4)||Shown().Count!=2)throw new InvalidDataException("夜鹰素材或舱门缺失");
            checkView("boarding");
            Left(Project(new(-.75f,0,0)));
            if(Shown().Count!=3)throw new InvalidDataException("添加舱门失败");
            UndoStep();
            SwitchMode(1);Left(Project(new(-.8f,0,0)));
            SwitchMode(2);Left(Project(new(-.5f,.5f,0)));
            SwitchMode(4);
            if(counts.Sum()!=plan.Samples.Count||counts.Count(n=>n>0)<2)throw new InvalidDataException("默认分件错误");
            int prior=counts[3];part=4;
            foreach(var uv in new Vector2[]{new(0,0),new(.3f,0),new(.3f,1),new(0,1)})Left(Vertex(uv));
            CompleteCut();
            if(counts[3]>=prior||counts.Sum()!=plan.Samples.Count)throw new InvalidDataException("手工切割无效");
            checkView("model-layout");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
