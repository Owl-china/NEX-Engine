#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

// All thresholds operate on the existing hull motion. No second audio timeline.
[Flags]
internal enum FloodCue { None=0, Strain=1, Flood=2, Air=4, Keel=8 }

internal sealed record NavalAudio
{
    internal const int StyleCount=3;
    public int Style {get;init;}
    public float Strain {get;init;}=.38f;
    public float Flood {get;init;}=.60f;
    public float Air {get;init;}=.36f;
    public float Keel {get;init;}=.25f;
    public float Shell {get;init;}=.42f;
    public float Heavy {get;init;}=.65f;
    public float Bomb {get;init;}=.78f;
    public float Depth {get;init;}=.82f;
    public float AirProgress {get;init;}=.62f;
    public float LargeSeconds {get;init;}=4.8f;
    public float LargeRate {get;init;}=.84f;
    public float RepeatSeconds {get;init;}=.15f;

    public NavalAudio Read(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("NavalAudio",out var row))return this;
        float Get(string key,float current,float min=0,float max=1) =>
            row.TryGetValue(key,out var raw) &&
            float.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out float value) &&
            float.IsFinite(value) ? Math.Clamp(value,min,max) : current;
        return this with
        {
            Style=(int)Get(nameof(Style),Style,0,StyleCount),
            Strain=Get(nameof(Strain),Strain), Flood=Get(nameof(Flood),Flood),
            Air=Get(nameof(Air),Air), Keel=Get(nameof(Keel),Keel),
            Shell=Get(nameof(Shell),Shell), Heavy=Get(nameof(Heavy),Heavy),
            Bomb=Get(nameof(Bomb),Bomb), Depth=Get(nameof(Depth),Depth),
            AirProgress=Get(nameof(AirProgress),AirProgress),
            LargeSeconds=Get(nameof(LargeSeconds),LargeSeconds,.5f,60),
            LargeRate=Get(nameof(LargeRate),LargeRate,.5f,1.5f),
            RepeatSeconds=Get(nameof(RepeatSeconds),RepeatSeconds,0,2)
        };
    }

    // Consume transitions even outside the view. A newly visible wreck must never replay them.
    public FloodCue Advance(ref FloodCue seen,float progress,float depth,float beam,bool submerged)
    {
        var next=seen;
        if(!submerged && progress>=.105f && depth>-.06f)next|=FloodCue.Strain;
        if((next&FloodCue.Strain)!=0 && depth>.39f+.16f*beam)next|=FloodCue.Flood;
        if(progress>=AirProgress)next|=FloodCue.Air;
        if(progress>=1)next|=FloodCue.Keel;
        var changed=next & ~seen;
        seen=next;
        return changed;
    }

    internal static string? Explosion(Effect effect,TerrainType ground)
    {
        if(effect.Sound!=null)return effect.Sound;
        if(effect.Size<1.5f)return null;
        bool large=effect.Size>=2.2f;
        if(ground==TerrainType.Water && !effect.PowerLayer && effect.Altitude<=0 &&
            effect.Anchor is not {Lift:>0})
        {
            if(effect.Altitude<0 || effect.Anchor is {Lift:<0})return WaterImpact.DepthBlast;
            return large ? WaterImpact.BombBlast : WaterImpact.HeavyBlast;
        }
        return large ? "Explosion01" : "Explosion14";
    }

    internal static SoundClip? Load(string name)
    {
        using var stream=typeof(NavalAudio).Assembly.GetManifestResourceStream($"Naval.{name}.wav");
        if(stream==null)return null;
        try
        {
            var bytes=new byte[stream.Length];
            stream.ReadExactly(bytes);
            return MediaDecoder.Wave(bytes);
        }
        catch(Exception e) when(e is IOException or InvalidDataException){return null;}
    }

    // Shuffle each group of three, including a guard at the boundary between groups.
    internal sealed class Rotation
    {
        private readonly int[] _order=new int[StyleCount];
        private int _next=StyleCount;
        public int Take()
        {
            if(_next==StyleCount)
            {
                int last=_order[^1];
                for(int i=0;i<StyleCount;i++)_order[i]=i+1;
                Random.Shared.Shuffle(_order);
                if(_order[0]==last)
                {
                    int other=Random.Shared.Next(1,StyleCount);
                    (_order[0],_order[other])=(_order[other],_order[0]);
                }
                _next=0;
            }
            return _order[_next++];
        }
    }

    internal void Register(Action<string,SoundClip[],float,float> add)
    {
        SoundClip[] Set(string stem)
        {
            if(Load(stem) is not {} original)return Array.Empty<SoundClip>();
            SoundClip Pick(int id)=>id==1 ? original : Load(stem+id)??original;
            if(Style>0)return new[]{Pick(Style)};
            var clips=new SoundClip[StyleCount];
            for(int i=0;i<clips.Length;i++)clips[i]=Pick(i+1);
            return clips;
        }
        void Bind(string key,SoundClip[] clips,float volume,float rate=1)
        {
            if(clips.Length==0)return;
            add(key,rate==1 ? clips : Array.ConvertAll(clips,
                clip=>new SoundClip(clip.Samples,(int)(clip.SampleRate*rate))),volume,RepeatSeconds);
        }
        void Vessel(FloodCue cue,float volume)
        {
            var clips=Set(cue.ToString());
            Bind(Name(cue,false),clips,volume);
            Bind(Name(cue,true),clips,volume,LargeRate);
        }
        Vessel(FloodCue.Strain,Strain);
        Vessel(FloodCue.Flood,Flood);
        Vessel(FloodCue.Air,Air);
        Vessel(FloodCue.Keel,Keel);
        var surface=Set("Surface");
        Bind(WaterImpact.ShellBlast,surface,Shell,1.19f);
        Bind(WaterImpact.HeavyBlast,surface,Heavy);
        Bind(WaterImpact.BombBlast,surface,Bomb,.85f);
        Bind(WaterImpact.DepthBlast,Set("Depth"),Depth);
    }

    internal static string Name(FloodCue cue,bool large)=>(large?"NexLarge":"NexSmall")+cue;
}
#endif
