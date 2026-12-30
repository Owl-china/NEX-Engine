#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

// A local layer can follow a unit or stay at a point. The listener owns projection,
// visibility and the existing SoundBank. No timer or clip cursor advances the simulation.
internal interface ILocalListener
{
    float Gain(Vector2 at,Unit? source);
    int Start(string name,bool loop,float level);
    bool Set(int handle,float level);
    void Stop(int handle,float fade);
}

internal sealed class LocalSoundGroup
{
    private readonly record struct Shot(int Handle,Vector2 Point,Unit? Source,float Level,int Priority);
    private readonly List<Shot> _playing=new();
    private readonly Dictionary<string,double> _last=new(StringComparer.Ordinal);
    private double _time;
    private int _limit;
    private float _master,_fade,_interval;
    public int Count=>_playing.Count;

    public void Begin(ILocalListener listener,float dt,float master,float fade,int limit,float interval)
    {
        _time+=dt;
        _master=master;
        _fade=fade;
        _limit=limit;
        _interval=interval;
        for(int i=_playing.Count-1;i>=0;i--)
        {
            var s=_playing[i];
            float level=master*s.Level*listener.Gain(s.Point,s.Source);
            if(level>0 && listener.Set(s.Handle,level))continue;
            if(level<=0)listener.Stop(s.Handle,fade);
            _playing.RemoveAt(i);
        }
        while(_playing.Count>limit)Retire(listener,int.MaxValue);
    }

    // Evict the oldest sound of the lowest priority. A calm splash never steals a sinking cue.
    private bool Retire(ILocalListener listener,int priority)
    {
        int slot=-1;
        for(int i=0;i<_playing.Count;i++)
            if(_playing[i].Priority<priority){slot=i;priority=_playing[i].Priority;}
        if(slot<0)return false;
        listener.Stop(_playing[slot].Handle,_fade);
        _playing.RemoveAt(slot);
        return true;
    }

    public bool Once(ILocalListener listener,string name,float level,Vector2 at,Unit? source=null,int priority=0)
    {
        if(_limit==0 || level<=0 || _master<=0 ||
            _last.TryGetValue(name,out var last) && _time-last<_interval)return false;
        float gain=level*_master*listener.Gain(at,source);
        if(gain<=0 || _playing.Count>=_limit && !Retire(listener,priority))return false;
        int handle=listener.Start(name,false,gain);
        if(handle==0)return false;
        _last[name]=_time;
        _playing.Add(new(handle,at,source,level,priority));
        return true;
    }

    public void Bed(ILocalListener listener,ref int handle,string name,float level)
    {
        float gain=_master*level;
        if(gain<=0)
        {
            if(handle!=0)listener.Stop(handle,_fade);
            handle=0;
        }
        else if(handle==0 || !listener.Set(handle,gain))
            handle=listener.Start(name,true,gain);
    }

    public void Clear(ILocalListener listener)
    {
        foreach(var s in _playing)listener.Stop(s.Handle,_fade);
        _playing.Clear();
        _last.Clear();
        _master=0;
    }
}

public sealed partial class Ra2Game : ILocalListener
{
    float ILocalListener.Gain(Vector2 at,Unit? source)
    {
        if(source!=null)
            return source.IsDead || source.IsLoaded || IsHiddenFromPlayer(source) ? 0 : LocalGain(source.X,source.Y);
        return _world.Fog.IsVisible(at.X,at.Y) ? LocalGain(at.X,at.Y) : 0;
    }

    int ILocalListener.Start(string name,bool loop,float gain)
    {
        if(_sound is not {IsAudible:true})return 0;
        return loop ? _sound.PlayEngine(name,gain,out _) : _sound.PlayLocal(name,gain,false,out _);
    }
    bool ILocalListener.Set(int handle,float level)=>_sound?.SetLocalVolume(handle,level)==true;
    void ILocalListener.Stop(int handle,float fade)=>_sound?.StopLoop(handle,fade);
}
#endif
