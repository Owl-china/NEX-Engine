using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nex.Tools;

internal partial class Editor
{
    void TestAppearance()
    {
        static void Verify(bool valid,string message)
        {
            if(!valid)throw new InvalidDataException("界面风格 · "+message);
        }
        static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Flush()
        {
            CanvasRoot.UpdateLayout();
            Dispatcher.Invoke(()=>{},DispatcherPriority.ContextIdle);
            CanvasRoot.UpdateLayout();
        }
        Verify(appearanceFile==null,"自检不得读取或覆盖使用者的偏好");
        if(appearanceCards.Count==0)BuildAppearanceCards();
        Verify(appearanceCards.Count==8,"可选风格未齐");
        ClearStudio();Switch("Rules");ResetWorkspace();
        ArrangeTestWorkspace(1360,730);Flush();
        var tank=(Page)Objects.SelectedItem;
        var health=tank.Fields.Single(f=>f.Key=="Strength");
        var input=(TextBox)editors[health];
        var original=health.Value;
        input.Text=(int.Parse(original,Invariant)+1).ToString(Invariant);
        ExplainField(health,true);
        Rows.ScrollToVerticalOffset(40);Flush();
        double scroll=Rows.VerticalOffset,viewport=Rows.ViewportHeight;
        Verify(viewport>0&&scroll==40,"测试列表未按窗口布局");
        var pending=health.Value;
        Verify(health.Changed&&undo.Count==1,"未建立测试草稿");
        var grad=(LinearGradientBrush)Output.Background;
        var sample=appearanceCards[0].Card.Background;
        var paletteFile=Path.Combine(data.Root,"appearance-test-"+Guid.NewGuid().ToString("N")+".txt");
        // data.Root belongs to Program.TrialCopy in this test. No real user profile is involved.
        try
        {
            appearanceFile=paletteFile;
            Verify(StudioPalette.ReadPreference(paletteFile)==StudioPalette.Classic,"首次使用回退");
            File.WriteAllText(paletteFile,"unavailable");
            Verify(StudioPalette.ReadPreference(paletteFile)==StudioPalette.Classic,"损坏偏好回退");
            foreach(var (look,card,tick) in appearanceCards)
            {
                Click(card);Flush();
                void BrushMatches(Brush brush,string key)=>
                    Verify(brush is SolidColorBrush b&&b.Color==look.Colors[key],look.Name+" · "+key+" / "+brush);
                Verify(StudioPalette.Current==look&&StudioPalette.ReadPreference(paletteFile)==look,"偏好重读 "+look.Name);
                Verify(tick.Visibility==Visibility.Visible&&appearanceCards.Count(x=>x.Tick.Visibility==Visibility.Visible)==1,"勾选状态");
                BrushMatches(EditorPane.Background,"Workspace");BrushMatches(ThemeBrush("Ink"),"Ink");
                BrushMatches(input.Background,"Input");BrushMatches(HelpBody.Foreground,"HelpInk");
                BrushMatches(Shortcuts.Foreground,"RailText");BrushMatches(guideRows[health].Background,"RowHover");
                BrushMatches(Output.Foreground,"CommitText");
                Verify(ReferenceEquals(grad,Output.Background)&&grad.GradientStops[0].Color==look.Colors["CommitStart"],"输出按钮渐变未同步");
                Verify(((LinearGradientBrush)Guide.Background).GradientStops[1].Color==look.Colors["GuideEnd"],"说明渐变未同步");
                Verify(((SolidColorBrush)sample).Color==appearanceCards[0].Look.Colors["Workspace"],"样板跟着当前配色变化");
                Verify(ReferenceEquals(input,editors[health])&&health.Value==pending&&input.Text==pending&&undo.Count==1
                    &&Rows.VerticalOffset==scroll&&Rows.ViewportHeight==viewport&&ReferenceEquals(tank,Objects.SelectedItem),"工作区或编辑历史被重置");
            }
            new WheelMotion().Move(Rows,-120,3);Flush();
            Verify(Math.Abs(Rows.VerticalOffset-scroll-48)<1,"换肤后滚轮未正常移动");
            input.Text="无效";
            Verify(invalid.Contains(health),"未建立无效数值样本");
            Click(AppearanceClassic);Flush();
            Verify(StudioPalette.Current==StudioPalette.Classic&&StudioPalette.ReadPreference(paletteFile)==StudioPalette.Classic
                &&input.Text=="无效"&&invalid.Contains(health),"还原风格丢失未完成输入");
            input.Text=pending;
            Travel(false);Flush();
            Verify(health.Value==original&&!data.Changes.Any(),"换肤后撤销失败");
            appearanceFile=Path.Combine(paletteFile,"unwritable");
            Click(appearanceCards[^1].Card);
            Verify(!preferenceSaved&&StudioPalette.Current==appearanceCards[^1].Look,"无法持久化时应保留当次选择");
        }
        finally
        {
            appearanceFile=null;
            Click(AppearanceClassic);
            File.Delete(paletteFile);
        }
        ClearStudio();Switch("Rules");
    }
}
