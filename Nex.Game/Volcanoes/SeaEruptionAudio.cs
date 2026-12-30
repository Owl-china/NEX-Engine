#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed record SeaAudioRules
{
    internal bool Enabled=true;
    internal float Master=.62f,RepeatSeconds=.45f,FadeSeconds=.16f,LateSeconds=.18f,Pitch=.04f;
    internal int MaxShots=4;
    internal readonly record struct Cue(SeaPlume Kind,string File,bool Landing,int Offset,
        float Position,float Gain,int Priority);
    internal List<Cue> Cues { get; init; }=new();

    internal void Read(SeaPlume kind,Dictionary<string,string> entries)
    {
        foreach(var (name,value) in entries)
        {
            // Only local, simple volcanic sample names. Never allow paths or
            // overrides of unrelated SoundBank events.
            if(name.Length is <5 or >64 || !name.StartsWith("Lava",StringComparison.OrdinalIgnoreCase) ||
                !IsName(name))continue;
            var f=value.Split(',',StringSplitOptions.TrimEntries);
            if(f.Length!=5)continue;
            bool landing=f[0].Equals("Landing",StringComparison.OrdinalIgnoreCase);
            if(!landing && !f[0].Equals("Start",StringComparison.OrdinalIgnoreCase))continue;
            if(!int.TryParse(f[1],out int offset) || offset is < -2048 or >2048 ||
                !int.TryParse(f[2],out int position) || position is <0 or >100 ||
                !int.TryParse(f[3],out int gain) || gain is <=0 or >100 ||
                !int.TryParse(f[4],out int priority) || priority is <0 or >8)continue;
            Cues.Add(new(kind,name,landing,offset,position*.01f,gain*.01f,priority));
        }

        static bool IsName(string name)
        {
            foreach(char c in name)
                if(!char.IsAsciiLetterOrDigit(c) && c!='_' && c!='-')return false;
            return true;
        }
    }
}

// A marker is consumed by crossing it, even when the listener cannot hear it.
// Looking back at an effect or rendering an extra view must not restart a cue.
internal readonly record struct AnimationMarker(double Seconds)
{
    internal bool Crossed(double start,double previous,double now,float late)
    {
        double due=start+Seconds;
        return previous<due && due<=now && (late<=0 || now-due<=late);
    }
}

internal sealed partial class VolcanicTerrain
{
    internal SeaSoundPlayer? SeaAudio { get; private set; }

    internal void PrepareSeaAudio(Func<string,SoundClip> read,Action<string,SoundClip[],float,float> register)
    {
        if(SeaAudio!=null || Eruptions==null)return;
        SeaAudio=SeaSoundPlayer.Prepare(Fx.Eruptions.Audio,Eruptions,new Vector2(middle+.5f),read,register);
    }

    internal sealed class SeaSoundPlayer
    {
        readonly record struct Track(SeaAudioRules.Cue Cue,AnimationMarker Marker,string Name);
        readonly Dictionary<SeaPlume,List<Track>> tracks=new();
        readonly LocalSoundGroup mix=new();
        readonly SeaAudioRules rules;
        readonly Vector2 center;
        double previous=double.NegativeInfinity;

        SeaSoundPlayer(SeaAudioRules rules,Vector2 center)
        {
            this.rules=rules;
            this.center=center;
        }

        internal static SeaSoundPlayer? Prepare(SeaAudioRules rules,SeaEruptions field,Vector2 center,
            Func<string,SoundClip> read,Action<string,SoundClip[],float,float> register)
        {
            if(!rules.Enabled || rules.Master<=0 || rules.MaxShots==0)return null;
            var player=new SeaSoundPlayer(rules,center);
            var loaded=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            foreach(var cue in rules.Cues)
            {
                var sheet=field.Sheet(cue.Kind);
                if(sheet==null)continue;
                int anchor=cue.Landing?sheet.LandingFrameHint:0;
                if((uint)anchor>=sheet.Frames.Length)continue;
                int frame=anchor+cue.Offset;
                if((uint)frame>=sheet.Frames.Length)continue;
                string name="Sea."+cue.File;
                if(!loaded.TryGetValue(name,out bool ready))
                    loaded[name]=ready=Bind(name,cue.File);
                if(!ready)continue;
                if(!player.tracks.TryGetValue(cue.Kind,out var list))
                    player.tracks.Add(cue.Kind,list=new());
                list.Add(new(cue,new(frame/(double)sheet.Fps),name));
            }
            return player.tracks.Count==0?null:player;

            bool Bind(string name,string file)
            {
                try
                {
                    var sample=read(file);
                    if(sample.Samples.Length==0 || sample.SampleRate<=0)return false;
                    // Three pitches share a single PCM buffer. SoundBank rotates
                    // variants and the spatial group applies gain and cooldown.
                    SoundClip Shift(float amount)=>new(sample.Samples,(int)MathF.Round(sample.SampleRate*(1+amount)));
                    SoundClip[] variants=rules.Pitch==0 ? [sample] : [sample,Shift(-rules.Pitch),Shift(rules.Pitch)];
                    register(name,variants,1,0);
                    return true;
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
                {
                    Console.Error.WriteLine($"Skipping volcanic sound {file}: {ex.Message}");
                    return false;
                }
            }
        }

        internal void Step(ILocalListener listener,SeaEruptions field,float dt)
        {
            double now=field.Time;
            if(now<previous)
            {
                Silence(listener);
                previous=now;
                return;
            }
            mix.Begin(listener,dt,rules.Master,rules.FadeSeconds,rules.MaxShots,rules.RepeatSeconds);
            if(now==previous)return;
            foreach(var burst in field.Active)
            {
                if(!tracks.TryGetValue(burst.Kind,out var markers))continue;
                foreach(var track in markers)
                {
                    if(!track.Marker.Crossed(burst.Start,previous,now,rules.LateSeconds))continue;
                    var cue=track.Cue;
                    Vector2 p=Vector2.Lerp(burst.Root,burst.Landing,cue.Position);
                    var tile=Ra2Game.LocalToTile(center,new(p.X,2*p.Y));
                    mix.Once(listener,track.Name,cue.Gain,tile,priority:cue.Priority);
                }
            }
            previous=now;
        }

        internal void Silence(ILocalListener listener)=>mix.Clear(listener);
    }
}
#endif
