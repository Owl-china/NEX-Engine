#if NEX_BETA
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Audio;
using Nex.Engine.Formats;
using static Nex.App.OpsCanvas;

namespace Nex.App;

/// <summary>One preview channel. Only the render thread touches GPU resources.</summary>
internal sealed class CampaignPlayer(CampaignLibrary library) : IDisposable
{
    private SoundBank? bank;
    private SoundOutput? audio;
    private int handle;
    private readonly Stopwatch clock=new();
    private Task<MediaMovie>? loading;
    private MediaMovie? movie;
    private Texture? texture;
    private int frame=-1;
    private float duration;
    internal string Status {get;private set;}="";
    internal bool Playing=>loading!=null || movie!=null;
    internal bool Ended=>movie!=null && frame>=0 && clock.Elapsed.TotalSeconds>=duration;
    internal float Progress=>duration<=0 ? 0 : Math.Min(1,(float)clock.Elapsed.TotalSeconds/duration);
    internal float Volume=>CommandSettings.Volume*library.Volume;

    internal void Play(CampaignVoice voice)
    {
        Stop();
        if(Volume<=0){Status="菜单音量已静音";return;}
        try
        {
            if(bank==null)
            {
                using var assets=Ra2AssetLibrary.Open(library.Root);
                bank=SoundBank.Create(assets,library.Root,withOutput:false);
            }
            if(bank?.ReadClip(voice.File) is not {} clip){Status="未找到音频  "+voice.File;return;}
            duration=clip.Duration;
            StartSound(clip);
            if(handle!=0){clock.Restart();Status="正在播放  "+voice.File;}
        }
        catch(Exception e) when(IsMediaError(e)){Status="无法播放  "+e.Message;}
    }

    private void StartSound(SoundClip? clip,float gain=1)
    {
        if(clip==null || Volume*gain<=0)return;
        audio??=new SoundOutput();
        handle=audio.PlayOnce(clip,Volume*gain);
        if(handle==0)Status="音频设备不可用";
    }

    // Share the movie output with dialogue. Heavy fighting can otherwise
    // evict the oldest voice from the world mixer halfway through a line.
    internal bool Narrate(SoundClip clip,float gain)
    {
        if(Playing)return false;
        StopSound();
        StartSound(clip,gain);
        return handle!=0;
    }

    internal bool Narrating(float gain)=>!Playing && handle!=0 && audio?.SetVolume(handle,Volume*gain)==true;

    private void StopSound()
    {
        if(handle!=0)audio?.Stop(handle,0);
        handle=0;
    }

    internal void Play(CampaignFilm film)
    {
        Stop();
        loading=Task.Run(()=>
        {
            var reader=new MediaMovie(film.Path,film.Entry);
            try {reader.Read(0);return reader;}
            catch {reader.Dispose();throw;}
        });
    }

    private static bool IsMediaError(Exception e)=>e is IOException or InvalidDataException or
        UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception;

    // The archive, a blocking cutscene and an in-game transmission share one
    // decoder. Only the caller decides how much screen space the player owns.
    internal void DrawFrame(OpsCanvas g,float x,float y,float width,float height)
    {
        g.Box(x,y,width,height,(0,0,0));
        try
        {
            if(loading is {IsCompleted:true} job)
            {
                loading=null;
                movie=job.GetAwaiter().GetResult();
                duration=movie.Frames/movie.Rate;
            }
            if(movie is {} m)
            {
                int next=Math.Min(m.Frames-1,(int)(clock.Elapsed.TotalSeconds*m.Rate));
                if(frame!=next)
                {
                    var pixels=m.Read(next);
                    if(texture==null)
                    {
                        texture=Texture.FromLinearGround(m.Width,m.Height,pixels);
                        StartSound(m.Sound);
                        clock.Restart();
                    }
                    else texture.RefreshSurface(pixels);
                    frame=next;
                }
                float scale=Math.Min(width/m.Width,height/m.Height);
                float w=m.Width*scale,h=m.Height*scale;
                g.R.Draw(texture!,(x+(width-w)/2)*g.S,(y+(height-h)/2)*g.S,w*g.S,h*g.S);
            }
            else g.Text("正在读取影片",x+width/2,y+height/2-15,18,Mist,1,.5f);
        }
        catch(Exception e) when(IsMediaError(e))
        {
            Stop();
            Status="影片无法播放  "+e.Message;
        }
    }

    internal void Draw(OpsCanvas g,bool deploying)
    {
        DrawFrame(g,0,0,g.W,g.H-66);
        g.Box(0,g.H-66,g.W,66,(0,0,0));
        g.Box(0,g.H-66,g.W,2,Steel);
        g.Box(0,g.H-66,g.W*Progress,2,Ice);
        g.Text(deploying?"ESC   取消部署":"ESC   返回档案",45,g.H-44,16,Mist);
        g.Text(Status,g.W/2,g.H-44,16,Amber,1,.5f,g.W-600);
        g.Option(deploying?"跳过并部署    空格":"结束播放    空格",g.W-247,g.H-55,215,44,true,Ice);
    }

    internal void Stop()
    {
        // A skip during first-frame decoding must still close the short-lived reader.
        if(loading is {} job)
        {
            loading=null;
            _=job.ContinueWith(t=>
            {
                if(t.IsCompletedSuccessfully)t.Result.Dispose();
                else _=t.Exception;
            },TaskScheduler.Default);
        }
        StopSound();
        clock.Reset();duration=0;frame=-1;Status="";
        texture?.Dispose();texture=null;
        movie?.Dispose();movie=null;
    }
    public void Dispose()
    {
        Stop();
        bank?.Dispose();bank=null;
        audio?.Dispose();audio=null;
    }
}
#endif
