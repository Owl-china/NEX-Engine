using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Nex.Tools;

internal partial class Editor
{
    static readonly Brush RowLine=ColorOf("#242C36");
    static void SetFieldColumns(Grid row,double minValue=163)
    {
        row.ColumnDefinitions.Add(new(){Width=new GridLength(62,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new(){Width=new GridLength(38,GridUnitType.Star),MinWidth=minValue,MaxWidth=334});
        row.ColumnDefinitions.Add(new(){Width=new GridLength(36)});
    }
    Button ResetButton(string tip)
    {
        var button=new Button{Style=(Style)FindResource("RowReset"),ToolTip=tip};
        AutomationProperties.SetName(button,tip);
        return button;
    }
    static void SetResetState(Button button,bool changed)
    {
        button.Tag=changed?"Edited":null;
        button.Foreground=changed?Gold:Grey;
    }
    // Let the existing validated choice editor own the value, including undo, raw codes
    // and weather gates. A checkbox is appropriate only for an actual two-state value.
    ToggleButton SwitchInput(ComboBox source,string name,string on,string off)
    {
        source.Visibility=Visibility.Collapsed;
        var toggle=new ToggleButton{Style=(Style)FindResource("OnOff")};
        AutomationProperties.SetName(toggle,name);
        toggle.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=source});
        toggle.SetBinding(ToolTipProperty,new System.Windows.Data.Binding("ToolTip"){Source=source});
        void Sync()=>toggle.IsChecked=Store.Eq.Equals(source.SelectedValue as string,on);
        source.SelectionChanged+=(_,_)=>Sync();
        toggle.Click+=(_,_)=>{source.SelectedValue=toggle.IsChecked==true?on:off;Sync();};
        toggle.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape)return;
            source.RaiseEvent(new KeyEventArgs(e.KeyboardDevice,e.InputSource,e.Timestamp,e.Key){RoutedEvent=PreviewKeyDownEvent});
            Sync();e.Handled=true;
        };
        Sync();
        return toggle;
    }
}
