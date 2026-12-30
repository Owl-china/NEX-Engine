using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Nex.Tools;

internal partial class Editor
{
    internal void TestPointerInput()
    {
        static void Check(bool valid,string note)
        {
            if(!valid)throw new InvalidDataException("鼠标操作 · "+note);
        }
        void Layout()
        {
            CanvasRoot.Measure(new Size(1360,730));
            CanvasRoot.Arrange(new Rect(0,0,1360,730));
            CanvasRoot.UpdateLayout();
            Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
            CanvasRoot.UpdateLayout();
        }
        void Counts()=>Check(editedFields.SetEquals(data.Changes),"计数与正式草稿不一致");
        ClearStudio();Switch("Rules");Layout();
        var tank=data.Index.Get("载具","MTNK")!;
        var helicopter=data.Index.Get("载具","SHAD")!;
        var hp=tank.Fields.First(f=>f.Key=="Strength");
        var box=(TextBox)editors[hp];
        var grip=((Grid)guideRows[hp].Child).Children.OfType<Thumb>().Single();
        void Start()=>grip.RaiseEvent(new DragStartedEventArgs(5,4){RoutedEvent=Thumb.DragStartedEvent});
        void Move(double x)=>grip.RaiseEvent(new DragDeltaEventArgs(x,0){RoutedEvent=Thumb.DragDeltaEvent});
        void End(double x,bool cancel=false)=>grip.RaiseEvent(new DragCompletedEventArgs(x,0,cancel){RoutedEvent=Thumb.DragCompletedEvent});
        double original=double.Parse(hp.Value,Invariant);
        Start();Move(5.5);Check(!hp.Changed,"微小位移改变数值");
        for(int i=6;i<=12;i++)Move(i);
        Move(12);Move(12);
        Check(double.Parse(hp.Value,Invariant)==original+2,"密集事件重复放大位移");Counts();
        // Simulate a pause without slowing the test or adjusting the system clock.
        undo[^1]=undo[^1] with {Time=Environment.TickCount64-2000};
        Move(6);Check(double.Parse(hp.Value,Invariant)==original+1&&undo.Count==1,"反向拖动或长停顿");
        Move(0);End(0);Check(!hp.Changed&&undo.Count==0,"拖回起点产生多余修改");Counts();
        Start();Move(36);End(36,true);
        Check(!hp.Changed&&undo.Count==0&&dragField==null,"取消拖动留下历史");Counts();
        Start();Move(12);End(12);
        Check(double.Parse(hp.Value,Invariant)==original+2&&undo.Count==1,"单次位移");
        Travel(false);Check(!hp.Changed,"一次撤销应恢复拖动前的值");Counts();
        Travel(true);Check(double.Parse(hp.Value,Invariant)==original+2,"重做后数值");Counts();
        Travel(false);Counts();Layout();
        var armor=(ComboBox)editors.First(p=>p.Key.Key=="Armor").Value;
        var choice=armor.SelectedValue;
        var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=PreviewMouseWheelEvent};
        armor.RaiseEvent(wheel);Layout();
        Check(wheel.Handled&&Equals(choice,armor.SelectedValue),"关闭的选项被滚轮改动");
        int carry=0;
        Check(WheelTicks(ref carry,30)==0&&WheelTicks(ref carry,30)==0&&WheelTicks(ref carry,-30)==0&&
            WheelTicks(ref carry,90)==1&&WheelTicks(ref carry,-240)==-2&&carry==0,"半格、反向或多格滚轮");
        Rows.ScrollToTop();Layout();
        var scroll=new WheelMotion();
        for(int i=0;i<4;i++)scroll.Move(Rows,-30,3);
        Layout();
        Check(Math.Abs(Rows.VerticalOffset-48)<1,"精细滚动丢失位移");
        scroll.Move(Rows,120,3);Layout();
        Check(Rows.VerticalOffset==0,"滚动未能回到起点");
        var first=editors[hp];
        Objects.SelectedItem=helicopter;Objects.SelectedItem=tank;
        Check(ReferenceEquals(editors[hp],first),"返回原对象未复用控件");
        Objects.SelectedItem=helicopter;
        hp.Value=FormatNumber(original+3);Counts();
        Objects.SelectedItem=tank;
        Check(!ReferenceEquals(editors[hp],first)&&((TextBox)editors[hp]).Text==hp.Value,"其他页面改动后显示旧值");
        box=(TextBox)editors[hp];box.Text="xx";
        Check(!CanLeave()&&hp.Value==FormatNumber(original+3),"无效输入覆盖合法值");
        box.Text=hp.Original;Counts();Check(CanLeave(),"输入恢复后仍锁定");
        var inherited=tank.Fields.First(f=>f.Virtual&&!f.Present);
        inherited.RestorePresence=true;Counts();
        inherited.RestorePresence=null;Counts();
        Check(!data.Changes.Any(),"留下测试值");
        var plan=new StudioAssets.Plan();
        var point=new Vector3(.31f,-.2f,.08f);
        foreach(var angle in Enum.GetValues<LayoutAngle>())
        {
            var cam=new LayoutCamera(angle,plan);
            var start=cam.Project(point);
            var copy=cam.Snapshot();
            var shift=new System.Windows.Vector(41,-32);
            cam.Pan(shift);
            var at=cam.Project(point);
            Check((at-start-shift).Length<.001&&(copy.Project(point)-start).Length<.001,"平移串扰其他视图");
            foreach(double scale in new[]{1.12,.55,2.7,.4})
            {
                cam.Wheel(at,scale);
                Check((cam.Project(point)-at).Length<.002,"缩放时指针位置漂移");
            }
            if(!cam.Perspective)Check(Vector3.Distance(cam.Local(cam.Project(point),point,false),point)<.0001f,"平移后拾取偏移");
            cam.Reset();Check((cam.Project(point)-start).Length<.001,"复位视图");
        }
        ClearStudio();Switch("Rules");ResetWorkspace();Layout();
    }
}
