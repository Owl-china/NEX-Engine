#if NEX_BETA
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine;

namespace Nex.App;

// Render thread owns readback. The encoder worker alone owns the pipe and the output file.
internal sealed class BattleRecorder
{
    private const int Rate=60;
    private readonly int _width,_height;
    private readonly Stopwatch _clock=new();
    private readonly BlockingCollection<(long At,byte[] Data)> _queue=new(3);
    private readonly ConcurrentQueue<byte[]> _free=new();
    private readonly Process _ffmpeg;
    private readonly string _path;
    private long _last=-1, _end;
    internal Task<string> Result { get; }
    internal int Seconds => (int)_clock.Elapsed.TotalSeconds;
    private long Tick => _clock.ElapsedTicks*Rate/Stopwatch.Frequency;

    internal BattleRecorder(int w,int h)
    {
        _width=w; _height=h;
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../.."));
        var dir=Directory.CreateDirectory(Path.Combine(root,"Recordings"));
        _path=Path.Combine(dir.FullName,$"NEX-{DateTime.Now:yyyyMMdd-HHmmss-fff}.mp4");
        var info=new ProcessStartInfo(Path.Combine(root,"ThirdParty","Media","ffmpeg.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true
        };
        foreach(var arg in new[]{"-nostdin","-loglevel","error","-f","rawvideo","-pix_fmt","rgba",
            "-s",$"{w}x{h}","-framerate","60","-i","pipe:0","-an","-vf","crop=trunc(iw/2)*2:trunc(ih/2)*2",
            "-c:v","libx264","-threads","4","-preset","ultrafast","-crf","17","-pix_fmt","yuv420p",
            "-movflags","+faststart","-n",_path+".part.mp4"}) info.ArgumentList.Add(arg);
        for(int i=0;i<4;i++)_free.Enqueue(new byte[checked(w*h*4)]);
        _ffmpeg=Process.Start(info)??throw new IOException("ffmpeg");
        Result=Task.Run(Encode);
    }

    internal bool Capture(int w,int h)
    {
        if(w!=_width || h!=_height || Result.IsCompleted)return false;
        long at=Tick;
        if(at<=_last || !_free.TryDequeue(out var data))return true;
        Screenshot.ReadRgba(w,h,data);
        if(!_clock.IsRunning)_clock.Start();
        if(_queue.TryAdd((at,data)))_last=at;
        else _free.Enqueue(data);
        return true;
    }

    internal Task<string> Finish()
    {
        _clock.Stop();
        _end=Tick;
        _queue.CompleteAdding();
        return Result;
    }

    private string Encode()
    {
        try
        {
            using(_ffmpeg)
            {
                using(var pipe=_ffmpeg.StandardInput.BaseStream)
                {
                    long written=0;
                    byte[]? last=null;
                    // Repeat the preceding frame when rendering or encoding runs below 60 Hz.
                    void Until(long at)
                    {
                        if(last==null)return;
                        while(written<at){pipe.Write(last);written++;}
                    }
                    foreach(var frame in _queue.GetConsumingEnumerable())
                    {
                        Until(frame.At);
                        if(last!=null)_free.Enqueue(last);
                        last=frame.Data;
                        Until(frame.At+1);
                    }
                    Until(_end);
                }
                if(!_ffmpeg.WaitForExit(30000)){_ffmpeg.Kill();return "编码超时";}
                if(_ffmpeg.ExitCode!=0 || _last<0)return "录像失败，请检查剩余磁盘空间";
            }
            File.Move(_path+".part.mp4",_path);
            return "已保存  Recordings / "+Path.GetFileName(_path);
        }
        catch(Exception ex){Console.WriteLine(ex);return "录像保存失败，请检查磁盘或编码器";}
    }
}
#endif
