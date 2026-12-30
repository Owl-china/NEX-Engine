using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Nex.Tools;

internal partial class Editor
{
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public int Left,Top,Right,Bottom;
        public int WorkLeft,WorkTop,WorkRight,WorkBottom;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    static extern nint MonitorFromWindow(nint window,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")]
    static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint window,nint after,int left,int top,int width,int height,uint flags);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd,uint attribute,ref int value,int bytes);

    // Preserve Windows caption controls, snapping and the user's high-contrast mode.
    static void UseStudioCaption(Window window)=>window.SourceInitialized+=(_,_)=>UpdateStudioCaption(window);
    static void UpdateStudioCaption(Window window)
    {
        if(SystemParameters.HighContrast||!OperatingSystem.IsWindowsVersionAtLeast(10,0,19041))return;
        var hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==0)return;
        const uint immersiveDarkMode=20;
        int enabled=StudioPalette.Current.Light?0:1;
        // Older DWM builds may decline this hint. The native frame stays usable.
        _=DwmSetWindowAttribute(hwnd,immersiveDarkMode,ref enabled,sizeof(int));
    }

    // Occupy three quarters of the work area while preserving the display aspect ratio.
    internal static Int32Rect StartupBounds(int left,int top,int width,int height)
    {
        double scale=Math.Sqrt(.75);
        int w=(int)Math.Round(width*scale),h=(int)Math.Round(height*scale);
        return new(left+(width-w)/2,top+(height-h)/2,w,h);
    }

    void PlaceStartupWindow()
    {
        // CenterScreen chooses the monitor. Work in its native coordinates before the first visible frame.
        var hwnd=new WindowInteropHelper(this).Handle;
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        const uint nearest=2,noZOrderOrActivation=0x0004|0x0010;
        if(GetMonitorInfo(MonitorFromWindow(hwnd,nearest),ref info))
        {
            var r=StartupBounds(info.WorkLeft,info.WorkTop,info.WorkRight-info.WorkLeft,info.WorkBottom-info.WorkTop);
            if(SetWindowPos(hwnd,0,r.X,r.Y,r.Width,r.Height,noZOrderOrActivation))return;
        }
        var work=SystemParameters.WorkArea;
        var fallback=StartupBounds((int)work.Left,(int)work.Top,(int)work.Width,(int)work.Height);
        Width=fallback.Width;Height=fallback.Height;Left=fallback.X;Top=fallback.Y;
    }

    Size WorkSize()
    {
        var hwnd=new WindowInteropHelper(this).Handle;
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(hwnd!=0 && GetMonitorInfo(MonitorFromWindow(hwnd,2),ref info))
        {
            var dpi=VisualTreeHelper.GetDpi(this);
            return new Size((info.WorkRight-info.WorkLeft)/dpi.DpiScaleX,(info.WorkBottom-info.WorkTop)/dpi.DpiScaleY);
        }
        return SystemParameters.WorkArea.Size;
    }

    void FitWorkspace(Size available)
    {
        if(available.Width<=0||available.Height<=0)return;
        // Reflow first. Only scale when even one auxiliary pane and the editor cannot fit.
        double scale=Math.Min(1,Math.Min(available.Width/MinimumCanvasWidth,available.Height/MinimumCanvasHeight));
        CanvasRoot.LayoutTransform=scale<1?new ScaleTransform(scale,scale):Transform.Identity;
        ArrangeWorkspace(available.Width/scale,available.Height/scale);
    }
}
