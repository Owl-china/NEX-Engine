#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly record struct LocalSound(int Handle, float Scale, float X, float Y, Unit? Source);
    private readonly List<LocalSound> _localSounds = new();
    private readonly DriveStarts _driveStarts = new();

    // 同种引擎共用一条循环，按当前最响的声源调音，避免大编队占满混音声道。
    private sealed class EngineVoice
    {
        public int Handle;
        public float Scale, Gain;
    }
    private readonly Dictionary<string, EngineVoice> _engines = new(StringComparer.OrdinalIgnoreCase);

    private float LocalGain(float x, float y)
    {
        var point = GroundPointOf(x, y);
        return BattleSound.Gain(point.X - SidebarLeft * .5f, point.Y - Height * .5f,
            SidebarLeft, Height, Zoom, MinimumViewZoom());
    }

    private void PlayUnit(string? name, Unit unit, float volume, bool starting = false)
        => PlayAt(name, unit.X, unit.Y, volume, unit, starting);

    private void PlayAt(string? name, float x, float y, float volume, Unit? source = null, bool starting = false,
        int variant=0)
    {
        if (name == null || _sound is not { IsAudible: true }) return;
        float gain = LocalGain(x, y);
        if (gain <= 0) return;
        int handle = _sound.PlayLocal(name, gain * volume, starting, out float scale,variant);
        if (handle != 0) _localSounds.Add(new(handle, scale * volume, x, y, source));
    }

    private readonly GyreAudio _gyreAudio=new();
    private void UpdateBattleAudio(float delta)
    {
        if (_sound is not { IsAudible: true }) return;
        var naval=NavalRules.Active;
        _gyreAudio.Step(this,_waterDepth,naval,delta);
        for (int i = _localSounds.Count - 1; i >= 0; --i)
        {
            var sound = _localSounds[i];
            var unit = sound.Source;
            float gain = unit is null ? LocalGain(sound.X, sound.Y) :
                unit.IsDead || unit.IsLoaded || IsHiddenFromPlayer(unit) ? 0 : LocalGain(unit.X, unit.Y);
            if (!_sound.SetLocalVolume(sound.Handle, sound.Scale * gain)) _localSounds.RemoveAt(i);
        }

        _driveStarts.BeginFrame();
        foreach (var engine in _engines.Values) engine.Gain = 0;
        foreach (var unit in _world.Units)
        {
            if (unit.GyreStrength>0) _gyreAudio.Observe(this,unit,naval.Audio);
            if (!unit.IsAircraft)
            {
                if (unit.IsTrafficMoving && UnitSounds.MoveLoop(unit.Type) is { } start &&
                    _driveStarts.Started(unit) && !IsHiddenFromPlayer(unit))
                    PlayUnit(start, unit, .7f, starting: true);
                continue;
            }
            if (!BattleSound.EngineRunning(unit) || IsHiddenFromPlayer(unit)) continue;
            float gain = LocalGain(unit.X, unit.Y) * .7f;
            if (gain <= 0) continue;
            string name = UnitSounds.MoveLoop(unit.Type) ??
                (unit.IsHelicopter ? "BlackOpsMoveLoop" : "IntruderMoveLoop");
            if (!_engines.TryGetValue(name, out var engine)) _engines[name] = engine = new();
            engine.Gain = Math.Max(engine.Gain, gain);
        }

        foreach (var (name, engine) in _engines)
        {
            if (engine.Gain <= 0)
            {
                if (engine.Handle != 0) _sound.StopLocal(engine.Handle);
                engine.Handle = 0;
            }
            else if (engine.Handle == 0 || !_sound.SetLocalVolume(engine.Handle, engine.Gain * engine.Scale))
                engine.Handle = _sound.PlayEngine(name, engine.Gain, out engine.Scale);
        }
    }

    private void SilenceTerrainSounds(bool reset=false)
    {
        _gyreAudio.Silence(this,reset);
        _volcanic?.SeaAudio?.Silence(this);
    }

    private void FadeBattleSources(bool reset=false)
    {
        SilenceTerrainSounds(reset);
        foreach (var sound in _localSounds) _sound?.StopLocal(sound.Handle);
        foreach (var engine in _engines.Values) _sound?.StopLocal(engine.Handle);
        _localSounds.Clear();
        _engines.Clear();
    }

    private void StopBattleAudio()
    {
        FadeBattleSources(true);
        _driveStarts.Clear();
        _structureHealth.Clear();
        _hadElectricity = true;
    }
}
#endif
