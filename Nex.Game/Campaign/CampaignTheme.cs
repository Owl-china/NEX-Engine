#if NEX_BETA
using System;
using System.IO;
using System.Threading.Tasks;
using Nex.Engine.Audio;
using Nex.Engine.Formats;

namespace Nex.App;

// Playback only. Use the same local installation as the rest of this mission.
internal sealed class CampaignTheme(CampaignLibrary library,bool expansion,float gain):IDisposable
{
    private Task<SoundClip?>? loading;
    private SoundOutput? output;
    private int handle;
    internal void Play(string id)
    {
        if(gain<=0 || library.Volume<=0)return;
        loading=Task.Run(()=>Read(id));
    }
    internal SoundClip? Read(string id)
    {
        try
        {
            var media=MediaCatalog.Open(library.Root);
            foreach(string suffix in expansion?new[]{"md",""}:new[]{""})
            {
                string stem="theme"+suffix;
                if(media.Read(stem+".ini") is not {} ini ||
                   MediaRules.Field(IniFile.Parse(ini).GetSection(id),"Sound") is not {} sound)continue;
                foreach(string? folder in new[]{library.Root,library.InstalledLibrary})
                {
                    if(folder==null)continue;
                    string path=Path.Combine(folder,stem+".mix");
                    if(!File.Exists(path))continue;
                    using var mix=MixArchive.OpenFile(path);
                    if(mix.ReadFile(sound+".wav") is {} wave)return Decode(wave);
                }
            }
        }
        catch(Exception ex) when(ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {Console.Error.WriteLine("Campaign theme: "+ex.Message);}
        return null;
    }
    // Stereo IMA has one predictor per channel, then alternating 4-byte groups.
    // Deinterleave complete blocks and use the engine's existing IMA decoder.
    private static SoundClip? Decode(byte[] b)
    {
        if(b.Length<44 || !b.AsSpan(0,4).SequenceEqual("RIFF"u8) || !b.AsSpan(8,4).SequenceEqual("WAVE"u8))return null;
        int rate=0,block=0,start=0,size=0,count=0;
        for(int p=12;p<=b.Length-8;)
        {
            var token=b.AsSpan(p,4);
            int len=BitConverter.ToInt32(b,p+4);p+=8;
            if(len<0 || len>b.Length-p)return null;
            if(token.SequenceEqual("fmt "u8))
            {
                if(len<16)return null;
                if(BitConverter.ToUInt16(b,p+2)==1)return MediaDecoder.Wave(b);
                if(BitConverter.ToUInt16(b,p)!=17 || BitConverter.ToUInt16(b,p+2)!=2)return null;
                rate=BitConverter.ToInt32(b,p+4);block=BitConverter.ToUInt16(b,p+12);
            }
            if(token.SequenceEqual("data"u8)){start=p;size=len;}
            if(token.SequenceEqual("fact"u8) && len>=4)count=BitConverter.ToInt32(b,p);
            p+=len+(len&1);
        }
        if(rate is <=0 or >192000 || block<16 || block%8!=0 || size<block)return null;
        var left=new byte[size/8*4];var right=new byte[left.Length];
        for(int j=0;j<left.Length;j+=4)
        {
            Buffer.BlockCopy(b,start+2*j,left,j,4);
            Buffer.BlockCopy(b,start+2*j+4,right,j,4);
        }
        if(SoundBag.Decode(left,rate,block/2) is not {} a || SoundBag.Decode(right,rate,block/2) is not {} c)return null;
        for(int j=0;j<a.Samples.Length;j++)a.Samples[j]=(short)((a.Samples[j]+c.Samples[j])/2);
        return count>0 && count<a.Samples.Length?new SoundClip(a.Samples[..count],rate):a;
    }
    internal void Update(float volume)
    {
        if(loading is {IsCompleted:true} task)
        {
            loading=null;
            if(task.IsCompletedSuccessfully && task.Result is {} clip && volume>0)
            {
                output??=new SoundOutput();
                if(handle!=0)output.Stop(handle,.15f);
                handle=output.PlayOnce(clip,gain*volume);
            }
            else if(task.IsFaulted)Console.Error.WriteLine(task.Exception?.GetBaseException().Message);
        }
        if(handle!=0 && output?.SetVolume(handle,volume*gain)!=true)handle=0;
    }
    public void Dispose(){loading=null;handle=0;output?.Dispose();output=null;}
}
#endif
