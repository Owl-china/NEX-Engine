using System.Windows;
using System.Windows.Controls;
using System.Text.Json;
namespace Nex.Tools;
internal partial class Editor
{
    void TestStudio(Action<string,int,int> shot,string? folder)
    {
        static void Check(bool condition,string name){if(!condition)throw new InvalidDataException("调试台 · "+name);}
        static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ClearStudio();Switch("Rules");
        var tank=data.Index.Get("载具","MTNK")!;
        var heavy=data.Index.Get("载具","APOC")!;
        var heli=data.Index.Get("载具","SHAD")!;
        Check(Store.Eq.Equals(ArtId(tank),"gtnk")&&Store.Eq.Equals(ArtId(heavy),"mtnk"),"灰熊与天启素材映射");
        if(File.Exists(Path.Combine(assets.Root,"assets","YR","MixFiles","ra2","local","shad.vxl")))
        {
            var one=assets.Model(ArtId(heli),33);var two=assets.Model(ArtId(heli),110);
            Check(one!=null&&two!=null&&one!=two&&Cameo(heli)!=null,"夜鹰预览与旋转");
            var field=LayoutField(heli)!;
            void TestLayout(Page page,Action<string?> save,Dictionary<Field,string>? pads=null,
                StudioAssets.Plan? mount=null,string? baseline=null)
            {
                var body=new DockPanel{Resources=Resources,Background=Deep};
                System.Windows.Documents.TextElement.SetFontSize(body,14);
                System.Windows.Documents.TextElement.SetFontFamily(body,FontFamily);
                BuildLayout(body,page,LayoutField(page)!,save,name=>{
                    body.Measure(new Size(995,610));body.Arrange(new Rect(0,0,995,610));body.UpdateLayout();
                    if(folder==null)return;
                    Directory.CreateDirectory(folder);
                    var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(995,610,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(body);
                    var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var stream=File.Create(Path.Combine(folder,name+".png"));encoder.Save(stream);
                },pads,mount,baseline);
            }
            if(field.Value=="")
            {
                string? layout=null;
                Check(data.Index.Owner(field)==heli,"操作图对象归属");
                TestLayout(heli,s=>layout=s);
                var shape=Nex.Core.ModelLayout.Parse(layout!);
                Check(shape.Points[0].Count==0&&shape.Points[1].Count==3&&shape.Points[2].Count>=1&&shape.Cuts.Count==1&&shape.Pose("B0").Degrees.Z==15,"舱门撤回、开火、部件和分件");
                SaveLayout(field,layout!);
                Check(MakeFrame(1,out int live,out _).Tables["rulesmd.beta.ini"].Contains("shad="+layout)&&live==1,"操作图实时草稿");
                Travel(false);Check(!field.Present,"撤回操作图");
            }
            TestLayout(tank,_=>{});
            var ship=data.Index.Get("海军","CARRIER")!;
            var shipField=LayoutField(ship)!;
            var pads=new Dictionary<Field,string>();
            string? draft=null;
            TestLayout(ship,value=>draft=value,pads);
            Check(pads.Count==1&&draft!=null,"机位和格纳库同时应用");
            SaveLayout(shipField,draft!,pads);
            var frame=MakeFrame(2,out int changed,out _);
            Check(changed==2&&frame.Tables["artmd.ini"].Contains("VoxelDeckPad0="+pads.Values.Single())&&
                frame.Tables["rulesmd.beta.ini"].Contains("carrier="+draft),"跨表挂点热调试");
            Travel(false);Check(!data.Changes.Any(),"一次撤销机位与格纳库");
            TestLayout(data.Index.Get("海军","DEST")!,_=>{});
            foreach(var actor in new[]{"E1","GAPOWR"})
            {
                var item=data.Index.Get(actor=="E1"?"步兵":"建筑",actor)!;
                TestLayout(item,_=>{});
            }
            foreach(string code in new[]{"NAFLAK","NALASR","GAGUN","NASAM","GTGCAN"})
            {
                var site=data.Index.Get("建筑",code)!;
                var body=LayoutAsset(site,LayoutField(site)!);
                Check(body.Sprite!=null&&body.SiteTurret?.Voxel==true,code+" 建筑底图与炮塔识别");
                const string sample="P:0.15,0.06,0.2/S:0,0.2,0.35";
                string? result=null;
                TestLayout(site,text=>result=text,mount:body.SiteTurret,baseline:sample);
                Check(result!=null&&result.StartsWith(sample)&&Nex.Core.ModelLayout.Parse(result).Pose("T").Degrees.Z==23,
                    code+" 建筑炮塔与发射点组合往返");
                TestLayout(site,_=>{},baseline:result);
            }
            Check(assets.Model(ArtId(tank),33)!=null&&assets.Model(ArtId(heavy),33)!=null,"双坦克预览");
            Click(VisualTab);ArrangeTestWorkspace(1300,820);
            var headingSlider=InspectorBody.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<Slider>())
                .Single(s=>s.Tag as string=="ModelHeading");
            var track=(System.Windows.Controls.Primitives.Track)headingSlider.Template.FindName("PART_Track",headingSlider);
            var grip=track.Thumb;
            var knob=(FrameworkElement)grip.Template.FindName("Knob",grip);
            Check(grip.ActualWidth>=35&&grip.ActualHeight>=35&&knob.ActualWidth>=23&&knob.ActualHeight>=23,
                "朝向拖拽球与鼠标命中区");
            var front=assets.Model(ArtId(tank),0)!;
            int[] before=new int[front.PixelWidth*front.PixelHeight],after=new int[before.Length];
            front.CopyPixels(before,front.PixelWidth*4,0);
            _=assets.Model(ArtId(tank),87);
            front.CopyPixels(after,front.PixelWidth*4,0);
            Check(before.SequenceEqual(after)&&ReferenceEquals(front,assets.Model(ArtId(tank),360)),"旋转首尾衔接和已缓存画面");
        }
        var health=tank.Fields.Single(f=>f.Key=="Strength");
        var other=heavy.Fields.Single(f=>f.Key=="Strength");
        var saved=health.Original;
        var input=(TextBox)editors[health];input.Text="42";input.Text="425";
        Check(undo.Count==1&&health.Value=="425","连续输入");
        Travel(false);Check(health.Value==saved,"撤销输入");
        Travel(true);Check(health.Value=="425","重做输入");
        Click(DiffTab);Check(compare==heavy&&InspectorBody.Children.Count>4,"同类对比");
        shot("compare",1370,845);
        Travel(false);Click(VisualTab);
        Click(Star);Check(library.Stars.Contains(PageId(tank)),"收藏对象");Click(Star);
        library.Pins.Add("Strength");Click(Pins);Check(current.Count==1&&current[0].F==health,"常用参数");Click(Pins);library.Pins.Clear();
        int all=current.Count;
        Click(groupButtons["§常用属性"]);Check(current.Count==all&&!editors.ContainsKey(health),"折叠不丢失配置");
        Filter.Text="生命值";Check(editors.ContainsKey(health),"跨折叠筛选");Filter.Clear();
        JumpTo("§常用属性");Check(editors.ContainsKey(health),"快速定位");
        bool invalidBatch=false;
        try{ApplyBatch("测试",[(health,"432"),(other,"-1")]);}catch(ArgumentException){invalidBatch=true;}
        Check(invalidBatch&&!data.Changes.Any(),"批量无效值原子拒绝");
        ApplyBatch("测试",[(health,"432"),(other,"432")]);
        Check(data.Changes.Count()==2&&preview,"两个对象批量修改");
        shot("batch",1280,800);
        var sandbox=MakeFrame(3,out var sent,out var deferred);
        Check(sent==2&&deferred==""&&sandbox.Tables.Count==1&&sandbox.Tables[health.File.Name].Contains("Strength=432"),"实时发送内存快照");
        var destination=new Store(data.Root);
        ApplyToStore(destination,[health],true);
        Check(destination.Changes.Single() is {Section:"MTNK",Value:"432"}&&other.Value=="432","仅选择灰熊正式输出");
        var gate=data.Files.Single(x=>x.Name=="rulesmd.beta.ini").Fields.Single(x=>x.Section=="Frontier"&&x.Key=="StudioLive");
        gate.Value=gate.Original=="yes"?"no":"yes";
        sandbox=MakeFrame(4,out sent,out deferred);
        Check(sent==2&&deferred!=""&&!sandbox.Tables.ContainsKey(gate.File.Name),"禁止在局内开启调试权限");
        gate.Value=gate.Original;
        Check(health.File.Bytes.SequenceEqual(File.ReadAllBytes(health.File.PathName)),"临时测试不写盘");
        var json=JsonSerializer.Serialize(Patch());
        Travel(false);Check(!data.Changes.Any(),"撤销批量修改");
        ImportPatch(json);Check(health.Value==other.Value&&other.Value=="432","预设往返");
        Travel(false);Check(!data.Changes.Any(),"预设撤销");
        var property="Weather.Tornado/HelicopterRecoveryChance";
        var state=Book.Export();
        var raw=Book.Text(Book.Definitions[property])=="0.58"?"0.57":"0.58";
        WeatherEdit("复飞",()=>Book.Set(property,raw),Book.SourceOf(property));
        Travel(false);Check(Book.Export()==state,"天气多步撤销");
        Travel(true);Check(Book.Export()!=state,"天气重做");Travel(false);
        ClearStudio();Switch("Rules",tank);
        SelectKind(1);
        Check(current.Any(e=>e.F.Key=="BuildTimeSeconds") && current.All(e=>!e.F.Switch&&!e.F.Boolean&&e.F.Key!="Primary"),"数值分类");
        SelectKind(2);
        Check(current.Any(e=>e.F.Key=="CanDiveAttack")&&current.All(e=>e.F.Key!="Strength"),"开关分类");
        Filter.Text="对潜攻击";
        var dive=tank.Fields.Single(x=>x.Key=="CanDiveAttack");
        var cb=(ComboBox)editors[dive];
        cb.SelectedValue="yes";Check(dive.Value=="yes"&&dive.Present,"开启覆盖");
        cb.SelectedValue="no";Check(dive.Value=="no"&&dive.Present,"关闭覆盖");
        cb.SelectedValue="";Check(!dive.Present,"沿用默认");
        cb.SelectedValue=dive.Original;
        Filter.Clear();SelectKind(0);
        Switch("Art",data.Index.Get("美术与动画","GUNFIRE","Art")!);
        SelectKind(1);Filter.Text="每帧秒数";
        var duration=current.Single().F;
        var box=(TextBox)editors[duration];
        box.Text="0.05";Check(duration.Value=="0.05","输入每帧秒数");
        box.Text=duration.Original;
        Filter.Clear();SelectKind(2);
        Check(current.Any(e=>e.F.Key=="Crater")&&current.All(e=>e.F.Switch),"动画开关分类");
        Switch("AI");SelectKind(2);
        Check(!current.Any(e=>e.F.Key=="OpeningSeconds"),"电脑行为开关筛选");
        SelectKind(0);
        Check(!data.Changes.Any(),"自测不残留改动");
        ClearStudio();Switch("Rules");toolTab="auto";DrawLinks();
    }
}
