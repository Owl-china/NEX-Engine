using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Nex.Engine;

/// <summary>引擎主循环与资源宿主。</summary>
public abstract class GameHost : IDisposable
{
    private const double TargetFrameTime = 1.0 / 60.0;

    // Windows 默认的 Sleep 粒度约 15.6 毫秒，直接用 Sleep 限 60 帧会让帧间隔忽长忽短；
    // 把系统定时器精度提到 1 毫秒，再用「睡大头 + 自旋补尾」稳定到 60 帧。
    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint milliseconds);

    private readonly GameWindow _window;
    private bool _disposed;
    private string? _pendingShot;

    protected GameHost(string title, int width, int height, bool stayBehind = false)
    {
        _window = new GameWindow(title, width, height, stayBehind);
        Renderer = new SpriteRenderer();
        White = Texture.FromPixels(1, 1, new byte[] { 255, 255, 255, 255 });
    }

    protected GameWindow Window => _window;

    protected InputState Input => _window.Input;

    protected SpriteRenderer Renderer { get; }

    /// <summary>1x1 白色纹理，用于绘制纯色矩形。</summary>
    protected Texture White { get; }

    protected int Width => _window.Width;

    protected int Height => _window.Height;

    protected virtual void Load()
    {
    }

    protected virtual void Update(float delta)
    {
    }

    protected abstract void Draw();

#if NEX_BETA
    protected virtual double FramePeriod => TargetFrameTime;
    protected virtual void AfterPresent() { }
#endif

    /// <summary>
    /// 请求在本帧绘制完成后抓一张 BMP。直接从后备缓冲读像素，
    /// 因此窗口停在其他窗口后面也能取到画面，测试时不需要把它提到前台。
    /// </summary>
    protected void CaptureFrame(string path) => _pendingShot = path;

#if NEX_BETA
    protected bool JournalRequested { get; set; }
    protected virtual void OnCaptureResult(string path,bool saved) {}
#endif
    public void Run()
    {
        Load();

        var clock = Stopwatch.StartNew();
        var previous = 0.0;

        TimeBeginPeriod(1);

        try
        {
            while (_window.IsRunning && _window.PumpMessages())
            {
                var now = clock.Elapsed.TotalSeconds;
                var delta = (float)(now - previous);
                previous = now;

                // 防止窗口拖动等长暂停导致逻辑跳变
                if (delta > 0.1f)
                    delta = 0.1f;

                Update(delta);
                Draw();
#if NEX_BETA
                if (_pendingShot is null) JournalFrame.Tick(JournalRequested, Width, Height);
                JournalRequested=false;
#endif

                // 必须在 Present 之前读回，否则后备缓冲内容已失效
                if (_pendingShot is not null)
                {
#if NEX_BETA
                    try
                    {
                        Screenshot.SaveBmp(_pendingShot, Width, Height);
                        OnCaptureResult(_pendingShot,true);
                    }
                    catch(Exception error) when(error is System.IO.IOException or UnauthorizedAccessException)
                    {
                        Console.Error.WriteLine(error.Message);
                        OnCaptureResult(_pendingShot,false);
                    }
#else
                    Screenshot.SaveBmp(_pendingShot, Width, Height);
#endif
                    _pendingShot = null;
                }

                _window.Present();

                // 先睡到离目标帧时间还差约 1 毫秒，再自旋补齐剩余时间。
                // 只靠 Sleep 会受系统定时器粒度影响，帧间隔在 15~31 毫秒之间跳动，看起来就卡顿。
#if NEX_BETA
                AfterPresent();
                var deadline = now + FramePeriod;
#else
                var deadline = now + TargetFrameTime;
#endif
                var remaining = deadline - clock.Elapsed.TotalSeconds;
                if (remaining > 0.002)
                    Thread.Sleep((int)((remaining - 0.001) * 1000));

                while (_window.IsRunning && clock.Elapsed.TotalSeconds < deadline)
                    Thread.Yield();
            }
        }
        finally
        {
            TimeEndPeriod(1);
#if NEX_BETA
            OnGameExit();
#endif

            // 关窗退出时把输入法恢复到进入游戏前的状态
            _window.RestoreInputMethod();
        }
    }

#if NEX_BETA
    protected virtual void OnGameExit() { }
#endif
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        White.Dispose();
        _window.Dispose();
    }
}
