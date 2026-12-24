#if NEX_BETA
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly PerformanceMeter _performance = new();
    private bool IsBattle => _mode == GameMode.Test && _mediaBrowser is null;

    // 自动抓帧沿用原来的 60 Hz 时间轴。显式指定 NEX_FPS 可在抓帧模式复测其他帧率。
    protected override double FramePeriod => IsBattle &&
        (_performance.ExplicitCap || _shotPath is null && _crashShotDirectory is null)
        ? 1d / _performance.Cap : base.FramePeriod;

    protected override void AfterPresent() => _performance.Present(IsBattle);

    private void DrawPerformance()
    {
        _performance.Keys(Input.IsKeyDown(0x78), Input.IsKeyDown(0x79));
        if (!_performance.Visible) return;
        Renderer.Fill(14, 14, 456, 114, .025f, .05f, .09f, .9f);
        Renderer.Fill(14, 14, 3, 114, .25f, .87f, .76f, 1f);
        UiText.Draw(Renderer, _performance.Frames, 26, 19, 19, (128, 244, 216));
        UiText.Draw(Renderer, _performance.Loads, 26, 46, 16, (232, 241, 252));
        UiText.Draw(Renderer, $"进图 {_performance.LoadTime}     F9 显隐    F10 上限 {1 / FramePeriod:F0}",
            26, 73, 16, (177, 202, 227));
        UiText.Draw(Renderer, _performance.GpuMs, 26, 98, 15, (177, 202, 227));
    }

    private sealed class PerformanceMeter
    {
        private bool _log = Environment.GetEnvironmentVariable("NEX_PERF") == "1";
        public bool Visible { get; private set; } = Environment.GetEnvironmentVariable("NEX_PERF_HUD") == "1";
        public int Cap { get; private set; } = 160;
        public bool ExplicitCap { get; private set; }
        public bool Profiling => Visible || _log;
        public string GpuMs { get; private set; } = "GPU ms  …";
        public string Frames { get; private set; } = "FPS  …";
        public string Loads { get; private set; } = "CPU  …     GPU 3D  …";
        public string LoadTime { get; private set; } = "…";

        private bool _wasHide, _wasCap, _started;
        private double _begin, _previous, _epoch, _cpu;
        private readonly Process _process = Process.GetCurrentProcess();
        private readonly double[] _lengths = new double[512];
        private int _count;
        private static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
        private volatile bool _poll;
        private volatile string _gpu = "…";

        public PerformanceMeter()
        {
            if (int.TryParse(Environment.GetEnvironmentVariable("NEX_FPS"), out var cap) && cap is >= 30 and <= 360)
            {
                Cap = cap;
                ExplicitCap = true;
            }
        }

        public void StartLoad()
        {
            _begin = Now;
            LoadTime = "…";
        }

        public void Keys(bool hide, bool cap)
        {
            if (hide && !_wasHide) Visible = !Visible;
            if (cap && !_wasCap)
            {
                Cap = Cap switch { 60 => 120, 120 => 160, _ => 60 };
                ExplicitCap = true;
                _previous = 0;
            }
            _wasHide = hide;
            _wasCap = cap;
        }

        public void Present(bool battle)
        {
            if (battle && _begin != 0)
            {
                LoadTime = $"{(Now - _begin) / 1000:F2} s";
                _begin = _previous = 0;
            }
            _poll = battle && (Visible || _log);
            if (!_poll)
            {
                _previous = 0;
                return;
            }
            if (!_started)
            {
                _started = true;
                new Thread(SampleGpu) { IsBackground = true, Name = "NEX GPU 3D", Priority = ThreadPriority.BelowNormal }.Start();
            }
            double now = Now;
            if (_previous == 0)
            {
                _previous = _epoch = now;
                _count = 0;
                _cpu = _process.TotalProcessorTime.TotalMilliseconds;
                Frames = "FPS  …";
                Loads = "CPU  …     GPU 3D  …";
                return;
            }
            _lengths[_count++] = now - _previous;
            _previous = now;
            double span = now - _epoch;
            if (span < 1000 && _count < _lengths.Length) return;

            GpuMs = SpriteRenderer.TakeGpuTiming();
            _process.Refresh();
            var cpu = _process.TotalProcessorTime.TotalMilliseconds;
            var percent = (cpu - _cpu) * 100 / (span * Environment.ProcessorCount);
            Array.Sort(_lengths, 0, _count);
            var p95 = _lengths[(int)Math.Ceiling(.95 * _count) - 1];
            Frames = $"{_count * 1000 / span:F0} FPS    {span / _count:F1} ms    P95  {p95:F1} ms";
            Loads = $"CPU {percent:F1}%    GPU 3D {_gpu}    RAM {_process.WorkingSet64 / 1073741824d:F2} GiB";
            _epoch = now;
            _count = 0;
            _cpu = cpu;
            if (!_log) return;
            try
            {
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "battle-perf.log"),
                    $"{DateTime.Now:O} pid={Environment.ProcessId} load={LoadTime} {Frames} {Loads} {GpuMs}{Environment.NewLine}");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _log = false; }
        }

        // PDH 采样留在后台。面板关闭且未记录时暂停查询，避免干扰主循环。
        private const int MoreData = unchecked((int)0x800007D2);
        private const uint FormatDouble = 0x200;
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhOpenQueryW(string? source, IntPtr data, out IntPtr h);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhAddEnglishCounterW(IntPtr h, string path, IntPtr data, out IntPtr counter);
        [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr h);
        [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr h);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern int PdhGetFormattedCounterArrayW(IntPtr c, uint format, ref uint size, out uint n, IntPtr ptr);

        [StructLayout(LayoutKind.Sequential)]
        private struct Item { public IntPtr Name; public uint Status; public double Value; }

        private void SampleGpu()
        {
            _gpu = "--";
            IntPtr query = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0 ||
                    PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out var counter) != 0)
                    return;
                var prefix = $"pid_{Environment.ProcessId}_";
                uint capacity = 0;
                int stride = Marshal.SizeOf<Item>();
                bool warm = false;
                while (true)
                {
                    if (!_poll || PdhCollectQueryData(query) != 0)
                    {
                        warm = false;
                        _gpu = "--";
                        Thread.Sleep(1000);
                        continue;
                    }
                    if (!warm)
                    {
                        warm = true;
                        Thread.Sleep(1000);
                        continue;
                    }
                    uint size = capacity;
                    int result = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out uint n, buffer);
                    if (result == MoreData && size is > 0 and < 16777216)
                    {
                        capacity = size + 4096;
                        var replacement = Marshal.AllocHGlobal((int)capacity);
                        Marshal.FreeHGlobal(buffer);
                        buffer = replacement;
                        size = capacity;
                        result = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out n, buffer);
                    }
                    double max = -1;
                    if (result == 0)
                    {
                        for (int i = 0; i < n && (long)(i + 1) * stride <= capacity; i++)
                        {
                            Item item = Marshal.PtrToStructure<Item>(buffer + i * stride);
                            if (item.Status > 1) continue;
                            string? label = Marshal.PtrToStringUni(item.Name);
                            if (label != null && label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                && label.EndsWith("_engtype_3d", StringComparison.OrdinalIgnoreCase))
                                max = Math.Max(max, item.Value);
                        }
                    }
                    _gpu = max < 0 ? "--" : $"{max:F1}%";
                    Thread.Sleep(1000);
                }
            }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
            {
                _gpu = "--";
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                if (query != IntPtr.Zero) PdhCloseQuery(query);
            }
        }
    }
}
#endif
