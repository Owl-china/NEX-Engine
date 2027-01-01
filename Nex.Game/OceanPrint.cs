#if NEX_BETA
using System;
using System.IO;
using Nex.Engine.Formats;

namespace Nex.App;

// Two independently wrapping fields in the existing surface texture. The left
// field remains byte-for-byte the river / foam / short-wave source. The right
// field describes wave height, broken ridges, a fixed light lens and bottom relief.
// One border texel on every side keeps bilinear footprints within a field.
internal static class OceanPrint
{
    internal const int Side=512, Height=Side+2, Width=Height*2;

    internal static byte[]? Load(string name,int width,int height)
    {
        try
        {
            var path=Path.Combine(AppContext.BaseDirectory,"Assets","WeatherOcean",name);
            return Bc7Dds.Panel(path,width,height).Rgba;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        { return null; }
    }

    // One immutable material per process. Loading and filtering the BC7 data
    // never runs in the vertex loop, even on a return to a previous map.
    private static readonly Lazy<byte[]?> Brush = new(() =>
        Load("SeaBrush.dds",Side*2,Side*2) is {} ink ? Filter(ink) : null);
    internal static byte[]? Relief => Brush.Value;
    private static byte[] Filter(byte[] ink)
    {
        var result=new byte[Side*Side*4];
        var height=new float[Side*Side];
        var caustics=WaterLens.FilmPattern;
        const int stride=Side*8;
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
        {
            int i=(x+2*Side*y)*8+1;
            height[y*Side+x]=.25f*(ink[i]+ink[i+4]+ink[i+stride]+ink[i+stride+4]);
        }
        float H(int x,int y)=>height[(x&(Side-1))+(y&(Side-1))*Side];
        static byte ToByte(float value)=>(byte)Math.Clamp(value+.5f,0,255);
        for(int y=0;y<Side;y++)
        for(int x=0;x<Side;x++)
        {
            int i=(x+y*Side)*4;
            // Filter across the foreshortened direction before taking a
            // derivative. This keeps the tips soft at a slanted camera angle.
            float h=.46f*H(x,y)+.21f*(H(x,y-1)+H(x,y+1))+.06f*(H(x-1,y)+H(x+1,y));
            float local=.25f*(H(x-4,y)+H(x+4,y)+H(x,y-4)+H(x,y+4));
            result[i]=ToByte(116+(h-94)*3.6f);
            result[i+1]=ToByte(128+4.2f*(h-local));
            result[i+2]=ToByte(255*WaterLens.Trace(caustics,.5f*x,.5f*y));
            result[i+3]=128;
        }
        return result;
    }

    internal static byte[] Compose(byte[] field,byte[] brush,float[]? sand=null)
    {
        if(field.Length!=4*Side*Side || brush.Length!=field.Length) throw new ArgumentException("Invalid ocean print");
        var pixels=new byte[4*Width*Height];
        void Copy(byte[] src,int offset)
        {
            for(int y=0;y<Height;y++)
            {
                int from=((y-1)&(Side-1))*Side*4, to=4*(y*Width+offset);
                Buffer.BlockCopy(src,from+4*(Side-1),pixels,to,4);
                Buffer.BlockCopy(src,from,pixels,to+4,4*Side);
                Buffer.BlockCopy(src,from,pixels,to+4*(Side+1),4);
            }
        }
        Copy(field,0);
        Copy(brush,Height);
        if(sand!=null)
        {
            for(int y=0;y<Height;y++)
            for(int x=0;x<Height;x++)
            {
                float ridge=WaterLens.Trace(sand,.5f*(x-1),.5f*(y-1));
                pixels[4*(Height+x+y*Width)+3]=(byte)Math.Clamp(128+60*ridge,0,255);
            }
        }
        return pixels;
    }
}
#endif
