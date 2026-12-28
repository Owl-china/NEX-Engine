#if NEX_BETA
using System;
using System.IO;
using System.Diagnostics;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Render each simulation step twice, without storing frames on disk or running the
    // simulation a second time. The queue cannot drop or repeat a step under GPU load.
    private int PowerFrameWidth => 8*Math.Min(Width/16,Height/9);
    private int PowerFrameHeight => PowerFrameWidth*9/8;
    private byte[]? _powerRaw,_powerPair;
    private Process? _powerPipe;
    private void StartPowerCapture()
    {
        int w=PowerFrameWidth,h=PowerFrameHeight;
        string path=_powerMovie!;
        if(w<=0 || !path.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase) ||
            File.Exists(path) || File.Exists(path+".part.mp4"))
            throw new IOException("请指定尚不存在的 MP4 文件。");
        if(!PowerOn)throw new InvalidOperationException("超武特效不可用，已停止双版录制。");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string encoder=Path.GetFullPath(Path.Combine("ThirdParty","Media","ffmpeg.exe"));
        if(!File.Exists(encoder))throw new FileNotFoundException("请从 NEX 工程目录运行录制。",encoder);
        var info=new ProcessStartInfo(encoder){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true};
        foreach(var arg in new[]{"-nostdin","-loglevel","error","-f","rawvideo","-pix_fmt","rgba",
            "-s",$"{w*2}x{h}","-framerate","60","-i","pipe:0","-an",
            "-vf","scale=1920:1080:flags=lanczos,setsar=1",
            "-c:v","libx264","-threads","6","-preset","veryfast","-crf","18","-pix_fmt","yuv420p",
            "-movflags","+faststart","-n",path+".part.mp4"}) info.ArgumentList.Add(arg);
        _powerRaw=new byte[checked(Width*Height*4)];
        _powerPair=new byte[checked(w*h*8)];
        _powerPipe=Process.Start(info)??throw new IOException("无法启动录制。");
    }

    private void FinishPowerCapture(bool complete=false)
    {
        if(_powerPipe==null)return;
        using var encoder=_powerPipe;
        _powerPipe=null;
        encoder.StandardInput.Close();
        encoder.WaitForExit();
        _powerRaw=null;_powerPair=null;
        if(!complete)return;
        if(encoder.ExitCode!=0)throw new IOException("超武录制失败。");
        File.Move(_powerMovie+".part.mp4",_powerMovie!);
        _trialRecordDone=true;
        Console.WriteLine($"PowerLab completed {_trialTicks} pairs");
        Window.Close();
    }

    private void RecordPowerFrame()
    {
        if(_powerPipe==null)StartPowerCapture();
        if(_powerRaw!.Length!=checked(Width*Height*4))throw new IOException("录制期间窗口尺寸改变。");
        if(_trial!.Rejected)throw new InvalidDataException("试玩场未能成功发射，已停止录制。");
        int w=PowerFrameWidth,h=PowerFrameHeight;
        Screenshot.ReadRgba(Width,Height,_powerRaw);
        int inset=Width/2-w,y0=(Height-h)/2;
        for(int y=0;y<h;y++)
            Buffer.BlockCopy(_powerRaw,4*((y+y0)*Width+inset),_powerPair!,8*y*w,w*8);
        _powerPipe!.StandardInput.BaseStream.Write(_powerPair!);
        if(_trialTicks>=MathF.Round(_trial.Length*60))FinishPowerCapture(true);
    }
}
#endif
