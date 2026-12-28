#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Engine.Audio;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>soundmd.ini 里的一个声音事件：同一件事有若干随机变体文件。</summary>
internal sealed class SoundEvent
{
    public List<string> Files { get; } = new();
    public int FirstBody;
    public int BodyCount;
    public double? RepeatSeconds;

    /// <summary>事件自带的音量（ini 的 Volume= 按 0~100 给）。</summary>
    public float Volume { get; set; } = 0.8f;
}

/// <summary>
/// 游戏层音效库：把「事件名」变成真正能听到的声音。
///
/// 三个来源拼起来：
///   · sound(md).ini 里的事件定义（[GISelect] Sounds= igisea igiseb …）；
///   · audio.bag / audio.idx 里的采样数据（IMA ADPCM 解码在 <see cref="SoundBag"/>）；
///   · 引擎自己的类型表（单位类型 → 语音事件、武器段名 → 开火事件）。
/// 缺任何一环（没装原版音效、没有音频设备）都只是没声音，游戏照常跑。
/// </summary>
internal sealed class SoundBank : IDisposable
{
    /// <summary>同一个事件的最小重复间隔（秒），避免速射武器把耳朵打爆。</summary>
    private const double RepeatGuard = 0.045;

    private readonly SoundBag _bag;
    private MediaCatalog? _media;
    private readonly Dictionary<string,SoundClip> _looseClips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,SoundClip> _embedded = new(StringComparer.OrdinalIgnoreCase);
    private readonly SoundOutput? _output;
    private readonly Dictionary<string, SoundEvent> _events = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lastPlayed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _lastFile = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _random = new();
    private double _clock;
    private readonly Dictionary<string, SoundClip> _engineClips = new(StringComparer.OrdinalIgnoreCase);

    private readonly SoundClip?[] _hailImpactClips = new SoundClip?[4];
    private int _lastPulse = -1;

    /// <summary>秃鹫、布谷鸟与乌鸦的叫声（真实录音），各三个变体，在建立音效库时准备。</summary>
    private readonly SoundClip?[] _vultureClips = new SoundClip?[AmbientBirdSounds.VariantCount];
    private readonly SoundClip?[] _cuckooClips = new SoundClip?[AmbientBirdSounds.VariantCount];
    private readonly SoundClip?[] _crowClips = new SoundClip?[AmbientBirdSounds.VariantCount];

    private SoundBank(SoundBag bag, SoundOutput? output)
    {
        _bag = bag;
        _output = output;
        if (IsAudible)
        {
            // 在地图加载期准备约 1 MiB 的采样，避免首次鸣叫在更新循环里解码和分配大数组。
            for (int i = 0; i < AmbientBirdSounds.VariantCount; i++)
            {
                _cuckooClips[i] = AmbientBirdSounds.CreateCuckoo(i);
                _vultureClips[i] = AmbientBirdSounds.CreateVulture(i);
                _crowClips[i] = AmbientBirdSounds.CreateCrow(i);
            }
        }
    }

    /// <summary>是否真的能出声（没有音效素材或没有声卡时为 false）。</summary>
    public bool IsAudible => _output is { IsAvailable: true };

    /// <summary>已解析出的事件数量，调试日志用。</summary>
    public int EventCount => _events.Count;

    /// <summary>已索引的音效文件数量，调试日志用。</summary>
    public int SoundCount => _bag.EntryCount;

    /// <summary>
    /// 建立音效库。没有任何音效素材或音频设备不可用时返回 null，调用方直接按「没声音」处理。
    /// 素材包自己持有文件句柄，不依赖传入的 <paramref name="library"/> 生命周期。
    /// </summary>
    public static SoundBank? Create(Ra2AssetLibrary library, string gameDirectory, bool withOutput = true)
    {
        var bag = SoundBag.Open(gameDirectory);
        if (bag is null)
            return null;

        var output = withOutput ? new SoundOutput() : null;
        var bank = new SoundBank(bag, output) { _media=library.Media };

        var (baseText, yrText) = library.ReadSoundDefinitions();
        bank.LoadEvents(baseText);
        bank.LoadEvents(yrText);
        if (bank.IsAudible)
            for (int i = 0; i < 4; i++)
            {
                _ = WeatherSoundscape.Prepare("pulse" + i);
                _ = WeatherSoundscape.Prepare("thunder" + (i%2+4*(i/2)));
            }

        return bank;
    }

    /// <summary>事件名对应的采样文件列表；没有该事件时返回空表（调试工具用）。</summary>
    public IReadOnlyList<string> FilesOf(string eventName)
        => _events.TryGetValue(eventName, out var soundEvent) ? soundEvent.Files : Array.Empty<string>();

    /// <summary>按采样文件名取解码结果（调试工具用）。</summary>
    public SoundClip? ReadClip(string file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        if (_embedded.TryGetValue(file,out var local)) return local;
        if (_looseClips.TryGetValue(file,out var cached)) return cached;
        var packed=_bag.Read(file);
        if (packed!=null || _media==null) return packed;
        var e=_media.Find(file) ?? _media.Find(file+".wav") ?? _media.Find(file+".aud");
        if (e==null || e.Format is not ("wav" or "aud") || _media.Read(e.Path) is not {} bytes) return null;
        try
        {
            var clip=e.Format=="wav"?MediaDecoder.Wave(bytes):MediaDecoder.Aud(bytes);
            if (_looseClips.Count>=16) _looseClips.Clear();
            _looseClips[file]=clip;
            return clip;
        }
        catch(System.IO.InvalidDataException) { return null; }
    }

    internal void RegisterClips(string name,SoundClip[] clips,float volume,float repeatSeconds)
    {
        var cue=new SoundEvent { BodyCount=clips.Length, Volume=volume, RepeatSeconds=repeatSeconds };
        for(int i=0;i<clips.Length;i++)
        {
            string file=i==0 ? name : name+"#"+(i+1);
            _embedded[file]=clips[i];
            cue.Files.Add(file);
        }
        _events[name]=cue;
    }

    public void LoadAnnouncer(bool soviet)
    {
        if (_media?.Read("evamd.ini") is not {} data) return;
        foreach(var section in IniFile.Parse(data).Sections)
        {
            var file=section.ReadString(soviet?"Russian":"Allied")?.Split(';')[0].Trim();
            if (string.IsNullOrEmpty(file) || !_bag.Contains(file) && _media.Find(file+".wav")==null) continue;
            var cue=new SoundEvent { BodyCount = 1 };
            cue.Files.Add(file);
            _events[section.Name]=cue;
        }
    }

    internal IEnumerable<string> EventNames => _events.Keys;
    internal IEnumerable<(int Package, string Name, SoundClip? Clip)> ReadSamples() => _bag.ReadSamples();

    private void LoadEvents(string? iniText)
    {
        if (string.IsNullOrWhiteSpace(iniText))
            return;

        var ini = IniFile.ParseText(iniText);
        foreach (var section in ini.Sections)
        {
            if (section.ReadString("Sounds") == null) continue;
            if (MediaRules.Field(section, "Sounds") is not { } sounds)
            {
                // 扩展包显式清空的事件不能回退播放基础包里被移除的声音。
                _events.Remove(section.Name);
                continue;
            }

            var tokens = sounds.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
                continue;

            if (!_events.TryGetValue(section.Name, out var soundEvent))
            {
                soundEvent = new SoundEvent();
                _events[section.Name] = soundEvent;
            }
            else
            {
                soundEvent.Files.Clear();
            }

            foreach (var token in tokens)
            {
                // '$' 前缀表示「音频包里的采样」，去掉后才是 audio.bag 里的名字
                var name = token.TrimStart('$').Trim();
                if (name.Length == 0 || name[0] == ';')
                    break;

                soundEvent.Files.Add(name);
            }

            // 电台前后杂音和引擎起停段不能被随机抽成整句语音或巡航循环。
            var control = (MediaRules.Field(section, "Control") ?? "").ToLowerInvariant()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            int Part(string key) => Array.IndexOf(control, key) < 0 ? 0 :
                int.TryParse(MediaRules.Field(section, key), out int count) ? Math.Max(0, count) : 1;
            int start = Part("attack"), tail = Part("decay");
            if (start >= soundEvent.Files.Count || tail >= soundEvent.Files.Count - start) start = tail = 0;
            soundEvent.FirstBody = start;
            soundEvent.BodyCount = soundEvent.Files.Count - start - tail;
            soundEvent.Volume = int.TryParse(MediaRules.Field(section, "Volume"), out var volume)
                ? Math.Clamp(volume / 100f, 0f, 1f) : 0.8f;
        }
    }

    /// <summary>推进音效库的内部时钟（用于重复播放保护）。</summary>
    public void Update(float delta) => _clock += delta;

    /// <summary>按事件名播一条声音；事件不存在时把名字当成采样文件名直接试。</summary>
    public bool QuietPanel {get;set;}
    public bool Play(string? eventName, float volume = 1f)
        => !(QuietPanel && eventName is "MenuClick" or "MenuTab" or "EVA_Training" or "EVA_Building" or "EVA_NewConstructionOptions") && PlayOnce(eventName, volume, false, out _) != 0;

    public int PlayLocal(string? name, float gain, bool starting, out float scale, int variant=0)
        => PlayOnce(name, gain, starting, out scale,variant);

    private int PlayOnce(string? eventName, float gain, bool starting, out float scale,int variant=0)
    {
        scale = 1f;
        if (string.IsNullOrWhiteSpace(eventName) || !IsAudible || gain <= 0f) return 0;
        var name = eventName.Trim();
        var file = name;
        if (_events.TryGetValue(name, out var cue))
        {
            if (cue.BodyCount <= 0 || cue.Volume <= 0f ||
                _lastPlayed.TryGetValue(name, out var last) && _clock - last < (cue.RepeatSeconds??RepeatGuard)) return 0;
            bool intro = starting && cue.FirstBody > 0;
            int first = intro ? 0 : cue.FirstBody;
            int count = intro ? cue.FirstBody : cue.BodyCount;
            bool pinned=variant>0 && variant<=count;
            int index = pinned ? variant-1 : _random.Next(count);
            if (!pinned && count > 1 && _lastFile.TryGetValue(name, out var previous) && cue.Files[first + index] == previous)
                index = (index + 1) % count;
            file = cue.Files[first + index];
            scale = cue.Volume;
        }
        var handle = _output!.PlayOnce(ReadClip(file), gain * scale);
        if (handle != 0)
        {
            _lastPlayed[name] = _clock;
            _lastFile[name] = file;
        }
        return handle;
    }

    public bool SetLocalVolume(int handle, float volume) => _output?.SetVolume(handle, volume) == true;
    internal int PlayVolcanic(SoundClip clip,float gain)=>_output?.PlayOnce(clip,gain)??0;
    public void StopLocal(int handle) => _output?.Stop(handle, .18f);

    public int PlayEngine(string name, float gain, out float scale)
    {
        scale = 0;
        if (_output == null || !_events.TryGetValue(name, out var cue) || cue.BodyCount <= 0) return 0;
        scale = cue.Volume;
        if (!_engineClips.TryGetValue(name, out var clip))
        {
            var file = cue.Files[cue.FirstBody + _random.Next(cue.BodyCount)];
            if (ReadClip(file) is not {} decoded) return 0;
            _engineClips[name] = clip = decoded;
        }
        return _output.PlayLoop(clip, gain * scale);
    }

    public int PlayWeatherBed(string key, float volume)
    {
        if (_output is null) return 0;
        var job = WeatherSoundscape.Prepare(key);
        if (volume <= 0 || !job.IsCompletedSuccessfully) return 0;
        return _output.PlayLoop(job.Result, volume);
    }

    public void PlayMagneticThunder(float volume, bool distant)
    {
        if (_output is null || volume <= 0) return;
        var roll=WeatherSoundscape.Prepare("thunder"+((distant?4:0)+_random.Next(2)));
        if (roll.IsCompletedSuccessfully) _output.Play(roll.Result,volume);
        else Play("WeatherStrike",volume);
    }

    public void PlayDischargePulse(float volume)
    {
        if (_output is null || volume <= 0) return;
        _lastPulse = (_lastPulse + 1 + _random.Next(3)) % 4;
        var job = WeatherSoundscape.Prepare("pulse" + _lastPulse);
        if (job.IsCompletedSuccessfully) _output.Play(job.Result, volume);
    }

    /// <summary>改一段持续声的目标音量：混音层会逐采样滑过去，不会有台阶。</summary>
    public void SetLoopVolume(int handle, float volume) => _output?.SetLoopVolume(handle, volume);

    /// <summary>让一段持续声在指定时长内淡出。</summary>
    public void StopLoop(int handle, float fadeSeconds) => _output?.StopLoop(handle, fadeSeconds);

    /// <summary>播放一记冰块砸在硬地上的脆响：短促的「咔」带几粒碎冰弹跳，四个变体轮着来。</summary>
    public float PlayHailImpact(float volume = 1f)
    {
        if (_output is null || volume <= 0f)
            return 0f;

        var index = _random.Next(_hailImpactClips.Length);
        _hailImpactClips[index] ??= new SoundClip(BuildHailImpactSamples(index), SoundOutput.SampleRate);
        _output.Play(_hailImpactClips[index]!, volume);
        return _hailImpactClips[index]!.Duration;
    }

    /// <summary>
    /// 合成一记冰块砸地的声音：高频、干、脆，没有任何低频的闷响。
    /// 主体是一记极短的带通噪声（冰壳砸在硬地上碎裂的「咔」），
    /// 后面跟着两三粒更快更小的碎冰弹跳，长度只有几十毫秒，尾巴迅速收干净。
    /// </summary>
    private static short[] BuildHailImpactSamples(int variant)
    {
        variant = Math.Abs(variant) % 4;

        var seconds = 0.055f + variant * 0.012f;
        var count = (int)(SoundOutput.SampleRate * seconds);
        var samples = new short[count];
        var random = new Random(20261260 + variant * 6151);

        // 碎冰弹跳：几粒极短的二次脉冲，落在主体之后的不同时刻
        var shardDelay = new int[3];
        var shardAmp = new float[3];
        for (var s = 0; s < 3; s++)
        {
            shardDelay[s] = (int)(SoundOutput.SampleRate
                * (0.007f + s * 0.009f + (float)random.NextDouble() * 0.006f));
            shardAmp[s] = 0.34f - s * 0.09f + (float)random.NextDouble() * 0.06f;
        }

        var low = 0f;

        for (var i = 0; i < count; i++)
        {
            var t = i / (float)SoundOutput.SampleRate;
            var white = (float)(random.NextDouble() * 2.0 - 1.0);

            // 去掉低频，只留冰块砸在硬地上的高频脆响
            low += (white - low) * 0.28f;
            var high = white - low;

            var crack = high * MathF.Exp(-t * 170f);

            var shards = 0f;
            for (var s = 0; s < 3; s++)
            {
                var since = i - shardDelay[s];
                if (since < 0 || since > 80)
                    continue;

                shards += high * shardAmp[s] * MathF.Exp(-since * 0.13f);
            }

            // 一点很轻的中频「嗒」给冰块一点实体感，但不带低频的沉闷
            var click = MathF.Sin(t * MathF.PI * 2f * (920f + variant * 230f))
                        * MathF.Exp(-t * 110f) * 0.09f;

            var value = (crack * 0.90f + shards) * 0.82f + click;
            samples[i] = (short)Math.Clamp(value * short.MaxValue, short.MinValue, short.MaxValue);
        }

        return samples;
    }

    public void PlayUi(bool tab = false) => Play(tab ? "MenuTab" : "MenuClick", 0.7f);

    /// <summary>
    /// 播放秃鹫叫声（真实录音，见 <see cref="AmbientBirdSounds"/>）：极热沙漠的背景音，
    /// 三个变体随机挑一个。返回时长，调用方按它把下一次叫声排到足够远的地方，避免连着叫。
    /// </summary>
    public float PlayVulture(float volume = 1f)
    {
        if (_output is null || volume <= 0f)
            return 0f;

        var index = _random.Next(_vultureClips.Length);
        _vultureClips[index] ??= AmbientBirdSounds.CreateVulture(index);
        _output.Play(_vultureClips[index]!, volume);
        return _vultureClips[index]!.Duration;
    }

    /// <summary>播放布谷鸟叫声（真实录音）：雾霾天的背景音，同样三个变体随机挑一个。</summary>
    public float PlayCuckoo(float volume = 1f)
    {
        if (_output is null || volume <= 0f)
            return 0f;

        var index = _random.Next(_cuckooClips.Length);
        _cuckooClips[index] ??= AmbientBirdSounds.CreateCuckoo(index);
        _output.Play(_cuckooClips[index]!, volume);
        return _cuckooClips[index]!.Duration;
    }

    /// <summary>播放乌鸦叫声（真实录音）：刮风与沙尘暴里的背景音，三个变体随机挑一个。</summary>
    public float PlayCrow(float volume = 1f)
    {
        if (_output is null || volume <= 0f)
            return 0f;

        var index = _random.Next(_crowClips.Length);
        _crowClips[index] ??= AmbientBirdSounds.CreateCrow(index);
        _output.Play(_crowClips[index]!, volume);
        return _crowClips[index]!.Duration;
    }

    public void Dispose()
    {
        _output?.Dispose();
        _bag.Dispose();
    }
}
#endif
