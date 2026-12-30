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
    void SaveLayout(Field f,string raw,Dictionary<Field,string>? deck=null)
    {
        if(!CanLeave())return;
        var changes=new Dictionary<Field,string>(deck??[]){[f]=raw};
        var after=changes.Where(row=>row.Key.Value!=row.Value)
            .Select(row=>new State(row.Key,row.Key.Check(row.Value),null)).ToArray();
        if(after.Length==0)return;
        var before=after.Select(row=>Snapshot(row.F)).ToArray();
        static void RestoreAll(State[] states){foreach(var row in states)row.Restore();}
        RestoreAll(after);mergeNext=false;
        if(after.Length==1)RecordEdit(after[0].F,before[0]);
        else Push(new("素材操作图 · "+data.Index.Owner(f)?.Display,()=>RestoreAll(before),()=>RestoreAll(after),Environment.TickCount64));
        Render();Status.Text="素材设置已应用到草稿，可整体撤销。";
    }
    string LayoutSetting(string file,string section,string key)=>
        data.Files.FirstOrDefault(s=>s.Name==file)?.Fields.LastOrDefault(x=>Store.Eq.Equals(x.Section,section)&&Store.Eq.Equals(x.Key,key))?.Value??"";
    static float LayoutNumber(string s,float fallback)=>
        float.TryParse(s,NumberStyles.Float,Invariant,out float n)&&float.IsFinite(n)?n:fallback;
    static bool Rotor(Page p)=>Value(p,"Helicopter").ToLowerInvariant() is "yes" or "true" or "1";
    bool Airframe(Page p)=>Rotor(p)||p.Group=="飞机"||Number(p,"FlightAltitude")>0||Number(p,"JetHeight")>0;
    StudioAssets.Plan LayoutAsset(Page p,Field f)
    {
        // Use the same art defaults, aliases and HVA calibration as the game.
        UnitArtRules.Reset();
        if(data.Files.FirstOrDefault(s=>s.Name=="artmd.ini") is {} art)
            UnitArtRules.LoadFromIni(art.Codec.GetString(art.BuildChanges()).TrimStart('\uFEFF'));
        var rule=UnitArtRules.Get(f.Key);
        string id=rule?.Image??ArtId(p);
        bool Flag(string s,bool fallback)=>s.ToLowerInvariant() switch
        {
            "yes" or "true" or "1"=>true,"no" or "false" or "0"=>false,_=>fallback
        };
        bool mounted=(p.Group is "载具" or "海军")&&!Rotor(p)&&Number(p,"FlightAltitude")<=0;
        bool turret=mounted&&(rule?.HasTurret??Flag(Value(p,"Turret"),false));
        bool barrel=mounted&&((rule?.HasBarrel??turret)||LayoutSetting("rulesmd.beta.ini","WeaponVehicleMounts",f.Key)!="");
        float pivot=LayoutNumber(LayoutSetting("rulesmd.beta.ini","WeaponPorts",f.Key+".TurretOffset"),
            LayoutNumber(Value(ArtOf(p),"TurretOffset"),0))/256f;
        float scale=rule?.ModelScale??LayoutNumber(LayoutSetting("artmd.ini",id,"ModelScale"),UnitArtRules.DefaultModelScale);
        var plan=assets.OperationAsset(id,p.Group=="建筑",p.Group=="步兵",scale,
            f.Key is "harv" or "gtnk"||Flag(LayoutSetting("rulesmd.beta.ini","WeaponIgnoreHva",f.Key),false),
            turret,barrel,Math.Clamp(pivot,-8,8),Airframe(p));
        if(p.Group=="建筑")
        {
            // Preserve the native SHP anchor. Only the independently loaded
            // TurretAnim VXL is editable in three dimensions.
            string section=p.Code;
            if(plan.Sprite==null&&LayoutSetting("rulesmd.beta.ini","WeaponSiteFallbacks",f.Key) is {Length:>0} alt)
            {
                section=alt;
                plan=assets.OperationAsset(section,true,false,scale,false,false,false,0);
            }
            bool configured=LayoutSetting("rulesmd.beta.ini","WeaponSiteMounts",f.Key)!=""||section!=p.Code||
                LayoutSetting("rulesmd.beta.ini","WeaponDefenses",f.Key)!="";
            string Setting(string key)=>LayoutSetting("rulesmd.beta.ini",section,key) is {Length:>0} local?local:
                LayoutSetting("OriginalBuildings.beta.ini",section,key);
            if(configured&&Flag(Setting("TurretAnimIsVoxel"),false)&&Setting("TurretAnim") is {Length:>0} stem)
            {
                if(stem.EndsWith(".vxl",StringComparison.OrdinalIgnoreCase))stem=stem[..^4];
                var mount=assets.OperationAsset(stem,false,false,UnitArtRules.DefaultModelScale,false,false,false,0,siteTurret:true);
                if(mount.Voxel)plan.SiteTurret=mount;
            }
        }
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

    readonly record struct LayoutEdit(int Mode,string Text,Vector3[] Seats,int Node,int Property);
    static Vector3 Unpose(Vector3 v,Matrix4x4 m,bool normal=false)
    {
        if(!Matrix4x4.Invert(m,out var inverse))return v;
        return normal?Vector3.TransformNormal(v,inverse):Vector3.Transform(v,inverse);
    }
    static Vector3 RoundVector(Vector3 v)=>new(MathF.Round(v.X,5),MathF.Round(v.Y,5),MathF.Round(v.Z,5));

    void BuildLayout(DockPanel body,Page p,Field f,Action<string?> finish,Action<string>? checkView=null,Dictionary<Field,string>? deckChanges=null,
        StudioAssets.Plan? siteMount=null,string? currentDraft=null,MaterialDocument? hosted=null)
    {
        var plan=siteMount??LayoutAsset(p,f);
        var model=ModelLayout.Parse(currentDraft??f.Value);
        string accepted=model.Encode();
        bool carrier=(Number(p,"Passengers")>0&&p.Group!="建筑")||model.Points.Take(2).Any(x=>x.Count>0);
        bool aircraft=Airframe(p);
        const int Turret=ModelLayout.Turret,Barrel=ModelLayout.Barrel,Hangar=ModelLayout.Hangar,Deck=7,Cuts=8,Rig=9,Gauge=10;
        bool groundVehicle=p.Group=="载具"&&!aircraft&&Value(p,"Hover").ToLowerInvariant() is not ("yes" or "true" or "1")
            &&!Store.Eq.Equals(Value(p,"SpeedType"),"Hover");
        SnowTrackGauge GaugeValue()=>model.SnowTracks??SnowTrackGauge.Auto;
        bool hangar=Value(p,"Carrier").ToLowerInvariant() is "yes" or "true" or "1"||Value(p,"StrikeCraft")!=""||model.Points[Hangar].Count>0;
        var deckFields=(data.Files.FirstOrDefault(x=>x.Name=="artmd.ini")?.Fields??[])
            .Where(x=>Store.Eq.Equals(x.Section,p.Code)&&x.Key is "VoxelDeckPad0" or "VoxelDeckPad1" or "VoxelDeckPad2")
            .OrderBy(x=>x.Key).Take(UnitArtRules.DeckPadCountFor(f.Key)).ToArray();
        var deckBase=deckFields.Select(x=>{
            var a=x.Value.Split(',');
            return new Vector3(LayoutNumber(a[0],0),a.Length>1?LayoutNumber(a[1],0):0,a.Length>2?LayoutNumber(a[2],0):0);
        }).ToList();
        var deck=new List<Vector3>();
        float deckScale=UnitArtRules.ModelScaleFor(f.Key)/UnitArtRules.DefaultModelScale;
        int mode=siteMount!=null?Rig:deckFields.Length>0?Deck:hangar?Hangar:carrier?0:plan.Available[1]?Turret:2,selected=-1,part=3;
        string[] titles=["上车点","下车点","主武器","副武器","炮塔","炮管","格纳库","甲板机位","坠毁分件","部件","车辙宽度"];
        bool Single()=>mode is Turret or Barrel or Rig;
        bool FixedSlots()=>Single()||mode is Deck or Gauge;
        string[] pieces=["机头","左翼","右翼","机尾","机身"];
        if(aircraft&&plan.Voxel)plan.RegisterFragments(pieces);
        var rig=new PartTools(plan);
        bool InDegrees()=>mode==Rig&&rig.Angle;
        // Debris colours encode actual model groups, independent of the surrounding UI.
        Brush[] colors=StudioAssets.Plan.Colors.Select(x=>(Brush)new SolidColorBrush(
            Color.FromRgb((byte)(x>>16),(byte)(x>>8),(byte)x))).ToArray();
        var defaults=Enumerable.Range(0,4).Select(i=>LayoutDefaults(p,f,i)).ToList();
        defaults.Add([plan.DefaultPivot]);defaults.Add([Vector3.Zero]);
        defaults.Add([Vector3.Zero]);defaults.Add(deckBase);
        List<Vector3> Custom()=>mode==Rig?[]:mode==Deck?deck:model.Points[mode];
        List<Vector3> DeckSeats()=>deck.Count>0?deck:deckBase;
        List<Vector3> Shown()=>mode==Rig?[rig.Value(model)]:Custom().Count>0?Custom():mode==Hangar&&DeckSeats().Count>0?DeckSeats():defaults[mode];
        var history=new Stack<LayoutEdit>();
        LayoutEdit SnapshotLayout()=>new(mode,model.Encode(),deck.ToArray(),rig.Index,rig.Property);
        bool ChangedSince(LayoutEdit state)=>state.Text!=model.Encode()||!deck.SequenceEqual(state.Seats);
        Vector3 ToScene(Vector3 v)=>mode switch
        {
            Rig=>rig.Handle(model),
            Turret=>Vector3.Transform(Vector3.Transform(plan.Centers[1]-plan.DefaultPivot,model.Pose(ModelLayout.Tower).Local(default))+v,model.BodyTransform()),
            Barrel=>Vector3.Transform(Vector3.Transform(plan.Centers[2]-plan.DefaultPivot,model.Pose(ModelLayout.Tube).Local(default))+v,
                model.TurretTransform(plan.DefaultPivot)*model.BodyTransform()),
            Deck or Hangar=>model.DeckModel(v,deckScale),
            2 or 3 when plan.SiteTurret!=null=>Vector3.Transform(v,model.SiteWeaponFrame()),
            2 or 3 when model.ChangesWeaponFrame=>Vector3.Transform(v,model.WeaponFrame(plan.DefaultPivot,plan.Available[1],0,true)),
            _=>v
        };
        Vector3 FromScene(Vector3 v)=>mode switch
        {
            Deck or Hangar=>Unpose(v,model.BodyTransform())*new Vector3(1,1,ModelLayout.Vertical)/deckScale,
            2 or 3 when model.ChangesWeaponFrame=>Unpose(v,model.WeaponFrame(plan.DefaultPivot,plan.Available[1],0,true)),
            Turret or Barrel=>Unpose(v-ToScene(Vector3.Zero),mode==Barrel?model.TurretTransform(plan.DefaultPivot)*model.BodyTransform():model.BodyTransform(),true),
            _=>v
        };
        var polygon=new List<Vector2>();
        var top=new DockPanel{Margin=new Thickness(2,0,2,9)};
        var footer=new DockPanel{Margin=new Thickness(4,9,0,0)};
        var side=new StackPanel{Margin=new Thickness(13,11,11,13)};
        var sidebar=new ScrollViewer{Content=side,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var sideBox=new Border{Name="MaterialSidebar",Width=288,Margin=new Thickness(12,0,0,0),CornerRadius=new CornerRadius(8),
            Background=ThemeBrush("Raised"),BorderThickness=new Thickness(1),BorderBrush=Line,Child=sidebar};
        DockAt(body,top,Dock.Top);DockAt(body,footer,Dock.Bottom);DockAt(body,sideBox,Dock.Right);
        var workspace=new DockPanel();
        var viewBar=new DockPanel{Margin=new Thickness(3,0,3,8)};
        var viewsStrip=new UniformGrid{Rows=1};
        var viewTools=new StackPanel{Orientation=Orientation.Horizontal};
        if(plan.Voxel)
        {
            DockAt(workspace,viewBar,Dock.Top);
            DockAt(viewBar,viewTools,Dock.Right);
            viewBar.Children.Add(new Border{CornerRadius=new CornerRadius(7),Background=Deep,Padding=new Thickness(3),Child=viewsStrip});
        }
        var panes=Enum.GetValues<LayoutAngle>().Take(plan.Voxel?4:1).Select(a=>new LayoutPane(a,plan)).ToArray();
        void UpdateNodes()
        {
            int current=mode switch {Rig=>rig.Index,Turret=>plan.NodeIndex(ModelLayout.Tower),Barrel=>plan.NodeIndex(ModelLayout.Tube),_=>-1};
            if(plan.Voxel&&plan.Sync(model,mode==Cuts,current,mode==Rig&&rig.Isolated))
                foreach(var pane in panes)pane.Dirty=true;
        }
        var gallery=new UniformGrid{Name="MaterialViews",Rows=plan.Voxel?2:1,Columns=plan.Voxel?2:1};
        foreach(var pane in panes)gallery.Children.Add(pane.Tile);
        workspace.Children.Add(gallery);body.Children.Add(workspace);
        var views=new List<Button>();
        int activeView=plan.Voxel?-1:0;
        bool showMarkers=true;
        var toggleMarkers=Tool("隐藏标记");
        var main=panes[0];
        var pointerFrame=new PointerFrame(body);
        bool partitionDirty=true,lastCuts=false;
        var tabs=new UniformGrid{Rows=1};
        var tabButtons=new Dictionary<int,Button>();
        var actorLabel=Note(p.Display,Ink,17);
        actorLabel.FontWeight=FontWeights.SemiBold;actorLabel.TextWrapping=TextWrapping.NoWrap;
        actorLabel.TextTrimming=TextTrimming.CharacterEllipsis;actorLabel.ToolTip=p.Display;
        actorLabel.VerticalAlignment=VerticalAlignment.Center;
        var badge=new DockPanel{Width=174,Margin=new Thickness(6,0,14,0)};
        badge.Children.Add(new System.Windows.Shapes.Path{Data=Symbol(plan.Voxel?"Cube":"Art"),
            Style=(Style)FindResource("StrokeIcon"),Stroke=Gold,Margin=new Thickness(0,0,10,0)});
        badge.Children.Add(actorLabel);
        DockAt(top,badge,Dock.Left);
        top.Children.Add(tabs);
        void FitPanel(double width)
        {
            sideBox.Width=Math.Clamp(Math.Round(width*.24),width<820?267:282,374);
            badge.Visibility=ShowIf(hosted==null&&width>196+tabs.Children.Count*99);
            if(hosted==null)return;
            bool oneLine=plan.Voxel&&width>=Math.Max(1120,565+tabs.Children.Count*97);
            if(plan.Voxel&&oneLine!=(viewBar.Parent==top))
            {
                (viewBar.Parent as Panel)?.Children.Remove(viewBar);
                DockPanel.SetDock(viewBar,oneLine?Dock.Right:Dock.Top);
                var parent=oneLine?top:workspace;
                parent.Children.Insert(0,viewBar);
            }
            viewBar.Width=oneLine?Math.Clamp(width*.41,522,615):double.NaN;
            viewBar.Margin=oneLine?new Thickness(12,0,1,0):new Thickness(3,0,3,8);
            double tabSpace=width-(oneLine?viewBar.Width+20:12);
            tabs.HorizontalAlignment=HorizontalAlignment.Left;
            tabs.Width=Math.Min(tabSpace,tabs.Children.Count*116);
            if(!plan.Voxel)return;
            bool tight=!oneLine&&width<825&&sideBox.Visibility==Visibility.Visible;
            foreach(var tool in viewTools.Children.OfType<Button>().Take(2))
            {
                if(tool.Tag is not string title)continue;
                tool.Content=tight?null:title;tool.Width=tight?32:double.NaN;
                tool.MinWidth=tight?32:title.Length>2?85:61;
            }
            foreach(var b in views)b.FontSize=tight?12:13;
        }
        body.SizeChanged+=(_,e)=>FitPanel(e.NewSize.Width);
        Button ViewTool(string title,string symbol,Action action)
        {
            var button=Tool(title,action);button.Style=(Style)FindResource("Tool");
            button.Height=32;button.Padding=new Thickness(5,3,5,3);button.Margin=new Thickness(4,0,0,0);
            button.MinWidth=title.Length>2?85:61;button.ToolTip=button.Tag=title;
            System.Windows.Automation.AutomationProperties.SetName(button,title);
            SetSymbol(button,symbol);return button;
        }
        void ModeButton(Button b)
        {
            b.Style=(Style)FindResource("InspectorTab");b.Margin=new Thickness(0);
            b.FontSize=14;b.Height=40;b.Padding=new Thickness(3,6,3,6);tabs.Children.Add(b);
        }
        var message=Note("",Blue,13);message.VerticalAlignment=VerticalAlignment.Center;
        message.TextTrimming=TextTrimming.CharacterEllipsis;message.MaxHeight=43;
        message.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("Text"){Source=message});
        var spr=plan.Sprite;
        double fit=spr==null?150:
            Math.Min(345/Math.Max(40,Math.Max(-plan.SpriteX,plan.SpriteX+spr.PixelWidth)),
                     213/Math.Max(36,Math.Max(-plan.SpriteY,plan.SpriteY+spr.PixelHeight)));
        double Zoom()=>main.Camera.Scale*fit;
        double lift=Math.Clamp(LayoutNumber(LayoutSetting("rulesmd.beta.ini","WeaponPresentation","HeightPerCell"),36.742f),1,256);
        double pivotX=0,pivotY=p.Group=="步兵"?15:0;
        if(p.Group=="建筑"&&LayoutSetting("rulesmd.beta.ini","WeaponSiteMounts",f.Key).Split(',') is [var px,var py])
        {pivotX=LayoutNumber(px,0);pivotY=LayoutNumber(py,0);}
        if(p.Group=="建筑")
        {
            // The SHP canvas is centered on the rear vertex. WeaponScreen
            // uses the center of the building's footprint instead.
            var dims=LayoutSetting("OriginalBuildings.beta.ini","OriginalFoundations",p.Code).Split('x','X');
            float width=dims.Length==2?LayoutNumber(dims[0],1):1;
            float length=dims.Length==2?LayoutNumber(dims[1],1):1;
            pivotX+=15*(width-length);pivotY-=7.5*(width+length);
        }
        var siteImage=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false};
        var composite=plan.SiteTurret==null?null:new LayoutCamera(LayoutAngle.Top,plan.SiteTurret);
        double lastCompositeZoom=-1;
        Point? compositeOrigin=null;
        int[] compositeHits=plan.SiteTurret==null?[]:new int[800*540];
        if(composite!=null)main.Frame.Children.Insert(2,siteImage);
        Point Project(Vector3 v)=>plan.Voxel?main.Camera.Project(v):main.Camera.Origin+
            (spr==null?new System.Windows.Vector(v.X,v.Y):
                new System.Windows.Vector(pivotX+30*(v.X-v.Y),15*(v.X+v.Y)-pivotY-lift*v.Z))*Zoom();
        Vector3 Local(LayoutPane pane,Point q,Vector3 prior)
        {
            if(plan.Voxel)
            {
                var result=FromScene(pane.Camera.Local(q,ToScene(prior),mode<2));
                if(mode is Deck or Hangar or Turret or Barrel||mode is 2 or 3&&model.ChangesWeaponFrame)return RoundVector(result);
                return new(pane.Camera.Angle==LayoutAngle.Front?prior.X:MathF.Round(result.X,4),
                    pane.Camera.Angle==LayoutAngle.Right?prior.Y:MathF.Round(result.Y,4),pane.Top?prior.Z:MathF.Round(result.Z,4));
            }
            float z=prior.Z;
            if(plan.SiteTurret!=null&&model.ChangesSiteMount)
            {
                var a=Project(ToScene(new(0,0,z)));
                var u=Project(ToScene(new(1,0,z)))-a;
                var v=Project(ToScene(new(0,1,z)))-a;
                double det=u.X*v.Y-u.Y*v.X;
                if(Math.Abs(det)<.0001){message.Text="炮塔平面正对边缘，请使用数值输入。";return prior;}
                var d=q-a;
                return new((float)Math.Round((d.X*v.Y-d.Y*v.X)/det,5),(float)Math.Round((u.X*d.Y-u.Y*d.X)/det,5),z);
            }
            var offset=q-main.Camera.Origin;
            double x=offset.X/Zoom(),y=offset.Y/Zoom();
            if(spr!=null){x-=pivotX;y+=pivotY+lift*z;(x,y)=(x/60+y/30,y/30-x/60);}
            return new((float)Math.Round(x,4),(float)Math.Round(y,4),z);
        }
        Point Vertex(Vector2 v)=>Project(plan.Low+(plan.High-plan.Low)*new Vector3(v,0));
        int[] counts=new int[5];
        Point ProjectIn(LayoutPane pane,Vector3 v)=>plan.Voxel?pane.Camera.Project(ToScene(v)):Project(plan.SiteTurret==null?v:ToScene(v));
        var apply=Tool(siteMount!=null?"确认部件":"应用到草稿");
        apply.Name="MaterialCommit";apply.Style=(Style)FindResource("Draft");SetSymbol(apply,"Check");
        void Footer(Button b){DockPanel.SetDock(b,Dock.Right);b.Height=36;b.MinWidth=86;b.Margin=new Thickness(8,0,0,0);footer.Children.Add(b);}
        Footer(apply);
        var cancel=Tool(siteMount!=null?"返回底图":"放弃修改",()=>{
            if(hosted?.Parent!=null)LeaveSiteLayer(hosted);
            else finish(null);
        });
        cancel.Name="MaterialCancel";cancel.Style=(Style)FindResource(siteMount!=null?"Tool":"Danger");
        if(siteMount!=null)SetSymbol(cancel,"Back");
        Footer(cancel);
        var undoStep=Tool("撤销一步");undoStep.Name="MaterialUndo";SetSymbol(undoStep,"Undo");Footer(undoStep);footer.Children.Add(message);
        var heading=Note("",Ink,18);heading.FontWeight=FontWeights.SemiBold;side.Children.Add(heading);
        var subtitle=Note("",Blue,13);subtitle.Margin=new Thickness(0,0,0,6);side.Children.Add(subtitle);
        var help=Note("",ThemeBrush("Ink"),14);help.LineHeight=22;
        help.Margin=new Thickness(0,3,0,8);side.Children.Add(help);
        side.Children.Add(rig.Panel);
        var pointPanel=new StackPanel();side.Children.Add(pointPanel);
        var selector=new ComboBox{Margin=new Thickness(0,9,0,6),MinHeight=34};
        pointPanel.Children.Add(selector);
        var craftMenu=new ComboBox{Margin=new Thickness(0,3,0,10),MinHeight=34};
        pointPanel.Children.Add(craftMenu);
        var craftIds=new[]{"","orca_cv","beag_cv","hornet","asw"};
        craftMenu.ItemsSource=new[]{"不显示参照机","参照机  ·  入侵者","参照机  ·  黑鹰","参照机  ·  黄蜂","参照机  ·  鱼鹰"};
        var craftCache=new Dictionary<string,StudioAssets.Plan>();
        int deckCraft=f.Key=="dest"?4:1,bayCraft=3;
        var inputs=new TextBox[3];
        var steps=new List<(Button Button,int Axis,float Amount)>();
        string[] angles=["翻滚","俯仰","偏航"];
        var axes=new TextBlock[3];
        string[] names=["前后","侧向","高度"];
        bool updating=false,dirty=false;
        for(int i=0;i<3;i++)
        {
            var line=new DockPanel{Margin=new Thickness(0,3,0,3),Height=34};
            var title=axes[i]=Note(names[i]+"  ·  格",Grey,13);title.Width=70;title.VerticalAlignment=VerticalAlignment.Center;line.Children.Add(title);
            foreach(int dir in new[]{1,-1})
            {
                var step=Tool(dir>0?"＋":"−");step.Width=32;step.Padding=new Thickness(1);step.Margin=new Thickness(4,0,0,0);
                step.ToolTip="单击微调 0.01 格，按住 Shift 调整 0.1 格";
                steps.Add((step,i,dir*.01f));DockPanel.SetDock(step,Dock.Right);line.Children.Add(step);
            }
            var box=inputs[i]=new TextBox{Name="MaterialAxis"+i,FontSize=14,Padding=new Thickness(8,4,6,4)};

            line.Children.Add(box);pointPanel.Children.Add(line);
        }
        var set=Tool("更新坐标");set.Name="MaterialSet";set.Style=(Style)FindResource("DraftAction");
        set.Height=35;pointPanel.Children.Add(set);
        side.Children.Add(rig.Details);side.Children.Add(rig.Actions);
        var delete=Tool("移除选中点");delete.Style=(Style)FindResource("Tool");delete.Foreground=ThemeBrush("Error");pointPanel.Children.Add(delete);
        var cutPanel=new StackPanel();side.Children.Add(cutPanel);
        var parts=new Button[5];
        for(int i=0;i<5;i++)
        {
            var button=parts[i]=Tool("");
            button.Foreground=colors[i];cutPanel.Children.Add(button);
        }
        var complete=Tool("完成切割");complete.Style=(Style)FindResource("DraftAction");cutPanel.Children.Add(complete);
        var hint=Note("",Blue,13);
        var gestures=Note("",Grey);
        var resetChannel=Tool("恢复本页默认");resetChannel.Style=(Style)FindResource("Tool");
        resetChannel.Foreground=ThemeBrush("Error");SetSymbol(resetChannel,"Reset");
        int gaugeHandle=0;
        var gauge=new GaugeEditor();
        float widthFallback=groundVehicle?Math.Max(.1f,(float)Number(p,"FootprintWidth",1)):1;
        gauge.Commit+=()=>ApplyCoordinates();
        side.Children.Add(gauge.Panel);
        var sources=deckFields.Prepend(f).ToArray();
        string[] Backing()=>sources.Select(field=>field.Value).ToArray();
        var backing=Backing();
        bool HasEdits()=>dirty || (mode==Gauge&&gauge.Dirty) || polygon.Count>0 ||
            !String.Equals(model.Encode(),accepted,StringComparison.Ordinal) || deck.Count!=0&&!deck.SequenceEqual(deckBase);
        void NotifyEdit()
        {
            if(hosted==null)return;
            bool pending=HasEdits();
            apply.IsEnabled=polygon.Count==0&&(pending||siteMount!=null);
            cancel.IsEnabled=siteMount!=null||pending;
            if(material==hosted)MarkMaterial(pending||hosted.Parent?.Pending()==true);
        }
        bool Submit()
        {
            if(polygon.Count>0){message.Text="请先完成切割或放弃轮廓。";return false;}
            if(!ApplyCoordinates())
            {
                if(hosted!=null)ShowMaterialControls(true);
                return false;
            }
            if(hosted!=null&&!AllowMaterialSave(hosted))return false;
            if(deckChanges!=null)
            {
                deckChanges.Clear();
                for(int i=0;i<deck.Count;i++)
                    if(deck[i]!=deckBase[i])deckChanges[deckFields[i]]=FormattableString.Invariant($"{deck[i].X:R},{deck[i].Y:R},{deck[i].Z:R}");
            }
            var raw=model.Encode();
            finish(raw);
            if(hosted!=null&&siteMount==null)
            {
                accepted=raw;backing=Backing();
                if(deck.Count!=0){deckBase.Clear();deckBase.AddRange(deck);deck.Clear();}
                history.Clear();Refresh();
                message.Text="草稿已更新，可继续编辑。正式输出前可查看改动。";
            }
            return true;
        }
        if(hosted!=null)
        {
            hosted.Pending=HasEdits;
            hosted.Commit=Submit;
            hosted.Conflict=()=>!Backing().SequenceEqual(backing);
            hosted.Applied=()=>sources.Any(field=>field.Changed);
            // Base art and unit changes can affect the view independently of
            // the fields this editor writes. Refresh a clean view on re-entry.
            var inputsAtOpen=p.Fields.Concat(ArtOf(p).Fields).Except(sources)
                .Select(field=>(Field:field,field.Value)).ToArray();
            hosted.Stale=()=>inputsAtOpen.Any(item=>item.Field.Value!=item.Value);
            hosted.Undo=()=>{if(undoStep.IsEnabled)UndoStep();};
            hosted.ShowControls=visible=>{
                sideBox.Visibility=ShowIf(visible);
                if(body.ActualWidth>0)FitPanel(body.ActualWidth);
            };
            gauge.WidthInput.TextChanged+=(_,_)=>{if(gauge.Dirty)NotifyEdit();};
            gauge.BandInput.TextChanged+=(_,_)=>{if(gauge.Dirty)NotifyEdit();};
        }
        foreach(var box in inputs)box.TextChanged+=(_,_)=>{if(!updating){dirty=true;NotifyEdit();}};
        apply.Click+=(_,_)=>RunAction(()=>{ClearMaterialNotice();Submit();});
        craftMenu.SelectionChanged+=(_,_)=>{
            if(updating||craftMenu.SelectedIndex<0)return;
            if(mode==Deck)deckCraft=craftMenu.SelectedIndex;else bayCraft=craftMenu.SelectedIndex;
            Draw();
        };
        foreach(var (button,axis,amount) in steps)button.Click+=(_,_)=>{
            if(selected<0||!ApplyCoordinates())return;
            var v=Shown()[selected];
            v[axis]=MathF.Round(v[axis]+amount*(InDegrees()?100:1)*((Keyboard.Modifiers&ModifierKeys.Shift)!=0?10:1),5);
            Put(v,false);
        };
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
        var dropOutline=Tool("放弃轮廓",()=>{polygon.Clear();Refresh();});
        dropOutline.Style=(Style)FindResource("Danger");cutPanel.Children.Add(dropOutline);
        resetChannel.Click+=(_,_)=>ResetChannel();side.Children.Add(resetChannel);
        var tips=new StackPanel{Visibility=Visibility.Collapsed};
        tips.Children.Add(hint);tips.Children.Add(gestures);
        var toggleTips=Tool("操作提示");toggleTips.Style=(Style)FindResource("Tool");
        toggleTips.HorizontalContentAlignment=HorizontalAlignment.Left;
        SetSymbol(toggleTips,"Down");
        toggleTips.Click+=(_,_)=>{
            bool expand=tips.Visibility!=Visibility.Visible;
            tips.Visibility=ShowIf(expand);SetSymbol(toggleTips,expand?"Up":"Down");
            if(expand)Dispatcher.InvokeAsync(()=>tips.BringIntoView(),System.Windows.Threading.DispatcherPriority.Loaded);
        };
        side.Children.Add(new Border{BorderBrush=Line,BorderThickness=new Thickness(0,1,0,0),Child=toggleTips,Margin=new Thickness(0,6,0,0)});
        tips.Children.Add(Note("中键拖动平移当前视图，双击中键复位。",Blue,13));
        side.Children.Add(tips);
        void ResetPart(bool all)
        {
            var old=SnapshotLayout();
            rig.Set(model,null,all);
            if(ChangedSince(old))history.Push(old);
            Refresh();
        }
        void FocusPart()
        {
            var center=rig.Handle(model);
            foreach(var pane in panes){pane.Camera.Focus(center);pane.Dirty=true;}
            Draw();
        }
        if(plan.Voxel)rig.Build(ApplyCoordinates,Refresh,FocusPart,()=>ResetPart(false),()=>Put(rig.Node.GeometricCenter,false,force:true));
        if(plan.SiteTurret is {} mounted)
        {
            var button=Tool("部件 · 炮塔",()=>{
                if(!ApplyCoordinates())return;
                if(hosted==null)return;
                EnterSiteMount(hosted,mounted,model.Encode(),result=>{
                    if(result==model.Encode())return;
                    history.Push(SnapshotLayout());
                    model=ModelLayout.Parse(result);
                    Refresh();
                });
            });
            button.Name="SiteMount";button.ToolTip="单独调整建筑的体素炮塔，保留原始建筑底图";
            ModeButton(button);button.Foreground=Blue;
            var overlay=Tool("隐藏炮塔");
            overlay.Click+=(_,_)=>{
                bool visible=siteImage.Visibility!=Visibility.Visible;
                siteImage.Visibility=visible?Visibility.Visible:Visibility.Hidden;
                overlay.Content=visible?"隐藏炮塔":"显示炮塔";
                Draw();
            };
            ModeButton(overlay);overlay.Foreground=Blue;
        }
        foreach(int i in new[]{Rig,Deck,Hangar,0,1,Turret,Barrel,2,3,Gauge,Cuts})
        {
            if(siteMount!=null&&i!=Rig)continue;
            if(i==Rig&&!plan.Voxel||i==Gauge&&!groundVehicle||i<2&&!carrier||i==Cuts&&(!plan.Voxel||!aircraft)||i==Turret&&!plan.Available[1]||
                i==Barrel&&!plan.Available[2]||i==Deck&&deckFields.Length==0||i==Hangar&&!hangar)continue;
            var button=Tool(titles[i],()=>SwitchMode(i));button.Name="MaterialTab"+i;ModeButton(button);tabButtons[i]=button;
        }
        FitPanel(1000);
        if(tabs.Children.Count==1){tabs.HorizontalAlignment=HorizontalAlignment.Left;tabs.Width=102;}
        void View(int index)
        {
            activeView=index;
            gallery.Rows=gallery.Columns=index<0?2:1;
            for(int i=0;i<panes.Length;i++)
            {
                panes[i].Tile.Visibility=index<0||i==index?Visibility.Visible:Visibility.Collapsed;
                SetSymbol(panes[i].Expand,index<0?"Maximize":"Restore");
                string hint=index<0?"放大此视图":"返回四视图";
                panes[i].Expand.ToolTip=hint;
                System.Windows.Automation.AutomationProperties.SetName(panes[i].Expand,hint);
            }
            for(int i=0;i<views.Count;i++)
            {
                views[i].Foreground=i==index+1?Blue:Grey;
                views[i].Background=i==index+1?ThemeBrush("Selected"):Brushes.Transparent;
            }
            Draw();
        }
        void FitViews()
        {
            var (lo,hi)=plan.VisibleBounds();
            if(mode==Rig&&!rig.Empty)
            {
                var v=rig.Handle(model);
                lo=Vector3.Min(lo,v);hi=Vector3.Max(hi,v);
            }
            if(mode==Cuts){lo=plan.Low;hi=plan.High;}
            foreach(var pane in panes){pane.Camera.FrameBounds(lo,hi);pane.Dirty=true;}
            Draw();
        }
        void ResetViews()
        {
            foreach(var pane in panes){pane.Camera.Reset();pane.Dirty=true;}
            Draw();
        }
        if(plan.Voxel)
        {
            foreach(var pane in panes)
            {
                int paneIndex=Array.IndexOf(panes,pane);
                pane.Expand.Name="ExpandPane"+paneIndex;
                pane.Expand.Click+=(_,_)=>View(activeView<0?paneIndex:-1);
            }
            string[] viewNames=["四视图","俯视","正视","右视","立体"];
            for(int i=0;i<viewNames.Length;i++)
            {
                int index=i-1;
                var button=Tool(viewNames[i],()=>View(index));button.Name="ViewPane"+i;button.Style=(Style)FindResource("Tool");
                button.Padding=new Thickness(3,2,3,2);button.Margin=new Thickness(1,0,1,0);button.Height=30;
                views.Add(button);viewsStrip.Children.Add(button);
            }
            var fitScene=ViewTool("适配","Focus",FitViews);
            fitScene.ToolTip="将已移动、旋转的部件和当前标记放回画面，保留观察角度";
            viewTools.Children.Add(fitScene);
            viewTools.Children.Add(ViewTool("复位视角","Reset",ResetViews));
            toggleMarkers.Style=(Style)FindResource("Tool");toggleMarkers.Padding=new Thickness(7,4,7,4);
            toggleMarkers.MinWidth=74;
            toggleMarkers.Click+=(_,_)=>{
                showMarkers=!showMarkers;toggleMarkers.Content=showMarkers?"隐藏标记":"显示标记";
                Draw();
            };
            viewTools.Children.Add(toggleMarkers);
            if(hosted!=null)FitPanel(1000);
        }
        void Draw()
        {
            pointerFrame.Cancel();
            NotifyEdit();
            StudioAssets.Plan? plane=null;
            if((mode is Deck or Hangar)&&craftMenu.SelectedIndex>0&&plan.Voxel)
            {
                var type=craftIds[craftMenu.SelectedIndex];
                if(!craftCache.TryGetValue(type,out plane))
                {
                    var rule=UnitArtRules.Get(type);
                    plane=assets.OperationAsset(UnitArtRules.ImageFor(type),false,false,
                        UnitArtRules.ModelScaleFor(type)*(rule?.DockScale??1),false,false,false,0);
                    if(plane.Voxel)plane.Sync(ModelLayout.Parse(LayoutSetting("rulesmd.beta.ini",ModelLayout.Section,type)),false,-1,false);
                    craftCache.Add(type,plane);
                }
                if(!plane.Voxel)message.Text="缺少参照机模型，仍可调整挂点。";
            }
            if(plan.PlaceAircraft(plane,plane==null?[]:Shown().Take(6).Select(ToScene).ToArray()))
                foreach(var pane in panes)pane.Dirty=true;
            if(plan.Voxel&&(partitionDirty||lastCuts!=(mode==Cuts)))
            {
                lastCuts=mode==Cuts;
                if(partitionDirty&&aircraft)counts=plan.Partition(model);
                partitionDirty=false;
                foreach(var pane in panes)pane.Dirty=true;
            }
            UpdateNodes();
            PaintViews(false);
        }
        void PaintCameras()=>PaintViews(true);
        void PaintViews(bool dirtyOnly)
        {
            if(plan.Voxel)LayoutPane.Rasterize(panes,plan,mode==Cuts);
            foreach(var pane in panes)
                if(pane.Tile.Visibility==Visibility.Visible&&(!dirtyOnly||pane.Dirty))PaintPane(pane);
        }
        void PaintPane(LayoutPane pane)
        {
            var layer=pane.Overlay;
            var art=pane.Art;
            layer.Children.Clear();
            bool small=activeView<0;
            if(plan.Voxel)pane.Paint(small);
            else
            {
                pane.Dirty=false;
                pane.RedrawGrid();
                if(spr!=null)
                {
                    art.Source=spr;art.HorizontalAlignment=HorizontalAlignment.Left;art.VerticalAlignment=VerticalAlignment.Top;
                    art.Width=spr.PixelWidth*Zoom();art.Height=spr.PixelHeight*Zoom();
                    art.RenderTransform=new TranslateTransform(main.Camera.Origin.X+plan.SpriteX*Zoom(),main.Camera.Origin.Y+plan.SpriteY*Zoom());
                }
                bool showTurret=siteImage.Visibility==Visibility.Visible&&plan.SiteTurret!=null;
                if(plan.SiteTurret is {} gun&&composite!=null&&showTurret)
                {
                    var changed=gun.Sync(model,false,-1,false);
                    if(changed||lastCompositeZoom!=Zoom()||compositeOrigin!=main.Camera.Origin||siteImage.Source==null)
                    {
                        lastCompositeZoom=Zoom();
                        compositeOrigin=main.Camera.Origin;
                        composite.AlignToSprite(Project(default),(float)Zoom());
                        siteImage.Source=main.Raster.Render(gun,siteImage.Source as System.Windows.Media.Imaging.WriteableBitmap,
                            composite,false,compositeHits);
                    }
                }
                Place(layer,Note(showTurret?"底图与炮塔  ·  装配参考":spr!=null?"二维原帧  ·  前方 ↘":"未找到图像  ·  坐标参考 →",Blue,16),18,10);
                Place(layer,Note(main.Camera.Scale.ToString("0%"),Grey,16),726,10);
            }
            if(!showMarkers&&mode!=Cuts)return;
            if(mode==Rig){rig.Paint(pane,model,small);return;}
            if(mode==Gauge)
            {
                gauge.Paint(pane,GaugeValue(),v=>ProjectIn(pane,v),small);
                return;
            }
            if(mode==Cuts)
            {
                if(!pane.Top)return;
                void Outline(IReadOnlyList<Vector2> v,Brush color,bool closed)
                {
                    for(int i=0;i<v.Count;i++)
                    {
                        var a=Vertex(v[i]);var b=Vertex(v[(i+1)%v.Count]);
                        if(closed||i+1<v.Count)Stroke(layer,a.X,a.Y,b.X,b.Y,color,(closed?1:2.5)*(small?1.8:1));
                        if(!closed)Ring(layer,a.X,a.Y,small?9:5,color).Fill=Deep;
                    }
                }
                foreach(var cut in model.Cuts)Outline(cut.Vertices,colors[cut.Part],true);
                Outline(polygon,colors[part],false);
                return;
            }
            // Keep coincident ports independently selectable without moving their anchors.
            pane.Labels.Clear();
            double r=small?23:14;
            for(int i=0;i<Shown().Count;i++)
            {
                var actual=ProjectIn(pane,Shown()[i]);
                Point label=actual;
                if(actual.X>=0&&actual.X<=800&&actual.Y>=0&&actual.Y<=540)
                {
                    bool Clear(Point pos)
                    {
                        foreach(var previous in pane.Labels)
                            if((pos-previous).Length<2.4*r)return false;
                        return pos.X>=r&&pos.Y>=r&&pos.X<=800-r&&pos.Y<=540-r;
                    }
                    if(!Clear(label))
                    {
                        for(int k=0;k<40;k++)
                        {
                            double angle=k*Math.PI/4;
                            double delta=(1+k/8)*2.8*r;
                            var candidate=actual+new System.Windows.Vector(Math.Cos(angle)*delta,Math.Sin(angle)*delta);
                            if(!Clear(candidate))continue;
                            label=candidate;break;
                        }
                        Stroke(layer,actual.X,actual.Y,label.X,label.Y,selected==i?Gold:Blue,small?3:2);
                    }
                }
                pane.Labels.Add(label);
            }
            for(int i=0;i<pane.Labels.Count;i++)
            {
                var a=pane.Labels[i];
                Brush color=selected==i?Gold:Custom().Count==0?Blue:Pale;
                if(i==selected)Ring(layer,a.X,a.Y,r*1.32,color).StrokeThickness=small?2.6:1.5;
                var dot=Ring(layer,a.X,a.Y,r,color);dot.Fill=Deep;dot.StrokeThickness=small?2.8:1.5;
                Place(layer,new TextBlock{Width=2*r,TextAlignment=TextAlignment.Center,Text=(i+1).ToString(),Foreground=color,
                    FontSize=r*1.08,FontWeight=FontWeights.Bold},a.X-r,a.Y-r*.74);
            }
        }

        void LoadInputs(bool valuesOnly=false)
        {
            updating=true;
            Vector3 v=selected<0?default:mode==Rig?rig.Value(model):Shown()[selected];
            for(int i=0;i<3;i++)
            {
                string text=v[i].ToString("0.######",Invariant);
                if(inputs[i].Text!=text)inputs[i].Text=text;
                if(valuesOnly)continue;
                System.Windows.Automation.AutomationProperties.SetName(inputs[i],InDegrees()?angles[i]+"角度":names[i]+"位置");
                axes[i].Text=InDegrees()?angles[i]+"  ·  °":names[i]+"  ·  格";
                inputs[i].IsEnabled=selected>=0&&(mode>=2||i!=2)&&(mode!=Rig||!rig.Empty);
            }
            if(!valuesOnly)foreach(var item in steps)
            {
                item.Button.IsEnabled=inputs[item.Axis].IsEnabled;
                item.Button.ToolTip=InDegrees()?"微调 1°，按住 Shift 调整 10°":"微调 0.01 格，按住 Shift 调整 0.1 格";
            }
            dirty=false;updating=false;
        }
        void Refresh()
        {
            if(plan.Voxel&&partitionDirty&&aircraft)
            {
                counts=plan.Partition(model);partitionDirty=false;
                foreach(var pane in panes)pane.Dirty=true;
            }
            UpdateNodes();
            foreach(var (i,b) in tabButtons)
            {
                bool modified=i==Rig?model.Poses.Count>0:i==Gauge?model.SnowTracks!=null:i==Cuts?model.Cuts.Count>0:i==Deck?deck.Count>0:model.Points[i].Count>0;
                b.Content=titles[i]+(modified?"  •":"");
                b.Foreground=i==mode?Blue:modified?Gold:Grey;
                b.BorderBrush=i==mode?Blue:Brushes.Transparent;
            }
            bool cuts=mode==Cuts;
            rig.Actions.Visibility=rig.Panel.Visibility=rig.Details.Visibility=mode==Rig?Visibility.Visible:Visibility.Collapsed;
            set.Content=InDegrees()?"更新角度":"更新坐标";
            toggleMarkers.Visibility=cuts?Visibility.Collapsed:Visibility.Visible;
            gestures.Text=cuts?"滚轮缩放 · 右键撤回顶点\n不会修改原始素材":"滚轮缩放 · 左键添加或拖动\n右键移除 · 原素材保持不变";
            if(plan.Voxel)
            {
                gestures.Text=cuts?"俯视图绘制轮廓，右键撤回顶点。其他视图查看分件。":"在三视图中点选、拖动或右键移除。立体图拖动旋转，滚轮缩放当前视图。";
                foreach(var pane in panes)pane.Overlay.Cursor=pane.Orbit?Cursors.Hand:cuts&&!pane.Top?Cursors.Arrow:Cursors.Cross;
            }
            subtitle.Text=mode switch
            {
                Turret=>"车体坐标   /   炮塔旋转中心",
                Barrel=>"炮塔坐标   /   炮管偏移",
                Deck=>"舰体坐标   /   固定停机位",
                Hangar=>"母舰坐标   /   放飞与回收",
                Cuts=>"机体分区   /   俯视切割",
                0 or 1=>"载具坐标   /   地面舱门",
                _=>"本地坐标   /   发射位置"
            };
            resetChannel.Content=mode==Rig?"重置所选部件":mode==Deck?"还原本次机位调整":"恢复本页默认";
            pointPanel.Visibility=cuts||mode==Gauge?Visibility.Collapsed:Visibility.Visible;
            gauge.Panel.Visibility=mode==Gauge?Visibility.Visible:Visibility.Collapsed;
            cutPanel.Visibility=cuts?Visibility.Visible:Visibility.Collapsed;
            undoStep.IsEnabled=history.Count>0||polygon.Count>0;
            apply.IsEnabled=polygon.Count==0;
            if(mode==Gauge)
            {
                gauge.Measure(plan,widthFallback);
                heading.Text=model.SnowTracks==null?"车辙宽度  ·  自动":"车辙宽度  ·  自定义";
                subtitle.Text=plan.Voxel?"按车体宽度等比缩放":"缺少体素车身，按占地宽度估算";
                help.Text="拖动金色外沿调节总宽，拖动蓝色内沿调节单道宽度。左右两侧同步变化。";
                gauge.Display(GaugeValue());
                hint.Text="总外宽为车宽的 20% 至 160%。单道宽为总外宽的 5% 至 45%。";
                gestures.Text=plan.Voxel?"俯视和正视可拖动圆点。滚轮缩放，立体图可旋转。":"拖动圆点调整宽度，滚轮缩放。";
                resetChannel.Content="恢复自动宽度";
                message.Text="仅标注尺寸  ·  雪地车辙在游戏中显示";
                foreach(var pane in panes)pane.Overlay.Cursor=pane.Orbit?Cursors.Hand:pane.Top?Cursors.SizeNS:
                    pane.Camera.Angle==LayoutAngle.Front?Cursors.SizeWE:Cursors.Arrow;
                Draw();return;
            }
            if(!cuts)
            {
                selected=Math.Clamp(selected,-1,Shown().Count-1);
                if(selected<0&&Shown().Count>0)selected=0;
                updating=true;
                selector.Visibility=Single()?Visibility.Collapsed:Visibility.Visible;
                delete.Visibility=FixedSlots()?Visibility.Collapsed:Visibility.Visible;
                craftMenu.Visibility=mode is Deck or Hangar?Visibility.Visible:Visibility.Collapsed;
                craftMenu.SelectedIndex=mode==Deck?deckCraft:bayCraft;
                selector.ItemsSource=Enumerable.Range(1,Shown().Count).Select(i=>titles[mode]+"   /   "+i.ToString("00")).ToArray();
                selector.SelectedIndex=selected;selector.IsEnabled=delete.IsEnabled=set.IsEnabled=selected>=0;
                updating=false;LoadInputs();
                bool custom=Custom().Count>0;
                heading.Text=Single()?titles[mode]+"位置":titles[mode]+(Shown().Count==0?"  ·  自动":"  /  "+Shown().Count+" 个");
                help.Text=mode switch
                {
                    Turret=>"拖动绿色炮塔上的标记，炮管会一起移动。数值是旋转中心相对车体原点的位置。",
                    Barrel=>"拖动炮管标记调整装配位置。炮塔保持原位，炮管仍会随炮塔旋转和后坐。",
                    Deck=>"选择编号后拖动机位。参照机只用于观察停放间距，机位数量保持不变。",
                    Hangar=>"自动出击的舰载机按编号循环放飞，返回同一挂点。与甲板停机位分别设置。",
                    0=>"乘员靠近时选择最近的上车点。门位离中心 0.1 至 1.8 格。",
                    1=>"从各门附近选择可用落脚点，受地形和占位限制。门位离中心 0.1 至 1.8 格。",
                    _=>"单发逐次轮换，齐射按弹序取点。仅调整发射表现，不增加弹数或赋予武器。"
                };
                hint.Text=(mode<2?"前方为正，右侧为正。":"三个坐标范围为 −8 至 8 格。")+
                    (spr==null?"":"\n原帧按固定朝向估算，实际发射方向随瞄准变化。");
                if(plan.Voxel)hint.Text+=mode<2?"\n在俯视图添加门位，正视和右视可水平微调。":"\n正视调整侧向和高度，右视调整前后和高度。未显示的轴沿用选中点坐标。";
                message.Text=custom?"自定义 · 删除最后一个点将恢复默认":Shown().Count>0?"默认参考 · 编辑后单独覆盖本页":"引擎自动定位 · 点击图像设置第一个点";
                if(FixedSlots())
                {
                    gestures.Text="拖动标记或点击空白处重新定位。\n拖动立体图旋转，滚轮缩放。";
                    message.Text=mode==Deck?"编辑实体甲板机位 · 不改变载机容量":"绿色为选中部件 · 金色标记用于拖动";
                }
                if(mode==Deck||mode==Hangar)
                {
                    hint.Text="甲板坐标随模型缩放。俯视调平面位置，正视和右视调高度。";
                    if(mode==Hangar&&Shown().Count>6)hint.Text+=" 仅预览前六架参照机。";
                    if(mode==Hangar)message.Text=custom?"自定义收放位置 · 不改变出击数量":"沿用甲板放飞，默认回收至第一机位";
                }
                if(Single())hint.Text="前后、侧向、高度分别以向前、向右、向上为正。按住 Shift 可加大微调步长。";
                if(mode==Rig)
                {
                    rig.Update(model,heading,subtitle,help,hint,gestures,message);
                    set.IsEnabled=!rig.Empty;
                    if(siteMount!=null)
                    {
                        heading.Text="建筑"+plan.Labels[rig.Index]+"   /   "+rig.Title;
                        message.Text="独立体素炮塔   ·   确认后回到建筑底图";
                    }
                }
            }
            Draw();
            if(cuts)
            {
                heading.Text=model.Cuts.Count>0?"坠毁分件  /  "+model.Cuts.Count+" 处":"坠毁分件  /  默认";
                help.Text="选择部件，在俯视图逐点单击。完成后，轮廓内整列体素归入该部件。";
                for(int i=0;i<5;i++)
                {
                    parts[i].Background=i==part?ColorOf("PartActive"):Line;
                    parts[i].Content=(i==part?"●   ":"    ")+pieces[i]+"     "+counts[i].ToString("N0")+" 体素";
                }
                complete.IsEnabled=polygon.Count>=3;
                hint.Text="在原始姿态上切割。未覆盖处沿用默认分件，重叠处以后画的为准。";
                message.Text=polygon.Count>0?$"{pieces[part]} · 已放置 {polygon.Count} 个顶点，右键撤回顶点":"沿用五个预制部件 · 只改变体素归属";
            }
        }
        void SwitchMode(int target)
        {
            if(target==mode||!ApplyCoordinates())return;
            if(polygon.Count>0){message.Text="请先完成切割或放弃当前轮廓。";return;}
            if(target==Rig&&mode is Turret or Barrel)
                rig.Index=plan.NodeIndex(mode==Turret?ModelLayout.Tower:ModelLayout.Tube);
            mode=target;selected=-1;sidebar.ScrollToTop();
            if(mode==Cuts&&activeView>0||mode==Gauge&&activeView>1)View(-1);
            if(!showMarkers){showMarkers=true;toggleMarkers.Content="隐藏标记";}
            Refresh();
        }
        void UndoStep()
        {
            if(polygon.Count>0)polygon.RemoveAt(polygon.Count-1);
            else if(history.TryPop(out var previous))
            {model=ModelLayout.Parse(previous.Text);deck=previous.Seats.ToList();mode=previous.Mode;rig.Index=previous.Node;rig.Property=previous.Property;partitionDirty=true;selected=-1;}
            Refresh();
        }
        void ResetChannel()
        {
            if(mode==Rig){ResetPart(true);return;}
            var old=SnapshotLayout();
            if(mode==Cuts){polygon.Clear();model.Cuts.Clear();partitionDirty=true;}
            else if(mode==Gauge)model.SnowTracks=null;
            else Custom().Clear();
            if(ChangedSince(old))history.Push(old);
            selected=-1;Refresh();
        }
        void CompleteCut()
        {
            if(polygon.Count<3)return;
            var old=SnapshotLayout();
            model.Cuts.Add((part,polygon.ToArray()));
            try{ModelLayout.Parse(model.Encode());}
            catch(InvalidDataException ex){model=ModelLayout.Parse(old.Text);message.Text=ex.Message;return;}
            history.Push(old);polygon.Clear();partitionDirty=true;Refresh();
        }
        List<Vector3> Materialize()
        {
            var list=Custom();
            if(list.Count==0)list.AddRange(Shown());
            return list;
        }
        void Remove()
        {
            if(mode==Cuts){if(polygon.Count>0)UndoStep();return;}
            if(selected<0||FixedSlots())return;
            history.Push(SnapshotLayout());Materialize().RemoveAt(selected);Refresh();
        }
        void PaintMovement()
        {
            if(mode==Gauge)gauge.Display(GaugeValue());
            else LoadInputs(true);
            Draw();
        }
        bool Put(Vector3 v,bool add,bool moving=false,bool force=false)
        {
            if((mode is Deck or Hangar)&&v.Z<0){message.Text="舰载机高度不能低于零。";return false;}
            if(!float.IsFinite(v.LengthSquared())||Math.Max(Math.Abs(v.X),Math.Max(Math.Abs(v.Y),Math.Abs(v.Z)))>(InDegrees()?360:8)||
                mode<2&&(v.Length() is <.1f or >1.8f||v.Z!=0))
            {message.Text=InDegrees()?"角度应为 −360° 至 360°。":mode<2?"门位距离应为 0.1 至 1.8 格。":"坐标应为 −8 至 8 格。";return false;}
            if(add&&Shown().Count>=ModelLayout.MaxPoints){message.Text="每页最多 32 个点。";return false;}
            if(!force&&!add&&Shown()[selected]==v)return true;
            if(mode==Rig)
            {
                if(rig.Empty)return false;
                var old=moving?default:SnapshotLayout();
                try{rig.Set(model,v);}
                catch(InvalidDataException ex){message.Text=ex.Message;return false;}
                if(!moving&&ChangedSince(old))history.Push(old);
                if(moving)pointerFrame.Request(PaintMovement);else Refresh();
                return true;
            }
            if(!moving)history.Push(SnapshotLayout());
            var list=Materialize();
            if(add){selected=list.Count;list.Add(v);}
            else list[selected]=v;
            if(moving)pointerFrame.Request(PaintMovement);else Refresh();
            return true;
        }
        bool ApplyCoordinates()
        {
            if(mode==Gauge)
            {
                if(!gauge.Dirty)return true;
                if(!gauge.Read(out var value))
                {message.Text="总外宽应为 20% 至 160%，单道宽应为 5% 至 45%。";return false;}
                if(value!=GaugeValue())
                {
                    history.Push(SnapshotLayout());
                    model.SnowTracks=value;
                }
                Refresh();return true;
            }
            if(mode==Cuts||selected<0||!dirty)return true;
            var coords=Shown()[selected];
            for(int i=0;i<3;i++)
                if(inputs[i].Text!=coords[i].ToString("0.######",Invariant))
                    coords[i]=LayoutNumber(inputs[i].Text,float.NaN);
            if(coords==Shown()[selected]){LoadInputs();NotifyEdit();return true;}
            return Put(coords,false);
        }
        int Hit(LayoutPane pane,Point q)
        {
            double nearest=activeView<0?27:17;
            int found=-1;
            for(int i=0;i<Shown().Count;i++)
            {
                double dist=(ProjectIn(pane,Shown()[i])-q).Length;
                if(i<pane.Labels.Count)dist=Math.Min(dist,(pane.Labels[i]-q).Length);
                if(dist<nearest||dist==nearest&&i==selected){found=i;nearest=dist;}
            }
            return found;
        }
        LayoutEdit? dragStart=null;Point start=default;
        bool movedPoint=false;
        Matrix4x4 dragInverse=default;
        Vector3 dragHandle=default;
        float priorAngle=0,turn=0;
        Vector3 anchor=default;
        double yaw=0,pitch=0;
        bool orbitDrag=false;
        Vector3 PartDrag(LayoutPane pane,System.Windows.Vector delta)
        {
            var movement=Vector3.TransformNormal(pane.Camera.Motion(delta),dragInverse);
            var result=anchor;
            for(int i=0;i<3;i++)
                if(MathF.Abs(movement[i])>.000001f)result[i]=MathF.Round(anchor[i]+movement[i],5);
            return result;
        }
        void Left(LayoutPane pane,Point q,bool pickOnly=false)
        {
            pointerFrame.Flush();
            start=q;orbitDrag=false;movedPoint=false;
            if(mode==Rig&&pickOnly)
            {
                if(ApplyCoordinates()&&pane.Pick(q) is int hit&&hit>=0)rig.Menu.SelectedIndex=hit;
                return;
            }
            if(pane.Orbit){orbitDrag=true;yaw=pane.Camera.Yaw;pitch=pane.Camera.Pitch;return;}
            if(!showMarkers&&mode!=Cuts){message.Text="请先显示标记再调整。";return;}
            if(!ApplyCoordinates())return;
            if(mode==Gauge)
            {
                if(pane.Camera.Angle==LayoutAngle.Right){message.Text="请在俯视或正视图拖动宽度标记。";return;}
                gaugeHandle=gauge.Hit(GaugeValue(),v=>ProjectIn(pane,v),q,activeView<0);
                if(gaugeHandle!=0){anchor=gauge.Handle(GaugeValue(),gaugeHandle);dragStart=SnapshotLayout();}
                return;
            }
            if(mode==Cuts)
            {
                if(!pane.Top){message.Text="请在俯视图绘制切割轮廓。";return;}
                if(polygon.Count>=ModelLayout.MaxVertices||model.Cuts.Count>=ModelLayout.MaxCuts)
                {message.Text="最多 48 处切割，每处最多 96 个顶点。";return;}
                polygon.Add(Vector2.Clamp(plan.UV(Local(pane,q,default)),Vector2.Zero,Vector2.One));Refresh();return;
            }
            if(mode==Rig)
            {
                if(rig.Empty)return;
                bool surface=false;
                if(rig.Property==PartTools.Move&&(q-pane.Camera.Project(rig.Handle(model))).Length>(activeView<0?37:24))
                {
                    int hit=pane.Pick(q);
                    if(hit>=0)
                    {
                        if(!rig.Isolated&&hit!=rig.Index)rig.Menu.SelectedIndex=hit;
                        surface=true;
                    }
                }
                anchor=rig.Value(model);dragHandle=rig.Handle(model);dragInverse=rig.Inverse();
                var projected=pane.Camera.Project(dragHandle);
                double distance=(q-projected).Length;
                if(rig.Angle)
                {
                    if(distance<10||distance>(activeView<0?145:110)){message.Text="请拖动金色圆环。";return;}
                    priorAngle=turn=0;
                }
                else if(!surface&&distance>(activeView<0?37:24))
                {
                    Put(PartDrag(pane,q-projected),false);
                    return;
                }
                dragStart=SnapshotLayout();return;
            }
            int index=Hit(pane,q);
            if(index<0)
            {
                if(mode<2&&!pane.Top){message.Text="请在俯视图添加门位，其他正交视图可拖动已有门位。";return;}
                Put(Local(pane,q,selected<0?default:Shown()[selected]),!FixedSlots());return;
            }
            selected=index;anchor=Shown()[selected];dragStart=SnapshotLayout();Refresh();
        }
        void Drag(LayoutPane pane,Point pos)
        {
            var delta=pos-start;
            if(pane.Orbit)
            {
                if(!orbitDrag)return;
                pane.Camera.Rotate(yaw-delta.X*.40,pitch+delta.Y*.35);
                pane.Dirty=true;pointerFrame.Request(PaintCameras);return;
            }
            if(mode==Rig&&dragStart!=null)
            {
                var projected=pane.Camera.Project(dragHandle);
                if(rig.Angle)
                {
                    if((pos-projected).Length<4)return;
                    float angle=PartTools.AngleDelta(start,pos,projected);
                    turn+=MathF.IEEERemainder(angle-priorAngle,360);priorAngle=angle;
                    int axis=PartTools.RotationAxis(pane);
                    var changed=anchor;
                    changed[axis]=MathF.Round(anchor[axis]+turn,1);
                    if(Math.Abs(changed[axis])>360)changed[axis]%=360;
                    Put(changed,false,true);
                }
                else
                {
                    Put(PartDrag(pane,delta),false,true);
                }
                return;
            }
            if(dragStart!=null&&(movedPoint||delta.Length>1))
            {
                movedPoint=true;
                Vector3 moved=Local(pane,ProjectIn(pane,anchor)+delta,anchor);
                if(mode==Gauge)
                {
                    var value=gauge.Move(GaugeValue(),gaugeHandle,moved.Y);
                    if(value==GaugeValue())return;
                    model.SnowTracks=value;
                    pointerFrame.Request(PaintMovement);
                }
                else Put(moved,false,true);
            }
        }
        void EndDrag()
        {
            pointerFrame.Flush();
            orbitDrag=false;
            if(dragStart==null)return;
            if(ChangedSince(dragStart.Value))history.Push(dragStart.Value);
            dragStart=null;Refresh();
        }
        foreach(var pane in panes)
        {
            var layer=pane.Overlay;
            // The perspective drag and wheel cover the full tile. Orthographic
            // coordinates still refer to the unscaled 800 × 540 model frame.
            var surface=pane.Viewport;
            bool panning=false;
            Point previous=default;
            void Pan(Point current)
            {
                if(current==previous)return;
                pane.Camera.Pan(current-previous);
                previous=current;
                pane.Dirty=true;pointerFrame.Request(PaintCameras);
            }
            surface.MouseDown+=(_,e)=>{
                if(e.ChangedButton!=MouseButton.Middle||surface.IsMouseCaptured)return;
                e.Handled=true;
                if(e.ClickCount==2)
                {
                    pane.Camera.Reset();pane.Dirty=true;
                    pointerFrame.Request(PaintCameras);return;
                }
                previous=e.GetPosition(layer);
                panning=surface.CaptureMouse();
                if(panning){surface.Cursor=Cursors.SizeAll;surface.ForceCursor=true;}
            };
            surface.MouseUp+=(_,e)=>{
                if(!panning||e.ChangedButton!=MouseButton.Middle)return;
                Pan(e.GetPosition(layer));e.Handled=true;surface.ReleaseMouseCapture();
            };
            surface.MouseLeftButtonDown+=(_,e)=>{
                if(panning)return;
                var q=e.GetPosition(layer);
                if(!pane.Orbit&&(q.X<0||q.X>=800||q.Y<0||q.Y>=540))return;
                Left(pane,q,Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
                previous=q;
                if((orbitDrag||dragStart!=null)&&!surface.CaptureMouse())EndDrag();
            };
            surface.MouseMove+=(_,e)=>{
                if(!surface.IsMouseCaptured)return;
                if(panning){Pan(e.GetPosition(layer));return;}
                if(e.LeftButton==MouseButtonState.Pressed)
                {
                    var current=e.GetPosition(layer);
                    if(previous!=current)Drag(pane,current);
                    previous=current;
                }
            };
            surface.MouseLeftButtonUp+=(_,e)=>{
                if(panning||!surface.IsMouseCaptured)return;
                var current=e.GetPosition(layer);
                if(previous!=current)Drag(pane,current);
                surface.ReleaseMouseCapture();
            };
            surface.LostMouseCapture+=(_,_)=>{
                if(panning)
                {
                    panning=false;surface.ForceCursor=false;
                    surface.Cursor=pane.Orbit?Cursors.Hand:null;
                }
                EndDrag();
            };
            surface.MouseRightButtonDown+=(_,e)=>{
                if(panning||dragStart!=null||pane.Orbit||FixedSlots()||!showMarkers&&mode!=Cuts)return;
                pointerFrame.Flush();
                if(mode==Cuts){if(pane.Top)Remove();return;}
                int index=Hit(pane,e.GetPosition(layer));
                if(index>=0){selected=index;Remove();}
            };
            surface.MouseWheel+=(_,e)=>{
                e.Handled=true;
                if(surface.IsMouseCaptured||e.Delta==0)return;
                var prev=pane.Camera.Scale;
                var at=e.GetPosition(layer);
                double factor=Math.Pow(1.12,(double)e.Delta/Mouse.MouseWheelDeltaForOneLine);
                if(plan.Voxel)pane.Camera.Wheel(at,factor);
                else pane.Camera.Wheel(at,factor,.12,4);
                if(prev==pane.Camera.Scale)return;
                pane.Dirty=true;pointerFrame.Request(PaintCameras);
            };
        }
        Refresh();
        if(plan.Voxel)View(-1);
        if(checkView!=null)
        {
            if(siteMount!=null)
            {
                if(mode!=Rig||rig.Key!=ModelLayout.Tower||tabButtons.Count!=1)
                    throw new InvalidDataException("建筑独立炮塔入口不正确");
                var before=model.Encode();
                Put(new(.04f,.06f,.08f),false);
                rig.Property=PartTools.Axis;Refresh();Put(new(.04f,0,.1f),false);
                rig.Property=PartTools.Rotate;Refresh();Put(new(0,-12,32),false);
                if(plan.WorldOf(ModelLayout.Tower)!=model.TurretTransform(default))
                    throw new InvalidDataException("建筑炮塔旋转矩阵错误");
                if(p.Code=="GTGCAN")
                {
                    if(!plan.Available[2]||plan.WorldOf("T")!=plan.WorldOf("R"))
                        throw new InvalidDataException("巨炮炮管配对或跟随失败");
                    rig.Menu.SelectedIndex=plan.NodeIndex("R");
                    rig.Property=PartTools.Move;Refresh();Put(new(.15f,0,0),false);
                    if(plan.WorldOf("T")==plan.WorldOf("R"))throw new InvalidDataException("建筑炮管无法单独移动");
                    UndoStep();rig.Menu.SelectedIndex=plan.NodeIndex("T");rig.Property=PartTools.Rotate;Refresh();
                }
                FitViews();checkView("site-"+p.Code);
                UndoStep();UndoStep();UndoStep();
                if(model.Encode()!=before)throw new InvalidDataException("建筑炮塔撤销覆盖发射点");
                rig.Property=PartTools.Rotate;Refresh();Put(new(0,0,23),false);
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return;
            }
            if((p.Group!="载具"||aircraft)&&tabButtons.ContainsKey(Gauge))throw new InvalidDataException("车辙入口类型错误");
            if(spr!=null)
            {
                var probe=new Vector3(.52f,.27f,.12f);
                if(composite!=null&&(!compositeHits.Any(x=>x>=0)||
                    (composite.Project(probe)-Project(probe)).Length>.05))throw new InvalidDataException("炮塔与底图叠加坐标偏移");
                if(Vector3.Distance(Local(main,ProjectIn(main,probe),probe),probe)>.001f)throw new InvalidDataException("原帧投影往返失败");
                main.Camera.Pan(new System.Windows.Vector(51,-26));
                var at=Project(probe);main.Camera.Wheel(at,1.4,.12,4);
                main.Dirty=true;PaintCameras();
                if((Project(probe)-at).Length>.01||Vector3.Distance(Local(main,ProjectIn(main,probe),probe),probe)>.001f||
                    composite!=null&&(composite.Project(probe)-Project(probe)).Length>.05)
                    throw new InvalidDataException("原帧平移缩放后炮塔或拾取坐标偏移");
                main.Camera.Reset();main.Dirty=true;PaintCameras();
                Left(main,Project(new(.5f,.2f,0)));
                checkView(p.Code);
                return;
            }
            foreach(var sample in plan.Samples.Where(s=>s.Team))
                if(((sample.Color>>16)&255)==0||(sample.Color&65535)!=0)
                    throw new InvalidDataException("预览未使用本地红色所属色带");
            if(!plan.Voxel||plan.Faces.Count==0)throw new InvalidDataException("未读取体素表面");
            string beforeViews=model.Encode();
            var point=new Vector3(.42f,-.38f,.2f);
            foreach(var pane in panes.Take(3))
            {
                var cam=pane.Camera;
                cam.Wheel(new(271,203),1.25);
                if(Vector3.Distance(cam.Local(cam.Project(point),point,false),point)>.0001f)
                    throw new InvalidDataException("三视图缩放坐标往返失败");
            }
            var orbit=panes[3];
            var originalProjection=orbit.Camera.Project(point);
            float originalYaw=(float)orbit.Camera.Yaw;
            foreach(var pane in panes)
            {
                var cam=pane.Camera;
                var center=(plan.High+plan.Low)*.5f;
                double Width(float depth)
                {
                    var a=center+cam.Depth*depth;
                    return (cam.Project(a)-cam.Project(a+cam.Right*.2f)).Length;
                }
                if(pane.Orbit?Width(.3f)<=Width(-.3f)*1.04:Math.Abs(Width(.3f)-Width(-.3f))>.001)
                    throw new InvalidDataException("透视、正交投影校验失败");
            }
            View(3);Left(orbit,new(400,270));Drag(orbit,new(560,272));EndDrag();
            if(Math.Abs(orbit.Camera.Yaw-(originalYaw+360-64)%360)>.001)
                throw new InvalidDataException("透视横向拖动方向错误");
            if((orbit.Camera.Project(point)-originalProjection).Length<1||model.Encode()!=beforeViews)
                throw new InvalidDataException("旋转视角错误或意外写入草稿");
            checkView("orbit-"+p.Code);
            ResetViews();View(-1);
            if((orbit.Camera.Project(point)-originalProjection).Length>.001||model.Encode()!=beforeViews)
                throw new InvalidDataException("复位视角失败");
            if(p.Code=="MTNK")
            {
                if(plan.Components!=3)throw new InvalidDataException("灰熊车体、炮塔、炮管装配缺失");
                if(mode!=Turret||!tabButtons.ContainsKey(Barrel))throw new InvalidDataException("炮塔与炮管入口");
                checkView("tank-layout");
                Put(new(.12f,.08f,.1f),false);
                var turretShift=plan.WorldOf(ModelLayout.Tower).Translation;
                if(turretShift==plan.DefaultPivot||turretShift!=plan.WorldOf(ModelLayout.Tube).Translation)throw new InvalidDataException("炮管没有跟随炮塔");
                SwitchMode(Barrel);Put(new(.14f,0,.07f),false);
                if(plan.WorldOf(ModelLayout.Tower).Translation!=turretShift||plan.WorldOf(ModelLayout.Tube).Translation==turretShift)throw new InvalidDataException("炮管独立位移失败");
                checkView("barrel");UndoStep();UndoStep();
                if(model.Encode()!=beforeViews)throw new InvalidDataException("装配整体复原");
                SwitchMode(Rig);
                var picked=Array.FindIndex(orbit.Hits,x=>x==plan.NodeIndex(ModelLayout.Tower));
                if(picked<0)throw new InvalidDataException("深度缓冲中没有可选的炮塔表面");
                Left(orbit,new(picked%800,picked/800),true);EndDrag();
                if(model.Encode()!=beforeViews)throw new InvalidDataException("拾取不应写入草稿");
                if(rig.Key!=ModelLayout.Tower)throw new InvalidDataException("炮塔部件选择失败");
                rig.Property=PartTools.Axis;Refresh();Put(new(.08f,0,0),false);
                rig.Property=PartTools.Rotate;Refresh();
                var q=ProjectIn(main,rig.Value(model));
                Left(main,q+new System.Windows.Vector(98,0));
                Drag(main,q+new System.Windows.Vector(70,70));
                Drag(main,q+new System.Windows.Vector(0,98));EndDrag();
                if(Math.Abs(rig.Value(model).Z-90)>.01f||
                    plan.WorldOf(ModelLayout.Tube)!=plan.WorldOf(ModelLayout.Tower))
                    throw new InvalidDataException("旋转环或炮管跟随错误");
                FitViews();
                if(main.Hits.Take(800).Any(i=>i>=0)||main.Hits.TakeLast(800).Any(i=>i>=0))
                    throw new InvalidDataException("适配后炮管超出画面");
                checkView("parts-MTNK");
                rig.Menu.SelectedIndex=plan.NodeIndex(ModelLayout.Tube);rig.Property=PartTools.Move;Refresh();
                var current=rig.Handle(model);
                var screen=main.Camera.Project(current);
                Left(main,screen);Drag(main,screen+new System.Windows.Vector(28,0));EndDrag();
                var moved=rig.Handle(model);
                if(moved.X<=current.X||Math.Abs(moved.Y-current.Y)>.0002||Math.Abs(rig.Value(model).X)>.0002)
                    throw new InvalidDataException("炮管在旋转后的父坐标中移动错误");
                UndoStep();UndoStep();UndoStep();
                if(model.Encode()!=beforeViews)throw new InvalidDataException("部件旋转、轴心与移动撤销失败");
                if(!tabButtons.ContainsKey(Gauge))throw new InvalidDataException("缺少车辙宽度");
                SwitchMode(Gauge);
                if(!(gauge.BodyWidth>0))throw new InvalidDataException("车体宽度无效");
                checkView("snow-width");
                foreach(var (pane,num) in new[]{(main,1),(panes[1],-2)})
                {
                    var saved=model.Encode();
                    var value=GaugeValue();
                    var grip=gauge.Handle(value,num);
                    float step=num==1?(value.Width>1?-.06f:.06f):(value.Band>.24f?-.04f:.04f);
                    var target=grip with {Y=grip.Y+step*gauge.BodyWidth};
                    Left(pane,ProjectIn(pane,grip));Drag(pane,ProjectIn(pane,target));EndDrag();
                    if((num==1?GaugeValue().Width==value.Width:GaugeValue().Band==value.Band)||
                       ModelLayout.Parse(model.Encode()).SnowTracks!=model.SnowTracks)
                        throw new InvalidDataException("车辙宽度拖动失败");
                    UndoStep();
                    if(model.Encode()!=saved)throw new InvalidDataException("车辙宽度撤销失败");
                }
                gauge.WidthInput.Text="200";
                if(ApplyCoordinates())throw new InvalidDataException("车辙范围错误");
                gauge.WidthInput.Text="92";gauge.BandInput.Text="23";
                if(!ApplyCoordinates()||model.SnowTracks!=new SnowTrackGauge(.92f,.23f))throw new InvalidDataException("车辙输入失败");
                checkView("snow-manual");ResetChannel();
                if(model.SnowTracks!=null)throw new InvalidDataException("车辙恢复自动失败");
                UndoStep();UndoStep();
                if(model.Encode()!=beforeViews)throw new InvalidDataException("车辙修改干扰其他通道");
                SwitchMode(Rig);
                rig.Menu.SelectedIndex=plan.NodeIndex(ModelLayout.Tower);
                rig.Property=PartTools.Rotate;Refresh();Put(new(0,0,20),false);
                SwitchMode(Gauge);gauge.WidthInput.Text="81";gauge.BandInput.Text="21";
                if(!ApplyCoordinates())throw new InvalidDataException("车辙无法与部件一起保存");
                var combined=ModelLayout.Parse(model.Encode());
                if(combined.SnowTracks!=new SnowTrackGauge(.81f,.21f)||combined.Pose("T").Degrees.Z!=20)
                    throw new InvalidDataException("车辙与部件设置相互覆盖");
                UndoStep();UndoStep();
                if(model.Encode()!=beforeViews)throw new InvalidDataException("联合编辑撤销失败");
                return;
            }
            if(p.Code is "CARRIER" or "DEST")
            {
                if(mode!=Deck||Shown().Count!=(p.Code=="CARRIER"?3:1)||plan.Aircraft?.Voxel!=true)
                    throw new InvalidDataException("甲板机位与参照机 "+p.Code);
                checkView("deck-"+p.Code);
                if(p.Code=="CARRIER")
                {
                    var beforeSeat=plan.Seats[0];
                    SwitchMode(Rig);rig.Property=PartTools.Rotate;Refresh();Put(new(0,0,34),false);SwitchMode(Deck);
                    if(Vector3.Distance(plan.Seats[0],Vector3.Transform(beforeSeat,plan.SeatOrientation))>.0001f||
                       plan.SeatOrientation==Matrix4x4.Identity)throw new InvalidDataException("舰体调整后参照机和机位不同步");
                    UndoStep();SwitchMode(Deck);
                    if(model.Encode()!=beforeViews)throw new InvalidDataException("甲板整体旋转未正确撤销");
                }
                toggleMarkers.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(main.Overlay.Children.Count>0)throw new InvalidDataException("隐藏标记失败");
                checkView("clear-"+p.Code);
                toggleMarkers.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var prior=Shown()[0];
                var at=ProjectIn(main,prior);
                Left(main,at);Drag(main,at+new System.Windows.Vector(27,10));EndDrag();
                if(deck.Count!=deckBase.Count||Shown()[0].Z!=prior.Z||Shown()[0]==prior)
                    throw new InvalidDataException("拖动甲板机位未保持高度");
                if(p.Code=="CARRIER")
                {
                    if(!tabButtons.ContainsKey(Hangar))throw new InvalidDataException("缺少母舰格纳库入口");
                    SwitchMode(Hangar);
                    Put(new(.5f,.1f,.25f),false);
                    if(deck[0]==Shown()[0])throw new InvalidDataException("格纳库覆盖了自购机位");
                    checkView("hangar");apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                return;
            }
            if(!carrier||!tabButtons.ContainsKey(Cuts)||Shown().Count!=2)throw new InvalidDataException("夜鹰素材或舱门缺失");
            if(panes[2].Labels.Count!=2||Hit(panes[2],panes[2].Labels[1])!=1)
                throw new InvalidDataException("右视重叠门位未分离");
            checkView("boarding");
            SwitchMode(Rig);
            if(plan.Nodes.Count<9||plan.NodeIndex("B0")<0||plan.NodeIndex("B1")<0||plan.NodeIndex("B2")<0)
                throw new InvalidDataException("夜鹰 VXL 肢体与分件未独立注册");
            rig.Menu.SelectedIndex=plan.NodeIndex("B0");
            rig.Property=PartTools.Axis;Refresh();
            var axis0=rig.Value(model);
            inputs[0].Text="0.125";
            if(!ApplyCoordinates()||rig.Value(model).Y!=axis0.Y||rig.Value(model).Z!=axis0.Z)
                throw new InvalidDataException("部件输入损失了未编辑轴的原始精度");
            UndoStep();
            rig.Property=PartTools.Move;Refresh();
            var startCenter=rig.Handle(model);
            var screenCenter=main.Camera.Project(startCenter);
            Left(main,screenCenter);
            Drag(main,screenCenter+new System.Windows.Vector(22,3));Drag(main,screenCenter+new System.Windows.Vector(38,5));EndDrag();
            if(rig.Value(model).X<=0||rig.Value(model).Z!=0||plan.WorldOf("B1")!=Matrix4x4.Identity)
                throw new InvalidDataException("夜鹰肢体应可独立拖动");
            UndoStep();
            foreach(var field in new[]{PartTools.Grip,PartTools.Axis,PartTools.Mount,PartTools.Mass,PartTools.Rotate})
            {
                rig.Property=field;Refresh();
                var next=rig.Angle?new Vector3(12,-7,28):rig.Value(model)+new Vector3(.05f,.07f,.01f);
                if(!Put(next,false)||ModelLayout.Parse(model.Encode()).Pose(rig.Key)!=model.Pose(rig.Key))
                    throw new InvalidDataException("部件属性读写错误");
                if(field is PartTools.Grip or PartTools.Axis&&plan.WorldOf("B0")!=Matrix4x4.Identity)
                    throw new InvalidDataException("只设置中心时原始模型发生位移");
                if(field==PartTools.Axis)checkView("parts-SHAD");
            }
            if(plan.WorldOf("B0")==Matrix4x4.Identity)throw new InvalidDataException("部件旋转未生效");
            if(Put(new(361,0,0),false))throw new InvalidDataException("错误角度未拦截");
            ResetPart(true);
            if(model.Encode()!=beforeViews)throw new InvalidDataException("重置所选部件失败");
            UndoStep();for(int i=0;i<5;i++)UndoStep();
            if(model.Encode()!=beforeViews)throw new InvalidDataException("夜鹰多属性撤销失败");
            rig.Menu.SelectedIndex=plan.NodeIndex("F3");rig.Property=PartTools.Rotate;Refresh();
            Put(new(0,12,-15),false);
            rig.Property=PartTools.Move;Refresh();Put(new(-.22f,0,.05f),false);
            rig.Property=PartTools.Mass;Refresh();
            Put(rig.Node.GeometricCenter+new Vector3(.03f,0,.02f),false);
            if(!plan.ShowCaps||plan.Caps.Count%2!=0)throw new InvalidDataException("缺少分件断面");
            checkView("debris-SHAD");
            rig.Isolated=true;Refresh();
            if(main.Hits.Any(id=>id>=0&&id!=rig.Index)||!main.Hits.Contains(rig.Index))
                throw new InvalidDataException("单独显示仍有其他部件遮挡");
            FitViews();checkView("solo-SHAD");
            rig.Isolated=false;Refresh();ResetViews();
            UndoStep();UndoStep();UndoStep();
            SwitchMode(0);
            Left(main,Project(new(-.75f,0,0)));
            if(Shown().Count!=3)throw new InvalidDataException("添加舱门失败");
            UndoStep();
            SwitchMode(1);Left(main,Project(new(-.8f,0,0)));
            SwitchMode(2);Left(main,Project(new(-.5f,.5f,0)));
            var slot=selected;
            var original=Shown()[slot];
            foreach(int i in new[]{1,2})
            {
                View(i);
                var pane=panes[i];
                var q=pane.Camera.Project(original);
                Left(pane,q);Drag(pane,q+new System.Windows.Vector(38,-32));EndDrag();
                var edited=Shown()[slot];
                if(edited.Z<=original.Z||(i==1?edited.X!=original.X:edited.Y!=original.Y))
                    throw new InvalidDataException("正视 / 右视拖动时隐藏轴被改变");
                UndoStep();
                if(Shown()[slot]!=original)throw new InvalidDataException("视图拖动撤销错误");
            }
            View(-1);checkView("ports");
            SwitchMode(Cuts);
            if(counts.Sum()!=plan.Samples.Count||counts.Count(n=>n>0)<2)throw new InvalidDataException("默认分件错误");
            int priorTail=counts[3];part=4;
            foreach(var uv in new Vector2[]{new(0,0),new(.3f,0),new(.3f,1),new(0,1)})Left(main,Vertex(uv));
            CompleteCut();
            if(counts[3]>=priorTail||counts.Sum()!=plan.Samples.Count)throw new InvalidDataException("手工切割无效");
            checkView("model-layout");
            SwitchMode(Rig);rig.Menu.SelectedIndex=plan.NodeIndex("B0");
            rig.Property=PartTools.Rotate;Refresh();Put(new(0,0,15),false);
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
}
