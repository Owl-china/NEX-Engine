#if NEX_BETA
using System;
using System.IO;
using System.Buffers.Binary;

namespace Nex.Engine.Formats;

public static class MediaDecoder
{
    public readonly record struct Picture(int Width,int Height,byte[] Rgba);
    private static int U16(byte[] b,int p)=> BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(p));
    private static int I32(byte[] b,int p)=> BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p));
    private static void Require(bool ok) { if(!ok) throw new InvalidDataException("素材头或数据区无效"); }

    public static Picture Pcx(byte[] b)
    {
        Require(b.Length>128 && b[0]==10 && b[2]==1 && b[3]==8 && b[65] is 1 or 3);
        int w=U16(b,8)-U16(b,4)+1,h=U16(b,10)-U16(b,6)+1, planes=b[65], stride=U16(b,66);
        int offset=128, end=planes==1?b.Length-769:b.Length;
        Require(w>0 && h>0 && w<=stride && (long)stride*h<16777216 && end>offset && (planes!=1 || b[end]==12));
        var row=new byte[stride*planes];
        var rgba=new byte[w*h*4];
        for(int y=0;y<h;y++)
        {
            int i=0;
            while(i<row.Length)
            {
                Require(offset<end);
                int val=b[offset++], count=1;
                if(val>=192) { count=val&63; Require(offset<end && count>0); val=b[offset++]; }
                Require(count<=row.Length-i);
                row.AsSpan(i,count).Fill((byte)val);
                i+=count;
            }
            for(int x=0;x<w;x++)
            {
                int t=(y*w+x)*4;
                for(int k=0;k<3;k++) rgba[t+k]=planes==1?b[end+1+row[x]*3+k]:row[x+k*stride];
                rgba[t+3]=255;
            }
        }
        return new(w,h,rgba);
    }

    public static SoundClip Wave(byte[] b)
    {
        Require(b.Length>=44 && b.AsSpan(0,4).SequenceEqual("RIFF"u8) && b.AsSpan(8,4).SequenceEqual("WAVE"u8));
        int codec=0, rate=0, block=0, start=0, size=0, count=0;
        for(int p=12;p<=b.Length-8;)
        {
            var id=b.AsSpan(p,4);
            int len=I32(b,p+4);
            p+=8;
            Require(len>=0 && len<=b.Length-p);
            if(id.SequenceEqual("fmt "u8))
            {
                Require(len>=16 && U16(b,p+2)==1);
                codec=U16(b,p);rate=I32(b,p+4);block=U16(b,p+12);
                Require(codec==1 && U16(b,p+14)==16 || codec==17 && U16(b,p+14)==4 && block>4);
            }
            else if(id.SequenceEqual("fact"u8) && len>=4) count=I32(b,p);
            else if(id.SequenceEqual("data"u8)) {start=p;size=len;}
            p+=len+(len&1);
        }
        Require(rate>0 && rate<=192000 && size>0);
        var clip=SoundBag.Decode(b.AsSpan(start,size).ToArray(),rate,codec==17?block:0)
            ?? throw new InvalidDataException("空 WAV");
        return count>0 && count<clip.Samples.Length ? new SoundClip(clip.Samples[..count],rate):clip;
    }

    // AUD 的块头没有预测器，所有块共享同一对预测值和步进索引。
    public static SoundClip Aud(byte[] b)
    {
        Require(b.Length>=20 && b[10]==2 && b[11]==99 && U16(b,0)>0);
        int byteCount=I32(b,6);
        Require(byteCount>0 && byteCount%2==0 && byteCount<=4L*b.Length);
        var dst=new short[byteCount/2];
        int pos=12,index=0,pred=0,written=0;
        while(pos<b.Length)
        {
            Require(pos<=b.Length-8 && I32(b,pos+4)==0xdeaf);
            int len=U16(b,pos), samples=U16(b,pos+2)/2;
            pos+=8;
            // 有些原包末块的声明长度多出一个未编码的尾采样。只使用实际存在的半字节。
            if(pos+len==b.Length && samples==len*2+1) samples--;
            Require(len<=b.Length-pos && samples<=len*2 && samples<=dst.Length-written);
            for(int i=0;i<samples;i++)
            {
                int v=b[pos+i/2]>>(4*(i&1)) & 15;
                pred=SoundBag.DecodeNibble(pred,ref index,v);
                dst[written++]=(short)pred;
            }
            pos+=len;
        }
        Require(written>0 && dst.Length-written<=1);
        if(written!=dst.Length) Array.Resize(ref dst,written);
        return new SoundClip(dst,U16(b,0));
    }

    public static bool IsSprite(byte[] b) => b.Length>=8 && U16(b,0)==0 && U16(b,6)>0 && U16(b,6)*24+8<=b.Length;
    public static Picture Sprite(ShpFile shp,int index,Palette pal)
    {
        var f=shp.Frames[index];
        return new(shp.CanvasWidth,shp.CanvasHeight,pal.Blit(f.Pixels,f.Width,f.Height,
            shp.CanvasWidth,shp.CanvasHeight,f.X,f.Y));
    }
}
#endif

