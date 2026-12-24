#if NEX_BETA
using System;
using System.Diagnostics;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>在本地逐帧解码 BIK，不生成中间视频或图集。只允许项目附带的解码器读取本地 BIK。</summary>
internal sealed class MediaMovie:IDisposable
{
    private readonly string _file,_exe;
    private Process? _decoder;
    private readonly byte[] _pixels;
    private int _frame=-1;
    public readonly int Width,Height,Frames;
    public readonly float Rate;
    public readonly SoundClip? Sound;

    public MediaMovie(string root,MediaCatalog.Entry entry,byte[] header)
    {
        if(entry.Format!="bik" || header.Length<44 || !header.AsSpan(0,3).SequenceEqual("BIK"u8))
            throw new InvalidDataException("BIK 格式不符");
        Width=BitConverter.ToInt32(header,20);Height=BitConverter.ToInt32(header,24);
        Frames=BitConverter.ToInt32(header,8);
        Rate=BitConverter.ToInt32(header,28)/(float)BitConverter.ToInt32(header,32);
        if(Width is <=0 or >4096 || Height is <=0 or >4096 || Frames is <1 or >9000 || !(Rate>0 && Rate<=120))
            throw new InvalidDataException("视频尺寸或帧率错误");
        _pixels=new byte[Width*Height*4];
        _file=Path.Combine(root,"MixFiles",entry.Path);
        _exe=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../ThirdParty/Media/ffmpeg.exe"));
        if(!File.Exists(_exe))throw new FileNotFoundException("缺少项目内 FFmpeg");
        if(BitConverter.ToInt32(header,40)>0)
        {
            using var audio=Open("-vn","-ac","1","-ar","22050","-t","180","-f","s16le");
            using var buf=new MemoryStream();
            audio.StandardOutput.BaseStream.CopyTo(buf);
            audio.WaitForExit();
            Sound=SoundBag.Decode(buf.ToArray(),22050,0);
        }
    }
    private Process Open(params string[] options)
    {
        var start=new ProcessStartInfo(_exe){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        foreach(var option in new[]{"-nostdin","-loglevel","error","-protocol_whitelist","file,pipe","-f","bink","-i",_file})
            start.ArgumentList.Add(option);
        foreach(var option in options)start.ArgumentList.Add(option);
        start.ArgumentList.Add("pipe:1");
        return Process.Start(start) ?? throw new IOException("解码器未启动");
    }
    public byte[] Read(int index)
    {
        if(index<_frame) Dispose();
        _decoder??=Open("-an","-pix_fmt","rgba","-f","rawvideo");
        while(_frame<index)
        {
            _decoder.StandardOutput.BaseStream.ReadExactly(_pixels);
            _frame++;
        }
        return _pixels;
    }
    public void Dispose()
    {
        if(_decoder==null)return;
        try { if(!_decoder.HasExited)_decoder.Kill();_decoder.WaitForExit(1000); }
        catch(InvalidOperationException){}
        _decoder.Dispose();_decoder=null;_frame=-1;
    }
}
#endif
