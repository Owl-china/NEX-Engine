using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Nex.Tools;

internal partial class Editor
{
    string? appearanceFile;
    readonly List<(StudioLook Look,Button Card,System.Windows.Shapes.Path Tick)> appearanceCards=[];
    bool preferenceSaved=true;
    void LoadAppearance(bool persist)
    {
        // Previews and self-tests use an isolated editor and never write the operator's preference.
        if(persist)appearanceFile=System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NexEngine","RulePanel","appearance.txt");
        StudioPalette.Apply(StudioPalette.ReadPreference(appearanceFile));
    }

    void SetupAppearance()
    {
        Appearance.Click+=(_,_)=>OpenAppearance();
        AppearanceDone.Click+=(_,_)=>CloseAppearance();
        AppearanceClassic.Click+=(_,_)=>ChooseAppearance(StudioPalette.Classic);
        AppearancePopup.Opened+=(_,_)=>{
            Appearance.IsHitTestVisible=false;
            CurrentAppearanceButton().Focus();
        };
        AppearancePopup.Closed+=(_,_)=>Appearance.IsHitTestVisible=true;
        AppearancePanel.PreviewKeyDown+=(_,e)=>AppearanceShortcut(e);
        RefreshAppearance();
    }
    bool AppearanceShortcut(KeyEventArgs e)
    {
        if(e.Handled)return true;
        bool toggle=Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.OemComma;
        if(AppearancePopup.IsOpen)
        {
            if(toggle||e.Key==Key.Escape){e.Handled=true;CloseAppearance();}
            else if((Keyboard.Modifiers&(ModifierKeys.Control|ModifierKeys.Alt))!=0)e.Handled=true;
            // Leave Tab, arrows and Enter to the palette and keep the material view open.
            return true;
        }
        if(!toggle)return false;
        e.Handled=true;OpenAppearance();return true;
    }
    Button CurrentAppearanceButton()=>appearanceCards.FirstOrDefault(c=>c.Look==StudioPalette.Current).Card??AppearanceClassic;
    void OpenAppearance()
    {
        MenuPop.IsOpen=false;
        if(appearanceCards.Count==0)BuildAppearanceCards();
        AppearancePanel.MaxHeight=Math.Max(240,WorkSize().Height-84);
        RefreshAppearance();
        AppearancePopup.IsOpen=true;
    }
    void CloseAppearance()
    {
        AppearancePopup.IsOpen=false;
        Appearance.Focus();
    }

    // The samples use fixed brushes, so they still show their own colours under the selected look.
    void BuildAppearanceCards()
    {
        foreach(var look in StudioPalette.All.Skip(1))
        {
            var accent=look.Sample("Blue");
            var title=new DockPanel{LastChildFill=true};
            var tick=new System.Windows.Shapes.Path{Style=(Style)FindResource("StrokeIcon"),Data=Symbol("Check"),
                Stroke=accent,StrokeThickness=2,Width=15,Height=15,Visibility=Visibility.Hidden};
            DockPanel.SetDock(tick,Dock.Right);title.Children.Add(tick);
            title.Children.Add(new TextBlock{Text=look.Id,Foreground=accent,FontSize=13,FontWeight=FontWeights.SemiBold,
                Margin=new Thickness(0,1,9,0),VerticalAlignment=VerticalAlignment.Center});
            title.Children.Add(new TextBlock{Text=look.Name,FontSize=15,Foreground=look.Sample("Ink"),FontWeight=FontWeights.SemiBold});
            var sample=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,0)};
            foreach(string key in new[]{"Rail","Selected","Ink","Blue","Mint","CommitEnd"})
                sample.Children.Add(new Border{CornerRadius=new CornerRadius(4),Width=19,Height=10,
                    Background=look.Sample(key),Margin=new Thickness(0,0,5,0)});
            var content=new StackPanel{Width=144,IsHitTestVisible=false};
            content.Children.Add(title);content.Children.Add(sample);
            var card=new Button{Content=content,Height=66,Padding=new Thickness(5,3,5,3),Margin=new Thickness(4),
                BorderThickness=new Thickness(2),Background=look.Sample("Workspace"),Tag=look};
            card.Click+=(_,_)=>ChooseAppearance(look);
            appearanceCards.Add((look,card,tick));AppearanceChoices.Children.Add(card);
        }
    }

    void ChooseAppearance(StudioLook look)
    {
        StudioPalette.Apply(look);
        UpdateStudioCaption(this);
        preferenceSaved=StudioPalette.Remember(appearanceFile,look);
        RefreshAppearance();
    }
    void RefreshAppearance()
    {
        var active=StudioPalette.Current;
        Appearance.ToolTip="界面风格 · "+active.Name+"    Ctrl + ,";
        AppearanceNote.Text=preferenceSaved?"自动记住本机选择":"已切换，本次无法保存偏好";
        AppearanceNote.Foreground=preferenceSaved?Grey:ColorOf("Error");
        SetSymbol(AppearanceClassic,active==StudioPalette.Classic?"Check":"Reset");
        AppearanceClassic.Foreground=active==StudioPalette.Classic?Blue:Ink;
        AutomationProperties.SetName(AppearanceClassic,active==StudioPalette.Classic?"经典深蓝，当前风格":"恢复经典深蓝");
        foreach(var (look,card,tick) in appearanceCards)
        {
            bool selected=look==active;
            tick.Visibility=selected?Visibility.Visible:Visibility.Hidden;
            card.BorderBrush=selected?Blue:Line;
            AutomationProperties.SetName(card,look.Id+" "+look.Name+(selected?"，当前风格":""));
        }
    }
}
