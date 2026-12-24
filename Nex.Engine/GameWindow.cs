using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Nex.Engine.Native;

namespace Nex.Engine;

/// <summary>键盘虚拟键码。</summary>
public static class Key
{
    // 修饰键与数字键（1-9）用于加选与编队
    public const int Shift = 0x10;
    public const int Control = 0x11;
    public const int Alt = 0x12;
    public const int Digit1 = 0x31;
    public const int Digit9 = 0x39;

    public const int Escape = 0x1B;
    public const int Left = 0x25;
    public const int Up = 0x26;
    public const int Right = 0x27;
    public const int Down = 0x28;
    public const int Space = 0x20;
    public const int A = 0x41;
    public const int B = 0x42;
    public const int C = 0x43;
    public const int D = 0x44;
    public const int E = 0x45;
    public const int F = 0x46;
    public const int G = 0x47;
    public const int Q = 0x51;
    public const int R = 0x52;
    public const int S = 0x53;
    public const int W = 0x57;
    public const int X = 0x58;
}

/// <summary>帧级输入状态，由窗口消息驱动。</summary>
public sealed partial class InputState
{
    private readonly HashSet<int> _down = new();

    public int MouseX { get; internal set; }

    public int MouseY { get; internal set; }

    public bool LeftDown { get; internal set; }

    public bool RightDown { get; internal set; }

    /// <summary>本帧刚按下。</summary>
    public bool LeftPressed { get; internal set; }

    /// <summary>本帧刚松开：框选结束靠它触发。</summary>
    public bool LeftReleased { get; internal set; }

    /// <summary>本帧刚按下。</summary>
    public bool RightPressed { get; internal set; }

    /// <summary>本帧刚到松开：右键拖动镜头靠松手时区分「拖动」与「单击」。</summary>
    public bool RightReleased { get; internal set; }

    /// <summary>本帧累计的滚轮位移：每格 ±120，正数表示向前滚。</summary>
    public int WheelDelta { get; internal set; }

#if NEX_BETA
    public bool IsKeyDown(int key) => ReadKey(key);
#else
    public bool IsKeyDown(int key) => _down.Contains(key);
#endif

    internal void OnKeyDown(int key) => _down.Add(key);

    internal void OnKeyUp(int key) => _down.Remove(key);

    internal void OnWheel(int delta) => WheelDelta += delta;

    internal void EndFrame()
    {
        LeftPressed = false;
        LeftReleased = false;
        RightPressed = false;
        RightReleased = false;
        WheelDelta = 0;
#if NEX_BETA
        _edges.Clear();
#endif
    }
}

/// <summary>
/// Win32 窗口，Direct3D 11 交换链。
/// </summary>
public sealed class GameWindow : IDisposable
{
    private const string ClassName = "NexWindow";

    private readonly Win32.WndProcDelegate _wndProc;
    private IntPtr _hwnd;
    private DxRenderer? _device;
    private bool _disposed;
    private bool _cursorVisible = true;

    // 进入游戏前的输入法状态，退出时恢复
    private IntPtr _previousKeyboardLayout;
    private IntPtr _previousImc;
    private bool _inputSwitched;

    public GameWindow(string title, int width, int height, bool stayBehind = false)
    {
        _wndProc = WindowProc;

        var instance = Win32.GetModuleHandleW(null);

        var wc = new Win32.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<Win32.WNDCLASSEX>(),
            style = Win32.CS_OWNDC | Win32.CS_HREDRAW | Win32.CS_VREDRAW,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            hCursor = Win32.LoadCursorW(IntPtr.Zero, Win32.IDC_ARROW),
            lpszClassName = ClassName,
        };

        Win32.RegisterClassExW(ref wc);

        // 测试模式先不显示，后面用「不激活」方式露出，避免抢走用户的焦点
        var style = Win32.WS_OVERLAPPEDWINDOW;
        if (!stayBehind)
            style |= Win32.WS_VISIBLE;

        _hwnd = Win32.CreateWindowExW(
            0,
            ClassName,
            title,
            style,
            Win32.CW_USEDEFAULT,
            Win32.CW_USEDEFAULT,
            width,
            height,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
            throw new InvalidOperationException("创建窗口失败");

        ReadClientSize();
        _device = new DxRenderer(_hwnd, Width, Height);

        if (stayBehind)
        {
            // Journal 从后备缓冲直接抓帧，窗口保持隐藏。普通游戏和手动测试照常显示。
            if (Environment.GetEnvironmentVariable("NEX_JOURNAL_CAPTURE") == "1")
                return;

            // 自动测试用：显示但不激活，并压到 Z 序最底层，不遮挡用户正在使用的窗口
            Win32.ShowWindow(_hwnd, Win32.SW_SHOWNOACTIVATE);
            Win32.SetWindowPos(_hwnd, (IntPtr)Win32.HWND_BOTTOM, 0, 0, 0, 0,
                Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        }
        else
        {
            Win32.ShowWindow(_hwnd, Win32.SW_SHOW);
            SwitchInputToEnglish();
        }

        Win32.UpdateWindow(_hwnd);
    }

    /// <summary>
    /// 进入游戏后把本窗口的输入法切到英文（美式键盘 00000409），
    /// 避免测试快捷键时中文输入法把 W / E / R 变成拼音候选。
    /// 系统未安装英文键盘时退化为摘掉本窗口的 IME 上下文。
    /// </summary>
    private void SwitchInputToEnglish()
    {
        _previousKeyboardLayout = Win32.GetKeyboardLayout(0);
        _inputSwitched = true;

        var englishLayout = Win32.LoadKeyboardLayoutW("00000409", Win32.KLF_ACTIVATE);
        if (englishLayout != IntPtr.Zero)
        {
            Win32.PostMessageW(_hwnd, Win32.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, englishLayout);
            return;
        }

        _previousImc = Win32.ImmAssociateContext(_hwnd, IntPtr.Zero);
    }

    /// <summary>
    /// 退出游戏时把输入法恢复到进入游戏之前的状态：先接回原来的 IME 上下文，
    /// 再把窗口的键盘布局切回进入游戏前记录的那一个。重复调用无副作用。
    /// </summary>
    public void RestoreInputMethod()
    {
        if (!_inputSwitched)
            return;

        _inputSwitched = false;

        if (_previousImc != IntPtr.Zero && _hwnd != IntPtr.Zero)
        {
            Win32.ImmAssociateContext(_hwnd, _previousImc);
            _previousImc = IntPtr.Zero;
        }

        if (_previousKeyboardLayout != IntPtr.Zero && _hwnd != IntPtr.Zero)
            Win32.SendMessageW(_hwnd, Win32.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, _previousKeyboardLayout);

        _previousKeyboardLayout = IntPtr.Zero;
    }

    public InputState Input { get; } = new();

    /// <summary>
    /// 是否显示系统鼠标指针。游戏绘制自己的光标（例如原版扳手）时把系统箭头藏起来，
    /// 否则箭头会和自制光标叠在一起。隐藏期间 WM_SETCURSOR 也会把指针设为空。
    /// </summary>
    public bool CursorVisible
    {
        get => _cursorVisible;
        set
        {
            if (_cursorVisible == value)
                return;

            _cursorVisible = value;
            if (_hwnd == IntPtr.Zero)
                return;

            Win32.SetCursor(value
                ? Win32.LoadCursorW(IntPtr.Zero, Win32.IDC_ARROW)
                : IntPtr.Zero);
        }
    }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public bool IsRunning { get; private set; } = true;

    private void ReadClientSize()
    {
        if (Win32.GetClientRect(_hwnd, out var rect))
        {
            Width = rect.Right - rect.Left;
            Height = rect.Bottom - rect.Top;
        }
    }

    public bool PumpMessages()
    {
        while (Win32.PeekMessageW(out var msg, IntPtr.Zero, 0, 0, Win32.PM_REMOVE))
        {
            if (msg.message == Win32.WM_QUIT)
            {
                IsRunning = false;
                return false;
            }

            Win32.TranslateMessage(ref msg);
            Win32.DispatchMessageW(ref msg);
        }

        return IsRunning;
    }

    public void Clear(float r, float g, float b)
    {
        _device!.Clear(r, g, b);
    }

    public void Present()
    {
        _device!.Present();
        Input.EndFrame();
    }

    /// <summary>请求关闭主循环。</summary>
    public void Close()
    {
        IsRunning = false;
    }

#if NEX_BETA
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
#endif

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Win32.WM_CLOSE:
            case Win32.WM_DESTROY:
                IsRunning = false;
                Win32.PostQuitMessage(0);
                return IntPtr.Zero;

            case Win32.WM_SIZE:
                if (_device != null)
                {
                    var width = lParam.ToInt32() & 0xFFFF;
                    var height = (lParam.ToInt32() >> 16) & 0xFFFF;
                    if (width > 0 && height > 0)
                    {
                        Width = width;
                        Height = height;
                        _device.Resize(width, height);
                    }
                }

                return IntPtr.Zero;

            case Win32.WM_SETCURSOR:
                // 光标隐藏时连 WM_SETCURSOR 也要拦下来，否则窗口过程会把系统箭头重新设回来
                if (!_cursorVisible && (wParam.ToInt32() & 0xFFFF) == Win32.HTCLIENT)
                {
                    Win32.SetCursor(IntPtr.Zero);
                    return new IntPtr(1);
                }

                break;

#if NEX_BETA
            case 0x0008: // WM_KILLFOCUS
            case 0x0215 when Input.LeftDown || Input.RightDown: // WM_CAPTURECHANGED
                Input.RecordButton(BattleButton.Cancel, Input.MouseX, Input.MouseY);
                break;
#endif
            case Win32.WM_KEYDOWN:
#if NEX_BETA
                int vk = wParam.ToInt32();
                if (vk is > 0 and < 256 && !Input.IsKeyDown(vk))
                    Input.RecordButton(vk == Key.Space ? BattleButton.Stop : BattleButton.Hotkey,
                        Input.MouseX, Input.MouseY, vk);
#endif
                Input.OnKeyDown(wParam.ToInt32());
                return IntPtr.Zero;

            // Alt 这类系统键走的是 WM_SYSKEYDOWN/UP，不处理的话 IsKeyDown(Key.Alt) 永远是 false。
            // 除 Alt 本身外，Alt+F4 等组合仍交给默认窗口过程，别把系统快捷键吞掉
            case Win32.WM_SYSKEYDOWN:
                Input.OnKeyDown(wParam.ToInt32());
                if (wParam.ToInt32() != Key.Alt)
                    break;
                return IntPtr.Zero;

            case Win32.WM_KEYUP:
                Input.OnKeyUp(wParam.ToInt32());
                return IntPtr.Zero;

            case Win32.WM_SYSKEYUP:
                Input.OnKeyUp(wParam.ToInt32());
                if (wParam.ToInt32() != Key.Alt)
                    break;
                return IntPtr.Zero;

            case Win32.WM_MOUSEMOVE:
                Input.MouseX = (short)(lParam.ToInt32() & 0xFFFF);
                Input.MouseY = (short)((lParam.ToInt32() >> 16) & 0xFFFF);
                return IntPtr.Zero;

            case Win32.WM_MOUSEWHEEL:
                // wParam 高字是滚轮位移，正数向前、负数向后。
                // 直接按位取高字再转 short：真机输入的 wParam 很小，但窗口消息可能带
                // 更宽的位移值，用 IntPtr.ToInt32 会因超出 int 范围抛溢出异常
                Input.OnWheel((short)(((long)wParam >> 16) & 0xFFFF));
                return IntPtr.Zero;

#if NEX_BETA
            case Win32.WM_LBUTTONDOWN:
            case Win32.WM_LBUTTONUP:
            case Win32.WM_RBUTTONDOWN:
            case Win32.WM_RBUTTONUP:
                var button = msg switch
                {
                    Win32.WM_LBUTTONDOWN => BattleButton.LeftDown,
                    Win32.WM_LBUTTONUP => BattleButton.LeftUp,
                    Win32.WM_RBUTTONDOWN => BattleButton.RightDown,
                    _ => BattleButton.RightUp
                };
                Input.RecordButton(button, (short)lParam.ToInt64(), (short)(lParam.ToInt64() >> 16));
                if (button is BattleButton.LeftDown or BattleButton.RightDown)
                    SetCapture(hWnd);
                else if (!Input.LeftDown && !Input.RightDown)
                    ReleaseCapture();
                return IntPtr.Zero;
#else
            case Win32.WM_LBUTTONDOWN:
                Input.LeftDown = true;
                Input.LeftPressed = true;
                return IntPtr.Zero;

            case Win32.WM_LBUTTONUP:
                Input.LeftDown = false;
                Input.LeftReleased = true;
                return IntPtr.Zero;

            case Win32.WM_RBUTTONDOWN:
                Input.RightDown = true;
                Input.RightPressed = true;
                return IntPtr.Zero;

            case Win32.WM_RBUTTONUP:
                Input.RightDown = false;
                Input.RightReleased = true;
                return IntPtr.Zero;
#endif
        }

        return Win32.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        RestoreInputMethod();

        _device?.Dispose();
        _device = null;

        if (_hwnd != IntPtr.Zero)
        {
            Win32.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }
}
