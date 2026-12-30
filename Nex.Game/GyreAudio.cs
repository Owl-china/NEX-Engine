#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

// Edge detection runs even outside the listener's range. A camera jump only brings
// back sustained water, never a queued formation, impact or crew event.
internal struct GyreTransitions
{
    public SeaGyre? Eye {get;private set;}
    private bool _closing,_moving;
    public enum Event { None, Open, Surge, Settle, Close }
    public Event Step(SeaGyre? eye,GyrePhase phase,bool drifting)
    {
        var result=Event.None;
        bool changed=eye!=Eye;
        if(eye==null)
        {
            if(Eye!=null && !_closing)result=Event.Close;
        }
        else if(phase==GyrePhase.Fading)
        {
            if(changed || !_closing)result=Event.Close;
        }
        else if(changed)result=Event.Open;
        else if(drifting!=_moving)result=drifting ? Event.Surge : Event.Settle;
        Eye=eye;
        _closing=phase==GyrePhase.Fading;
        _moving=drifting;
        return result;
    }
}

// One record for an actual current contact only. It is released with the contact.
// Core membership is the very same result used for damage, including non-sinkable hulls.
internal sealed class GyrePressure
{
    private bool _strained;
    private float _wait;
    public bool Pulse(bool inside,float dt,float interval)
    {
        _wait-=dt;
        if(!inside || _strained && (interval==0 || _wait>0))return false;
        _strained=true;
        _wait=interval;
        return true;
    }
}

internal sealed class GyreAudio
{
    private const string Surface="GyreSurface", Undertow="GyreUndertow", Open="GyreOpen", Surge="GyreSurge",
        Settle="GyreSettle", Close="GyreClose", Swallow="GyreSwallow", Plunge="GyreSwallow2", Release="GyreRelease";
    private static readonly string[] Touch=["","GyreTouchSmall","GyreTouchMedium","GyreTouchLarge"];
    private static readonly string[] Strain=["","GyreStrainSmall","GyreStrainMedium","GyreStrainLarge"];
    private readonly LocalSoundGroup _mix=new();
    private readonly Dictionary<Unit,GyrePressure> _held=new();
    private GyreTransitions _phase;
    private int _foam,_suction;
    internal int Contacts=>_held.Count;

    // Identical event gain in the bank. All balances are resolved at the listener so
    // Studio edits need neither new clips nor a restart of the spawn timer.
    internal static void Register(Action<string,SoundClip[],float,float> add)
    {
        void Bind(string key)
        {
            var first=NavalAudio.Load(key);
            var second=key==Surge ? NavalAudio.Load(key+"2") : null;
            if(first!=null)add(key,second==null?[first]:[first,second],1,0);
            else if(second!=null)add(key,[second],1,0);
        }
        Bind(Surface);Bind(Undertow);Bind(Open);Bind(Surge);Bind(Settle);Bind(Close);
        Bind(Swallow);Bind(Plunge);Bind(Release);
        for(int i=1;i<Touch.Length;i++){Bind(Touch[i]);Bind(Strain[i]);}
    }

    internal static void Prepare(SoundBank? bank)
    {
        if(bank is {IsAudible:true} && bank.FilesOf(Surface).Count==0)Register(bank.RegisterClips);
    }

    internal void Step(ILocalListener listener,WaterDepthMap sea,NavalRules rules,float dt)
    {
        var eye=sea.Gyre;
        var old=_phase.Eye;
        if(eye==null && old==null && _mix.Count==0)return;
        var cycle=sea.Gyres;
        var a=rules.Audio;
        var phase=cycle?.Phase??GyrePhase.Active;
        _mix.Begin(listener,dt,a.Enabled?a.Master:0,a.FadeSeconds,a.MaxShots,a.RepeatSeconds);
        var cue=_phase.Step(eye,phase,cycle?.Drifting==true);
        if(old!=eye)_held.Clear();
        var at=(eye??old)?.Center??default;
        switch(cue)
        {
            case GyreTransitions.Event.Open: _mix.Once(listener,Open,a.Open,at,priority:1);break;
            case GyreTransitions.Event.Surge: _mix.Once(listener,Surge,a.Surge,at,priority:1);break;
            case GyreTransitions.Event.Settle: _mix.Once(listener,Settle,a.Settle,at);break;
            case GyreTransitions.Event.Close: _mix.Once(listener,Close,a.Close,at,priority:1);break;
        }
        float power=eye==null || !a.Enabled || a.Master<=0 ? 0 : eye.Strength*listener.Gain(at,null);
        float speed=Math.Clamp((cycle?.Speed??0)/rules.Drift.SpeedMax,0,1);
        _mix.Bed(listener,ref _foam,Surface,power*(a.Surface+a.MovingBoost*speed));
        _mix.Bed(listener,ref _suction,Undertow,power*a.Undertow);

        // Visit only the affected subset. The existing battle voice pass discovers new contacts.
        foreach(var (ship,pressure) in _held)
        {
            if(ship.IsDead || ship.IsLoaded || ship.Ship.Class==ShipClass.None || ship.GyreStrength<=0)
            {
                _held.Remove(ship);
                if(!ship.IsDead && !ship.IsLoaded && phase==GyrePhase.Active && rules.Enabled)
                    _mix.Once(listener,Release,a.Release*Wet(ship,a),new(ship.X,ship.Y),ship);
                continue;
            }
            if(pressure.Pulse(ship.InGyreCore && phase!=GyrePhase.Fading,dt,a.StrainSeconds))Hull(listener,ship,a,true);
        }
    }

    private static float Wet(Unit ship,GyreAudioRules a)=>ship.IsSubmerged?a.Submerged:1;

    internal void Observe(ILocalListener listener,Unit ship,GyreAudioRules a)
    {
        if(_phase.Eye==null || ship.IsDead || ship.IsLoaded || ship.Ship.Class==ShipClass.None ||
            ship.GyreStrength<a.Contact || _held.ContainsKey(ship))return;
        var pressure=new GyrePressure();
        _held.Add(ship,pressure);
        Hull(listener,ship,a,pressure.Pulse(ship.InGyreCore,0,a.StrainSeconds));
    }

    private void Hull(ILocalListener listener,Unit ship,GyreAudioRules a,bool stress)
    {
        var tier=ship.Ship.Class;
        float volume=tier switch
        {
            ShipClass.Small=>stress?a.StrainSmall:a.TouchSmall,
            ShipClass.Medium=>stress?a.StrainMedium:a.TouchMedium,
            _=>stress?a.StrainLarge:a.TouchLarge
        };
        _mix.Once(listener,(stress?Strain:Touch)[(int)tier],volume*Wet(ship,a),new(ship.X,ship.Y),ship,stress?1:0);
    }

    // A real swallow already supplies the entry transient. Do not stack two full-scale
    // ordinary impacts on top of it. Air, bottom contact and explosions are unchanged.
    internal static float WreckLevel(bool heardSwallow,FloodCue cue,GyreAudioRules a) =>
        heardSwallow && a.Enabled && a.Master>0 && a.MaxShots>0 && cue is (FloodCue.Flood or FloodCue.Strain)
            ? a.WreckBlend : 1;

    // Anchor at the loss position. As with the wreck audio, don't follow a dead unit.
    internal bool Lost(ILocalListener listener,Unit ship,GyreAudioRules a)
    {
        if(!ship.LostInGyre || ship.Ship.Class==ShipClass.None || !a.Enabled)return false;
        bool small=ship.Ship.Class==ShipClass.Small;
        return _mix.Once(listener,small?Swallow:Plunge,(small?a.Swallow:a.Plunge)*Wet(ship,a),new(ship.X,ship.Y),priority:2);
    }

    internal void Silence(ILocalListener listener,bool reset=false)
    {
        _mix.Clear(listener);
        _mix.Bed(listener,ref _foam,Surface,0);
        _mix.Bed(listener,ref _suction,Undertow,0);
        if(!reset)return;
        _phase=default;
        _held.Clear();
    }
}
#endif
