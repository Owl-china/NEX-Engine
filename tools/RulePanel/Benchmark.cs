using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
namespace Nex.Tools;

internal partial class Editor
{
    // Same editor events and layout, no display, no write to the project.
    internal static void Benchmark(string root,string log)
    {
        using var output=new StreamWriter(log){AutoFlush=true};
        var sw=Stopwatch.StartNew();
        var model=new Store(root);
        output.WriteLine($"载入数据 {sw.Elapsed.TotalMilliseconds:F1}");
        sw.Restart();
        var view=new Editor(model,root);
        void Layout()
        {
            view.CanvasRoot.Measure(new Size(1280,800));
            view.CanvasRoot.Arrange(new Rect(0,0,1280,800));
            view.CanvasRoot.UpdateLayout();
        }
        Layout();
        output.WriteLine($"首屏布局 {sw.Elapsed.TotalMilliseconds:F1}");
        static double Median(List<double> times)
        {
            times.Sort();
            return (times[(times.Count-1)/2]+times[times.Count/2])/2;
        }
        void Time(string name,Action<int> action,int count=5)
        {
            var durations=new List<double>();
            var actionTimes=new List<double>();
            long start=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<count;i++)
            {
                sw.Restart();action(i);actionTimes.Add(sw.Elapsed.TotalMilliseconds);Layout();
                durations.Add(sw.Elapsed.TotalMilliseconds);
            }
            double kb=(GC.GetAllocatedBytesForCurrentThread()-start)/1024d/count;
            output.WriteLine($"{name}  中位 {Median([..durations]):F2} ms  事件 {Median(actionTimes):F2}  分配 {kb:F0} KB  样本 {string.Join(", ",durations.Select(x=>x.ToString("F1")))}");
        }
        string[] keys=["夜","夜鹰","夜鹰直","夜鹰直升","夜鹰直升机"];
        Time("首次逐字搜索",i=>view.Search.Text=keys[i]);
        if(view.Heading.Text!="夜鹰直升机")throw new InvalidOperationException(view.Heading.Text);
        Time("重复搜索",i=>view.Search.Text=keys[i]);
        view.Search.Clear();
        var tank=model.Index.Get("载具","MTNK")!;
        var heli=model.Index.Get("载具","SHAD")!;
        view.Objects.SelectedItem=tank;Layout();
        var health=view.editors.Keys.First(f=>f.Key=="Strength");
        var grip=((Grid)view.guideRows[health].Child).Children.OfType<System.Windows.Controls.Primitives.Thumb>().Single();
        grip.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(4,4));
        Time("数值箭头连续拖动",i=>grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs((i+1)*6,0)),24);
        grip.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(144,0,true));
        if(health.Changed)throw new InvalidOperationException("取消数值拖动未还原");
        Time("切换单位",i=>view.Objects.SelectedItem=i%2==0?heli:tank);
        Time("属性筛选",i=>view.Filter.Text=i%2==0?"转":"转弯");
        view.Filter.Text="巡航高度";Layout();
        var box=(TextBox)view.editors.First(p=>p.Key.Key=="FlightAltitude").Value;
        var saved=box.Text;
        Time("编辑高度",i=>box.Text=(i+2).ToString());
        Time("编辑后查看关联",i=>{box.Text=(i+3).ToString();model.Index.Ensure();});
        box.Text=saved;
        view.Switch("Weather");Layout();
        var slider=view.weatherInputs["Weather.Tornado/MinSeconds"].Slider!;
        var old=slider.Value;
        Time("天气滑杆",i=>slider.Value=i%2==0?slider.Minimum:slider.Maximum,9);
        slider.Value=old;
        Time("切换模块",i=>view.Switch(i%2==0?"AI":"Rules"));
        view.Switch("Rules");Layout();
        var rows=view.guideRows.Values.Take(7).ToArray();
        Time("连续跨行高亮（逐次事件和布局）",i=>{
            var row=rows[i%rows.Length];
            row.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0){RoutedEvent=MouseEnterEvent});
            if(row.Background!=HoverBackground)throw new InvalidOperationException("高亮未更新");
            row.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0){RoutedEvent=MouseLeaveEvent});
        },21);
        string[] different=["灰熊坦克","夜鹰直升机","20mmRapid","苏军武装采矿车","天启坦克"];
        Time("搜索并切换结果",i=>view.Search.Text=different[i%different.Length],10);
        view.Search.Text="夜鹰直升机";Layout();
        Time("连续属性筛选",i=>view.Filter.Text=i%2==0?"转":"转弯",16);
        if(model.Changes.Any())throw new InvalidOperationException("未还原");
        output.WriteLine("完成");
    }
}
