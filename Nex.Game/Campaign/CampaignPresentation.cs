#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nex.Engine;
using Nex.Engine.Formats;
using static Nex.App.OpsCanvas;

namespace Nex.App;

/// <summary>Turn map media references into HUD, audio and video. Never alters the simulation.</summary>
internal sealed class CampaignPresentation : IDisposable
{
    private readonly record struct Cue(string? Speech,CampaignFilm? Film);
    private readonly CampaignMission mission;
    private readonly CampaignPlayer player;
    private readonly CampaignTheme theme;
    private readonly Queue<Cue> radio=new();
    private readonly Queue<CampaignFilm> movies=new();
    private readonly HashSet<string> presented=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,CampaignVoice> lines=new(StringComparer.OrdinalIgnoreCase);
    private sealed class Emitter(string name,int point,bool loop,float min,float max)
    {
        internal readonly string Name=name;
        internal readonly int Point=point;
        internal readonly bool Loop=loop;
        internal int Handle;
        internal float Gain,Scale,Wait;
        internal float Delay()=>min+(max-min)*Random.Shared.NextSingle();
    }
    private readonly List<Emitter> spots=new();
    private readonly Lazy<IniFile> soundRules;
    private readonly int ambientChannels;
    private float elapsed;
    internal Func<int,float>? GainAt;
    private readonly List<(string[] Lines,float Seconds)> notices=new();
    private readonly string[] objectives;
    private readonly int objectiveKey;
    private readonly string title;
    private readonly bool showFilms,subtitles;
    private readonly float messageTime,captionTime,speechGain,effectGain,ambientGain;
    private readonly string winVoice,loseVoice,cheer;
    private bool held,skipDown,finished,cinema;
    private int voiceHandle;
    private string? announced;
    private SoundBank? mixer;
    private float remaining;
    private string[] caption=[];
    private string timerLabel="";
    internal bool Blocking=>cinema || movies.Count!=0;

    internal CampaignPresentation(CampaignMission mission,CampaignLibrary library,IniFile settings)
    {
        this.mission=mission;
        player=new CampaignPlayer(library);
        var config=settings.GetSection("CampaignPresentation");
        float Number(string key,float fallback,float min=0,float max=1)=>
            float.TryParse(MediaRules.Field(config,key),NumberStyles.Float,CultureInfo.InvariantCulture,out float n)
            && float.IsFinite(n)?Math.Clamp(n,min,max):fallback;
        objectiveKey=Math.Clamp(config?.ReadInt("ObjectiveKey",191)??191,0,254);
        showFilms=config?.ReadBool("Movies",true)??true;
        subtitles=config?.ReadBool("Subtitles",true)??true;
        messageTime=Number("MessageSeconds",6,.5f,60);
        captionTime=Number("CaptionSeconds",3,.5f,30);
        speechGain=Number("SpeechGain",1);
        effectGain=Number("EffectGain",.75f);
        ambientGain=Number("AmbientGain",.22f);
        theme=new(library,mission.Edition.Expansion,Number("ThemeGain",.35f));
        ambientChannels=Math.Clamp(config?.ReadInt("AmbientChannels",4)??4,1,8);
        soundRules=new(()=>IniFile.Parse(MediaCatalog.Open(library.Root).Read(
            mission.Edition.Expansion?"soundmd.ini":"sound.ini")??[]));
        winVoice=MediaRules.Field(config,"WinVoice")??"EVA_MissionAccomplished";
        loseVoice=MediaRules.Field(config,"LoseVoice")??"EVA_MissionFailed";
        cheer=MediaRules.Field(config,"Cheer")??"Cheer";
        title=mission.ShortTitle+(objectiveKey==0?"":"    ·    按住 "+KeyBindings.Format(objectiveKey)+" 查看目标");
        objectives=Wrap(mission.Objectives.Length>0?mission.Objectives:mission.Briefing);
        foreach(var v in mission.Voices)lines.TryAdd(v.Event,v);
        string side=mission.Scenario.StartsWith("SOV",StringComparison.OrdinalIgnoreCase)?"Russian":"Allied";
        foreach(var v in mission.Edition.Voices.Advisors)
            if(v.Side==side || v.Side.Length==0)lines.TryAdd(v.Event,v);
    }

    internal void Apply(CampaignAction action,SoundBank? sound)
    {
        if(finished)return;
        if(sound!=null)mixer=sound;
        string id=action.Value;
        switch(action.Kind)
        {
            case 10:case 100:case 117:
                if(showFilms && mission.Edition.Film(action.Number) is {} film)
                {
                    if(action.Kind==100)radio.Enqueue(new(null,film));
                    else QueueMovie(film);
                }
                break;
            case 11:
                if(mission.Edition.Text(id) is {} text)
                {
                    notices.Add((Wrap(text),messageTime));
                    if(notices.Count>3)notices.RemoveAt(0);
                }
                break;
            case 19:case 98:
                if(lines.ContainsKey(id))radio.Enqueue(new(id,null));
                else sound?.Play(id,player.Volume*effectGain);
                break;
            case 20:theme.Play(id);break;
            case 21:radio.Enqueue(new(id,null));break;
            case 67:case 68:Announce(action.Kind==67);break;
            case 99:
                if(ambientGain>0)PlaceSound(id,CampaignTeams.Waypoint(action.Waypoint));
                break;
            case 103:timerLabel=mission.Edition.Text(id)??"";break;
            case 113:sound?.Play(cheer,player.Volume*effectGain);break;
            case 116:
                RemoveSounds(CampaignTeams.Waypoint(action.Waypoint));
                break;
        }
    }

    private void PlaceSound(string name,int point)
    {
        if(point<0 || name.Length==0)return;
        if(spots.Any(s=>s.Point==point && StringComparer.OrdinalIgnoreCase.Equals(name,s.Name)))return;
        var section=soundRules.Value.GetSection(name);
        var control=MediaRules.Field(section,"Control")??"";
        var delay=(MediaRules.Field(section,"Delay")??"").Split([' ',',','\t'],StringSplitOptions.RemoveEmptyEntries);
        float Seconds(int i,float fallback)=>i<delay.Length && int.TryParse(delay[i],out int ms)?Math.Clamp(ms,0,600000)*.001f:fallback;
        float min=Seconds(0,0);
        spots.Add(new(name,point,control.Contains("loop",StringComparison.OrdinalIgnoreCase),min,Math.Max(min,Seconds(1,min))));
    }

    private void RemoveSounds(int? point=null,bool preserveLoops=false)
    {
        for(int i=spots.Count-1;i>=0;i--)
        {
            var s=spots[i];
            if(point!=null && point!=s.Point)continue;
            if(s.Handle!=0)mixer?.StopLocal(s.Handle);
            if(preserveLoops && s.Loop){s.Handle=0;continue;}
            spots.RemoveAt(i);
        }
    }

    private void UpdateSounds(float dt)
    {
        if(spots.Count==0 || mixer==null || (elapsed+=dt)<.15f)return;
        float volume=player.Volume*ambientGain;
        foreach(var s in spots)
        {
            float proximity=GainAt?.Invoke(s.Point)??1f;
            s.Gain=float.IsFinite(proximity)?volume*Math.Clamp(proximity,0,1):0;
            s.Wait=Math.Max(0,s.Wait-elapsed);
        }
        elapsed=0;
        // Keep offscreen loops dormant. A shift of the camera can bring them
        // back into range without needing the map trigger to fire a second time.
        spots.Sort(static (a,b)=>a.Gain==b.Gain
            ? (b.Handle!=0).CompareTo(a.Handle!=0) : b.Gain.CompareTo(a.Gain));
        int active=0;
        foreach(var s in spots)
        {
            bool audible=s.Gain>0 && (!s.Loop || active<ambientChannels);
            if(s.Handle!=0)
            {
                if(!audible)mixer.StopLocal(s.Handle);
                else if(mixer.SetLocalVolume(s.Handle,s.Scale*s.Gain)){if(s.Loop)active++;continue;}
                s.Handle=0;
                s.Wait=s.Delay();
                if(!s.Loop)continue;
            }
            if(!audible || s.Wait>0)continue;
            s.Handle=mixer.PlayLocal(s.Name,s.Gain,false,out s.Scale);
            if(s.Handle!=0 && s.Loop)active++;
        }
        spots.RemoveAll(static s=>!s.Loop && s.Handle==0);
    }

    private void Announce(bool won)
    {
        string id=won?winVoice:loseVoice;
        if(announced==id)return;
        announced=id;
        radio.Enqueue(new(id,null));
    }

    private void QueueMovie(CampaignFilm film)
    {
        presented.Add(film.Name);
        movies.Enqueue(film);
        if(!cinema)
        {
            RemoveSounds(preserveLoops:true);
            NextMovie();
        }
    }

    private void NextMovie()
    {
        StopVoice();
        player.Stop();
        cinema=movies.TryDequeue(out var next);
        if(cinema)player.Play(next!);
    }

    internal void Finish(bool won)
    {
        if(finished)return;
        finished=true;
        theme.Dispose();
        held=false;
        notices.Clear();
        RemoveSounds();
        if(!cinema && player.Playing)player.Stop();
        if(announced!=null && radio.Any(c=>c.Speech==announced))announced=null;
        radio.Clear();
        if(showFilms)
            foreach(var reel in mission.Reels)
                if((won ? reel.Role is "胜利" or "结局" : reel.Role=="失败") && !presented.Contains(reel.Film.Name))
                    QueueMovie(reel.Film);
        Announce(won);
    }

    private void StopVoice()
    {
        if(voiceHandle!=0)mixer?.StopLocal(voiceHandle);
        voiceHandle=0;
        remaining=0;
        caption=[];
    }

    private void Speak(string id)
    {
        var line=lines.GetValueOrDefault(id);
        var clip=line==null?null:mixer?.ReadClip(line.File);
        // If a per-mission sample is absent, the ordinary event bank still
        // understands both named sound definitions and direct sample names.
        string key=clip!=null?line!.File:id;
        float volume=speechGain*player.Volume;
        bool narrated=clip!=null && mixer?.IsAudible==true && player.Narrate(clip,speechGain);
        voiceHandle=narrated?0:mixer?.PlayLocal(key,volume,false,out _)??0;
        string? text=line==null?mission.Edition.Voices.Text(id):mission.Edition.Caption(line);
        caption=subtitles && !string.IsNullOrWhiteSpace(text)?Wrap(text):[];
        remaining=clip?.Duration??(caption.Length>0 || voiceHandle!=0?captionTime:0);
    }

    internal void Update(float dt,InputState input,SoundBank? sound)
    {
        if(sound!=null)mixer=sound;
        if(!finished)theme.Update(cinema || mixer?.IsAudible!=true?0:player.Volume);
        bool pressed=input.IsKeyDown(Key.Space) || input.IsKeyDown(13);
        bool skip=pressed && !skipDown;
        skipDown=pressed;
        held=!finished && objectiveKey!=0 && input.IsKeyDown(objectiveKey);
        if(cinema)
        {
            if(skip || !player.Playing || player.Ended)NextMovie();
            return;
        }
        if(!float.IsFinite(dt) || dt<0)dt=0;
        UpdateSounds(dt);
        for(int i=notices.Count-1;i>=0;i--)
        {
            var message=notices[i];
            if(message.Seconds<=dt)notices.RemoveAt(i);
            else notices[i]=(message.Lines,message.Seconds-dt);
        }
        if(player.Ended)player.Stop();
        if(player.Playing)return;
        remaining=Math.Max(0,remaining-dt);
        if(player.Narrating(speechGain) || remaining>0)return;
        if(voiceHandle!=0 && mixer?.SetLocalVolume(voiceHandle,speechGain*player.Volume)==true)return;
        StopVoice();
        if(!radio.TryDequeue(out var cue))return;
        if(cue.Film is {} film)player.Play(film);
        else if(cue.Speech is {} speech)Speak(speech);
    }

    private static string[] Wrap(string text)
    {
        var lines=new List<string>();
        foreach(var row in text.Replace("\r","").Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            int left=0;
            while(left<row.Length)
            {
                int end=Math.Min(row.Length,left+32);
                int space=end<row.Length && row[end]<128 ? row.LastIndexOf(' ',end,end-left) : -1;
                if(space>left+14)end=space+1;
                lines.Add(row[left..end]);
                left=end;
            }
        }
        return lines.ToArray();
    }

    internal void Draw(OpsCanvas g,CampaignTriggers triggers,bool results)
    {
        g=g with {FineText=true};
        if(cinema)
        {
            player.DrawFrame(g,0,0,g.W,g.H-44);
            g.Box(0,g.H-44,g.W,44,Night);
            g.Box(0,g.H-44,g.W*player.Progress,2,Ice);
            g.Text("空格或回车   跳过",g.W-32,g.H-33,16,Mist,1,1);
            return;
        }
        if(results || finished)return;
        float mid=(g.W-255)*.5f;
        g.Box(mid-258,77,516,32,Night,.8f);
        g.Text(title,mid,81,16,Snow,1,.5f,500);
        float y=112;
        if(triggers.TimerRunning || triggers.TimerSeconds>0)
        {
            int t=(int)Math.Ceiling(triggers.TimerSeconds);
            g.Box(mid-258,y,516,34,Night,.85f);
            g.Text($"{timerLabel}    {t/60:00}:{t%60:00}",mid,y+4,18,Amber,1,.5f,500);
            y+=37;
        }
        if(held)y+=Panel(g,mid,y,objectives,true);
        else foreach(var item in notices)y+=Panel(g,mid,y,item.Lines,false);
        if(player.Playing)
        {
            player.DrawFrame(g,20,g.H-306,238,187);
            g.Corners(20,g.H-306,238,187,Ice);
        }
        if(caption.Length>0)Panel(g,mid,g.H-128-caption.Length*25,caption,false);
    }

    private static float Panel(OpsCanvas g,float mid,float y,string[] text,bool objective)
    {
        float height=16+25*text.Length;
        g.Box(mid-320,y,640,height,Night,.88f);
        g.Box(mid-320,y,3,height,objective?Amber:Ice);
        for(int i=0;i<text.Length;i++)
            g.Text(text[i],mid-300,y+7+i*25,18,objective?Amber:Snow,max:604);
        return height+4;
    }

    public void Dispose()
    {
        StopVoice();
        RemoveSounds();
        movies.Clear();radio.Clear();
        theme.Dispose();
        player.Dispose();
        mixer=null;
    }
}
#endif
