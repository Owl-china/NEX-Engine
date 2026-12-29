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

    // Keep the display aspect ratio. Halving both dimensions would use only a quarter of the area.
    internal static Int32Rect StartupBounds(int left,int top,int width,int height)
    {
        double scale=Math.Sqrt(.5);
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

    void FitWorkspace(Size available)
    {
        if(available.Width<=0||available.Height<=0)return;
        // Preserve the three-column layout at lower resolutions and high DPI.
        double scale=Math.Min(1,Math.Min(available.Width/940,available.Height/600));
        CanvasRoot.LayoutTransform=scale<1?new ScaleTransform(scale,scale):Transform.Identity;
        double width=available.Width/scale;
        Side.Width=new(width<1140?202:240);
        FitNavigation(width);
    }
}
