using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Nex.Tools;

internal partial class Editor
{
    void TestMaterialWorkspace(Action<string,int,int> shot)
    {
        static void Verify(bool value,string step)
        {
            if(!value)throw new InvalidDataException("素材工作区 · "+step);
        }
        static void Click(Button b)
        {
            Verify(b.IsEnabled,"不可用的按钮 "+b.Name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static IEnumerable<T> WalkUI<T>(DependencyObject view) where T:DependencyObject
        {
            if(view is T match)yield return match;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(view);i++)
                foreach(var item in WalkUI<T>(VisualTreeHelper.GetChild(view,i)))yield return item;
        }
        int width=1570,height=865;
        void Arrange(int w=1570,int h=865)
        {
            width=w;height=h;
            for(int pass=0;pass<2;pass++)
                ArrangeTestWorkspace(w,h);
        }
        T Find<T>(string name) where T:FrameworkElement=>
            WalkUI<T>(MaterialSurface).FirstOrDefault(i=>i.Name==name)??throw new InvalidDataException("素材控件丢失 "+name);
        Button B(string name)=>Find<Button>(name);
        TextBox Axis(int i)=>Find<TextBox>("MaterialAxis"+i);
        void SizeCheck()
        {
            Verify(materialOpen&&EditingGrid.Visibility==Visibility.Collapsed&&MaterialSurface.Child==material?.Body,"未直接在主窗口显示");
            Verify(MaterialView.ActualWidth>=width-Rail.ActualWidth-2,"材料页没有使用整块区域");
            var nav=MaterialNav.TranslatePoint(new Point(0,MaterialNav.ActualHeight),CanvasRoot);
            Verify(nav.Y<=Shortcuts.TranslatePoint(new Point(),CanvasRoot).Y+1,"导航栏上下越界");
            foreach(var button in new[]{Appearance,ReturnFromMaterial,ChooseMaterial,ToggleMaterialControls,Output,Review,MaterialNav,B("MaterialCommit")})
            {
                var pt=button.TranslatePoint(new Point(),CanvasRoot);
                Verify(button.ActualWidth>0&&pt.X>=-1&&pt.Y>=-1&&pt.X+button.ActualWidth<=width+1&&pt.Y+button.ActualHeight<=height+1,
                    $"窗口外 {button.Name} {pt} @ {width}x{height}");
            }
            Verify(ChooseMaterial.TranslatePoint(new Point(ChooseMaterial.ActualWidth,0),CanvasRoot).X<=Appearance.TranslatePoint(new Point(),CanvasRoot).X+1,"顶部按钮重叠");
            Verify(Find<UniformGrid>("MaterialViews").ActualHeight>=185,"画布高度不足");
        }
        void ChangeAxis(int index,float delta)
        {
            var input=Axis(index);
            Verify(input.IsEnabled,"该坐标不能调整");
            var x=float.Parse(input.Text,Invariant);
            input.Text=(x+(x>0?-delta:delta)).ToString("0.######",Invariant);
            Verify(PendingMaterials,"未检测到手工输入");
            Click(B("MaterialSet"));Arrange();
            Verify(PendingMaterials,"未记录坐标更新");
        }
        int windows=Application.Current.Windows.Count;
        ClearStudio();Switch("Rules");ResetWorkspace();Arrange();
        var tank=data.Index.Get("载具","MTNK")!;
        var heli=data.Index.Get("载具","SHAD")!;
        var ship=data.Index.Get("海军","CARRIER")!;
        var site=data.Index.Get("建筑","GTGCAN")!;
        var hf=LayoutField(heli)!;
        var initial=hf.Value;
        var oldInput=editors[tank.Fields.Single(f=>f.Key=="Strength")];
        Click(MaterialNav);Arrange();SizeCheck();
        Verify(material?.Actor==tank&&!PendingMaterials,"导航没有定位当前对象");
        shot("materials-tank",1570,865);
        Click(ChooseMaterial);MaterialGroup.SelectedItem="飞行器";MaterialSearch.Text="夜鹰";Arrange();
        Verify(PickingMaterial&&MaterialObjects.Items.Contains(heli)&&MaterialObjects.ItemTemplate!=null,"素材搜索");
        shot("materials-picker",1570,865);
        MaterialSearch.Text="$$无此素材$$";Verify(MaterialNone.Visibility==Visibility.Visible,"素材空结果");
        Click(ResetMaterialSearch);Verify(MaterialObjects.Items.Count==EditableActors().Length,"恢复素材分类");
        MaterialSearch.Text="SHAD";Verify(ReferenceEquals(MaterialObjects.SelectedItem,heli),"素材按代号定位");
        SelectMaterial(heli);Arrange();
        Verify(!PickingMaterial&&!PendingMaterials,"打开素材后状态异常");
        bool local=File.Exists(Path.Combine(assets.Root,"assets","YR","MixFiles","ra2","local","shad.vxl"));
        foreach(var size in new[]{(762,506),(895,555),(1060,646),(1280,755),(1648,856),(2200,1175),(1192,693)})
        {
            Arrange(size.Item1,size.Item2);SizeCheck();
        }
        Arrange(1648,856);shot("materials-helicopter",1648,856);
        Arrange(777,515);shot("materials-compact",777,515);
        Arrange();var gallery=Find<UniformGrid>("MaterialViews");double before=gallery.ActualWidth;
        Click(ToggleMaterialControls);Arrange();
        Verify(gallery.ActualWidth>=before+230,"收起参数没有扩展画布");
        if(local){Click(B("ExpandPane3"));Verify(gallery.Rows==1,"透视图放大");}
        Arrange();shot("materials-focus",1570,865);
        if(local){Click(B("ExpandPane3"));Verify(gallery.Rows==2,"四视图恢复");}
        Click(ToggleMaterialControls);Arrange();
        Verify(!PendingMaterials,"视角变化写入草稿");
        var previous=Axis(0).Text;Axis(0).Text="无效";Verify(!material!.Commit()&&hf.Value==initial,"无效输入进入草稿");
        Axis(0).Text=previous;Click(B("MaterialSet"));Arrange();Verify(!PendingMaterials,"相同坐标不应标为编辑");
        ChangeAxis(0,.02f);
        var session=material;
        var point=Axis(0);
        string coord=point.Text;
        foreach(var look in new[]{StudioPalette.All[^1],StudioPalette.Classic})
        {
            ChooseAppearance(look);Arrange();
            Verify(material==session&&ReferenceEquals(point,Axis(0))&&point.Text==coord&&PendingMaterials&&hf.Value==initial,"切换风格影响未应用的操作点");
        }
        Click(Rules);Arrange();
        Verify(!materialOpen&&PendingMaterials&&hf.Value==initial&&ReferenceEquals(oldInput,editors[tank.Fields.Single(f=>f.Key=="Strength")]),"关闭画布时丢失工作状态");
        Click(Art);Click(MaterialNav);Arrange();
        Verify(material==session&&materialOpen&&PendingMaterials,"跨页丢失未应用的修改");
        SelectMaterial(ship);Arrange();
        Verify(MaterialQuestion&&material==session&&hf.Value==initial,"换对象未保护编辑");
        shot("materials-switch",1570,865);Click(KeepMaterial);Verify(material==session&&PendingMaterials,"继续编辑");
        Click(Review);Verify(MaterialQuestion&&materialOpen&&!preview,"查看改动时跳过草稿保护");
        Click(KeepMaterial);
        Click(B("MaterialCommit"));Arrange();
        Verify(materialOpen&&!PendingMaterials&&hf.Value!=initial,"应用草稿后应留在原页");
        Click(ReturnFromMaterial);Verify(!materialOpen&&module=="Art","返回原模块");
        Travel(false);Verify(hf.Value==initial,"撤销素材草稿");
        Click(MaterialNav);Arrange();Verify(!PendingMaterials&&material!=session,"未重读被撤销的素材");
        ChangeAxis(0,.018f);
        SelectMaterial(ship);Click(DropMaterial);Arrange();
        Verify(material?.Actor==ship&&!PendingMaterials&&hf.Value==initial,"放弃并切换写入素材");
        shot("materials-carrier",1570,865);
        if(local)
        {
            ChangeAxis(0,.022f);
            SelectMaterial(site);Click(ApplyMaterial);Arrange();
            Verify(material?.Actor==site&&data.Changes.Any(f=>f.Key.StartsWith("VoxelDeckPad")),"应用甲板后切换失败");
            var parent=material;
            Click(B("SiteMount"));Arrange();
            Verify(material?.Parent==parent&&MaterialSurface.Child==material?.Body,"建筑部件没有内嵌");
            ChangeAxis(0,.05f);shot("materials-turret",1570,865);
            Click(B("MaterialCancel"));Verify(MaterialQuestion,"离开未确认炮塔缺少保护");Click(KeepMaterial);
            Click(B("MaterialCommit"));Arrange();
            Verify(material==parent&&PendingMaterials,"部件返回建筑底图失败");
            shot("materials-building",1570,865);
            Click(B("MaterialUndo"));Verify(!PendingMaterials,"撤销炮塔草稿");
            Click(ReturnFromMaterial);Travel(false);
        }
        else LeaveMaterials();
        Verify(!data.Changes.Any(),"操作图测试遗留改动");
        ClearStudio();Switch("Rules");Arrange();
        SelectMaterial(heli);Arrange();
        ChangeAxis(0,.01f);
        hf.Value="P:0.06,0.04,0.09";
        Verify(!material!.Commit()&&MaterialQuestion&&hf.Value=="P:0.06,0.04,0.09","未保护其他页面的草稿");
        Click(DropMaterial);Verify(!PendingMaterials&&hf.Value=="P:0.06,0.04,0.09","重新读取草稿失败");
        hf.Value=initial;
        Click(ReturnFromMaterial);ClearStudio();Switch("Rules");Arrange();
        Click((Button)editors[LayoutField(tank)!]);Arrange();
        Verify(materialOpen&&material?.Actor==tank,"属性列表跳转");
        Verify(Application.Current.Windows.Count==windows,"素材操作创建了额外窗口");
        Click(ReturnFromMaterial);ClearStudio();Switch("Rules");ResetWorkspace();Arrange(1300,820);
    }
}
