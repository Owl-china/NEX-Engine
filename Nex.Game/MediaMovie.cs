#if NEX_BETA
using System;
using System.Diagnostics;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>项目自带的解码器直接读取本地 BIK 或 MIX 中的单个 BIK，不生成中间文件。</summary>
internal sealed class MediaMovie:IDisposable
{
    private const int HeaderBytes=44;
    private readonly string _file,_exe;
    private Process? _decoder;
    private readonly byte[] _pixels;
    private int _frame=-1;
    public readonly int Width,Height,Frames;
    public readonly float Rate;
    public readonly SoundClip? Sound;

    public MediaMovie(string root,MediaCatalog.Entry entry,byte[] header)
        :this((Path.GetFullPath(Path.Combine(root,"MixFiles",entry.Path)),
            entry.Format=="bik"?header:throw new InvalidDataException("BIK 格式不符"))) {}

    internal MediaMovie(string archivePath,MixArchive.Entry entry)
        :this(FromArchive(archivePath,entry)) {}

    private static (string File,byte[] Header) FromArchive(string archivePath,MixArchive.Entry entry)
    {
        var path=Path.GetFullPath(archivePath);
        if(path.StartsWith(@"\\",StringComparison.Ordinal))
            throw new InvalidDataException("仅支持本地视频包");
        using var archive=MixArchive.OpenFile(path);
        if(entry.Length<HeaderBytes || !archive.TryGetFileRange(entry,out long start,out long end))
            throw new InvalidDataException("视频条目已变化或超出 MIX 范围");
        var header=archive.ReadEntryRange(entry,0,HeaderBytes);
        if(BitConverter.ToUInt32(header,4)+8L!=entry.Length)
            throw new InvalidDataException("BIK 长度与 MIX 索引不符");
        return (FormattableString.Invariant($"subfile,,start,{start},end,{end},,:{path}"),header);
    }

    private MediaMovie((string File,byte[] Header) source)
    {
        var header=source.Header;
        if(header.Length<HeaderBytes || !header.AsSpan(0,3).SequenceEqual("BIK"u8))
            throw new InvalidDataException("BIK 格式不符");
        Width=BitConverter.ToInt32(header,20);Height=BitConverter.ToInt32(header,24);
        Frames=BitConverter.ToInt32(header,8);
        int numerator=BitConverter.ToInt32(header,28),denominator=BitConverter.ToInt32(header,32);
        Rate=numerator/(float)denominator;
        if(Width is <=0 or >4096 || Height is <=0 or >4096 || Frames is <1 or >9000 ||
            numerator<=0 || denominator<=0 || Rate is <1 or >120)
            throw new InvalidDataException("视频尺寸或帧率错误");
        _pixels=new byte[Width*Height*4];
        _file=source.File;
        _exe=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../ThirdParty/Media/ffmpeg.exe"));
        if(!File.Exists(_exe))throw new FileNotFoundException("缺少项目内 FFmpeg");
        if(BitConverter.ToInt32(header,40)>0)
        {
            // 按实际片长限制音频缓冲，保留末尾不足一秒的采样。
            var duration=FormattableString.Invariant($"{Math.Ceiling(Frames*(double)denominator/numerator)}");
            using var audio=Open("-vn","-ac","1","-ar","22050","-t",duration,"-f","s16le");
            using var buf=new MemoryStream();
            audio.StandardOutput.BaseStream.CopyTo(buf);
            audio.WaitForExit();
            if(audio.ExitCode!=0)throw new InvalidDataException($"BIK 音频解码失败 ({audio.ExitCode})");
            Sound=SoundBag.Decode(buf.ToArray(),22050,0) ?? throw new InvalidDataException("BIK 音轨为空");
        }
    }
    private Process Open(params string[] options)
    {
        var start=new ProcessStartInfo(_exe){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true};
        foreach(var option in new[]{"-nostdin","-loglevel","error","-protocol_whitelist","file,pipe,subfile","-f","bink","-i",_file})
            start.ArgumentList.Add(option);
        foreach(var option in options)start.ArgumentList.Add(option);
        start.ArgumentList.Add("pipe:1");
        return Process.Start(start) ?? throw new IOException("解码器未启动");
    }
    public byte[] Read(int index)
    {
        if((uint)index>=(uint)Frames)throw new ArgumentOutOfRangeException(nameof(index));
        if(index<_frame) Dispose();
        _decoder??=Open("-an","-pix_fmt","rgba","-f","rawvideo");
        try
        {
            while(_frame<index)
            {
                _decoder.StandardOutput.BaseStream.ReadExactly(_pixels);
                _frame++;
            }
        }
        catch(IOException)
        {
            Dispose();
            throw;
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
