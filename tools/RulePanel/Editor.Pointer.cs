using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nex.Tools;

internal partial class Editor
{
    // Pointer events update the logical position immediately. A busy mouse can
    // deliver many positions per frame, so paint only the latest state. Flush on
    // release, hide or detach to avoid leaving stale artwork or a static handler.
    sealed class PointerFrame
    {
        readonly FrameworkElement host;
        Action? work;
        internal PointerFrame(FrameworkElement host)
        {
            this.host=host;
            host.Unloaded+=(_,_)=>Flush();
            host.IsVisibleChanged+=(_,_)=>{if(!host.IsVisible)Flush();};
        }
        internal void Request(Action action)
        {
            if(!host.IsVisible){Cancel();action();return;}
            if(work==null)CompositionTarget.Rendering+=Render;
            work=action;
        }
        void Render(object? sender,EventArgs args)=>Flush();
        internal void Cancel()
        {
            if(work==null)return;
            CompositionTarget.Rendering-=Render;
            work=null;
        }
        internal void Flush()
        {
            var action=work;
            Cancel();
            action?.Invoke();
        }
    }

    // Keep fractional detents from touch pads / high-resolution wheels.
    static int WheelTicks(ref int carry,int delta)
    {
        carry+=delta;
        int ticks=carry/Mouse.MouseWheelDeltaForOneLine;
        carry%=Mouse.MouseWheelDeltaForOneLine;
        return ticks;
    }

    sealed class WheelMotion
    {
        int remainder;
        double? pending;
        public void Move(ScrollViewer viewer,int delta,int lines)
        {
            if(delta==0||lines==0||viewer.ScrollableHeight<=0)return;
            bool logical=viewer.CanContentScroll&&viewer.TemplatedParent is ItemsControl list&&
                VirtualizingPanel.GetScrollUnit(list)==ScrollUnit.Item;
            double unit=lines<0?viewer.ViewportHeight:Math.Min(viewer.ViewportHeight,lines*(logical?1.0:16.0));
            double amount=logical?WheelTicks(ref remainder,delta*(int)unit):
                delta*unit/Mouse.MouseWheelDeltaForOneLine;
            if(amount==0)return;
            // ScrollToVerticalOffset is queued by WPF. Accumulate packets received
            // before layout, then yield control back to keyboard and scrollbar.
            double previous=pending??viewer.VerticalOffset;
            double target=Math.Clamp(previous-amount,0,viewer.ScrollableHeight);
            if(target==previous)return;
            if(!pending.HasValue)
                viewer.Dispatcher.InvokeAsync(()=>pending=null,DispatcherPriority.Loaded);
            pending=target;
            viewer.ScrollToVerticalOffset(target);
        }
    }

    static void EnablePointerScroll(Window window)
    {
        var motions=new ConditionalWeakTable<ScrollViewer,WheelMotion>();
        window.PreviewMouseWheel+=(_,e)=>{
            bool overChoice=false;
            for(var at=e.OriginalSource as DependencyObject;at!=null;at=at switch {
                Visual v=>VisualTreeHelper.GetParent(v),
                FrameworkContentElement c=>c.Parent,
                _=>null})
            {
                // Leave open popups, zoom canvases and intentional numeric
                // Ctrl+wheel input with their own controls.
                if(at is ComboBoxItem or Popup)return;
                if(at is ComboBox choice)
                {
                    if(choice.IsDropDownOpen)return;
                    overChoice=true;
                }
                if(at is not ScrollViewer scroll || scroll.TemplatedParent is TextBoxBase ||
                    scroll.VerticalScrollBarVisibility is ScrollBarVisibility.Disabled or ScrollBarVisibility.Hidden)continue;
                if(!overChoice && (Keyboard.Modifiers&ModifierKeys.Control)!=0)return;
                if(scroll.ScrollableHeight<=0)continue;
                motions.GetValue(scroll,_=>new WheelMotion()).Move(scroll,e.Delta,SystemParameters.WheelScrollLines);
                e.Handled=true;
                return;
            }
            // A closed, focused ComboBox can otherwise change an INI value while scrolling.
            if(overChoice)e.Handled=true;
        };
    }
}
