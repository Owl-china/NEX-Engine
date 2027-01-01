using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Automation;
using Profile=Nex.Engine.MeshUnitProfile;
namespace LightStudio;
public partial class MainWindow
{
    readonly List<(Slider Slider,Func<Profile,float> Read,Func<Rig,Profile,bool> Active,DockPanel Row)> sliders=[];
    readonly List<(Button Button,Func<Profile,bool> Get,Func<Rig,bool> Available)> switches=[];
    readonly Preset[] presetItems=Preset.Defaults;
    void SetupControls(){
        static bool Normal(Rig r,Profile p)=>r.NormalCount>0;
        static bool Orm(Rig r,Profile p)=>r.Surface.HasValue && p.SurfaceMap && p.NormalStrength>0 && r.NormalCount>0;
        Tune("主光","暗","亮",0,2,p=>p.KeyLight,(p,v)=>p with{KeyLight=v},"调整朝向太阳的表面。");
        Tune("暗部补光","深","浅",0,1,p=>p.FillLight,(p,v)=>p with{FillLight=v},"调整背光面和底部的亮度。");
        Tune("金属反光","哑光","亮面",0,1,p=>p.Gloss,(p,v)=>p with{Gloss=v},"调整亮面和棱角的高光强度。");
        Tune("法线起伏","平缓","立体",0,2,p=>p.NormalStrength,(p,v)=>p with{NormalStrength=v},"左端关闭法线。若缺少可用法线、UV 或切线则使用几何法线。",Normal);
        Tune("自身阴影","淡","浓",0,1,p=>p.SelfShadow,(p,v)=>p with{SelfShadow=v},"需要匹配的 ORM 贴图，并在模型选项中开启材质和法线。",Orm);
        Tune("接缝暗度","浅","深",0,1,p=>p.OcclusionStrength,(p,v)=>p with{OcclusionStrength=v},"需要 ORM 贴图的 R 通道，调整凹槽和接缝暗度。",Orm);
        Tune("顶侧反差","弱","强",0,1,p=>p.SkyContrast,(p,v)=>p with{SkyContrast=v},"调节顶部与侧面的环境光差异，需要法线和 ORM。",Orm);
        Tune("底盘补光","暗","亮",0,1,p=>p.GearFill,(p,v)=>p with{GearFill=v},
            "只增加履带、车轮和悬挂的地面反光。需要自然材质和 .mask.png 蓝通道。",(r,p)=>r.HasGear&&p.NaturalLight&&Orm(r,p));
        Tune("地面投影","短","长",0,1,p=>p.ShadowLength,(p,v)=>p with{ShadowLength=v,GroundShadow=true},"改变投影长度。拖动此项将开启地面投影。");
        Switch("使用模型光照",p=>p.BuildingLight,(p,v)=>p with{BuildingLight=v},"关闭时使用旧版通用光照。拖动调光面板将重新开启。");
        Switch("法线采样",p=>p.NormalStrength>0,(p,v)=>p with{NormalStrength=v?(Saved.NormalStrength>0?Saved.NormalStrength:1):0},"使用可采样的切线空间法线。",r=>r.NormalCount>0);
        Switch("ORM 材质",p=>p.SurfaceMap,(p,v)=>p with{SurfaceMap=v},"使用同名 .orm.png 的遮蔽、粗糙度和金属度。",r=>r.Surface!=null&&r.NormalCount>0);
        Switch("自然材质",p=>p.NaturalLight,(p,v)=>p with{NaturalLight=v, BuildingLight=v||p.BuildingLight,
            SurfaceMap=v||p.SurfaceMap, NormalStrength=v&&p.NormalStrength<=0?1:p.NormalStrength},
            "开启后使用法线和 ORM 区分车漆、金属和橡胶的反光。关闭后沿用旧版材质算法。",r=>r.Surface.HasValue&&r.NormalCount>0);
        Switch("地面投影",p=>p.GroundShadow,(p,v)=>p with{GroundShadow=v},"面板模拟地面接触投影，游戏按单位类型决定是否绘制。");
        Switch("阵营色蒙版",p=>p.TeamMask,(p,v)=>p with{TeamMask=v},"读取同名 .mask.png 红通道。",r=>r.Mask!=null);
        Switch("免光蒙版",p=>p.UnlitMask,(p,v)=>p with{UnlitMask=v},"读取同名 .mask.png 绿通道。",r=>r.Mask!=null);
        Switch("增强显示",p=>p.DetailTexture,(p,v)=>p with{DetailTexture=v},"增强显示只改变绘制纹理，保持逻辑尺寸。");
        Switch("2×2 抗锯齿",p=>p.DetailSamples==2&&p.DetailTexture,(p,v)=>p with{DetailSamples=v?2:1,DetailTexture=v||p.DetailTexture},"开启时同时启用增强显示。");
        Switch("使用炮塔节点轴心",p=>p.TurretPivot,(p,v)=>p with{TurretPivot=v},"用炮塔节点原点旋转炮组。主体居中可独立开关。",r=>r.HasSeat);
        Switch("炮塔与炮管共用深度",p=>p.DepthMount,(p,v)=>p with{DepthMount=v},"需要能被引擎识别的 turret 和 barrel、gun 或 muzzle 部件。",r=>r.Joint);
    }
    void Switch(string name,Func<Profile,bool> get,Func<Profile,bool,Profile> set,string hint,Func<Rig,bool>? available=null){
        var line=new DockPanel{Height=35,ToolTip=hint};
        var btn=new Button{Width=58,MinHeight=26,Height=26,FontSize=12,Padding=new Thickness(4,2,4,2)};
        AutomationProperties.SetName(btn,name);DockPanel.SetDock(btn,Dock.Right);
        line.Children.Add(btn);line.Children.Add(new TextBlock{Text=name,FontSize=13,VerticalAlignment=VerticalAlignment.Center});
        btn.Click+=(_,_)=>Apply(set(current,!get(current)));
        Switches.Children.Add(line);switches.Add((btn,get,available??(_=>true)));
    }
    void Tune(string name,string left,string right,double min,double max,Func<Profile,float> get,Func<Profile,float,Profile> set,string hint,Func<Rig,Profile,bool>? active=null){
        var row=new DockPanel{Height=36,ToolTip=hint};
        var title=new TextBlock{Text=name,Width=69,FontSize=13.5,VerticalAlignment=VerticalAlignment.Center,Cursor=System.Windows.Input.Cursors.Hand};
        row.Children.Add(title);
        TextBlock Label(string text)=>new(){Text=text,FontSize=11.5,Width=30,Foreground=Ink.Make("#ACBDC9"),TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(Label(left));var end=Label(right);DockPanel.SetDock(end,Dock.Right);row.Children.Add(end);
        var s=new Slider{Minimum=min,Maximum=max,SmallChange=.01,LargeChange=.1};
        AutomationProperties.SetName(s,name);
        s.ValueChanged+=(_,_)=>{if(!ignore && s.IsEnabled)Apply(set(current,(float)s.Value) with {BuildingLight=true});};
        title.MouseLeftButtonDown+=(_,e)=>{if(s.IsEnabled && e.ClickCount==2&&rig!=null)Apply(set(current,get(presetItems[0].Apply(current,rig))) with{BuildingLight=true});};
        row.Children.Add(s);Tuning.Children.Add(row);sliders.Add((s,get,active??((_,_)=>true),row));
    }
    void UpdateControls(){
        if(rig==null)return;
        var p=hold?Saved:current;
        Mark(LightTab,!detailPage);Mark(ModelTab,detailPage);
        Lighting.Visibility=Show(!detailPage);ModelSettings.Visibility=Show(detailPage);
        ignore=true;
        try{
            foreach(var (slider,get,active,row) in sliders){
                bool usable=active(rig,p);
                slider.IsEnabled=usable;slider.Value=get(p);
                row.Opacity=usable?1:.36;
            }
        }finally{ignore=false;}
        foreach(var (button,get,available) in switches){
            bool present=available(rig);
            button.IsEnabled=present;
            button.Content=!present?"缺失":get(p)?"开":"关";
            Mark(button,get(p)&&present);
        }
        var scene=rig.Scene;
        bool team=p.TeamMask&&rig.Mask.HasValue;
        Faction.IsEnabled=team;
        Faction.Content=team?(pose.Enemy?"● 红队":"● 蓝队"):"本色";
        Faction.Foreground=Ink.Make(team?(pose.Enemy?"#FF9489":"#82BFFF"):"#CBD9E4");
        Sun.Direction=p.LightDirection;Sun.InvalidateVisual();
        Linked.Text=!p.BuildingLight?"旧版光照":p.LightDirection.HasValue?"独立光向":"跟随建筑";
        Linked.Foreground=Ink.Make(!p.BuildingLight||p.LightDirection.HasValue?"#FFD18B":"#98E1C8");
        Mark(GridButton,Tank.ShowGrid);Mark(Axes,Tank.ShowAxes);Mark(Near,Tank.Close);Mark(Actual,!Tank.Close&&Tank.GameZoom==1.37);
        Mark(NativeSize,!Tank.Close&&Tank.GameZoom==1);
        Mark(CompareSize,!Tank.Close&&Tank.GameZoom==3.25);
        CameraValue.Text=Tank.Close?"等距 30°   ·   2∶1":$"等距 30°   ·   {60*Tank.GameZoom:0.##} × {30*Tank.GameZoom:0.##}";
        Tank.HasHead=rig.HasHead&&rig.HasBody;
        Mark(Center,p.CenterBody);
        Center.IsEnabled=rig.HasBody;
        CenterHint.Text=p.CenterBody?(rig.HasMount?"围绕主体中心旋转，座圈随车身移动":"以主体中心为转轴"):"使用模型原有旋转轴";
        CenterHint.ToolTip=CenterHint.Text;
        Together.Content=rig.HasMount?"整车":"整体";
        HeadOnly.Visibility=Show(rig.HasMount);HeadOnly.Content=rig.HasHead?"炮塔":"炮组";
        Stroke.Visibility=Show(rig.HasBody&&rig.HasBarrel);
        UpdatePoseControls();
        int i=0;foreach(var btn in new[]{Natural,Soft,Hard})Mark(btn,presetItems[i++].Apply(p,rig)==p);
        Mode.Text=hold?"对照    /    磁盘原配置":Linked.Text+"    /    "+(turret?HeadOnly.Content:Together.Content)+"转向";
        Tip.Text=Tank.ShowAxes?"白圈 落点    ·    蓝点 主体中心"+(Tank.HasHead?"    ·    橙点 炮塔轴心":""):"左右拖动旋转    ·    滚轮缩放";
        SelectedName.Text=Path.GetFileName(rig.Asset)+(Dirty?"   •":"");SelectedName.ToolTip=rig.Asset;
        Description.Text=$"{scene.Parts.Count} 部件   /   {rig.Triangles:N0} 三角面   /   {p.VisualScale:0.00} 倍   /   "+(p.DetailTexture?(p.DetailSamples==2?"2×2 采样":"增强显示"):"基础显示");
        Description.ToolTip=rig.Asset;
        static string Map(Nex.Engine.DecodedImage? im)=>im is {} m?$"{m.Width} × {m.Height}":"未匹配";
        FileInfo.Text=$"法线可用  {rig.NormalCount} / {scene.Parts.Count}    ·    底色纹理  {(rig.HasUV?"有":"无")}\n阵营与免光蒙版    {Map(rig.Mask)}\nORM 材质    {Map(rig.Surface)}\n配置    {(rig.Config.Exists?Path.GetFileName(rig.Config.PathName):"保存时新建")}";
        FileInfo.ToolTip=rig.Config.PathName;
        Notes.Text=rig.Notes;Notes.Visibility=Show(Notes.Text.Length>0);
        Explanation.Text=!p.BuildingLight?"拖动太阳或滑块可启用模型光照。":rig.NormalCount==0?"此模型使用几何法线，缺少贴图的选项已停用。":
            rig.Surface==null?"未找到匹配的 ORM，材质相关选项已停用。":!p.SurfaceMap||p.NormalStrength<=0?"在“模型与贴图”开启法线和 ORM 后可使用材质滑块。":
            p.NaturalLight?(rig.HasGear?"底盘补光只影响行走机构。双击滑块名称可复位。":"未标记行走机构，底盘补光已停用。"):"当前沿用旧材质。点“自然光”试用新打光。";
        Undo.IsEnabled=Dirty;SaveBtn.IsEnabled=Dirty||!rig.Config.Exists;
        Title=Caption+"    /    "+rig.ID+(Dirty?"    ·    未保存":"");
    }
}
