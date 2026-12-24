#if NEX_BETA
using System;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>按本机三种 FNT 布局将连续字形绘制到透明画布。界面中文仍用系统字体兜底。</summary>
public sealed class MediaFont
{
    private readonly byte[] _data;
    private readonly bool _unicode,_mono;
    private readonly int _pitch,_stride,_start;
    public readonly int Width,Height,Count;
    public MediaFont(byte[] data)
    {
        _data=data;
        if(data.Length<48)throw new InvalidDataException();
        _unicode=data.AsSpan(0,4).SequenceEqual("fonT"u8);
        _mono=_unicode || data.AsSpan(0,4).SequenceEqual("FoNt"u8);
        if(_mono)
        {
            Width=I32(4);_pitch=I32(8);_stride=I32(24);
            _start=_unicode?28+65536*2:I32(32);
            if(_pitch<=0 || _stride<5 || _start<0 || _start>=data.Length)throw new InvalidDataException();
            Height=(_stride-4)/_pitch;
            Count=(data.Length-_start)/_stride;
        }
        else
        {
            Width=data[19];Height=data[18];Count=(U16(8)-U16(6))/2;
        }
        if(Width is <1 or >128 || Height is <1 or >128 || Count<=0 || _mono && Width>_pitch*8)
            throw new InvalidDataException("无效的 FNT 尺寸");
    }
    private int U16(int p)=>BitConverter.ToUInt16(_data,p);
    private int I32(int p)=>BitConverter.ToInt32(_data,p);
    public MediaDecoder.Picture Page(int page)
    {
        int width=(Width+2)*16, height=(Height+2)*8;
        var rgba=new byte[width*height*4];
        for(int i=0;i<128 && i+page*128<Count;i++)
        {
            int g=i+page*128;
            int p=_mono?_start+_stride*g+4:U16(U16(6)+2*g);
            int w=_mono?Width:_data[U16(8)+g];
            int y0=_mono?0:_data[U16(12)+2*g];
            int h=_mono?Height:_data[U16(12)+2*g+1];
            for(int y=0;y<h && y+y0<Height;y++)
            for(int x=0;x<w && x<Width;x++)
            {
                int ink=_mono?(_data[p+y*_pitch+x/8]>>(7-x%8))&1:
                    (_data[p+y*((w+1)/2)+x/2]>>(4*(x%2)))&15;
                if(ink==0)continue;
                int dest=4*((i/16*(Height+2)+y+y0)*width+i%16*(Width+2)+x);
                rgba[dest]=rgba[dest+1]=rgba[dest+2]=(byte)(_mono||ink==1?255:135);
                rgba[dest+3]=255;
            }
        }
        return new(width,height,rgba);
    }
}
#endif
