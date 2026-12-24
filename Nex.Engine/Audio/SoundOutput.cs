#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Nex.Engine.Formats;

namespace Nex.Engine.Audio;

/// <summary>
/// 极简混音输出：用系统 winmm 的 waveOut 播放 22050 Hz / 16 位 / 单声道。
///
/// 原版所有音效都是 22050 Hz 单声道（4 位 IMA ADPCM），输出格式固定成一样的，
/// 混音时就不必重采样；采样率不同的个别素材按步进线性插值拉伸。
/// 没有可用音频设备时 <see cref="IsAvailable"/> 为 false，所有播放调用静默丢弃，
/// 游戏逻辑与画面完全不受影响。
///
/// 为了让持续声（雨幕、雪幕、风声、虫鸣、篝火）听起来自然、不抖不炸，混音这一层做了四件事：
///   · 每条声道起播 / 收尾 / 被抢占都走一小段包络，波形不会从零一刀切出来（没有「咔」「嗒」）；
///   · 循环声只有一个声道一直播，接缝由 <see cref="SoundLoop"/> 交叉淡化，不会每隔几秒重起一段；
///   · 循环声的音量逐采样朝目标靠，天气强度变化时听不到台阶；
///   · 多层叠满时走软限幅而不是硬削波，雨声 + 风声 + 雷声 + 交火同响也不会「滋啦」。
/// </summary>
public sealed class SoundOutput : IDisposable
{
    /// <summary>输出采样率：与原版音效一致。</summary>
    public const int SampleRate = 22050;

    /// <summary>每块输出的采样数（512 → 约 23 毫秒）。</summary>
    private const int BufferSamples = 512;

    private const int BufferCount = 3;

    /// <summary>同时发声的声道上限（不含正在淡出的旧声道）。</summary>
    private const int MaxVoices = 16;

    /// <summary>声道总数上限（含淡出中的）：再挤就丢弃新请求，免得叠成一团糊音。</summary>
    private const int VoiceLimit = 26;

    private const int WaveMapper = -1;

    private const uint CallbackEvent = 0x00050000;

    private const uint WhdrDone = 0x00000001;

    /// <summary>起播淡入时长：短到听不出延迟，又足够盖住波形从零跳起的「咔」。</summary>
    private const float AttackSeconds = 0.002f;

    /// <summary>自然收尾的淡出时长：素材末尾不归零时靠这段收音，否则每声末尾都「嗒」一下。</summary>
    private const float ReleaseSeconds = 0.008f;

    /// <summary>抢声道时旧声道的快速淡出时长。</summary>
    private const float StealSeconds = 0.015f;

    /// <summary>循环声音量从当前值走到目标值的时长：天气强度变化时听不出台阶。</summary>
    private const float LoopVolumeSeconds = 0.35f;

    /// <summary>循环采样接缝的交叉淡化时长：足够长，接缝处听不出接点。</summary>
    private const float LoopCrossfadeSeconds = 0.25f;

    private static readonly int AttackSamples = Math.Max(1, (int)(AttackSeconds * SampleRate));
    private static readonly int ReleaseSamples = Math.Max(1, (int)(ReleaseSeconds * SampleRate));
    private static readonly float AttackStep = 1f / AttackSamples;
    private static readonly float ReleaseStep = 1f / ReleaseSamples;
    private static readonly float LoopVolumeStep = 1f / Math.Max(1f, LoopVolumeSeconds * SampleRate);

    private sealed class Voice
    {
        public short[] Samples = Array.Empty<short>();
        public double Position;
        public double Step = 1.0;

        /// <summary>当前音量，逐采样朝 <see cref="TargetVolume"/> 靠。</summary>
        public float Volume;

        public float TargetVolume;

        /// <summary>每个采样允许的音量变化量；0 表示直接贴合目标。</summary>
        public float VolumeStep;

        /// <summary>去咔哒包络（0~1）：起播淡入、收尾淡出都走它。</summary>
        public float Gain;

        public float GainTarget = 1f;
        public float GainStep;

        /// <summary>循环声：播到末尾回到开头，不回收。</summary>
        public bool Loop;

        /// <summary>正在淡出，包络归零后回收。</summary>
        public bool Releasing;

        /// <summary>对外句柄（只有循环声有），0 表示外部控制不到这条声道。</summary>
        public int Handle;
    }

    private readonly object _gate = new();
    private readonly List<Voice> _voices = new();
    private readonly Stack<Voice> _free = new();
    private readonly Dictionary<int, Voice> _handles = new();
    private readonly Dictionary<SoundClip, short[]> _loopCache = new();
    private readonly int[] _mix = new int[BufferSamples];
    private readonly ManualResetEvent _bufferDone = new(false);
    private readonly byte[][] _buffers = new byte[BufferCount][];
    private readonly GCHandle[] _dataHandles = new GCHandle[BufferCount];
    private readonly WaveHeader[] _headers = new WaveHeader[BufferCount];

    private GCHandle _headersHandle;
    private IntPtr _device;
    private Thread? _thread;
    private volatile bool _stopping;
    private int _nextHandle;

    public SoundOutput()
    {
        for (var i = 0; i < MaxVoices; i++)
            _free.Push(new Voice());

        if (!TryOpenDevice())
            return;

        IsAvailable = true;

        _thread = new Thread(MixLoop)
        {
            IsBackground = true,
            Name = "NEX Audio",
        };
        _thread.Start();
    }

    /// <summary>音频设备是否可用；false 时整个模块静默。</summary>
    public bool IsAvailable { get; }

    /// <summary>主音量（0~1），在混音结果上统一缩放。</summary>
    public float MasterVolume { get; set; } = 0.75f;

    private bool TryOpenDevice()
    {
        var format = new WaveFormat
        {
            FormatTag = 1,
            Channels = 1,
            SamplesPerSecond = SampleRate,
            AverageBytesPerSecond = SampleRate * 2,
            BlockAlign = 2,
            BitsPerSample = 16,
            ExtraSize = 0,
        };

        if (waveOutOpen(out _device, WaveMapper, ref format,
                _bufferDone.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent) != 0)
        {
            _device = IntPtr.Zero;
            _bufferDone.Dispose();
            return false;
        }

        _headersHandle = GCHandle.Alloc(_headers, GCHandleType.Pinned);
        var headerSize = Marshal.SizeOf<WaveHeader>();
        for (var i = 0; i < BufferCount; i++)
        {
            _buffers[i] = new byte[BufferSamples * 2];
            _dataHandles[i] = GCHandle.Alloc(_buffers[i], GCHandleType.Pinned);
            _headers[i] = new WaveHeader
            {
                Data = _dataHandles[i].AddrOfPinnedObject(),
                BufferLength = (uint)_buffers[i].Length,
            };

            waveOutPrepareHeader(_device, HeaderAddress(i), headerSize);
        }

        return true;
    }

    private IntPtr HeaderAddress(int index)
        => _headersHandle.AddrOfPinnedObject() + index * Marshal.SizeOf<WaveHeader>();

    /// <summary>把一段采样排进混音队列。音量按调用方给的 0~1 缩放。</summary>
    public void Play(SoundClip? clip, float volume) => PlayOnce(clip, volume);

    /// <summary>带句柄的短音效可以在播放期间跟随镜头调音，播完或被抢占后自动失效。</summary>
    public int PlayOnce(SoundClip? clip, float volume)
    {
        if (!IsAvailable || clip is null || clip.Samples.Length == 0 || volume <= 0f)
            return 0;

        lock (_gate)
        {
            var voice = AcquireVoice();
            if (voice is null)
                return 0;

            voice.Samples = clip.Samples;
            voice.Step = clip.SampleRate / (double)SampleRate;
            voice.Position = 0;
            voice.Volume = Math.Clamp(volume, 0f, 1f);
            voice.TargetVolume = voice.Volume;
            voice.VolumeStep = 0f;
            voice.Gain = 0f;
            voice.GainTarget = 1f;
            voice.GainStep = AttackStep;
            voice.Loop = false;
            voice.Releasing = false;
            voice.Handle = Track(voice);

            _voices.Add(voice);
            return voice.Handle;
        }
    }

    private int Track(Voice voice)
    {
        do { ++_nextHandle; } while (_nextHandle == 0 || _handles.ContainsKey(_nextHandle));
        _handles[_nextHandle] = voice;
        return _nextHandle;
    }

    /// <summary>
    /// 起一段一直循环的持续声（雨幕、雪幕、风声、虫鸣、篝火）。
    /// 返回句柄用于之后调音量或淡出；返回 0 表示没播出去（没有声卡 / 声道已满 / 音量被静音）。
    /// 采样会先做无缝接缝处理，音量从零开始爬到 <paramref name="volume"/>，不会「啪」地闯进来。
    /// </summary>
    public int PlayLoop(SoundClip? clip, float volume)
    {
        if (!IsAvailable || clip is null || clip.Samples.Length == 0 || volume <= 0f)
            return 0;

        lock (_gate)
        {
            var voice = AcquireVoice();
            if (voice is null)
                return 0;

            voice.Samples = LoopSamples(clip);
            voice.Step = clip.SampleRate / (double)SampleRate;
            voice.Position = 0;
            voice.Volume = 0f;
            voice.TargetVolume = Math.Clamp(volume, 0f, 1f);
            voice.VolumeStep = LoopVolumeStep;
            voice.Gain = 0f;
            voice.GainTarget = 1f;
            voice.GainStep = AttackStep;
            voice.Loop = true;
            voice.Releasing = false;

            voice.Handle = Track(voice);
            _voices.Add(voice);
            return voice.Handle;
        }
    }

    /// <summary>改一段循环声的目标音量：音量逐采样滑过去，天气强度变化听不到台阶。</summary>
    public void SetLoopVolume(int handle, float volume) => SetVolume(handle, volume);

    public bool SetVolume(int handle, float volume)
    {
        if (!IsAvailable || handle == 0) return false;
        lock (_gate)
        {
            if (!_handles.TryGetValue(handle, out var voice) || voice.Releasing) return false;
            voice.TargetVolume = Math.Clamp(volume, 0f, 1f);
            voice.VolumeStep = LoopVolumeStep;
            return true;
        }
    }

    /// <summary>让一段循环声在 <paramref name="fadeSeconds"/> 内淡出并回收；句柄随即失效。</summary>
    public void StopLoop(int handle, float fadeSeconds) => Stop(handle, fadeSeconds);

    public void Stop(int handle, float fadeSeconds)
    {
        if (!IsAvailable || handle == 0)
            return;

        lock (_gate)
        {
            if (_handles.TryGetValue(handle, out var voice))
                BeginRelease(voice, fadeSeconds);
        }
    }

    private Voice? AcquireVoice()
    {
        if (_voices.Count >= VoiceLimit)
            return null;

        var playing = 0;
        for (var i = 0; i < _voices.Count; i++)
        {
            if (!_voices[i].Releasing)
                playing++;
        }

        if (playing >= MaxVoices)
        {
            // 声道用满：把最早起播的一次性声道改成快速淡出，而不是硬切——硬切就是一声「嗒」
            for (var i = 0; i < _voices.Count; i++)
            {
                var candidate = _voices[i];
                if (candidate.Releasing || candidate.Loop)
                    continue;

                BeginRelease(candidate, StealSeconds);
                break;
            }
        }

        return _free.Count > 0 ? _free.Pop() : new Voice();
    }

    private void BeginRelease(Voice voice, float seconds)
    {
        voice.Releasing = true;
        voice.GainTarget = 0f;
        voice.GainStep = 1f / MathF.Max(1f, seconds * SampleRate);
        voice.TargetVolume = voice.Volume;
        voice.VolumeStep = 0f;

        if (voice.Handle != 0)
        {
            _handles.Remove(voice.Handle);
            voice.Handle = 0;
        }
    }

    private short[] LoopSamples(SoundClip clip)
    {
        if (_loopCache.TryGetValue(clip, out var cached))
            return cached;

        var seamless = SoundLoop.MakeSeamless(clip.Samples, clip.SampleRate, LoopCrossfadeSeconds);
        _loopCache[clip] = seamless;
        return seamless;
    }

    private void MixLoop()
    {
        var headerSize = Marshal.SizeOf<WaveHeader>();

        for (var i = 0; i < BufferCount; i++)
        {
            MixInto(_buffers[i]);
            waveOutWrite(_device, HeaderAddress(i), headerSize);
        }

        while (!_stopping)
        {
            // 驱动每播完一块就置位事件；醒来后把所有已完成的块重新填满
            _bufferDone.WaitOne(40);
            _bufferDone.Reset();

            for (var i = 0; i < BufferCount && !_stopping; i++)
            {
                var address = HeaderAddress(i);
                var header = Marshal.PtrToStructure<WaveHeader>(address);
                if ((header.Flags & WhdrDone) == 0)
                    continue;

                MixInto(_buffers[i]);
                waveOutWrite(_device, address, headerSize);
            }
        }
    }

    /// <summary>把当前所有声道混进一块输出缓冲。</summary>
    private void MixInto(byte[] buffer)
    {
        Array.Clear(_mix, 0, BufferSamples);

        lock (_gate)
        {
            for (var i = 0; i < _voices.Count; i++)
                MixVoice(_voices[i]);

            // 播完的声道归还池子：一次性声音走到头即结束，循环声要等淡出包络归零
            for (var i = _voices.Count - 1; i >= 0; i--)
            {
                var voice = _voices[i];
                var finished = voice.Loop
                    ? voice.Releasing && voice.Gain <= 0f
                    : voice.Position >= voice.Samples.Length || (voice.Releasing && voice.Gain <= 0f);

                if (!finished)
                    continue;

                if (voice.Handle != 0)
                    _handles.Remove(voice.Handle);

                voice.Samples = Array.Empty<short>();
                voice.Handle = 0;
                voice.Releasing = false;
                _voices.RemoveAt(i);
                _free.Push(voice);
            }
        }

        var master = Math.Clamp(MasterVolume, 0f, 1f);
        for (var n = 0; n < BufferSamples; n++)
        {
            var value = SoftClip((int)(_mix[n] * master));
            buffer[n * 2] = (byte)value;
            buffer[n * 2 + 1] = (byte)(value >> 8);
        }
    }

    /// <summary>把一条声道叠进这一块的混音缓冲。</summary>
    private void MixVoice(Voice voice)
    {
        var samples = voice.Samples;
        var count = samples.Length;
        if (count == 0)
            return;

        var position = voice.Position;
        var step = voice.Step;
        var volume = voice.Volume;
        var volumeTarget = voice.TargetVolume;
        var volumeStep = voice.VolumeStep;
        var gain = voice.Gain;
        var gainTarget = voice.GainTarget;
        var gainStep = voice.GainStep;

        // 一次性声音走到最后几毫秒也走淡出包络：素材末尾不归零时不会「嗒」一下收得生硬
        if (!voice.Loop && !voice.Releasing && count - position <= ReleaseSamples)
        {
            voice.Releasing = true;
            voice.GainTarget = 0f;
            voice.GainStep = ReleaseStep;
            gainTarget = 0f;
            gainStep = ReleaseStep;
        }

        var mix = _mix;
        for (var n = 0; n < BufferSamples; n++)
        {
            if (position >= count)
            {
                if (!voice.Loop)
                    break;

                // 采样率高于输出的素材步进大于 1，取模才能保证落回区间内
                position %= count;
            }

            var index = (int)position;
            var fraction = (float)(position - index);
            var next = index + 1 < count ? samples[index + 1] : voice.Loop ? samples[0] : samples[index];
            var value = samples[index] + (next - samples[index]) * fraction;

            if (volume < volumeTarget)
                volume = MathF.Min(volumeTarget, volume + volumeStep);
            else
                volume = MathF.Max(volumeTarget, volume - volumeStep);

            if (gain < gainTarget)
                gain = MathF.Min(gainTarget, gain + gainStep);
            else
                gain = MathF.Max(gainTarget, gain - gainStep);

            mix[n] += (int)(value * volume * gain);
            position += step;
        }

        voice.Position = position;
        voice.Volume = volume;
        voice.Gain = gain;
    }

    /// <summary>
    /// 软限幅：多层声音叠到接近满刻度时压一压，而不是硬削平。
    /// 硬削会把波形削成方波，听感就是「滋啦」的爆音——雨声、风声、雷声、交火同时响时最容易撞上。
    /// </summary>
    public static int SoftClip(int value)
    {
        const int knee = 24576;              // 0.75 满刻度以内原样通过
        const int head = short.MaxValue - knee;

        if (value > knee)
            return knee + (int)(head * MathF.Tanh((value - knee) / (float)head));

        if (value < -knee)
            return -knee - (int)(head * MathF.Tanh((-value - knee) / (float)head));

        return value;
    }

    public void Dispose()
    {
        if (!IsAvailable)
            return;

        _stopping = true;
        _bufferDone.Set();
        _thread?.Join(500);
        _thread = null;

        waveOutReset(_device);

        var headerSize = Marshal.SizeOf<WaveHeader>();
        for (var i = 0; i < BufferCount; i++)
        {
            waveOutUnprepareHeader(_device, HeaderAddress(i), headerSize);

            if (_dataHandles[i].IsAllocated)
                _dataHandles[i].Free();
        }

        if (_headersHandle.IsAllocated)
            _headersHandle.Free();

        waveOutClose(_device);
        _device = IntPtr.Zero;
        _bufferDone.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint AverageBytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll", EntryPoint = "waveOutOpen")]
    private static extern int waveOutOpen(out IntPtr device, int deviceId, ref WaveFormat format,
        IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll", EntryPoint = "waveOutPrepareHeader")]
    private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll", EntryPoint = "waveOutWrite")]
    private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll", EntryPoint = "waveOutUnprepareHeader")]
    private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);

    [DllImport("winmm.dll", EntryPoint = "waveOutReset")]
    private static extern int waveOutReset(IntPtr device);

    [DllImport("winmm.dll", EntryPoint = "waveOutClose")]
    private static extern int waveOutClose(IntPtr device);
}
#endif
