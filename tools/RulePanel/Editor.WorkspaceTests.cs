using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Nex.Tools;

internal partial class Editor
{
    // The live window sizes the host, which in turn lays out its content. Keep the same
    // root in off-screen tests, including after colour changes invalidate older drawings.
    void ArrangeTestWorkspace(int width,int height)
    {
        ArrangeWorkspace(width,height);
        LayoutHost.Measure(new Size(width,height));
        LayoutHost.Arrange(new Rect(0,0,width,height));
        LayoutHost.UpdateLayout();
    }
    void TestWorkspace(Action<string,int,int> shot)
    {
        static void Check(bool assertion,string message)
        {
            if(!assertion)throw new InvalidDataException("界面布局 · "+message);
        }
        static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject
        {
            if(parent is T t)yield return t;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                foreach(var item in Children<T>(VisualTreeHelper.GetChild(parent,i)))yield return item;
        }
        void Arrange(int width,int height)
        {
            ArrangeTestWorkspace(width,height);
            Check(EditorPane.ActualWidth+1>=MinEditor&&Rows.ViewportHeight>=38,$"编辑区不足 {width}×{height} · {EditorPane.ActualWidth} / {Rows.ViewportHeight}");
            foreach(var b in new[]{More,UndoEdit,RedoEdit,Appearance,Mode,Review,Output,Shortcuts,LaunchTrial,ToggleLibrary,ToggleInspector})
            {
                var p=b.TranslatePoint(new Point(),CanvasRoot);
                Check(b.ActualWidth>0&&p.X>=-1&&p.Y>=-1&&p.X+b.ActualWidth<=width+1&&p.Y+b.ActualHeight<=height+1,b.Name+" 在窗口外");
            }
            var right=RedoEdit.TranslatePoint(new Point(RedoEdit.ActualWidth,0),CanvasRoot);
            Check(right.X<=Appearance.TranslatePoint(new Point(),CanvasRoot).X+1,"标题栏命令重叠");
            if(BrowserOpen)Check(Side.ActualWidth>=MinBrowser-1&&Objects.ActualHeight>=64,"对象栏无法操作");
            if(InspectorOpen)Check(CodeCol.ActualWidth>=MinInspector-1,"检查栏无法操作");
        }
        foreach(var (x,y,w,h) in new[]{(0,0,1920,1040),(-2560,31,2560,1395),(64,-1140,1920,1080),
            (0,0,1366,728),(0,0,1024,728),(0,0,3840,2112),(1536,0,1080,1880),(0,0,3440,1401)})
        {
            var rect=StartupBounds(x,y,w,h);
            Check(Math.Abs((double)rect.Width*rect.Height/w/h-.75)<.0016,"默认窗口面积不等于工作区的 75%");
            Check(Math.Abs((rect.X-x)*2+rect.Width-w)<=1 && Math.Abs((rect.Y-y)*2+rect.Height-h)<=1,"窗口未居中");
            Check(Math.Abs((double)rect.Width/w-(double)rect.Height/h)<.0016,"启动宽高比例改变");
        }
        ClearStudio();Switch("Rules");ResetWorkspace();
        var tank=(Page)Objects.SelectedItem;
        var health=tank.Fields.Single(f=>f.Key=="Strength");
        var hp=editors[health];
        foreach(var (w,h) in new[]{(762,506),(870,585),(966,546),(1080,660),(1280,800),(1648,856),(2160,1180),(3000,1600)})Arrange(w,h);
        shot("studio-wide",1648,856);
        Arrange(870,540);Check(BrowserOpen&&!InspectorOpen,"窄屏默认显示对象栏");
        Click(ToggleInspector);Arrange(870,540);Check(!BrowserOpen&&InspectorOpen,"窄屏检查栏");
        shot("studio-narrow",870,540);
        Click(ToggleLibrary);Arrange(870,540);Check(BrowserOpen&&!InspectorOpen,"窄屏切回对象栏");
        ResetWorkspace();Arrange(1290,804);
        var old=hp.TranslatePoint(new Point(),CanvasRoot);
        var last=guideRows.Keys.Last();ExplainField(last,true);Arrange(1290,804);
        Check(Math.Abs(old.Y-hp.TranslatePoint(new Point(),CanvasRoot).Y)<1,"悬停后参数行纵向跳动");
        Click(FoldHelp);Check(HelpScroll.Visibility==Visibility.Collapsed,"说明收起失败");
        Click(FontHelp);Check(HelpScroll.Visibility==Visibility.Visible&&largeHelp,"放大说明未展开");Click(FontHelp);
        Click(ToggleLibrary);Click(ToggleInspector);Arrange(1290,804);
        Check(!BrowserOpen&&!InspectorOpen&&ReferenceEquals(hp,editors[health]),"收起两栏重建输入控件");
        shot("studio-focus",1290,804);
        ResetWorkspace();Arrange(1290,804);
        browserRequest=650;inspectorRequest=900;Arrange(1020,595);
        Check(BrowserOpen&&InspectorOpen,"放大侧栏后编辑区丢失");
        ResetWorkspace();Search.Text="!@#没有此对象#@!";
        Check(EmptyLibrary.Visibility==Visibility.Visible&&Objects.SelectedItem==null,"空搜索");
        Click(AllObjects);Check(Objects.SelectedItem!=null&&Search.Text==""&&Groups.SelectedIndex==0,"清空筛选");
        Filter.Text="!@#没有此属性#@!";
        Check(EmptyFields.Visibility==Visibility.Visible&&!CopyCode.IsEnabled&&ShowAllFields.Visibility==Visibility.Visible,"空属性筛选");
        Click(ShowAllFields);Check(current.Count>0&&CopyCode.IsEnabled&&Filter.Text=="","恢复属性");
        Click(Review);Check(EmptyLibrary.Visibility==Visibility.Visible&&preview,"无待输出改动");
        Click(AllObjects);Check(!preview&&EmptyLibrary.Visibility==Visibility.Collapsed&&current.Count>0,"返回编辑");
        Switch("AI");
        var sequence=data.Pages.First(p=>p.Module=="AI"&&p.Code=="Nightmare").Fields.Single(f=>f.Key=="SequenceAttacks");
        Check(GroupFor(sequence)=="协同与支援","进攻序列分类");
        Check(data.Pages.Where(p=>p.Module=="AI").SelectMany(p=>p.Fields).All(f=>GroupFor(f)!="图像与动画"),"电脑行为误入图像分类");
        Switch("Weather");Arrange(970,536);
        const string id="Weather.Tornado/Enabled";
        var combo=(ComboBox)weatherInputs[id].Input;
        var toggle=Children<ToggleButton>(Fields).Single(t=>t.Style==FindResource("OnOff")&&
            System.Windows.Automation.AutomationProperties.GetName(t)==Book.Label(Book.Definitions[id]));
        var oldValue=combo.SelectedValue;
        void ClickSwitch()
        {
            toggle.IsChecked=toggle.IsChecked!=true;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        ClickSwitch();Check(!Equals(combo.SelectedValue,oldValue),"开关未同步");
        ClickSwitch();Check(Equals(combo.SelectedValue,oldValue)&&!data.Changes.Any(),"开关未还原");
        shot("studio-weather-compact",970,536);
        ClearStudio();Switch("Rules");toolTab="auto";DrawLinks();
        Arrange(1300,820);
        Check(!data.Changes.Any(),"调整布局留下了改动");
    }
}
